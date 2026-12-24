using CutCraft.Core.Models;
using CutCraft.Media.Export;
using Xunit;

namespace CutCraft.Core.Tests;

public class FFmpegBuilderTests
{
    [Fact]
    public void BuildExportCommand_GeneratesValidComplexFilter()
    {
        var project = Project.CreateDefault("Export Graph Test");
        var videoTrack = project.Tracks[0];

        // Create temporary sample file path
        var tempFile = Path.Combine(Path.GetTempPath(), "test_video_1.mp4");
        File.WriteAllText(tempFile, "dummy");

        videoTrack.Clips.Add(new Clip
        {
            Name = "Clip 1",
            AssetPath = tempFile,
            InPoint = TimeSpan.FromSeconds(2),
            OutPoint = TimeSpan.FromSeconds(8),
            TimelineStart = TimeSpan.Zero,
            Speed = 1.0,
            Volume = 1.0
        });

        // Add brightness effect
        videoTrack.Clips[0].Effects.Add(new ClipEffect(EffectType.Brightness, new Dictionary<string, double> { { "value", 0.1 } }));

        // Add Text Overlay
        project.Overlays.Add(new TextOverlay
        {
            Text = "Welcome to CutCraft",
            FontSize = 32,
            ColorHex = "#FFFFFF",
            StartTime = TimeSpan.Zero,
            Duration = TimeSpan.FromSeconds(4)
        });

        var builder = new FFmpegFilterGraphBuilder();
        var settings = new ExportSettings
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "output.mp4"),
            Resolution = ExportResolution.Fhd1080p,
            Quality = ExportQuality.Standard
        };

        var command = builder.BuildExportCommand(project, settings);

        Assert.NotNull(command);
        Assert.Single(command.InputFiles);
        Assert.Contains(tempFile, command.InputFiles);
        Assert.Contains("trim=start=2.000:end=8.000", command.FilterComplex);
        Assert.Contains("eq=brightness=0.10", command.FilterComplex);
        Assert.Contains("drawtext=text='Welcome to CutCraft'", command.FilterComplex);
        Assert.Contains("libx264", command.FullCommandLine);
        Assert.Contains("aac", command.FullCommandLine);

        // Cleanup
        try { File.Delete(tempFile); } catch { }
    }

    [Fact]
    public void BuildExportCommand_WithMusicAtArbitraryPoint_AppliesAudioDelayAndMixing()
    {
        var project = Project.CreateDefault("Music Export Test");
        var videoTrack = project.Tracks[0];
        var audioTrack = project.Tracks[1];

        var tempVideo = Path.Combine(Path.GetTempPath(), "test_vid_bgm.mp4");
        var tempAudio = Path.Combine(Path.GetTempPath(), "test_music_bgm.mp3");
        File.WriteAllText(tempVideo, "dummy-video");
        File.WriteAllText(tempAudio, "dummy-audio");

        try
        {
            videoTrack.Clips.Add(new Clip
            {
                Name = "Base Video",
                AssetPath = tempVideo,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(30),
                TimelineStart = TimeSpan.Zero
            });

            // Music starting at 12.5 seconds
            var musicStart = TimeSpan.FromSeconds(12.5);
            audioTrack.Clips.Add(new Clip
            {
                Name = "Music Clip",
                AssetPath = tempAudio,
                Type = AssetType.Audio,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(10),
                TimelineStart = musicStart,
                Volume = 0.75
            });

            var builder = new FFmpegFilterGraphBuilder();
            var settings = new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "music_out.mp4"),
                Resolution = ExportResolution.Hd720p,
                Quality = ExportQuality.Draft
            };

            var command = builder.BuildExportCommand(project, settings);

            Assert.NotNull(command);
            Assert.Equal(2, command.InputFiles.Count);
            // Delay 12.5s = 12500ms
            Assert.Contains("adelay=12500|12500", command.FilterComplex);
            Assert.Contains("volume=0.75", command.FilterComplex);
            Assert.Contains("amix=inputs=2", command.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempVideo); } catch { }
            try { File.Delete(tempAudio); } catch { }
        }
    }

    [Fact]
    public void BuildExportCommand_WithImageClipOnVideoTrack_DoesNotMapMissingAudioStream()
    {
        var project = Project.CreateDefault("Image Export Test");
        var videoTrack = project.Tracks[0];
        var tempImage = Path.Combine(Path.GetTempPath(), "test_slide.png");
        var tempVideo = Path.Combine(Path.GetTempPath(), "test_clip.mp4");
        File.WriteAllText(tempImage, "dummy-image");
        File.WriteAllText(tempVideo, "dummy-video");

        try
        {
            videoTrack.Clips.Add(new Clip
            {
                Name = "Title Slide.png",
                AssetPath = tempImage,
                Type = AssetType.Image,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(4),
                TimelineStart = TimeSpan.Zero
            });

            videoTrack.Clips.Add(new Clip
            {
                Name = "Main Clip.mp4",
                AssetPath = tempVideo,
                Type = AssetType.Video,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(6),
                TimelineStart = TimeSpan.FromSeconds(4)
            });

            var builder = new FFmpegFilterGraphBuilder();
            var settings = new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "image_mix_out.mp4")
            };

            var command = builder.BuildExportCommand(project, settings);

            Assert.NotNull(command);
            Assert.DoesNotContain("[0:a]", command.FilterComplex);
            Assert.Contains("anullsrc=r=48000:cl=stereo:d=4.000[a_seg_0]", command.FilterComplex);
            Assert.Contains("[1:a]", command.FilterComplex);
            Assert.Contains("concat=n=2:v=0:a=1", command.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempImage); } catch { }
            try { File.Delete(tempVideo); } catch { }
        }
    }

    [Fact]
    public void BuildExportCommand_AppliesMasterVolumeOnceAndHonoursMasterMute()
    {
        var project = Project.CreateDefault("Master Volume Export Test");
        var videoTrack = project.Tracks[0];
        var audioTrack = project.Tracks[1];
        audioTrack.Volume = 0.5;

        var tempVideo = Path.Combine(Path.GetTempPath(), $"mv_vid_{Guid.NewGuid():N}.mp4");
        var tempAudio = Path.Combine(Path.GetTempPath(), $"mv_music_{Guid.NewGuid():N}.mp3");
        File.WriteAllText(tempVideo, "dummy-video");
        File.WriteAllText(tempAudio, "dummy-audio");

        try
        {
            videoTrack.Clips.Add(new Clip
            {
                Name = "Main Video",
                AssetPath = tempVideo,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(10),
                TimelineStart = TimeSpan.Zero,
                Volume = 1.0
            });

            audioTrack.Clips.Add(new Clip
            {
                Name = "Music",
                AssetPath = tempAudio,
                Type = AssetType.Audio,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(10),
                TimelineStart = TimeSpan.Zero,
                Volume = 0.8
            });

            var builder = new FFmpegFilterGraphBuilder();
            var settings = new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "master_vol_out.mp4")
            };

            // 1. MasterVolume at 0.5 applies once after mixing, without double-applying on clip/track volumes
            project.MasterVolume = 0.5;
            project.IsMasterMuted = false;

            var halfCmd = builder.BuildExportCommand(project, settings);
            Assert.Contains("volume=0.40", halfCmd.FilterComplex); // clip (0.8) * track (0.5)
            Assert.Contains("[a_mixed]volume=0.50[a_master]", halfCmd.FilterComplex);
            Assert.Equal("[a_master]", halfCmd.AudioMap);
            Assert.DoesNotContain("volume=0.20", halfCmd.FilterComplex);

            // 2. Master mute on produces silent audio stream while preserving video
            project.IsMasterMuted = true;
            var mutedCmd = builder.BuildExportCommand(project, settings);
            Assert.Contains("anullsrc=r=48000:cl=stereo:d=10.00[a_silent]", mutedCmd.FilterComplex);
            Assert.Equal("[a_silent]", mutedCmd.AudioMap);
            Assert.DoesNotContain("[0:a]", mutedCmd.FilterComplex);
            Assert.DoesNotContain("[1:a]", mutedCmd.FilterComplex);
            Assert.DoesNotContain("[a_master]", mutedCmd.FilterComplex);
            Assert.Contains("[0:v]", mutedCmd.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempVideo); } catch { }
            try { File.Delete(tempAudio); } catch { }
        }
    }

    [Fact]
    public void BuildExportCommand_Mp4UsesCrfAndFaststart_NoFixedBitrate()
    {
        var project = Project.CreateDefault("CRF Faststart Test");
        var tempVideo = Path.Combine(Path.GetTempPath(), $"crf_vid_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(tempVideo, "dummy-video");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Clip 1",
                AssetPath = tempVideo,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.Zero
            });

            var builder = new FFmpegFilterGraphBuilder();

            var mp4Cmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "crf_out.mp4"),
                Format = ExportFormat.Mp4,
                Resolution = ExportResolution.Fhd1080p,
                VideoBitrateKbps = 9000
            });

            Assert.Contains("-crf 18", mp4Cmd.FullCommandLine);
            Assert.Contains("-maxrate 13500k", mp4Cmd.FullCommandLine);
            Assert.Contains("-bufsize 18000k", mp4Cmd.FullCommandLine);
            Assert.Contains("-preset medium", mp4Cmd.FullCommandLine);
            Assert.Contains("-pix_fmt yuv420p", mp4Cmd.FullCommandLine);
            Assert.Contains("-movflags +faststart", mp4Cmd.FullCommandLine);
            Assert.DoesNotContain("-b:v", mp4Cmd.FullCommandLine);
            Assert.Contains("-c:a aac -b:a 192k", mp4Cmd.FullCommandLine);

            var gifCmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "crf_out.gif"),
                Format = ExportFormat.Gif,
                Resolution = ExportResolution.Hd720p
            });

            Assert.DoesNotContain("+faststart", gifCmd.FullCommandLine);
            Assert.DoesNotContain("-crf", gifCmd.FullCommandLine);

            var mp3Cmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "crf_out.mp3"),
                Format = ExportFormat.AudioOnlyMp3
            });

            Assert.DoesNotContain("+faststart", mp3Cmd.FullCommandLine);
            Assert.DoesNotContain("-crf", mp3Cmd.FullCommandLine);
        }
        finally
        {
            try { File.Delete(tempVideo); } catch { }
        }
    }

    [Theory]
    [InlineData(ExportQuality.Draft, 26)]
    [InlineData(ExportQuality.Standard, 20)]
    [InlineData(ExportQuality.High, 18)]
    public void BuildExportCommand_ExportQualityMapsToExpectedCrf(ExportQuality quality, int expectedCrf)
    {
        var project = Project.CreateDefault("Quality CRF Test");
        var tempVideo = Path.Combine(Path.GetTempPath(), $"qual_vid_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(tempVideo, "dummy-video");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Clip 1",
                AssetPath = tempVideo,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.Zero
            });

            var settings = new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "qual_out.mp4"),
                Quality = quality
            };

            Assert.Equal(expectedCrf, settings.Crf);

            var command = new FFmpegFilterGraphBuilder().BuildExportCommand(project, settings);
            Assert.Contains($"-crf {expectedCrf}", command.FullCommandLine);
        }
        finally
        {
            try { File.Delete(tempVideo); } catch { }
        }
    }

    [Fact]
    public void BuildExportCommand_MatchSource_UsesFirstVideoAssetDimensionsAndFrameRate()
    {
        var project = Project.CreateDefault("Match Source Test");
        var tempVideo = Path.Combine(Path.GetTempPath(), $"match_vid_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(tempVideo, "dummy-video");

        try
        {
            var asset = new MediaAsset
            {
                FilePath = tempVideo,
                Name = "4K Clip",
                Type = AssetType.Video,
                Width = 3840,
                Height = 2160,
                FrameRate = 60.0
            };
            project.MediaLibrary.Add(asset);
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "4K Clip",
                AssetId = asset.Id,
                AssetPath = tempVideo,
                Type = AssetType.Video,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.Zero
            });

            var builder = new FFmpegFilterGraphBuilder();
            var matchCmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "match_out.mp4"),
                Resolution = ExportResolution.MatchSource,
                MatchSourceFrameRate = true,
                FrameRate = 30.0
            });

            Assert.Contains("scale=3840:2160", matchCmd.FilterComplex);
            Assert.Contains("fps=60.00", matchCmd.FilterComplex);
            Assert.Contains("-maxrate 36000k", matchCmd.FullCommandLine);
            Assert.Contains("-bufsize 48000k", matchCmd.FullCommandLine);

            var fixedFpsCmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "fixed_fps_out.mp4"),
                Resolution = ExportResolution.MatchSource,
                MatchSourceFrameRate = false,
                FrameRate = 30.0
            });

            Assert.Contains("scale=3840:2160", fixedFpsCmd.FilterComplex);
            Assert.Contains("fps=30.00", fixedFpsCmd.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempVideo); } catch { }
        }
    }

    [Fact]
    public void BuildExportCommand_MatchSource_FallsBackToCanvasWhenNoVideoAsset()
    {
        var project = Project.CreateDefault("Canvas Fallback Test");
        project.CanvasWidth = 1080;
        project.CanvasHeight = 1920;
        var tempVideo = Path.Combine(Path.GetTempPath(), $"canvas_vid_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(tempVideo, "dummy-video");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Unanalyzed Clip",
                AssetPath = tempVideo,
                Type = AssetType.Video,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.Zero
            });

            var settings = new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "canvas_out.mp4"),
                Resolution = ExportResolution.MatchSource
            };

            Assert.Equal((1080, 1920), settings.GetDimensions(project));

            var command = new FFmpegFilterGraphBuilder().BuildExportCommand(project, settings);
            Assert.Contains("scale=1080:1920", command.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempVideo); } catch { }
        }
    }

    [Fact]
    public void BuildExportCommand_FitModeCropAndPad_GenerateExpectedFilters()
    {
        var project = Project.CreateDefault("Fit Mode Test");
        var tempVideo = Path.Combine(Path.GetTempPath(), $"fit_vid_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(tempVideo, "dummy-video");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Vertical Clip",
                AssetPath = tempVideo,
                Type = AssetType.Video,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.Zero
            });

            var builder = new FFmpegFilterGraphBuilder();

            var cropCmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "crop_out.mp4"),
                Resolution = ExportResolution.Fhd1080p,
                FitMode = ExportFitMode.Crop
            });
            Assert.Contains("scale=1920:1080:force_original_aspect_ratio=increase,crop=1920:1080", cropCmd.FilterComplex);
            Assert.DoesNotContain("pad=1920:1080", cropCmd.FilterComplex);

            var padCmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "pad_out.mp4"),
                Resolution = ExportResolution.Fhd1080p,
                FitMode = ExportFitMode.Pad
            });
            Assert.Contains("scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2", padCmd.FilterComplex);
        }
        finally
        {
            try { File.Delete(tempVideo); } catch { }
        }
    }

    [Theory]
    [InlineData(1920, 1080, 3840, 2160, false)]
    [InlineData(1920, 1080, 1280, 720, false)]
    [InlineData(1920, 1080, 1920, 1090, false)]
    [InlineData(1920, 1080, 1080, 1920, true)]
    [InlineData(1920, 1080, 1080, 1080, true)]
    [InlineData(1080, 1920, 1920, 1080, true)]
    public void HasAspectMismatch_DetectsMismatchOverOnePercent(
        int srcW, int srcH, int dstW, int dstH, bool expectedMismatch)
    {
        Assert.Equal(expectedMismatch, ExportSettings.HasAspectMismatch(srcW, srcH, dstW, dstH));
    }
}
