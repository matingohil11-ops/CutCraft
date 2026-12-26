using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutCraft.Core.Accessibility;
using CutCraft.Core.Diagnostics;
using CutCraft.Core.Models;
using CutCraft.Core.Serialization;
using CutCraft.Core.Services;
using CutCraft.Core.Timeline;

namespace CutCraft.Core.ViewModels;

public partial class ProjectViewerViewModel : ObservableObject, IDisposable
{
    private readonly TimelineEngine _timelineEngine;
    private readonly ISpeechService _speechService;
    private readonly IPlaybackTimer? _playbackTimer;
    private readonly IProjectFilePicker? _filePicker;
    private readonly Func<TimeSpan>? _elapsedProvider;
    private readonly Stopwatch _playbackStopwatch = new();
    private TimeSpan _playbackStartTime = TimeSpan.Zero;
    private bool _announcingProjectOverview;
    private bool _disposed;

    public TimelineAccessibilityNotifier Notifier { get; }
    public ISpeechService SpeechService => _speechService;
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
    private string _accessibilityStatus = "Ready. Press Ctrl+O to open a project, Ctrl+Space or K to play or pause, or Ctrl+Shift+O for a project overview.";

    [ObservableProperty]
    private string _emptyListMessage = "No clips in project. Press Ctrl+O to open a project file.";

    [ObservableProperty]
    private bool _hasRows;

    public string ProjectTitle => $"CutCraft — {CurrentProject.Name}";

    public string TotalDurationDisplay => TimelineEngine.FormatTimecode(CurrentProject.Duration, CurrentProject.FrameRate);

    public ProjectViewerViewModel(
        ISpeechService? speechService = null,
        IPlaybackTimer? playbackTimer = null,
        IProjectFilePicker? filePicker = null,
        TimelineEngine? timelineEngine = null,
        Func<TimeSpan>? elapsedProvider = null)
    {
        _speechService = speechService ?? NoOpSpeechService.Instance;
        _playbackTimer = playbackTimer;
        _filePicker = filePicker;
        _timelineEngine = timelineEngine ?? new TimelineEngine();
        _elapsedProvider = elapsedProvider;

        Notifier = new TimelineAccessibilityNotifier(new SpeechServiceAnnouncer(_speechService));
        Notifier.SpokenMessageGenerated += (_, msg) =>
        {
            if (!_announcingProjectOverview)
            {
                IsProjectOverviewSpeaking = false;
            }
            AccessibilityStatus = msg;
        };

        if (_playbackTimer != null)
        {
            _playbackTimer.Interval = TimeSpan.FromMilliseconds(20);
            _playbackTimer.Tick += PlaybackTimer_Tick;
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
            if (IsPlaying)
            {
                PausePlayback();
            }

            var loaded = ProjectSerializer.LoadFromFile(filePath);
            CurrentProject = loaded;
            CurrentProject.IsDirty = false;
            CurrentProjectFilePath = filePath;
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
            Notifier.Announce("Timeline is empty. Open a project with clips to begin.");
            return;
        }

        if (PlayheadPosition >= CurrentProject.Duration)
        {
            PlayheadPosition = TimeSpan.Zero;
            CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
        }

        IsPlaying = true;
        PlayPauseButtonText = "Pause";
        PlayPauseAccessibleName = "Pause";
        _playbackStartTime = PlayheadPosition;
        if (_elapsedProvider == null)
        {
            _playbackStopwatch.Restart();
        }
        _playbackTimer?.Start();

        CrashLogger.LogInfo($"[Playback] Playing from {PlayheadPosition:hh\\:mm\\:ss\\.ff} (Duration={CurrentProject.Duration:hh\\:mm\\:ss\\.ff})");
        Notifier.Announce("Playing");
    }

    public void PausePlayback()
    {
        IsPlaying = false;
        PlayPauseButtonText = "Play";
        PlayPauseAccessibleName = "Play";
        _playbackStopwatch.Stop();
        _playbackTimer?.Stop();

        CrashLogger.LogInfo($"[Playback] Paused at {PlayheadPosition:hh\\:mm\\:ss\\.ff}");
        Notifier.Announce("Paused");
    }

    private void PlaybackTimer_Tick(object? sender, EventArgs e)
    {
        if (!IsPlaying)
        {
            return;
        }

        var elapsed = _elapsedProvider != null ? _elapsedProvider() : _playbackStopwatch.Elapsed;
        var scaledElapsed = TimeSpan.FromSeconds(elapsed.TotalSeconds * PlaybackSpeed);
        var newPosition = _playbackStartTime + scaledElapsed;

        if (CurrentProject.Duration > TimeSpan.Zero && newPosition >= CurrentProject.Duration)
        {
            PlayheadPosition = CurrentProject.Duration;
            CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
            PausePlayback();
            Notifier.Announce("Reached end of timeline.");
            return;
        }

        PlayheadPosition = newPosition;
        CurrentTimecode = TimelineEngine.FormatTimecode(PlayheadPosition, CurrentProject.FrameRate);
    }

    [RelayCommand]
    public void AnnounceProjectOverview()
    {
        var overview = TimelineAccessibilityNotifier.FormatProjectOverview(CurrentProject, _timelineEngine);
        _announcingProjectOverview = true;
        IsProjectOverviewSpeaking = true;
        try
        {
            _speechService.Stop();
            Notifier.Announce(overview);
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

        IsProjectOverviewSpeaking = false;
        _speechService.Stop();
        _speechService.Speak("Overview stopped.", interrupt: true);
        ProjectOverviewStopped?.Invoke(this, EventArgs.Empty);
        AccessibilityStatus = "Overview stopped.";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _playbackStopwatch.Stop();
        if (_playbackTimer != null)
        {
            _playbackTimer.Tick -= PlaybackTimer_Tick;
            _playbackTimer.Stop();
            _playbackTimer.Dispose();
        }
    }
}
