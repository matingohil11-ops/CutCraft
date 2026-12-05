using CutCraft.Core.Commands;
using CutCraft.Core.Models;
using CutCraft.Core.Subtitles;
using CutCraft.Media.Export;
using Xunit;

namespace CutCraft.Core.Tests;

public class BugFixRegressionTests
{
    private sealed class TrackedIntCommand : ICommand
    {
        private readonly List<int> _log;
        private readonly int _id;
        public string Description => $"Cmd {_id}";
        public string AccessibilityAnnouncement => Description;
        public bool CanUndo => true;

        public TrackedIntCommand(List<int> log, int id)
        {
            _log = log;
            _id = id;
        }

        public void Execute() => _log.Add(_id);
        public void Unexecute() => _log.Add(-_id);
    }

    [Fact]
    public void CommandManager_ExceedingMaxHistory_PreservesMostRecentUndoOrder()
    {
        var log = new List<int>();
        var manager = new CommandManager(maxHistory: 3);

        manager.Execute(new TrackedIntCommand(log, 1));
        manager.Execute(new TrackedIntCommand(log, 2));
        manager.Execute(new TrackedIntCommand(log, 3));
        manager.Execute(new TrackedIntCommand(log, 4));
        manager.Execute(new TrackedIntCommand(log, 5));

        log.Clear();
        Assert.Equal(3, manager.UndoCount);

        Assert.True(manager.Undo());
        Assert.True(manager.Undo());
        Assert.True(manager.Undo());
        Assert.False(manager.Undo());

        Assert.Equal(new[] { -5, -4, -3 }, log);
    }

    [Fact]
    public void SplitClipCommand_ClearsInternalCutTransitions()
    {
        var track = new Track { Name = "Video", Type = TrackType.Video };
        var clip = new Clip
        {
            Name = "Clip",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(10),
            TimelineStart = TimeSpan.Zero,
            TransitionIn = new Transition { Type = TransitionType.FadeToBlack, Duration = TimeSpan.FromSeconds(1) },
            TransitionOut = new Transition { Type = TransitionType.FadeToWhite, Duration = TimeSpan.FromSeconds(1) }
        };
        track.Clips.Add(clip);

        var cmd = new SplitClipCommand(track, clip, TimeSpan.FromSeconds(5));
        cmd.Execute();

        Assert.Equal(2, track.Clips.Count);
        Assert.NotNull(track.Clips[0].TransitionIn);
        Assert.Null(track.Clips[0].TransitionOut);
        Assert.Null(track.Clips[1].TransitionIn);
        Assert.NotNull(track.Clips[1].TransitionOut);
    }

    [Fact]
    public void SrtSubtitleService_ClearsOverlapWarning_ReplacesDollarLiteral_AndStripsBom()
    {
        var c1 = new CaptionItem(1, TimeSpan.Zero, TimeSpan.FromSeconds(4), "First");
        var c2 = new CaptionItem(2, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), "Second");
        var captions = new[] { c1, c2 };

        SrtSubtitleService.ValidateCaptions(captions);
        Assert.True(c1.HasOverlapWarning);

        c2.StartTime = TimeSpan.FromSeconds(4);
        c2.EndTime = TimeSpan.FromSeconds(7);
        var issues = SrtSubtitleService.ValidateCaptions(captions);
        Assert.False(c1.HasOverlapWarning);
        Assert.DoesNotContain(issues, i => i.Message.Contains("overlaps"));

        var priceCaps = new[] { new CaptionItem(1, TimeSpan.Zero, TimeSpan.FromSeconds(3), "Cost is PRICE here") };
        SrtSubtitleService.SearchAndReplace(priceCaps, "price", "$100", matchCase: false);
        Assert.Equal("Cost is $100 here", priceCaps[0].Text);

        var bomVtt = "\uFEFFWEBVTT\n\n00:00:01.000 --> 00:00:02.000\nHello BOM";
        var parsedVtt = SrtSubtitleService.ParseVtt(bomVtt);
        Assert.Single(parsedVtt);
        Assert.Equal("Hello BOM", parsedVtt[0].Text);
    }

    [Fact]
    public void FFmpegFilterGraphBuilder_GifAndMp3Exports_OmitUnconnectedStreams()
    {
        var project = Project.CreateDefault("Stream Isolation Test");
        var tempVid = Path.Combine(Path.GetTempPath(), "stream_iso_vid.mp4");
        File.WriteAllText(tempVid, "v");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Clip1",
                AssetPath = tempVid,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(4),
                TimelineStart = TimeSpan.Zero
            });
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Clip2",
                AssetPath = tempVid,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(4),
                TimelineStart = TimeSpan.FromSeconds(4),
                TransitionIn = new Transition { Type = TransitionType.CrossFade, Duration = TimeSpan.FromSeconds(1) }
            });

            var builder = new FFmpegFilterGraphBuilder();

            var gifCmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "out.gif"),
                Format = ExportFormat.Gif
            });
            Assert.DoesNotContain("[a_seg_", gifCmd.FilterComplex);
            Assert.DoesNotContain("acrossfade", gifCmd.FilterComplex);

            var mp3Cmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "out.mp3"),
                Format = ExportFormat.AudioOnlyMp3
            });
            Assert.DoesNotContain("[v_seg_", mp3Cmd.FilterComplex);
            Assert.DoesNotContain("xfade=", mp3Cmd.FilterComplex);
            Assert.Contains("acrossfade=", mp3Cmd.FilterComplex);

            var mp4Cmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "out.mp4"),
                Format = ExportFormat.Mp4
            });
            Assert.Contains("xfade=", mp4Cmd.FilterComplex);
            Assert.Contains("acrossfade=", mp4Cmd.FilterComplex);
            Assert.Contains("-pix_fmt yuv420p", mp4Cmd.FullCommandLine);
        }
        finally
        {
            try { File.Delete(tempVid); } catch { }
        }
    }
}
