using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CutCraft.Core.Models;

public enum TrackType
{
    Video,
    Overlay,
    Audio,
    Caption
}

public class Track : ObservableObject
{
    private string _name = "Track";
    private bool _isMuted;
    private bool _isLocked;
    private double _volume = 1.0;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public TrackType Type { get; set; } = TrackType.Video;
    public int Order { get; set; } = 0;

    public bool IsMuted
    {
        get => _isMuted;
        set => SetProperty(ref _isMuted, value);
    }

    public bool IsLocked
    {
        get => _isLocked;
        set => SetProperty(ref _isLocked, value);
    }

    public double Volume
    {
        get => _volume;
        set => SetProperty(ref _volume, value);
    }

    public ObservableCollection<Clip> Clips { get; set; } = new();

    [JsonIgnore]
    public TimeSpan Duration
    {
        get
        {
            if (Clips.Count == 0) return TimeSpan.Zero;
            return Clips.Max(c => c.TimelineEnd);
        }
    }
}
