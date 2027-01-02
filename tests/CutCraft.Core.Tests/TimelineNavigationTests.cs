using CutCraft.Core.Commands;
using CutCraft.Core.Models;
using CutCraft.Core.Timeline;
using Xunit;

namespace CutCraft.Core.Tests;

public class TimelineNavigationTests
{
    [Fact]
    public void JKL_Controls_AccelerateForwardAndReverse()
    {
        var controller = new PlaybackNavigationController();

        // Press L once -> 1.0x forward
        controller.PressL();
        Assert.Equal(1.0, controller.PlaybackRate);
        Assert.Equal(NavigationPlaybackDirection.Forward, controller.Direction);

        // Press L twice -> 2.0x
        controller.PressL();
        Assert.Equal(2.0, controller.PlaybackRate);

        // Press L three times -> 4.0x
        controller.PressL();
        Assert.Equal(4.0, controller.PlaybackRate);

        // Press K -> paused
        controller.PressK();
        Assert.Equal(0.0, controller.PlaybackRate);
        Assert.Equal(NavigationPlaybackDirection.Stopped, controller.Direction);

        // Press J once -> -1.0x reverse
        controller.PressJ();
        Assert.Equal(-1.0, controller.PlaybackRate);
        Assert.Equal(NavigationPlaybackDirection.Reverse, controller.Direction);

        // Press J twice -> -2.0x reverse
        controller.PressJ();
        Assert.Equal(-2.0, controller.PlaybackRate);
    }

    [Fact]
    public void EditPointNavigation_JumpsToNextAndPreviousCuts()
    {
        var project = Project.CreateDefault("Cut Nav Test");
        var track = project.Tracks[0];

        // Clip 1: 0s to 5s
        track.Clips.Add(new Clip
        {
            Name = "Clip 1",
            TimelineStart = TimeSpan.Zero,
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(5)
        });

        // Clip 2: 5s to 12s
        track.Clips.Add(new Clip
        {
            Name = "Clip 2",
            TimelineStart = TimeSpan.FromSeconds(5),
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(7)
        });

        var engine = new TimelineEngine();
        var controller = new PlaybackNavigationController(engine);

        // Start at 2.0s
        controller.SetPosition(TimeSpan.FromSeconds(2), project);

        // Jump next edit point -> 5.0s (the cut between clip 1 and 2)
        controller.JumpToNextEditPoint(project);
        Assert.Equal(TimeSpan.FromSeconds(5), controller.CurrentPosition);

        // Jump next edit point -> 12.0s (end of clip 2)
        controller.JumpToNextEditPoint(project);
        Assert.Equal(TimeSpan.FromSeconds(12), controller.CurrentPosition);

        // Jump previous edit point -> back to 5.0s
        controller.JumpToPreviousEditPoint(project);
        Assert.Equal(TimeSpan.FromSeconds(5), controller.CurrentPosition);

        // Jump previous edit point -> back to 0.0s
        controller.JumpToPreviousEditPoint(project);
        Assert.Equal(TimeSpan.Zero, controller.CurrentPosition);
    }

    [Fact]
    public void MarkerCommands_AddAndRemoveWithUndo()
    {
        var project = Project.CreateDefault("Marker Test");
        var commandManager = new CommandManager();

        var marker = new TimelineMarker(TimeSpan.FromSeconds(4.5), "Chorus Drop", "#FF0000");

        var addCmd = new AddMarkerCommand(project, marker);
        commandManager.Execute(addCmd);

        Assert.Single(project.Markers);
        Assert.Equal("Chorus Drop", project.Markers[0].Label);

        // Undo
        commandManager.Undo();
        Assert.Empty(project.Markers);

        // Redo
        commandManager.Redo();
        Assert.Single(project.Markers);

        // Remove
        var removeCmd = new RemoveMarkerCommand(project, marker);
        commandManager.Execute(removeCmd);
        Assert.Empty(project.Markers);
    }

    [Fact]
    public void Timeline_EmptyProject_HasZeroDuration()
    {
        var project = Project.CreateDefault("Empty Test");
        Assert.Equal(TimeSpan.Zero, project.Duration);
    }

