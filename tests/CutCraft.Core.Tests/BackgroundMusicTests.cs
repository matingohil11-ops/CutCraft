using CutCraft.Core.Accessibility;
using CutCraft.Core.Commands;
using CutCraft.Core.Models;
using CutCraft.Core.Serialization;
using CutCraft.Core.Timeline;
using CutCraft.Media.Export;
using Xunit;

namespace CutCraft.Core.Tests;

public class BackgroundMusicTests
{
    [Theory]
    [InlineData("theme.mp3", true)]
    [InlineData("THEME.MP3", true)]
    [InlineData("soundtrack.wav", true)]
    [InlineData("score.m4a", true)]
    [InlineData("clip.mp4", false)]
    [InlineData("lossless.flac", false)]
    [InlineData("notes.txt", false)]
    [InlineData("", false)]
    public void MediaFormats_ProjectMusicExtension_AcceptsOnlyMp3WavM4a(string path, bool expected)
    {
        Assert.Equal(expected, MediaFormats.IsProjectMusicExtension(path));
        Assert.Contains("*.mp3;*.wav;*.m4a", MediaFormats.ProjectMusicImportFilter);
    }

    [Fact]
    public void Project_BackgroundMusic_PreservesTwoTracks_UsesVideoDurationAndRoundTripsJson()
    {
        var project = Project.CreateDefault("BGM Serialization");
        Assert.Equal(2, project.Tracks.Count);

        project.BackgroundMusic = new BackgroundMusic
        {
            Name = "ambient.m4a",
            AssetPath = @"C:\Music\ambient.m4a",
            SourceDuration = TimeSpan.FromSeconds(60),
            InPoint = TimeSpan.FromSeconds(5),
            OutPoint = TimeSpan.FromSeconds(35),
            TimelineStart = TimeSpan.FromSeconds(2),
            Volume = 0.45,
            IsMuted = false,
            FadeInSeconds = 1.5,
            FadeOutSeconds = 2.5
        };

        // Without video/track content, Duration falls back to BackgroundMusic.TimelineEnd (2 + 30 = 32s)
        Assert.Equal(TimeSpan.Zero, project.ContentDuration);
        Assert.Equal(TimeSpan.FromSeconds(32), project.Duration);

        // With a 20s video clip, Duration matches video/content duration (20s) rather than extending to black frames
        project.Tracks[0].Clips.Add(new Clip
        {
            Name = "Video.mp4",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(20),
            TimelineStart = TimeSpan.Zero
        });
        Assert.Equal(TimeSpan.FromSeconds(20), project.ContentDuration);
        Assert.Equal(TimeSpan.FromSeconds(20), project.Duration);

        var json = ProjectSerializer.Serialize(project);
        var restored = ProjectSerializer.Deserialize(json);

        Assert.NotNull(restored.BackgroundMusic);
        Assert.Equal("ambient.m4a", restored.BackgroundMusic!.Name);
        Assert.Equal(TimeSpan.FromSeconds(5), restored.BackgroundMusic.InPoint);
        Assert.Equal(TimeSpan.FromSeconds(35), restored.BackgroundMusic.OutPoint);
        Assert.Equal(TimeSpan.FromSeconds(2), restored.BackgroundMusic.TimelineStart);
        Assert.Equal(0.45, restored.BackgroundMusic.Volume, 3);
        Assert.Equal(1.5, restored.BackgroundMusic.FadeInSeconds, 3);
        Assert.Equal(2.5, restored.BackgroundMusic.FadeOutSeconds, 3);
        Assert.Equal(2, restored.Tracks.Count);
    }

