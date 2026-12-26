using CutCraft.Core.Accessibility;
using CutCraft.Core.Models;
using CutCraft.Core.Serialization;
using CutCraft.Core.Services;
using CutCraft.Core.Timeline;
using CutCraft.Core.ViewModels;
using Xunit;

namespace CutCraft.Core.Tests;

public class ProjectViewerViewModelTests
{
    private sealed class RecordingSpeechService : ISpeechService
    {
        public List<(string Text, bool Interrupt)> Spoken { get; } = new();
        public int StopCount { get; private set; }

        public void Speak(string text, bool interrupt = false)
        {
            Spoken.Add((text, interrupt));
        }

        public void Stop()
        {
            StopCount++;
        }
    }

    private sealed class FakePlaybackTimer : IPlaybackTimer
    {
        public TimeSpan Interval { get; set; }
        public bool IsRunning { get; private set; }
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }
        public bool IsDisposed { get; private set; }

        public event EventHandler? Tick;

        public void Start()
        {
            IsRunning = true;
            StartCount++;
        }

        public void Stop()
        {
            IsRunning = false;
            StopCount++;
        }

        public void FireTick() => Tick?.Invoke(this, EventArgs.Empty);

        public void Dispose()
        {
            IsDisposed = true;
            IsRunning = false;
        }
    }

    private sealed class FakeProjectFilePicker : IProjectFilePicker
    {
        private readonly string? _pathToReturn;
        public int CallCount { get; private set; }

        public FakeProjectFilePicker(string? pathToReturn)
        {
            _pathToReturn = pathToReturn;
        }

        public Task<string?> PickOpenProjectFileAsync()
        {
            CallCount++;
            return Task.FromResult(_pathToReturn);
        }
    }

    private static Project CreateSampleProject()
    {
        var project = new Project
        {
            Name = "Sample Cut",
            FrameRate = 30.0,
            MasterVolume = 0.8,
            IsMasterMuted = false
        };

        var videoTrack = new Track { Name = "Video 1", Type = TrackType.Video, Order = 0 };
        videoTrack.Clips.Add(new Clip
        {
            Name = "Second Clip",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(4),
            TimelineStart = TimeSpan.FromSeconds(7)
        });
        videoTrack.Clips.Add(new Clip
        {
            Name = "Intro",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(5),
            TimelineStart = TimeSpan.Zero
        });

        var audioTrack = new Track { Name = "Audio 1", Type = TrackType.Audio, Order = 1 };

        project.Tracks.Add(audioTrack);
        project.Tracks.Add(videoTrack);
        project.Markers.Add(new TimelineMarker(TimeSpan.FromSeconds(2), "Beat 1", "#FFCC00"));
        project.Captions.Add(new CaptionItem(1, TimeSpan.Zero, TimeSpan.FromSeconds(3), "Hello"));
        return project;
    }

    [Fact]
    public void NoOpSpeechService_DoesNotThrow()
    {
        NoOpSpeechService.Instance.Speak("Hello", interrupt: true);
        NoOpSpeechService.Instance.Stop();
    }

    [Fact]
    public void SpeechServiceAnnouncer_ForwardsMessageToSpeechService()
    {
        var speech = new RecordingSpeechService();
        var announcer = new SpeechServiceAnnouncer(speech);

        announcer.Announce("Ready");

        Assert.Single(speech.Spoken);
        Assert.Equal("Ready", speech.Spoken[0].Text);
        Assert.False(speech.Spoken[0].Interrupt);
    }

    [Fact]
    public void FormatProjectOverview_IncludesTracksClipsGapsMarkersCaptionsLengthAndVolume()
    {
        var project = CreateSampleProject();

        var overview = TimelineAccessibilityNotifier.FormatProjectOverview(project);

        Assert.Contains("Project 'Sample Cut': 2 tracks.", overview);
        Assert.Contains("Video 1: 'Intro' 5.0 seconds, gap 2.0 seconds, 'Second Clip' 4.0 seconds.", overview);
        Assert.Contains("Audio 1: empty.", overview);
        Assert.Contains("1 marker at 2.0 seconds.", overview);
        Assert.Contains("1 caption.", overview);
        Assert.Contains("Total length 11.0 seconds.", overview);
        Assert.Contains("Master volume 80 percent.", overview);
    }

    [Fact]
    public void FormatProjectOverview_HandlesManyMarkersAndMutedMaster()
    {
        var project = Project.CreateDefault("Muted Show");
        project.MasterVolume = 0.5;
        project.IsMasterMuted = true;
        for (int i = 0; i < 6; i++)
        {
            project.Markers.Add(new TimelineMarker(TimeSpan.FromSeconds(i + 1), $"M{i + 1}", "#FFFFFF"));
        }

        var overview = TimelineAccessibilityNotifier.FormatProjectOverview(project);

        Assert.Contains("6 markers.", overview);
        Assert.Contains("No captions.", overview);
        Assert.Contains("Master volume 50 percent, muted.", overview);
    }

    [Fact]
    public void BuildTimelineRows_OrdersTracksAndClipsAndIncludesAccessibleDetails()
    {
        var project = CreateSampleProject();

        var rows = ProjectViewerViewModel.BuildTimelineRows(project);

        Assert.Equal(3, rows.Count);
        Assert.Equal("Video 1", rows[0].TrackName);
        Assert.Equal("Intro", rows[0].ClipName);
        Assert.False(rows[0].IsEmptyTrack);
        Assert.Contains("Video 1", rows[0].AccessibleName);
        Assert.Contains("Intro", rows[0].AccessibleName);
        Assert.Contains("0.0 seconds", rows[0].AccessibleName);
        Assert.Contains("5.0 seconds", rows[0].AccessibleName);
        Assert.False(string.IsNullOrWhiteSpace(rows[0].AccessibleHelpText));

        Assert.Equal("Video 1", rows[1].TrackName);
        Assert.Equal("Second Clip", rows[1].ClipName);
        Assert.Contains("7.0 seconds", rows[1].AccessibleName);
        Assert.Contains("4.0 seconds", rows[1].AccessibleName);

        Assert.Equal("Audio 1", rows[2].TrackName);
        Assert.True(rows[2].IsEmptyTrack);
        Assert.Contains("Audio 1", rows[2].AccessibleName);
        Assert.Contains("empty", rows[2].AccessibleName);
    }

    [Fact]
    public void OpenProject_LoadsProjectRebuildsRowsAndSpeaksLoadedMessage()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"cutcraft-viewer-{Guid.NewGuid():N}.cutcraft");
        try
        {
            ProjectSerializer.SaveToFile(CreateSampleProject(), tempFile);
            var speech = new RecordingSpeechService();
            var timer = new FakePlaybackTimer();
            using var vm = new ProjectViewerViewModel(speech, timer);

            vm.OpenProject(tempFile);

            Assert.Equal("Sample Cut", vm.CurrentProject.Name);
            Assert.Equal(tempFile, vm.CurrentProjectFilePath);
            Assert.Equal(3, vm.TimelineRows.Count);
            Assert.Equal(TimeSpan.Zero, vm.PlayheadPosition);
            Assert.Equal("CutCraft — Sample Cut", vm.ProjectTitle);
            Assert.Contains(speech.Spoken, s => s.Text == "Loaded project Sample Cut");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void OpenProject_MissingFile_SpeaksErrorAndKeepsCurrentProject()
    {
        var speech = new RecordingSpeechService();
        using var vm = new ProjectViewerViewModel(speech);
        var originalName = vm.CurrentProject.Name;

        vm.OpenProject(Path.Combine(Path.GetTempPath(), $"does-not-exist-{Guid.NewGuid():N}.cutcraft"));

        Assert.Equal(originalName, vm.CurrentProject.Name);
        Assert.Contains(speech.Spoken, s => s.Text.StartsWith("Error loading project:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpenProjectAsync_UsesFilePickerAndRespectsCancel()
    {
        var speech = new RecordingSpeechService();
        var picker = new FakeProjectFilePicker(null);
        using var vm = new ProjectViewerViewModel(speech, filePicker: picker);

        await vm.OpenProjectAsync();

        Assert.Equal(1, picker.CallCount);
        Assert.Empty(speech.Spoken);
    }

    [Fact]
    public void Playback_EmptyTimeline_DoesNotStartAndSpeaksNotice()
    {
        var speech = new RecordingSpeechService();
        var timer = new FakePlaybackTimer();
        using var vm = new ProjectViewerViewModel(speech, timer);

        vm.StartPlayback();

        Assert.False(vm.IsPlaying);
        Assert.False(timer.IsRunning);
        Assert.Contains(speech.Spoken, s => s.Text.Contains("Timeline is empty", StringComparison.Ordinal));
    }

    [Fact]
    public void Playback_AdvancesTimecodeStopsAtEndAndWrapsOnRestart()
    {
        var elapsed = TimeSpan.Zero;
        var speech = new RecordingSpeechService();
        var timer = new FakePlaybackTimer();
        using var vm = new ProjectViewerViewModel(speech, timer, elapsedProvider: () => elapsed);

        var project = Project.CreateDefault("Play Test");
        project.Tracks[0].Clips.Add(new Clip
        {
            Name = "Clip 1",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(5),
            TimelineStart = TimeSpan.Zero
        });
        vm.CurrentProject = project;
        vm.RebuildTimelineRows();

        vm.TogglePlayPause();
        Assert.True(vm.IsPlaying);
        Assert.Equal("Pause", vm.PlayPauseButtonText);
        Assert.True(timer.IsRunning);
        Assert.Contains(speech.Spoken, s => s.Text == "Playing");

        elapsed = TimeSpan.FromSeconds(2);
        timer.FireTick();
        Assert.Equal(TimeSpan.FromSeconds(2), vm.PlayheadPosition);
        Assert.Equal("00:00:02;00", vm.CurrentTimecode);

        elapsed = TimeSpan.FromSeconds(6);
        timer.FireTick();
        Assert.False(vm.IsPlaying);
        Assert.Equal("Play", vm.PlayPauseButtonText);
        Assert.Equal(TimeSpan.FromSeconds(5), vm.PlayheadPosition);
        Assert.False(timer.IsRunning);
        Assert.Contains(speech.Spoken, s => s.Text == "Paused");
        Assert.Contains(speech.Spoken, s => s.Text == "Reached end of timeline.");

        elapsed = TimeSpan.Zero;
        vm.StartPlayback();
        Assert.True(vm.IsPlaying);
        Assert.Equal(TimeSpan.Zero, vm.PlayheadPosition);
    }

    [Fact]
    public void ProjectOverview_SpeaksOverviewInterruptsAndStopsCleanly()
    {
        var speech = new RecordingSpeechService();
        using var vm = new ProjectViewerViewModel(speech);
        vm.CurrentProject = CreateSampleProject();
        vm.RebuildTimelineRows();

        var stoppedRaised = false;
        vm.ProjectOverviewStopped += (_, _) => stoppedRaised = true;

        vm.AnnounceProjectOverview();

        Assert.True(vm.IsProjectOverviewSpeaking);
        Assert.Equal(1, speech.StopCount);
        Assert.Single(speech.Spoken);
        Assert.Contains("Project 'Sample Cut': 2 tracks.", speech.Spoken[0].Text);
        Assert.Equal(speech.Spoken[0].Text, vm.AccessibilityStatus);

        vm.StopProjectOverview();

        Assert.False(vm.IsProjectOverviewSpeaking);
        Assert.True(stoppedRaised);
        Assert.Equal(2, speech.StopCount);
        Assert.Equal("Overview stopped.", vm.AccessibilityStatus);
    }

    [Fact]
    public void Dispose_DisposesPlaybackTimer()
    {
        var timer = new FakePlaybackTimer();
        var vm = new ProjectViewerViewModel(playbackTimer: timer);

        vm.Dispose();

        Assert.True(timer.IsDisposed);
    }
}
