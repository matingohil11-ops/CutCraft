using CutCraft.Core.Diagnostics;
using Xunit;

namespace CutCraft.Core.Tests;

public class CrashLoggerTests
{
    [Fact]
    public void LogDirectoryPath_MatchesLocalAppDataCutCraftLogs()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CutCraft",
            "Logs");

        Assert.Equal(expected, CrashLogger.LogDirectoryPath);
    }

    [Fact]
    public void EnsureLogDirectory_CreatesMissingDirectory()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cutcraft_logs_{Guid.NewGuid():N}", "Logs");
        Assert.False(Directory.Exists(tempDir));

        try
        {
            var created = CrashLogger.EnsureLogDirectory(tempDir);
            Assert.Equal(tempDir, created);
            Assert.True(Directory.Exists(tempDir));
        }
        finally
        {
            var parent = Directory.GetParent(tempDir)?.FullName;
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
            {
                Directory.Delete(parent, true);
            }
        }
    }

    [Fact]
    public void MainWindowXaml_ContainsOpenLogFolderHelpMenuItem()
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
        var xamlPath = Path.Combine(repoRoot!, "src", "CutCraft.Wpf", "MainWindow.xaml");
        var xaml = File.ReadAllText(xamlPath);

        Assert.Contains("OpenLogFolderCommand", xaml);
        Assert.Contains("AutomationProperties.Name=\"Open log folder\"", xaml);
    }
}
