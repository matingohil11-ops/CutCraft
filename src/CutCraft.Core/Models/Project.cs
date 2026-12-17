using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CutCraft.Core.Models;

public class Project : ObservableObject
{
    private bool _isDirty;
    private BackgroundMusic? _backgroundMusic;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled Project";
    public int SchemaVersion { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public bool IsDirty
    {
        get => _isDirty;
        set => SetProperty(ref _isDirty, value);
    }

    // Video canvas properties
    public int CanvasWidth { get; set; } = 1920;
    public int CanvasHeight { get; set; } = 1080;
    public double FrameRate { get; set; } = 30.0;

    // Audio master properties
    public int AudioSampleRate { get; set; } = 48000;
    public int AudioChannels { get; set; } = 2;
    public double MasterVolume { get; set; } = 1.0;
    public bool IsMasterMuted { get; set; } = false;

    public ObservableCollection<MediaAsset> MediaLibrary { get; set; } = new();
    public ObservableCollection<Track> Tracks { get; set; } = new();
    public ObservableCollection<TextOverlay> Overlays { get; set; } = new();
    public ObservableCollection<CaptionItem> Captions { get; set; } = new();
    public ObservableCollection<TimelineMarker> Markers { get; set; } = new();

    /// <summary>
    /// Optional single project-wide background music file that plays underneath the entire project.
    /// </summary>
    public BackgroundMusic? BackgroundMusic
    {
        get => _backgroundMusic;
        set
        {
            if (SetProperty(ref _backgroundMusic, value))
            {
                OnPropertyChanged(nameof(Duration));
            }
        }
    }

    /// <summary>
    /// Duration of timeline tracks, overlays, and captions (excluding background music).
    /// </summary>
    [JsonIgnore]
    public TimeSpan ContentDuration
    {
        get
        {
            var maxTrack = Tracks.Count > 0 ? Tracks.Max(t => t.Duration) : TimeSpan.Zero;
            var maxOverlay = Overlays.Count > 0 ? Overlays.Max(o => o.StartTime + o.Duration) : TimeSpan.Zero;
            var maxCaption = Captions.Count > 0 ? Captions.Max(c => c.EndTime) : TimeSpan.Zero;
            var maxVal = maxTrack > maxOverlay ? maxTrack : maxOverlay;
            return maxVal > maxCaption ? maxVal : maxCaption;
        }
    }

    [JsonIgnore]
    public TimeSpan Duration
    {
        get
        {
            var content = ContentDuration;
            if (content > TimeSpan.Zero) return content;
            return BackgroundMusic?.TimelineEnd ?? TimeSpan.Zero;
        }
    }

    public void NotifyDurationChanged()
    {
        OnPropertyChanged(nameof(Duration));
    }

    public static Project CreateDefault(string name = "New Video Project")
    {
        var project = new Project
        {
            Name = name,
            CanvasWidth = 1920,
            CanvasHeight = 1080,
            FrameRate = 30.0
        };

        // Standard Movie Maker default layout:
        // Track 0: Main Video Track
        project.Tracks.Add(new Track
        {
            Name = "Video 1",
            Type = TrackType.Video,
            Order = 0
        });

        // Track 1: Music / Audio Track
        project.Tracks.Add(new Track
        {
            Name = "Audio / Music",
            Type = TrackType.Audio,
            Order = 1
        });

        return project;
    }
}
