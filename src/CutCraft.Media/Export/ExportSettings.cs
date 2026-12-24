using CutCraft.Core.Models;

namespace CutCraft.Media.Export;

public enum ExportResolution
{
    MatchSource,
    Hd720p,
    Fhd1080p,
    Uhd4k,
    VerticalShorts, // 1080x1920 (9:16)
    Square          // 1080x1080 (1:1)
}

public enum ExportFormat
{
    Mp4,
    Gif,
    AudioOnlyMp3
}

public enum ExportQuality
{
    Draft,
    Standard,
    High
}

public enum ExportFitMode
{
    Pad,
    Crop
}

public class ExportSettings
{
    private ExportQuality _quality = ExportQuality.High;

    public string OutputPath { get; set; } = string.Empty;
    public ExportResolution Resolution { get; set; } = ExportResolution.MatchSource;
    public ExportFormat Format { get; set; } = ExportFormat.Mp4;

    public ExportQuality Quality
    {
        get => _quality;
        set
        {
            _quality = value;
            Crf = GetCrfForQuality(value);
        }
    }

    public int Crf { get; set; } = 18;
    public ExportFitMode FitMode { get; set; } = ExportFitMode.Pad;
    public bool MatchSourceFrameRate { get; set; } = true;
    public int CustomWidth { get; set; } = 1920;
    public int CustomHeight { get; set; } = 1080;
    public double FrameRate { get; set; } = 30.0;
    public string VideoCodec { get; set; } = "libx264";
    public string AudioCodec { get; set; } = "aac";
    public int VideoBitrateKbps { get; set; } = 8000;
    public int AudioBitrateKbps { get; set; } = 192;
    public string Preset { get; set; } = "medium"; // ultrafast, fast, medium, slow

    // Phase 8: Audio Normalization & Ducking
    public bool NormalizeAudio { get; set; } = false;
    public bool EnableAudioDucking { get; set; } = false;
    public double DuckingAttenuation { get; set; } = 0.25;

    public static int GetCrfForQuality(ExportQuality quality) => quality switch
    {
        ExportQuality.Draft => 26,
        ExportQuality.Standard => 20,
        ExportQuality.High => 18,
        _ => 18
    };

    public static int GetSuggestedBitrateKbps(int width, int height)
    {
        long pixels = (long)Math.Max(0, width) * Math.Max(0, height);
        if (pixels >= 3840L * 2160 * 0.8) return 24000;
        if (pixels >= 1920L * 1080 * 0.8) return 9000;
        if (pixels >= 1080L * 1080 * 0.8) return 7000;
        return 4500;
    }

    public static MediaAsset? FindFirstVideoAsset(Project? project)
    {
        if (project == null) return null;

        var firstClip = project.Tracks
            .Where(t => t.Type == TrackType.Video && !t.IsMuted)
            .OrderBy(t => t.Order)
            .SelectMany(t => t.Clips.Where(c => c.Type == AssetType.Video).OrderBy(c => c.TimelineStart))
            .FirstOrDefault();

        if (firstClip == null) return null;

        return project.MediaLibrary.FirstOrDefault(a =>
            (!string.IsNullOrEmpty(firstClip.AssetId) && a.Id == firstClip.AssetId) ||
            (!string.IsNullOrEmpty(firstClip.AssetPath) && string.Equals(a.FilePath, firstClip.AssetPath, StringComparison.OrdinalIgnoreCase)));
    }

    public static bool HasAspectMismatch(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight, double tolerance = 0.01)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || targetWidth <= 0 || targetHeight <= 0)
            return false;

        double sourceAspect = (double)sourceWidth / sourceHeight;
        double targetAspect = (double)targetWidth / targetHeight;
        return Math.Abs(sourceAspect - targetAspect) / targetAspect > tolerance;
    }

    public (int width, int height) GetDimensions(Project? project = null)
    {
        return Resolution switch
        {
            ExportResolution.MatchSource => ResolveMatchSourceDimensions(project),
            ExportResolution.Hd720p => (1280, 720),
            ExportResolution.Fhd1080p => (1920, 1080),
            ExportResolution.Uhd4k => (3840, 2160),
            ExportResolution.VerticalShorts => (1080, 1920),
            ExportResolution.Square => (1080, 1080),
            _ => (CustomWidth > 0 ? CustomWidth : 1920, CustomHeight > 0 ? CustomHeight : 1080)
        };
    }

    private (int width, int height) ResolveMatchSourceDimensions(Project? project)
    {
        var asset = FindFirstVideoAsset(project);
        if (asset != null && asset.Width > 0 && asset.Height > 0)
            return (asset.Width, asset.Height);

        if (project != null && project.CanvasWidth > 0 && project.CanvasHeight > 0)
            return (project.CanvasWidth, project.CanvasHeight);

        return (CustomWidth > 0 ? CustomWidth : 1920, CustomHeight > 0 ? CustomHeight : 1080);
    }
}

public class ExportResult
{
    public bool Success { get; set; }
    public bool WasCancelled { get; set; }
    public string OutputFilePath { get; set; } = string.Empty;
    public TimeSpan Duration { get; set; }
    public long FileSizeBytes { get; set; }
    public string? ErrorMessage { get; set; }
}
