using System.IO;

namespace CutCraft.Media;

public static class FFmpegToolLocator
{
    public static string ResolveToolPath(string? configuredPath, string toolName)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) &&
            !string.Equals(configuredPath, toolName, StringComparison.OrdinalIgnoreCase))
        {
            return configuredPath;
        }

        var exeName = toolName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? toolName
            : $"{toolName}.exe";

        var localCandidate = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, exeName);
        if (File.Exists(localCandidate))
        {
            return localCandidate;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var fullPath = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }
            catch { }
        }

        var commonDirs = new[]
        {
            @"C:\ffmpeg\bin",
            @"C:\Program Files\ffmpeg\bin",
            @"C:\Program Files (x86)\ffmpeg\bin",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links")
        };

        foreach (var dir in commonDirs)
        {
            try
            {
                var fullPath = Path.Combine(dir, exeName);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }
            catch { }
        }

        return toolName;
    }
}
