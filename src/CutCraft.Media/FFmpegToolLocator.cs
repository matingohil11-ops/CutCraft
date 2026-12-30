using System.IO;

namespace CutCraft.Media;

public sealed class FFmpegAvailabilityStatus
{
    public string? FfmpegPath { get; init; }
    public string? FfprobePath { get; init; }
    public bool HasFfmpeg => !string.IsNullOrWhiteSpace(FfmpegPath);
    public bool HasFfprobe => !string.IsNullOrWhiteSpace(FfprobePath);
    public bool IsComplete => HasFfmpeg && HasFfprobe;

    public string MissingToolsSummary
    {
        get
        {
            var ffmpegName = FFmpegToolLocator.FormatToolName("ffmpeg");
            var ffprobeName = FFmpegToolLocator.FormatToolName("ffprobe");

            if (!HasFfmpeg && !HasFfprobe)
                return $"{ffmpegName} and {ffprobeName}";
            if (!HasFfmpeg)
                return ffmpegName;
            if (!HasFfprobe)
                return ffprobeName;
            return string.Empty;
        }
    }
}

public static class FFmpegToolLocator
{
    /// <summary>
    /// Directory containing FFmpeg tools extracted from embedded resources at startup.
    /// Searched before the executable directory and PATH when no explicit baseDirectory is passed.
    /// </summary>
    public static string? ExtractedToolsDirectory { get; set; }

    public static string GetExecutableDirectory()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            var dir = Path.GetDirectoryName(processPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                return dir;
            }
        }

        return AppDomain.CurrentDomain.BaseDirectory;
    }

    internal static string FormatToolName(string toolName)
    {
        if (OperatingSystem.IsWindows())
        {
            return toolName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? toolName
                : $"{toolName}.exe";
        }

        return toolName;
    }

    public static string ResolveToolPath(string? configuredPath, string toolName)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) &&
            !string.Equals(configuredPath, toolName, StringComparison.OrdinalIgnoreCase))
        {
            return configuredPath;
        }

        return FindToolPath(configuredPath, toolName) ?? toolName;
    }

    public static string? FindToolPath(
        string? configuredPath,
        string toolName,
        string? baseDirectory = null,
        string? pathEnv = null,
        IEnumerable<string>? additionalSearchDirs = null,
        bool includeCommonDirs = true)
    {
        var exeName = FormatToolName(toolName);

        if (!string.IsNullOrWhiteSpace(configuredPath) &&
            !string.Equals(configuredPath, toolName, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(configuredPath, exeName, StringComparison.OrdinalIgnoreCase))
        {
            return File.Exists(configuredPath) ? configuredPath : null;
        }

        var candidateDirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(baseDirectory))
        {
            candidateDirs.Add(baseDirectory);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(ExtractedToolsDirectory))
            {
                candidateDirs.Add(ExtractedToolsDirectory);
            }
            candidateDirs.Add(GetExecutableDirectory());
        }

        var resolvedPathEnv = pathEnv ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in resolvedPathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                candidateDirs.Add(trimmed);
            }
        }

        if (additionalSearchDirs != null)
        {
            foreach (var dir in additionalSearchDirs)
            {
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    candidateDirs.Add(dir.Trim());
                }
            }
        }

        if (includeCommonDirs)
        {
            if (OperatingSystem.IsWindows())
            {
                candidateDirs.AddRange(new[]
                {
                    @"C:\ffmpeg\bin",
                    @"C:\Program Files\ffmpeg\bin",
                    @"C:\Program Files (x86)\ffmpeg\bin",
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links")
                });
            }
            else if (OperatingSystem.IsLinux())
            {
                candidateDirs.AddRange(new[]
                {
                    "/usr/local/bin",
                    "/usr/bin",
                    "/snap/bin"
                });

                var homeDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrWhiteSpace(homeDir))
                {
                    homeDir = Environment.GetEnvironmentVariable("HOME") ?? string.Empty;
                }

                if (!string.IsNullOrWhiteSpace(homeDir))
                {
                    candidateDirs.Add(Path.Combine(homeDir, ".local", "bin"));
                }
            }
        }

        foreach (var dir in candidateDirs)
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

        return null;
    }

    public static FFmpegAvailabilityStatus CheckAvailability(
        string? baseDirectory = null,
        string? pathEnv = null,
        IEnumerable<string>? additionalSearchDirs = null,
        bool includeCommonDirs = true)
    {
        return new FFmpegAvailabilityStatus
        {
            FfmpegPath = FindToolPath(null, "ffmpeg", baseDirectory, pathEnv, additionalSearchDirs, includeCommonDirs),
            FfprobePath = FindToolPath(null, "ffprobe", baseDirectory, pathEnv, additionalSearchDirs, includeCommonDirs)
        };
    }

    public static string BuildMissingToolsMessage(FFmpegAvailabilityStatus status, string? appDirectory = null)
    {
        var missing = status.MissingToolsSummary;
        if (string.IsNullOrEmpty(missing))
        {
            return string.Empty;
        }

        var targetDir = string.IsNullOrWhiteSpace(appDirectory)
            ? GetExecutableDirectory().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : appDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (OperatingSystem.IsWindows())
        {
            return $"CutCraft could not find {missing}.\n\n" +
                   "Without FFmpeg, video/audio/GIF export, proxy preview generation, and full media probing will not work.\n\n" +
                   "How to get FFmpeg:\n" +
                   "1. Re-download the official CutCraft release executable (CutCraft.exe unpacks ffmpeg.exe and ffprobe.exe automatically on first launch), or\n" +
                   "2. Install FFmpeg via winget in PowerShell or Command Prompt:\n" +
                   "   winget install Gyan.FFmpeg\n" +
                   "3. Or download a Windows build from https://www.gyan.dev/ffmpeg/builds/ or https://github.com/BtbN/FFmpeg-Builds/releases, " +
                   $"extract ffmpeg.exe and ffprobe.exe into \"{targetDir}\" (or add them to your system PATH), and restart CutCraft.";
        }

        return $"CutCraft could not find {missing}.\n\n" +
               "Without FFmpeg, video/audio/GIF export, proxy preview generation, and full media probing will not work.\n\n" +
               "How to get FFmpeg:\n" +
               "1. Install FFmpeg using your distribution's package manager:\n" +
               "   Ubuntu/Debian: sudo apt install ffmpeg\n" +
               "   Fedora: sudo dnf install ffmpeg\n" +
               "   Arch: sudo pacman -S ffmpeg\n" +
               $"2. Or place ffmpeg and ffprobe into \"{targetDir}\" (or add them to your PATH), and restart CutCraft.";
    }
}
