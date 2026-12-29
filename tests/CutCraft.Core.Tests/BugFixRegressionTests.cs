using CutCraft.Core.Accessibility;
using CutCraft.Core.Commands;
using CutCraft.Core.Models;
using CutCraft.Core.Subtitles;
using CutCraft.Core.Timeline;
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

    [Fact]
    public void FFmpegFilterGraphBuilder_SlideAnimations_QuoteFilterExpressions()
    {
        var project = Project.CreateDefault("Slide Quote Test");
        var tempVid = Path.Combine(Path.GetTempPath(), $"slide_quote_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(tempVid, "v");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Base",
                AssetPath = tempVid,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(10),
                TimelineStart = TimeSpan.Zero
            });

            var slideUp = TitleCardPresets.CreateLowerThird("Host", "Subtitle", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4));
            project.Overlays.Add(slideUp);

            var slideLeft = TitleCardPresets.CreateLowerThird("Guest", "Bio", TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(4));
            slideLeft.Animation = TextAnimationType.SlideLeft;
            project.Overlays.Add(slideLeft);

            var cmd = new FFmpegFilterGraphBuilder().BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "slide_out.mp4"),
                Format = ExportFormat.Mp4
            });

            Assert.Contains(":y='if(lt(t,", cmd.FilterComplex);
            Assert.Contains(":x='if(lt(t,", cmd.FilterComplex);
            Assert.DoesNotContain(":y=if(lt(t,", cmd.FilterComplex);
            Assert.DoesNotContain(":x=if(lt(t,", cmd.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempVid); } catch { }
        }
    }

    [Fact]
    public void FFmpegFilterGraphBuilder_ConvertsWpfArgbHexToFfmpegRgba()
    {
        var project = Project.CreateDefault("Color Conversion Test");
        var tempVid = Path.Combine(Path.GetTempPath(), $"color_conv_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(tempVid, "v");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Base",
                AssetPath = tempVid,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(6),
                TimelineStart = TimeSpan.Zero
            });

            var lowerThird = TitleCardPresets.CreateLowerThird("Title", "Sub", TimeSpan.Zero, TimeSpan.FromSeconds(3));
            lowerThird.ShadowColorHex = "#AA000000";
            lowerThird.ShadowDepth = 2;
            project.Overlays.Add(lowerThird);

            var cmd = new FFmpegFilterGraphBuilder().BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "color_out.mp4"),
                Format = ExportFormat.Mp4
            });

            Assert.Contains("boxcolor=0x111827CC", cmd.FilterComplex);
            Assert.Contains("bordercolor=0x00BCF9FF", cmd.FilterComplex);
            Assert.Contains("shadowcolor=0x000000AA", cmd.FilterComplex);
            Assert.DoesNotContain("0xCC111827", cmd.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempVid); } catch { }
        }
    }

    [Fact]
    public void FFmpegFilterGraphBuilder_AppliesRotationBeforeScaleAndRoundsOddMp4Dimensions()
    {
        var project = Project.CreateDefault("Rotate Odd Test");
        var tempVid = Path.Combine(Path.GetTempPath(), $"rot_odd_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(tempVid, "v");

        try
        {
            var asset = new MediaAsset
            {
                FilePath = tempVid,
                Name = "odd.mp4",
                Type = AssetType.Video,
                Width = 1279,
                Height = 721,
                FrameRate = 30.0
            };
            project.MediaLibrary.Add(asset);
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Rotated",
                AssetId = asset.Id,
                AssetPath = tempVid,
                Type = AssetType.Video,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(4),
                TimelineStart = TimeSpan.Zero,
                Rotation = 90,
                PanZoom = PanZoomType.ZoomIn
            });

            var cmd = new FFmpegFilterGraphBuilder().BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "rot_odd_out.mp4"),
                Resolution = ExportResolution.MatchSource,
                Format = ExportFormat.Mp4
            });

            int transposeIdx = cmd.FilterComplex.IndexOf("transpose=1", StringComparison.Ordinal);
            int scaleIdx = cmd.FilterComplex.IndexOf("scale=1278:720", StringComparison.Ordinal);
            int zoompanIdx = cmd.FilterComplex.IndexOf("zoompan=", StringComparison.Ordinal);
            Assert.True(transposeIdx >= 0, "Expected transpose=1");
            Assert.True(scaleIdx > transposeIdx, "Expected transpose=1 before scale=1278:720");
            Assert.Contains("setsar=1", cmd.FilterComplex);
            Assert.True(zoompanIdx > scaleIdx, "Expected zoompan= after scale=1278:720");
        }
        finally
        {
            try { File.Delete(tempVid); } catch { }
        }
    }

    [Fact]
    public void FFmpegFilterGraphBuilder_AmixUsesLongestWhenNoBaseAudio_AndClampsShortClipXfade()
    {
        var project = Project.CreateDefault("Amix And Short Xfade Test");
        var tempVid = Path.Combine(Path.GetTempPath(), $"short_xfade_{Guid.NewGuid():N}.mp4");
        var tempAud = Path.Combine(Path.GetTempPath(), $"amix_aud_{Guid.NewGuid():N}.mp3");
        File.WriteAllText(tempVid, "v");
        File.WriteAllText(tempAud, "a");

        try
        {
            project.Tracks[1].Clips.Add(new Clip
            {
                Name = "A1",
                AssetPath = tempAud,
                Type = AssetType.Audio,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(2),
                TimelineStart = TimeSpan.Zero
            });
            project.Tracks[1].Clips.Add(new Clip
            {
                Name = "A2",
                AssetPath = tempAud,
                Type = AssetType.Audio,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.FromSeconds(2)
            });

            var builder = new FFmpegFilterGraphBuilder();
            var audioCmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "amix_longest.mp3"),
                Format = ExportFormat.AudioOnlyMp3
            });
            Assert.Contains("amix=inputs=2:duration=longest:dropout_transition=2", audioCmd.FilterComplex);

            // Two 0.1s video clips with a 1.0s transition should clamp transDur to 0.05s and offset to 0.05s
            var xfadeProject = Project.CreateDefault("Short Xfade");
            xfadeProject.Tracks[0].Clips.Add(new Clip
            {
                Name = "S1",
                AssetPath = tempVid,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromMilliseconds(100),
                TimelineStart = TimeSpan.Zero
            });
            xfadeProject.Tracks[0].Clips.Add(new Clip
            {
                Name = "S2",
                AssetPath = tempVid,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromMilliseconds(100),
                TimelineStart = TimeSpan.FromMilliseconds(100),
                TransitionIn = new Transition { Type = TransitionType.CrossFade, Duration = TimeSpan.FromSeconds(1.0) }
            });

            var xfadeCmd = builder.BuildExportCommand(xfadeProject, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "short_xfade.mp4"),
                Format = ExportFormat.Mp4
            });
            Assert.Contains("xfade=transition=fade:duration=0.05:offset=0.05", xfadeCmd.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempVid); } catch { }
            try { File.Delete(tempAud); } catch { }
        }
    }

    [Fact]
    public void TimelineEngine_FindGaps_HandlesNestedAndOverlappingClips()
    {
        var track = new Track { Name = "Video 1", Type = TrackType.Video };
        // A: 0..20s, B: 5..8s (nested inside A), C: 10..15s (still inside A), D: 22..25s (real gap 20..22s)
        track.Clips.Add(new Clip { Name = "A", TimelineStart = TimeSpan.Zero, InPoint = TimeSpan.Zero, OutPoint = TimeSpan.FromSeconds(20) });
        track.Clips.Add(new Clip { Name = "B", TimelineStart = TimeSpan.FromSeconds(5), InPoint = TimeSpan.Zero, OutPoint = TimeSpan.FromSeconds(3) });
        track.Clips.Add(new Clip { Name = "C", TimelineStart = TimeSpan.FromSeconds(10), InPoint = TimeSpan.Zero, OutPoint = TimeSpan.FromSeconds(5) });
        track.Clips.Add(new Clip { Name = "D", TimelineStart = TimeSpan.FromSeconds(22), InPoint = TimeSpan.Zero, OutPoint = TimeSpan.FromSeconds(3) });

        var gaps = new TimelineEngine().FindGaps(track);

        var gap = Assert.Single(gaps);
        Assert.Equal(TimeSpan.FromSeconds(20), gap.Start);
        Assert.Equal(TimeSpan.FromSeconds(22), gap.End);
    }

    [Fact]
    public void SplitClipCommand_ClampsSpeedBelowMinimum()
    {
        var track = new Track { Name = "Video", Type = TrackType.Video };
        var clip = new Clip
        {
            Name = "Slow",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(10),
            TimelineStart = TimeSpan.Zero,
            Speed = 0.0 // TimelineDuration clamps speed to 0.1 -> 100s on timeline
        };
        track.Clips.Add(clip);

        var cmd = new SplitClipCommand(track, clip, TimeSpan.FromSeconds(50));
        cmd.Execute();

        Assert.Equal(2, track.Clips.Count);
        Assert.Equal(TimeSpan.FromSeconds(5), track.Clips[0].OutPoint);
        Assert.Equal(TimeSpan.FromSeconds(5), track.Clips[1].InPoint);
    }

    [Fact]
    public void SrtSubtitleService_SearchAndReplace_HandlesNullCaptionText()
    {
        var captions = new[]
        {
            new CaptionItem(1, TimeSpan.Zero, TimeSpan.FromSeconds(2), null!),
            new CaptionItem(2, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), "Hello world")
        };

        int replaced = SrtSubtitleService.SearchAndReplace(captions, "world", "CutCraft");

        Assert.Equal(1, replaced);
        Assert.Equal("Hello CutCraft", captions[1].Text);
    }

    [Fact]
    public void TimelineAccessibilityNotifier_AnnouncePlayheadMoved_IncludesHoursOverOneHour()
    {
        var messages = new List<string>();
        var notifier = new TimelineAccessibilityNotifier();
        notifier.SpokenMessageGenerated += (_, msg) => messages.Add(msg);

        notifier.AnnouncePlayheadMoved(new TimeSpan(0, 1, 5, 10, 250), activeClip: null);
        Assert.Contains("1 hour 5 minutes 10 seconds 250 milliseconds", Assert.Single(messages));

        messages.Clear();
        notifier.AnnouncePlayheadMoved(new TimeSpan(0, 2, 0, 5, 0), activeClip: null);
        Assert.Contains("2 hours 0 minutes 5 seconds 0 milliseconds", Assert.Single(messages));
    }

    [Fact]
    public void SystemAudioCueService_DisposeAfterCue_ExitsCleanlyWithoutThrowing()
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var done = new ManualResetEventSlim(false);
        var service = new SystemAudioCueService((_, _) => done.Set());
        service.PlayCutCue();
        Assert.True(done.Wait(2000));
        service.Dispose();
    }
}
