using System.IO;
using CutCraft.Core.Models;

namespace CutCraft.Media.Export;

public sealed record MissingMediaClip(string TrackName, string ClipName, string AssetPath);

public sealed class MissingMediaException : FileNotFoundException
{
    public IReadOnlyList<MissingMediaClip> MissingClips { get; }

    public MissingMediaException(IReadOnlyList<MissingMediaClip> missingClips)
        : base(BuildMessage(missingClips))
    {
        MissingClips = missingClips;
    }

    public static string BuildMessage(IReadOnlyList<MissingMediaClip> missingClips)
    {
        if (missingClips.Count == 0)
            return "No missing media files.";

        var details = string.Join("; ", missingClips.Select(m =>
            $"clip '{m.ClipName}' ({m.TrackName}) -> '{(string.IsNullOrWhiteSpace(m.AssetPath) ? "(empty path)" : m.AssetPath)}'"));
        return $"Cannot export because {missingClips.Count} media file(s) are missing: {details}";
    }
}

public sealed record RelinkResult(
    int RelinkedClipCount,
    int RemainingMissingCount,
    IReadOnlyList<string> RelinkedFiles,
    IReadOnlyList<MissingMediaClip> RemainingMissingClips);

public static class MediaRelinkService
{
    /// <summary>
    /// Searches <paramref name="folderPath"/> recursively and relinks any clips (and matching media library assets)
    /// whose media file is missing by matching file name case-insensitively.
    /// </summary>
    public static RelinkResult RelinkFromFolder(Project project, string folderPath)
    {
        if (project == null) throw new ArgumentNullException(nameof(project));
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            var currentMissing = FFmpegFilterGraphBuilder.FindMissingMedia(project);
            return new RelinkResult(0, currentMissing.Count, Array.Empty<string>(), currentMissing);
        }

        var filesByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false
        };

        foreach (var candidate in Directory.EnumerateFiles(folderPath, "*", options))
        {
            var fileName = Path.GetFileName(candidate);
            if (!string.IsNullOrEmpty(fileName) && !filesByName.ContainsKey(fileName))
            {
                filesByName[fileName] = candidate;
            }
        }

        int relinkedCount = 0;
        var relinkedFiles = new List<string>();

        foreach (var track in project.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                if (!string.IsNullOrWhiteSpace(clip.AssetPath) && File.Exists(clip.AssetPath))
                    continue;

                var targetFileName = !string.IsNullOrWhiteSpace(clip.AssetPath)
                    ? Path.GetFileName(clip.AssetPath)
                    : Path.GetFileName(clip.Name);

                if (string.IsNullOrWhiteSpace(targetFileName))
                    continue;

                if (filesByName.TryGetValue(targetFileName, out var resolvedPath))
                {
                    var oldPath = clip.AssetPath;
                    clip.AssetPath = resolvedPath;

                    foreach (var asset in project.MediaLibrary.Where(a =>
                                 (!string.IsNullOrEmpty(clip.AssetId) && a.Id == clip.AssetId) ||
                                 (!string.IsNullOrEmpty(oldPath) && string.Equals(a.FilePath, oldPath, StringComparison.OrdinalIgnoreCase))))
                    {
                        asset.FilePath = resolvedPath;
                    }

                    relinkedCount++;
                    relinkedFiles.Add(resolvedPath);
                }
            }
        }

        if (project.BackgroundMusic != null &&
            (string.IsNullOrWhiteSpace(project.BackgroundMusic.AssetPath) || !File.Exists(project.BackgroundMusic.AssetPath)))
        {
            var bg = project.BackgroundMusic;
            var targetFileName = !string.IsNullOrWhiteSpace(bg.AssetPath)
                ? Path.GetFileName(bg.AssetPath)
                : Path.GetFileName(bg.Name);

            if (!string.IsNullOrWhiteSpace(targetFileName) &&
                filesByName.TryGetValue(targetFileName, out var resolvedPath))
            {
                var oldPath = bg.AssetPath;
                bg.AssetPath = resolvedPath;

                foreach (var asset in project.MediaLibrary.Where(a =>
                             (!string.IsNullOrEmpty(bg.AssetId) && a.Id == bg.AssetId) ||
                             (!string.IsNullOrEmpty(oldPath) && string.Equals(a.FilePath, oldPath, StringComparison.OrdinalIgnoreCase))))
                {
                    asset.FilePath = resolvedPath;
                }

                relinkedCount++;
                relinkedFiles.Add(resolvedPath);
            }
        }

        foreach (var asset in project.MediaLibrary)
        {
            if (!string.IsNullOrWhiteSpace(asset.FilePath) && File.Exists(asset.FilePath))
                continue;

            var targetFileName = !string.IsNullOrWhiteSpace(asset.FilePath)
                ? Path.GetFileName(asset.FilePath)
                : asset.Name;

            if (!string.IsNullOrWhiteSpace(targetFileName) &&
                filesByName.TryGetValue(targetFileName, out var resolvedPath))
            {
                asset.FilePath = resolvedPath;
            }
        }

        if (relinkedCount > 0)
        {
            project.IsDirty = true;
        }

        var remaining = FFmpegFilterGraphBuilder.FindMissingMedia(project);
        return new RelinkResult(relinkedCount, remaining.Count, relinkedFiles, remaining);
    }
}
