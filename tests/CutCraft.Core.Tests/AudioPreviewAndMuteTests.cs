using CutCraft.Core.Accessibility;
using CutCraft.Core.Models;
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
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? repoRoot = null;
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CutCraft.sln")))
            {
                repoRoot = dir.FullName;
                break;
            }
            dir = dir.Parent;
        }
        Assert.NotNull(repoRoot);

        var codeBehind = File.ReadAllText(Path.Combine(repoRoot!, "src", "CutCraft.Wpf", "MainWindow.xaml.cs"));
        var vm = File.ReadAllText(Path.Combine(repoRoot!, "src", "CutCraft.Wpf", "ViewModels", "MainViewModel.cs"));
        var mainXaml = File.ReadAllText(Path.Combine(repoRoot!, "src", "CutCraft.Wpf", "MainWindow.xaml"));
        var propsXaml = File.ReadAllText(Path.Combine(repoRoot!, "src", "CutCraft.Wpf", "Views", "ClipPropertiesPanel.xaml"));

        Assert.Contains("SyncMediaElementAudioAndSpeed", codeBehind);
        Assert.Contains("Math.Abs(element.SpeedRatio - clampedSpeed) > 0.001", codeBehind);
        Assert.Contains("[Preview] MediaOpened: HasAudio=", codeBehind);

        Assert.Contains("AnnounceVolumeChanged", vm);
        Assert.Contains("AnnounceMuteChanged", vm);
        Assert.Contains("ToggleMuteSelectedClip", vm);
        Assert.Contains("ToggleMasterMute", vm);
        Assert.Contains("IncreaseMasterVolume", vm);
        Assert.Contains("DecreaseMasterVolume", vm);

        Assert.Contains("ToggleMuteSelectedClipCommand", mainXaml);
        Assert.Contains("ToggleMasterMuteCommand", mainXaml);
        Assert.Contains("IncreaseMasterVolumeCommand", mainXaml);
        Assert.Contains("DecreaseMasterVolumeCommand", mainXaml);
        Assert.Contains("IsChecked=\"{Binding IsMuted}\"", propsXaml);
    }
}
