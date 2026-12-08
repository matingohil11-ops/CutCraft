using System.IO;

namespace CutCraft.Core.Diagnostics;

public static class CrashLogger
{
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CutCraft",
        "Logs");

    private static readonly string LogFilePath = Path.Combine(LogDirectory, $"cutcraft_{DateTime.UtcNow:yyyyMMdd}.log");

    public static string LogDirectoryPath => LogDirectory;

    public static string CurrentLogFilePath => LogFilePath;

    public static string EnsureLogDirectory(string? directoryOverride = null)
    {
        var targetDir = string.IsNullOrWhiteSpace(directoryOverride) ? LogDirectory : directoryOverride;
        if (!Directory.Exists(targetDir))
        {
            Directory.CreateDirectory(targetDir);
        }
        return targetDir;
    }

    public static void Initialize()
    {
        try
        {
            EnsureLogDirectory();
            LogInfo("CutCraft session started.");
        }
        catch { }
    }

    public static void LogInfo(string message)
    {
        WriteEntry("INFO", message);
    }

    public static void LogWarning(string message)
    {
        WriteEntry("WARN", message);
    }

    public static void LogError(string message, Exception? ex = null)
    {
        var fullMessage = ex != null ? $"{message} | Exception: {ex}" : message;
        WriteEntry("ERROR", fullMessage);
    }

    public static string FormatMediaState(
        string prefix,
        bool hasAudio,
        bool hasVideo,
        double volume,
        bool isMuted,
        double balance,
        double speedRatio,
        TimeSpan? naturalDuration,
        TimeSpan position,
        string? sourcePath)
    {
        var durationText = naturalDuration.HasValue
            ? naturalDuration.Value.ToString(@"hh\:mm\:ss\.ff")
            : "unknown";
        return $"{prefix}: HasAudio={hasAudio}, HasVideo={hasVideo}, " +
               $"Volume={volume:F2}, IsMuted={isMuted}, Balance={balance:F2}, SpeedRatio={speedRatio:F2}, " +
               $"NaturalDuration={durationText}, Position={position:hh\\:mm\\:ss\\.ff}, Source={sourcePath ?? "none"}";
    }

    private static void WriteEntry(string level, string message)
    {
        try
        {
            var line = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
            File.AppendAllLines(LogFilePath, new[] { line });
        }
        catch { }
    }
}
