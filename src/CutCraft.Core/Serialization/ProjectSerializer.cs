using System.Text.Json;
using System.Text.Json.Serialization;
using CutCraft.Core.Models;

namespace CutCraft.Core.Serialization;

public static class ProjectSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)
        }
    };

    public static string Serialize(Project project)
    {
        project.ModifiedAt = DateTime.UtcNow;
        return JsonSerializer.Serialize(project, JsonOptions);
    }

    public static Project Deserialize(string json)
    {
        var project = JsonSerializer.Deserialize<Project>(json, JsonOptions);
        if (project == null)
        {
            throw new InvalidOperationException("Failed to parse project JSON; root is null.");
        }
        return project;
    }

    public static void SaveToFile(Project project, string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = Serialize(project);
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);
        var tempPath = fullPath + ".tmp";
        var backupPath = fullPath + ".bak";

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }

            if (File.Exists(fullPath))
            {
                File.Replace(tempPath, fullPath, backupPath, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, fullPath);
            }
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch { }
            throw;
        }
    }

    public static Project LoadFromFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Project file not found: {filePath}");
        }

        var json = File.ReadAllText(filePath);
        return Deserialize(json);
    }
}
