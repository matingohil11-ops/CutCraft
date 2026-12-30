using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;

namespace CutCraft.Media;

public sealed class BundledToolEntry
{
    public string Name { get; set; } = string.Empty;
    public string ResourceName { get; set; } = string.Empty;
    public long UncompressedSize { get; set; }
}

public sealed class BundledToolsManifest
{
    public string Hash { get; set; } = string.Empty;
    public long TotalUncompressedBytes { get; set; }
    public List<BundledToolEntry> Entries { get; set; } = new();
}

public sealed class BundledToolsReadyMarker
{
    public string Hash { get; set; } = string.Empty;
    public DateTime ExtractedAtUtc { get; set; }
    public List<BundledToolEntry> Entries { get; set; } = new();
}

public sealed record DiskSpaceCheckResult(bool HasEnoughSpace, long AvailableBytes, long RequiredBytes);

public sealed record ExtractionProgressReport(double Percent, string Status);

public static class EmbeddedToolsExtractor
{
    public const string ManifestResourceName = "CutCraft.BundledTools.tools-manifest.json";
    public const string ReadyMarkerFileName = "ready.json";
    public const long DefaultSafetyMarginBytes = 64L * 1024L * 1024L; // 64 MB buffer

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static string GetDefaultToolsRootDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(localAppData, "CutCraft", "tools");
        }
        return Path.Combine(Path.GetTempPath(), "CutCraft-tools");
    }

    public static string GetToolsDirectory(string toolsRoot, string hash)
    {
        return Path.Combine(toolsRoot, hash);
    }

    public static bool HasEmbeddedTools(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetManifestResourceInfo(ManifestResourceName) != null;
    }

    public static BundledToolsManifest ReadManifest(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        using var stream = assembly.GetManifestResourceStream(ManifestResourceName)
            ?? throw new InvalidOperationException($"Embedded tools manifest '{ManifestResourceName}' was not found.");

        var manifest = JsonSerializer.Deserialize<BundledToolsManifest>(stream, JsonOptions)
            ?? throw new InvalidDataException("Embedded tools manifest could not be parsed.");

        if (string.IsNullOrWhiteSpace(manifest.Hash) || manifest.Entries.Count == 0)
        {
            throw new InvalidDataException("Embedded tools manifest is missing a valid hash or entries.");
        }

        if (manifest.TotalUncompressedBytes <= 0)
        {
            manifest.TotalUncompressedBytes = manifest.Entries.Sum(e => Math.Max(0, e.UncompressedSize));
        }

        return manifest;
    }

    public static bool IsExtractedAndValid(string targetDir, BundledToolsManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(targetDir) || manifest == null || !Directory.Exists(targetDir))
        {
            return false;
        }

        var markerPath = Path.Combine(targetDir, ReadyMarkerFileName);
        if (!File.Exists(markerPath))
        {
            return false;
        }

        try
        {
            var json = File.ReadAllText(markerPath);
            var marker = JsonSerializer.Deserialize<BundledToolsReadyMarker>(json, JsonOptions);
            if (marker == null || !string.Equals(marker.Hash, manifest.Hash, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        foreach (var entry in manifest.Entries)
        {
            var filePath = Path.Combine(targetDir, entry.Name);
            if (!File.Exists(filePath))
            {
                return false;
            }

            if (entry.UncompressedSize > 0)
            {
                var actualSize = new FileInfo(filePath).Length;
                if (actualSize != entry.UncompressedSize)
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static DiskSpaceCheckResult CheckDiskSpace(
        string targetRoot,
        long requiredBytes,
        long safetyMarginBytes = DefaultSafetyMarginBytes)
    {
        var totalNeeded = Math.Max(0, requiredBytes) + Math.Max(0, safetyMarginBytes);
        try
        {
            var fullPath = Path.GetFullPath(targetRoot);
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(root))
            {
                return new DiskSpaceCheckResult(true, -1, totalNeeded);
            }

            var drive = new DriveInfo(root);
            if (!drive.IsReady)
            {
                return new DiskSpaceCheckResult(true, -1, totalNeeded);
            }

            var available = drive.AvailableFreeSpace;
            return new DiskSpaceCheckResult(available >= totalNeeded, available, totalNeeded);
        }
        catch
        {
            // If free-space probing is unsupported on a special filesystem, let extraction attempt and report any IO error.
            return new DiskSpaceCheckResult(true, -1, totalNeeded);
        }
    }

    public static async Task<string> ExtractAsync(
        Assembly assembly,
        BundledToolsManifest manifest,
        string toolsRoot,
        IProgress<ExtractionProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(manifest);

        var targetDir = GetToolsDirectory(toolsRoot, manifest.Hash);
        if (IsExtractedAndValid(targetDir, manifest))
        {
            progress?.Report(new ExtractionProgressReport(100.0, "Media tools ready."));
            return targetDir;
        }

        var space = CheckDiskSpace(toolsRoot, manifest.TotalUncompressedBytes);
        if (!space.HasEnoughSpace)
        {
            var neededMb = Math.Ceiling(space.RequiredBytes / (1024.0 * 1024.0));
            var availMb = Math.Floor(Math.Max(0, space.AvailableBytes) / (1024.0 * 1024.0));
            throw new IOException(
                $"Not enough disk space in '{toolsRoot}' to unpack CutCraft's media tools. " +
                $"Required: {neededMb:F0} MB, available: {availMb:F0} MB. " +
                "Please free up some space and launch CutCraft again.");
        }

        Directory.CreateDirectory(targetDir);

        var totalBytes = Math.Max(1L, manifest.TotalUncompressedBytes);
        long totalWritten = 0;
        var buffer = new byte[81920];
        var lastReportedPercent = -1;

        foreach (var entry in manifest.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var destPath = Path.Combine(targetDir, entry.Name);
            var tempPath = destPath + ".tmp";

            progress?.Report(new ExtractionProgressReport(
                Math.Clamp(totalWritten * 100.0 / totalBytes, 0.0, 99.0),
                $"Unpacking {entry.Name}..."));

            TryDeleteFile(tempPath);

            try
            {
                await using var resourceStream = assembly.GetManifestResourceStream(entry.ResourceName)
                    ?? throw new InvalidOperationException($"Missing embedded tool resource '{entry.ResourceName}'.");

                await using (var gzipStream = new GZipStream(resourceStream, CompressionMode.Decompress))
                await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length, useAsync: true))
                {
                    int read;
                    while ((read = await gzipStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        totalWritten += read;

                        int pct = (int)Math.Clamp(totalWritten * 100.0 / totalBytes, 0.0, 99.0);
                        if (pct != lastReportedPercent)
                        {
                            lastReportedPercent = pct;
                            progress?.Report(new ExtractionProgressReport(pct, $"Unpacking {entry.Name} ({pct}%)..."));
                        }
                    }
                }

                if (entry.UncompressedSize > 0)
                {
                    var actualSize = new FileInfo(tempPath).Length;
                    if (actualSize != entry.UncompressedSize)
                    {
                        throw new InvalidDataException(
                            $"Extracted file '{entry.Name}' size mismatch: expected {entry.UncompressedSize} bytes, got {actualSize} bytes.");
                    }
                }

                File.Move(tempPath, destPath, overwrite: true);
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }
        }

        var marker = new BundledToolsReadyMarker
        {
            Hash = manifest.Hash,
            ExtractedAtUtc = DateTime.UtcNow,
            Entries = manifest.Entries
        };
        var markerTemp = Path.Combine(targetDir, ReadyMarkerFileName + ".tmp");
        var markerPath = Path.Combine(targetDir, ReadyMarkerFileName);
        await File.WriteAllTextAsync(markerTemp, JsonSerializer.Serialize(marker, JsonOptions), cancellationToken);
        File.Move(markerTemp, markerPath, overwrite: true);

        CleanupOldToolDirectories(toolsRoot, manifest.Hash);

        progress?.Report(new ExtractionProgressReport(100.0, "Media tools ready."));
        return targetDir;
    }

    public static void CleanupOldToolDirectories(string toolsRoot, string keepHash)
    {
        if (string.IsNullOrWhiteSpace(toolsRoot) || !Directory.Exists(toolsRoot))
        {
            return;
        }

        foreach (var dir in Directory.GetDirectories(toolsRoot))
        {
            var dirName = Path.GetFileName(dir);
            if (string.Equals(dirName, keepHash, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // Leave older directories alone if another CutCraft instance is still using them.
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch { }
    }
}
