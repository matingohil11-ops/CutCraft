using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CutCraft.Core.Accessibility;
using CutCraft.Core.Diagnostics;
using CutCraft.Core.Models;
using CutCraft.Core.Timeline;
using CutCraft.Wpf.ViewModels;
using CutCraft.Wpf.Views;
using Microsoft.Win32;

namespace CutCraft.Wpf;

public partial class MainWindow : Window
{
    private MainViewModel Vm => (MainViewModel)DataContext;
    private string? _currentMediaSource;
    private bool _isMediaElementPlaying;
    private bool _mediaOpened;
    private TimeSpan? _pendingSeekPosition;
    private DateTime _lastSeekTime = DateTime.MinValue;
    private DateTime _lastVideoPlayDiagLogUtc = DateTime.MinValue;

    private string? _currentAudioSource;
    private bool _isAudioElementPlaying;
    private bool _audioOpened;
    private TimeSpan? _pendingAudioSeekPosition;
    private DateTime _lastAudioSeekTime = DateTime.MinValue;
    private DateTime _lastAudioPlayDiagLogUtc = DateTime.MinValue;

    private string? _currentBackgroundMusicSource;
    private bool _isBackgroundMusicElementPlaying;
    private bool _backgroundMusicOpened;
    private TimeSpan? _pendingBackgroundMusicSeekPosition;
    private DateTime _lastBackgroundMusicSeekTime = DateTime.MinValue;
    private DateTime _lastBackgroundMusicPlayDiagLogUtc = DateTime.MinValue;

    private static readonly TimeSpan PlaybackDiagInterval = TimeSpan.FromSeconds(2);