    [Fact]
    public void BackgroundMusicCommands_SetMoveTrimVolumeMuteFade_AllUndoAndRedoCleanly()
    {
        var project = Project.CreateDefault("Command Test");
        var cmdManager = new CommandManager();
        var announcements = new List<string>();
        cmdManager.AccessibilityNotification += (_, msg) => announcements.Add(msg);

        var music1 = new BackgroundMusic
        {
            Name = "track1.mp3",
            AssetPath = @"C:\Music\track1.mp3",
            SourceDuration = TimeSpan.FromSeconds(40),
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(40),
            TimelineStart = TimeSpan.Zero,
            Volume = 1.0
        };

        // 1. Set
        cmdManager.Execute(new SetBackgroundMusicCommand(project, music1));
        Assert.NotNull(project.BackgroundMusic);
        Assert.Equal(TimeSpan.Zero, project.BackgroundMusic!.TimelineStart);
        Assert.Contains("position", announcements.Last(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("length", announcements.Last(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("volume", announcements.Last(), StringComparison.OrdinalIgnoreCase);

        // 2. Move
        var active = project.BackgroundMusic!;
        cmdManager.Execute(new MoveBackgroundMusicCommand(active, TimeSpan.FromSeconds(3.5)));
        Assert.Equal(TimeSpan.FromSeconds(3.5), active.TimelineStart);

        // 3. Trim start & end
        cmdManager.Execute(new TrimBackgroundMusicCommand(active, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(4), "start"));
        Assert.Equal(TimeSpan.FromSeconds(5), active.InPoint);
        Assert.Equal(TimeSpan.FromSeconds(25), active.OutPoint);
        Assert.Equal(TimeSpan.FromSeconds(20), active.TimelineDuration);
        Assert.Equal(TimeSpan.FromSeconds(4), active.TimelineStart);

        // 4. Volume & Mute
        cmdManager.Execute(new ChangeBackgroundMusicVolumeCommand(active, 0.35));
        Assert.Equal(0.35, active.Volume, 3);
        Assert.Contains("35 percent", announcements.Last());

        cmdManager.Execute(new ToggleBackgroundMusicMuteCommand(active));
        Assert.True(active.IsMuted);

        // 5. Fades
        cmdManager.Execute(new SetBackgroundMusicFadeCommand(active, 1.5, 2.0));
        Assert.Equal(1.5, active.FadeInSeconds, 3);
        Assert.Equal(2.0, active.FadeOutSeconds, 3);

        // Undo fade, mute, volume, trim, move, set
        Assert.True(cmdManager.Undo());
        Assert.Equal(0.0, active.FadeInSeconds, 3);
        Assert.True(cmdManager.Undo());
        Assert.False(active.IsMuted);
        Assert.True(cmdManager.Undo());
        Assert.Equal(1.0, active.Volume, 3);
        Assert.True(cmdManager.Undo());
        Assert.Equal(TimeSpan.Zero, active.InPoint);
        Assert.Equal(TimeSpan.FromSeconds(40), active.OutPoint);
        Assert.True(cmdManager.Undo());
        Assert.Equal(TimeSpan.Zero, active.TimelineStart);
        Assert.True(cmdManager.Undo());
        Assert.Null(project.BackgroundMusic);

        // Redo set
        Assert.True(cmdManager.Redo());
        Assert.NotNull(project.BackgroundMusic);
        Assert.Equal("track1.mp3", project.BackgroundMusic!.Name);
    }

    [Fact]
    public void TrimBackgroundMusicCommand_InvalidRange_ThrowsInvalidOperation()
    {
        var music = new BackgroundMusic
        {
            Name = "short.wav",
            SourceDuration = TimeSpan.FromSeconds(10),
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(10)
        };

        Assert.Throws<InvalidOperationException>(() =>
            new TrimBackgroundMusicCommand(music, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(5), TimeSpan.Zero));
    }

    [Fact]
    public void TimelineEngine_ComputeBackgroundMusicPreviewAudio_HandlesFadesSilentTailAndSeparateVolume()
    {
        var music = new BackgroundMusic
        {
            Name = "bgm.wav",
            TimelineStart = TimeSpan.FromSeconds(2),
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(12), // ends at 14s
            Volume = 0.8,
            FadeInSeconds = 2.0,
            FadeOutSeconds = 2.0
        };
        var contentDuration = TimeSpan.FromSeconds(20); // video is longer -> 14s..20s tail is silent

        // Before start (1s): silent/muted
        var (volBefore, mutedBefore) = TimelineEngine.ComputeBackgroundMusicPreviewAudio(music, contentDuration, 1.0, false, TimeSpan.FromSeconds(1));
        Assert.True(mutedBefore);
        Assert.Equal(0.0, volBefore, 3);

        // Mid fade-in (3s = 1s into music): 0.8 * 0.5 = 0.4
        var (volFadeIn, mutedFadeIn) = TimelineEngine.ComputeBackgroundMusicPreviewAudio(music, contentDuration, 1.0, false, TimeSpan.FromSeconds(3));
        Assert.False(mutedFadeIn);
        Assert.Equal(0.4, volFadeIn, 3);

        // Body (8s): full 0.8
        var (volBody, mutedBody) = TimelineEngine.ComputeBackgroundMusicPreviewAudio(music, contentDuration, 1.0, false, TimeSpan.FromSeconds(8));
        Assert.False(mutedBody);
        Assert.Equal(0.8, volBody, 3);

        // Mid fade-out (13s = 1s before end): 0.8 * 0.5 = 0.4
        var (volFadeOut, mutedFadeOut) = TimelineEngine.ComputeBackgroundMusicPreviewAudio(music, contentDuration, 1.0, false, TimeSpan.FromSeconds(13));
        Assert.False(mutedFadeOut);
        Assert.Equal(0.4, volFadeOut, 3);

        // Silent tail after music ends (16s): silent/muted
        var (volTail, mutedTail) = TimelineEngine.ComputeBackgroundMusicPreviewAudio(music, contentDuration, 1.0, false, TimeSpan.FromSeconds(16));
        Assert.True(mutedTail);
        Assert.Equal(0.0, volTail, 3);

        // Music longer than video (video = 10s, music = 2s..14s): fades out at effective end 10s
        var shorterVideo = TimeSpan.FromSeconds(10);
        var (volShortEndFade, mutedShortEndFade) = TimelineEngine.ComputeBackgroundMusicPreviewAudio(music, shorterVideo, 1.0, false, TimeSpan.FromSeconds(9));
        Assert.False(mutedShortEndFade);
        Assert.Equal(0.4, volShortEndFade, 3);
    }

    [Fact]
    public void Notifier_BackgroundMusicSummary_AnnouncesPositionLengthVolumeAndSilentTail()
    {
        var music = new BackgroundMusic
        {
            Name = "score.mp3",
            TimelineStart = TimeSpan.FromSeconds(1.5),
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(10),
            Volume = 0.6,
            FadeInSeconds = 1.0,
            FadeOutSeconds = 2.0
        };

        var summary = TimelineAccessibilityNotifier.FormatBackgroundMusicSummary(music, TimeSpan.FromSeconds(20));

        Assert.Contains("score.mp3", summary);
        Assert.Contains("position 1.5 seconds", summary);
        Assert.Contains("length 10.0 seconds", summary);
        Assert.Contains("volume 60 percent", summary);
        Assert.Contains("fade in 1.0 seconds", summary);
        Assert.Contains("fade out 2.0 seconds", summary);
        Assert.Contains("tail is silent", summary);
    }

    [Fact]
    public void FFmpegFilterGraphBuilder_MixesBackgroundMusicWithExistingAudio_WithFadesVolumeAndDelay()
    {
        var project = Project.CreateDefault("Mix Project BGM");
        var tempVideo = Path.Combine(Path.GetTempPath(), $"bgm_vid_{Guid.NewGuid():N}.mp4");
        var tempBgm = Path.Combine(Path.GetTempPath(), $"bgm_song_{Guid.NewGuid():N}.m4a");
        File.WriteAllText(tempVideo, "dummy-video");
        File.WriteAllText(tempBgm, "dummy-bgm");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Interview.mp4",
                AssetPath = tempVideo,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(30),
                TimelineStart = TimeSpan.Zero,
                Volume = 1.0
            });

            project.BackgroundMusic = new BackgroundMusic
            {
                Name = "Bed.m4a",
                AssetPath = tempBgm,
                SourceDuration = TimeSpan.FromSeconds(20),
                InPoint = TimeSpan.FromSeconds(2),
                OutPoint = TimeSpan.FromSeconds(14), // 12s long
                TimelineStart = TimeSpan.FromSeconds(3), // plays 3s..15s, 15s..30s silent
                Volume = 0.35,
                FadeInSeconds = 1.5,
                FadeOutSeconds = 2.5
            };

            var builder = new FFmpegFilterGraphBuilder();
            var cmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "bgm_mix_out.mp4")
            });

