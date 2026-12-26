using CutCraft.Core.Accessibility;
using CutCraft.Core.Models;
using CutCraft.Core.Playback;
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

        public SpeechResult Speak(string text, bool interrupt = false)
        {
            Spoken.Add((text, interrupt));
            return SpeechResult.Spoken("Test");
        }

        public SpeechResult Stop()
        {
            StopCount++;
            return SpeechResult.Cancelled("Test");
        }
    }

    private sealed class FakeNvdaClient : INvdaClient
    {
        public bool Running { get; set; }
        public List<string> Spoken { get; } = new();
        public int CancelCount { get; private set; }

        public bool IsRunning() => Running;

        public bool SpeakText(string text)
        {
            if (!Running) return false;
            Spoken.Add(text);
            return true;
        }

        public bool CancelSpeech()
        {
            CancelCount++;
            return Running;
        }
    }

    private sealed class FakeSapiVoice : ISapiVoice
    {
        public bool Available { get; set; } = true;
        public List<(string Text, bool Interrupt)> Spoken { get; } = new();
        public int CancelCount { get; private set; }

        public bool IsAvailable() => Available;

        public bool Speak(string text, bool interrupt)
        {
            if (!Available) return false;
            Spoken.Add((text, interrupt));
            return true;
        }

        public bool Cancel()
        {
            CancelCount++;
            return Available;
        }
    }

    private sealed class FakeAudioPlaybackPlayer : IAudioPlaybackPlayer
    {
        public AudioPlaybackState State { get; private set; } = AudioPlaybackState.Stopped;
        public TimeSpan CurrentTime { get; private set; }
        public TimeSpan TotalTime { get; set; } = TimeSpan.FromSeconds(60);
        public double Volume { get; set; } = 1.0;
        public double PlaybackRate { get; set; } = 1.0;

        public List<string> OpenedPaths { get; } = new();
        public List<TimeSpan> Seeks { get; } = new();
        public int PlayCount { get; private set; }
        public int PauseCount { get; private set; }
        public int StopCount { get; private set; }
        public bool IsDisposed { get; private set; }
        public Exception? OpenException { get; set; }

        public event EventHandler<TimeSpan>? TimeChanged;
        public event EventHandler<AudioPlaybackState>? StateChanged;

        public Task OpenAsync(string filePath)
        {
            if (OpenException != null)
            {
                throw OpenException;
            }
            OpenedPaths.Add(filePath);
            CurrentTime = TimeSpan.Zero;
            return Task.CompletedTask;
        }

        public void Play()
        {
            PlayCount++;
            State = AudioPlaybackState.Playing;
            StateChanged?.Invoke(this, State);
        }

        public void Pause()
        {
            PauseCount++;
            State = AudioPlaybackState.Paused;
            StateChanged?.Invoke(this, State);
        }

        public void Stop()
        {
            StopCount++;
            State = AudioPlaybackState.Stopped;
            CurrentTime = TimeSpan.Zero;
            StateChanged?.Invoke(this, State);
        }

        public void Seek(TimeSpan position)
        {
            Seeks.Add(position);
            CurrentTime = position;
        }

        public void EmitTime(TimeSpan sourceTime)
        {
            CurrentTime = sourceTime;
            TimeChanged?.Invoke(this, sourceTime);
        }

        public void EmitStopped()
        {
            State = AudioPlaybackState.Stopped;
            StateChanged?.Invoke(this, State);
        }

        public void Dispose()
        {
            IsDisposed = true;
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
            AssetPath = "/media/second.mp4",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(4),
            TimelineStart = TimeSpan.FromSeconds(7)
        });
        videoTrack.Clips.Add(new Clip
        {
            Name = "Intro",
            AssetPath = "/media/intro.mp4",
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
    public void LinuxAndNoOpSpeechServices_ReturnNotImplemented()
    {
        var linuxSpeak = LinuxSpeechService.Instance.Speak("Hello", interrupt: true);
        var linuxStop = LinuxSpeechService.Instance.Stop();
        var noopSpeak = NoOpSpeechService.Instance.Speak("Hello");
        var noopStop = NoOpSpeechService.Instance.Stop();

        Assert.Equal(SpeechStatus.NotImplemented, linuxSpeak.Status);
        Assert.False(linuxSpeak.Succeeded);
        Assert.Equal(SpeechStatus.NotImplemented, linuxStop.Status);
        Assert.Equal(SpeechStatus.NotImplemented, noopSpeak.Status);
        Assert.Equal(SpeechStatus.NotImplemented, noopStop.Status);
    }

    [Fact]
    public void WindowsSpeechService_UsesNvdaWhenRunning_WithoutCallingSapi()
    {
        var nvda = new FakeNvdaClient { Running = true };
        var sapi = new FakeSapiVoice { Available = true };
        var service = new WindowsSpeechService(nvda, sapi);

        Assert.Equal("NVDA", service.GetActiveBackend());
        var speakResult = service.Speak("Playing", interrupt: true);
        var stopResult = service.Stop();

        Assert.Equal(SpeechStatus.Spoken, speakResult.Status);
        Assert.Equal("NVDA", speakResult.Backend);
        Assert.Equal(["Playing"], nvda.Spoken);
        Assert.Empty(sapi.Spoken);
        Assert.Equal(SpeechStatus.Cancelled, stopResult.Status);
        Assert.Equal("NVDA", stopResult.Backend);
        Assert.Equal(0, sapi.CancelCount);
    }

    [Fact]
    public void WindowsSpeechService_FallsBackToSapiWhenNvdaIsNotRunning()
    {
        var nvda = new FakeNvdaClient { Running = false };
        var sapi = new FakeSapiVoice { Available = true };
        var service = new WindowsSpeechService(nvda, sapi);

        Assert.Equal("SAPI", service.GetActiveBackend());
        var speakResult = service.Speak("Project overview", interrupt: true);
        var stopResult = service.Stop();

        Assert.Equal(SpeechStatus.Spoken, speakResult.Status);
        Assert.Equal("SAPI", speakResult.Backend);
        Assert.Single(sapi.Spoken);
        Assert.Equal("Project overview", sapi.Spoken[0].Text);
        Assert.True(sapi.Spoken[0].Interrupt);
        Assert.Equal(SpeechStatus.Cancelled, stopResult.Status);
        Assert.Equal("SAPI", stopResult.Backend);
        Assert.Equal(1, sapi.CancelCount);
    }

    [Fact]
    public void WindowsSpeechService_ReturnsUnavailableWhenNeitherBackendWorksOrTextBlank()
    {
        var nvda = new FakeNvdaClient { Running = false };
        var sapi = new FakeSapiVoice { Available = false };
        var service = new WindowsSpeechService(nvda, sapi);

        Assert.Contains("None", service.GetActiveBackend(), StringComparison.Ordinal);
        Assert.Equal(SpeechStatus.Unavailable, service.Speak("   ").Status);
        Assert.Equal(SpeechStatus.Unavailable, service.Speak("Hello").Status);
        Assert.Equal(SpeechStatus.Unavailable, service.Stop().Status);
    }

    [Fact]
    public void ReportStartupSpeechBackend_SpeaksAndSetsStatus()
    {
        var nvda = new FakeNvdaClient { Running = true };
        var sapi = new FakeSapiVoice { Available = true };
        var service = new WindowsSpeechService(nvda, sapi);
        using var vm = new ProjectViewerViewModel(service);

        var msg = vm.ReportStartupSpeechBackend();

        Assert.Equal("Speech backend: NVDA.", msg);
        Assert.Equal(msg, vm.AccessibilityStatus);
        Assert.Equal([msg], nvda.Spoken);
        Assert.Empty(sapi.Spoken);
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
    public void TimelinePlaybackMapper_MapsTrimmedAndScaledPositionsAccurately()
    {
        var clip = new Clip
        {
            Name = "Trimmed",
            InPoint = TimeSpan.FromSeconds(10),
            OutPoint = TimeSpan.FromSeconds(20),
            TimelineStart = TimeSpan.FromSeconds(5),
            Speed = 2.0
        };

        Assert.Equal(TimeSpan.FromSeconds(5), clip.TimelineDuration);
        Assert.Equal(TimeSpan.FromSeconds(10), TimelinePlaybackMapper.TimelineToSourcePosition(clip, TimeSpan.FromSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(14), TimelinePlaybackMapper.TimelineToSourcePosition(clip, TimeSpan.FromSeconds(7)));
        Assert.Equal(TimeSpan.FromSeconds(20), TimelinePlaybackMapper.TimelineToSourcePosition(clip, TimeSpan.FromSeconds(99)));
        Assert.Equal(TimeSpan.FromSeconds(10), TimelinePlaybackMapper.TimelineToSourcePosition(clip, TimeSpan.Zero));

        Assert.Equal(TimeSpan.FromSeconds(5), TimelinePlaybackMapper.SourceToTimelinePosition(clip, TimeSpan.FromSeconds(2)));
        Assert.Equal(TimeSpan.FromSeconds(7), TimelinePlaybackMapper.SourceToTimelinePosition(clip, TimeSpan.FromSeconds(14)));
        Assert.Equal(TimeSpan.FromSeconds(10), TimelinePlaybackMapper.SourceToTimelinePosition(clip, TimeSpan.FromSeconds(50)));
    }

    [Fact]
    public void TimelinePlaybackMapper_PrefersUnmutedAudioTrackAndSkipsMutedTracks()
    {
        var project = new Project();
        var videoTrack = new Track { Name = "Video 1", Type = TrackType.Video, Order = 0 };
        var audioTrack = new Track { Name = "Audio 1", Type = TrackType.Audio, Order = 1 };
        var videoClip = new Clip { Name = "V1", InPoint = TimeSpan.Zero, OutPoint = TimeSpan.FromSeconds(10), TimelineStart = TimeSpan.Zero };
        var audioClip = new Clip { Name = "A1", InPoint = TimeSpan.Zero, OutPoint = TimeSpan.FromSeconds(10), TimelineStart = TimeSpan.Zero };
        videoTrack.Clips.Add(videoClip);
        audioTrack.Clips.Add(audioClip);
        project.Tracks.Add(videoTrack);
        project.Tracks.Add(audioTrack);

        Assert.Equal(audioClip, TimelinePlaybackMapper.FindActiveClip(project, TimeSpan.FromSeconds(2))?.Clip);

        audioTrack.IsMuted = true;
        Assert.Equal(videoClip, TimelinePlaybackMapper.FindActiveClip(project, TimeSpan.FromSeconds(2))?.Clip);

        videoTrack.IsMuted = true;
        Assert.Null(TimelinePlaybackMapper.FindActiveClip(project, TimeSpan.FromSeconds(2)));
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
    public void BuildTimelineRows_OrdersTracksAndClipsAndIncludesAccessibleDetails()
    {
        var project = CreateSampleProject();

        var rows = ProjectViewerViewModel.BuildTimelineRows(project);

        Assert.Equal(3, rows.Count);
        Assert.Equal("Video 1", rows[0].TrackName);
        Assert.Equal("Intro", rows[0].ClipName);
        Assert.Contains("Video 1", rows[0].AccessibleName);
        Assert.Contains("Intro", rows[0].AccessibleName);
        Assert.Contains("0.0 seconds", rows[0].AccessibleName);
        Assert.Contains("5.0 seconds", rows[0].AccessibleName);
        Assert.False(string.IsNullOrWhiteSpace(rows[0].AccessibleHelpText));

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
            var player = new FakeAudioPlaybackPlayer();
            using var vm = new ProjectViewerViewModel(speech, player);

            vm.OpenProject(tempFile);

            Assert.Equal("Sample Cut", vm.CurrentProject.Name);
            Assert.Equal(tempFile, vm.CurrentProjectFilePath);
            Assert.Equal(3, vm.TimelineRows.Count);
            Assert.Equal(TimeSpan.Zero, vm.PlayheadPosition);
            Assert.Contains(speech.Spoken, s => s.Text == "Loaded project Sample Cut");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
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
    public async Task Playback_MissingMediaFile_SpeaksAnnouncementAndDoesNotPlay()
    {
        var speech = new RecordingSpeechService();
        var player = new FakeAudioPlaybackPlayer();
        using var vm = new ProjectViewerViewModel(speech, player, fileExists: _ => false);

        var project = Project.CreateDefault("Missing Media");
        project.Tracks[0].Clips.Add(new Clip
        {
            Name = "Ghost Clip",
            AssetPath = "/does/not/exist.mp3",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(5),
            TimelineStart = TimeSpan.Zero
        });
        vm.CurrentProject = project;
        vm.RebuildTimelineRows();

        await vm.StartPlaybackAsync();

        Assert.False(vm.IsPlaying);
        Assert.Equal(0, player.PlayCount);
        Assert.Contains(speech.Spoken, s =>
            s.Text.Contains("Media file missing", StringComparison.Ordinal) &&
            s.Text.Contains("Ghost Clip", StringComparison.Ordinal) &&
            s.Text.Contains("/does/not/exist.mp3", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Playback_EmptyAssetPath_SpeaksAnnouncementAndDoesNotPlay()
    {
        var speech = new RecordingSpeechService();
        var player = new FakeAudioPlaybackPlayer();
        using var vm = new ProjectViewerViewModel(speech, player, fileExists: _ => true);

        var project = Project.CreateDefault("No Path");
        project.Tracks[0].Clips.Add(new Clip
        {
            Name = "Unlinked",
            AssetPath = "",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(5),
            TimelineStart = TimeSpan.Zero
        });
        vm.CurrentProject = project;
        vm.RebuildTimelineRows();

        await vm.StartPlaybackAsync();

        Assert.False(vm.IsPlaying);
        Assert.Equal(0, player.PlayCount);
        Assert.Contains(speech.Spoken, s => s.Text.Contains("Unlinked", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Playback_OpenFailure_SpeaksErrorAndStaysStopped()
    {
        var speech = new RecordingSpeechService();
        var player = new FakeAudioPlaybackPlayer { OpenException = new InvalidOperationException("LibVLC unavailable") };
        using var vm = new ProjectViewerViewModel(speech, player, fileExists: _ => true);

        var project = Project.CreateDefault("LibVLC Error");
        project.Tracks[0].Clips.Add(new Clip
        {
            Name = "Clip 1",
            AssetPath = "/media/clip1.wav",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(5),
            TimelineStart = TimeSpan.Zero
        });
        vm.CurrentProject = project;
        vm.RebuildTimelineRows();

        await vm.StartPlaybackAsync();

        Assert.False(vm.IsPlaying);
        Assert.Equal(0, player.PlayCount);
        Assert.Contains(speech.Spoken, s => s.Text.Contains("LibVLC unavailable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Playback_TracksPositionFromPlayerAndSeeksMappedSourceTime()
    {
        var speech = new RecordingSpeechService();
        var player = new FakeAudioPlaybackPlayer();
        using var vm = new ProjectViewerViewModel(speech, player, fileExists: _ => true);

        var project = Project.CreateDefault("Audio Test");
        project.MasterVolume = 0.5;
        project.Tracks[0].Clips.Add(new Clip
        {
            Name = "Dialogue",
            AssetPath = "/media/dialogue.wav",
            InPoint = TimeSpan.FromSeconds(10),
            OutPoint = TimeSpan.FromSeconds(20),
            TimelineStart = TimeSpan.Zero,
            Speed = 2.0,
            Volume = 1.0
        });
        vm.CurrentProject = project;
        vm.RebuildTimelineRows();

        await vm.TogglePlayPauseAsync();

        Assert.True(vm.IsPlaying);
        Assert.Equal("Pause", vm.PlayPauseButtonText);
        Assert.Equal(["/media/dialogue.wav"], player.OpenedPaths);
        Assert.Equal(0.5, player.Volume);
        Assert.Equal(2.0, player.PlaybackRate);
        Assert.Equal(TimeSpan.FromSeconds(10), player.Seeks[^1]);
        Assert.Contains(speech.Spoken, s => s.Text == "Playing");

        // Player emits source position 14s -> timeline position 2s (10s in-point + 2s * 2x speed)
        player.EmitTime(TimeSpan.FromSeconds(14));
        Assert.Equal(TimeSpan.FromSeconds(2), vm.PlayheadPosition);
        Assert.Equal("00:00:02;00", vm.CurrentTimecode);

        // Seek to timeline 3s -> seeks player to source 16s
        await vm.SeekToAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(TimeSpan.FromSeconds(16), player.Seeks[^1]);

        // Player reaches out-point (20s) -> clamps to timeline end (5s), pauses, speaks end message
        player.EmitTime(TimeSpan.FromSeconds(20));
        Assert.False(vm.IsPlaying);
        Assert.Equal("Play", vm.PlayPauseButtonText);
        Assert.Equal(TimeSpan.FromSeconds(5), vm.PlayheadPosition);
        Assert.Contains(speech.Spoken, s => s.Text == "Reached end of timeline.");
    }

    [Fact]
    public void ProjectOverviewAndCancelSpeech_RouteThroughSpeechServiceWithInterrupt()
    {
        var speech = new RecordingSpeechService();
        using var vm = new ProjectViewerViewModel(speech);
        vm.CurrentProject = CreateSampleProject();
        vm.RebuildTimelineRows();

        var stoppedRaised = false;
        vm.ProjectOverviewStopped += (_, _) => stoppedRaised = true;

        vm.AnnounceProjectOverview();

        Assert.True(vm.IsProjectOverviewSpeaking);
        Assert.Single(speech.Spoken);
        Assert.True(speech.Spoken[0].Interrupt);
        Assert.Contains("Project 'Sample Cut': 2 tracks.", speech.Spoken[0].Text);

        vm.CancelSpeech();

        Assert.False(vm.IsProjectOverviewSpeaking);
        Assert.True(stoppedRaised);
        Assert.Equal(1, speech.StopCount);
        Assert.Equal("Overview stopped.", vm.AccessibilityStatus);

        // Escape cancels speech even when overview is not active
        vm.CancelSpeech();
        Assert.Equal(2, speech.StopCount);
        Assert.Equal("Speech stopped.", vm.AccessibilityStatus);
    }

    [Fact]
    public void Dispose_DisposesAudioPlayer()
    {
        var player = new FakeAudioPlaybackPlayer();
        var vm = new ProjectViewerViewModel(audioPlayer: player);

        vm.Dispose();

        Assert.True(player.IsDisposed);
    }
}
