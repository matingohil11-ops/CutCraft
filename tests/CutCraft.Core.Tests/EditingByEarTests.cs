using System.Buffers.Binary;
using CutCraft.Core.Accessibility;
using CutCraft.Core.Commands;
using CutCraft.Core.Models;
using CutCraft.Media.Audio;
using Xunit;

namespace CutCraft.Core.Tests;

public class EditingByEarTests
{
    #region Silence Parsing & Speech Segments

    [Fact]
    public void SilenceDetector_ParseOutput_ExtractsSilencesAndSpokenSegments()
    {
        const string stderr = """
            Input #0, wav, from 'talk.wav':
              Duration: 00:00:12.00, bitrate: 768 kb/s
            [silencedetect @ 0000021abc] silence_start: -0.0005
            [silencedetect @ 0000021abc] silence_end: 1.50 | silence_duration: 1.50
            [silencedetect @ 0000021abc] silence_start: 4.00
            [silencedetect @ 0000021abc] silence_end: 6.25 | silence_duration: 2.25
            [silencedetect @ 0000021abc] silence_start: 10.00
            """;

        var result = SilenceDetector.ParseOutput(stderr);

        Assert.Equal(TimeSpan.FromSeconds(12.0), result.MediaDuration);
        Assert.Equal(3, result.Silences.Count);
        Assert.Equal(TimeSpan.Zero, result.Silences[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(1.5), result.Silences[0].End);
        Assert.Equal(TimeSpan.FromSeconds(4.0), result.Silences[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(6.25), result.Silences[1].End);
        // Trailing unclosed silence runs to the end of the file
        Assert.Equal(TimeSpan.FromSeconds(10.0), result.Silences[2].Start);
        Assert.Equal(TimeSpan.FromSeconds(12.0), result.Silences[2].End);

        Assert.Equal(2, result.SpeechSegments.Count);
        Assert.Equal(TimeSpan.FromSeconds(1.5), result.SpeechSegments[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(4.0), result.SpeechSegments[0].End);
        Assert.Equal(TimeSpan.FromSeconds(6.25), result.SpeechSegments[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(10.0), result.SpeechSegments[1].End);
    }

    [Fact]
    public void SilenceDetector_ParseSilenceIntervals_HandlesOrphanEndAndMergesOverlaps()
    {
        const string stderr = """
            [silencedetect @ 0x1] silence_end: 2.0 | silence_duration: 1.5
            [silencedetect @ 0x1] silence_start: 1.8
            [silencedetect @ 0x1] silence_end: 3.0 | silence_duration: 1.2
            [silencedetect @ 0x1] silence_start: 5e-1
            """;

        var silences = SilenceDetector.ParseSilenceIntervals(stderr, TimeSpan.FromSeconds(5.0));

        // [0.5, 2.0] and [1.8, 3.0] and trailing [0.5, 5.0] collapse cleanly into one [0.5, 5.0] interval
        var single = Assert.Single(silences);
        Assert.Equal(TimeSpan.FromSeconds(0.5), single.Start);
        Assert.Equal(TimeSpan.FromSeconds(5.0), single.End);
    }

    [Fact]
    public void SilenceDetector_ComputeSpokenSegments_HandlesNoSilenceAndAllSilence()
    {
        var allSpeech = SilenceDetector.ComputeSpokenSegments(
            Array.Empty<SilenceInterval>(),
            TimeSpan.FromSeconds(8));
        var seg = Assert.Single(allSpeech);
        Assert.Equal(TimeSpan.Zero, seg.Start);
        Assert.Equal(TimeSpan.FromSeconds(8), seg.End);

        var noSpeech = SilenceDetector.ComputeSpokenSegments(
            new[] { new SilenceInterval(TimeSpan.Zero, TimeSpan.FromSeconds(8)) },
            TimeSpan.FromSeconds(8));
        Assert.Empty(noSpeech);
    }

    [Fact]
    public void SilenceDetector_MapToTimeline_RespectsInOutAndSpeed()
    {
        var clip = new Clip
        {
            Name = "trimmed.mp4",
            InPoint = TimeSpan.FromSeconds(2),
            OutPoint = TimeSpan.FromSeconds(10),
            TimelineStart = TimeSpan.FromSeconds(5),
            Speed = 2.0
        };

        var sourceSpeech = new[]
        {
            new SpeechSegment(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(1.5)), // before InPoint
            new SpeechSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4)),   // clipped to [2, 4] -> timeline [5, 6]
            new SpeechSegment(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(12)),  // clipped to [6, 10] -> timeline [7, 9]
        };

        var mapped = SilenceDetector.MapToTimeline(clip, sourceSpeech);

        Assert.Equal(2, mapped.Count);
        Assert.Equal(TimeSpan.FromSeconds(5), mapped[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(6), mapped[0].End);
        Assert.Equal(TimeSpan.FromSeconds(7), mapped[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(9), mapped[1].End);

        Assert.Equal(TimeSpan.FromSeconds(7), SilenceDetector.FindNextSpeechStart(TimeSpan.FromSeconds(5), mapped));
        Assert.Null(SilenceDetector.FindNextSpeechStart(TimeSpan.FromSeconds(7), mapped));
        Assert.Equal(TimeSpan.FromSeconds(5), SilenceDetector.FindPreviousSpeechStart(TimeSpan.FromSeconds(7), mapped));
        Assert.Null(SilenceDetector.FindPreviousSpeechStart(TimeSpan.FromSeconds(5), mapped));
    }

    [Fact]
    public void SilenceDetector_ComputeTrimToSilence_ChoosesNearestEdgeOrOnlySilentEdge()
    {
        var clip = new Clip
        {
            Name = "voice.wav",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(10),
            TimelineStart = TimeSpan.Zero,
            Speed = 1.0
        };

        var bothEdges = new SilenceDetectionResult(
            TimeSpan.FromSeconds(10),
            new[]
            {
                new SilenceInterval(TimeSpan.Zero, TimeSpan.FromSeconds(2)),
                new SilenceInterval(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(10))
            },
            new[] { new SpeechSegment(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8)) });

        var headProposal = SilenceDetector.ComputeTrimToSilence(clip, bothEdges, TimeSpan.FromSeconds(1));
        Assert.NotNull(headProposal);
        Assert.Equal(TrimEdge.Start, headProposal.Edge);
        Assert.Equal(TimeSpan.FromSeconds(2), headProposal.NewSourcePoint);
        Assert.Equal(TimeSpan.FromSeconds(2), headProposal.TrimmedAmount);

        var tailProposal = SilenceDetector.ComputeTrimToSilence(clip, bothEdges, TimeSpan.FromSeconds(9));
        Assert.NotNull(tailProposal);
        Assert.Equal(TrimEdge.End, tailProposal.Edge);
        Assert.Equal(TimeSpan.FromSeconds(8), tailProposal.NewSourcePoint);
        Assert.Equal(TimeSpan.FromSeconds(2), tailProposal.TrimmedAmount);

        var tailOnly = new SilenceDetectionResult(
            TimeSpan.FromSeconds(10),
            new[] { new SilenceInterval(TimeSpan.FromSeconds(7.5), TimeSpan.FromSeconds(10)) },
            new[] { new SpeechSegment(TimeSpan.Zero, TimeSpan.FromSeconds(7.5)) });

        var tailOnlyProposal = SilenceDetector.ComputeTrimToSilence(clip, tailOnly, TimeSpan.Zero);
        Assert.NotNull(tailOnlyProposal);
        Assert.Equal(TrimEdge.End, tailOnlyProposal.Edge);
        Assert.Equal(TimeSpan.FromSeconds(7.5), tailOnlyProposal.NewSourcePoint);
    }

    [Fact]
    public async Task SilenceDetector_DetectAsync_ReturnsEmptyForMissingFile()
    {
        var detector = new SilenceDetector();
        var result = await detector.DetectAsync(Path.Combine(Path.GetTempPath(), $"missing_{Guid.NewGuid():N}.wav"));
        Assert.Empty(result.Silences);
        Assert.Empty(result.SpeechSegments);
        Assert.Equal(0, detector.CachedEntryCount);
    }

    [Fact]
    public async Task SilenceDetector_DetectAsync_CachesPerClipUntilInvalidated()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"cutcraft_silence_{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(tempFile, new byte[] { 1, 2, 3, 4 });
        try
        {
            int runCount = 0;
            var expected = new SilenceDetectionResult(
                TimeSpan.FromSeconds(5),
                new[] { new SilenceInterval(TimeSpan.Zero, TimeSpan.FromSeconds(1)) },
                new[] { new SpeechSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)) });

            var detector = new SilenceDetector((_, _, _, _) =>
            {
                Interlocked.Increment(ref runCount);
                return Task.FromResult(expected);
            });

            var first = await detector.DetectAsync(tempFile, TimeSpan.FromSeconds(5));
            var second = await detector.DetectAsync(tempFile, TimeSpan.FromSeconds(5));
            var third = await detector.DetectAsync(tempFile, TimeSpan.FromSeconds(5));

            Assert.Equal(1, runCount);
            Assert.Equal(1, detector.CachedEntryCount);
            Assert.Same(first, second);
            Assert.Same(second, third);

            detector.InvalidateCache(tempFile);
            Assert.Equal(0, detector.CachedEntryCount);

            _ = await detector.DetectAsync(tempFile, TimeSpan.FromSeconds(5));
            Assert.Equal(2, runCount);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void SilenceDetector_InvalidateAndClearCache_WorksWithoutThrowing()
    {
        var detector = new SilenceDetector();
        detector.InvalidateCache(Path.Combine(Path.GetTempPath(), "any.wav"));
        detector.ClearCache();
        Assert.Equal(0, detector.CachedEntryCount);
    }

    #endregion

    #region Distinct Audio Cues

    [Fact]
    public void AudioCueTable_HasAllNineActions_DistinctFrequencyAndLength_AllUnder80Ms()
    {
        var allKinds = Enum.GetValues<AudioCueKind>();
        Assert.Equal(9, allKinds.Length);
        Assert.Equal(9, AudioCueTable.Specs.Count);

        foreach (var kind in allKinds)
        {
            Assert.True(AudioCueTable.Specs.ContainsKey(kind), $"Missing cue spec for {kind}");
        }

        var specs = AudioCueTable.Specs.Values.ToList();
        Assert.Equal(specs.Count, specs.Select(s => s.FrequencyHz).Distinct().Count());
        Assert.Equal(specs.Count, specs.Select(s => s.DurationMs).Distinct().Count());
        Assert.All(specs, s =>
        {
            Assert.True(s.FrequencyHz > 0);
            Assert.True(s.DurationMs > 0);
            Assert.True(s.DurationMs < 80, $"{s.Kind} duration {s.DurationMs}ms must be under 80ms");
            Assert.InRange(s.Pan, -1.0, 1.0);
        });
    }

    [Fact]
    public void AudioCueTable_PansDirectionalCuesLeftAndRight()
    {
        Assert.True(AudioCueTable.Get(AudioCueKind.SeekEarlier).Pan < 0.0);
        Assert.True(AudioCueTable.Get(AudioCueKind.SeekLater).Pan > 0.0);
        Assert.True(AudioCueTable.Get(AudioCueKind.Undo).Pan < 0.0);
        Assert.True(AudioCueTable.Get(AudioCueKind.Redo).Pan > 0.0);

        Assert.Equal(0.0, AudioCueTable.Get(AudioCueKind.Cut).Pan);
        Assert.Equal(0.0, AudioCueTable.Get(AudioCueKind.Boundary).Pan);
        Assert.Equal(0.0, AudioCueTable.Get(AudioCueKind.Add).Pan);
        Assert.Equal(0.0, AudioCueTable.Get(AudioCueKind.Delete).Pan);
        Assert.Equal(0.0, AudioCueTable.Get(AudioCueKind.Error).Pan);
    }

    [Fact]
    public void AudioCueTable_SynthesizeWav_ProducesStereoRiffWithDirectionalPanEnergy()
    {
        var leftSpec = AudioCueTable.Get(AudioCueKind.SeekEarlier);
        var rightSpec = AudioCueTable.Get(AudioCueKind.SeekLater);

        var leftWav = AudioCueTable.SynthesizeWav(leftSpec);
        var rightWav = AudioCueTable.SynthesizeWav(rightSpec);

        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(leftWav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(leftWav, 8, 4));
        Assert.Equal(2, BinaryPrimitives.ReadInt16LittleEndian(leftWav.AsSpan(22, 2))); // stereo

        var (leftL, leftR) = MeasureChannelRms(leftWav);
        var (rightL, rightR) = MeasureChannelRms(rightWav);

        Assert.True(leftL > leftR * 2.0, $"Expected SeekEarlier to pan left, got L={leftL:F2}, R={leftR:F2}");
        Assert.True(rightR > rightL * 2.0, $"Expected SeekLater to pan right, got L={rightL:F2}, R={rightR:F2}");
    }

    [Fact]
    public void SystemAudioCueService_PlaysAllDistinctCuesWithoutOverlap()
    {
        var played = new List<AudioCueKind>();
        int active = 0;
        int maxConcurrent = 0;
        using var done = new ManualResetEventSlim(false);
        int targetCount = 0;

        using var service = new SystemAudioCueService(
            spec =>
            {
                int current = Interlocked.Increment(ref active);
                int snapshot;
                do
                {
                    snapshot = Volatile.Read(ref maxConcurrent);
                } while (current > snapshot && Interlocked.CompareExchange(ref maxConcurrent, current, snapshot) != snapshot);

                Thread.Sleep(5);
                lock (played)
                {
                    played.Add(spec.Kind);
                    if (played.Count >= targetCount)
                        done.Set();
                }

                Interlocked.Decrement(ref active);
            },
            () => DateTime.UtcNow,
            TimeSpan.Zero);

        Action[] triggers =
        {
            service.PlayCutCue,
            service.PlayBoundaryCue,
            service.PlayUndoCue,
            service.PlayRedoCue,
            service.PlaySeekEarlierCue,
            service.PlaySeekLaterCue,
            service.PlayAddCue,
            service.PlayDeleteCue,
            service.PlayErrorCue,
        };

        foreach (var trigger in triggers)
        {
            done.Reset();
            lock (played) targetCount = played.Count + 1;
            trigger();
            Assert.True(done.Wait(2000));
        }

        Assert.Equal(1, maxConcurrent);
        Assert.Equal(9, played.Distinct().Count());
    }

    [Fact]
    public void SystemAudioCueService_DoesNotPlayWhenDisabled()
    {
        int calls = 0;
        using var service = new SystemAudioCueService(
            (Action<AudioCueSpec>)(_ => Interlocked.Increment(ref calls)));
        service.IsEnabled = false;

        service.PlayCutCue();
        service.PlayAddCue();
        service.PlayErrorCue();
        Thread.Sleep(40);

        Assert.Equal(0, Volatile.Read(ref calls));
    }

    private static (double LeftRms, double RightRms) MeasureChannelRms(byte[] wav)
    {
        double sumL = 0, sumR = 0;
        int frames = (wav.Length - 44) / 4;
        for (int i = 0; i < frames; i++)
        {
            short l = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + i * 4, 2));
            short r = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(46 + i * 4, 2));
            sumL += l * (double)l;
            sumR += r * (double)r;
        }
        return (Math.Sqrt(sumL / frames), Math.Sqrt(sumR / frames));
    }

    #endregion

    #region Spoken Project Overview

    [Fact]
    public void FormatProjectOverview_IncludesTracksClipsDurationsGapsMarkersCaptionsLengthAndMasterVolume()
    {
        var project = new Project
        {
            Name = "Podcast Ep 1",
            MasterVolume = 0.85,
            IsMasterMuted = false
        };

        var video = new Track { Name = "Video 1", Type = TrackType.Video, Order = 0 };
        // Add clips out of order to verify ordering by TimelineStart
        video.Clips.Add(new Clip
        {
            Name = "main.mp4",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(12),
            TimelineStart = TimeSpan.FromSeconds(7.5)
        });
        video.Clips.Add(new Clip
        {
            Name = "intro.mp4",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(5),
            TimelineStart = TimeSpan.FromSeconds(1)
        });

        var audio = new Track { Name = "Audio / Music", Type = TrackType.Audio, Order = 1 };
        project.Tracks.Add(audio);
        project.Tracks.Add(video);

        project.Markers.Add(new TimelineMarker(TimeSpan.FromSeconds(3), "Marker 1", "#FFCC00"));
        project.Markers.Add(new TimelineMarker(TimeSpan.FromSeconds(10), "Marker 2", "#FFCC00"));
        project.Captions.Add(new CaptionItem(1, TimeSpan.Zero, TimeSpan.FromSeconds(2), "Hello"));
        project.Captions.Add(new CaptionItem(2, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), "World"));
        project.Captions.Add(new CaptionItem(3, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(6), "Bye"));

        var overview = TimelineAccessibilityNotifier.FormatProjectOverview(project);

        Assert.DoesNotContain("\n", overview);
        Assert.Contains("Podcast Ep 1", overview);
        Assert.Contains("2 tracks", overview);
        Assert.Contains("Video 1:", overview);
        Assert.Contains("Audio / Music: empty.", overview);
        // Verify ordering: leading gap, then intro.mp4 (5.0s), then gap (1.5s), then main.mp4 (12.0s)
        int introIdx = overview.IndexOf("'intro.mp4' 5.0 seconds", StringComparison.Ordinal);
        int midGapIdx = overview.IndexOf("gap 1.5 seconds", StringComparison.Ordinal);
        int mainIdx = overview.IndexOf("'main.mp4' 12.0 seconds", StringComparison.Ordinal);
        Assert.True(introIdx > 0 && midGapIdx > introIdx && mainIdx > midGapIdx,
            $"Unexpected ordering in overview: {overview}");
        Assert.Contains("gap 1.0 seconds", overview);
        Assert.Contains("2 markers", overview);
        Assert.Contains("3 captions", overview);
        Assert.Contains("Total length 19.5 seconds", overview);
        Assert.Contains("Master volume 85 percent", overview);
    }

    [Fact]
    public void FormatProjectOverview_EmptyProject_ReportsZeroCountsAndMuteState()
    {
        var project = new Project
        {
            Name = "Blank",
            MasterVolume = 0.4,
            IsMasterMuted = true
        };

        var overview = TimelineAccessibilityNotifier.FormatProjectOverview(project);

        Assert.Contains("0 tracks", overview);
        Assert.Contains("No markers.", overview);
        Assert.Contains("No captions.", overview);
        Assert.Contains("Total length 0.0 seconds", overview);
        Assert.Contains("Master volume 40 percent, muted", overview);
    }

    #endregion

    #region HelpContent & Wiring

    [Theory]
    [InlineData("Ctrl+Shift+O")]
    [InlineData("Ctrl+Shift+P")]
    [InlineData("Ctrl+Left")]
    [InlineData("Ctrl+Right")]
    [InlineData("Ctrl+Shift+T")]
    public void HelpContent_IncludesEditingByEarShortcuts(string keys)
    {
        Assert.Contains(HelpContent.Shortcuts, s => s.Keys == keys);
    }

    [Fact]
    public void HelpContent_EditingByEarSection_IncludesPositionReadoutShortcut()
    {
        var section = Assert.Single(HelpContent.Sections, s => s.Heading == "Editing by Ear");
        Assert.Contains("Ctrl+Shift+P", section.Body);
    }

    [Fact]
    public void TimelineAccessibilityNotifier_AnnounceCurrentPosition_SpeaksFormattedTimecode()
    {
        string? spoken = null;
        var notifier = new TimelineAccessibilityNotifier();
        notifier.SpokenMessageGenerated += (_, msg) => spoken = msg;

        notifier.AnnounceCurrentPosition(TimeSpan.FromSeconds(12.5), fps: 30.0);

        Assert.Equal("Position 00:00:12;15.", spoken);
    }

    [Fact]
    public void MainWindow_WiresEditingByEarKeysAndAutomationNames()
    {
        var repoRoot = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml"));
        var cs = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml.cs"));

        Assert.Contains("AutomationProperties.Name=\"Jump to Next Speech Segment (Ctrl+Right)\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Jump to Previous Speech Segment (Ctrl+Left)\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Trim Selected Clip Head or Tail to Nearest Silence (Ctrl+Shift+T)\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Speak Project Overview (Ctrl+Shift+O)\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Speak Current Position (Ctrl+Shift+P)\"", xaml);

        Assert.Contains("<controls:TimelineScrubberSlider", xaml);
        Assert.Contains("SuppressValueAccessibilityEvents=\"{Binding IsPlaying}\"", xaml);
        Assert.DoesNotContain("AutomationProperties.LiveSetting", ExtractScrubberElement(xaml));

        Assert.Contains("Vm.JumpToNextSpeechAsync()", cs);
        Assert.Contains("Vm.JumpToPreviousSpeechAsync()", cs);
        Assert.Contains("Vm.TrimToSilenceAsync()", cs);
        Assert.Contains("Vm.AnnounceProjectOverview()", cs);
        Assert.Contains("Vm.AnnounceCurrentPosition()", cs);
        Assert.Contains("Vm.StopProjectOverview()", cs);
        Assert.Contains("Overview stopped.", cs);
    }

    private static string ExtractScrubberElement(string xaml)
    {
        const string startMarker = "<controls:TimelineScrubberSlider";
        const string endMarker = "</controls:TimelineScrubberSlider>";
        int start = xaml.IndexOf(startMarker, StringComparison.Ordinal);
        int end = xaml.IndexOf(endMarker, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "Could not locate TimelineScrubberSlider element in MainWindow.xaml");
        return xaml.Substring(start, end - start + endMarker.Length);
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

    #endregion
}
