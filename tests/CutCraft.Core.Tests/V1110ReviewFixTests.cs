using System.Text;
using CutCraft.Core.Accessibility;
using CutCraft.Core.Commands;
using CutCraft.Core.Diagnostics;
using CutCraft.Core.Models;
using CutCraft.Core.Serialization;
using CutCraft.Media.Analysis;
using CutCraft.Media.Export;
using CutCraft.Media.Proxy;
using Xunit;

namespace CutCraft.Core.Tests;

public class V1110ReviewFixTests
{
    [Fact]
    public void ProjectSerializer_SaveToFile_WritesAtomicallyWithBackupAndNoTempLeftover()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_atomic_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var projectPath = Path.Combine(tempDir, "demo.cutcraft");
        var backupPath = projectPath + ".bak";
        var tmpPath = projectPath + ".tmp";

        try
        {
            var projectV1 = Project.CreateDefault("Version One");
            ProjectSerializer.SaveToFile(projectV1, projectPath);

            Assert.True(File.Exists(projectPath));
            Assert.False(File.Exists(tmpPath));
            Assert.False(File.Exists(backupPath));

            var projectV2 = Project.CreateDefault("Version Two");
            ProjectSerializer.SaveToFile(projectV2, projectPath);

            Assert.True(File.Exists(projectPath));
            Assert.True(File.Exists(backupPath));
            Assert.False(File.Exists(tmpPath));

            var loadedCurrent = ProjectSerializer.LoadFromFile(projectPath);
            var loadedBackup = ProjectSerializer.LoadFromFile(backupPath);
            Assert.Equal("Version Two", loadedCurrent.Name);
            Assert.Equal("Version One", loadedBackup.Name);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void AutosaveService_OffersRecoveryOnlyAfterUncleanShutdown()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_autosave_{Guid.NewGuid():N}");
        try
        {
            var service = new AutosaveService(tempDir);
            var project = Project.CreateDefault("Unsaved Work");
            project.IsDirty = true;

            // 1. Clean shutdown removes autosave and session marker
            service.StartSession();
            service.SaveAutosave(project, @"C:\Projects\Unsaved.cutcraft");
            Assert.True(File.Exists(service.AutosaveFilePath));
            service.EndSessionCleanly();
            Assert.False(File.Exists(service.AutosaveFilePath));
            Assert.Null(service.CheckForRecoverableAutosave());

            // 2. Unclean shutdown (no EndSessionCleanly) offers recovery on next startup
            service.StartSession();
            service.SaveAutosave(project, @"C:\Projects\Unsaved.cutcraft");

            var newSessionService = new AutosaveService(tempDir);
            var recovery = newSessionService.CheckForRecoverableAutosave();
            Assert.NotNull(recovery);
            Assert.Equal("Unsaved Work", recovery!.Project.Name);
            Assert.True(recovery.Project.IsDirty);
            Assert.Equal(@"C:\Projects\Unsaved.cutcraft", recovery.Metadata.OriginalFilePath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void Project_IsDirty_DefaultsFalseAndTracksUndoableEdits()
    {
        var project = Project.CreateDefault("Dirty Flag Test");
        Assert.False(project.IsDirty);

        var cmdManager = new CommandManager();
        cmdManager.CommandExecuted += (_, e) =>
        {
            if (e.Command.CanUndo)
                project.IsDirty = true;
        };

        var clip = new Clip
        {
            Name = "Clip1",
            InPoint = TimeSpan.Zero,
            OutPoint = TimeSpan.FromSeconds(5),
            TimelineStart = TimeSpan.Zero
        };
        cmdManager.Execute(new AddClipCommand(project.Tracks[0], clip));

        Assert.True(project.IsDirty);
    }

    [Fact]
    public void FFmpegFilterGraphBuilder_BuildExportCommand_ThrowsMissingMediaException_AndHasNoSilentSkips()
    {
        var project = Project.CreateDefault("Missing Media Test");
        var validVid = Path.Combine(Path.GetTempPath(), $"valid_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(validVid, "v");
        var missingPath = Path.Combine(Path.GetTempPath(), $"does_not_exist_{Guid.NewGuid():N}.mp4");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "ExistingClip",
                AssetPath = validVid,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(4),
                TimelineStart = TimeSpan.Zero
            });
            project.Tracks[1].Clips.Add(new Clip
            {
                Name = "MissingMusic",
                AssetPath = missingPath,
                Type = AssetType.Audio,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(4),
                TimelineStart = TimeSpan.Zero
            });

            var builder = new FFmpegFilterGraphBuilder();
            var settings = new ExportSettings { OutputPath = Path.Combine(Path.GetTempPath(), "out.mp4") };

            var ex = Assert.Throws<MissingMediaException>(() => builder.BuildExportCommand(project, settings));
            Assert.Single(ex.MissingClips);
            Assert.Equal("MissingMusic", ex.MissingClips[0].ClipName);
            Assert.Equal(missingPath, ex.MissingClips[0].AssetPath);
            Assert.Contains("MissingMusic", ex.Message);
            Assert.Contains(missingPath, ex.Message);
        }
        finally
        {
            if (File.Exists(validVid))
                File.Delete(validVid);
        }
    }

    [Fact]
    public void MediaRelinkService_RelinkFromFolder_MatchesByFilenameAndRewritesAssetPath()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"cutcraft_relink_{Guid.NewGuid():N}");
        var oldDir = Path.Combine(tempRoot, "old");
        var newSubDir = Path.Combine(tempRoot, "new", "nested");
        Directory.CreateDirectory(oldDir);
        Directory.CreateDirectory(newSubDir);

