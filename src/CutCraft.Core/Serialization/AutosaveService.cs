using System.Text.Json;
using CutCraft.Core.Models;

namespace CutCraft.Core.Serialization;

public sealed class AutosaveMetadata
{
    public string? OriginalFilePath { get; set; }
    public string ProjectName { get; set; } = string.Empty;
    public DateTime SavedAtUtc { get; set; }
}

public sealed class AutosaveRecoveryInfo
{
    public required Project Project { get; init; }
    public required AutosaveMetadata Metadata { get; init; }
    public required string AutosaveFilePath { get; init; }
}

/// <summary>
/// Manages periodic autosave to a separate recovery file and unclean-shutdown detection.
/// </summary>
public sealed class AutosaveService
{
    private readonly string _directory;
    private readonly string _autosaveFilePath;
    private readonly string _metadataFilePath;
    private readonly string _sessionMarkerPath;

    public string AutosaveDirectory => _directory;
    public string AutosaveFilePath => _autosaveFilePath;

    public AutosaveService(string? directoryOverride = null)
    {
        _directory = string.IsNullOrWhiteSpace(directoryOverride)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CutCraft",
                "Autosave")
            : directoryOverride;
        _autosaveFilePath = Path.Combine(_directory, "autosave.cutcraft");
        _metadataFilePath = Path.Combine(_directory, "autosave.meta.json");
        _sessionMarkerPath = Path.Combine(_directory, "session.active");
    }

    public bool HasActiveSessionMarker => File.Exists(_sessionMarkerPath);

    /// <summary>
    /// Checks on startup whether the previous session ended uncleanly and a valid autosave exists.
    /// If the previous session closed cleanly, any stale autosave files are deleted.
    /// </summary>
    public AutosaveRecoveryInfo? CheckForRecoverableAutosave()
    {
        try
        {
            if (!File.Exists(_sessionMarkerPath))
            {
                DeleteAutosaveFiles();
                return null;
            }

            if (!File.Exists(_autosaveFilePath))
            {
                return null;
            }

            var project = ProjectSerializer.LoadFromFile(_autosaveFilePath);
            project.IsDirty = true;

            AutosaveMetadata? metadata = null;
            if (File.Exists(_metadataFilePath))
            {
                try
                {
                    var metaJson = File.ReadAllText(_metadataFilePath);
                    metadata = JsonSerializer.Deserialize<AutosaveMetadata>(metaJson);
                }
                catch { }
            }

            metadata ??= new AutosaveMetadata
            {
                ProjectName = project.Name,
                SavedAtUtc = File.GetLastWriteTimeUtc(_autosaveFilePath)
            };

            return new AutosaveRecoveryInfo
            {
                Project = project,
                Metadata = metadata,
                AutosaveFilePath = _autosaveFilePath
            };
        }
        catch
        {
            return null;
        }
    }

    public void StartSession()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(_sessionMarkerPath, DateTime.UtcNow.ToString("O"));
    }

    public void SaveAutosave(Project project, string? originalFilePath)
    {
        Directory.CreateDirectory(_directory);
        ProjectSerializer.SaveToFile(project, _autosaveFilePath);

        var metadata = new AutosaveMetadata
        {
            OriginalFilePath = originalFilePath,
            ProjectName = project.Name,
            SavedAtUtc = DateTime.UtcNow
        };
        var metaJson = JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true });
        var metaTemp = _metadataFilePath + ".tmp";
        File.WriteAllText(metaTemp, metaJson);
        File.Move(metaTemp, _metadataFilePath, overwrite: true);
    }

    public void DiscardAutosave()
    {
        DeleteAutosaveFiles();
    }

    public void EndSessionCleanly()
    {
        DeleteAutosaveFiles();
        TryDelete(_sessionMarkerPath);
    }

    private void DeleteAutosaveFiles()
    {
        TryDelete(_autosaveFilePath);
        TryDelete(_autosaveFilePath + ".bak");
        TryDelete(_autosaveFilePath + ".tmp");
        TryDelete(_metadataFilePath);
        TryDelete(_metadataFilePath + ".tmp");
    }

    private static void TryDelete(string path)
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
