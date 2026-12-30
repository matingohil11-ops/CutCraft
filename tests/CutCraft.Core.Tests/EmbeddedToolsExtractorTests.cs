using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using CutCraft.Media;
using Xunit;

namespace CutCraft.Core.Tests;

public class EmbeddedToolsExtractorTests
{
    private static byte[] CompressGzip(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            gz.Write(raw, 0, raw.Length);
        }
        return ms.ToArray();
    }

    private sealed class FakeToolAssembly : Assembly
    {
        private readonly Dictionary<string, byte[]> _resources;

        public FakeToolAssembly(Dictionary<string, byte[]> resources)
        {
            _resources = resources;
        }

        public override string[] GetManifestResourceNames() => _resources.Keys.ToArray();

        public override ManifestResourceInfo? GetManifestResourceInfo(string resourceName)
        {
            return _resources.ContainsKey(resourceName)
                ? new ManifestResourceInfo(this, null, ResourceLocation.Embedded)
                : null;
        }

        public override Stream? GetManifestResourceStream(string name)
        {
            return _resources.TryGetValue(name, out var bytes) ? new MemoryStream(bytes) : null;
        }
    }

    [Fact]
    public async Task ExtractAsync_UnpacksToolsWritesMarkerCleansOldDirsAndCaches()
    {
        var toolsRoot = Path.Combine(Path.GetTempPath(), $"cutcraft_tools_test_{Guid.NewGuid():N}");
        var staleDir = Path.Combine(toolsRoot, "oldhash1234");
        Directory.CreateDirectory(staleDir);
        await File.WriteAllTextAsync(Path.Combine(staleDir, "ffmpeg.exe"), "old");

        try
        {
            var ffmpegBytes = Encoding.UTF8.GetBytes("fake-ffmpeg-binary-contents");
            var ffprobeBytes = Encoding.UTF8.GetBytes("fake-ffprobe-binary-contents");
            var manifest = new BundledToolsManifest
            {
                Hash = "newhash5678",
                TotalUncompressedBytes = ffmpegBytes.Length + ffprobeBytes.Length,
                Entries = new List<BundledToolEntry>
                {
                    new() { Name = "ffmpeg.exe", ResourceName = "CutCraft.BundledTools.ffmpeg.exe.gz", UncompressedSize = ffmpegBytes.Length },
                    new() { Name = "ffprobe.exe", ResourceName = "CutCraft.BundledTools.ffprobe.exe.gz", UncompressedSize = ffprobeBytes.Length }
                }
            };

            var fakeAsm = new FakeToolAssembly(new Dictionary<string, byte[]>
            {
                [EmbeddedToolsExtractor.ManifestResourceName] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest)),
                ["CutCraft.BundledTools.ffmpeg.exe.gz"] = CompressGzip(ffmpegBytes),
                ["CutCraft.BundledTools.ffprobe.exe.gz"] = CompressGzip(ffprobeBytes)
            });

            Assert.True(EmbeddedToolsExtractor.HasEmbeddedTools(fakeAsm));
            var parsed = EmbeddedToolsExtractor.ReadManifest(fakeAsm);
            Assert.Equal("newhash5678", parsed.Hash);

            var reports = new List<ExtractionProgressReport>();
            var progress = new SynchronousProgress<ExtractionProgressReport>(r => reports.Add(r));

            var targetDir = await EmbeddedToolsExtractor.ExtractAsync(fakeAsm, parsed, toolsRoot, progress);

            Assert.Equal(Path.Combine(toolsRoot, "newhash5678"), targetDir);
            Assert.True(EmbeddedToolsExtractor.IsExtractedAndValid(targetDir, parsed));
            Assert.Equal(ffmpegBytes, await File.ReadAllBytesAsync(Path.Combine(targetDir, "ffmpeg.exe")));
            Assert.Equal(ffprobeBytes, await File.ReadAllBytesAsync(Path.Combine(targetDir, "ffprobe.exe")));
            Assert.False(Directory.Exists(staleDir));
            Assert.Contains(reports, r => r.Percent >= 100.0);

            // Second launch should validate immediately without re-writing
            var markerBefore = File.GetLastWriteTimeUtc(Path.Combine(targetDir, EmbeddedToolsExtractor.ReadyMarkerFileName));
            await Task.Delay(30);
            var secondDir = await EmbeddedToolsExtractor.ExtractAsync(fakeAsm, parsed, toolsRoot);
            var markerAfter = File.GetLastWriteTimeUtc(Path.Combine(targetDir, EmbeddedToolsExtractor.ReadyMarkerFileName));
            Assert.Equal(targetDir, secondDir);
            Assert.Equal(markerBefore, markerAfter);
        }
        finally
        {
            if (Directory.Exists(toolsRoot))
                Directory.Delete(toolsRoot, true);
        }
    }

    [Fact]
    public void CheckDiskSpace_RejectsAbsurdlyLargeRequirement()
    {
        var result = EmbeddedToolsExtractor.CheckDiskSpace(Path.GetTempPath(), long.MaxValue / 4);
        Assert.False(result.HasEnoughSpace);
        Assert.True(result.RequiredBytes > 0);
    }

    [Fact]
    public void FFmpegToolLocator_PrefersExtractedToolsDirectoryOverExeDirectory()
    {
        var extractedDir = Path.Combine(Path.GetTempPath(), $"cutcraft_ext_{Guid.NewGuid():N}");
        Directory.CreateDirectory(extractedDir);
        var previous = FFmpegToolLocator.ExtractedToolsDirectory;

        try
        {
            var exeName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
            var expectedPath = Path.Combine(extractedDir, exeName);
            File.WriteAllText(expectedPath, "stub");

            FFmpegToolLocator.ExtractedToolsDirectory = extractedDir;
            var found = FFmpegToolLocator.FindToolPath(
                configuredPath: null,
                toolName: "ffmpeg",
                baseDirectory: null,
                pathEnv: string.Empty,
                additionalSearchDirs: Array.Empty<string>(),
                includeCommonDirs: false);

            Assert.Equal(expectedPath, found);
        }
        finally
        {
            FFmpegToolLocator.ExtractedToolsDirectory = previous;
            if (Directory.Exists(extractedDir))
                Directory.Delete(extractedDir, true);
        }
    }

    private sealed class SynchronousProgress<T> : IProgress<T>
    {
        private readonly Action<T> _callback;
        public SynchronousProgress(Action<T> callback) => _callback = callback;
        public void Report(T value) => _callback(value);
    }
}