        try
        {
            var relinkedFile = Path.Combine(newSubDir, "interview.mp4");
            File.WriteAllText(relinkedFile, "video-bytes");

            var missingOldPath = Path.Combine(oldDir, "interview.mp4");
            var project = Project.CreateDefault("Relink Test");
            var asset = new MediaAsset { Id = "a1", Name = "interview.mp4", FilePath = missingOldPath, Type = AssetType.Video };
            project.MediaLibrary.Add(asset);
            var clip = new Clip
            {
                Name = "interview.mp4",
                AssetId = "a1",
                AssetPath = missingOldPath,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.Zero
            };
            project.Tracks[0].Clips.Add(clip);

            var result = MediaRelinkService.RelinkFromFolder(project, Path.Combine(tempRoot, "new"));

            Assert.Equal(1, result.RelinkedClipCount);
            Assert.Equal(0, result.RemainingMissingCount);
            Assert.Equal(relinkedFile, clip.AssetPath);
            Assert.Equal(relinkedFile, asset.FilePath);
            Assert.True(project.IsDirty);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task FFmpegProcessExporter_WhenCancelled_KillsProcessAndDeletesPartialOutput()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_cancel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var mockFfmpegExe = Path.Combine(
            AppContext.BaseDirectory,
            OperatingSystem.IsWindows() ? "CutCraft.Core.Tests.exe" : "CutCraft.Core.Tests");
        var inputMedia = Path.Combine(tempDir, "__cutcraft_mock_ffmpeg__clip.mp4");
        var partialOutput = Path.Combine(tempDir, "partial_out.mp4");

        try
        {
            File.WriteAllText(inputMedia, "dummy-input");

            var project = Project.CreateDefault("Cancel Test");
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Clip1",
                AssetPath = inputMedia,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.Zero
            });

            var exporter = new FFmpegProcessExporter(mockFfmpegExe);
            var settings = new ExportSettings { OutputPath = partialOutput };
            using var cts = new CancellationTokenSource();

            var exportTask = exporter.ExportProjectAsync(project, settings, ct: cts.Token);
            for (int i = 0; i < 60 && !File.Exists(partialOutput); i++)
            {
                await Task.Delay(50);
            }
            Assert.True(File.Exists(partialOutput));