    [Fact]
    public async Task MediaAnalyzer_Fallback_HandlesNonExistentAndSampleFilesGracefully()
    {
        var analyzer = new CutCraft.Media.Analysis.FFprobeMediaAnalyzer("nonexistent_ffprobe_exe");
        var tempFile = Path.GetTempFileName() + ".mp4";
        try
        {
            await File.WriteAllBytesAsync(tempFile, new byte[100]);
            var asset = await analyzer.AnalyzeAssetAsync(tempFile);
            Assert.NotNull(asset);
            Assert.Equal(AssetType.Video, asset.Type);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Theory]
    [InlineData(0.0, 30.0, "00:00:00;00")]
    [InlineData(1.5, 30.0, "00:00:01;15")]
    [InlineData(65.0, 30.0, "00:01:05;00")]
    [InlineData(3661.0, 30.0, "01:01:01;00")]
    [InlineData(-10.0, 30.0, "00:00:00;00")]
    public void FormatTimecode_FormatsAccurately(double totalSeconds, double fps, string expected)
    {
        var time = TimeSpan.FromSeconds(totalSeconds);
        var result = TimelineEngine.FormatTimecode(time, fps);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void TimeToFrames_And_FramesToTime_RoundTripAccurately()
    {
        var time = TimeSpan.FromSeconds(5.5);
        var frames = TimelineEngine.TimeToFrames(time, 30.0);
        Assert.Equal(165, frames);

        var restoredTime = TimelineEngine.FramesToTime(frames, 30.0);
        Assert.Equal(time.TotalSeconds, restoredTime.TotalSeconds, precision: 3);

        // Negative handling
        Assert.Equal(0, TimelineEngine.TimeToFrames(TimeSpan.FromSeconds(-5), 30.0));
        Assert.Equal(TimeSpan.Zero, TimelineEngine.FramesToTime(-10, 30.0));
    }

    [Theory]
    [InlineData(10.0, 30.0, 8.0, 12.0)]
    [InlineData(0.0, 30.0, 0.0, 2.0)]
    [InlineData(0.8, 30.0, 0.0, 2.8)]
    [InlineData(30.0, 30.0, 28.0, 30.0)]
    [InlineData(29.2, 30.0, 27.2, 30.0)]
    [InlineData(0.7, 1.5, 0.0, 1.5)]
    [InlineData(0.0, 1.5, 0.0, 1.5)]
    [InlineData(1.5, 1.5, 0.0, 1.5)]
    [InlineData(5.0, 0.0, 0.0, 0.0)]
    [InlineData(-2.0, 10.0, 0.0, 2.0)]
    [InlineData(15.0, 10.0, 8.0, 10.0)]
    public void ComputePreviewWindow_ClampsAtBothEnds(
        double playheadSeconds,
        double durationSeconds,
        double expectedStartSeconds,
        double expectedEndSeconds)
    {
        var (start, end) = TimelineEngine.ComputePreviewWindow(
            TimeSpan.FromSeconds(playheadSeconds),
            TimeSpan.FromSeconds(durationSeconds));

        Assert.Equal(expectedStartSeconds, start.TotalSeconds, precision: 6);
        Assert.Equal(expectedEndSeconds, end.TotalSeconds, precision: 6);
    }

    [Fact]
    public void ComputePreviewWindow_SupportsCustomPreAndPostRoll()
    {
        var (start, end) = TimelineEngine.ComputePreviewWindow(
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(30),
            preRoll: TimeSpan.FromSeconds(1.5),
            postRoll: TimeSpan.FromSeconds(3.0));

        Assert.Equal(TimeSpan.FromSeconds(8.5), start);
        Assert.Equal(TimeSpan.FromSeconds(13.0), end);
    }

    [Theory]
    [InlineData(10.0, 30.0, 5.0, 5.0, 5.0, 15.0)]
    [InlineData(2.0, 30.0, 5.0, 5.0, 0.0, 7.0)]
    [InlineData(28.0, 30.0, 5.0, 5.0, 23.0, 30.0)]
    [InlineData(3.0, 8.0, 10.0, 10.0, 0.0, 8.0)]
    [InlineData(0.0, 30.0, 3.0, 4.0, 0.0, 4.0)]
    [InlineData(30.0, 30.0, 4.0, 3.0, 26.0, 30.0)]
    public void ComputePreviewWindow_CustomPreAndPostRoll_ClampsAtStartAndEnd(
        double playheadSeconds,
        double durationSeconds,
        double preRollSeconds,
        double postRollSeconds,
        double expectedStartSeconds,
        double expectedEndSeconds)
    {
        var (start, end) = TimelineEngine.ComputePreviewWindow(
            TimeSpan.FromSeconds(playheadSeconds),
            TimeSpan.FromSeconds(durationSeconds),
            preRoll: TimeSpan.FromSeconds(preRollSeconds),
            postRoll: TimeSpan.FromSeconds(postRollSeconds));

        Assert.Equal(expectedStartSeconds, start.TotalSeconds, precision: 6);
        Assert.Equal(expectedEndSeconds, end.TotalSeconds, precision: 6);
    }
}
