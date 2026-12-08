using CutCraft.Core.Accessibility;
using CutCraft.Core.Models;
using Xunit;

namespace CutCraft.Core.Tests;

public class AccessibilityAndImportTests
{
    [Fact]
    public void Notifier_AnnounceMediaImported_IncludesFileNameAndDuration()
    {
        var messages = new List<string>();
        var notifier = new TimelineAccessibilityNotifier();
        notifier.SpokenMessageGenerated += (_, msg) => messages.Add(msg);

        notifier.AnnounceMediaImported("clip_intro.mp4", TimeSpan.FromSeconds(12.34));
        notifier.AnnounceMediaImported("raw_stream.mkv", TimeSpan.Zero);

        Assert.Equal(2, messages.Count);
        Assert.Contains("clip_intro.mp4", messages[0]);
        Assert.Contains("12.3 seconds", messages[0]);
        Assert.Contains("raw_stream.mkv", messages[1]);
        Assert.Contains("duration loading", messages[1]);
    }

    [Fact]
    public void Notifier_AnnounceClipPlaced_IncludesClipNamePositionAndTrack()
    {
        var messages = new List<string>();
        var notifier = new TimelineAccessibilityNotifier();
        notifier.SpokenMessageGenerated += (_, msg) => messages.Add(msg);

        notifier.AnnounceClipPlaced("demo.mp4", TimeSpan.FromSeconds(5.5), "Video Track", 30.0);

        var msg = Assert.Single(messages);
        Assert.Contains("demo.mp4", msg);
        Assert.Contains("00:00:05;15", msg);
        Assert.Contains("Video Track", msg);
    }

    [Theory]
    [InlineData("project.cutcraft", OpenTargetKind.Project)]
    [InlineData("project.json", OpenTargetKind.Project)]
    [InlineData("video.mp4", OpenTargetKind.Media)]
    [InlineData("movie.MKV", OpenTargetKind.Media)]
    [InlineData("song.mp3", OpenTargetKind.Media)]
    [InlineData("cover.png", OpenTargetKind.Media)]
    [InlineData("captions.srt", OpenTargetKind.Subtitle)]
    [InlineData("captions.vtt", OpenTargetKind.Subtitle)]
    [InlineData("notes.txt", OpenTargetKind.Unknown)]
    [InlineData("", OpenTargetKind.Unknown)]
    public void MediaFormats_ClassifyOpenTarget_RoutesFilesCorrectly(string fileName, OpenTargetKind expected)
    {
        Assert.Equal(expected, MediaFormats.ClassifyOpenTarget(fileName));
    }

    [Fact]
    public void MainWindowXaml_ConfiguresLiveRegionAndImportMediaShortcut()
    {
        var repoRoot = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml"));

        Assert.Contains("x:Name=\"AccessibilityStatusTextBlock\"", xaml);
        Assert.Contains("AutomationProperties.LiveSetting=\"Assertive\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"{Binding AccessibilityStatus}\"", xaml);
        Assert.DoesNotContain("AutomationProperties.Name=\"Screen Reader Live Announcement Status\"", xaml);

        Assert.Contains("Header=\"_Import Media...\"", xaml);
        Assert.Contains("InputGestureText=\"Ctrl+I\"", xaml);
        Assert.Contains("Click=\"ImportMedia_Click\"", xaml);
    }

    [Fact]
    public void MainWindowCodeBehind_RaisesLiveRegionChanged_HandlesCtrlIAndCtrlOMedia_AndPreservesSpaceOnButtons()
    {
        var repoRoot = FindRepoRoot();
        var cs = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml.cs"));

        Assert.Contains("AutomationEvents.LiveRegionChanged", cs);
        Assert.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", cs);
        Assert.Contains("Vm.OpenFileOrProjectAsync", cs);
        Assert.Contains("case Key.I:", cs);
        Assert.Contains("ShouldControlHandleSpaceKey", cs);
        Assert.Contains("ButtonBase", cs);
        Assert.Contains("CrashLogger.LogError", cs);
    }

    [Fact]
    public void MainViewModel_SelectsAssetOnImport_AndLogsImportAndOpenErrors()
    {
        var repoRoot = FindRepoRoot();
        var vm = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "ViewModels", "MainViewModel.cs"));

        Assert.Contains("SelectedAsset = asset;", vm);
        Assert.Contains("Notifier.AnnounceMediaImported(asset.Name, asset.Duration);", vm);
        Assert.Contains("Notifier.AnnounceClipPlaced(", vm);
        Assert.Contains("CrashLogger.LogError($\"Failed to import media", vm);
        Assert.Contains("CrashLogger.LogError($\"Failed to open project", vm);
        Assert.Contains("OpenFileOrProjectAsync", vm);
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
