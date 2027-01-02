using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutCraft.Core.Accessibility;
using CutCraft.Core.Commands;
using CutCraft.Core.Diagnostics;
using CutCraft.Core.Models;
using CutCraft.Core.Serialization;
using CutCraft.Core.Subtitles;
using CutCraft.Core.Timeline;
using CutCraft.Core.Updates;
using CutCraft.Media;
using CutCraft.Media.Analysis;
using CutCraft.Media.Audio;
using CutCraft.Media.Export;
using CutCraft.Media.Proxy;

namespace CutCraft.Wpf.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly TimelineEngine _timelineEngine = new();
    private readonly IMediaAnalyzer _mediaAnalyzer = new FFprobeMediaAnalyzer();
    private readonly IMediaExporter _mediaExporter = new FFmpegProcessExporter();
    private readonly IAudioCueService _audioCues = new SystemAudioCueService();
    private readonly IProxyMediaService _proxyService = new FFmpegProxyMediaService();
    private readonly ISpeechSegmentDetector _speechDetector = new SilenceDetector();
    private readonly UpdateManager _updateManager = new();

    public IProxyMediaService ProxyMediaService => _proxyService;
    public ISpeechSegmentDetector SpeechDetector => _speechDetector;
    public AutosaveService AutosaveService { get; } = new();

    private bool _announcingProjectOverview;
    public bool IsProjectOverviewSpeaking { get; private set; }
    public event EventHandler? ProjectOverviewStopped;

    public Func<string, CutCraft.Wpf.Views.SaveChangesDecision>? ConfirmSaveChangesCallback { get; set; }
    public Func<string?>? RequestSaveFilePathCallback { get; set; }

    private readonly DispatcherTimer _playbackTimer;
    private readonly Stopwatch _playbackStopwatch = new();
    private TimeSpan _playbackStartTime = TimeSpan.Zero;
    private TimeSpan _cutPreviewStart = TimeSpan.Zero;
    private TimeSpan _cutPreviewEnd = TimeSpan.Zero;
    private TimeSpan _cutPreviewPosition = TimeSpan.Zero;

    public bool IsPreviewingAroundCut { get; private set; }
    public TimeSpan EffectivePreviewPosition => IsPreviewingAroundCut ? _cutPreviewPosition : PlayheadPosition;

    [ObservableProperty]
    private Project _currentProject = Project.CreateDefault("My First Video");

    partial void OnCurrentProjectChanging(Project value)
    {
        DetachProjectTrackListeners(_currentProject);
    }

    partial void OnCurrentProjectChanged(Project value)
    {
        AttachProjectTrackListeners(value);
        OnPropertyChanged(nameof(IsMasterMuted));
        OnPropertyChanged(nameof(MasterVolume));
        SyncBackgroundMusicEditorFields();
        NotifyBackgroundMusicPropertiesChanged();
    }

    [ObservableProperty]
    private string? _currentProjectFilePath;

    [ObservableProperty]
    private TimeSpan _playheadPosition = TimeSpan.Zero;

    [ObservableProperty]
    private string _currentTimecode = "00:00:00;00";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedClip))]
    private Clip? _selectedClip;

    public bool HasSelectedClip => SelectedClip != null;

    private bool _syncingTransitionSelection;

    public TransitionType SelectedTransitionType
    {
        get => SelectedClip?.TransitionIn?.Type ?? TransitionType.None;
        set
        {
            if (_syncingTransitionSelection || SelectedClip == null) return;
            if ((SelectedClip.TransitionIn?.Type ?? TransitionType.None) == value) return;
            ApplyTransition(value);
            OnPropertyChanged(nameof(SelectedTransitionType));
        }
    }

    partial void OnSelectedClipChanging(Clip? value)
    {
        if (_selectedClip != null)
        {
            _selectedClip.PropertyChanged -= SelectedClip_PropertyChanged;
        }
    }

    partial void OnSelectedClipChanged(Clip? value)
    {
        if (value != null)
        {
            value.PropertyChanged += SelectedClip_PropertyChanged;
        }
        _syncingTransitionSelection = true;
        OnPropertyChanged(nameof(SelectedTransitionType));
        _syncingTransitionSelection = false;
    }

    private void SelectedClip_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Clip.Name) or nameof(Clip.Speed) or nameof(Clip.Volume) or nameof(Clip.IsMuted)
            or nameof(Clip.AudioFadeIn) or nameof(Clip.AudioFadeOut) or nameof(Clip.PanZoom)
            or nameof(Clip.Scale) or nameof(Clip.PositionX) or nameof(Clip.PositionY)
            or nameof(Clip.Rotation) or nameof(Clip.FlipHorizontal) or nameof(Clip.FlipVertical)
            or nameof(Clip.TransitionIn) or nameof(Clip.TransitionOut) or nameof(Clip.InPoint)
            or nameof(Clip.OutPoint) or nameof(Clip.TimelineStart))
        {
            CurrentProject.IsDirty = true;
        }

        if (e.PropertyName is nameof(Clip.TimelineDuration) or nameof(Clip.TimelineEnd) or nameof(Clip.TimelineStart) or nameof(Clip.Speed))
        {
            RefreshProjectTimelineState();
        }
        else if (e.PropertyName is nameof(Clip.Volume) or nameof(Clip.IsMuted) or nameof(Clip.AudioFadeIn) or nameof(Clip.AudioFadeOut))
        {
            UpdatePlaybackState(IsPlaying);
            if (sender is Clip clip)
            {
                if (e.PropertyName == nameof(Clip.Volume))
                {
                    CrashLogger.LogInfo($"[Audio] Clip '{clip.Name}' volume changed to {clip.Volume:P0}");
                    Notifier.AnnounceVolumeChanged(clip.Name, clip.Volume);
                }
                else if (e.PropertyName == nameof(Clip.IsMuted))
                {
                    CrashLogger.LogInfo($"[Audio] Clip '{clip.Name}' IsMuted changed to {clip.IsMuted}");
                    Notifier.AnnounceMuteChanged(clip.Name, clip.IsMuted);
                }
            }
        }
        else if (e.PropertyName is nameof(Clip.TransitionIn))
        {
            _syncingTransitionSelection = true;
            OnPropertyChanged(nameof(SelectedTransitionType));
            _syncingTransitionSelection = false;
        }
    }

    [ObservableProperty]
    private Track? _selectedTrack;

    [ObservableProperty]
    private MediaAsset? _selectedAsset;

    [ObservableProperty]
    private CaptionItem? _selectedCaption;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private string _playPauseButtonText = "▶ Play";

    [ObservableProperty]
    private string _playPauseAccessibleName = "Play (Space)";

    [ObservableProperty]
    private string? _activeVideoPath;

    [ObservableProperty]
    private TimeSpan _activeVideoPosition = TimeSpan.Zero;

    [ObservableProperty]
    private double _activeVideoSpeed = 1.0;

    [ObservableProperty]
    private bool _hasActiveVideo;

    [ObservableProperty]
    private string? _activeAudioPath;

    [ObservableProperty]
    private TimeSpan _activeAudioPosition = TimeSpan.Zero;

    [ObservableProperty]
    private double _activeAudioVolume = 1.0;

    [ObservableProperty]
    private bool _activeAudioIsMuted;

    [ObservableProperty]
    private double _activeAudioSpeed = 1.0;

    [ObservableProperty]
    private string? _activeBackgroundMusicPath;

    [ObservableProperty]
    private TimeSpan _activeBackgroundMusicPosition = TimeSpan.Zero;

    [ObservableProperty]
    private double _activeBackgroundMusicVolume = 1.0;

    [ObservableProperty]
    private bool _activeBackgroundMusicIsMuted = true;

    [ObservableProperty]
    private double _activeBackgroundMusicSpeed = 1.0;

    public BackgroundMusic? CurrentBackgroundMusic => CurrentProject.BackgroundMusic;
    public bool HasBackgroundMusic => CurrentProject.BackgroundMusic != null;

    public string BackgroundMusicAccessibleSummary =>
        TimelineAccessibilityNotifier.FormatBackgroundMusicSummary(CurrentProject.BackgroundMusic, CurrentProject.ContentDuration);

    public string BackgroundMusicTailNotice
    {
        get
        {
            var bg = CurrentProject.BackgroundMusic;
            if (bg == null) return string.Empty;
            var contentDur = CurrentProject.ContentDuration;
            if (contentDur <= TimeSpan.Zero) return string.Empty;
            if (bg.TimelineStart >= contentDur)
                return "Music starts after the video ends (silent during video).";
            if (bg.TimelineEnd < contentDur)
                return $"Video is longer than music by {(contentDur - bg.TimelineEnd).TotalSeconds:F1}s — remaining tail stays silent.";
            if (bg.TimelineEnd > contentDur)
                return $"Music extends past video end — playback and export stop/fade at {contentDur.TotalSeconds:F1}s.";
            return "Music matches project video length.";
        }
    }

    [ObservableProperty]
    private double _backgroundMusicEditorStartSeconds;

    [ObservableProperty]
    private double _backgroundMusicEditorInSeconds;

    [ObservableProperty]
    private double _backgroundMusicEditorOutSeconds;

    private BackgroundMusic? _attachedBackgroundMusic;
    private bool _suppressBackgroundMusicPropertyAnnouncement;

    public bool IsMasterMuted
    {
        get => CurrentProject.IsMasterMuted;
        set
        {
            if (CurrentProject.IsMasterMuted != value)
            {
                CurrentProject.IsMasterMuted = value;
                OnPropertyChanged(nameof(IsMasterMuted));
            }
        }
    }

    public double MasterVolume
    {
        get => CurrentProject.MasterVolume;
        set
        {
            var clamped = Math.Clamp(Math.Round(value * 100.0) / 100.0, 0.0, 1.0);
            if (Math.Abs(CurrentProject.MasterVolume - clamped) < 0.001) return;
            CurrentProject.MasterVolume = clamped;
            CurrentProject.IsDirty = true;
            OnPropertyChanged(nameof(MasterVolume));
            UpdatePlaybackState(IsPlaying);
            CrashLogger.LogInfo($"[Audio] Master volume changed to {clamped:P0} (IsMasterMuted={IsMasterMuted})");
            Notifier.AnnounceVolumeChanged("Master", clamped);
        }
    }

    public BackgroundMusicFadeSpeed BackgroundMusicFadeInSpeed
    {
        get => BackgroundMusic.SecondsToFadeSpeed(CurrentProject.BackgroundMusic?.FadeInSeconds ?? BackgroundMusic.MediumFadeSeconds);
        set => ApplyBackgroundMusicFadeSpeed(isFadeIn: true, value);
    }

    public BackgroundMusicFadeSpeed BackgroundMusicFadeOutSpeed
    {
        get => BackgroundMusic.SecondsToFadeSpeed(CurrentProject.BackgroundMusic?.FadeOutSeconds ?? BackgroundMusic.MediumFadeSeconds);
        set => ApplyBackgroundMusicFadeSpeed(isFadeIn: false, value);
    }

    private void ApplyBackgroundMusicFadeSpeed(bool isFadeIn, BackgroundMusicFadeSpeed speed)
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null) return;

        double targetSeconds = BackgroundMusic.FadeSpeedToSeconds(speed);
        double currentSeconds = isFadeIn ? bg.FadeInSeconds : bg.FadeOutSeconds;
        if (Math.Abs(currentSeconds - targetSeconds) < 0.01) return;

        double fadeIn = isFadeIn ? targetSeconds : bg.FadeInSeconds;
        double fadeOut = isFadeIn ? bg.FadeOutSeconds : targetSeconds;
        string edge = isFadeIn ? "fade in" : "fade out";
        string speedName = BackgroundMusic.FadeSpeedToDisplayName(speed);
        string announcement = $"Background music '{bg.Name}' {edge} set to {speedName} ({targetSeconds:F1} seconds).";

        ExecuteBackgroundMusicCommand(new SetBackgroundMusicFadeCommand(bg, fadeIn, fadeOut, announcement));
        OnPropertyChanged(isFadeIn ? nameof(BackgroundMusicFadeInSpeed) : nameof(BackgroundMusicFadeOutSpeed));
    }

    [ObservableProperty]
    private string _previewOverlayMessage = "CutCraft Video Preview Screen";

    [ObservableProperty]
    private string _activeCaptionText = "";

    [ObservableProperty]
    private Visibility _activeCaptionVisibility = Visibility.Collapsed;

    [ObservableProperty]
    private CaptionStylePreset _activeCaptionStyle = CaptionStylePreset.Default;

    [ObservableProperty]
    private string _activeCaptionSpeaker = "";

    // Full Screen mode properties and events
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullScreenButtonText))]
    [NotifyPropertyChangedFor(nameof(FullScreenButtonTooltip))]
    private bool _isFullScreen;

    public string FullScreenButtonText => IsFullScreen ? "🗗 Exit Full Screen" : "⛶ Full Screen";
    public string FullScreenButtonTooltip => IsFullScreen ? "Exit Full Screen (F11 or Esc)" : "Enter Full Screen (F11)";

    public event EventHandler? ToggleFullScreenRequested;
    public event EventHandler? ExitFullScreenRequested;

    // Subtitle Editor form properties
    [ObservableProperty]
    private string _captionEditorText = "";

    [ObservableProperty]
    private string _captionEditorSpeaker = "";

    [ObservableProperty]
    private double _captionEditorStartSeconds;

    [ObservableProperty]
    private double _captionEditorEndSeconds;

    [ObservableProperty]
    private CaptionStylePreset _captionEditorStyle = CaptionStylePreset.Default;

    [ObservableProperty]
    private string _subtitleValidationSummary = "";

    [ObservableProperty]
    private bool _hasSelectedCaption;

    // Text Overlay / Title Card observables
    [ObservableProperty]
    private TextOverlay? _selectedOverlay;

    [ObservableProperty]
    private bool _hasSelectedOverlay;

    // Active Preview Overlay state
    [ObservableProperty]
    private TextOverlay? _activeOverlay;

    [ObservableProperty]
    private string _activeOverlayText = "";

    [ObservableProperty]
    private string? _activeOverlaySubtitle;

    [ObservableProperty]
    private TitleCardStyle _activeOverlayStyle = TitleCardStyle.Custom;

    [ObservableProperty]
    private string _activeOverlayFont = "Segoe UI";

    [ObservableProperty]
    private double _activeOverlayFontSize = 48.0;

    [ObservableProperty]
    private string _activeOverlayColor = "#FFFFFFFF";

    [ObservableProperty]
    private string? _activeOverlayBackground;

    [ObservableProperty]
    private string? _activeOverlayBorder;

    [ObservableProperty]
    private int _activeOverlayBorderWidth;

    [ObservableProperty]
    private string? _activeOverlayShadowColor;

    [ObservableProperty]
    private int _activeOverlayShadowDepth;

    [ObservableProperty]
    private OverlayAlignment _activeOverlayAlignment = OverlayAlignment.Center;

    [ObservableProperty]
    private VerticalAlignment _activeOverlayVerticalAlignment = VerticalAlignment.Center;

    [ObservableProperty]
    private HorizontalAlignment _activeOverlayHorizontalAlignment = HorizontalAlignment.Center;

    [ObservableProperty]
    private double _activeOverlayPosX = 0.5;

    [ObservableProperty]
    private double _activeOverlayPosY = 0.5;

    [ObservableProperty]
    private Visibility _activeOverlayVisibility = Visibility.Collapsed;

    [ObservableProperty]
    private double _activeOverlayOpacity = 1.0;

    [ObservableProperty]
    private double _activeOverlayTranslateX = 0.0;

    [ObservableProperty]
    private double _activeOverlayTranslateY = 0.0;

    [ObservableProperty]
    private double _activeOverlayScale = 1.0;

    // Overlay Editor form properties
    [ObservableProperty]
    private string _overlayEditorText = "";

    [ObservableProperty]
    private string _overlayEditorSubtitle = "";

    [ObservableProperty]
    private string _overlayEditorFont = "Segoe UI";

    [ObservableProperty]
    private double _overlayEditorFontSize = 48.0;

    [ObservableProperty]
    private string _overlayEditorColor = "#FFFFFFFF";

    [ObservableProperty]
    private string _overlayEditorBackground = "#CC111827";

    [ObservableProperty]
    private TitleCardStyle _overlayEditorStyle = TitleCardStyle.Custom;

    [ObservableProperty]
    private TextAnimationType _overlayEditorAnimation = TextAnimationType.Fade;

    [ObservableProperty]
    private double _overlayEditorAnimationDuration = 0.6;

    [ObservableProperty]
    private double _overlayEditorStartSeconds;

    [ObservableProperty]
    private double _overlayEditorDurationSeconds = 4.0;

    [ObservableProperty]
    private OverlayAlignment _overlayEditorAlignment = OverlayAlignment.Center;

    [ObservableProperty]
    private double _overlayEditorPosX = 0.5;

    [ObservableProperty]
    private double _overlayEditorPosY = 0.5;

    [ObservableProperty]
    private bool _overlayEditorIsBold;

    [ObservableProperty]
    private bool _overlayEditorIsItalic;

    [ObservableProperty]
    private string _overlayEditorBorderColor = "";

    [ObservableProperty]
    private int _overlayEditorBorderWidth;

    partial void OnSelectedCaptionChanged(CaptionItem? value)
    {
        HasSelectedCaption = value != null;
        if (value != null)
        {
            CaptionEditorText = value.Text ?? "";
            CaptionEditorSpeaker = value.Speaker ?? "";
            CaptionEditorStartSeconds = value.StartTime.TotalSeconds;
            CaptionEditorEndSeconds = value.EndTime.TotalSeconds;
            CaptionEditorStyle = value.StylePreset;
        }
    }

    partial void OnSelectedOverlayChanged(TextOverlay? value)
    {
        HasSelectedOverlay = value != null;
        if (value != null)
        {
            OverlayEditorText = value.Text ?? "";
            OverlayEditorSubtitle = value.SubtitleText ?? "";
            OverlayEditorFont = value.FontName ?? "Segoe UI";
            OverlayEditorFontSize = value.FontSize;
            OverlayEditorColor = value.ColorHex ?? "#FFFFFFFF";
            OverlayEditorBackground = value.BackgroundColorHex ?? "";
            OverlayEditorStyle = value.Style;
            OverlayEditorAnimation = value.Animation;
            OverlayEditorAnimationDuration = value.AnimationDuration;
            OverlayEditorStartSeconds = value.StartTime.TotalSeconds;
            OverlayEditorDurationSeconds = value.Duration.TotalSeconds;
            OverlayEditorAlignment = value.Alignment;
            OverlayEditorPosX = value.PositionX;
            OverlayEditorPosY = value.PositionY;
            OverlayEditorIsBold = value.IsBold;
            OverlayEditorIsItalic = value.IsItalic;
            OverlayEditorBorderColor = value.BorderColorHex ?? "";
            OverlayEditorBorderWidth = value.BorderWidth;
        }
    }

    [ObservableProperty]
    private string _appVersionDisplay = $"v{UpdateManager.CurrentVersionString}";

    [ObservableProperty]
    private string _updateButtonText = "🔄 Check Updates";

    [ObservableProperty]
    private string _updateButtonAccessibleText = "Check for CutCraft updates";

    // User persistent settings
    public UserSettings Settings { get; } = UserSettings.Load();

    [ObservableProperty]
    private bool _isAutoCheckUpdatesEnabled = true;

    [ObservableProperty]
    private bool _isAutoCheckUpdatesDisabled = false;

    // Accessible Update Notification UI State
    [ObservableProperty]
    private bool _isUpdateNotificationVisible = false;

    [ObservableProperty]
    private Visibility _updateNotificationVisibility = Visibility.Collapsed;

    [ObservableProperty]
    private Visibility _updateActionButtonsVisibility = Visibility.Collapsed;

    [ObservableProperty]
    private Visibility _upToDateOrErrorDismissVisibility = Visibility.Collapsed;

    [ObservableProperty]
    private Visibility _downloadProgressVisibility = Visibility.Collapsed;

    [ObservableProperty]
    private string _updateNotificationTitle = "";

    [ObservableProperty]
    private string _updateNotificationMessage = "";

    [ObservableProperty]
    private string _installedVersionDisplay = UpdateManager.CurrentVersionString;

    [ObservableProperty]
    private string _latestVersionDisplay = UpdateManager.CurrentVersionString;

    [ObservableProperty]
    private bool _isDownloadingUpdate = false;

    [ObservableProperty]
    private double _downloadProgressPercent = 0.0;

    [ObservableProperty]
    private string _downloadProgressText = "";

    [ObservableProperty]
    private double _playbackSpeed = 1.0;

    [ObservableProperty]
    private double _zoomLevel = 100.0; // pixels per second

    [ObservableProperty]
    private string _accessibilityStatus = "Ready. Press F1 for keyboard shortcuts.";

    [ObservableProperty]
    private bool _isExporting;

    [ObservableProperty]
    private double _exportProgress;

    [ObservableProperty]
    private bool _isSnappingEnabled = true;

    [ObservableProperty]
    private bool _isRippleEditEnabled = false;

    [ObservableProperty]
    private string _rippleModeButtonText = "🌊 Ripple: OFF";

    partial void OnIsRippleEditEnabledChanged(bool value)
    {
        RippleModeButtonText = value ? "🌊 Ripple: ON" : "🌊 Ripple: OFF";
    }

    public double PlayheadSeconds
    {
        get => PlayheadPosition.TotalSeconds;
        set
        {
            if (Math.Abs(value - PlayheadPosition.TotalSeconds) < 0.001) return;
            var before = PlayheadPosition;
            SeekTo(TimeSpan.FromSeconds(Math.Max(0, value)));
            if (PlayheadPosition == TimeSpan.Zero && value <= 0)
            {
                Notifier.Announce($"Start of timeline. Position {TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate)}.");
            }
            else if (CurrentProject.Duration > TimeSpan.Zero && PlayheadPosition >= CurrentProject.Duration && value >= CurrentProject.Duration.TotalSeconds)
            {
                Notifier.Announce($"End of timeline. Position {TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate)}.");
            }
            else if (PlayheadPosition != before)
            {
                Notifier.AnnouncePlayheadMoved(PlayheadPosition, GetActiveClipAtPlayhead(), CurrentProject.FrameRate);
            }
        }
    }

    public CommandManager CommandManager { get; } = new();
    public TimelineAccessibilityNotifier Notifier { get; }

    public event Action<string?, TimeSpan, bool>? PreviewStateChanged;
    public event Action<string?, TimeSpan, bool>? AudioPreviewStateChanged;
    public event Action<string?, TimeSpan, bool>? BackgroundMusicPreviewStateChanged;

    public MainViewModel()
    {
        Notifier = new TimelineAccessibilityNotifier();
        Notifier.SpokenMessageGenerated += (s, msg) =>
        {
            if (!_announcingProjectOverview)
            {
                IsProjectOverviewSpeaking = false;
            }
            AccessibilityStatus = msg;
        };
        CommandManager.AccessibilityNotification += (s, msg) =>
        {
            if (!string.IsNullOrWhiteSpace(msg))
            {
                AccessibilityStatus = msg;
            }
        };
        CommandManager.CommandExecuted += (_, e) =>
        {
            if (e.Command.CanUndo)
            {
                CurrentProject.IsDirty = true;
            }
        };
        CommandManager.UndoPerformed += (_, _) => CurrentProject.IsDirty = true;
        CommandManager.RedoPerformed += (_, _) => CurrentProject.IsDirty = true;

        AttachProjectTrackListeners(CurrentProject);
        SelectedTrack = CurrentProject.Tracks.FirstOrDefault();

        // Initialize startup update checking setting from persistent user preferences
        IsAutoCheckUpdatesEnabled = Settings.AutoCheckUpdatesOnStartup;
        IsAutoCheckUpdatesDisabled = !Settings.AutoCheckUpdatesOnStartup;

        _playbackTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(20) // ~50fps smooth playhead & preview sync
        };
        _playbackTimer.Tick += PlaybackTimer_Tick;

        UpdatePlaybackState(false);
    }

    internal void PlaybackTimer_Tick(object? sender, EventArgs e)
    {
        TickPlaybackAt(_playbackStopwatch.Elapsed);
    }

    internal void TickPlaybackAt(TimeSpan elapsed)
    {
        if (!IsPlaying) return;

        var scaledElapsed = TimeSpan.FromSeconds(elapsed.TotalSeconds * PlaybackSpeed);
        var newPosition = _playbackStartTime + scaledElapsed;

        if (IsPreviewingAroundCut)
        {
            if (newPosition >= _cutPreviewEnd)
            {
                StopPreviewAroundCut();
                return;
            }

            _cutPreviewPosition = newPosition;
            UpdatePlaybackState(true);
            return;
        }

        if (CurrentProject.Duration > TimeSpan.Zero && newPosition >= CurrentProject.Duration)
        {
            PlayheadPosition = CurrentProject.Duration;
            CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
            OnPropertyChanged(nameof(PlayheadSeconds));
            PausePlayback();
            Notifier.Announce("Reached end of timeline.");
            return;
        }

        PlayheadPosition = newPosition;
        CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
        OnPropertyChanged(nameof(PlayheadSeconds));

        UpdatePlaybackState(true);
    }

    [RelayCommand]
    public void TogglePreviewAroundCut()
    {
        if (IsPreviewingAroundCut)
        {
            StopPreviewAroundCut();
        }
        else
        {
            StartPreviewAroundCut();
        }
    }

    public void StartPreviewAroundCut()
    {
        if (CurrentProject.Duration <= TimeSpan.Zero)
        {
            Notifier.Announce("Timeline is empty. Nothing to preview.");
            return;
        }

        var previewSeconds = UserSettings.ClampPreviewAroundCutSeconds(Settings.PreviewAroundCutSeconds);
        var previewRoll = TimeSpan.FromSeconds(previewSeconds);
        var (start, end) = TimelineEngine.ComputePreviewWindow(
            PlayheadPosition,
            CurrentProject.Duration,
            preRoll: previewRoll,
            postRoll: previewRoll);
        if (end <= start)
        {
            Notifier.Announce("Timeline is empty. Nothing to preview.");
            return;
        }

        if (IsPlaying && !IsPreviewingAroundCut)
        {
            _playbackStopwatch.Stop();
            _playbackTimer.Stop();
            IsPlaying = false;
        }

        _cutPreviewStart = start;
        _cutPreviewEnd = end;
        _cutPreviewPosition = start;
        IsPreviewingAroundCut = true;

        IsPlaying = true;
        PlayPauseButtonText = "⏸ Pause";
        PlayPauseAccessibleName = "Pause (Space)";
        _playbackStartTime = start;
        _playbackStopwatch.Restart();
        _playbackTimer.Start();

        UpdatePlaybackState(true);
        CrashLogger.LogInfo($"[PreviewCut] Playing window {start:hh\\:mm\\:ss\\.ff} to {end:hh\\:mm\\:ss\\.ff} (Playhead pinned at {PlayheadPosition:hh\\:mm\\:ss\\.ff})");
        Notifier.Announce($"Playing preview from {TimelineEngine.FormatTimecode(start, CurrentProject.FrameRate)} to {TimelineEngine.FormatTimecode(end, CurrentProject.FrameRate)}.");
    }

    public void StopPreviewAroundCut()
    {
        if (!IsPreviewingAroundCut) return;

        IsPreviewingAroundCut = false;
        IsPlaying = false;
        PlayPauseButtonText = "▶ Play";
        PlayPauseAccessibleName = "Play (Space)";
        _playbackStopwatch.Stop();
        _playbackTimer.Stop();

        UpdatePlaybackState(false);
        CrashLogger.LogInfo($"[PreviewCut] Stopped (Playhead remains at {PlayheadPosition:hh\\:mm\\:ss\\.ff})");
        Notifier.Announce("Preview stopped.");
    }

    [RelayCommand]
    public void IncreasePreviewAroundCutSeconds()
    {
        AdjustPreviewAroundCutSeconds(1);
    }

    [RelayCommand]
    public void DecreasePreviewAroundCutSeconds()
    {
        AdjustPreviewAroundCutSeconds(-1);
    }

    private void AdjustPreviewAroundCutSeconds(double delta)
    {
        var updated = UserSettings.ClampPreviewAroundCutSeconds(Settings.PreviewAroundCutSeconds + delta);
        Settings.PreviewAroundCutSeconds = updated;
        Settings.Save();
        var formatted = updated.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        var unit = Math.Abs(updated - 1.0) < 1e-9 ? "second" : "seconds";
        Notifier.Announce($"Preview window {formatted} {unit} either side");
    }

    [RelayCommand]
    public void ToggleFullScreen()
    {
        ToggleFullScreenRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    public void ExitFullScreen()
    {
        ExitFullScreenRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    public void TogglePlayPause()
    {
        if (IsPlaying)
        {
            PausePlayback();
        }
        else
        {
            StartPlayback();
        }
    }

    public void StartPlayback()
    {
        if (CurrentProject.Duration <= TimeSpan.Zero)
        {
            Notifier.Announce("Timeline is empty. Import media to begin.");
            PreviewOverlayMessage = "CutCraft Video Preview Screen (Import media to begin)";
            return;
        }

        if (IsPreviewingAroundCut)
        {
            IsPreviewingAroundCut = false;
        }

        if (PlayheadPosition >= CurrentProject.Duration)
        {
            PlayheadPosition = TimeSpan.Zero;
            OnPropertyChanged(nameof(PlayheadSeconds));
        }

        IsPlaying = true;
        PlayPauseButtonText = "⏸ Pause";
        PlayPauseAccessibleName = "Pause (Space)";
        _playbackStartTime = PlayheadPosition;
        _playbackStopwatch.Restart();
        _playbackTimer.Start();

        UpdatePlaybackState(true);
        CrashLogger.LogInfo($"[Playback] Playing from {PlayheadPosition:hh\\:mm\\:ss\\.ff} (Duration={CurrentProject.Duration:hh\\:mm\\:ss\\.ff}, Video={ActiveVideoPath ?? "none"}, Audio={ActiveAudioPath ?? "none"})");
        Notifier.Announce("Playing");
    }

    public void PausePlayback()
    {
        if (IsPreviewingAroundCut)
        {
            StopPreviewAroundCut();
            return;
        }

        IsPlaying = false;
        PlayPauseButtonText = "▶ Play";
        PlayPauseAccessibleName = "Play (Space)";
        _playbackStopwatch.Stop();
        _playbackTimer.Stop();

        UpdatePlaybackState(false);
        CrashLogger.LogInfo($"[Playback] Paused at {PlayheadPosition:hh\\:mm\\:ss\\.ff}");
        Notifier.Announce("Paused");
    }

    public void UpdatePlaybackState(bool isPlaying)
    {
        var previewPos = EffectivePreviewPosition;

        // Find active video clip at preview position across unmuted video tracks
        var videoClip = CurrentProject.Tracks
            .Where(t => t.Type == TrackType.Video && !t.IsMuted)
            .SelectMany(t => t.Clips)
            .FirstOrDefault(c => previewPos >= c.TimelineStart && previewPos < c.TimelineEnd);

        // Find active audio clip at preview position across unmuted audio tracks
        var audioTrackAndClip = CurrentProject.Tracks
            .Where(t => t.Type == TrackType.Audio && !t.IsMuted)
            .SelectMany(t => t.Clips.Select(c => (Track: t, Clip: c)))
            .FirstOrDefault(x => previewPos >= x.Clip.TimelineStart && previewPos < x.Clip.TimelineEnd);

        var audioClip = audioTrackAndClip.Clip;
        var audioTrack = audioTrackAndClip.Track;

        if (videoClip != null && !string.IsNullOrEmpty(videoClip.AssetPath))
        {
            HasActiveVideo = true;
            ActiveVideoPath = _proxyService.GetActiveAssetPath(new MediaAsset { FilePath = videoClip.AssetPath, Id = videoClip.AssetId, Type = videoClip.Type });
            var relativeSec = (previewPos - videoClip.TimelineStart).TotalSeconds * videoClip.Speed;
            ActiveVideoPosition = videoClip.InPoint + TimeSpan.FromSeconds(relativeSec);
            ActiveVideoSpeed = Math.Clamp(videoClip.Speed * PlaybackSpeed, 0.1, 8.0);
        }
        else
        {
            HasActiveVideo = false;
            ActiveVideoPath = null;
            ActiveVideoPosition = TimeSpan.Zero;
            ActiveVideoSpeed = 1.0;
            if (audioClip != null)
            {
                PreviewOverlayMessage = $"Audio Track Active: {audioClip.Name}";
            }
            else if (CurrentProject.BackgroundMusic != null &&
                     previewPos >= CurrentProject.BackgroundMusic.TimelineStart &&
                     previewPos < TimelineEngine.GetEffectiveBackgroundMusicEnd(CurrentProject.BackgroundMusic, CurrentProject.ContentDuration))
            {
                PreviewOverlayMessage = $"Background Music Active: {CurrentProject.BackgroundMusic.Name}";
            }
            else
            {
                PreviewOverlayMessage = (CurrentProject.Tracks.Any(t => t.Clips.Count > 0) || CurrentProject.BackgroundMusic != null)
                    ? "No media at current playhead position"
                    : "CutCraft Video Preview Screen (Import media to begin)";
            }
        }

        if (audioClip != null && !string.IsNullOrEmpty(audioClip.AssetPath))
        {
            ActiveAudioPath = audioClip.AssetPath;
            var relAudioSec = (previewPos - audioClip.TimelineStart).TotalSeconds * audioClip.Speed;
            ActiveAudioPosition = audioClip.InPoint + TimeSpan.FromSeconds(relAudioSec);
            ActiveAudioSpeed = Math.Clamp(audioClip.Speed * PlaybackSpeed, 0.1, 8.0);
            var (effectiveVol, effectiveMuted) = TimelineEngine.ComputePreviewAudio(
                audioClip, audioTrack, CurrentProject.MasterVolume, IsMasterMuted, previewPos);
            ActiveAudioIsMuted = effectiveMuted;
            ActiveAudioVolume = effectiveVol;
        }
        else
        {
            ActiveAudioPath = null;
            ActiveAudioPosition = TimeSpan.Zero;
            ActiveAudioSpeed = 1.0;
            ActiveAudioIsMuted = true;
            ActiveAudioVolume = 0.0;
        }

        // Project-wide background music (separate MediaElement & volume envelope)
        var bgMusic = CurrentProject.BackgroundMusic;
        if (bgMusic != null && !string.IsNullOrEmpty(bgMusic.AssetPath))
        {
            var effectiveEnd = TimelineEngine.GetEffectiveBackgroundMusicEnd(bgMusic, CurrentProject.ContentDuration);
            if (previewPos >= bgMusic.TimelineStart && previewPos < effectiveEnd)
            {
                ActiveBackgroundMusicPath = bgMusic.AssetPath;
                var relBgSec = (previewPos - bgMusic.TimelineStart).TotalSeconds;
                ActiveBackgroundMusicPosition = bgMusic.InPoint + TimeSpan.FromSeconds(relBgSec);
                ActiveBackgroundMusicSpeed = Math.Clamp(PlaybackSpeed, 0.1, 8.0);
                var (bgVol, bgMuted) = TimelineEngine.ComputeBackgroundMusicPreviewAudio(
                    bgMusic, CurrentProject.ContentDuration, CurrentProject.MasterVolume, IsMasterMuted, previewPos);
                ActiveBackgroundMusicIsMuted = bgMuted;
                ActiveBackgroundMusicVolume = bgVol;
            }
            else
            {
                ActiveBackgroundMusicPath = null;
                ActiveBackgroundMusicPosition = TimeSpan.Zero;
                ActiveBackgroundMusicSpeed = 1.0;
                ActiveBackgroundMusicIsMuted = true;
                ActiveBackgroundMusicVolume = 0.0;
            }
        }
        else
        {
            ActiveBackgroundMusicPath = null;
            ActiveBackgroundMusicPosition = TimeSpan.Zero;
            ActiveBackgroundMusicSpeed = 1.0;
            ActiveBackgroundMusicIsMuted = true;
            ActiveBackgroundMusicVolume = 0.0;
        }

        // Active subtitle caption
        var activeCap = CurrentProject.Captions
            .FirstOrDefault(c => previewPos >= c.StartTime && previewPos <= c.EndTime);
        if (activeCap != null && !string.IsNullOrWhiteSpace(activeCap.Text))
        {
            ActiveCaptionText = !string.IsNullOrWhiteSpace(activeCap.Speaker)
                ? $"[{activeCap.Speaker}] {activeCap.Text}"
                : activeCap.Text;
            ActiveCaptionSpeaker = activeCap.Speaker ?? "";
            ActiveCaptionStyle = activeCap.StylePreset;
            ActiveCaptionVisibility = Visibility.Visible;
        }
        else
        {
            ActiveCaptionText = "";
            ActiveCaptionSpeaker = "";
            ActiveCaptionVisibility = Visibility.Collapsed;
        }

        // Active animated text overlay / title card
        var activeOv = CurrentProject.Overlays
            .FirstOrDefault(o => previewPos >= o.StartTime && previewPos <= o.EndTime);
        if (activeOv != null && !string.IsNullOrWhiteSpace(activeOv.Text))
        {
            ActiveOverlay = activeOv;
            ActiveOverlayText = activeOv.Text;
            ActiveOverlaySubtitle = activeOv.SubtitleText;
            ActiveOverlayStyle = activeOv.Style;
            ActiveOverlayFont = activeOv.FontName;
            ActiveOverlayFontSize = activeOv.FontSize;
            ActiveOverlayColor = activeOv.ColorHex;
            ActiveOverlayBackground = activeOv.BackgroundColorHex;
            ActiveOverlayBorder = activeOv.BorderColorHex;
            ActiveOverlayBorderWidth = activeOv.BorderWidth;
            ActiveOverlayShadowColor = activeOv.ShadowColorHex;
            ActiveOverlayShadowDepth = activeOv.ShadowDepth;
            ActiveOverlayAlignment = activeOv.Alignment;
            ActiveOverlayPosX = activeOv.PositionX;
            ActiveOverlayPosY = activeOv.PositionY;
            ActiveOverlayVisibility = Visibility.Visible;

            if (activeOv.Style == TitleCardStyle.LowerThird)
            {
                ActiveOverlayVerticalAlignment = VerticalAlignment.Bottom;
                ActiveOverlayHorizontalAlignment = HorizontalAlignment.Left;
            }
            else if (activeOv.Style == TitleCardStyle.Minimalist)
            {
                ActiveOverlayVerticalAlignment = VerticalAlignment.Bottom;
                ActiveOverlayHorizontalAlignment = HorizontalAlignment.Center;
            }
            else
            {
                ActiveOverlayHorizontalAlignment = activeOv.Alignment switch
                {
                    OverlayAlignment.Left => HorizontalAlignment.Left,
                    OverlayAlignment.Right => HorizontalAlignment.Right,
                    _ => HorizontalAlignment.Center
                };
                ActiveOverlayVerticalAlignment = activeOv.PositionY < 0.33
                    ? VerticalAlignment.Top
                    : activeOv.PositionY > 0.66
                        ? VerticalAlignment.Bottom
                        : VerticalAlignment.Center;
            }

            double progress = (previewPos - activeOv.StartTime).TotalSeconds;
            double remaining = (activeOv.EndTime - previewPos).TotalSeconds;
            double aDur = Math.Max(0.1, Math.Min(activeOv.AnimationDuration, activeOv.Duration.TotalSeconds / 2));

            switch (activeOv.Animation)
            {
                case TextAnimationType.Fade:
                    if (progress < aDur) ActiveOverlayOpacity = Math.Clamp(progress / aDur, 0.0, 1.0);
                    else if (remaining < aDur) ActiveOverlayOpacity = Math.Clamp(remaining / aDur, 0.0, 1.0);
                    else ActiveOverlayOpacity = 1.0;
                    ActiveOverlayTranslateX = 0;
                    ActiveOverlayTranslateY = 0;
                    ActiveOverlayScale = 1.0;
                    break;
                case TextAnimationType.SlideUp:
                    if (progress < aDur)
                    {
                        double factor = 1.0 - (progress / aDur);
                        ActiveOverlayTranslateY = factor * 40.0;
                        ActiveOverlayOpacity = Math.Clamp(progress / aDur, 0.0, 1.0);
                    }
                    else if (remaining < aDur)
                    {
                        double factor = 1.0 - (remaining / aDur);
                        ActiveOverlayTranslateY = factor * 40.0;
                        ActiveOverlayOpacity = Math.Clamp(remaining / aDur, 0.0, 1.0);
                    }
                    else
                    {
                        ActiveOverlayTranslateY = 0;
                        ActiveOverlayOpacity = 1.0;
                    }
                    ActiveOverlayTranslateX = 0;
                    ActiveOverlayScale = 1.0;
                    break;
                case TextAnimationType.SlideLeft:
                    if (progress < aDur)
                    {
                        double factor = 1.0 - (progress / aDur);
                        ActiveOverlayTranslateX = -factor * 80.0;
                        ActiveOverlayOpacity = Math.Clamp(progress / aDur, 0.0, 1.0);
                    }
                    else if (remaining < aDur)
                    {
                        double factor = 1.0 - (remaining / aDur);
                        ActiveOverlayTranslateX = factor * 80.0;
                        ActiveOverlayOpacity = Math.Clamp(remaining / aDur, 0.0, 1.0);
                    }
                    else
                    {
                        ActiveOverlayTranslateX = 0;
                        ActiveOverlayOpacity = 1.0;
                    }
                    ActiveOverlayTranslateY = 0;
                    ActiveOverlayScale = 1.0;
                    break;
                case TextAnimationType.ZoomIn:
                    if (progress < aDur)
                    {
                        double t = Math.Clamp(progress / aDur, 0.0, 1.0);
                        ActiveOverlayScale = 0.85 + 0.15 * t;
                        ActiveOverlayOpacity = t;
                    }
                    else if (remaining < aDur)
                    {
                        double t = Math.Clamp(remaining / aDur, 0.0, 1.0);
                        ActiveOverlayScale = 1.0;
                        ActiveOverlayOpacity = t;
                    }
                    else
                    {
                        ActiveOverlayScale = 1.0;
                        ActiveOverlayOpacity = 1.0;
                    }
                    ActiveOverlayTranslateX = 0;
                    ActiveOverlayTranslateY = 0;
                    break;
                default:
                    ActiveOverlayOpacity = 1.0;
                    ActiveOverlayTranslateX = 0;
                    ActiveOverlayTranslateY = 0;
                    ActiveOverlayScale = 1.0;
                    break;
            }
        }
        else
        {
            ActiveOverlay = null;
            ActiveOverlayText = "";
            ActiveOverlaySubtitle = null;
            ActiveOverlayVisibility = Visibility.Collapsed;
            ActiveOverlayOpacity = 1.0;
            ActiveOverlayTranslateX = 0;
            ActiveOverlayTranslateY = 0;
            ActiveOverlayScale = 1.0;
        }

        PreviewStateChanged?.Invoke(ActiveVideoPath, ActiveVideoPosition, isPlaying);
        AudioPreviewStateChanged?.Invoke(ActiveAudioPath, ActiveAudioPosition, isPlaying);
        BackgroundMusicPreviewStateChanged?.Invoke(ActiveBackgroundMusicPath, ActiveBackgroundMusicPosition, isPlaying);
    }

    public static double ComputeAudioFadeMultiplier(Clip clip, TimeSpan playhead)
    {
        return TimelineEngine.ComputeAudioFadeMultiplier(clip, playhead);
    }

    [RelayCommand]
    public void ToggleMuteSelectedClip()
    {
        if (SelectedClip == null)
        {
            Notifier.Announce("No clip selected to mute.");
            return;
        }

        SelectedClip.IsMuted = !SelectedClip.IsMuted;
    }

    public Track? ResolveSelectedAudioTrack()
    {
        if (SelectedTrack?.Type == TrackType.Audio)
        {
            return SelectedTrack;
        }

        var clipTrack = ResolveOwningTrack(SelectedClip);
        if (clipTrack?.Type == TrackType.Audio)
        {
            return clipTrack;
        }

        return CurrentProject.Tracks.FirstOrDefault(t => t.Type == TrackType.Audio);
    }

    [RelayCommand]
    public void IncreaseAudioTrackVolume(Track? track = null)
    {
        AdjustAudioTrackVolume(0.10, track);
    }

    [RelayCommand]
    public void DecreaseAudioTrackVolume(Track? track = null)
    {
        AdjustAudioTrackVolume(-0.10, track);
    }

    [RelayCommand]
    public void ToggleMuteAudioTrack(Track? track = null)
    {
        var targetTrack = track ?? ResolveSelectedAudioTrack();
        if (targetTrack == null)
        {
            Notifier.Announce("No audio track available to mute.");
            return;
        }

        if (track != null)
        {
            SelectedTrack = track;
        }

        var cmd = new ToggleTrackMuteCommand(targetTrack);
        CommandManager.Execute(cmd);
    }

    private void AdjustAudioTrackVolume(double delta, Track? track = null)
    {
        var targetTrack = track ?? ResolveSelectedAudioTrack();
        if (targetTrack == null)
        {
            Notifier.Announce("No audio track available.");
            return;
        }

        if (track != null)
        {
            SelectedTrack = track;
        }

        var updated = Math.Clamp(Math.Round((targetTrack.Volume + delta) * 100.0) / 100.0, 0.0, 1.0);
        bool shouldUnmute = delta > 0 && targetTrack.IsMuted;

        if (Math.Abs(updated - targetTrack.Volume) < 0.001 && !shouldUnmute)
        {
            Notifier.AnnounceVolumeChanged(targetTrack.Name, targetTrack.Volume);
            return;
        }

        var cmd = new ChangeTrackVolumeCommand(targetTrack, updated, unmute: shouldUnmute);
        CommandManager.Execute(cmd);
    }

    private void AttachProjectTrackListeners(Project? project)
    {
        if (project == null) return;
        project.PropertyChanged += Project_PropertyChanged;
        project.Tracks.CollectionChanged += CurrentProjectTracks_CollectionChanged;
        foreach (var track in project.Tracks)
        {
            track.PropertyChanged += Track_PropertyChanged;
        }
        AttachBackgroundMusicListener(project.BackgroundMusic);
    }

    private void DetachProjectTrackListeners(Project? project)
    {
        if (project == null) return;
        project.PropertyChanged -= Project_PropertyChanged;
        project.Tracks.CollectionChanged -= CurrentProjectTracks_CollectionChanged;
        foreach (var track in project.Tracks)
        {
            track.PropertyChanged -= Track_PropertyChanged;
        }
        AttachBackgroundMusicListener(null);
    }

    private void Project_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Project.BackgroundMusic))
        {
            AttachBackgroundMusicListener(CurrentProject.BackgroundMusic);
            SyncBackgroundMusicEditorFields();
            NotifyBackgroundMusicPropertiesChanged();
            UpdatePlaybackState(IsPlaying);
        }
        else if (e.PropertyName == nameof(Project.Duration))
        {
            NotifyBackgroundMusicPropertiesChanged();
        }
    }

    private void AttachBackgroundMusicListener(BackgroundMusic? music)
    {
        if (ReferenceEquals(_attachedBackgroundMusic, music)) return;
        if (_attachedBackgroundMusic != null)
        {
            _attachedBackgroundMusic.PropertyChanged -= BackgroundMusic_PropertyChanged;
        }
        _attachedBackgroundMusic = music;
        if (_attachedBackgroundMusic != null)
        {
            _attachedBackgroundMusic.PropertyChanged += BackgroundMusic_PropertyChanged;
        }
    }

    private void BackgroundMusic_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not BackgroundMusic music) return;

        if (e.PropertyName is nameof(BackgroundMusic.Name) or nameof(BackgroundMusic.TimelineStart)
            or nameof(BackgroundMusic.InPoint) or nameof(BackgroundMusic.OutPoint)
            or nameof(BackgroundMusic.Volume) or nameof(BackgroundMusic.IsMuted)
            or nameof(BackgroundMusic.FadeInSeconds) or nameof(BackgroundMusic.FadeOutSeconds))
        {
            CurrentProject.IsDirty = true;
        }

        SyncBackgroundMusicEditorFields();
        NotifyBackgroundMusicPropertiesChanged();

        if (e.PropertyName is nameof(BackgroundMusic.TimelineStart) or nameof(BackgroundMusic.InPoint)
            or nameof(BackgroundMusic.OutPoint) or nameof(BackgroundMusic.TimelineDuration) or nameof(BackgroundMusic.TimelineEnd))
        {
            RefreshProjectTimelineState();
        }
        else if (e.PropertyName is nameof(BackgroundMusic.Volume) or nameof(BackgroundMusic.IsMuted)
                 or nameof(BackgroundMusic.FadeInSeconds) or nameof(BackgroundMusic.FadeOutSeconds))
        {
            UpdatePlaybackState(IsPlaying);
            if (!_suppressBackgroundMusicPropertyAnnouncement)
            {
                if (e.PropertyName == nameof(BackgroundMusic.Volume))
                {
                    CrashLogger.LogInfo($"[Audio] Background music '{music.Name}' volume changed to {music.Volume:P0}");
                    Notifier.AnnounceVolumeChanged($"Background music '{music.Name}'", music.Volume);
                }
                else if (e.PropertyName == nameof(BackgroundMusic.IsMuted))
                {
                    CrashLogger.LogInfo($"[Audio] Background music '{music.Name}' IsMuted changed to {music.IsMuted}");
                    Notifier.AnnounceMuteChanged($"Background music '{music.Name}'", music.IsMuted);
                }
                else if (e.PropertyName is nameof(BackgroundMusic.FadeInSeconds) or nameof(BackgroundMusic.FadeOutSeconds))
                {
                    Notifier.Announce(TimelineAccessibilityNotifier.FormatBackgroundMusicFadesChanged(music));
                }
            }
        }
    }

    private void SyncBackgroundMusicEditorFields()
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            BackgroundMusicEditorStartSeconds = 0.0;
            BackgroundMusicEditorInSeconds = 0.0;
            BackgroundMusicEditorOutSeconds = 0.0;
            return;
        }

        BackgroundMusicEditorStartSeconds = Math.Round(bg.TimelineStart.TotalSeconds, 2);
        BackgroundMusicEditorInSeconds = Math.Round(bg.InPoint.TotalSeconds, 2);
        BackgroundMusicEditorOutSeconds = Math.Round(bg.OutPoint.TotalSeconds, 2);
    }

    private void NotifyBackgroundMusicPropertiesChanged()
    {
        OnPropertyChanged(nameof(CurrentBackgroundMusic));
        OnPropertyChanged(nameof(HasBackgroundMusic));
        OnPropertyChanged(nameof(BackgroundMusicAccessibleSummary));
        OnPropertyChanged(nameof(BackgroundMusicTailNotice));
        OnPropertyChanged(nameof(BackgroundMusicFadeInSpeed));
        OnPropertyChanged(nameof(BackgroundMusicFadeOutSpeed));
    }

    private void CurrentProjectTracks_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (Track track in e.OldItems)
            {
                track.PropertyChanged -= Track_PropertyChanged;
            }
        }
        if (e.NewItems != null)
        {
            foreach (Track track in e.NewItems)
            {
                track.PropertyChanged += Track_PropertyChanged;
            }
        }
    }

    private void Track_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Track.Volume) or nameof(Track.IsMuted) or nameof(Track.Name) or nameof(Track.IsLocked))
        {
            CurrentProject.IsDirty = true;
        }

        if (sender is Track track)
        {
            if (e.PropertyName == nameof(Track.Volume))
            {
                UpdatePlaybackState(IsPlaying);
                CrashLogger.LogInfo($"[Audio] Track '{track.Name}' volume changed to {track.Volume:P0}");
                Notifier.AnnounceVolumeChanged(track.Name, track.Volume);
            }
            else if (e.PropertyName == nameof(Track.IsMuted))
            {
                UpdatePlaybackState(IsPlaying);
                CrashLogger.LogInfo($"[Audio] Track '{track.Name}' IsMuted changed to {track.IsMuted}");
                Notifier.AnnounceMuteChanged(track.Name, track.IsMuted);
            }
        }
    }

    [RelayCommand]
    public void ToggleMasterMute()
    {
        IsMasterMuted = !IsMasterMuted;
        CurrentProject.IsDirty = true;
        UpdatePlaybackState(IsPlaying);
        CrashLogger.LogInfo($"[Audio] Master audio IsMuted={IsMasterMuted}");
        Notifier.AnnounceMuteChanged("Master audio", IsMasterMuted);
    }

    [RelayCommand]
    public void IncreaseMasterVolume()
    {
        AdjustMasterVolume(0.10);
    }

    [RelayCommand]
    public void DecreaseMasterVolume()
    {
        AdjustMasterVolume(-0.10);
    }

    private void AdjustMasterVolume(double delta)
    {
        var updated = Math.Clamp(Math.Round((CurrentProject.MasterVolume + delta) * 100.0) / 100.0, 0.0, 1.0);
        CurrentProject.MasterVolume = updated;
        CurrentProject.IsDirty = true;
        OnPropertyChanged(nameof(MasterVolume));
        if (delta > 0 && IsMasterMuted)
        {
            IsMasterMuted = false;
        }
        UpdatePlaybackState(IsPlaying);
        CrashLogger.LogInfo($"[Audio] Master volume changed to {updated:P0} (IsMasterMuted={IsMasterMuted})");
        Notifier.AnnounceVolumeChanged("Master", updated);
    }

    public async Task<string?> GenerateProxyForActiveClipAsync()
    {
        var sourcePath = ActiveVideoPath;
        if (string.IsNullOrEmpty(sourcePath)) return null;

        var activeClip = CurrentProject.Tracks
            .Where(t => t.Type == TrackType.Video && !t.IsMuted)
            .SelectMany(t => t.Clips)
            .FirstOrDefault(c => PlayheadPosition >= c.TimelineStart && PlayheadPosition < c.TimelineEnd);

        var originalPath = activeClip?.AssetPath ?? sourcePath;
        var asset = CurrentProject.MediaLibrary.FirstOrDefault(a =>
                        (activeClip != null && a.Id == activeClip.AssetId) ||
                        string.Equals(a.FilePath, originalPath, StringComparison.OrdinalIgnoreCase))
                    ?? new MediaAsset
                    {
                        Id = activeClip?.AssetId ?? Guid.NewGuid().ToString("N"),
                        FilePath = originalPath,
                        Name = Path.GetFileName(originalPath),
                        Type = activeClip?.Type ?? AssetType.Video
                    };

        Notifier.Announce($"Generating preview proxy for {asset.Name}...");
        PreviewOverlayMessage = $"Generating preview proxy for {asset.Name}...";
        try
        {
            var proxyPath = await _proxyService.GenerateProxyAsync(asset);
            if (File.Exists(proxyPath) && !string.Equals(proxyPath, asset.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                Notifier.Announce($"Preview proxy ready for {asset.Name}");
                if (string.Equals(ActiveVideoPath, sourcePath, StringComparison.OrdinalIgnoreCase))
                {
                    ActiveVideoPath = proxyPath;
                    UpdatePlaybackState(IsPlaying);
                }
                return proxyPath;
            }
        }
        catch (Exception ex)
        {
            Notifier.Announce($"Proxy generation failed: {ex.Message}");
        }
        return null;
    }

    [RelayCommand]
    public void JumpToStart()
    {
        SeekTo(TimeSpan.Zero, allowSnap: false);
        Notifier.Announce($"Start of timeline. Position {TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate)}.");
    }

    [RelayCommand]
    public void JumpToEnd()
    {
        SeekTo(CurrentProject.Duration, allowSnap: false);
        Notifier.Announce($"End of timeline. Position {TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate)}.");
    }

    private UpdateInfo? _pendingUpdate;
    private bool _isCheckingForUpdates;

    private void ShowPendingUpdateNotification(UpdateInfo update, string message, bool announcePrompt = true)
    {
        _pendingUpdate = update;
        InstalledVersionDisplay = UpdateManager.CurrentVersionString;
        LatestVersionDisplay = update.Version;
        UpdateNotificationTitle = $"CutCraft Update Available: Version {update.Version}";
        UpdateNotificationMessage = string.IsNullOrWhiteSpace(update.ReleaseNotes)
            ? message
            : $"{message}\n\n{update.ReleaseNotes}";

        UpdateActionButtonsVisibility = Visibility.Visible;
        UpToDateOrErrorDismissVisibility = Visibility.Collapsed;
        DownloadProgressVisibility = Visibility.Collapsed;
        IsUpdateNotificationVisible = true;
        UpdateNotificationVisibility = Visibility.Visible;

        UpdateButtonText = $"⬆ Install {update.Version}";
        UpdateButtonAccessibleText = $"Update available: version {update.Version}. Click to review options.";

        if (announcePrompt)
        {
            Notifier.Announce($"Update notification: CutCraft version {update.Version} is available. Currently installed is {UpdateManager.CurrentVersionString}. Press Alt+D to Download and Install, Alt+R to Remind Me Later, or Alt+S to Skip This Version.");
        }
    }

    [RelayCommand]
    public void SetAutoCheckUpdates(string mode)
    {
        bool enable = string.Equals(mode, "Enabled", StringComparison.OrdinalIgnoreCase);
        Settings.AutoCheckUpdatesOnStartup = enable;
        Settings.Save();
        IsAutoCheckUpdatesEnabled = enable;
        IsAutoCheckUpdatesDisabled = !enable;

        var stateStr = enable ? "enabled" : "disabled";
        Notifier.Announce($"Automatic update check on startup is now {stateStr}.");
    }

    /// <summary>
    /// Verifies that ffmpeg.exe and ffprobe.exe are available on startup.
    /// Logs resolved paths or displays an accessible warning if missing.
    /// </summary>
    public string? CheckFFmpegOnStartup(FFmpegAvailabilityStatus? overrideStatus = null)
    {
        var status = overrideStatus ?? FFmpegToolLocator.CheckAvailability();
        if (status.IsComplete)
        {
            CrashLogger.LogInfo($"FFmpeg tools located. ffmpeg='{status.FfmpegPath}', ffprobe='{status.FfprobePath}'");
            return null;
        }

        var message = FFmpegToolLocator.BuildMissingToolsMessage(status);
        CrashLogger.LogWarning($"FFmpeg tools not found at startup: {status.MissingToolsSummary}");

        InstalledVersionDisplay = UpdateManager.CurrentVersionString;
        LatestVersionDisplay = UpdateManager.CurrentVersionString;
        UpdateNotificationTitle = "FFmpeg Not Found";
        UpdateNotificationMessage = message;
        UpdateActionButtonsVisibility = Visibility.Collapsed;
        UpToDateOrErrorDismissVisibility = Visibility.Visible;
        DownloadProgressVisibility = Visibility.Collapsed;
        IsUpdateNotificationVisible = true;
        UpdateNotificationVisibility = Visibility.Visible;

        Notifier.Announce($"Warning: {status.MissingToolsSummary} not found. Export and proxy generation require FFmpeg. See startup instructions to install FFmpeg.");
        return message;
    }

    /// <summary>
    /// Checks for updates on startup if enabled. If no update or offline, does not interrupt the user.
    /// If update available (and not skipped), displays notification with options.
    /// </summary>
    public async Task CheckStartupUpdatesAsync()
    {
        if (!Settings.AutoCheckUpdatesOnStartup)
        {
            return;
        }

        try
        {
            var result = await _updateManager.CheckForUpdatesAsync();
            if (result.IsSuccess)
            {
                Settings.LastUpdateCheckTime = DateTime.UtcNow;
                Settings.Save();
            }

            if (result.HasUpdate && result.Update != null)
            {
                // Verify user hasn't chosen to skip this version
                if (!string.IsNullOrWhiteSpace(Settings.SkippedVersion) &&
                    string.Equals(Settings.SkippedVersion, result.LatestVersion, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                ShowPendingUpdateNotification(result.Update, result.Message);
            }
        }
        catch (Exception ex)
        {
            // Do not interrupt user on startup if check fails
            CrashLogger.LogWarning($"Startup update check failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Handles clicks on the status bar update button:
    /// re-opens a dismissed update prompt, installs if already prompting, or checks for updates.
    /// </summary>
    [RelayCommand]
    public async Task UpdateStatusButtonAsync()
    {
        if (IsDownloadingUpdate || _isCheckingForUpdates)
            return;

        if (_pendingUpdate != null)
        {
            if (!IsUpdateNotificationVisible || UpdateActionButtonsVisibility != Visibility.Visible)
            {
                ShowPendingUpdateNotification(_pendingUpdate, $"Update available: CutCraft {_pendingUpdate.Version} ({_pendingUpdate.Name})");
                return;
            }

            await DownloadAndInstallUpdateAsync();
            return;
        }

        await ManualCheckForUpdatesAsync();
    }

    /// <summary>
    /// Manual check for updates (invoked from Settings menu, Help menu, status bar, or About).
    /// </summary>
    [RelayCommand]
    public async Task ManualCheckForUpdatesAsync()
    {
        if (IsDownloadingUpdate || _isCheckingForUpdates)
            return;

        _isCheckingForUpdates = true;
        try
        {
            UpdateButtonText = "🔄 Checking...";
            UpdateButtonAccessibleText = "Checking for CutCraft updates...";
            Notifier.Announce("Checking for CutCraft updates...");

            var result = await _updateManager.CheckForUpdatesAsync();
            InstalledVersionDisplay = result.CurrentVersion;
            LatestVersionDisplay = result.LatestVersion;

            if (!result.IsSuccess)
            {
                CrashLogger.LogWarning($"Update check failed: {result.ErrorMessage ?? result.Message}");
                _pendingUpdate = null;
                UpdateNotificationTitle = "Update Check Failed";
                UpdateNotificationMessage = result.Message;
                UpdateActionButtonsVisibility = Visibility.Collapsed;
                UpToDateOrErrorDismissVisibility = Visibility.Visible;
                DownloadProgressVisibility = Visibility.Collapsed;
                IsUpdateNotificationVisible = true;
                UpdateNotificationVisibility = Visibility.Visible;

                UpdateButtonText = "🔄 Check Updates";
                UpdateButtonAccessibleText = "Update check failed. Click to try again.";
                Notifier.Announce($"Update check failed: {result.Message}");
                return;
            }

            Settings.LastUpdateCheckTime = DateTime.UtcNow;
            Settings.Save();

            if (result.HasUpdate && result.Update != null)
            {
                ShowPendingUpdateNotification(result.Update, result.Message, announcePrompt: false);
                Notifier.Announce($"Update available: CutCraft {result.LatestVersion}! Currently installed is {result.CurrentVersion}. Options: Download and Install, Remind Me Later, Skip This Version.");
            }
            else
            {
                _pendingUpdate = null;
                UpdateNotificationTitle = "CutCraft is Up to Date";
                UpdateNotificationMessage = "You are using the latest version.";
                UpdateActionButtonsVisibility = Visibility.Collapsed;
                UpToDateOrErrorDismissVisibility = Visibility.Visible;
                DownloadProgressVisibility = Visibility.Collapsed;
                IsUpdateNotificationVisible = true;
                UpdateNotificationVisibility = Visibility.Visible;

                UpdateButtonText = $"✔ {AppVersionDisplay} Up to date";
                UpdateButtonAccessibleText = $"CutCraft is up to date (version {AppVersionDisplay}).";
                Notifier.Announce($"CutCraft is up to date. You are using the latest version (v{result.CurrentVersion}).");
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogError("Unexpected error checking for updates", ex);
            _pendingUpdate = null;
            UpdateButtonText = "🔄 Check Updates";
            UpdateButtonAccessibleText = "Update check failed. Click to try again.";
            UpdateNotificationTitle = "Update Check Error";
            UpdateNotificationMessage = $"Unexpected error checking updates: {ex.Message}";
            UpdateActionButtonsVisibility = Visibility.Collapsed;
            UpToDateOrErrorDismissVisibility = Visibility.Visible;
            DownloadProgressVisibility = Visibility.Collapsed;
            IsUpdateNotificationVisible = true;
            UpdateNotificationVisibility = Visibility.Visible;
            Notifier.Announce($"Update check error: {ex.Message}");
        }
        finally
        {
            _isCheckingForUpdates = false;
        }
    }

    [RelayCommand]
    public async Task CheckForUpdatesAsync()
    {
        await ManualCheckForUpdatesAsync();
    }

    [RelayCommand]
    public async Task DownloadAndInstallUpdateAsync()
    {
        if (_pendingUpdate == null || IsDownloadingUpdate || _isCheckingForUpdates)
            return;

        try
        {
            IsDownloadingUpdate = true;
            DownloadProgressVisibility = Visibility.Visible;
            UpdateActionButtonsVisibility = Visibility.Collapsed;
            UpToDateOrErrorDismissVisibility = Visibility.Collapsed;
            IsUpdateNotificationVisible = true;
            UpdateNotificationVisibility = Visibility.Visible;
            DownloadProgressPercent = 0.0;
            DownloadProgressText = "Preparing download...";
            UpdateButtonText = "⏳ Updating...";
            UpdateButtonAccessibleText = "Downloading update in progress...";

            Notifier.Announce($"Downloading CutCraft {_pendingUpdate.Version} update...");

            int lastAnnouncedMilestone = 0;
            var progress = new Progress<double>(value =>
            {
                var percent = Math.Clamp(value * 100.0, 0.0, 100.0);
                DownloadProgressPercent = percent;
                DownloadProgressText = $"Downloading update: {percent:F0}%...";

                // Announce milestones politely to screen reader (e.g. at 25%, 50%, 75%, 100%)
                int currentMilestone = (int)(percent / 25) * 25;
                if (currentMilestone > lastAnnouncedMilestone && currentMilestone <= 100)
                {
                    lastAnnouncedMilestone = currentMilestone;
                    Notifier.Announce($"Download progress: {currentMilestone}%");
                }
            });

            var destinationDir = UpdateManager.GetDefaultUpdatesDirectory();
            var updatePackage = await _updateManager.DownloadUpdateAsync(_pendingUpdate, destinationDir, progress);

            DownloadProgressPercent = 100.0;
            DownloadProgressText = "Download complete. Applying update and restarting CutCraft...";
            Notifier.Announce("Update downloaded. Applying update and restarting CutCraft...");

            // Apply update passing current process PID for safe file unlocking
            var applied = _updateManager.ApplyUpdate(updatePackage, restartApp: true, Process.GetCurrentProcess().Id);
            if (applied)
            {
                // Gracefully shut down WPF app so files can be updated
                Application.Current.Dispatcher.Invoke(() =>
                {
                    Application.Current.Shutdown();
                });
            }
            else
            {
                throw new InvalidOperationException("Failed to launch updater process.");
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogError("Update download or installation failed", ex);
            _pendingUpdate = null;
            IsDownloadingUpdate = false;
            DownloadProgressVisibility = Visibility.Collapsed;
            UpdateActionButtonsVisibility = Visibility.Collapsed;
            UpToDateOrErrorDismissVisibility = Visibility.Visible;
            IsUpdateNotificationVisible = true;
            UpdateNotificationVisibility = Visibility.Visible;
            UpdateNotificationTitle = "Update Installation Failed";
            UpdateNotificationMessage = $"Error: {ex.Message}";
            UpdateButtonText = "🔄 Check Updates";
            UpdateButtonAccessibleText = "Update failed. Click to try again.";
            Notifier.Announce($"Update failed: {ex.Message}");
        }
    }

    [RelayCommand]
    public void RemindMeLater()
    {
        IsUpdateNotificationVisible = false;
        UpdateNotificationVisibility = Visibility.Collapsed;
        if (_pendingUpdate != null)
        {
            UpdateButtonAccessibleText = $"Update available: version {_pendingUpdate.Version}. Click to review options.";
        }
        Notifier.Announce("Update reminder postponed. CutCraft will remind you on next startup.");
    }

    [RelayCommand]
    public void SkipThisVersion()
    {
        if (_pendingUpdate != null)
        {
            var skipped = _pendingUpdate.Version;
            Settings.SkippedVersion = skipped;
            Settings.Save();
            _pendingUpdate = null;
            IsUpdateNotificationVisible = false;
            UpdateNotificationVisibility = Visibility.Collapsed;
            UpdateButtonText = $"✔ {AppVersionDisplay} Up to date";
            UpdateButtonAccessibleText = $"CutCraft is up to date (version {AppVersionDisplay}). Version {skipped} skipped.";
            Notifier.Announce($"CutCraft version {skipped} skipped. You will not be notified again for this version.");
        }
        else
        {
            IsUpdateNotificationVisible = false;
            UpdateNotificationVisibility = Visibility.Collapsed;
        }
    }

    [RelayCommand]
    public void CloseUpdateNotification()
    {
        if (IsDownloadingUpdate)
            return;

        IsUpdateNotificationVisible = false;
        UpdateNotificationVisibility = Visibility.Collapsed;
    }

    [RelayCommand]
    public void OpenLogFolder()
    {
        try
        {
            var logDir = CrashLogger.EnsureLogDirectory();
            Process.Start(new ProcessStartInfo
            {
                FileName = logDir,
                UseShellExecute = true
            });
            Notifier.Announce($"Opened log folder: {logDir}");
        }
        catch (Exception ex)
        {
            CrashLogger.LogError("Failed to open log folder", ex);
            Notifier.Announce($"Could not open log folder: {ex.Message}");
            MessageBox.Show(
                $"Could not open log folder:\n{CrashLogger.LogDirectoryPath}\n\n{ex.Message}",
                "CutCraft — Open Log Folder",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    public void ShowAbout()
    {
        InstalledVersionDisplay = UpdateManager.CurrentVersionString;
        LatestVersionDisplay = UpdateManager.CurrentVersionString;
        UpdateNotificationTitle = $"About CutCraft {AppVersionDisplay}";
        UpdateNotificationMessage = $"CutCraft - Accessible C# Desktop Video Editor\nInstalled Version: {UpdateManager.CurrentVersionString}\nAutomatic update check on startup: {(Settings.AutoCheckUpdatesOnStartup ? "Enabled" : "Disabled")}";
        UpdateActionButtonsVisibility = Visibility.Collapsed;
        UpToDateOrErrorDismissVisibility = Visibility.Visible;
        DownloadProgressVisibility = Visibility.Collapsed;
        IsUpdateNotificationVisible = true;
        UpdateNotificationVisibility = Visibility.Visible;
        Notifier.Announce($"CutCraft {AppVersionDisplay} - Accessible C# Desktop Video Editor. Installed Version {UpdateManager.CurrentVersionString}.");
    }

    private Track? ResolveOwningTrack(Clip? clip)
    {
        if (clip != null)
        {
            var owning = CurrentProject.Tracks.FirstOrDefault(t => t.Clips.Contains(clip));
            if (owning != null) return owning;
        }
        return SelectedTrack;
    }

    private void RefreshProjectTimelineState()
    {
        CurrentProject.NotifyDurationChanged();
        if (CurrentProject.Duration <= TimeSpan.Zero)
        {
            PlayheadPosition = TimeSpan.Zero;
        }
        else if (PlayheadPosition > CurrentProject.Duration)
        {
            PlayheadPosition = CurrentProject.Duration;
        }
        CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
        OnPropertyChanged(nameof(PlayheadSeconds));
        UpdatePlaybackState(IsPlaying);
    }

    /// <summary>
    /// Prompts to save unsaved changes when the current project is dirty.
    /// Returns true if the caller may proceed, or false if the user cancelled.
    /// </summary>
    public bool TryConfirmUnsavedChanges()
    {
        if (!CurrentProject.IsDirty || ConfirmSaveChangesCallback == null)
        {
            return true;
        }

        Notifier.Announce("Save changes? Choose Save, Don't save, or Cancel.");
        var decision = ConfirmSaveChangesCallback(CurrentProject.Name);
        switch (decision)
        {
            case CutCraft.Wpf.Views.SaveChangesDecision.Save:
                var targetPath = CurrentProjectFilePath;
                if (string.IsNullOrWhiteSpace(targetPath))
                {
                    targetPath = RequestSaveFilePathCallback?.Invoke();
                    if (string.IsNullOrWhiteSpace(targetPath))
                    {
                        Notifier.Announce("Action cancelled.");
                        return false;
                    }
                }
                SaveProject(targetPath);
                return !CurrentProject.IsDirty;

            case CutCraft.Wpf.Views.SaveChangesDecision.DontSave:
                return true;

            case CutCraft.Wpf.Views.SaveChangesDecision.Cancel:
            default:
                Notifier.Announce("Action cancelled.");
                return false;
        }
    }

    public void TryAutosaveIfDirty()
    {
        if (!CurrentProject.IsDirty)
        {
            return;
        }

        try
        {
            AutosaveService.SaveAutosave(CurrentProject, CurrentProjectFilePath);
            Notifier.Announce("Autosaved recovery copy.");
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning($"Autosave failed: {ex.Message}");
        }
    }

    public void RestoreAutosave(AutosaveRecoveryInfo info)
    {
        if (IsPlaying) PausePlayback();
        CurrentProject = info.Project;
        CurrentProject.IsDirty = true;
        CurrentProjectFilePath = info.Metadata.OriginalFilePath;
        CommandManager.Clear();
        PlayheadPosition = TimeSpan.Zero;
        CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
        OnPropertyChanged(nameof(PlayheadSeconds));
        SelectedClip = null;
        SelectedCaption = null;
        SelectedOverlay = null;
        SelectedAsset = CurrentProject.MediaLibrary.FirstOrDefault();
        SubtitleValidationSummary = "";
        SelectedTrack = CurrentProject.Tracks.FirstOrDefault();
        CurrentProject.NotifyDurationChanged();
        SyncBackgroundMusicEditorFields();
        NotifyBackgroundMusicPropertiesChanged();
        UpdatePlaybackState(false);
        Notifier.Announce($"Restored autosaved project '{CurrentProject.Name}'.");
    }

    [RelayCommand]
    public void NewProject()
    {
        if (!TryConfirmUnsavedChanges())
        {
            return;
        }

        if (IsPlaying) PausePlayback();
        CurrentProject = Project.CreateDefault("New Video Project");
        CurrentProject.IsDirty = false;
        CurrentProjectFilePath = null;
        AutosaveService.DiscardAutosave();
        CommandManager.Clear();
        PlayheadPosition = TimeSpan.Zero;
        CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
        OnPropertyChanged(nameof(PlayheadSeconds));
        SelectedClip = null;
        SelectedCaption = null;
        SelectedOverlay = null;
        SelectedAsset = null;
        SubtitleValidationSummary = "";
        SelectedTrack = CurrentProject.Tracks.FirstOrDefault();
        CurrentProject.NotifyDurationChanged();
        SyncBackgroundMusicEditorFields();
        NotifyBackgroundMusicPropertiesChanged();
        UpdatePlaybackState(false);
        Notifier.Announce("Created new project.");
    }

    [RelayCommand]
    public void OpenProject(string filePath)
    {
        if (!TryConfirmUnsavedChanges())
        {
            return;
        }

        try
        {
            if (IsPlaying) PausePlayback();
            CurrentProject = ProjectSerializer.LoadFromFile(filePath);
            CurrentProject.IsDirty = false;
            CurrentProjectFilePath = filePath;
            AutosaveService.DiscardAutosave();
            CommandManager.Clear();
            PlayheadPosition = TimeSpan.Zero;
            CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
            OnPropertyChanged(nameof(PlayheadSeconds));
            SelectedClip = null;
            SelectedCaption = null;
            SelectedOverlay = null;
            SelectedAsset = CurrentProject.MediaLibrary.FirstOrDefault();
            SubtitleValidationSummary = "";
            SelectedTrack = CurrentProject.Tracks.FirstOrDefault();
            CurrentProject.NotifyDurationChanged();
            SyncBackgroundMusicEditorFields();
            NotifyBackgroundMusicPropertiesChanged();
            UpdatePlaybackState(false);
            Notifier.Announce($"Loaded project {CurrentProject.Name}");
        }
        catch (Exception ex)
        {
            CrashLogger.LogError($"Failed to open project '{filePath}'", ex);
            Notifier.Announce($"Error loading project: {ex.Message}");
        }
    }

    public async Task OpenFileOrProjectAsync(string filePath)
    {
        switch (MediaFormats.ClassifyOpenTarget(filePath))
        {
            case OpenTargetKind.Media:
                await ImportMediaAsync(filePath);
                break;
            case OpenTargetKind.Subtitle:
                ImportSubtitlesFile(filePath);
                break;
            case OpenTargetKind.Project:
                OpenProject(filePath);
                break;
            default:
                var name = Path.GetFileName(filePath);
                CrashLogger.LogError($"Unsupported file type opened: '{filePath}'");
                Notifier.Announce($"Unsupported file type: {name}");
                break;
        }
    }

    [RelayCommand]
    public void SaveProject(string filePath)
    {
        try
        {
            ProjectSerializer.SaveToFile(CurrentProject, filePath);
            CurrentProjectFilePath = filePath;
            CurrentProject.IsDirty = false;
            AutosaveService.DiscardAutosave();
            Notifier.Announce($"Saved project to {Path.GetFileName(filePath)}");
        }
        catch (Exception ex)
        {
            CrashLogger.LogError($"Failed to save project '{filePath}'", ex);
            Notifier.Announce($"Error saving project: {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task ImportMediaAsync(string filePath)
    {
        try
        {
            Notifier.Announce($"Importing {Path.GetFileName(filePath)}...");
            var asset = await _mediaAnalyzer.AnalyzeAssetAsync(filePath);
            CurrentProject.MediaLibrary.Add(asset);
            CurrentProject.IsDirty = true;
            SelectedAsset = asset;

            bool hasVideoClips = CurrentProject.Tracks
                .Where(t => t.Type == TrackType.Video)
                .SelectMany(t => t.Clips)
                .Any(c => c.Type == AssetType.Video);

            if (!hasVideoClips && asset.Type == AssetType.Video)
            {
                if (asset.Width > 0) CurrentProject.CanvasWidth = asset.Width;
                if (asset.Height > 0) CurrentProject.CanvasHeight = asset.Height;
                if (asset.FrameRate > 0) CurrentProject.FrameRate = asset.FrameRate;
            }

            var targetTrack = asset.Type == AssetType.Audio
                ? CurrentProject.Tracks.FirstOrDefault(t => t.Type == TrackType.Audio)
                : CurrentProject.Tracks.FirstOrDefault(t => t.Type == TrackType.Video);

            if (targetTrack != null)
            {
                if (IsPlaying) PausePlayback();

                var clipDuration = asset.Duration > TimeSpan.Zero ? asset.Duration : TimeSpan.FromSeconds(5);
                var newClip = new Clip
                {
                    Name = asset.Name,
                    AssetId = asset.Id,
                    AssetPath = asset.FilePath,
                    Type = asset.Type,
                    InPoint = TimeSpan.Zero,
                    OutPoint = clipDuration,
                    TimelineStart = targetTrack.Duration
                };

                CommandManager.Execute(new AddClipCommand(targetTrack, newClip));
                SelectedTrack = targetTrack;
                SelectedClip = newClip;

                // Move playhead to start of new clip so preview updates immediately
                SeekTo(newClip.TimelineStart);
            }

            CurrentProject.NotifyDurationChanged();
            OnPropertyChanged(nameof(CurrentProject));
            OnPropertyChanged(nameof(PlayheadSeconds));
            UpdatePlaybackState(IsPlaying);
            Notifier.AnnounceMediaImported(asset.Name, asset.Duration);
        }
        catch (Exception ex)
        {
            CrashLogger.LogError($"Failed to import media '{filePath}'", ex);
            Notifier.Announce($"Failed to import media: {ex.Message}");
        }
    }

    public void SyncImportedMediaDimensions(TimeSpan naturalDuration, int naturalWidth, int naturalHeight)
    {
        if (string.IsNullOrEmpty(ActiveVideoPath)) return;

        var activeClip = CurrentProject.Tracks
            .Where(t => t.Type == TrackType.Video && !t.IsMuted)
            .SelectMany(t => t.Clips)
            .FirstOrDefault(c => PlayheadPosition >= c.TimelineStart && PlayheadPosition < c.TimelineEnd);

        var asset = CurrentProject.MediaLibrary.FirstOrDefault(a =>
            a.FilePath == ActiveVideoPath ||
            (activeClip != null && (a.Id == activeClip.AssetId || a.FilePath == activeClip.AssetPath)));

        bool hadUnknownDuration = asset != null && asset.Duration == TimeSpan.Zero;
        bool durationUpdated = false;

        if (asset != null)
        {
            if (naturalDuration > TimeSpan.Zero && hadUnknownDuration)
            {
                asset.Duration = naturalDuration;
                durationUpdated = true;
            }
            if (naturalWidth > 0) asset.Width = naturalWidth;
            if (naturalHeight > 0) asset.Height = naturalHeight;
        }

        if (hadUnknownDuration && naturalDuration > TimeSpan.Zero && asset != null)
        {
            foreach (var track in CurrentProject.Tracks)
            {
                foreach (var clip in track.Clips.Where(c => c.AssetId == asset.Id || c.AssetPath == asset.FilePath))
                {
                    if (clip.InPoint == TimeSpan.Zero && (clip.OutPoint == TimeSpan.FromSeconds(5) || clip.OutPoint == TimeSpan.Zero))
                    {
                        clip.OutPoint = naturalDuration;
                        durationUpdated = true;
                    }
                }
            }
        }

        if (durationUpdated)
        {
            CurrentProject.NotifyDurationChanged();
            OnPropertyChanged(nameof(PlayheadSeconds));
            UpdatePlaybackState(IsPlaying);
        }
    }

    #region Project Background Music

    [RelayCommand]
    public async Task ImportBackgroundMusicAsync(string filePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath) || !MediaFormats.IsProjectMusicExtension(filePath))
            {
                Notifier.Announce("Unsupported background music format. Please select an MP3, WAV, or M4A audio file.");
                return;
            }

            if (!File.Exists(filePath))
            {
                Notifier.Announce("Background music file not found.");
                return;
            }

            Notifier.Announce($"Importing background music {Path.GetFileName(filePath)}...");
            var asset = await _mediaAnalyzer.AnalyzeAssetAsync(filePath);

            if (!CurrentProject.MediaLibrary.Any(a => string.Equals(a.FilePath, asset.FilePath, StringComparison.OrdinalIgnoreCase)))
            {
                CurrentProject.MediaLibrary.Add(asset);
            }

            var initialDuration = asset.Duration > TimeSpan.Zero ? asset.Duration : TimeSpan.FromSeconds(30);
            var music = new BackgroundMusic
            {
                Name = asset.Name,
                AssetId = asset.Id,
                AssetPath = asset.FilePath,
                SourceDuration = asset.Duration,
                InPoint = TimeSpan.Zero,
                OutPoint = initialDuration,
                TimelineStart = TimeSpan.Zero,
                Volume = 1.0,
                IsMuted = false,
                FadeInSeconds = BackgroundMusic.MediumFadeSeconds,
                FadeOutSeconds = BackgroundMusic.MediumFadeSeconds
            };

            ExecuteBackgroundMusicCommand(new SetBackgroundMusicCommand(CurrentProject, music));
            RefreshProjectTimelineState();
        }
        catch (Exception ex)
        {
            CrashLogger.LogError($"Failed to import background music '{filePath}'", ex);
            Notifier.Announce($"Failed to import background music: {ex.Message}");
        }
    }

    public void SyncBackgroundMusicDuration(TimeSpan naturalDuration)
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null || naturalDuration <= TimeSpan.Zero) return;

        if (bg.SourceDuration == TimeSpan.Zero)
        {
            bg.SourceDuration = naturalDuration;
            if (bg.InPoint == TimeSpan.Zero && (bg.OutPoint == TimeSpan.FromSeconds(30) || bg.OutPoint == TimeSpan.FromSeconds(10)))
            {
                bg.OutPoint = naturalDuration;
            }
            SyncBackgroundMusicEditorFields();
            NotifyBackgroundMusicPropertiesChanged();
            RefreshProjectTimelineState();
        }
    }

    [RelayCommand]
    public void RemoveBackgroundMusic()
    {
        if (CurrentProject.BackgroundMusic == null)
        {
            Notifier.Announce("No background music loaded.");
            return;
        }

        ExecuteBackgroundMusicCommand(new SetBackgroundMusicCommand(CurrentProject, null));
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void MoveBackgroundMusicToPlayhead()
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded.");
            return;
        }

        ExecuteBackgroundMusicCommand(new MoveBackgroundMusicCommand(bg, PlayheadPosition));
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void NudgeBackgroundMusicEarlier()
    {
        NudgeBackgroundMusic(-0.5);
    }

    [RelayCommand]
    public void NudgeBackgroundMusicLater()
    {
        NudgeBackgroundMusic(0.5);
    }

    public void NudgeBackgroundMusic(double deltaSeconds)
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded.");
            return;
        }

        var target = bg.TimelineStart + TimeSpan.FromSeconds(deltaSeconds);
        if (target < TimeSpan.Zero) target = TimeSpan.Zero;
        ExecuteBackgroundMusicCommand(new MoveBackgroundMusicCommand(bg, target));
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void TrimBackgroundMusicStartAtPlayhead()
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded.");
            return;
        }

        if (PlayheadPosition <= bg.TimelineStart || PlayheadPosition >= bg.TimelineEnd)
        {
            Notifier.Announce("Playhead must be inside background music to trim start.");
            return;
        }

        var delta = PlayheadPosition - bg.TimelineStart;
        var newIn = bg.InPoint + delta;
        if (bg.OutPoint - newIn < TimeSpan.FromMilliseconds(100))
        {
            Notifier.Announce("Background music must remain at least 0.1 seconds long.");
            return;
        }

        ExecuteBackgroundMusicCommand(new TrimBackgroundMusicCommand(bg, newIn, bg.OutPoint, PlayheadPosition, "start"));
        _audioCues.PlayCutCue();
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void TrimBackgroundMusicEndAtPlayhead()
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded.");
            return;
        }

        if (PlayheadPosition <= bg.TimelineStart || PlayheadPosition >= bg.TimelineEnd)
        {
            Notifier.Announce("Playhead must be inside background music to trim end.");
            return;
        }

        var delta = PlayheadPosition - bg.TimelineStart;
        var newOut = bg.InPoint + delta;
        if (newOut - bg.InPoint < TimeSpan.FromMilliseconds(100))
        {
            Notifier.Announce("Background music must remain at least 0.1 seconds long.");
            return;
        }

        ExecuteBackgroundMusicCommand(new TrimBackgroundMusicCommand(bg, bg.InPoint, newOut, bg.TimelineStart, "end"));
        _audioCues.PlayCutCue();
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void ResetBackgroundMusicTrim()
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded.");
            return;
        }

        var fullOut = bg.SourceDuration > TimeSpan.Zero ? bg.SourceDuration : bg.OutPoint;
        ExecuteBackgroundMusicCommand(new TrimBackgroundMusicCommand(bg, TimeSpan.Zero, fullOut, bg.TimelineStart, "full length"));
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void ApplyBackgroundMusicTiming()
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded.");
            return;
        }

        double startSec = double.IsFinite(BackgroundMusicEditorStartSeconds) ? Math.Max(0.0, BackgroundMusicEditorStartSeconds) : 0.0;
        double inSec = double.IsFinite(BackgroundMusicEditorInSeconds) ? Math.Max(0.0, BackgroundMusicEditorInSeconds) : 0.0;
        double outSec = double.IsFinite(BackgroundMusicEditorOutSeconds) ? Math.Max(inSec + 0.1, BackgroundMusicEditorOutSeconds) : inSec + 0.1;

        if (bg.SourceDuration > TimeSpan.Zero && outSec > bg.SourceDuration.TotalSeconds)
        {
            outSec = bg.SourceDuration.TotalSeconds;
            if (inSec >= outSec)
            {
                inSec = Math.Max(0.0, outSec - 0.1);
            }
        }

        var newStart = TimeSpan.FromSeconds(startSec);
        var newIn = TimeSpan.FromSeconds(inSec);
        var newOut = TimeSpan.FromSeconds(outSec);

        ExecuteBackgroundMusicCommand(new TrimBackgroundMusicCommand(bg, newIn, newOut, newStart, "timing"));
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void IncreaseBackgroundMusicVolume()
    {
        AdjustBackgroundMusicVolume(0.10);
    }

    [RelayCommand]
    public void DecreaseBackgroundMusicVolume()
    {
        AdjustBackgroundMusicVolume(-0.10);
    }

    private void AdjustBackgroundMusicVolume(double delta)
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded.");
            return;
        }

        var updated = Math.Clamp(Math.Round((bg.Volume + delta) * 100.0) / 100.0, 0.0, 1.0);
        bool shouldUnmute = delta > 0 && bg.IsMuted;

        if (Math.Abs(updated - bg.Volume) < 0.001 && !shouldUnmute)
        {
            Notifier.AnnounceVolumeChanged($"Background music '{bg.Name}'", bg.Volume);
            return;
        }

        ExecuteBackgroundMusicCommand(new ChangeBackgroundMusicVolumeCommand(bg, updated, unmute: shouldUnmute));
    }

    [RelayCommand]
    public void ToggleMuteBackgroundMusic()
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded.");
            return;
        }

        ExecuteBackgroundMusicCommand(new ToggleBackgroundMusicMuteCommand(bg));
    }

    [RelayCommand]
    public void SetBackgroundMusicFade(Tuple<double, double> fades)
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null) return;
        ExecuteBackgroundMusicCommand(new SetBackgroundMusicFadeCommand(bg, fades.Item1, fades.Item2));
    }

    [RelayCommand]
    public void CycleBackgroundMusicFadeInSpeed()
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded. Press Ctrl+B to import MP3, WAV, or M4A background music.");
            return;
        }

        var next = BackgroundMusic.NextFadeSpeed(BackgroundMusic.SecondsToFadeSpeed(bg.FadeInSeconds));
        ApplyBackgroundMusicFadeSpeed(isFadeIn: true, next);
    }

    [RelayCommand]
    public void CycleBackgroundMusicFadeOutSpeed()
    {
        var bg = CurrentProject.BackgroundMusic;
        if (bg == null)
        {
            Notifier.Announce("No background music loaded. Press Ctrl+B to import MP3, WAV, or M4A background music.");
            return;
        }

        var next = BackgroundMusic.NextFadeSpeed(BackgroundMusic.SecondsToFadeSpeed(bg.FadeOutSeconds));
        ApplyBackgroundMusicFadeSpeed(isFadeIn: false, next);
    }

    [RelayCommand]
    public void AnnounceBackgroundMusicStatus()
    {
        if (CurrentProject.BackgroundMusic == null)
        {
            Notifier.Announce("No background music loaded. Press Ctrl+B to import MP3, WAV, or M4A background music.");
            return;
        }

        Notifier.AnnounceBackgroundMusicStatus(CurrentProject.BackgroundMusic, CurrentProject.ContentDuration);
    }

    [RelayCommand]
    public void AnnounceCurrentPosition()
    {
        Notifier.AnnounceCurrentPosition(PlayheadPosition, CurrentProject.FrameRate);
    }

    [RelayCommand]
    public void AnnounceProjectOverview()
    {
        var overview = TimelineAccessibilityNotifier.FormatProjectOverview(CurrentProject, _timelineEngine);
        _announcingProjectOverview = true;
        IsProjectOverviewSpeaking = true;
        try
        {
            Notifier.Announce(overview);
        }
        finally
        {
            _announcingProjectOverview = false;
        }
    }

    public void StopProjectOverview()
    {
        if (!IsProjectOverviewSpeaking) return;
        IsProjectOverviewSpeaking = false;
        ProjectOverviewStopped?.Invoke(this, EventArgs.Empty);
        AccessibilityStatus = "Overview stopped.";
    }

    private void ExecuteBackgroundMusicCommand(ICommand command)
    {
        _suppressBackgroundMusicPropertyAnnouncement = true;
        try
        {
            CommandManager.Execute(command);
        }
        finally
        {
            _suppressBackgroundMusicPropertyAnnouncement = false;
        }
    }

    #endregion

    [RelayCommand]
    public async Task AddMusicAtPlayheadAsync(string filePath)
    {
        try
        {
            Notifier.Announce($"Adding music {Path.GetFileName(filePath)} at current point ({CurrentTimecode})...");
            var asset = await _mediaAnalyzer.AnalyzeAssetAsync(filePath);

            if (!CurrentProject.MediaLibrary.Any(a => a.FilePath == asset.FilePath))
            {
                CurrentProject.MediaLibrary.Add(asset);
            }
            SelectedAsset = asset;

            var audioTrack = CurrentProject.Tracks.FirstOrDefault(t => t.Type == TrackType.Audio);
            if (audioTrack == null)
            {
                audioTrack = new Track
                {
                    Name = "Audio / Music",
                    Type = TrackType.Audio,
                    Order = CurrentProject.Tracks.Count
                };
                CurrentProject.Tracks.Add(audioTrack);
            }

            var newClip = new Clip
            {
                Name = asset.Name,
                AssetId = asset.Id,
                AssetPath = asset.FilePath,
                Type = AssetType.Audio,
                InPoint = TimeSpan.Zero,
                OutPoint = asset.Duration > TimeSpan.Zero ? asset.Duration : TimeSpan.FromSeconds(10),
                TimelineStart = PlayheadPosition,
                Volume = 1.0
            };

            int insertIndex = audioTrack.Clips.TakeWhile(c => c.TimelineStart <= PlayheadPosition).Count();
            CommandManager.Execute(new AddClipCommand(audioTrack, newClip, insertIndex));
            SelectedTrack = audioTrack;
            SelectedClip = newClip;

            RefreshProjectTimelineState();
            _audioCues.PlayAddCue();
            Notifier.Announce($"Added music '{asset.Name}' at {TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate)} to {audioTrack.Name}");
        }
        catch (Exception ex)
        {
            CrashLogger.LogError($"Failed to add music '{filePath}'", ex);
            _audioCues.PlayErrorCue();
            Notifier.Announce($"Failed to add music: {ex.Message}");
        }
    }

    [RelayCommand]
    public void AddSelectedAssetAtPlayhead()
    {
        if (SelectedAsset == null)
        {
            Notifier.Announce("No media asset selected. Import media or select an item in the Media Library.");
            return;
        }

        var targetTrack = SelectedAsset.Type == AssetType.Audio
            ? CurrentProject.Tracks.FirstOrDefault(t => t.Type == TrackType.Audio)
            : (SelectedTrack ?? CurrentProject.Tracks.FirstOrDefault(t => t.Type == TrackType.Video));

        if (targetTrack == null)
        {
            targetTrack = new Track
            {
                Name = SelectedAsset.Type == AssetType.Audio ? "Audio / Music" : "Video Track",
                Type = SelectedAsset.Type == AssetType.Audio ? TrackType.Audio : TrackType.Video,
                Order = CurrentProject.Tracks.Count
            };
            CurrentProject.Tracks.Add(targetTrack);
        }

        var newClip = new Clip
        {
            Name = SelectedAsset.Name,
            AssetId = SelectedAsset.Id,
            AssetPath = SelectedAsset.FilePath,
            Type = SelectedAsset.Type,
            InPoint = TimeSpan.Zero,
            OutPoint = SelectedAsset.Duration > TimeSpan.Zero ? SelectedAsset.Duration : TimeSpan.FromSeconds(5),
            TimelineStart = PlayheadPosition,
            Volume = 1.0
        };

        int insertIndex = targetTrack.Clips.TakeWhile(c => c.TimelineStart <= PlayheadPosition).Count();
        CommandManager.Execute(new AddClipCommand(targetTrack, newClip, insertIndex));
        SelectedTrack = targetTrack;
        SelectedClip = newClip;

        RefreshProjectTimelineState();
        _audioCues.PlayAddCue();
        Notifier.AnnounceClipPlaced(SelectedAsset.Name, PlayheadPosition, targetTrack.Name, CurrentProject.FrameRate);
    }

    [RelayCommand]
    public void MoveSelectedClipToPlayhead()
    {
        var track = ResolveOwningTrack(SelectedClip);
        if (SelectedClip == null || track == null)
        {
            Notifier.Announce("No clip selected to move to current point.");
            return;
        }

        SelectedTrack = track;
        var cmd = new MoveClipCommand(track, track, SelectedClip, PlayheadPosition);
        CommandManager.Execute(cmd);
        RefreshProjectTimelineState();
        Notifier.Announce($"Moved clip '{SelectedClip.Name}' to {TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate)}");
    }

    [RelayCommand]
    public void SplitAtPlayhead()
    {
        var targetTrack = ResolveOwningTrack(SelectedClip);
        if (targetTrack == null)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("No track selected to split.");
            return;
        }

        Clip? clipToSplit = null;
        if (SelectedClip != null &&
            targetTrack.Clips.Contains(SelectedClip) &&
            PlayheadPosition > SelectedClip.TimelineStart &&
            PlayheadPosition < SelectedClip.TimelineEnd)
        {
            clipToSplit = SelectedClip;
        }
        else
        {
            clipToSplit = _timelineEngine.GetClipAtTimeOnTrack(targetTrack, PlayheadPosition)
                ?? CurrentProject.Tracks.Select(t => _timelineEngine.GetClipAtTimeOnTrack(t, PlayheadPosition)).FirstOrDefault(c => c != null);
            if (clipToSplit != null)
            {
                targetTrack = ResolveOwningTrack(clipToSplit) ?? targetTrack;
            }
        }

        if (clipToSplit == null)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce(SelectedClip != null
                ? "Playhead must be inside the clip to split it."
                : "No clip at current playhead position to split.");
            return;
        }

        if (PlayheadPosition <= clipToSplit.TimelineStart || PlayheadPosition >= clipToSplit.TimelineEnd)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("Playhead must be inside the clip to split it.");
            return;
        }

        var cmd = new SplitClipCommand(targetTrack, clipToSplit, PlayheadPosition);
        CommandManager.Execute(cmd);
        _audioCues.PlayCutCue();
        SelectedTrack = targetTrack;
        SelectedClip = targetTrack.Clips.FirstOrDefault(c => c.TimelineStart == PlayheadPosition);
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void TrimStartAtPlayhead()
    {
        var track = ResolveOwningTrack(SelectedClip);
        if (SelectedClip == null || track == null)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("No clip selected to trim.");
            return;
        }

        if (PlayheadPosition <= SelectedClip.TimelineStart || PlayheadPosition >= SelectedClip.TimelineEnd)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("Playhead must be inside the selected clip to set In-Point.");
            return;
        }

        var relativeSeconds = (PlayheadPosition - SelectedClip.TimelineStart).TotalSeconds * Math.Max(0.1, SelectedClip.Speed);
        var newInPoint = SelectedClip.InPoint + TimeSpan.FromSeconds(relativeSeconds);

        ICommand cmd = IsRippleEditEnabled
            ? new RippleTrimClipCommand(track, SelectedClip, TrimEdge.Start, newInPoint)
            : new TrimClipCommand(SelectedClip, TrimEdge.Start, newInPoint);

        CommandManager.Execute(cmd);
        _audioCues.PlayCutCue();
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void TrimEndAtPlayhead()
    {
        var track = ResolveOwningTrack(SelectedClip);
        if (SelectedClip == null || track == null)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("No clip selected to trim.");
            return;
        }

        if (PlayheadPosition <= SelectedClip.TimelineStart || PlayheadPosition >= SelectedClip.TimelineEnd)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("Playhead must be inside the selected clip to set Out-Point.");
            return;
        }

        var relativeSeconds = (PlayheadPosition - SelectedClip.TimelineStart).TotalSeconds * Math.Max(0.1, SelectedClip.Speed);
        var newOutPoint = SelectedClip.InPoint + TimeSpan.FromSeconds(relativeSeconds);

        ICommand cmd = IsRippleEditEnabled
            ? new RippleTrimClipCommand(track, SelectedClip, TrimEdge.End, newOutPoint)
            : new TrimClipCommand(SelectedClip, TrimEdge.End, newOutPoint);

        CommandManager.Execute(cmd);
        _audioCues.PlayCutCue();
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void DeleteSelectedClip()
    {
        var track = ResolveOwningTrack(SelectedClip);
        if (SelectedClip == null || track == null)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("No clip selected to delete.");
            return;
        }

        ICommand cmd = IsRippleEditEnabled
            ? new RippleDeleteClipCommand(track, SelectedClip)
            : new RemoveClipCommand(track, SelectedClip);

        CommandManager.Execute(cmd);
        SelectedClip = null;
        _audioCues.PlayDeleteCue();
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void RippleDeleteSelectedClip()
    {
        var track = ResolveOwningTrack(SelectedClip);
        if (SelectedClip == null || track == null)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("No clip selected to ripple delete.");
            return;
        }

        var cmd = new RippleDeleteClipCommand(track, SelectedClip);
        CommandManager.Execute(cmd);
        SelectedClip = null;
        _audioCues.PlayDeleteCue();
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void CloseGapAtPlayhead()
    {
        var track = ResolveOwningTrack(SelectedClip) ?? CurrentProject.Tracks.FirstOrDefault(t => t.Type == TrackType.Video);
        if (track == null) return;

        var gap = _timelineEngine.FindGapAt(track, PlayheadPosition);
        if (gap == null)
        {
            Notifier.Announce("No blank gap found at current playhead position.");
            return;
        }

        var cmd = new CloseGapCommand(track, gap);
        CommandManager.Execute(cmd);
        _audioCues.PlayCutCue();
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void CloseAllGapsOnSelectedTrack()
    {
        var track = ResolveOwningTrack(SelectedClip) ?? CurrentProject.Tracks.FirstOrDefault(t => t.Type == TrackType.Video);
        if (track == null) return;

        var cmd = new CloseAllGapsCommand(track);
        CommandManager.Execute(cmd);
        _audioCues.PlayCutCue();
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void ToggleRippleEditMode()
    {
        IsRippleEditEnabled = !IsRippleEditEnabled;
        Notifier.Announce($"Timeline ripple edit mode {(IsRippleEditEnabled ? "enabled" : "disabled")}");
    }

    [RelayCommand]
    public void ChangeSpeed(double multiplier)
    {
        if (SelectedClip == null)
        {
            Notifier.Announce("No clip selected to change speed.");
            return;
        }

        var cmd = new ChangeClipSpeedCommand(SelectedClip, multiplier);
        CommandManager.Execute(cmd);
        RefreshProjectTimelineState();
    }

    [RelayCommand]
    public void ApplyTransition(TransitionType type)
    {
        if (SelectedClip == null)
        {
            Notifier.Announce("No clip selected to set transition.");
            return;
        }

        var transition = type != TransitionType.None ? new Transition { Type = type, Duration = TimeSpan.FromSeconds(1.0) } : null;
        var cmd = new SetClipTransitionCommand(SelectedClip, isTransitionIn: true, transition);
        CommandManager.Execute(cmd);
    }

    [RelayCommand]
    public void DetachAudio()
    {
        if (SelectedClip == null)
        {
            Notifier.Announce("No clip selected to detach audio.");
            return;
        }
        if (SelectedClip.Type != AssetType.Video)
        {
            Notifier.Announce("Audio can only be detached from video clips.");
            return;
        }

        var cmd = new DetachAudioCommand(CurrentProject, SelectedClip);
        CommandManager.Execute(cmd);
        UpdatePlaybackState(IsPlaying);
    }

    #region Subtitles and Captions Management

    [RelayCommand]
    public void AddCaption(string? text = null)
    {
        var captionText = !string.IsNullOrWhiteSpace(text) ? text : "New Subtitle Text";
        int index = CurrentProject.Captions.Count + 1;
        var start = PlayheadPosition;
        var end = start + TimeSpan.FromSeconds(3);
        var caption = new CaptionItem(index, start, end, captionText);

        var cmd = new AddCaptionCommand(CurrentProject, caption);
        CommandManager.Execute(cmd);
        SelectedCaption = caption;
        _audioCues.PlayAddCue();
        RefreshProjectTimelineState();
        Notifier.Announce($"Added caption #{caption.Index}: '{captionText}' at {start:mm\\:ss}");
    }

    [RelayCommand]
    public void RemoveSelectedCaption()
    {
        if (SelectedCaption == null) return;
        var target = SelectedCaption;
        var cmd = new RemoveCaptionCommand(CurrentProject, target);
        CommandManager.Execute(cmd);
        SelectedCaption = CurrentProject.Captions.FirstOrDefault();
        RefreshProjectTimelineState();
        Notifier.Announce($"Removed caption #{target.Index}.");
    }

    [RelayCommand]
    public void CommitCaptionEdit()
    {
        if (SelectedCaption == null) return;

        var startSec = double.IsFinite(CaptionEditorStartSeconds) ? Math.Max(0, CaptionEditorStartSeconds) : 0.0;
        var endSec = double.IsFinite(CaptionEditorEndSeconds) ? Math.Max(startSec + 0.1, CaptionEditorEndSeconds) : startSec + 0.1;
        var start = TimeSpan.FromSeconds(startSec);
        var end = TimeSpan.FromSeconds(endSec);
        var newValues = new CaptionItem(
            SelectedCaption.Index,
            start,
            end,
            CaptionEditorText,
            string.IsNullOrWhiteSpace(CaptionEditorSpeaker) ? null : CaptionEditorSpeaker.Trim(),
            CaptionEditorStyle);

        var cmd = new UpdateCaptionCommand(SelectedCaption, newValues);
        CommandManager.Execute(cmd);
        RefreshProjectTimelineState();
        Notifier.Announce($"Saved changes to caption #{SelectedCaption.Index}.");
    }

    [RelayCommand]
    public void SplitSelectedCaptionAtPlayhead()
    {
        if (SelectedCaption == null) return;
        if (PlayheadPosition <= SelectedCaption.StartTime || PlayheadPosition >= SelectedCaption.EndTime)
        {
            Notifier.Announce("Playhead must be inside selected caption to split.");
            return;
        }

        var splitPoint = PlayheadPosition;
        var cmd = new SplitCaptionCommand(CurrentProject, SelectedCaption, splitPoint);
        CommandManager.Execute(cmd);
        SelectedCaption = CurrentProject.Captions.FirstOrDefault(c => c.EndTime == splitPoint)
                          ?? CurrentProject.Captions.FirstOrDefault();
        RefreshProjectTimelineState();
        Notifier.Announce("Caption split into two parts.");
    }

    [RelayCommand]
    public void MergeSelectedCaptionWithNext()
    {
        if (SelectedCaption == null) return;
        var list = CurrentProject.Captions.OrderBy(c => c.StartTime).ToList();
        int idx = list.IndexOf(SelectedCaption);
        if (idx < 0 || idx >= list.Count - 1)
        {
            Notifier.Announce("No subsequent caption available to merge with.");
            return;
        }

        var first = SelectedCaption;
        var next = list[idx + 1];
        var mergedStart = first.StartTime < next.StartTime ? first.StartTime : next.StartTime;
        var cmd = new MergeCaptionsCommand(CurrentProject, first, next);
        CommandManager.Execute(cmd);
        SelectedCaption = CurrentProject.Captions.FirstOrDefault(c => c.StartTime == mergedStart)
                          ?? CurrentProject.Captions.FirstOrDefault();
        RefreshProjectTimelineState();
        Notifier.Announce($"Merged caption #{first.Index} with #{next.Index}.");
    }

    [RelayCommand]
    public void ShiftCaptions(double seconds)
    {
        if (CurrentProject.Captions.Count == 0) return;
        var offset = TimeSpan.FromSeconds(seconds);
        var cmd = new ShiftCaptionsCommand(CurrentProject, offset);
        CommandManager.Execute(cmd);
        RefreshProjectTimelineState();
        Notifier.Announce($"Shifted all subtitles by {seconds:+#0.00;-#0.00}s.");
    }

    [RelayCommand]
    public void ShiftCaptionsEarlier() => ShiftCaptions(-0.5);

    [RelayCommand]
    public void ShiftCaptionsLater() => ShiftCaptions(0.5);

    [RelayCommand]
    public void ValidateSubtitles()
    {
        var issues = SrtSubtitleService.ValidateCaptions(CurrentProject.Captions);
        if (issues.Count == 0)
        {
            SubtitleValidationSummary = $"✓ All {CurrentProject.Captions.Count} captions are perfectly valid. No timing or reading speed issues detected.";
            Notifier.Announce("Subtitle validation passed with 0 issues.");
        }
        else
        {
            SubtitleValidationSummary = $"Found {issues.Count} issue(s):\n" + string.Join("\n", issues.Take(4).Select(i => $"• {i.Message}"));
            Notifier.Announce($"Subtitle validation found {issues.Count} potential issues.");
        }
    }

    [RelayCommand]
    public void ImportSubtitlesFile(string filePath)
    {
        try
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            var items = ext == ".vtt"
                ? SrtSubtitleService.LoadVttFile(filePath)
                : SrtSubtitleService.LoadSrtFile(filePath);

            var cmd = new ReplaceCaptionsCommand(CurrentProject, items, Path.GetFileName(filePath));
            CommandManager.Execute(cmd);
            SelectedCaption = CurrentProject.Captions.FirstOrDefault();
            RefreshProjectTimelineState();
        }
        catch (Exception ex)
        {
            Notifier.Announce($"Failed to import subtitles: {ex.Message}");
        }
    }

    [RelayCommand]
    public void ExportSubtitlesFile(string filePath)
    {
        try
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".vtt")
            {
                SrtSubtitleService.SaveVttFile(CurrentProject.Captions, filePath);
            }
            else
            {
                SrtSubtitleService.SaveSrtFile(CurrentProject.Captions, filePath);
            }
            Notifier.Announce($"Exported subtitles to {Path.GetFileName(filePath)}");
        }
        catch (Exception ex)
        {
            Notifier.Announce($"Failed to export subtitles: {ex.Message}");
        }
    }

    [RelayCommand]
    public void ImportSrtFile(string filePath) => ImportSubtitlesFile(filePath);

    [RelayCommand]
    public void ExportSrtFile(string filePath) => ExportSubtitlesFile(filePath);

    #endregion

    #region Titles and Animated Text Overlays Management

    [RelayCommand]
    public void AddTitleCardPreset(TitleCardStyle style)
    {
        TextOverlay overlay = style switch
        {
            TitleCardStyle.LowerThird => TitleCardPresets.CreateLowerThird("Presenter Name", "Designation", PlayheadPosition),
            TitleCardStyle.CinematicHeader => TitleCardPresets.CreateCinematicHeader("EPISODE TITLE", PlayheadPosition),
            TitleCardStyle.BoldHeadline => TitleCardPresets.CreateBoldHeadline("BREAKING HIGHLIGHT", PlayheadPosition),
            TitleCardStyle.Minimalist => TitleCardPresets.CreateMinimalist("Chapter One: The Beginning", PlayheadPosition),
            TitleCardStyle.NeonGlow => TitleCardPresets.CreateNeonGlow("CYBER SOUNDS", PlayheadPosition),
            TitleCardStyle.VintageRetro => TitleCardPresets.CreateVintageRetro("Classic Chronicles", PlayheadPosition),
            _ => new TextOverlay { StartTime = PlayheadPosition, Text = "Title Overlay" }
        };

        var cmd = new AddTextOverlayCommand(CurrentProject, overlay);
        CommandManager.Execute(cmd);
        SelectedOverlay = overlay;
        RefreshProjectTimelineState();
        Notifier.Announce($"Added {style} title card at {PlayheadPosition:mm\\:ss}.");
    }

    [RelayCommand] public void AddLowerThirdPreset() => AddTitleCardPreset(TitleCardStyle.LowerThird);
    [RelayCommand] public void AddCinematicHeaderPreset() => AddTitleCardPreset(TitleCardStyle.CinematicHeader);
    [RelayCommand] public void AddBoldHeadlinePreset() => AddTitleCardPreset(TitleCardStyle.BoldHeadline);
    [RelayCommand] public void AddMinimalistPreset() => AddTitleCardPreset(TitleCardStyle.Minimalist);
    [RelayCommand] public void AddNeonGlowPreset() => AddTitleCardPreset(TitleCardStyle.NeonGlow);
    [RelayCommand] public void AddVintageRetroPreset() => AddTitleCardPreset(TitleCardStyle.VintageRetro);

    [RelayCommand] public void ApplyLowerThirdPreset() => ApplyPresetToSelectedOverlay(TitleCardStyle.LowerThird);
    [RelayCommand] public void ApplyCinematicHeaderPreset() => ApplyPresetToSelectedOverlay(TitleCardStyle.CinematicHeader);
    [RelayCommand] public void ApplyBoldHeadlinePreset() => ApplyPresetToSelectedOverlay(TitleCardStyle.BoldHeadline);
    [RelayCommand] public void ApplyNeonGlowPreset() => ApplyPresetToSelectedOverlay(TitleCardStyle.NeonGlow);

    [RelayCommand]
    public void AddDefaultOverlay()
    {
        AddTitleCardPreset(TitleCardStyle.CinematicHeader);
    }

    [RelayCommand]
    public void RemoveSelectedOverlay()
    {
        if (SelectedOverlay == null) return;
        var target = SelectedOverlay;
        var cmd = new RemoveTextOverlayCommand(CurrentProject, target);
        CommandManager.Execute(cmd);
        SelectedOverlay = CurrentProject.Overlays.FirstOrDefault();
        RefreshProjectTimelineState();
        Notifier.Announce($"Removed title overlay '{target.Text}'.");
    }

    [RelayCommand]
    public void CommitOverlayEdit()
    {
        if (SelectedOverlay == null) return;

        var startSec = double.IsFinite(OverlayEditorStartSeconds) ? Math.Max(0, OverlayEditorStartSeconds) : 0.0;
        var durationSec = double.IsFinite(OverlayEditorDurationSeconds) ? Math.Max(0.5, OverlayEditorDurationSeconds) : 4.0;
        var start = TimeSpan.FromSeconds(startSec);
        var duration = TimeSpan.FromSeconds(durationSec);
        var fontSize = double.IsFinite(OverlayEditorFontSize) ? Math.Clamp(OverlayEditorFontSize, 8.0, 300.0) : 48.0;
        var animDuration = double.IsFinite(OverlayEditorAnimationDuration) ? Math.Max(0.0, OverlayEditorAnimationDuration) : 0.6;
        var borderWidth = Math.Max(0, OverlayEditorBorderWidth);

        var newValues = new TextOverlay
        {
            Text = OverlayEditorText,
            SubtitleText = string.IsNullOrWhiteSpace(OverlayEditorSubtitle) ? null : OverlayEditorSubtitle,
            FontName = OverlayEditorFont,
            FontSize = fontSize,
            ColorHex = OverlayEditorColor,
            BackgroundColorHex = string.IsNullOrWhiteSpace(OverlayEditorBackground) ? null : OverlayEditorBackground,
            Style = OverlayEditorStyle,
            Animation = OverlayEditorAnimation,
            AnimationDuration = animDuration,
            StartTime = start,
            Duration = duration,
            Alignment = OverlayEditorAlignment,
            PositionX = OverlayEditorPosX,
            PositionY = OverlayEditorPosY,
            IsBold = OverlayEditorIsBold,
            IsItalic = OverlayEditorIsItalic,
            BorderColorHex = string.IsNullOrWhiteSpace(OverlayEditorBorderColor) ? null : OverlayEditorBorderColor,
            BorderWidth = borderWidth
        };

        var cmd = new UpdateTextOverlayCommand(SelectedOverlay, newValues);
        CommandManager.Execute(cmd);
        RefreshProjectTimelineState();
        Notifier.Announce($"Updated title card '{SelectedOverlay.Text}'.");
    }

    [RelayCommand]
    public void ApplyPresetToSelectedOverlay(TitleCardStyle style)
    {
        if (SelectedOverlay == null) return;

        TextOverlay template = style switch
        {
            TitleCardStyle.LowerThird => TitleCardPresets.CreateLowerThird(),
            TitleCardStyle.CinematicHeader => TitleCardPresets.CreateCinematicHeader(),
            TitleCardStyle.BoldHeadline => TitleCardPresets.CreateBoldHeadline(),
            TitleCardStyle.Minimalist => TitleCardPresets.CreateMinimalist(),
            TitleCardStyle.NeonGlow => TitleCardPresets.CreateNeonGlow(),
            TitleCardStyle.VintageRetro => TitleCardPresets.CreateVintageRetro(),
            _ => new TextOverlay()
        };

        var cmd = new ApplyTitleCardPresetCommand(SelectedOverlay, template);
        CommandManager.Execute(cmd);
        OnSelectedOverlayChanged(SelectedOverlay);
        RefreshProjectTimelineState();
        Notifier.Announce($"Applied {style} preset to '{SelectedOverlay.Text}'.");
    }

    [RelayCommand]
    public void DuplicateSelectedOverlay()
    {
        if (SelectedOverlay == null) return;

        var dup = SelectedOverlay.Clone();
        dup.StartTime = PlayheadPosition;
        var cmd = new AddTextOverlayCommand(CurrentProject, dup);
        CommandManager.Execute(cmd);
        SelectedOverlay = dup;
        RefreshProjectTimelineState();
        Notifier.Announce($"Duplicated title card at {PlayheadPosition:mm\\:ss}.");
    }

    #endregion

    [RelayCommand]
    public void Undo()
    {
        if (CommandManager.CanUndo)
        {
            CommandManager.Undo();
            _audioCues.PlayUndoCue();
            ValidateSelectionsAfterHistoryChange();
            RefreshProjectTimelineState();
        }
        else
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("Nothing to undo.");
        }
    }

    [RelayCommand]
    public void Redo()
    {
        if (CommandManager.CanRedo)
        {
            CommandManager.Redo();
            _audioCues.PlayRedoCue();
            ValidateSelectionsAfterHistoryChange();
            RefreshProjectTimelineState();
        }
        else
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("Nothing to redo.");
        }
    }

    private void ValidateSelectionsAfterHistoryChange()
    {
        if (SelectedClip != null && !CurrentProject.Tracks.Any(t => t.Clips.Contains(SelectedClip)))
        {
            SelectedClip = null;
        }
        if (SelectedCaption != null && !CurrentProject.Captions.Contains(SelectedCaption))
        {
            SelectedCaption = CurrentProject.Captions.FirstOrDefault();
        }
        else if (SelectedCaption != null)
        {
            OnSelectedCaptionChanged(SelectedCaption);
        }
        if (SelectedOverlay != null && !CurrentProject.Overlays.Contains(SelectedOverlay))
        {
            SelectedOverlay = CurrentProject.Overlays.FirstOrDefault();
        }
        else if (SelectedOverlay != null)
        {
            OnSelectedOverlayChanged(SelectedOverlay);
        }
        SyncBackgroundMusicEditorFields();
        NotifyBackgroundMusicPropertiesChanged();
    }

    private Clip? GetActiveClipAtPlayhead()
    {
        var videoClip = CurrentProject.Tracks
            .Where(t => t.Type == TrackType.Video && !t.IsMuted)
            .SelectMany(t => t.Clips)
            .FirstOrDefault(c => PlayheadPosition >= c.TimelineStart && PlayheadPosition < c.TimelineEnd);
        if (videoClip != null) return videoClip;

        return CurrentProject.Tracks
            .Where(t => t.Type == TrackType.Audio && !t.IsMuted)
            .SelectMany(t => t.Clips)
            .FirstOrDefault(c => PlayheadPosition >= c.TimelineStart && PlayheadPosition < c.TimelineEnd);
    }

    [RelayCommand]
    public void StepForward(int frameCount = 1)
    {
        var before = PlayheadPosition;
        var fps = Math.Max(1.0, CurrentProject.FrameRate);
        var frameDelta = TimeSpan.FromSeconds(frameCount / fps);
        SeekTo(PlayheadPosition + frameDelta, allowSnap: false);
        if (PlayheadPosition == before)
        {
            Notifier.Announce($"End of timeline. Position {TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate)}.");
        }
        else
        {
            Notifier.AnnouncePlayheadMoved(PlayheadPosition, GetActiveClipAtPlayhead(), CurrentProject.FrameRate);
        }
    }

    [RelayCommand]
    public void StepBackward(int frameCount = 1)
    {
        var before = PlayheadPosition;
        var fps = Math.Max(1.0, CurrentProject.FrameRate);
        var frameDelta = TimeSpan.FromSeconds(frameCount / fps);
        var target = PlayheadPosition - frameDelta;
        SeekTo(target < TimeSpan.Zero ? TimeSpan.Zero : target, allowSnap: false);
        if (PlayheadPosition == before && before == TimeSpan.Zero)
        {
            Notifier.Announce($"Start of timeline. Position {TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate)}.");
        }
        else
        {
            Notifier.AnnouncePlayheadMoved(PlayheadPosition, GetActiveClipAtPlayhead(), CurrentProject.FrameRate);
        }
    }

    [RelayCommand]
    public void SelectNextClip()
    {
        if (SelectedTrack == null || SelectedTrack.Clips.Count == 0) return;

        int currentIndex = SelectedClip != null ? SelectedTrack.Clips.IndexOf(SelectedClip) : -1;
        int nextIndex = Math.Min(SelectedTrack.Clips.Count - 1, currentIndex + 1);
        SelectedClip = SelectedTrack.Clips[nextIndex];
        SeekTo(SelectedClip.TimelineStart, allowSnap: false);
        Notifier.AnnounceClipSelected(SelectedClip, nextIndex, SelectedTrack.Clips.Count);
    }

    [RelayCommand]
    public void SelectPreviousClip()
    {
        if (SelectedTrack == null || SelectedTrack.Clips.Count == 0) return;

        int currentIndex = SelectedClip != null ? SelectedTrack.Clips.IndexOf(SelectedClip) : 1;
        int prevIndex = Math.Max(0, currentIndex - 1);
        SelectedClip = SelectedTrack.Clips[prevIndex];
        SeekTo(SelectedClip.TimelineStart, allowSnap: false);
        Notifier.AnnounceClipSelected(SelectedClip, prevIndex, SelectedTrack.Clips.Count);
    }

    public void SeekTo(TimeSpan targetTime, bool allowSnap = true)
    {
        if (IsPreviewingAroundCut)
        {
            StopPreviewAroundCut();
        }

        var previous = PlayheadPosition;
        var hitBoundary = false;
        var clamped = targetTime;

        if (clamped < TimeSpan.Zero)
        {
            clamped = TimeSpan.Zero;
            hitBoundary = true;
        }

        if (CurrentProject.Duration <= TimeSpan.Zero)
        {
            clamped = TimeSpan.Zero;
            hitBoundary = true;
        }
        else if (clamped > CurrentProject.Duration)
        {
            clamped = CurrentProject.Duration;
            hitBoundary = true;
        }

        if (allowSnap && IsSnappingEnabled && !IsPlaying)
        {
            clamped = _timelineEngine.SnapTime(CurrentProject, clamped);
        }

        PlayheadPosition = clamped;
        CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
        OnPropertyChanged(nameof(PlayheadSeconds));

        if (IsPlaying)
        {
            _playbackStartTime = PlayheadPosition;
            _playbackStopwatch.Restart();
        }

        UpdatePlaybackState(IsPlaying);

        if (hitBoundary || (clamped == previous && (clamped == TimeSpan.Zero || clamped == CurrentProject.Duration)))
        {
            _audioCues.PlayBoundaryCue();
        }
        else if (clamped < previous)
        {
            _audioCues.PlaySeekEarlierCue();
        }
        else if (clamped > previous)
        {
            _audioCues.PlaySeekLaterCue();
        }
    }

    [RelayCommand]
    public async Task ExportVideoAsync(ExportSettings settings)
    {
        await ExportVideoAsync(settings, CancellationToken.None);
    }

    public async Task ExportVideoAsync(ExportSettings settings, CancellationToken ct)
    {
        if (IsPlaying) PausePlayback();

        IsExporting = true;
        ExportProgress = 0.0;
        Notifier.Announce($"Exporting video to {Path.GetFileName(settings.OutputPath)}...");

        var progress = new Progress<double>(p => ExportProgress = p);
        var result = await _mediaExporter.ExportProjectAsync(CurrentProject, settings, progress, ct);

        IsExporting = false;
        if (result.WasCancelled)
        {
            Notifier.Announce("Export cancelled.");
        }
        else if (result.Success)
        {
            Notifier.Announce($"Export completed successfully! File saved to {result.OutputFilePath}");
        }
        else
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce($"Export failed: {result.ErrorMessage}");
        }
    }

    // Phase 8: Audio Fade Commands
    [RelayCommand]
    public void SetClipAudioFade(Tuple<double, double> fades)
    {
        if (SelectedClip == null) return;
        var cmd = new SetAudioFadeCommand(SelectedClip, fades.Item1, fades.Item2);
        CommandManager.Execute(cmd);
    }

    // Phase 9: Transformation Commands
    [RelayCommand]
    public void RotateSelectedClip(int angle = -1)
    {
        if (SelectedClip == null)
        {
            Notifier.Announce("No clip selected to rotate.");
            return;
        }
        var cmd = new RotateClipCommand(SelectedClip, angle);
        CommandManager.Execute(cmd);
        _audioCues.PlayCutCue();
    }

    [RelayCommand]
    public void ToggleFlipHorizontal()
    {
        if (SelectedClip == null)
        {
            Notifier.Announce("No clip selected to flip.");
            return;
        }
        var cmd = new ToggleClipFlipCommand(SelectedClip, true);
        CommandManager.Execute(cmd);
        _audioCues.PlayCutCue();
    }

    [RelayCommand]
    public void ToggleFlipVertical()
    {
        if (SelectedClip == null)
        {
            Notifier.Announce("No clip selected to flip.");
            return;
        }
        var cmd = new ToggleClipFlipCommand(SelectedClip, false);
        CommandManager.Execute(cmd);
        _audioCues.PlayCutCue();
    }

    [RelayCommand]
    public void SetSelectedClipPanZoom(PanZoomType type)
    {
        if (SelectedClip == null)
        {
            Notifier.Announce("No clip selected for Pan & Zoom.");
            return;
        }
        var cmd = new SetPanZoomCommand(SelectedClip, type);
        CommandManager.Execute(cmd);
    }

    // Phase 10: Marker & Snapping Commands
    [RelayCommand]
    public void AddMarkerAtPlayhead()
    {
        var markerNumber = CurrentProject.Markers.Count + 1;
        var newMarker = new TimelineMarker(PlayheadPosition, $"Marker {markerNumber}", "#FFCC00");
        var cmd = new AddMarkerCommand(CurrentProject, newMarker);
        CommandManager.Execute(cmd);
        _audioCues.PlayAddCue();
        Notifier.Announce($"Added marker at {TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate)}");
    }

    [RelayCommand]
    public void JumpToNextMarker()
    {
        var nextMarker = CurrentProject.Markers
            .Where(m => m.Time > PlayheadPosition)
            .OrderBy(m => m.Time)
            .FirstOrDefault();

        if (nextMarker != null)
        {
            SeekTo(nextMarker.Time, allowSnap: false);
            Notifier.Announce($"Jumped to {nextMarker.Label} at {TimelineEngine.FormatTimecode(nextMarker.Time, CurrentProject.FrameRate)}");
        }
        else
        {
            _audioCues.PlayBoundaryCue();
            Notifier.Announce("No more markers ahead.");
        }
    }

    [RelayCommand]
    public void JumpToPreviousMarker()
    {
        var prevMarker = CurrentProject.Markers
            .Where(m => m.Time < PlayheadPosition)
            .OrderByDescending(m => m.Time)
            .FirstOrDefault();

        if (prevMarker != null)
        {
            SeekTo(prevMarker.Time, allowSnap: false);
            Notifier.Announce($"Jumped to {prevMarker.Label} at {TimelineEngine.FormatTimecode(prevMarker.Time, CurrentProject.FrameRate)}");
        }
        else
        {
            _audioCues.PlayBoundaryCue();
            Notifier.Announce("No previous markers.");
        }
    }

    // Speech & Silence Navigation (FFmpeg silencedetect, cached per clip source)
    private Clip? ResolveSpeechTargetClip()
    {
        if (SelectedClip != null && !string.IsNullOrWhiteSpace(SelectedClip.AssetPath))
            return SelectedClip;

        var atPlayhead = GetActiveClipAtPlayhead();
        if (atPlayhead != null && !string.IsNullOrWhiteSpace(atPlayhead.AssetPath))
            return atPlayhead;

        return SelectedTrack?.Clips.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.AssetPath))
            ?? CurrentProject.Tracks.SelectMany(t => t.Clips).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.AssetPath));
    }

    private async Task<SilenceDetectionResult> DetectSpeechForClipAsync(Clip clip)
    {
        var sourceAsset = CurrentProject.MediaLibrary.FirstOrDefault(a =>
            string.Equals(a.Id, clip.AssetId, StringComparison.Ordinal) ||
            string.Equals(a.FilePath, clip.AssetPath, StringComparison.OrdinalIgnoreCase));

        var knownDuration = sourceAsset?.Duration > TimeSpan.Zero
            ? sourceAsset.Duration
            : clip.OutPoint;

        return await _speechDetector.DetectAsync(clip.AssetPath, knownDuration);
    }

    [RelayCommand]
    public async Task JumpToNextSpeechAsync()
    {
        var clip = ResolveSpeechTargetClip();
        if (clip == null)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("No clip with audio available for speech detection.");
            return;
        }

        try
        {
            var detection = await DetectSpeechForClipAsync(clip);
            var segments = SilenceDetector.MapToTimeline(clip, detection.SpeechSegments);
            if (segments.Count == 0)
            {
                _audioCues.PlayBoundaryCue();
                Notifier.Announce($"No spoken segments detected in '{clip.Name}'.");
                return;
            }

            var nextStart = SilenceDetector.FindNextSpeechStart(PlayheadPosition, segments);
            if (nextStart.HasValue)
            {
                SeekTo(nextStart.Value, allowSnap: false);
                Notifier.Announce($"Next speech at {TimelineEngine.FormatTimecode(nextStart.Value, CurrentProject.FrameRate)} in '{clip.Name}'.");
            }
            else
            {
                _audioCues.PlayBoundaryCue();
                Notifier.Announce($"No more spoken segments ahead in '{clip.Name}'.");
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning($"[Speech] JumpToNextSpeech failed for '{clip.Name}': {ex.Message}");
            _audioCues.PlayErrorCue();
            Notifier.Announce($"Could not analyze speech in '{clip.Name}': {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task JumpToPreviousSpeechAsync()
    {
        var clip = ResolveSpeechTargetClip();
        if (clip == null)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("No clip with audio available for speech detection.");
            return;
        }

        try
        {
            var detection = await DetectSpeechForClipAsync(clip);
            var segments = SilenceDetector.MapToTimeline(clip, detection.SpeechSegments);
            if (segments.Count == 0)
            {
                _audioCues.PlayBoundaryCue();
                Notifier.Announce($"No spoken segments detected in '{clip.Name}'.");
                return;
            }

            var prevStart = SilenceDetector.FindPreviousSpeechStart(PlayheadPosition, segments);
            if (prevStart.HasValue)
            {
                SeekTo(prevStart.Value, allowSnap: false);
                Notifier.Announce($"Previous speech at {TimelineEngine.FormatTimecode(prevStart.Value, CurrentProject.FrameRate)} in '{clip.Name}'.");
            }
            else
            {
                _audioCues.PlayBoundaryCue();
                Notifier.Announce($"No earlier spoken segments in '{clip.Name}'.");
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning($"[Speech] JumpToPreviousSpeech failed for '{clip.Name}': {ex.Message}");
            _audioCues.PlayErrorCue();
            Notifier.Announce($"Could not analyze speech in '{clip.Name}': {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task TrimToSilenceAsync()
    {
        var clip = SelectedClip;
        var track = ResolveOwningTrack(clip);
        if (clip == null || track == null)
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce("Select a clip to trim to silence.");
            return;
        }

        if (string.IsNullOrWhiteSpace(clip.AssetPath))
        {
            _audioCues.PlayErrorCue();
            Notifier.Announce($"Clip '{clip.Name}' has no source audio file to analyze.");
            return;
        }

        try
        {
            var detection = await DetectSpeechForClipAsync(clip);
            var proposal = SilenceDetector.ComputeTrimToSilence(clip, detection, PlayheadPosition);
            if (proposal == null)
            {
                _audioCues.PlayBoundaryCue();
                Notifier.Announce($"No silence found to trim on '{clip.Name}'.");
                return;
            }

            ICommand cmd = IsRippleEditEnabled
                ? new RippleTrimClipCommand(track, clip, proposal.Edge, proposal.NewSourcePoint)
                : new TrimClipCommand(clip, proposal.Edge, proposal.NewSourcePoint);

            CommandManager.Execute(cmd);
            _audioCues.PlayCutCue();
            RefreshProjectTimelineState();

            var edgeLabel = proposal.Edge == TrimEdge.Start ? "head" : "tail";
            Notifier.Announce(
                $"Trimmed {edgeLabel} of '{clip.Name}' to silence, removed {TimelineAccessibilityNotifier.FormatAccessibleDuration(proposal.TrimmedAmount)}. New duration {TimelineAccessibilityNotifier.FormatAccessibleDuration(clip.TimelineDuration)}.");
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning($"[Speech] TrimToSilence failed for '{clip.Name}': {ex.Message}");
            _audioCues.PlayErrorCue();
            Notifier.Announce($"Could not trim '{clip.Name}' to silence: {ex.Message}");
        }
    }

    [RelayCommand]
    public void DeleteMarker(TimelineMarker marker)
    {
        if (marker == null) return;
        var cmd = new RemoveMarkerCommand(CurrentProject, marker);
        CommandManager.Execute(cmd);
        Notifier.Announce($"Removed {marker.Label}");
    }

    [RelayCommand]
    public void ToggleSnapping()
    {
        IsSnappingEnabled = !IsSnappingEnabled;
        Notifier.Announce($"Timeline magnetic snapping {(IsSnappingEnabled ? "enabled" : "disabled")}");
    }
}
