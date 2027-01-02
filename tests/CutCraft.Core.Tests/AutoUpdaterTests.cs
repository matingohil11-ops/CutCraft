using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CutCraft.Core.Updates;
using Xunit;

namespace CutCraft.Core.Tests;

public class AutoUpdaterTests
{
    [Fact]
    public void UpdateManager_CurrentVersion_IsOnePointTwoPointOne()
    {
        Assert.Equal("1.2.1", UpdateManager.CurrentVersionString);
        Assert.Equal(new Version(1, 2, 1), UpdateManager.CurrentVersion);
    }

    [Fact]
    public void UpdateManager_DefaultRemoteManifestUrl_PointsToCutCraftReleases()
    {
        var updater = new UpdateManager();
        Assert.Equal(
            "https://raw.githubusercontent.com/matingohil11-ops/CutCraft-Releases/main/update-manifest.json",
            updater.RemoteManifestUrl);
    }

    [Theory]
    [InlineData("1.2", "1.1.1", true)]
    [InlineData("2.0.0", "1.1.1", true)]
    [InlineData("1.1.2", "1.1.1", true)]
    [InlineData("1.1.1", "1.1.1", false)]
    [InlineData("1.1.0", "1.1.1", false)]
    [InlineData("0.1.0", "1.1.1", false)]
    [InlineData("0.0", "1.1.1", false)]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("v1.2.0", "1.1.1", true)]
    [InlineData("v1.1.1", "1.1.1", false)]
    [InlineData("1.2.0-beta", "1.1.1", true)]
    public void IsVersionGreater_CorrectlyEvaluatesVersions(string candidate, string current, bool expected)
    {
        var result = UpdateManager.IsVersionGreater(candidate, current);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WithLocalManifest_DetectsCurrentVersion()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            var manifest = new UpdateInfo
            {
                Version = UpdateManager.CurrentVersionString,
                Name = $"CutCraft v{UpdateManager.CurrentVersionString}",
                ReleaseNotes = $"Release v{UpdateManager.CurrentVersionString}",
                DownloadUrl = $"https://github.com/matingohil11-ops/CutCraft/releases/download/v{UpdateManager.CurrentVersionString}/CutCraft-v{UpdateManager.CurrentVersionString}-win-x64.zip"
            };

            await File.WriteAllTextAsync(tempFile, JsonSerializer.Serialize(manifest));

            var updater = new UpdateManager();
            var checkResult = await updater.CheckForUpdatesAsync(tempFile);

            Assert.NotNull(checkResult);
            Assert.True(checkResult.IsSuccess);
            Assert.False(checkResult.HasUpdate);
            Assert.Equal(UpdateManager.CurrentVersionString, checkResult.CurrentVersion);
            Assert.Contains("up to date", checkResult.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("latest version", checkResult.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WithNewerManifest_ReportsUpdateAvailable()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            var manifest = new UpdateInfo
            {
                Version = "2.0.0",
                Name = "CutCraft v2.0.0 Preview",
                ReleaseNotes = "New features in v2.0",
                DownloadUrl = "https://github.com/matingohil11-ops/CutCraft/releases/download/v2.0.0/CutCraft-v2.0.0.zip"
            };

            await File.WriteAllTextAsync(tempFile, JsonSerializer.Serialize(manifest));

            var updater = new UpdateManager();
            var checkResult = await updater.CheckForUpdatesAsync(tempFile);

            Assert.NotNull(checkResult);
            Assert.True(checkResult.IsSuccess);
            Assert.True(checkResult.HasUpdate);
            Assert.Equal("2.0.0", checkResult.LatestVersion);
            Assert.Contains("Update available", checkResult.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WithProjectManifest_MatchesCurrentVersion()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? manifestPath = null;
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "update-manifest.json");
            if (File.Exists(candidate))
            {
                manifestPath = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(manifestPath);
        var updater = new UpdateManager();
        var checkResult = await updater.CheckForUpdatesAsync(manifestPath);

        Assert.NotNull(checkResult);
        Assert.True(checkResult.IsSuccess);
        Assert.False(checkResult.HasUpdate);
        Assert.False(string.IsNullOrWhiteSpace(checkResult.LatestVersion));
        Assert.False(UpdateManager.IsVersionGreater(checkResult.LatestVersion, UpdateManager.CurrentVersionString));
        Assert.Equal(UpdateManager.CurrentVersionString, checkResult.CurrentVersion);
        Assert.Contains("up to date", checkResult.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenOfflineWithDefaultFallback_StillReportsNetworkError()
    {
        var updater = new UpdateManager
        {
            RemoteManifestUrl = "https://127.0.0.1:59999/nonexistent-update-manifest.json"
        };

        var checkResult = await updater.CheckForUpdatesAsync();

        Assert.NotNull(checkResult);
        Assert.False(checkResult.IsSuccess);
        Assert.True(checkResult.IsNetworkError);
        Assert.False(checkResult.HasUpdate);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenOffline_ProperlyReportsNetworkConnectionError()
    {
        var updater = new UpdateManager
        {
            RemoteManifestUrl = "https://127.0.0.1:59999/nonexistent-update-manifest.json",
            LocalFallbackManifestPath = "nonexistent-fallback.json"
        };

        var checkResult = await updater.CheckForUpdatesAsync();

        Assert.NotNull(checkResult);
        Assert.False(checkResult.IsSuccess);
        Assert.True(checkResult.IsNetworkError);
        Assert.False(checkResult.HasUpdate);
        Assert.Contains("internet connection", checkResult.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UserSettings_DefaultValues_AndPersistence()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            // Default settings should have AutoCheckUpdatesOnStartup = true
            var settings = new UserSettings();
            Assert.True(settings.AutoCheckUpdatesOnStartup);
            Assert.Null(settings.SkippedVersion);

            // Toggle to disabled and save
            settings.AutoCheckUpdatesOnStartup = false;
            settings.Save(tempFile);

            // Reload and verify persisted value
            var loaded = UserSettings.Load(tempFile);
            Assert.False(loaded.AutoCheckUpdatesOnStartup);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void UserSettings_SkipThisVersion_StoresSkippedVersion()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            var settings = new UserSettings
            {
                SkippedVersion = "1.2.0"
            };
            settings.Save(tempFile);

            var loaded = UserSettings.Load(tempFile);
            Assert.Equal("1.2.0", loaded.SkippedVersion);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Theory]
    [InlineData(-5.0, 1.0)]
    [InlineData(0.0, 1.0)]
    [InlineData(0.5, 1.0)]
    [InlineData(1.0, 1.0)]
    [InlineData(2.0, 2.0)]
    [InlineData(6.5, 6.5)]
    [InlineData(10.0, 10.0)]
    [InlineData(15.0, 10.0)]
    [InlineData(double.NegativeInfinity, 1.0)]
    [InlineData(double.PositiveInfinity, 10.0)]
    [InlineData(double.NaN, 2.0)]
    public void UserSettings_PreviewAroundCutSeconds_ClampsToOneToTen(double input, double expected)
    {
        var settings = new UserSettings { PreviewAroundCutSeconds = input };
        Assert.Equal(expected, settings.PreviewAroundCutSeconds);
        Assert.Equal(expected, UserSettings.ClampPreviewAroundCutSeconds(input));
    }

    [Fact]
    public void UserSettings_PreviewAroundCutSeconds_DefaultsToTwo_Persists_AndClampsOnLoad()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            var settings = new UserSettings();
            Assert.Equal(2.0, settings.PreviewAroundCutSeconds);

            settings.PreviewAroundCutSeconds = 5;
            settings.Save(tempFile);

            var loaded = UserSettings.Load(tempFile);
            Assert.Equal(5.0, loaded.PreviewAroundCutSeconds);

            File.WriteAllText(tempFile, """{"PreviewAroundCutSeconds": 25}""");
            Assert.Equal(10.0, UserSettings.Load(tempFile).PreviewAroundCutSeconds);

            File.WriteAllText(tempFile, """{"PreviewAroundCutSeconds": 0.2}""");
            Assert.Equal(1.0, UserSettings.Load(tempFile).PreviewAroundCutSeconds);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task DownloadUpdateAsync_ValidatesVersionBeforeDownload()
    {
        var updater = new UpdateManager();
        var update = new UpdateInfo
        {
            Version = UpdateManager.CurrentVersionString, // Same as current version
            DownloadUrl = "https://example.com/CutCraft.zip"
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await updater.DownloadUpdateAsync(update, Path.GetTempPath());
        });

        Assert.Contains("not newer", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadUpdateAsync_RejectsInsecureHttpUrl()
    {
        var updater = new UpdateManager();
        var update = new UpdateInfo
        {
            Version = "2.0.0",
            DownloadUrl = "http://example.com/CutCraft-Update.zip" // Insecure HTTP
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await updater.DownloadUpdateAsync(update, Path.GetTempPath());
        });

        Assert.Contains("HTTPS", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadUpdateAsync_VerifiesSha256Checksum_AndPreventsTamperedFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var sourceFile = Path.Combine(tempDir, "source.zip");
        Directory.CreateDirectory(tempDir);

        try
        {
            await File.WriteAllBytesAsync(sourceFile, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

            var destinationDir = Path.Combine(tempDir, "downloads");
            var updater = new UpdateManager();
            var update = new UpdateInfo
            {
                Version = "2.0.0",
                DownloadUrl = sourceFile,
                Sha256Checksum = "0000000000000000000000000000000000000000000000000000000000000000" // Wrong checksum
            };

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await updater.DownloadUpdateAsync(update, destinationDir);
            });

            Assert.Contains("checksum mismatch", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public async Task DownloadUpdateAsync_WithValidChecksum_SucceedsAndReportsProgress()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var sourceFile = Path.Combine(tempDir, "CutCraft-v1.2.0-win-x64.zip");
        Directory.CreateDirectory(tempDir);

        try
        {
            var content = new byte[] { 10, 20, 30, 40, 50, 60, 70, 80 };
            await File.WriteAllBytesAsync(sourceFile, content);
            var expectedChecksum = UpdateManager.ComputeSha256(sourceFile);

            var destinationDir = Path.Combine(tempDir, "downloads");
            var updater = new UpdateManager();
            var update = new UpdateInfo
            {
                Version = "2.0.0",
                DownloadUrl = sourceFile,
                FileSizeBytes = content.Length,
                Sha256Checksum = expectedChecksum
            };

            double lastReportedProgress = 0.0;
            var progress = new SynchronousProgress<double>(p => lastReportedProgress = p);

            var targetFile = await updater.DownloadUpdateAsync(update, destinationDir, progress);

            Assert.True(File.Exists(targetFile));
            Assert.Equal(expectedChecksum, UpdateManager.ComputeSha256(targetFile));
            Assert.Equal(1.0, lastReportedProgress);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public async Task DownloadUpdateAsync_PreventsRepeatedDownload_WhenPackageAlreadyCached()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var sourceFile = Path.Combine(tempDir, "CutCraft-v1.2.0-win-x64.zip");
        Directory.CreateDirectory(tempDir);

        try
        {
            var content = new byte[] { 11, 22, 33, 44, 55, 66 };
            await File.WriteAllBytesAsync(sourceFile, content);
            var expectedChecksum = UpdateManager.ComputeSha256(sourceFile);

            var destinationDir = Path.Combine(tempDir, "downloads");
            var updater = new UpdateManager();
            var update = new UpdateInfo
            {
                Version = "2.0.0",
                DownloadUrl = sourceFile,
                FileSizeBytes = content.Length,
                Sha256Checksum = expectedChecksum
            };

            // First download
            var firstPath = await updater.DownloadUpdateAsync(update, destinationDir);
            var firstWriteTime = File.GetLastWriteTimeUtc(firstPath);

            // Wait brief moment
            await Task.Delay(50);

            // Second download to same folder - should reuse existing valid cached file
            var secondPath = await updater.DownloadUpdateAsync(update, destinationDir);
            var secondWriteTime = File.GetLastWriteTimeUtc(secondPath);

            Assert.Equal(firstPath, secondPath);
            Assert.Equal(firstWriteTime, secondWriteTime);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public async Task CheckForUpdatesAsync_DistinguishesHttpAndJsonErrorsFromNetworkErrors()
    {
        using var notFoundClient = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound)));
        var updater404 = new UpdateManager(notFoundClient)
        {
            RemoteManifestUrl = "https://example.com/update-manifest.json"
        };

        var notFoundResult = await updater404.CheckForUpdatesAsync();
        Assert.False(notFoundResult.IsSuccess);
        Assert.False(notFoundResult.IsNetworkError);
        Assert.Contains("404", notFoundResult.Message, StringComparison.OrdinalIgnoreCase);

        using var badJsonClient = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{ not valid json", Encoding.UTF8, "application/json")
            }));
        var updaterBadJson = new UpdateManager(badJsonClient)
        {
            RemoteManifestUrl = "https://example.com/update-manifest.json"
        };

        var badJsonResult = await updaterBadJson.CheckForUpdatesAsync();
        Assert.False(badJsonResult.IsSuccess);
        Assert.False(badJsonResult.IsNetworkError);
        Assert.Contains("parse", badJsonResult.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildUpdaterScript_WhenCopyFails_ShowsErrorNeverUpdateCompleteAndRestoresBackup()
    {
        // Windows-only: exercises updater.bat via cmd.exe and CutCraft.exe fixtures.
        if (!OperatingSystem.IsWindows())
            return;

        var root = Path.Combine(Path.GetTempPath(), $"cutcraft_upd_fail_{Guid.NewGuid():N}");
        var appDir = Path.Combine(root, "app");
        var subDir = Path.Combine(appDir, "sub");
        var backupDir = Path.Combine(root, "backup");
        var stageNewDir = Path.Combine(root, "newpkg");
        var zipPath = Path.Combine(root, "update.zip");
        var scriptPath = Path.Combine(root, "updater.bat");

        Directory.CreateDirectory(subDir);
        Directory.CreateDirectory(Path.Combine(stageNewDir, "sub"));

        try
        {
            var oldExe = Path.Combine(appDir, "CutCraft.exe");
            var oldSub = Path.Combine(subDir, "lib.dll");
            var lockedFile = Path.Combine(appDir, "zz_locked.dat");
            File.WriteAllText(oldExe, "old-v1.1.6");
            File.WriteAllText(oldSub, "old-lib");
            File.WriteAllText(lockedFile, "old-locked");

            File.WriteAllText(Path.Combine(stageNewDir, "CutCraft.exe"), "new-v1.2.0");
            File.WriteAllText(Path.Combine(stageNewDir, "sub", "lib.dll"), "new-lib");
            File.WriteAllText(Path.Combine(stageNewDir, "zz_locked.dat"), "new-locked");
            ZipFile.CreateFromDirectory(stageNewDir, zipPath);

            var script = UpdateManager.BuildUpdaterScript(zipPath, appDir, 999999, restartApp: false, backupDir: backupDir);
            File.WriteAllText(scriptPath, script);

            // Open with FileShare.Read (simulates a locked executable/DLL: readable for backup, fails on overwrite)
            using var lockStream = new FileStream(lockedFile, FileMode.Open, FileAccess.Read, FileShare.Read);

            var (exitCode, output) = RunUpdaterScript(scriptPath);

            Assert.NotEqual(0, exitCode);
            Assert.Contains("[ERROR]", output);
            Assert.DoesNotContain("update complete", output, StringComparison.OrdinalIgnoreCase);

            // Verify old files were restored into appDir
            Assert.Equal("old-v1.1.6", File.ReadAllText(oldExe));
            Assert.Equal("old-lib", File.ReadAllText(oldSub));

            // Verify backup of old version is kept intact
            Assert.True(Directory.Exists(backupDir));
            Assert.Equal("old-v1.1.6", File.ReadAllText(Path.Combine(backupDir, "CutCraft.exe")));
            Assert.Equal("old-lib", File.ReadAllText(Path.Combine(backupDir, "sub", "lib.dll")));
            Assert.Equal("old-locked", File.ReadAllText(Path.Combine(backupDir, "zz_locked.dat")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void BuildUpdaterScript_WhenUpdateSucceeds_AppliesNewFilesAndKeepsBackup()
    {
        // Windows-only: exercises updater.bat via cmd.exe and CutCraft.exe fixtures.
        if (!OperatingSystem.IsWindows())
            return;

        var root = Path.Combine(Path.GetTempPath(), $"cutcraft_upd_ok_{Guid.NewGuid():N}");
        var appDir = Path.Combine(root, "app");
        var backupDir = Path.Combine(root, "backup");
        var stageNewDir = Path.Combine(root, "newpkg");
        var zipPath = Path.Combine(root, "update.zip");
        var scriptPath = Path.Combine(root, "updater.bat");

        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(stageNewDir);

        try
        {
            var appExe = Path.Combine(appDir, "CutCraft.exe");
            File.WriteAllText(appExe, "old-v1.1.6");
            File.WriteAllText(Path.Combine(stageNewDir, "CutCraft.exe"), "new-v1.2.0");
            ZipFile.CreateFromDirectory(stageNewDir, zipPath);

            var script = UpdateManager.BuildUpdaterScript(zipPath, appDir, 999999, restartApp: false, backupDir: backupDir);
            File.WriteAllText(scriptPath, script);

            var (exitCode, output) = RunUpdaterScript(scriptPath);

            Assert.Equal(0, exitCode);
            Assert.Contains("CutCraft update complete!", output);
            Assert.Equal("new-v1.2.0", File.ReadAllText(appExe));
            Assert.True(Directory.Exists(backupDir));
            Assert.Equal("old-v1.1.6", File.ReadAllText(Path.Combine(backupDir, "CutCraft.exe")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void BuildUpdaterScript_WhenPackageMissing_ReportsErrorAndNeverUpdateComplete()
    {
        // Windows-only: exercises updater.bat via cmd.exe.
        if (!OperatingSystem.IsWindows())
            return;

        var root = Path.Combine(Path.GetTempPath(), $"cutcraft_upd_missing_{Guid.NewGuid():N}");
        var appDir = Path.Combine(root, "app");
        var backupDir = Path.Combine(root, "backup");
        var missingZip = Path.Combine(root, "missing.zip");
        var scriptPath = Path.Combine(root, "updater.bat");

        Directory.CreateDirectory(appDir);

        try
        {
            var script = UpdateManager.BuildUpdaterScript(missingZip, appDir, 999999, restartApp: false, backupDir: backupDir);
            File.WriteAllText(scriptPath, script);

            var (exitCode, output) = RunUpdaterScript(scriptPath);

            Assert.NotEqual(0, exitCode);
            Assert.Contains("[ERROR]", output);
            Assert.DoesNotContain("update complete", output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    private static (int ExitCode, string Output) RunUpdaterScript(string scriptPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{scriptPath}\"\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(scriptPath) ?? Path.GetTempPath()
        };
        psi.Environment["CUTCRAFT_UPDATER_NOPAUSE"] = "1";

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start cmd.exe");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000))
        {
            try { process.Kill(true); } catch { }
            throw new TimeoutException("Updater script timed out.");
        }

        var output = stdoutTask.GetAwaiter().GetResult() + Environment.NewLine + stderrTask.GetAwaiter().GetResult();
        return (process.ExitCode, output);
    }

    [Fact]
    public void UpdateManager_DefaultTimeouts_SeparateManifestFromDownloadAndUseInfiniteHttpClient()
    {
        var updater = new UpdateManager();

        Assert.Equal(Timeout.InfiniteTimeSpan, updater.HttpClientTimeout);
        Assert.Equal(TimeSpan.FromSeconds(15), updater.ManifestCheckTimeout);
        Assert.True(updater.DownloadHeadersTimeout >= TimeSpan.FromSeconds(60));
        Assert.True(updater.DownloadStallTimeout >= TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenManifestExceedsManifestCheckTimeout_ReportsNetworkError()
    {
        using var slowClient = new HttpClient(new AsyncStubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
        }));

        var updater = new UpdateManager(slowClient)
        {
            RemoteManifestUrl = "https://example.com/update-manifest.json",
            ManifestCheckTimeout = TimeSpan.FromMilliseconds(50)
        };

        var result = await updater.CheckForUpdatesAsync();

        Assert.False(result.IsSuccess);
        Assert.True(result.IsNetworkError);
        Assert.False(result.HasUpdate);
        Assert.Contains("timed out", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadUpdateAsync_SucceedsWhenTotalDurationExceedsManifestTimeout()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_dl_slow_{Guid.NewGuid():N}");
        var destinationDir = Path.Combine(tempDir, "updates");
        Directory.CreateDirectory(tempDir);

        try
        {
            var payload = new byte[4096];
            for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(i % 251);
            var expectedSha = Convert.ToHexString(SHA256.HashData(payload));

            using var client = new HttpClient(new AsyncStubHttpMessageHandler((_, _) =>
            {
                var stream = new ChunkedTestStream(payload, chunkSize: 1024, delayPerChunk: TimeSpan.FromMilliseconds(60));
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(stream)
                };
                resp.Content.Headers.ContentLength = payload.Length;
                return Task.FromResult(resp);
            }))
            {
                Timeout = Timeout.InfiniteTimeSpan
            };

            var updater = new UpdateManager(client)
            {
                ManifestCheckTimeout = TimeSpan.FromMilliseconds(40),
                DownloadHeadersTimeout = TimeSpan.FromSeconds(5),
                DownloadStallTimeout = TimeSpan.FromSeconds(2)
            };

            var update = new UpdateInfo
            {
                Version = "2.0.0",
                DownloadUrl = "https://example.com/CutCraft-v1.2.0-win-x64.zip",
                FileSizeBytes = payload.Length,
                Sha256Checksum = expectedSha
            };

            var downloadedPath = await updater.DownloadUpdateAsync(update, destinationDir);

            Assert.True(File.Exists(downloadedPath));
            Assert.Equal(expectedSha, UpdateManager.ComputeSha256(downloadedPath));
            Assert.Empty(Directory.GetFiles(destinationDir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task DownloadUpdateAsync_WhenStreamStalls_ThrowsTimeoutAndCleansUpTempFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_dl_stall_{Guid.NewGuid():N}");
        var destinationDir = Path.Combine(tempDir, "updates");
        Directory.CreateDirectory(tempDir);

        try
        {
            var firstChunk = new byte[1024];
            using var client = new HttpClient(new AsyncStubHttpMessageHandler((_, _) =>
            {
                var stream = new StallingAfterFirstChunkStream(firstChunk);
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(stream)
                };
                resp.Content.Headers.ContentLength = 4096;
                return Task.FromResult(resp);
            }))
            {
                Timeout = Timeout.InfiniteTimeSpan
            };

            var updater = new UpdateManager(client)
            {
                DownloadHeadersTimeout = TimeSpan.FromSeconds(5),
                DownloadStallTimeout = TimeSpan.FromMilliseconds(80)
            };

            var update = new UpdateInfo
            {
                Version = "2.0.0",
                DownloadUrl = "https://example.com/CutCraft-v1.2.0-win-x64.zip",
                FileSizeBytes = 4096
            };

            var ex = await Assert.ThrowsAsync<TimeoutException>(async () =>
            {
                await updater.DownloadUpdateAsync(update, destinationDir);
            });

            Assert.Contains("stalled", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(Directory.GetFiles(destinationDir, "*.tmp"));
            Assert.Empty(Directory.GetFiles(destinationDir, "*.zip"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task DownloadUpdateAsync_WhenStreamFailsMidTransfer_CleansUpTempFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_dl_ioerr_{Guid.NewGuid():N}");
        var destinationDir = Path.Combine(tempDir, "updates");
        Directory.CreateDirectory(tempDir);

        try
        {
            var firstChunk = new byte[1024];
            using var client = new HttpClient(new AsyncStubHttpMessageHandler((_, _) =>
            {
                var stream = new FailingAfterFirstChunkStream(firstChunk);
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(stream)
                };
                resp.Content.Headers.ContentLength = 4096;
                return Task.FromResult(resp);
            }))
            {
                Timeout = Timeout.InfiniteTimeSpan
            };

            var updater = new UpdateManager(client)
            {
                DownloadHeadersTimeout = TimeSpan.FromSeconds(5),
                DownloadStallTimeout = TimeSpan.FromSeconds(5)
            };

            var update = new UpdateInfo
            {
                Version = "2.0.0",
                DownloadUrl = "https://example.com/CutCraft-v1.2.0-win-x64.zip",
                FileSizeBytes = 4096
            };

            await Assert.ThrowsAsync<IOException>(async () =>
            {
                await updater.DownloadUpdateAsync(update, destinationDir);
            });

            Assert.Empty(Directory.GetFiles(destinationDir, "*.tmp"));
            Assert.Empty(Directory.GetFiles(destinationDir, "*.zip"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    private sealed class AsyncStubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return responder(request, cancellationToken);
        }
    }

    private abstract class ReadOnlyTestStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ChunkedTestStream(byte[] data, int chunkSize, TimeSpan delayPerChunk) : ReadOnlyTestStream
    {
        private int _offset;
        public override long Length => data.Length;
        public override long Position { get => _offset; set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_offset >= data.Length)
                return 0;

            await Task.Delay(delayPerChunk, cancellationToken);
            int toCopy = Math.Min(Math.Min(chunkSize, buffer.Length), data.Length - _offset);
            data.AsMemory(_offset, toCopy).CopyTo(buffer);
            _offset += toCopy;
            return toCopy;
        }
    }

    private sealed class StallingAfterFirstChunkStream(byte[] firstChunk) : ReadOnlyTestStream
    {
        private bool _sentFirst;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sentFirst)
            {
                _sentFirst = true;
                int toCopy = Math.Min(firstChunk.Length, buffer.Length);
                firstChunk.AsMemory(0, toCopy).CopyTo(buffer);
                return toCopy;
            }

            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return 0;
        }
    }

    private sealed class FailingAfterFirstChunkStream(byte[] firstChunk) : ReadOnlyTestStream
    {
        private bool _sentFirst;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sentFirst)
            {
                _sentFirst = true;
                int toCopy = Math.Min(firstChunk.Length, buffer.Length);
                firstChunk.AsMemory(0, toCopy).CopyTo(buffer);
                return ValueTask.FromResult(toCopy);
            }

            throw new IOException("Simulated connection reset during update download.");
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_responder(request));
        }
    }

    [Fact]
    public void ResolveDownloadPackage_PrefersSingleExeFieldsWhenPresentAndFallsBackToZip()
    {
        var manifest = new UpdateInfo
        {
            Version = "2.0.0",
            DownloadUrl = "https://example.com/CutCraft-v2.0.0.zip",
            FileSizeBytes = 123,
            Sha256Checksum = "ZIPSHA",
            ExeDownloadUrl = "https://example.com/CutCraft.exe",
            ExeFileSizeBytes = 456,
            ExeSha256Checksum = "EXESHA"
        };

        var preferred = UpdateManager.ResolveDownloadPackage(manifest);
        Assert.True(preferred.IsSingleExe);
        Assert.Equal("https://example.com/CutCraft.exe", preferred.Url);
        Assert.Equal(456, preferred.FileSizeBytes);
        Assert.Equal("EXESHA", preferred.Sha256Checksum);

        var legacyOnly = new UpdateInfo
        {
            Version = "2.0.0",
            DownloadUrl = "https://example.com/CutCraft-v2.0.0.zip",
            FileSizeBytes = 123,
            Sha256Checksum = "ZIPSHA"
        };

        var fallback = UpdateManager.ResolveDownloadPackage(legacyOnly);
        Assert.False(fallback.IsSingleExe);
        Assert.Equal("https://example.com/CutCraft-v2.0.0.zip", fallback.Url);
        Assert.Equal(123, fallback.FileSizeBytes);
        Assert.Equal("ZIPSHA", fallback.Sha256Checksum);
    }

    [Fact]
    public void GetDefaultUpdatesDirectory_UsesCutCraftUpdatesFolder()
    {
        var dir = UpdateManager.GetDefaultUpdatesDirectory();
        Assert.EndsWith("updates", dir, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CutCraft", dir, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildSingleExeUpdaterScript_ReplacesOnlyTargetExeAndNeverBacksUpSiblings()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var root = Path.Combine(Path.GetTempPath(), $"cutcraft_single_upd_{Guid.NewGuid():N}");
        var downloadsDir = Path.Combine(root, "Downloads");
        var updatesDir = Path.Combine(root, "updates");
        var backupDir = Path.Combine(root, "backup");
        Directory.CreateDirectory(downloadsDir);
        Directory.CreateDirectory(updatesDir);
        Directory.CreateDirectory(backupDir);

        try
        {
            var targetExe = Path.Combine(downloadsDir, "CutCraft-renamed.exe");
            var siblingFile = Path.Combine(downloadsDir, "unrelated-user-file.txt");
            var newExe = Path.Combine(updatesDir, "CutCraft.exe");
            var backupExe = Path.Combine(backupDir, "CutCraft-renamed.exe");
            var scriptPath = Path.Combine(root, "updater.bat");

            File.WriteAllText(targetExe, "old-exe-v1");
            File.WriteAllText(siblingFile, "do-not-touch");
            File.WriteAllText(newExe, "new-exe-v2");

            var script = UpdateManager.BuildSingleExeUpdaterScript(newExe, targetExe, 999999, restartApp: false, backupExePath: backupExe);
            File.WriteAllText(scriptPath, script);

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = root
            };
            psi.Environment["CUTCRAFT_UPDATER_NOPAUSE"] = "1";

            using var proc = Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            Assert.True(proc.WaitForExit(15000), "Single-exe updater script timed out.");
            Assert.True(proc.ExitCode == 0, $"Updater failed ({proc.ExitCode}): {stdout}\n{stderr}");

            Assert.Equal("new-exe-v2", File.ReadAllText(targetExe));
            Assert.Equal("old-exe-v1", File.ReadAllText(backupExe));
            Assert.Equal("do-not-touch", File.ReadAllText(siblingFile));
            Assert.False(File.Exists(Path.Combine(backupDir, "unrelated-user-file.txt")));
            Assert.False(File.Exists(newExe));
            Assert.False(File.Exists(targetExe + ".cutcraft-old"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    private sealed class SynchronousProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
