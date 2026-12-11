using CutCraft.Core.Accessibility;
using CutCraft.Core.Commands;
using CutCraft.Core.Models;
using CutCraft.Core.Serialization;
using CutCraft.Core.Timeline;
using Xunit;

namespace CutCraft.Core.Tests;

public class AudioPreviewAndMuteTests
{
    [Fact]
    public void ComputePreviewAudio_DefaultClipAndTrack_ReturnsFullUnmutedVolume()
    {
        var track = new Track { Name = "Video 1", Type = TrackType.Video, Volume = 1.0, IsMuted = false };
        var clip = new Clip
        {
            Name = "demo.mp4",
            TimelineStart = TimeSpan.Zero,
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(10),
            Volume = 1.0,
            IsMuted = false
        };

        var (vol, muted) = TimelineEngine.ComputePreviewAudio(clip, track, masterVolume: 1.0, isMasterMuted: false, TimeSpan.FromSeconds(2));

        Assert.False(muted);
        Assert.Equal(1.0, vol, 3);
    }

    [Fact]
    public void ComputePreviewAudio_RespectsClipTrackAndMasterMute()
    {
        var track = new Track { Name = "Video 1", Type = TrackType.Video, Volume = 1.0, IsMuted = false };
        var clip = new Clip
        {
            Name = "demo.mp4",
            TimelineStart = TimeSpan.Zero,
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(10),
            Volume = 1.0,
            IsMuted = true
        };

        Assert.Equal((0.0, true), TimelineEngine.ComputePreviewAudio(clip, track, 1.0, false, TimeSpan.FromSeconds(1)));

        clip.IsMuted = false;
        track.IsMuted = true;
        Assert.Equal((0.0, true), TimelineEngine.ComputePreviewAudio(clip, track, 1.0, false, TimeSpan.FromSeconds(1)));

        track.IsMuted = false;
        Assert.Equal((0.0, true), TimelineEngine.ComputePreviewAudio(clip, track, 1.0, true, TimeSpan.FromSeconds(1)));
        Assert.Equal((0.0, true), TimelineEngine.ComputePreviewAudio(null, track, 1.0, false, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void ComputePreviewAudio_AppliesAudioFadesAndClampsToOne()
    {
        var track = new Track { Name = "Video 1", Type = TrackType.Video, Volume = 1.0 };
        var clip = new Clip
        {
            Name = "demo.mp4",
            TimelineStart = TimeSpan.Zero,
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(10),
            Volume = 1.0,
            AudioFadeIn = 2.0,
            AudioFadeOut = 2.0
        };

        var (midFadeIn, mutedIn) = TimelineEngine.ComputePreviewAudio(clip, track, 1.0, false, TimeSpan.FromSeconds(1.0));
        Assert.False(mutedIn);
        Assert.Equal(0.5, midFadeIn, 3);

        var (midBody, mutedBody) = TimelineEngine.ComputePreviewAudio(clip, track, 1.0, false, TimeSpan.FromSeconds(5.0));
        Assert.False(mutedBody);
        Assert.Equal(1.0, midBody, 3);

        var (midFadeOut, mutedOut) = TimelineEngine.ComputePreviewAudio(clip, track, 1.0, false, TimeSpan.FromSeconds(9.0));
        Assert.False(mutedOut);
        Assert.Equal(0.5, midFadeOut, 3);

        clip.AudioFadeIn = 0;
        clip.AudioFadeOut = 0;
        clip.Volume = 1.8;
        var (clamped, _) = TimelineEngine.ComputePreviewAudio(clip, track, 1.0, false, TimeSpan.FromSeconds(5.0));
        Assert.Equal(1.0, clamped, 3);
    }

    [Fact]
    public void Notifier_AnnounceVolumeAndMuteChanges_FormatsAccessibleMessages()
    {
        var messages = new List<string>();
        var notifier = new TimelineAccessibilityNotifier();
        notifier.SpokenMessageGenerated += (_, msg) => messages.Add(msg);

        notifier.AnnounceVolumeChanged("Master", 0.8);
        notifier.AnnounceMuteChanged("Master audio", true);
        notifier.AnnounceMuteChanged("demo.mp4", false);

        Assert.Equal(3, messages.Count);
        Assert.Equal("Master volume 80 percent.", messages[0]);
        Assert.Equal("Master audio muted.", messages[1]);
        Assert.Equal("demo.mp4 unmuted.", messages[2]);
    }

    [Fact]
    public void MainWindowAndViewModel_GuardSpeedRatioWrites_LogMediaOpenedAudio_AndWireMuteVolumeControls()
    {
        var repoRoot = FindRepoRoot();

        var codeBehind = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml.cs"));
        var vm = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "ViewModels", "MainViewModel.cs"));
        var mainXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml"));
        var propsXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "Views", "ClipPropertiesPanel.xaml"));

