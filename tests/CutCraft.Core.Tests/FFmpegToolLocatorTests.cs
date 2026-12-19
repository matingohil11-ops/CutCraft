using CutCraft.Media;
using Xunit;

namespace CutCraft.Core.Tests;

public class FFmpegToolLocatorTests
{
    private static readonly string FfmpegExeName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
    private static readonly string FfprobeExeName = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";

    [Fact]
    public void CheckAvailability_WhenBothToolsExistInBaseDir_ReturnsComplete()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_ffmpeg_ok_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var ffmpeg = Path.Combine(tempDir, FfmpegExeName);
            var ffprobe = Path.Combine(tempDir, FfprobeExeName);
            File.WriteAllText(ffmpeg, "stub");
            File.WriteAllText(ffprobe, "stub");

            var status = FFmpegToolLocator.CheckAvailability(
                baseDirectory: tempDir,
                pathEnv: string.Empty,
                additionalSearchDirs: Array.Empty<string>(),
                includeCommonDirs: false);

            Assert.True(status.HasFfmpeg);
            Assert.True(status.HasFfprobe);
            Assert.True(status.IsComplete);
            Assert.Equal(ffmpeg, status.FfmpegPath);
            Assert.Equal(ffprobe, status.FfprobePath);
            Assert.Equal(string.Empty, status.MissingToolsSummary);
            Assert.Equal(string.Empty, FFmpegToolLocator.BuildMissingToolsMessage(status, tempDir));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void CheckAvailability_WhenMissing_ReportsMissingToolsAndClearInstructions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_ffmpeg_missing_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var status = FFmpegToolLocator.CheckAvailability(
                baseDirectory: tempDir,
                pathEnv: string.Empty,
                additionalSearchDirs: Array.Empty<string>(),
                includeCommonDirs: false);

            Assert.False(status.HasFfmpeg);
            Assert.False(status.HasFfprobe);
            Assert.False(status.IsComplete);
            var expectedSummary = $"{FfmpegExeName} and {FfprobeExeName}";
            Assert.Equal(expectedSummary, status.MissingToolsSummary);

            var msg = FFmpegToolLocator.BuildMissingToolsMessage(status, tempDir);
            Assert.Contains(expectedSummary, msg);
            if (OperatingSystem.IsWindows())
            {
                Assert.Contains("winget install Gyan.FFmpeg", msg);
                Assert.Contains("https://www.gyan.dev/ffmpeg/builds/", msg);
                Assert.Contains("https://github.com/BtbN/FFmpeg-Builds/releases", msg);
            }
            else
            {
                Assert.Contains("sudo apt install ffmpeg", msg);
                Assert.DoesNotContain("winget", msg, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(".exe", msg, StringComparison.OrdinalIgnoreCase);
            }
            Assert.Contains(tempDir, msg);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void CheckAvailability_WhenOnlyFfprobeMissing_ReportsOnlyFfprobe()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_ffprobe_missing_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var ffmpeg = Path.Combine(tempDir, FfmpegExeName);
            File.WriteAllText(ffmpeg, "stub");

            var status = FFmpegToolLocator.CheckAvailability(
                baseDirectory: tempDir,
                pathEnv: string.Empty,
                additionalSearchDirs: Array.Empty<string>(),
                includeCommonDirs: false);

            Assert.True(status.HasFfmpeg);
            Assert.False(status.HasFfprobe);
            Assert.False(status.IsComplete);
            Assert.Equal(FfprobeExeName, status.MissingToolsSummary);

            var msg = FFmpegToolLocator.BuildMissingToolsMessage(status, tempDir);
            Assert.Contains(FfprobeExeName, msg);
            Assert.Contains("How to get FFmpeg", msg);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void BundlingFiles_ExistAndSpecifyLicenseAndExecutables()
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
        var scriptPath = Path.Combine(repoRoot!, "scripts", "bundle-ffmpeg.ps1");
        var noticesPath = Path.Combine(repoRoot!, "THIRD-PARTY-NOTICES.txt");
        var ciPath = Path.Combine(repoRoot!, ".github", "workflows", "ci.yml");

        Assert.True(File.Exists(scriptPath), "scripts/bundle-ffmpeg.ps1 should exist");
        Assert.True(File.Exists(noticesPath), "THIRD-PARTY-NOTICES.txt should exist");

        var scriptText = File.ReadAllText(scriptPath);
        Assert.Contains("ffmpeg.exe", scriptText);
        Assert.Contains("ffprobe.exe", scriptText);
        Assert.Contains("FFMPEG-LICENSE.txt", scriptText);
        Assert.Contains("THIRD-PARTY-NOTICES.txt", scriptText);

        var noticesText = File.ReadAllText(noticesPath);
        Assert.Contains("GPL", noticesText);
        Assert.Contains("FFMPEG-LICENSE.txt", noticesText);

        var ciText = File.ReadAllText(ciPath);
        Assert.Contains("bundle-ffmpeg.ps1", ciText);
    }
}