            Assert.Equal(2, cmd.InputFiles.Count);
            Assert.Contains("[1:a]atrim=start=2.000:end=14.000,asetpts=PTS-STARTPTS,volume=0.35,afade=t=in:st=0:d=1.50,afade=t=out:st=9.50:d=2.50,adelay=3000|3000[a_bg_music];", cmd.FilterComplex);
            Assert.Contains("[a_seg_0][a_bg_music]amix=inputs=2:duration=first:dropout_transition=2[a_mixed]", cmd.FilterComplex);

            // Also verify when music is longer than video (60s music under 30s video), export trims & fades at video end (30s)
            project.BackgroundMusic.SourceDuration = TimeSpan.FromSeconds(60);
            project.BackgroundMusic.InPoint = TimeSpan.Zero;
            project.BackgroundMusic.OutPoint = TimeSpan.FromSeconds(60);
            project.BackgroundMusic.TimelineStart = TimeSpan.Zero;
            project.BackgroundMusic.FadeInSeconds = 1.0;
            project.BackgroundMusic.FadeOutSeconds = 3.0;

            var trimmedCmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "bgm_trimmed_to_video.mp4")
            });
            Assert.Contains("atrim=start=0.000:end=30.000", trimmedCmd.FilterComplex);
            Assert.Contains("afade=t=out:st=27.00:d=3.00", trimmedCmd.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempVideo); } catch { }
            try { File.Delete(tempBgm); } catch { }
        }
    }

    [Fact]
    public void FFmpegFilterGraphBuilder_SilentVideoWithShorterBackgroundMusic_PadsSilentTail()
    {
        var project = Project.CreateDefault("Silent Video BGM");
        var tempImg = Path.Combine(Path.GetTempPath(), $"bgm_img_{Guid.NewGuid():N}.png");
        var tempBgm = Path.Combine(Path.GetTempPath(), $"bgm_short_{Guid.NewGuid():N}.wav");
        File.WriteAllText(tempImg, "dummy-image");
        File.WriteAllText(tempBgm, "dummy-wav");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Slide.png",
                AssetPath = tempImg,
                Type = AssetType.Image,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(25),
                TimelineStart = TimeSpan.Zero
            });

            project.BackgroundMusic = new BackgroundMusic
            {
                Name = "Intro.wav",
                AssetPath = tempBgm,
                SourceDuration = TimeSpan.FromSeconds(10),
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(10),
                TimelineStart = TimeSpan.Zero,
                Volume = 0.7
            };

            var builder = new FFmpegFilterGraphBuilder();
            var cmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "bgm_silent_tail.mp4")
            });

            Assert.Contains("[a_bg_music]apad=whole_dur=25.00[a_padded]", cmd.FilterComplex);
            Assert.Equal("[a_padded]", cmd.AudioMap);
        }
        finally
        {
            try { File.Delete(tempImg); } catch { }
            try { File.Delete(tempBgm); } catch { }
        }
    }

    [Fact]
    public void FFmpegFilterGraphBuilder_MissingAndRelink_CoversBackgroundMusic()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"cutcraft_bgm_relink_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var validVid = Path.Combine(tempRoot, "clip.mp4");
        var movedMusic = Path.Combine(tempRoot, "sub", "song.mp3");
        Directory.CreateDirectory(Path.GetDirectoryName(movedMusic)!);
        File.WriteAllText(validVid, "v");
        File.WriteAllText(movedMusic, "m");

        try
        {
            var project = Project.CreateDefault("BGM Relink");
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "clip.mp4",
                AssetPath = validVid,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.Zero
            });
            project.BackgroundMusic = new BackgroundMusic
            {
                Name = "song.mp3",
                AssetPath = Path.Combine(tempRoot, "old_missing", "song.mp3"),
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5)
            };

            var missing = FFmpegFilterGraphBuilder.FindMissingMedia(project);
            Assert.Single(missing);
            Assert.Equal("Background Music", missing[0].TrackName);

            var relinked = MediaRelinkService.RelinkFromFolder(project, tempRoot);
            Assert.Equal(1, relinked.RelinkedClipCount);
            Assert.Equal(0, relinked.RemainingMissingCount);
            Assert.Equal(movedMusic, project.BackgroundMusic.AssetPath);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public void FadeSpeedPresets_MapToSensibleSecondsAndCycleVerySlowSlowMediumFast()
    {
        Assert.Equal(6.0, BackgroundMusic.FadeSpeedToSeconds(BackgroundMusicFadeSpeed.VerySlow), 3);
        Assert.Equal(3.0, BackgroundMusic.FadeSpeedToSeconds(BackgroundMusicFadeSpeed.Slow), 3);
        Assert.Equal(1.5, BackgroundMusic.FadeSpeedToSeconds(BackgroundMusicFadeSpeed.Medium), 3);
        Assert.Equal(0.5, BackgroundMusic.FadeSpeedToSeconds(BackgroundMusicFadeSpeed.Fast), 3);

        Assert.Equal("Very Slow", BackgroundMusic.FadeSpeedToDisplayName(BackgroundMusicFadeSpeed.VerySlow));
        Assert.Equal("Slow", BackgroundMusic.FadeSpeedToDisplayName(BackgroundMusicFadeSpeed.Slow));
        Assert.Equal("Medium", BackgroundMusic.FadeSpeedToDisplayName(BackgroundMusicFadeSpeed.Medium));
        Assert.Equal("Fast", BackgroundMusic.FadeSpeedToDisplayName(BackgroundMusicFadeSpeed.Fast));

        Assert.Equal(BackgroundMusicFadeSpeed.VerySlow, BackgroundMusic.SecondsToFadeSpeed(6.0));
        Assert.Equal(BackgroundMusicFadeSpeed.VerySlow, BackgroundMusic.SecondsToFadeSpeed(4.5));
        Assert.Equal(BackgroundMusicFadeSpeed.Slow, BackgroundMusic.SecondsToFadeSpeed(3.0));
        Assert.Equal(BackgroundMusicFadeSpeed.Medium, BackgroundMusic.SecondsToFadeSpeed(1.5));
        Assert.Equal(BackgroundMusicFadeSpeed.Fast, BackgroundMusic.SecondsToFadeSpeed(0.5));

        Assert.Equal(BackgroundMusicFadeSpeed.Slow, BackgroundMusic.NextFadeSpeed(BackgroundMusicFadeSpeed.VerySlow));
        Assert.Equal(BackgroundMusicFadeSpeed.Medium, BackgroundMusic.NextFadeSpeed(BackgroundMusicFadeSpeed.Slow));
        Assert.Equal(BackgroundMusicFadeSpeed.Fast, BackgroundMusic.NextFadeSpeed(BackgroundMusicFadeSpeed.Medium));
        Assert.Equal(BackgroundMusicFadeSpeed.VerySlow, BackgroundMusic.NextFadeSpeed(BackgroundMusicFadeSpeed.Fast));
    }

    [Fact]
    public void SetBackgroundMusicFadeCommand_WithCustomAnnouncement_AnnouncesSpeedAndSeconds()
    {
        var music = new BackgroundMusic
        {
            Name = "loop.wav",
            FadeInSeconds = BackgroundMusic.MediumFadeSeconds,
            FadeOutSeconds = BackgroundMusic.MediumFadeSeconds
        };

        var nextIn = BackgroundMusic.NextFadeSpeed(BackgroundMusic.SecondsToFadeSpeed(music.FadeInSeconds));
        var nextInSec = BackgroundMusic.FadeSpeedToSeconds(nextIn);
        var cmd = new SetBackgroundMusicFadeCommand(
            music,
            nextInSec,
            music.FadeOutSeconds,
            $"Background music '{music.Name}' fade in set to {BackgroundMusic.FadeSpeedToDisplayName(nextIn)} ({nextInSec:F1} seconds).");

        var cmdManager = new CommandManager();
        var announcements = new List<string>();
        cmdManager.AccessibilityNotification += (_, msg) => announcements.Add(msg);

        cmdManager.Execute(cmd);
        Assert.Equal(0.5, music.FadeInSeconds, 3);
        Assert.Equal("Background music 'loop.wav' fade in set to Fast (0.5 seconds).", announcements.Last());

        // Cycle from Fast -> Very Slow (6.0s)
        var verySlow = BackgroundMusic.NextFadeSpeed(BackgroundMusic.SecondsToFadeSpeed(music.FadeInSeconds));
        var verySlowSec = BackgroundMusic.FadeSpeedToSeconds(verySlow);
        var verySlowCmd = new SetBackgroundMusicFadeCommand(
            music,
            verySlowSec,
            verySlowSec,
            $"Background music '{music.Name}' fade in set to {BackgroundMusic.FadeSpeedToDisplayName(verySlow)} ({verySlowSec:F1} seconds).");

        cmdManager.Execute(verySlowCmd);
        Assert.Equal(6.0, music.FadeInSeconds, 3);
        Assert.Equal(6.0, music.FadeOutSeconds, 3);
        Assert.Equal("Background music 'loop.wav' fade in set to Very Slow (6.0 seconds).", announcements.Last());
        Assert.Equal(
            "Background music 'loop.wav' fade in Very Slow (6.0 seconds), fade out Very Slow (6.0 seconds).",
            TimelineAccessibilityNotifier.FormatBackgroundMusicFadesChanged(music));
    }

    [Fact]
    public void HelpContent_AndWpfFiles_WireKeyboardAndNvdaBackgroundMusicControls()
    {
        Assert.Contains(HelpContent.Sections, s => s.Heading.Contains("Background Music", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(HelpContent.Shortcuts, s => s.Keys == "Ctrl+B");
        Assert.Contains(HelpContent.Shortcuts, s => s.Keys == "Ctrl+Shift+B");
        var fadeInShortcut = Assert.Single(HelpContent.Shortcuts, s => s.Keys == "Alt+Shift+F");
        var fadeOutShortcut = Assert.Single(HelpContent.Shortcuts, s => s.Keys == "Alt+Shift+G");
        Assert.Contains("Very Slow", fadeInShortcut.Action);
        Assert.Contains("Very Slow", fadeOutShortcut.Action);

        var repoRoot = FindRepoRoot();
        var mainXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml"));
        var mainCs = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml.cs"));
        var bgPanelXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "Views", "BackgroundMusicPanel.xaml"));
        var clipPanelXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "Views", "ClipPropertiesPanel.xaml"));
        var vmCs = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "ViewModels", "MainViewModel.cs"));

        Assert.Contains("BackgroundMusicPreviewElement", mainXaml);
        Assert.Contains("views:BackgroundMusicPanel", mainXaml);
        Assert.Contains("IncreaseBackgroundMusicVolumeCommand", mainXaml);
        Assert.Contains("DecreaseBackgroundMusicVolumeCommand", mainXaml);
        Assert.Contains("ToggleMuteBackgroundMusicCommand", mainXaml);
        Assert.Contains("CycleBackgroundMusicFadeInSpeedCommand", mainXaml);
        Assert.Contains("CycleBackgroundMusicFadeOutSpeedCommand", mainXaml);
        Assert.Contains("Very Slow, Slow, Medium, and Fast (Alt+Shift+F)", mainXaml);
        Assert.Contains("Very Slow, Slow, Medium, and Fast (Alt+Shift+G)", mainXaml);
        Assert.Contains("BackgroundMusicAccessibleSummary", mainXaml);
        Assert.Contains("AutomationProperties.Name=\"Master volume slider\"", mainXaml);
        Assert.Contains("AutomationProperties.Name=\"Project background music volume slider\"", mainXaml);
        Assert.Contains("VolumeRatioToPercentConverter", mainXaml);

        Assert.Contains("OnBackgroundMusicPreviewStateChanged", mainCs);
        Assert.Contains("ImportBackgroundMusic_Click", mainCs);
        Assert.Contains("case Key.B:", mainCs);
        Assert.Contains("AnnounceBackgroundMusicStatus", mainCs);

        Assert.Contains("AutomationProperties.Name=\"Background music volume slider\"", bgPanelXaml);
        Assert.Contains("VolumeRatioToPercentConverter", bgPanelXaml);
        Assert.Contains("AutomationProperties.Name=\"Background music fade in speed\"", bgPanelXaml);
        Assert.Contains("AutomationProperties.Name=\"Background music fade out speed\"", bgPanelXaml);
        Assert.Contains("TabIndex=\"16\"", bgPanelXaml);
        Assert.Contains("TabIndex=\"17\"", bgPanelXaml);
        Assert.Contains("Focusable=\"False\"", bgPanelXaml);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(bgPanelXaml, "BackgroundMusicFadeSpeed\\.VerySlow").Count);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(bgPanelXaml, "BackgroundMusicFadeSpeed\\.Slow").Count);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(bgPanelXaml, "BackgroundMusicFadeSpeed\\.Medium").Count);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(bgPanelXaml, "BackgroundMusicFadeSpeed\\.Fast").Count);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(bgPanelXaml, "Content=\"Very Slow\"").Count);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(bgPanelXaml, "AutomationProperties\\.Name=\"Very Slow\"").Count);
        Assert.DoesNotContain("FadeInSeconds}", bgPanelXaml);
        Assert.DoesNotContain("FadeOutSeconds}", bgPanelXaml);

        Assert.Contains("VolumeRatioToPercentConverter", clipPanelXaml);
        Assert.Contains("ImportBackgroundMusicAsync", vmCs);
        Assert.Contains("FadeSpeedToDisplayName", vmCs);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CutCraft.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate CutCraft.sln");
    }
}