    private bool _isFullScreen;
    private HelpWindow? _helpWindow;
    private IInputElement? _focusBeforeHelp;
    private WindowState _previousWindowState = WindowState.Normal;
    private WindowStyle _previousWindowStyle = WindowStyle.SingleBorderWindow;
    private ResizeMode _previousResizeMode = ResizeMode.CanResize;
    private readonly HashSet<string> _proxyAttemptedPaths = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastDialogClosedUtc = DateTime.MinValue;
    private int _announcementSequence;
    private System.Windows.Threading.DispatcherTimer? _autosaveTimer;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm && !vm.TryConfirmUnsavedChanges())
        {
            e.Cancel = true;
        }
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _autosaveTimer?.Stop();
        if (DataContext is MainViewModel vm)
        {
            vm.Notifier.SpokenMessageGenerated -= OnAccessibilityMessageGenerated;
            vm.CommandManager.AccessibilityNotification -= OnAccessibilityMessageGenerated;
            vm.ProjectOverviewStopped -= OnProjectOverviewStopped;
            if (vm.IsPlaying)
            {
                vm.PausePlayback();
            }
            vm.AutosaveService.EndSessionCleanly();
        }
        try { VideoPreviewElement.Stop(); VideoPreviewElement.Source = null; } catch { }
        try { AudioPreviewElement.Stop(); AudioPreviewElement.Source = null; } catch { }
        try { BackgroundMusicPreviewElement.Stop(); BackgroundMusicPreviewElement.Source = null; } catch { }
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Vm.Notifier.SpokenMessageGenerated += OnAccessibilityMessageGenerated;
        Vm.CommandManager.AccessibilityNotification += OnAccessibilityMessageGenerated;
        Vm.ProjectOverviewStopped += OnProjectOverviewStopped;
        Vm.ConfirmSaveChangesCallback = PromptSaveChanges;
        Vm.RequestSaveFilePathCallback = PromptSaveFilePath;
        Vm.PreviewStateChanged += OnPreviewStateChanged;
        Vm.AudioPreviewStateChanged += OnAudioPreviewStateChanged;
        Vm.BackgroundMusicPreviewStateChanged += OnBackgroundMusicPreviewStateChanged;
        Vm.ToggleFullScreenRequested += (s, args) => ToggleFullScreen();
        Vm.ExitFullScreenRequested += (s, args) => ExitFullScreen();

        VideoPreviewElement.MediaOpened += (s, args) =>
        {
            _mediaOpened = true;
            if (VideoPreviewElement.NaturalDuration.HasTimeSpan)
            {
                var naturalDuration = VideoPreviewElement.NaturalDuration.TimeSpan;
                var naturalWidth = VideoPreviewElement.NaturalVideoWidth;
                var naturalHeight = VideoPreviewElement.NaturalVideoHeight;
                Vm.SyncImportedMediaDimensions(naturalDuration, naturalWidth, naturalHeight);
            }

            var targetPos = _pendingSeekPosition ?? Vm.ActiveVideoPosition;
            var openedSource = _currentMediaSource;

            // Defer Play/Pause past the WPF compositor settling frame.
            // On Windows 10 and Windows 11 (DX12/WDDM 3), calling Play() synchronously
            // in MediaOpened can cause a black video frame or dispatcher deadlock.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)(() =>
            {
                if (!_mediaOpened || !string.Equals(_currentMediaSource, openedSource, StringComparison.Ordinal) || VideoPreviewElement.Source == null)
                {
                    return;
                }

                try
                {
                    ApplyActiveVideoAudioAndSpeed(forceApply: true);
                    CrashLogger.LogInfo(FormatMediaElementDiagnostics("[Preview] MediaOpened", VideoPreviewElement, _currentMediaSource));
                    VideoPreviewElement.Position = targetPos;
                    if (Vm.IsPlaying)
                    {
                        VideoPreviewElement.Play();
                        _isMediaElementPlaying = true;
                        _lastSeekTime = DateTime.UtcNow;
                        _lastVideoPlayDiagLogUtc = DateTime.UtcNow;
                        CrashLogger.LogInfo(FormatMediaElementDiagnostics("[Preview] Playing", VideoPreviewElement, _currentMediaSource));
                    }
                    else
                    {
                        VideoPreviewElement.Pause();
                        // Explicit seek required since ScrubbingEnabled=False (Win11 black-frame fix).
                        // ScrubbingEnabled=False disables the internal scrub path; we drive position manually.
                        VideoPreviewElement.Position = targetPos;
                        _isMediaElementPlaying = false;
                        _lastVideoPlayDiagLogUtc = DateTime.MinValue;
                    }
                }
                catch (Exception ex)
                {
                    CrashLogger.LogWarning($"[Preview] MediaOpened handler error: {ex.Message}");
                }
            }));
            _pendingSeekPosition = null;
        };

        VideoPreviewElement.MediaFailed += async (s, args) =>
        {
            _mediaOpened = false;
            _isMediaElementPlaying = false;
            var msg = args.ErrorException?.Message ?? "Unsupported video format or codec";
            var hResult = args.ErrorException?.HResult ?? 0;

            // Log codec / HRESULT details to crash log for diagnostics
            CutCraft.Core.Diagnostics.CrashLogger.LogWarning(
                $"[VideoPreviewElement.MediaFailed] HRESULT=0x{hResult:X8} | {msg} | Source={_currentMediaSource}");

            // If format is unsupported natively by MediaElement, attempt transparent ultrafast proxy generation once per source
            if (!string.IsNullOrEmpty(_currentMediaSource) && _proxyAttemptedPaths.Add(_currentMediaSource))
            {
                try
                {
                    Vm.Notifier.Announce("Media format requires proxy rendering. Generating preview proxy...");
                    var proxyPath = await Vm.GenerateProxyForActiveClipAsync();
                    if (!string.IsNullOrEmpty(proxyPath) && File.Exists(proxyPath))
                    {
                        _proxyAttemptedPaths.Add(proxyPath);
                        if (!string.Equals(_currentMediaSource, proxyPath, StringComparison.OrdinalIgnoreCase))
                        {
                            _currentMediaSource = proxyPath;
                            _mediaOpened = false;
                            _isMediaElementPlaying = false;
                            _pendingSeekPosition = Vm.ActiveVideoPosition;
                            var (vol, muted) = ComputeActiveVideoAudio();
                            OpenManualMediaElement(VideoPreviewElement, proxyPath, Vm.IsPlaying, vol, muted);
                        }
                        return;
                    }
                }
                catch (Exception ex)
                {
                    CrashLogger.LogWarning($"[Preview] Proxy fallback error: {ex.Message}");
                }
            }

            Vm.Notifier.Announce($"Media preview notice: {msg}");
            Vm.PreviewOverlayMessage = $"Playback notice: {msg}";
            Vm.HasActiveVideo = false;
        };

        AudioPreviewElement.MediaOpened += (s, args) =>
        {
            _audioOpened = true;
            var targetPos = _pendingAudioSeekPosition ?? Vm.ActiveAudioPosition;
            try
            {
                SyncMediaElementAudioAndSpeed(
                    AudioPreviewElement,
                    Vm.ActiveAudioVolume,
                    Vm.ActiveAudioIsMuted,
                    Vm.ActiveAudioSpeed,
                    forceApply: true);
                CrashLogger.LogInfo(FormatMediaElementDiagnostics("[AudioPreview] MediaOpened", AudioPreviewElement, _currentAudioSource));
                AudioPreviewElement.Position = targetPos;
                if (Vm.IsPlaying)
                {
                    AudioPreviewElement.Play();
                    _isAudioElementPlaying = true;
                    _lastAudioSeekTime = DateTime.UtcNow;
                    _lastAudioPlayDiagLogUtc = DateTime.UtcNow;
                    CrashLogger.LogInfo(FormatMediaElementDiagnostics("[AudioPreview] Playing", AudioPreviewElement, _currentAudioSource));
                }
                else
                {
                    AudioPreviewElement.Pause();
                    _isAudioElementPlaying = false;
                    _lastAudioPlayDiagLogUtc = DateTime.MinValue;
                }
            }
            catch (Exception ex)
            {
                CrashLogger.LogWarning($"[AudioPreview] MediaOpened handler error: {ex.Message}");
            }
            _pendingAudioSeekPosition = null;
        };

        AudioPreviewElement.MediaFailed += (s, args) =>
        {
            _audioOpened = false;
            _isAudioElementPlaying = false;
            var audioMsg = args.ErrorException?.Message ?? "Unknown audio error";
            var audioHr = args.ErrorException?.HResult ?? 0;
            CrashLogger.LogWarning($"[AudioPreviewElement.MediaFailed] HRESULT=0x{audioHr:X8} | {audioMsg} | Source={_currentAudioSource}");
        };

        BackgroundMusicPreviewElement.MediaOpened += (s, args) =>
        {
            _backgroundMusicOpened = true;
            if (BackgroundMusicPreviewElement.NaturalDuration.HasTimeSpan)
            {
                Vm.SyncBackgroundMusicDuration(BackgroundMusicPreviewElement.NaturalDuration.TimeSpan);
            }

            var targetPos = _pendingBackgroundMusicSeekPosition ?? Vm.ActiveBackgroundMusicPosition;
            try
            {
                SyncMediaElementAudioAndSpeed(
                    BackgroundMusicPreviewElement,
                    Vm.ActiveBackgroundMusicVolume,
                    Vm.ActiveBackgroundMusicIsMuted,
                    Vm.ActiveBackgroundMusicSpeed,
                    forceApply: true);
                CrashLogger.LogInfo(FormatMediaElementDiagnostics("[BackgroundMusicPreview] MediaOpened", BackgroundMusicPreviewElement, _currentBackgroundMusicSource));
                BackgroundMusicPreviewElement.Position = targetPos;
                if (Vm.IsPlaying)
                {
                    BackgroundMusicPreviewElement.Play();
                    _isBackgroundMusicElementPlaying = true;
                    _lastBackgroundMusicSeekTime = DateTime.UtcNow;
                    _lastBackgroundMusicPlayDiagLogUtc = DateTime.UtcNow;
                    CrashLogger.LogInfo(FormatMediaElementDiagnostics("[BackgroundMusicPreview] Playing", BackgroundMusicPreviewElement, _currentBackgroundMusicSource));
                }
                else
                {
                    BackgroundMusicPreviewElement.Pause();
                    _isBackgroundMusicElementPlaying = false;
                    _lastBackgroundMusicPlayDiagLogUtc = DateTime.MinValue;
                }
            }
            catch (Exception ex)
            {
                CrashLogger.LogWarning($"[BackgroundMusicPreview] MediaOpened handler error: {ex.Message}");
            }
            _pendingBackgroundMusicSeekPosition = null;
        };

        BackgroundMusicPreviewElement.MediaFailed += (s, args) =>
        {
            _backgroundMusicOpened = false;
            _isBackgroundMusicElementPlaying = false;
            var bgMsg = args.ErrorException?.Message ?? "Unknown background music error";
            var bgHr = args.ErrorException?.HResult ?? 0;
            CrashLogger.LogWarning($"[BackgroundMusicPreviewElement.MediaFailed] HRESULT=0x{bgHr:X8} | {bgMsg} | Source={_currentBackgroundMusicSource}");
            Vm.Notifier.Announce($"Background music preview notice: {bgMsg}");
        };

        // Verify FFmpeg availability at startup so missing binaries never fail silently
        var ffmpegWarning = Vm.CheckFFmpegOnStartup();
        if (!string.IsNullOrWhiteSpace(ffmpegWarning))
        {
            MessageBox.Show(
                this,
                ffmpegWarning,
                "CutCraft — FFmpeg Not Found",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        // Check for updates on startup if enabled in settings
        _ = Vm.CheckStartupUpdatesAsync();

        // Offer autosave recovery if the previous session did not close cleanly
        var recovery = Vm.AutosaveService.CheckForRecoverableAutosave();
        if (recovery != null)
        {
            Vm.Notifier.Announce($"Unsaved project recovery available for '{recovery.Metadata.ProjectName}'.");
            var recoveryDialog = new AutosaveRecoveryDialog(recovery) { Owner = this };
            var restoreConfirmed = recoveryDialog.ShowDialog();
            _lastDialogClosedUtc = DateTime.UtcNow;
            if (restoreConfirmed == true && recoveryDialog.ShouldRestore)
            {
                Vm.RestoreAutosave(recovery);
            }
            else
            {
                Vm.AutosaveService.DiscardAutosave();
                Vm.Notifier.Announce("Previous autosave discarded.");
            }
        }

        Vm.AutosaveService.StartSession();
        _autosaveTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(2)
        };
        _autosaveTimer.Tick += (_, _) => Vm.TryAutosaveIfDirty();
        _autosaveTimer.Start();
    }

    private SaveChangesDecision PromptSaveChanges(string projectName)
    {
        var dialog = new SaveChangesDialog(projectName) { Owner = this };
        dialog.ShowDialog();
        _lastDialogClosedUtc = DateTime.UtcNow;
        return dialog.Decision;
    }

    private string? PromptSaveFilePath()
    {
        var sfd = new SaveFileDialog
        {
            Filter = "CutCraft Project (*.cutcraft)|*.cutcraft|JSON Project (*.json)|*.json",
            Title = "Save Video Project",
            FileName = $"{Vm.CurrentProject.Name}.cutcraft",
            DefaultExt = ".cutcraft"
        };

        return ShowTrackedFileDialog(sfd) == true ? sfd.FileName : null;
    }

    private void OnPreviewStateChanged(string? sourcePath, TimeSpan position, bool isPlaying)
    {
        if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
        {
            if (_currentMediaSource != null)
            {
                try
                {
                    VideoPreviewElement.Stop();
                    VideoPreviewElement.Source = null;
                    ImagePreviewElement.Source = null;
                    ImagePreviewElement.Visibility = Visibility.Collapsed;
                    VideoPreviewElement.Visibility = Visibility.Visible;
                }
                catch { }
                _currentMediaSource = null;
                _mediaOpened = false;
                _isMediaElementPlaying = false;
            }
            return;
        }

        // Handle still image extensions in preview viewport
        if (MediaFormats.IsImageExtension(sourcePath))
        {
            try
            {
                if (_currentMediaSource != sourcePath)
                {
                    _currentMediaSource = sourcePath;
                    _isMediaElementPlaying = false;
                    VideoPreviewElement.Stop();
                    VideoPreviewElement.Source = null;

                    var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(sourcePath, UriKind.Absolute);
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    ImagePreviewElement.Source = bitmap;
                    Vm.SyncImportedMediaDimensions(TimeSpan.FromSeconds(5), bitmap.PixelWidth, bitmap.PixelHeight);
                }

                ImagePreviewElement.Visibility = Visibility.Visible;
                VideoPreviewElement.Visibility = Visibility.Collapsed;
                _mediaOpened = true;
            }
            catch (Exception ex)
            {
                Vm.PreviewOverlayMessage = $"Failed to preview image: {ex.Message}";
                Vm.HasActiveVideo = false;
            }
            return;
        }

        // Ensure video element is visible for audio/video media
        ImagePreviewElement.Visibility = Visibility.Collapsed;
        VideoPreviewElement.Visibility = Visibility.Visible;

        if (_currentMediaSource != sourcePath)
        {
            _currentMediaSource = sourcePath;
            _mediaOpened = false;
            _isMediaElementPlaying = false;
            _lastVideoPlayDiagLogUtc = DateTime.MinValue;
            _pendingSeekPosition = position;
            try
            {
                var (initVol, initMuted) = ComputeActiveVideoAudio();
                OpenManualMediaElement(VideoPreviewElement, sourcePath, isPlaying, initVol, initMuted);
            }
            catch (Exception ex)
            {
                CrashLogger.LogWarning($"[Preview] Failed to open video '{sourcePath}': {ex.Message}");
                Vm.PreviewOverlayMessage = $"Failed to open video: {ex.Message}";
                Vm.HasActiveVideo = false;
                return;
            }
            return;
        }

        if (!_mediaOpened)
        {
            _pendingSeekPosition = position;
            return;
        }

        ApplyActiveVideoAudioAndSpeed();

        SyncMediaPlaybackState(
            VideoPreviewElement,
            "[Preview] Playing",
            _currentMediaSource,
            position,
            isPlaying,
            seekMarginMsWhenPlaying: 50,
            ref _isMediaElementPlaying,
            ref _lastSeekTime,
            ref _lastVideoPlayDiagLogUtc);
    }

    private (double Volume, bool IsMuted) ComputeActiveVideoAudio()
    {
        var previewPos = Vm.EffectivePreviewPosition;
        var activeTrackAndClip = Vm.CurrentProject.Tracks
            .Where(t => t.Type == TrackType.Video && !t.IsMuted)
            .SelectMany(t => t.Clips.Select(c => (Track: t, Clip: c)))
            .FirstOrDefault(x => previewPos >= x.Clip.TimelineStart && previewPos < x.Clip.TimelineEnd);

        return TimelineEngine.ComputePreviewAudio(
            activeTrackAndClip.Clip,
            activeTrackAndClip.Track,
            Vm.CurrentProject.MasterVolume,
            Vm.IsMasterMuted,
            previewPos);
    }

    private void ApplyActiveVideoAudioAndSpeed(bool forceApply = false)
    {
        if (!_mediaOpened) return;

        var (targetVolume, targetMuted) = ComputeActiveVideoAudio();

        SyncMediaElementAudioAndSpeed(
            VideoPreviewElement,
            targetVolume,
            targetMuted,
            Vm.ActiveVideoSpeed,
            forceApply);
    }

    private static void OpenManualMediaElement(
        MediaElement element,
        string sourcePath,
        bool playImmediately,
        double initialVolume,
        bool initialMuted)
    {
        element.IsMuted = initialMuted;
        element.Volume = Math.Clamp(initialVolume, 0.0, 1.0);
        element.Source = new Uri(sourcePath, UriKind.Absolute);
        // With LoadedBehavior=Manual, MediaElement does not load the URI or raise MediaOpened until Play() or Pause() is called.
        if (playImmediately)
        {
            element.Play();
        }
        else
        {
            element.Pause();
        }
    }

    private static string FormatMediaElementDiagnostics(string prefix, MediaElement element, string? sourcePath)
    {
        TimeSpan? naturalDuration = element.NaturalDuration.HasTimeSpan
            ? element.NaturalDuration.TimeSpan
            : null;
        return CrashLogger.FormatMediaState(
            prefix,
            element.HasAudio,
            element.HasVideo,
            element.Volume,
            element.IsMuted,
            element.Balance,
            element.SpeedRatio,
            naturalDuration,
            element.Position,
            sourcePath);
    }

    private static void SyncMediaPlaybackState(
        MediaElement element,
        string diagPrefix,
        string? sourcePath,
        TimeSpan position,
        bool isPlaying,
        double seekMarginMsWhenPlaying,
        ref bool isElementPlaying,
        ref DateTime lastSeekTime,
        ref DateTime lastDiagLogUtc)
    {
        try
        {
            if (isPlaying)
            {
                if (!isElementPlaying)
                {
                    if (seekMarginMsWhenPlaying <= 0 ||
                        (element.Position - position).Duration() > TimeSpan.FromMilliseconds(seekMarginMsWhenPlaying))
                    {
                        element.Position = position;
                    }
                    element.Play();
                    isElementPlaying = true;
                    lastSeekTime = DateTime.UtcNow;
                    lastDiagLogUtc = DateTime.UtcNow;
                    CrashLogger.LogInfo(FormatMediaElementDiagnostics(diagPrefix, element, sourcePath));
                }
                else
                {
                    // Avoid micro-seeking every 20ms which kills rendering and audio clock.
                    // Only resync if significant drift (>1.2s) occurs after user jump.
                    if (DateTime.UtcNow - lastSeekTime > TimeSpan.FromMilliseconds(500))
                    {
                        var drift = (element.Position - position).Duration();
                        if (drift > TimeSpan.FromMilliseconds(1200))
                        {
                            element.Position = position;
                            lastSeekTime = DateTime.UtcNow;
                        }
                    }

                    if (DateTime.UtcNow - lastDiagLogUtc >= PlaybackDiagInterval)
                    {
                        lastDiagLogUtc = DateTime.UtcNow;
                        CrashLogger.LogInfo(FormatMediaElementDiagnostics(diagPrefix, element, sourcePath));
                    }
                }
            }
            else
            {
                if (isElementPlaying)
                {
                    element.Pause();
                    isElementPlaying = false;
                }
                lastDiagLogUtc = DateTime.MinValue;
                // ScrubbingEnabled=False (Win11 fix): manually set Position for frame-accurate seeking when paused.
                if ((element.Position - position).Duration() > TimeSpan.FromMilliseconds(15))
                {
                    element.Position = position;
                }
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning($"{diagPrefix} playback sync error: {ex.Message}");
        }
    }

    private static void SyncMediaElementAudioAndSpeed(
        MediaElement element,
        double targetVolume,
        bool targetMuted,
        double targetSpeed,
        bool forceApply)
    {
        var clampedVolume = Math.Clamp(targetVolume, 0.0, 1.0);
        var clampedSpeed = Math.Clamp(targetSpeed, 0.1, 8.0);

        if (forceApply || element.IsMuted != targetMuted)
        {
            element.IsMuted = targetMuted;
        }

        if (forceApply || Math.Abs(element.Volume - clampedVolume) > 0.001)
        {
            element.Volume = clampedVolume;
        }

        try
        {
            // Only write SpeedRatio when opened/forced or actually changed; repeated SpeedRatio writes at 50Hz reset WMP's audio clock.
            if (forceApply || Math.Abs(element.SpeedRatio - clampedSpeed) > 0.001)
            {
                element.SpeedRatio = clampedSpeed;
            }
        }
        catch { }
    }

    private void OnAudioPreviewStateChanged(string? sourcePath, TimeSpan position, bool isPlaying)
    {
        if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
        {
            if (_currentAudioSource != null)
            {
                try
                {
                    AudioPreviewElement.Stop();
                    AudioPreviewElement.Source = null;
                }
                catch { }
                _currentAudioSource = null;
                _audioOpened = false;
                _isAudioElementPlaying = false;
                _lastAudioPlayDiagLogUtc = DateTime.MinValue;
            }
            return;
        }

        if (_currentAudioSource != sourcePath)
        {
            _currentAudioSource = sourcePath;
            _audioOpened = false;
            _isAudioElementPlaying = false;
            _lastAudioPlayDiagLogUtc = DateTime.MinValue;
            _pendingAudioSeekPosition = position;
            try
            {
                OpenManualMediaElement(
                    AudioPreviewElement,
                    sourcePath,
                    isPlaying,
                    Vm.ActiveAudioVolume,
                    Vm.ActiveAudioIsMuted);
            }
            catch (Exception ex)
            {
                CrashLogger.LogWarning($"[AudioPreview] Failed to open audio '{sourcePath}': {ex.Message}");
                _currentAudioSource = null;
            }
            return;
        }

        if (!_audioOpened)
        {
            _pendingAudioSeekPosition = position;
            return;
        }

        SyncMediaElementAudioAndSpeed(
            AudioPreviewElement,
            Vm.ActiveAudioVolume,
            Vm.ActiveAudioIsMuted,
            Vm.ActiveAudioSpeed,
            forceApply: false);

        SyncMediaPlaybackState(
            AudioPreviewElement,
            "[AudioPreview] Playing",
            _currentAudioSource,
            position,
            isPlaying,
            seekMarginMsWhenPlaying: 0,
            ref _isAudioElementPlaying,
            ref _lastAudioSeekTime,
            ref _lastAudioPlayDiagLogUtc);
    }

    private void OnBackgroundMusicPreviewStateChanged(string? sourcePath, TimeSpan position, bool isPlaying)
    {
        if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
        {
            if (_currentBackgroundMusicSource != null)
            {
                try
                {
                    BackgroundMusicPreviewElement.Stop();
                    BackgroundMusicPreviewElement.Source = null;
                }
                catch { }
                _currentBackgroundMusicSource = null;
                _backgroundMusicOpened = false;
                _isBackgroundMusicElementPlaying = false;
                _lastBackgroundMusicPlayDiagLogUtc = DateTime.MinValue;
            }
            return;
        }

        if (_currentBackgroundMusicSource != sourcePath)
        {
            _currentBackgroundMusicSource = sourcePath;
            _backgroundMusicOpened = false;
            _isBackgroundMusicElementPlaying = false;
            _lastBackgroundMusicPlayDiagLogUtc = DateTime.MinValue;
            _pendingBackgroundMusicSeekPosition = position;
            try
            {
                OpenManualMediaElement(
                    BackgroundMusicPreviewElement,
                    sourcePath,
                    isPlaying,
                    Vm.ActiveBackgroundMusicVolume,
                    Vm.ActiveBackgroundMusicIsMuted);
            }
            catch (Exception ex)
            {
                CrashLogger.LogWarning($"[BackgroundMusicPreview] Failed to open music '{sourcePath}': {ex.Message}");
                _currentBackgroundMusicSource = null;
            }
            return;
        }

        if (!_backgroundMusicOpened)
        {
            _pendingBackgroundMusicSeekPosition = position;
            return;
        }

        SyncMediaElementAudioAndSpeed(
            BackgroundMusicPreviewElement,
            Vm.ActiveBackgroundMusicVolume,
            Vm.ActiveBackgroundMusicIsMuted,
            Vm.ActiveBackgroundMusicSpeed,
            forceApply: false);

        SyncMediaPlaybackState(
            BackgroundMusicPreviewElement,
            "[BackgroundMusicPreview] Playing",
            _currentBackgroundMusicSource,
            position,
            isPlaying,
            seekMarginMsWhenPlaying: 0,
            ref _isBackgroundMusicElementPlaying,
            ref _lastBackgroundMusicSeekTime,
            ref _lastBackgroundMusicPlayDiagLogUtc);
    }

    private void OnProjectOverviewStopped(object? sender, EventArgs e)
    {
        Interlocked.Increment(ref _announcementSequence);
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () =>
        {
            RaiseWindowNotification("Overview stopped.");
        });
    }

    private async void OnAccessibilityMessageGenerated(object? sender, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        int seq = Interlocked.Increment(ref _announcementSequence);
        var delay = TimelineAccessibilityNotifier.ComputePostDialogDelay(_lastDialogClosedUtc, DateTime.UtcNow);
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay);
            if (seq != Volatile.Read(ref _announcementSequence))
            {
                return;
            }
        }

        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            RaiseWindowNotification(message);
        });
    }

    private void RaiseWindowNotification(string message)
    {
        try
        {
            var peer = UIElementAutomationPeer.FromElement(this)
                       ?? UIElementAutomationPeer.CreatePeerForElement(this);
            if (peer != null)
            {
                peer.RaiseNotificationEvent(
                    AutomationNotificationKind.ActionCompleted,
                    AutomationNotificationProcessing.ImportantMostRecent,
                    message,
                    "CutCraftNotification");
                CrashLogger.LogInfo($"[A11Y] Notification raised: {message}");
            }
            else
            {
                CrashLogger.LogWarning($"[A11Y] MainWindow AutomationPeer was null for: {message}");
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogError($"[A11Y] RaiseNotificationEvent failed for: {message}", ex);
        }
    }

    private bool? ShowTrackedFileDialog(FileDialog dialog)
    {
        var result = dialog.ShowDialog(this);
        _lastDialogClosedUtc = DateTime.UtcNow;
        return result;
    }

    private async void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var ofd = new OpenFileDialog
            {
                Filter = $"Projects & Media (*.cutcraft;*.json;*.mp4;*.mkv;*.mov;*.avi;*.mp3;*.wav;*.png;*.jpg)|*.cutcraft;*.json;*.mp4;*.mkv;*.mov;*.avi;*.wmv;*.webm;*.mp3;*.wav;*.m4a;*.aac;*.png;*.jpg;*.jpeg|CutCraft Project (*.cutcraft;*.json)|*.cutcraft;*.json|{MediaFormats.MediaImportFilter}",
                Title = "Open Project or Import Media",
                Multiselect = true
            };

            if (ShowTrackedFileDialog(ofd) == true)
            {
                if (ofd.FileNames.Any(f => MediaFormats.ClassifyOpenTarget(f) == OpenTargetKind.Media))
                {
                    PlayPauseButton.Focus();
                }

                foreach (var file in ofd.FileNames)
                {
                    await Vm.OpenFileOrProjectAsync(file);
                }
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogError("Error in OpenProject_Click", ex);
            Vm.Notifier.Announce($"Failed to open file: {ex.Message}");
        }
    }

    private void SaveProject_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(Vm.CurrentProjectFilePath))
        {
            Vm.SaveProject(Vm.CurrentProjectFilePath);
            return;
        }

        SaveProjectAs_Click(sender, e);
    }

    private void SaveProjectAs_Click(object sender, RoutedEventArgs e)
    {
        var sfd = new SaveFileDialog
        {
            Filter = "CutCraft Project (*.cutcraft)|*.cutcraft|JSON Project (*.json)|*.json",
            Title = "Save Video Project",
            FileName = $"{Vm.CurrentProject.Name}.cutcraft",
            DefaultExt = ".cutcraft"
        };

        if (ShowTrackedFileDialog(sfd) == true)
        {
            Vm.SaveProject(sfd.FileName);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var exportWindow = new ExportWindow(Vm.CurrentProject, Vm.Notifier)
        {
            Owner = this
        };
        exportWindow.ShowDialog();
        _lastDialogClosedUtc = DateTime.UtcNow;
    }

    private async void ImportMedia_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var ofd = new OpenFileDialog
            {
                Filter = MediaFormats.MediaImportFilter,
                Title = "Import Media Assets (All Formats Supported)",
                Multiselect = true
            };

            if (ShowTrackedFileDialog(ofd) == true)
            {
                PlayPauseButton.Focus();
                foreach (var file in ofd.FileNames)
                {
                    await Vm.ImportMediaAsync(file);
                }
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogError("Error in ImportMedia_Click", ex);
            Vm.Notifier.Announce($"Failed to import media: {ex.Message}");
        }
    }

    private void ImportSrt_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Filter = "Subtitle Files (*.srt;*.vtt)|*.srt;*.vtt|SubRip Subtitles (*.srt)|*.srt|WebVTT (*.vtt)|*.vtt|All files (*.*)|*.*",
            Title = "Import Subtitles"
        };

        if (ShowTrackedFileDialog(ofd) == true)
        {
            Vm.ImportSubtitlesFile(ofd.FileName);
        }
    }

    private void ExportSrt_Click(object sender, RoutedEventArgs e)
    {
        var sfd = new SaveFileDialog
        {
            Filter = "SubRip Subtitles (*.srt)|*.srt|WebVTT (*.vtt)|*.vtt|All files (*.*)|*.*",
            Title = "Export Subtitles",
            DefaultExt = ".srt",
            FileName = $"{Vm.CurrentProject.Name}_subtitles.srt"
        };

        if (ShowTrackedFileDialog(sfd) == true)
        {
            Vm.ExportSubtitlesFile(sfd.FileName);
        }
    }

    public void ImportBackgroundMusicFromPanel()
    {
        ImportBackgroundMusic_Click(this, new RoutedEventArgs());
    }

    private async void ImportBackgroundMusic_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var ofd = new OpenFileDialog
            {
                Filter = MediaFormats.ProjectMusicImportFilter,
                Title = "Import Project Background Music (MP3, WAV, or M4A)",
                Multiselect = false
            };

            if (ShowTrackedFileDialog(ofd) == true && !string.IsNullOrWhiteSpace(ofd.FileName))
            {
                await Vm.ImportBackgroundMusicAsync(ofd.FileName);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogError("Error in ImportBackgroundMusic_Click", ex);
            Vm.Notifier.Announce($"Failed to import background music: {ex.Message}");
        }
    }

    private async void AddMusicAtPlayhead_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Filter = MediaFormats.AudioImportFilter,
            Title = $"Add Music at Current Point ({Vm.CurrentTimecode})",
            Multiselect = true
        };

        if (ShowTrackedFileDialog(ofd) == true)
        {
            foreach (var file in ofd.FileNames)
            {
                await Vm.AddMusicAtPlayheadAsync(file);
            }
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0)
            {
                foreach (var file in files)
                {
                    if (MediaFormats.IsAudioExtension(file) && (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt)
                    {
                        await Vm.AddMusicAtPlayheadAsync(file);
                    }
                    else
                    {
                        await Vm.OpenFileOrProjectAsync(file);
                    }
                }
            }
        }
    }

    private void Clip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is Clip clip)
        {
            Vm.SelectedClip = clip;
            var track = Vm.CurrentProject.Tracks.FirstOrDefault(t => t.Clips.Contains(clip));
            if (track != null)
            {
                Vm.SelectedTrack = track;
            }
            Vm.Notifier.Announce($"Selected clip: {clip.Name}");
            e.Handled = true;
        }
    }

    private void TimelineTrack_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || sender is not FrameworkElement element) return;
        var pos = e.GetPosition(element);
        double zoom = Math.Max(1.0, Vm.ZoomLevel);
        double seconds = Math.Max(0.0, pos.X / zoom);
        Vm.SeekTo(TimeSpan.FromSeconds(seconds));
        if (element.DataContext is Track track)
        {
            Vm.SelectedTrack = track;
        }
    }

    public void ToggleFullScreen()
    {
        if (!_isFullScreen)
        {
            EnterFullScreen();
        }
        else
        {
            ExitFullScreen();
        }
    }

    public void EnterFullScreen()
    {
        if (_isFullScreen) return;

        _previousWindowState = WindowState;
        _previousWindowStyle = WindowStyle;
        _previousResizeMode = ResizeMode;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;

        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
        }
        WindowState = WindowState.Maximized;

        _isFullScreen = true;
        Vm.IsFullScreen = true;
        Vm.Notifier.Announce("Full screen mode enabled. Press F11 or Esc to exit full screen.");
    }

    public void ExitFullScreen()
    {
        if (!_isFullScreen) return;

        WindowStyle = _previousWindowStyle;
        ResizeMode = _previousResizeMode;
        if (_previousWindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = _previousWindowState;
        }

        _isFullScreen = false;
        Vm.IsFullScreen = false;
        Vm.Notifier.Announce("Full screen mode disabled.");
    }

    private void ShowHelp_Click(object sender, RoutedEventArgs e) => ShowHelp();

    private void ShowHelp()
    {
        if (_helpWindow != null)
        {
            _helpWindow.Activate();
            return;
        }

        _focusBeforeHelp = Keyboard.FocusedElement;
        Vm.Notifier.Announce("Help opened. Press Escape to close Help.");

        var help = new HelpWindow { Owner = this };
        _helpWindow = help;
        help.Closed += (s, args) =>
        {
            _helpWindow = null;
            Vm.Notifier.Announce("Help closed.");
            Activate();
            if (_focusBeforeHelp != null)
            {
                Keyboard.Focus(_focusBeforeHelp);
                _focusBeforeHelp = null;
            }
        };
        help.Show();
    }

    private void PreviewContainer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        PreviewContainer.Focus();
        if (e.ClickCount == 2)
        {
            ToggleFullScreen();
            e.Handled = true;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Global F11 Full Screen shortcut - works anywhere across the entire application
        if (e.Key == Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
            return;
        }

        // Global F1 Help shortcut - works anywhere across the entire application, including text fields
        if (e.Key == Key.F1)
        {
            ShowHelp();
            e.Handled = true;
            return;
        }

        // Allow text fields to receive all typing, navigation, and Ctrl editing shortcuts without interception
        if (IsFocusedElementMatching(e.OriginalSource, c => c is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox))
        {
            if (e.Key == Key.Escape && _isFullScreen)
            {
                ExitFullScreen();
                e.Handled = true;
                return;
            }
            base.OnPreviewKeyDown(e);
            return;
        }

        // Global Ctrl shortcuts (work everywhere except while a text field has focus)
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.N:
                    Vm.NewProject();
                    e.Handled = true;
                    return;
                case Key.O:
                    OpenProject_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.I:
                    ImportMedia_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.S:
                    SaveProject_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.E:
                    Export_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.M:
                    AddMusicAtPlayhead_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.B:
                    ImportBackgroundMusic_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.Z:
                    Vm.Undo();
                    e.Handled = true;
                    return;
                case Key.Y:
                    Vm.Redo();
                    e.Handled = true;
                    return;
                case Key.R:
                    Vm.RotateSelectedClip();
                    e.Handled = true;
                    return;
                case Key.P:
                    Vm.DecreasePreviewAroundCutSeconds();
                    e.Handled = true;
                    return;
                case Key.Space:
                    Vm.TogglePlayPause();
                    e.Handled = true;
                    return;
                case Key.Left:
                    _ = Vm.JumpToPreviousSpeechAsync();
                    e.Handled = true;
                    return;
                case Key.Right:
                    _ = Vm.JumpToNextSpeechAsync();
                    e.Handled = true;
                    return;
            }
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.M)
        {
            Vm.ToggleMuteAudioTrack();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.B)
        {
            Vm.AnnounceBackgroundMusicStatus();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.O)
        {
            Vm.AnnounceProjectOverview();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.P)
        {
            Vm.AnnounceCurrentPosition();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.T)
        {
            _ = Vm.TrimToSilenceAsync();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (IsFocusedElementMatching(e.OriginalSource, c => c is ComboBox cb && cb.IsDropDownOpen))
            {
                base.OnPreviewKeyDown(e);
                return;
            }

            if (Vm.IsProjectOverviewSpeaking)
            {
                Vm.StopProjectOverview();
                e.Handled = true;
                return;
            }

            if (Vm.IsUpdateNotificationVisible)
            {
                Vm.CloseUpdateNotification();
                e.Handled = true;
                return;
            }

            if (_isFullScreen)
            {
                ExitFullScreen();
                e.Handled = true;
                return;
            }
        }

        // Let Selector/ItemsControl controls (ListBox, ListView, ComboBox, Menu, etc.) handle arrow navigation, Space/Enter, and type-ahead
        if (IsFocusedElementMatching(e.OriginalSource, IsListOrSelectionControl))
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        // Let any control that handles the key itself (ButtonBase, Slider, TabItem, Hyperlink, ScrollViewer) process it
        if (ControlHandlesKey(e.OriginalSource, e.Key))
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                Vm.TogglePlayPause();
                e.Handled = true;
                return;

            case Key.Return when Keyboard.Modifiers == ModifierKeys.None:
                Vm.TogglePlayPause();
                e.Handled = true;
                return;

            case Key.K when Keyboard.Modifiers == ModifierKeys.None:
                Vm.TogglePlayPause();
                e.Handled = true;
                return;

            case Key.P when Keyboard.Modifiers == ModifierKeys.None:
                Vm.TogglePreviewAroundCut();
                e.Handled = true;
                return;

            case Key.P when Keyboard.Modifiers == ModifierKeys.Shift:
                Vm.IncreasePreviewAroundCutSeconds();
                e.Handled = true;
                return;

            case Key.J when Keyboard.Modifiers == ModifierKeys.None:
                Vm.StepBackward();
                e.Handled = true;
                return;

            case Key.L when Keyboard.Modifiers == ModifierKeys.None:
                Vm.StepForward();
                e.Handled = true;
                return;

            case Key.Left when Keyboard.Modifiers == ModifierKeys.None:
                Vm.StepBackward();
                e.Handled = true;
                return;

            case Key.Right when Keyboard.Modifiers == ModifierKeys.None:
                Vm.StepForward();
                e.Handled = true;
                return;

            case Key.Home when Keyboard.Modifiers == ModifierKeys.None:
                Vm.JumpToStart();
                e.Handled = true;
                return;

            case Key.End when Keyboard.Modifiers == ModifierKeys.None:
                Vm.JumpToEnd();
                e.Handled = true;
                return;

            case Key.S when Keyboard.Modifiers == ModifierKeys.None:
                Vm.SplitAtPlayhead();
                e.Handled = true;
                return;

            case Key.I when Keyboard.Modifiers == ModifierKeys.None:
                Vm.TrimStartAtPlayhead();
                e.Handled = true;
                return;

            case Key.O when Keyboard.Modifiers == ModifierKeys.None:
                Vm.TrimEndAtPlayhead();
                e.Handled = true;
                return;

            case Key.N when Keyboard.Modifiers == ModifierKeys.None:
                Vm.ToggleSnapping();
                e.Handled = true;
                return;

            case Key.Delete when Keyboard.Modifiers == ModifierKeys.None:
                Vm.DeleteSelectedClip();
                e.Handled = true;
                return;

            case Key.M when Keyboard.Modifiers == ModifierKeys.None:
                Vm.AddMarkerAtPlayhead();
                e.Handled = true;
                return;
        }

        base.OnPreviewKeyDown(e);
    }

    private static bool IsListOrSelectionControl(DependencyObject element)
    {
        return element is ListBox
            or ListView
            or ComboBox
            or ListBoxItem
            or ComboBoxItem
            or System.Windows.Controls.Primitives.MenuBase
            or MenuItem
            or TabItem
            || (element is System.Windows.Controls.Primitives.Selector && element is not TabControl)
            || (element is ItemsControl ic && ic is not TabControl && ic.Focusable);
    }

    private static bool ControlHandlesKey(object? originalSource, Key key)
    {
        if (key is Key.Space or Key.Return)
        {
            return IsFocusedElementMatching(originalSource, c =>
                c is System.Windows.Controls.Primitives.ButtonBase
                or System.Windows.Documents.Hyperlink
                or MenuItem
                or TabItem);
        }

        if (key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            return IsFocusedElementMatching(originalSource, c =>
                c is System.Windows.Controls.Primitives.RangeBase
                or System.Windows.Controls.Primitives.ScrollBar
                or GridSplitter
                or TabItem)
                || Keyboard.FocusedElement is ScrollViewer;
        }

        return false;
    }

    private static bool IsFocusedElementMatching(object? originalSource, Func<DependencyObject, bool> predicate)
    {
        return HasAncestorMatching(Keyboard.FocusedElement as DependencyObject, predicate) ||
               HasAncestorMatching(originalSource as DependencyObject, predicate);
    }

    private static bool HasAncestorMatching(DependencyObject? source, Func<DependencyObject, bool> predicate)
    {
        var current = source;
        while (current != null)
        {
            if (predicate(current))
            {
                return true;
            }
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }
}
