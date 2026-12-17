using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CutCraft.Core.Models;

/// <summary>
/// Preset fade durations for project background music.
/// </summary>
public enum BackgroundMusicFadeSpeed
{
    VerySlow,
    Slow,
    Medium,
    Fast
}

/// <summary>
/// Project-level background music track that plays underneath the whole project,
/// independent of individual video or audio clips.
/// </summary>
public class BackgroundMusic : ObservableObject
{
    public const double VerySlowFadeSeconds = 6.0;
    public const double SlowFadeSeconds = 3.0;
    public const double MediumFadeSeconds = 1.5;
    public const double FastFadeSeconds = 0.5;

    public static double FadeSpeedToSeconds(BackgroundMusicFadeSpeed speed) => speed switch
    {
        BackgroundMusicFadeSpeed.VerySlow => VerySlowFadeSeconds,
        BackgroundMusicFadeSpeed.Slow => SlowFadeSeconds,
        BackgroundMusicFadeSpeed.Medium => MediumFadeSeconds,
        BackgroundMusicFadeSpeed.Fast => FastFadeSeconds,
        _ => MediumFadeSeconds
    };

    public static string FadeSpeedToDisplayName(BackgroundMusicFadeSpeed speed) => speed switch
    {
        BackgroundMusicFadeSpeed.VerySlow => "Very Slow",
        BackgroundMusicFadeSpeed.Slow => "Slow",
        BackgroundMusicFadeSpeed.Medium => "Medium",
        BackgroundMusicFadeSpeed.Fast => "Fast",
        _ => "Medium"
    };

    public static BackgroundMusicFadeSpeed SecondsToFadeSpeed(double seconds)
    {
        if (seconds >= 4.5) return BackgroundMusicFadeSpeed.VerySlow;
        if (seconds >= 2.25) return BackgroundMusicFadeSpeed.Slow;
        if (seconds >= 1.0) return BackgroundMusicFadeSpeed.Medium;
        return BackgroundMusicFadeSpeed.Fast;
    }

    public static BackgroundMusicFadeSpeed NextFadeSpeed(BackgroundMusicFadeSpeed current) => current switch
    {
        BackgroundMusicFadeSpeed.VerySlow => BackgroundMusicFadeSpeed.Slow,
        BackgroundMusicFadeSpeed.Slow => BackgroundMusicFadeSpeed.Medium,
        BackgroundMusicFadeSpeed.Medium => BackgroundMusicFadeSpeed.Fast,
        BackgroundMusicFadeSpeed.Fast => BackgroundMusicFadeSpeed.VerySlow,
        _ => BackgroundMusicFadeSpeed.VerySlow
    };
    private string _id = Guid.NewGuid().ToString("N");
    private string _name = string.Empty;
    private string _assetId = string.Empty;
    private string _assetPath = string.Empty;
    private TimeSpan _sourceDuration = TimeSpan.Zero;
    private TimeSpan _inPoint = TimeSpan.Zero;
    private TimeSpan _outPoint = TimeSpan.FromSeconds(10);
    private TimeSpan _timelineStart = TimeSpan.Zero;
    private double _volume = 1.0;
    private bool _isMuted;
    private double _fadeInSeconds;
    private double _fadeOutSeconds;

    public string Id
    {
        get => _id;
        set => SetProperty(ref _id, value);
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string AssetId
    {
        get => _assetId;
        set => SetProperty(ref _assetId, value);
    }

    public string AssetPath
    {
        get => _assetPath;
        set => SetProperty(ref _assetPath, value);
    }

    /// <summary>
    /// Full duration of the source audio file, or TimeSpan.Zero if unknown.
    /// </summary>
    public TimeSpan SourceDuration
    {
        get => _sourceDuration;
        set => SetProperty(ref _sourceDuration, value);
    }

    /// <summary>
    /// Start point inside the source audio file.
    /// </summary>
    public TimeSpan InPoint
    {
        get => _inPoint;
        set
        {
            var clamped = value < TimeSpan.Zero ? TimeSpan.Zero : value;
            if (SetProperty(ref _inPoint, clamped))
            {
                OnPropertyChanged(nameof(TimelineDuration));
                OnPropertyChanged(nameof(TimelineEnd));
            }
        }
    }

    /// <summary>
    /// End point inside the source audio file.
    /// </summary>
    public TimeSpan OutPoint
    {
        get => _outPoint;
        set
        {
            var clamped = value < TimeSpan.Zero ? TimeSpan.Zero : value;
            if (SetProperty(ref _outPoint, clamped))
            {
                OnPropertyChanged(nameof(TimelineDuration));
                OnPropertyChanged(nameof(TimelineEnd));
            }
        }
    }

    /// <summary>
    /// Timeline position where background music begins (defaults to 00:00:00;00).
    /// </summary>
    public TimeSpan TimelineStart
    {
        get => _timelineStart;
        set
        {
            var clamped = value < TimeSpan.Zero ? TimeSpan.Zero : value;
            if (SetProperty(ref _timelineStart, clamped))
            {
                OnPropertyChanged(nameof(TimelineEnd));
            }
        }
    }

    /// <summary>
    /// Volume multiplier for background music (0.0 to 1.0), separate from clip audio.
    /// </summary>
    public double Volume
    {
        get => _volume;
        set => SetProperty(ref _volume, Math.Clamp(value, 0.0, 1.0));
    }

    public bool IsMuted
    {
        get => _isMuted;
        set => SetProperty(ref _isMuted, value);
    }

    /// <summary>
    /// Fade-in duration in seconds at the start of the background music.
    /// </summary>
    public double FadeInSeconds
    {
        get => _fadeInSeconds;
        set => SetProperty(ref _fadeInSeconds, Math.Max(0.0, value));
    }

    /// <summary>
    /// Fade-out duration in seconds at the end of the background music.
    /// </summary>
    public double FadeOutSeconds
    {
        get => _fadeOutSeconds;
        set => SetProperty(ref _fadeOutSeconds, Math.Max(0.0, value));
    }

    [JsonIgnore]
    public TimeSpan TimelineDuration
    {
        get
        {
            var raw = OutPoint - InPoint;
            return raw > TimeSpan.Zero ? raw : TimeSpan.FromMilliseconds(100);
        }
    }

    [JsonIgnore]
    public TimeSpan TimelineEnd => TimelineStart + TimelineDuration;

    public BackgroundMusic Clone()
    {
        return new BackgroundMusic
        {
            Id = Id,
            Name = Name,
            AssetId = AssetId,
            AssetPath = AssetPath,
            SourceDuration = SourceDuration,
            InPoint = InPoint,
            OutPoint = OutPoint,
            TimelineStart = TimelineStart,
            Volume = Volume,
            IsMuted = IsMuted,
            FadeInSeconds = FadeInSeconds,
            FadeOutSeconds = FadeOutSeconds
        };
    }
}
