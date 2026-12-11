using System.Diagnostics;
using System.IO;
using System.Text;
using CutCraft.Core.Models;

namespace CutCraft.Media.Proxy;

public interface IProxyMediaService
{
    bool IsProxyEnabled { get; set; }
    Task<string> GenerateProxyAsync(MediaAsset asset, IProgress<double>? progress = null, CancellationToken ct = default);
    string GetActiveAssetPath(MediaAsset asset);
}

public class FFmpegProxyMediaService : IProxyMediaService
{
    private readonly string _ffmpegPath;
    private readonly string _proxyCacheDir;

    public bool IsProxyEnabled { get; set; } = true;

    public FFmpegProxyMediaService(string? ffmpegPath = null, string? proxyCacheDir = null)
    {
        _ffmpegPath = FFmpegToolLocator.ResolveToolPath(ffmpegPath, "ffmpeg");
        _proxyCacheDir = proxyCacheDir ?? Path.Combine(Path.GetTempPath(), "CutCraft", "Proxies");

        if (!Directory.Exists(_proxyCacheDir))
        {
            Directory.CreateDirectory(_proxyCacheDir);
        }
    }

    public async Task<string> GenerateProxyAsync(MediaAsset asset, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (asset.Type != AssetType.Video)
        {
            return asset.FilePath;
        }

        var proxyPath = BuildProxyPath(asset);
        if (IsValidProxyFile(proxyPath))
        {
            return proxyPath;
        }

        // Remove any truncated or corrupt cached proxy before regenerating
        TryDeleteFile(proxyPath);

        var tempProxyPath = proxyPath + ".tmp.mp4";
        TryDeleteFile(tempProxyPath);

        // Generate fast 720p H.264 proxy with ultrafast preset for zero latency scrubbing
        var arguments = $"-y -i \"{asset.FilePath}\" -vf \"scale=1280:720:force_original_aspect_ratio=decrease\" -c:v libx264 -preset ultrafast -crf 28 -c:a aac -b:a 128k \"{tempProxyPath}\"";

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = arguments,
            RedirectStandardError = true,
            RedirectStandardOutput = false,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        try
        {
            process.ErrorDataReceived += (_, _) => { };
            process.Start();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync(ct);
            process.WaitForExit();

            if (process.ExitCode == 0 && IsValidProxyFile(tempProxyPath))
            {
                File.Move(tempProxyPath, proxyPath, overwrite: true);
                progress?.Report(1.0);
                return proxyPath;
            }
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(true); } catch { }
            TryDeleteFile(tempProxyPath);
            throw;
        }
        catch
        {
            // Fallback to original if ffmpeg is unavailable or proxy generation fails
        }

        TryDeleteFile(tempProxyPath);
        return asset.FilePath;
    }

    public string GetActiveAssetPath(MediaAsset asset)
    {
        if (!IsProxyEnabled) return asset.FilePath;

        var proxyPath = BuildProxyPath(asset);
        return IsValidProxyFile(proxyPath) ? proxyPath : asset.FilePath;
    }

    public string BuildProxyPath(MediaAsset asset)
    {
        var proxyFileName = $"{Path.GetFileNameWithoutExtension(asset.FilePath)}_proxy_{asset.Id}.mp4";
        return Path.Combine(_proxyCacheDir, proxyFileName);
    }

    /// <summary>
    /// Validates that a cached proxy MP4 exists, is non-empty, and contains intact top-level MP4 boxes
    /// including both 'ftyp' and 'moov' without any box extending past end-of-file.
    /// </summary>
    public static bool IsValidProxyFile(string? proxyPath)
    {
        if (string.IsNullOrWhiteSpace(proxyPath) || !File.Exists(proxyPath))
            return false;

        try
        {
            var info = new FileInfo(proxyPath);
            if (info.Length < 32)
                return false;

            using var fs = new FileStream(proxyPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var br = new BinaryReader(fs);

            bool hasFtyp = false;
            bool hasMoov = false;

            while (fs.Position + 8 <= fs.Length)
            {
                long atomStart = fs.Position;
                uint size = ReadBigEndianUInt32(br);
                byte[] typeBytes = br.ReadBytes(4);
                if (typeBytes.Length < 4)
                    return false;

                string type = Encoding.ASCII.GetString(typeBytes);
                long atomSize;
                if (size == 1)
                {
                    if (fs.Position + 8 > fs.Length)
                        return false;
                    atomSize = (long)ReadBigEndianUInt64(br);
                    if (atomSize < 16)
                        return false;
                }
                else if (size == 0)
                {
                    atomSize = fs.Length - atomStart;
                }
                else
                {
                    atomSize = size;
                }

                if (atomSize < 8 || atomStart + atomSize > fs.Length)
                    return false;

                if (type == "ftyp") hasFtyp = true;
                else if (type == "moov") hasMoov = true;

                fs.Position = atomStart + atomSize;
            }

            return fs.Position == fs.Length && hasFtyp && hasMoov;
        }
        catch
        {
            return false;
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

    private static uint ReadBigEndianUInt32(BinaryReader br)
    {
        var bytes = br.ReadBytes(4);
        if (bytes.Length < 4) return 0;
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static ulong ReadBigEndianUInt64(BinaryReader br)
    {
        var bytes = br.ReadBytes(8);
        if (bytes.Length < 8) return 0;
        return ((ulong)bytes[0] << 56) | ((ulong)bytes[1] << 48) | ((ulong)bytes[2] << 40) | ((ulong)bytes[3] << 32)
             | ((ulong)bytes[4] << 24) | ((ulong)bytes[5] << 16) | ((ulong)bytes[6] << 8) | bytes[7];
    }
}