        Assert.Contains("SyncMediaElementAudioAndSpeed", codeBehind);
        Assert.Contains("Math.Abs(element.SpeedRatio - clampedSpeed) > 0.001", codeBehind);
        Assert.Contains("OpenManualMediaElement", codeBehind);
        Assert.Contains("FormatMediaElementDiagnostics(\"[Preview] MediaOpened\"", codeBehind);
        Assert.Contains("FormatMediaElementDiagnostics(\"[Preview] Playing\"", codeBehind);
        Assert.Contains("SyncMediaPlaybackState", codeBehind);

        Assert.Contains("AnnounceVolumeChanged", vm);
        Assert.Contains("AnnounceMuteChanged", vm);
        Assert.Contains("ToggleMuteSelectedClip", vm);
        Assert.Contains("ToggleMasterMute", vm);
        Assert.Contains("IncreaseMasterVolume", vm);
        Assert.Contains("DecreaseMasterVolume", vm);
        Assert.Contains("IncreaseAudioTrackVolume", vm);
        Assert.Contains("DecreaseAudioTrackVolume", vm);
        Assert.Contains("ToggleMuteAudioTrack", vm);

        Assert.Contains("ToggleMuteSelectedClipCommand", mainXaml);
        Assert.Contains("ToggleMasterMuteCommand", mainXaml);
        Assert.Contains("IncreaseMasterVolumeCommand", mainXaml);
        Assert.Contains("DecreaseMasterVolumeCommand", mainXaml);
        Assert.Contains("IncreaseAudioTrackVolumeCommand", mainXaml);
        Assert.Contains("DecreaseAudioTrackVolumeCommand", mainXaml);
        Assert.Contains("ToggleMuteAudioTrackCommand", mainXaml);
        Assert.Contains("{Binding Volume", mainXaml);
        Assert.Contains("Modifiers=\"Alt\"", mainXaml);
        Assert.Contains("Key=\"Up\"", mainXaml);
        Assert.Contains("Key=\"Down\"", mainXaml);
        Assert.Contains("Ctrl+Shift+M", mainXaml);
        Assert.Contains("ToggleMuteAudioTrack", codeBehind);
        Assert.Contains("ModifierKeys.Shift", codeBehind);
        Assert.Contains("IsChecked=\"{Binding IsMuted}\"", propsXaml);
    }

    [Fact]
    public void TrackVolumeAndMuteCommands_ExecuteUndoRedoMarkDirty_AndAnnouncePlainPercentages()
    {
        var project = Project.CreateDefault("Track Level Test");
        var audioTrack = project.Tracks.First(t => t.Type == TrackType.Audio);
        Assert.Equal(1.0, audioTrack.Volume, 3);
        Assert.False(audioTrack.IsMuted);
        Assert.False(project.IsDirty);

        var notifierMessages = new List<string>();
        var notifier = new TimelineAccessibilityNotifier();
        notifier.SpokenMessageGenerated += (_, msg) => notifierMessages.Add(msg);

        var cmdAnnouncements = new List<string>();
        var cmdManager = new CommandManager();
        cmdManager.CommandExecuted += (_, e) =>
        {
            if (e.Command.CanUndo)
                project.IsDirty = true;
        };
        cmdManager.UndoPerformed += (_, _) => project.IsDirty = true;
        cmdManager.RedoPerformed += (_, _) => project.IsDirty = true;
        cmdManager.AccessibilityNotification += (_, msg) => cmdAnnouncements.Add(msg);

        audioTrack.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Track.Volume))
                notifier.AnnounceVolumeChanged(audioTrack.Name, audioTrack.Volume);
            else if (e.PropertyName == nameof(Track.IsMuted))
                notifier.AnnounceMuteChanged(audioTrack.Name, audioTrack.IsMuted);
        };

        // Decrease music track volume to 70%
        cmdManager.Execute(new ChangeTrackVolumeCommand(audioTrack, 0.70));
        Assert.Equal(0.70, audioTrack.Volume, 3);
        Assert.True(project.IsDirty);
        Assert.Equal("Audio / Music volume 70 percent.", notifierMessages.Last());
        Assert.Equal("Audio / Music volume 70 percent.", cmdAnnouncements.Last());

        // Mute music track
        cmdManager.Execute(new ToggleTrackMuteCommand(audioTrack));
        Assert.True(audioTrack.IsMuted);
        Assert.Equal("Audio / Music muted.", notifierMessages.Last());
        Assert.Equal("Audio / Music muted.", cmdAnnouncements.Last());

        // Undo mute
        Assert.True(cmdManager.Undo());
        Assert.False(audioTrack.IsMuted);
        Assert.Equal("Audio / Music unmuted.", notifierMessages.Last());

        // Undo volume change
        Assert.True(cmdManager.Undo());
        Assert.Equal(1.0, audioTrack.Volume, 3);
        Assert.Equal("Audio / Music volume 100 percent.", notifierMessages.Last());

        // Redo volume change
        Assert.True(cmdManager.Redo());
        Assert.Equal(0.70, audioTrack.Volume, 3);
    }

    [Fact]
    public void VolumeAnnouncements_AreConsistentPlainPercentagesAcrossClipTrackAndMaster()
    {
        var clip = new Clip { Name = "Voiceover.wav", Volume = 1.0 };
        var track = new Track { Name = "Audio / Music", Type = TrackType.Audio, Volume = 1.0 };
        var clipCmd = new ChangeClipVolumeCommand(clip, 0.75);
        var trackCmd = new ChangeTrackVolumeCommand(track, 0.60);

        var messages = new List<string>();
        var notifier = new TimelineAccessibilityNotifier();
        notifier.SpokenMessageGenerated += (_, msg) => messages.Add(msg);

        notifier.AnnounceVolumeChanged(clip.Name, 0.75);
        notifier.AnnounceVolumeChanged(track.Name, 0.60);
        notifier.AnnounceVolumeChanged("Master", 0.50);

        Assert.Equal("Voiceover.wav volume 75 percent.", messages[0]);
        Assert.Equal("Audio / Music volume 60 percent.", messages[1]);
        Assert.Equal("Master volume 50 percent.", messages[2]);
        Assert.Equal(messages[0], clipCmd.AccessibilityAnnouncement);
        Assert.Equal(messages[1], trackCmd.AccessibilityAnnouncement);
    }

    [Fact]
    public void ProjectSerializer_RoundTripsIsMasterMutedAndTrackVolume()
    {
        var project = Project.CreateDefault("Audio Persist");
        project.MasterVolume = 0.5;
        project.IsMasterMuted = true;
        project.Tracks[1].Volume = 0.4;
        project.Tracks[1].IsMuted = true;

        var json = ProjectSerializer.Serialize(project);
        var restored = ProjectSerializer.Deserialize(json);

        Assert.Equal(0.5, restored.MasterVolume, 3);
        Assert.True(restored.IsMasterMuted);
        Assert.Equal(0.4, restored.Tracks[1].Volume, 3);
        Assert.True(restored.Tracks[1].IsMuted);
    }

    [Fact]
    public void CrashLogger_FormatMediaState_IncludesAudioVolumeMuteBalanceAndDuration()
    {
        var line = CutCraft.Core.Diagnostics.CrashLogger.FormatMediaState(
            "[Preview] MediaOpened",
            hasAudio: true,
            hasVideo: true,
            volume: 0.75,
            isMuted: false,
            balance: 0.0,
            speedRatio: 1.0,
            naturalDuration: TimeSpan.FromSeconds(125.5),
            position: TimeSpan.FromSeconds(3.25),
            sourcePath: @"C:\Videos\clip.mp4");

        Assert.Equal(
            @"[Preview] MediaOpened: HasAudio=True, HasVideo=True, Volume=0.75, IsMuted=False, Balance=0.00, SpeedRatio=1.00, NaturalDuration=00:02:05.50, Position=00:00:03.25, Source=C:\Videos\clip.mp4",
            line);

        var unknownLine = CutCraft.Core.Diagnostics.CrashLogger.FormatMediaState(
            "[Preview] Playing",
            hasAudio: false,
            hasVideo: true,
            volume: 1.0,
            isMuted: true,
            balance: -0.5,
            speedRatio: 1.5,
            naturalDuration: null,
            position: TimeSpan.Zero,
            sourcePath: null);

        Assert.Contains("NaturalDuration=unknown", unknownLine);
        Assert.Contains("Balance=-0.50", unknownLine);
        Assert.Contains("Source=none", unknownLine);
    }

    [Fact]
    public void MainWindowCodeBehind_OpensManualMediaElementsWithPlayOrPause_AndLogsPlaybackDiagnostics()
    {
        var repoRoot = FindRepoRoot();
        var codeBehind = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml.cs"));

        Assert.Contains("if (playImmediately)", codeBehind);
        Assert.Contains("element.Play();", codeBehind);
        Assert.Contains("element.Pause();", codeBehind);
        Assert.Contains("PlaybackDiagInterval", codeBehind);
        Assert.Contains("\"[AudioPreview] MediaOpened\"", codeBehind);
        Assert.Contains("\"[AudioPreview] Playing\"", codeBehind);
        Assert.Contains("CrashLogger.FormatMediaState(", codeBehind);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CutCraft.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate CutCraft.sln");
    }
}
