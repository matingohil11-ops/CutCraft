using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutCraft.Core.Accessibility;
using CutCraft.Core.Diagnostics;
using CutCraft.Core.Models;
using CutCraft.Core.Playback;
using CutCraft.Core.Serialization;
using CutCraft.Core.Services;
using CutCraft.Core.Timeline;

namespace CutCraft.Core.ViewModels;

public partial class ProjectViewerViewModel : ObservableObject, IDisposable
{
    private readonly TimelineEngine _timelineEngine;
    private readonly ISpeechService _speechService;
    private readonly IAudioPlaybackPlayer? _audioPlayer;
    private readonly IProjectFilePicker? _filePicker;
    private readonly Func<string, bool> _fileExists;
    private readonly Action<Action> _uiDispatcher;
    private Track? _activeTrack;
    private Clip? _activeClip;
    private string? _loadedMediaPath;
    private bool _announcingProjectOverview;
    private bool _manualStopInProgress;
    private bool _disposed;

    public TimelineAccessibilityNotifier Notifier { get; }
    public ISpeechService SpeechService => _speechService;
    public SpeechResult? LastSpeechResult { get; private set; }
    public ObservableCollection<TimelineClipRow> TimelineRows { get; } = new();

    public bool IsProjectOverviewSpeaking { get; private set; }
    public event EventHandler? ProjectOverviewStopped;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProjectTitle))]
    [NotifyPropertyChangedFor(nameof(TotalDurationDisplay))]
    private Project _currentProject = Project.CreateDefault("My First Video");

    [ObservableProperty]
    private string? _currentProjectFilePath;

    [ObservableProperty]
    private TimelineClipRow? _selectedRow;

    [ObservableProperty]
    private TimeSpan _playheadPosition = TimeSpan.Zero;

    [ObservableProperty]
    private string _currentTimecode = "00:00:00;00";

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private string _playPauseButtonText = "Play";

    [ObservableProperty]
    private string _playPauseAccessibleName = "Play";

    [ObservableProperty]
    private double _playbackSpeed = 1.0;

    [ObservableProperty]
    private string _accessibilityStatus = "Ready. Press Ctrl+O to open a project, Ctrl+Space or K to play or pause, Ctrl+Shift+O for a project overview, or Escape to stop speech.";

    [ObservableProperty]
    private string _emptyListMessage = "No clips in project. Press Ctrl+O to open a project file.";

    [ObservableProperty]
    private bool _hasRows;

    public string ProjectTitle => $"CutCraft — {CurrentProject.Name}";

    public string TotalDurationDisplay => TimelineEngine.FormatTimecode(CurrentProject.Duration, CurrentProject.FrameRate);

    public ProjectViewerViewModel(
        ISpeechService? speechService = null,
        IAudioPlaybackPlayer? audioPlayer = null,
        IProjectFilePicker? filePicker = null,
        TimelineEngine? timelineEngine = null,
        Func<string, bool>? fileExists = null,
        Action<Action>? uiDispatcher = null)
    {
        _speechService = speechService ?? LinuxSpeechService.Instance;
        _audioPlayer = audioPlayer;
        _filePicker = filePicker;
        _timelineEngine = timelineEngine ?? new TimelineEngine();
        _fileExists = fileExists ?? File.Exists;
        _uiDispatcher = uiDispatcher ?? (static action => action());

        // Route all Notifier announcements through SpeakAnnouncement so every message goes through ISpeechService exactly once.
        Notifier = new TimelineAccessibilityNotifier(announcer: null);
        Notifier.SpokenMessageGenerated += (_, msg) => SpeakAnnouncement(msg, interrupt: false);

        if (_audioPlayer != null)
        {
            _audioPlayer.TimeChanged += OnPlayerTimeChanged;
            _audioPlayer.StateChanged += OnPlayerStateChanged;
        }

        RebuildTimelineRows();
    }

    public static List<TimelineClipRow> BuildTimelineRows(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var rows = new List<TimelineClipRow>();
        foreach (var track in project.Tracks.OrderBy(t => t.Order))
        {
            var orderedClips = track.Clips.OrderBy(c => c.TimelineStart).ToList();
            if (orderedClips.Count == 0)
            {
                rows.Add(new TimelineClipRow(
                    track.Name,
                    track.Type,
                    track.Order,
                    "(empty)",
                    TimeSpan.Zero,
                    TimeSpan.Zero,
                    IsEmptyTrack: true));
                continue;
            }

            foreach (var clip in orderedClips)
            {
                rows.Add(new TimelineClipRow(
                    track.Name,
                    track.Type,
                    track.Order,
                    clip.Name,
                    clip.TimelineStart,
                    clip.TimelineDuration,
                    IsEmptyTrack: false));
            }
        }

        return rows;
    }

    public void RebuildTimelineRows()
    {
        TimelineRows.Clear();
        foreach (var row in BuildTimelineRows(CurrentProject))
        {
            TimelineRows.Add(row);
        }

        HasRows = TimelineRows.Count > 0;
        SelectedRow = TimelineRows.FirstOrDefault();
        EmptyListMessage = TimelineRows.Count == 0
            ? "No tracks or clips in project. Press Ctrl+O to open a project file."
            : string.Empty;
        OnPropertyChanged(nameof(TotalDurationDisplay));
    }

    [RelayCommand]
    public async Task OpenProjectAsync()
    {
        if (_filePicker == null)
        {
            Notifier.Announce("File picker is not available.");
            return;
        }

        var path = await _filePicker.PickOpenProjectFileAsync();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        OpenProject(path);
    }

    public void OpenProject(string filePath)
    {
        try
        {
            StopPlayerInternal();

            var loaded = ProjectSerializer.LoadFromFile(filePath);
            CurrentProject = loaded;
            CurrentProject.IsDirty = false;
            CurrentProjectFilePath = filePath;
            _activeTrack = null;
            _activeClip = null;
            _loadedMediaPath = null;
            PlayheadPosition = TimeSpan.Zero;
            CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
            RebuildTimelineRows();
            Notifier.Announce($"Loaded project {CurrentProject.Name}");
        }
        catch (Exception ex)
        {
            CrashLogger.LogError($"Failed to open project '{filePath}'", ex);
            Notifier.Announce($"Error loading project: {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task TogglePlayPauseAsync()
    {
        if (IsPlaying)
        {
            PausePlayback();
        }
        else
        {
            await StartPlaybackAsync();
        }
    }

    public async Task StartPlaybackAsync()
    {
        if (CurrentProject.Duration <= TimeSpan.Zero)
        {
            Notifier.Announce("Timeline is empty. Open a project with clips to begin.");
            return;
        }

        if (PlayheadPosition >= CurrentProject.Duration)
        {
            PlayheadPosition = TimeSpan.Zero;
            CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
        }

        var match = TimelinePlaybackMapper.FindActiveClip(CurrentProject, PlayheadPosition);
        if (match == null)
        {
            Notifier.Announce("No clip at current playhead position.");
            return;
        }

        if (string.IsNullOrWhiteSpace(match.Clip.AssetPath))
        {
            Notifier.Announce($"Media file missing for clip '{match.Clip.Name}': no file path specified.");
            return;
        }

        if (!_fileExists(match.Clip.AssetPath))
        {
            Notifier.Announce($"Media file missing for clip '{match.Clip.Name}': {match.Clip.AssetPath}");
            return;
        }

        if (_audioPlayer == null)
        {
            Notifier.Announce("Audio player is not available.");
            return;
        }

        try
        {
            if (!string.Equals(_loadedMediaPath, match.Clip.AssetPath, StringComparison.Ordinal))
            {
                await _audioPlayer.OpenAsync(match.Clip.AssetPath);
                _loadedMediaPath = match.Clip.AssetPath;
            }

            _activeTrack = match.Track;
            _activeClip = match.Clip;

            var (effectiveVolume, isMuted) = TimelineEngine.ComputePreviewAudio(
                match.Clip,
                match.Track,
                CurrentProject.MasterVolume,
                CurrentProject.IsMasterMuted,
                PlayheadPosition);
            _audioPlayer.Volume = isMuted ? 0.0 : effectiveVolume;
            _audioPlayer.PlaybackRate = Math.Clamp(match.Clip.Speed * PlaybackSpeed, 0.25, 4.0);

            var targetSourceTime = TimelinePlaybackMapper.TimelineToSourcePosition(match.Clip, PlayheadPosition);
            _audioPlayer.Seek(targetSourceTime);

            SetPlayingUiState(true);
            _audioPlayer.Play();

            CrashLogger.LogInfo($"[Playback] Playing '{match.Clip.Name}' from {PlayheadPosition:hh\\:mm\\:ss\\.ff} (source {targetSourceTime:hh\\:mm\\:ss\\.ff})");
            Notifier.Announce("Playing");
        }
        catch (Exception ex)
        {
            SetPlayingUiState(false);
            CrashLogger.LogError($"[Playback] Failed to play '{match.Clip.AssetPath}'", ex);
            Notifier.Announce($"Error playing audio for '{match.Clip.Name}': {ex.Message}");
        }
    }

    public void PausePlayback()
    {
        _manualStopInProgress = true;
        try
        {
            _audioPlayer?.Pause();
        }
        finally
        {
            _manualStopInProgress = false;
        }

        SetPlayingUiState(false);
        CrashLogger.LogInfo($"[Playback] Paused at {PlayheadPosition:hh\\:mm\\:ss\\.ff}");
        Notifier.Announce("Paused");
    }

    public async Task SeekToAsync(TimeSpan targetPosition)
    {
        var clamped = targetPosition < TimeSpan.Zero ? TimeSpan.Zero : targetPosition;
        if (CurrentProject.Duration <= TimeSpan.Zero)
        {
            clamped = TimeSpan.Zero;
        }
        else if (clamped > CurrentProject.Duration)
        {
            clamped = CurrentProject.Duration;
        }

        PlayheadPosition = clamped;
        CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);

        if (_audioPlayer == null)
        {
            return;
        }

        var match = TimelinePlaybackMapper.FindActiveClip(CurrentProject, clamped);
        if (match == null)
        {
            _activeTrack = null;
            _activeClip = null;
            if (IsPlaying)
            {
                PausePlayback();
                Notifier.Announce("No clip at current playhead position.");
            }
            return;
        }

        if (_activeClip == match.Clip && string.Equals(_loadedMediaPath, match.Clip.AssetPath, StringComparison.Ordinal))
        {
            var sourcePos = TimelinePlaybackMapper.TimelineToSourcePosition(match.Clip, clamped);
            _audioPlayer.Seek(sourcePos);
            return;
        }

        if (IsPlaying)
        {
            StopPlayerInternal();
            await StartPlaybackAsync();
        }
        else
        {
            _activeTrack = match.Track;
            _activeClip = match.Clip;
        }
    }

    public string ActiveSpeechBackend => _speechService.GetActiveBackend();

    public string ReportStartupSpeechBackend()
    {
        var backend = _speechService.GetActiveBackend();
        var message = $"Speech backend: {backend}.";
        CrashLogger.LogInfo($"[Speech] Startup backend check: {backend}");
        SpeakAnnouncement(message, interrupt: false);
        return message;
    }

    [RelayCommand]
    public void AnnounceProjectOverview()
    {
        var overview = TimelineAccessibilityNotifier.FormatProjectOverview(CurrentProject, _timelineEngine);
        _announcingProjectOverview = true;
        IsProjectOverviewSpeaking = true;
        try
        {
            SpeakAnnouncement(overview, interrupt: true);
        }
        finally
        {
            _announcingProjectOverview = false;
        }
    }

    [RelayCommand]
    public void StopProjectOverview()
    {
        if (!IsProjectOverviewSpeaking)
        {
            return;
        }

        CancelSpeech();
    }

    [RelayCommand]
    public void CancelSpeech()
    {
        bool wasOverview = IsProjectOverviewSpeaking;
        IsProjectOverviewSpeaking = false;
        LastSpeechResult = _speechService.Stop();
        AccessibilityStatus = wasOverview ? "Overview stopped." : "Speech stopped.";
        if (wasOverview)
        {
            ProjectOverviewStopped?.Invoke(this, EventArgs.Empty);
        }
    }

    private SpeechResult SpeakAnnouncement(string message, bool interrupt)
    {
        if (!_announcingProjectOverview)
        {
            IsProjectOverviewSpeaking = false;
        }

        AccessibilityStatus = message;
        var result = _speechService.Speak(message, interrupt);
        LastSpeechResult = result;
        return result;
    }

    private void OnPlayerTimeChanged(object? sender, TimeSpan sourceTime)
    {
        _uiDispatcher(() =>
        {
            if (_disposed || !IsPlaying || _activeClip == null)
            {
                return;
            }

            var timelinePos = TimelinePlaybackMapper.SourceToTimelinePosition(_activeClip, sourceTime);
            PlayheadPosition = timelinePos;
            CurrentTimecode = TimelineEngine.FormatTimecode(timelinePos, CurrentProject.FrameRate);

            if (sourceTime >= _activeClip.OutPoint)
            {
                HandleActiveClipEnded();
            }
        });
    }

    private void OnPlayerStateChanged(object? sender, AudioPlaybackState state)
    {
        _uiDispatcher(() =>
        {
            if (_disposed || _manualStopInProgress)
            {
                return;
            }

            if (state == AudioPlaybackState.Stopped && IsPlaying)
            {
                HandleActiveClipEnded();
            }
        });
    }

    private void HandleActiveClipEnded()
    {
        if (_activeClip != null)
        {
            PlayheadPosition = _activeClip.TimelineEnd;
            CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
        }

        _manualStopInProgress = true;
        try
        {
            _audioPlayer?.Pause();
        }
        finally
        {
            _manualStopInProgress = false;
        }

        SetPlayingUiState(false);

        if (CurrentProject.Duration > TimeSpan.Zero && PlayheadPosition >= CurrentProject.Duration)
        {
            Notifier.Announce("Reached end of timeline.");
        }
        else
        {
            Notifier.Announce("Paused");
        }
    }

    private void StopPlayerInternal()
    {
        _manualStopInProgress = true;
        try
        {
            _audioPlayer?.Stop();
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning($"[Playback] Error stopping audio player: {ex.Message}");
        }
        finally
        {
            _manualStopInProgress = false;
        }

        SetPlayingUiState(false);
    }

    private void SetPlayingUiState(bool playing)
    {
        IsPlaying = playing;
        PlayPauseButtonText = playing ? "Pause" : "Play";
        PlayPauseAccessibleName = playing ? "Pause" : "Play";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_audioPlayer != null)
        {
            _audioPlayer.TimeChanged -= OnPlayerTimeChanged;
            _audioPlayer.StateChanged -= OnPlayerStateChanged;
            _audioPlayer.Dispose();
        }
    }
}