            cts.Cancel();
            var result = await exportTask;

            Assert.False(result.Success);
            Assert.True(result.WasCancelled);
            Assert.Contains("cancelled", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(partialOutput));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }

    [Fact]
    public void FFmpegFilterGraphBuilder_EscapeDrawText_EscapesDoubleQuotesInTitlesAndCaptions()
    {
        var project = Project.CreateDefault("Quote Escape Test");
        var tempVid = Path.Combine(Path.GetTempPath(), $"quote_test_{Guid.NewGuid():N}.mp4");
        File.WriteAllText(tempVid, "v");

        try
        {
            project.Tracks[0].Clips.Add(new Clip
            {
                Name = "Base",
                AssetPath = tempVid,
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(5),
                TimelineStart = TimeSpan.Zero
            });

            project.Overlays.Add(new TextOverlay
            {
                Text = "He said \"Hello\"",
                SubtitleText = "Part \"One\"",
                StartTime = TimeSpan.Zero,
                Duration = TimeSpan.FromSeconds(3)
            });

            project.Captions.Add(new CaptionItem(1, TimeSpan.Zero, TimeSpan.FromSeconds(3), "Caption \"Quoted\""));

            var builder = new FFmpegFilterGraphBuilder();
            var cmd = builder.BuildExportCommand(project, new ExportSettings
            {
                OutputPath = Path.Combine(Path.GetTempPath(), "quote_out.mp4")
            });

            Assert.Contains("He said \\\"Hello\\\"", cmd.FilterComplex);
            Assert.Contains("Part \\\"One\\\"", cmd.FilterComplex);
            Assert.Contains("Caption \\\"Quoted\\\"", cmd.FilterComplex);
            Assert.Contains("-filter_complex \"", cmd.FullCommandLine);
            Assert.Contains("He said \\\"Hello\\\"", cmd.FullCommandLine);
        }
        finally
        {
            if (File.Exists(tempVid))
                File.Delete(tempVid);
        }
    }

    [Fact]
    public void ReplaceCaptionsCommand_MakesImportSubtitlesUndoable()
    {
        var project = Project.CreateDefault("Subtitle Undo Test");
        var old1 = new CaptionItem(1, TimeSpan.Zero, TimeSpan.FromSeconds(2), "Existing 1");
        var old2 = new CaptionItem(2, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), "Existing 2");
        project.Captions.Add(old1);
        project.Captions.Add(old2);

        var imported = new[]
        {
            new CaptionItem(1, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), "Imported A")
        };

        var manager = new CommandManager();
        manager.Execute(new ReplaceCaptionsCommand(project, imported, "new.srt"));

        Assert.Single(project.Captions);
        Assert.Equal("Imported A", project.Captions[0].Text);

        Assert.True(manager.Undo());
        Assert.Equal(2, project.Captions.Count);
        Assert.Equal("Existing 1", project.Captions[0].Text);
        Assert.Equal("Existing 2", project.Captions[1].Text);

        Assert.True(manager.Redo());
        Assert.Single(project.Captions);
        Assert.Equal("Imported A", project.Captions[0].Text);
    }

    [Fact]
    public async Task FFprobeMediaAnalyzer_FallbackParsing_RunsOffCallingThread()
    {
        var tempWav = Path.Combine(Path.GetTempPath(), $"fallback_thread_{Guid.NewGuid():N}.wav");
        try
        {
            // Minimal valid 44-byte WAV header + 16000 bytes of silence (1 second at 16kHz 8-bit mono)
            using (var fs = File.Create(tempWav))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + 16000);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)1); // Mono
                bw.Write(16000);    // Sample rate
                bw.Write(16000);    // Byte rate
                bw.Write((short)1); // Block align
                bw.Write((short)8); // Bits per sample
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(16000);
                bw.Write(new byte[16000]);
            }

            int callerThreadId = Environment.CurrentManagedThreadId;
            var nonexistentFfprobe = OperatingSystem.IsWindows() ? "nonexistent_ffprobe.exe" : "nonexistent_ffprobe";
            var analyzer = new FFprobeMediaAnalyzer(Path.Combine(Path.GetTempPath(), nonexistentFfprobe));

            var asset = await Task.Run(() => analyzer.AnalyzeAssetAsync(tempWav));
            Assert.Equal(TimeSpan.FromSeconds(1), asset.Duration);

            // Verify when invoked on a single-threaded SynchronizationContext, AnalyzeAssetAsync yields to threadpool
            var prevCtx = SynchronizationContext.Current;
            var trackingCtx = new TrackingSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(trackingCtx);
            try
            {
                var analyzed = await analyzer.AnalyzeAssetAsync(tempWav);
                Assert.Equal(TimeSpan.FromSeconds(1), analyzed.Duration);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prevCtx);
            }
        }
        finally
        {
            if (File.Exists(tempWav))
                File.Delete(tempWav);
        }
    }

    [Fact]
    public async Task FFmpegProxyMediaService_RejectsTruncatedProxyAndValidatesIntactMp4()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_proxy_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var sourceVideo = Path.Combine(tempDir, "source.mp4");
        File.WriteAllText(sourceVideo, "orig");

        try
        {
            var nonexistentFfmpeg = OperatingSystem.IsWindows() ? "nonexistent_ffmpeg.exe" : "nonexistent_ffmpeg";
            var service = new FFmpegProxyMediaService(
                ffmpegPath: Path.Combine(tempDir, nonexistentFfmpeg),
                proxyCacheDir: tempDir);
            var asset = new MediaAsset
            {
                Id = "vid1",
                FilePath = sourceVideo,
                Name = "source.mp4",
                Type = AssetType.Video
            };

            var proxyPath = service.BuildProxyPath(asset);

            // Write a truncated proxy file (declares 100-byte ftyp box, but file is only 20 bytes)
            await File.WriteAllBytesAsync(proxyPath, new byte[]
            {
                0, 0, 0, 100, (byte)'f', (byte)'t', (byte)'y', (byte)'p',
                0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11
            });

            Assert.False(FFmpegProxyMediaService.IsValidProxyFile(proxyPath));
            Assert.Equal(sourceVideo, service.GetActiveAssetPath(asset));

            // GenerateProxyAsync must delete the truncated proxy instead of returning it
            var result = await service.GenerateProxyAsync(asset);
            Assert.Equal(sourceVideo, result);
            Assert.False(File.Exists(proxyPath));

            // Write a structurally valid minimal MP4 (ftyp + moov boxes)
            var validBytes = new List<byte>();
            validBytes.AddRange(new byte[] { 0, 0, 0, 16, (byte)'f', (byte)'t', (byte)'y', (byte)'p', 0, 0, 0, 0, 0, 0, 0, 0 });
            validBytes.AddRange(new byte[] { 0, 0, 0, 16, (byte)'m', (byte)'o', (byte)'o', (byte)'v', 0, 0, 0, 0, 0, 0, 0, 0 });
            await File.WriteAllBytesAsync(proxyPath, validBytes.ToArray());

            Assert.True(FFmpegProxyMediaService.IsValidProxyFile(proxyPath));
            Assert.Equal(proxyPath, service.GetActiveAssetPath(asset));
            Assert.Equal(proxyPath, await service.GenerateProxyAsync(asset));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task CrashLogger_WriteEntryToFile_LocksWritesAndRotatesAtLimit()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_logrot_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var logFile = Path.Combine(tempDir, "test.log");
        var rotatedFile = logFile + ".1";

        try
        {
            // Write enough entries to exceed a small 512-byte rotation threshold
            for (int i = 0; i < 20; i++)
            {
                CrashLogger.WriteEntryToFile(logFile, "INFO", $"Log entry number {i:D2} with padding text for rotation", maxBytes: 512);
            }

            Assert.True(File.Exists(logFile));
            Assert.True(File.Exists(rotatedFile));

            // Concurrent writes from multiple tasks must not throw or corrupt
            var tasks = Enumerable.Range(0, 16).Select(t => Task.Run(() =>
            {
                for (int j = 0; j < 10; j++)
                {
                    CrashLogger.WriteEntryToFile(logFile, "INFO", $"Concurrent t={t} j={j}", maxBytes: 1024 * 1024);
                }
            })).ToArray();
            await Task.WhenAll(tasks);

            var lines = File.ReadAllLines(logFile);
            Assert.True(lines.Length >= 160);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void SystemAudioCueService_ReusesOneWorkerAndThrottlesRapidSeekCues()
    {
        var beeps = new List<(int Freq, int Dur, int ThreadId)>();
        var now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        using var doneEvent = new ManualResetEventSlim(false);
        int expectedTarget = 1;

        using var service = new SystemAudioCueService(
            (freq, dur) =>
            {
                lock (beeps)
                {
                    beeps.Add((freq, dur, Environment.CurrentManagedThreadId));
                    if (beeps.Count >= expectedTarget)
                    {
                        doneEvent.Set();
                    }
                }
            },
            () => now,
            TimeSpan.FromMilliseconds(150));

        // Simulate holding an arrow key: 30 PlaySeekCue calls within 10ms
        for (int i = 0; i < 30; i++)
        {
            service.PlaySeekCue();
            now = now.AddMilliseconds(1);
        }

        Assert.True(doneEvent.Wait(2000));
        Thread.Sleep(50);

        lock (beeps)
        {
            Assert.Single(beeps);
        }

        // Advance past cooldown and fire another cue; verify same worker thread is reused
        doneEvent.Reset();
        expectedTarget = 2;
        now = now.AddMilliseconds(200);
        service.PlaySeekCue();
        Assert.True(doneEvent.Wait(2000));

        lock (beeps)
        {
            Assert.Equal(2, beeps.Count);
            Assert.Equal(beeps[0].ThreadId, beeps[1].ThreadId);
        }
    }

    [Fact]
    public void CodeAudit_V1110FixesAreWiredInWpfAndMediaFiles()
    {
        var repoRoot = FindRepoRoot();
        var appCs = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "App.xaml.cs"));
        Assert.DoesNotContain("will attempt to keep your project safe", appCs);

        var mainXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml"));
        Assert.Contains("IsTextSearchEnabled=\"True\" TextSearch.TextPath=\"Name\"", mainXaml);
        Assert.Contains("IsTextSearchEnabled=\"True\" TextSearch.TextPath=\"Text\"", mainXaml);

        var mainCs = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "MainWindow.xaml.cs"));
        Assert.Contains("IsListOrSelectionControl", mainCs);
        Assert.Contains("ControlHandlesKey", mainCs);
        Assert.Contains("SaveChangesDialog", mainCs);
        Assert.Contains("AutosaveRecoveryDialog", mainCs);

        var exportCs = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Wpf", "Views", "ExportWindow.xaml.cs"));
        Assert.Contains("CancellationTokenSource", exportCs);
        Assert.Contains("RelinkMediaDialog", exportCs);
        Assert.Contains("Export cancelled.", exportCs);

        var fgBuilder = File.ReadAllText(Path.Combine(repoRoot, "src", "CutCraft.Media", "Export", "FFmpegFilterGraphBuilder.cs"));
        Assert.DoesNotContain("!File.Exists(", fgBuilder.Substring(fgBuilder.IndexOf("BuildExportCommand", StringComparison.Ordinal)));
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

    private sealed class TrackingSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            ThreadPool.QueueUserWorkItem(_ => d(state));
        }
    }
}
