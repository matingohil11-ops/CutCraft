using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CutCraft.Core.Models;

public class Clip : ObservableObject
{
    private string _id = Guid.NewGuid().ToString("N");
    private string _name = "Untitled Clip";
    private string _assetId = string.Empty;
    private string _assetPath = string.Empty;
    private AssetType _type = AssetType.Video;
    private TimeSpan _inPoint = TimeSpan.Zero;
    private TimeSpan _outPoint = TimeSpan.FromSeconds(10);
    private TimeSpan _timelineStart = TimeSpan.Zero;
    private double _speed = 1.0;
    private double _volume = 1.0;
    private bool _isMuted;
    private double _opacity = 1.0;
    private double _positionX;
    private double _positionY;
    private double _scale = 1.0;
    private ObservableCollection<ClipEffect> _effects = new();
    private Transition? _transitionIn;
    private Transition? _transitionOut;
    private double _audioFadeIn;
    private double _audioFadeOut;
    private int _rotation;
    private bool _flipHorizontal;
    private bool _flipVertical;
    private PanZoomType _panZoom = PanZoomType.None;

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

    public AssetType Type
    {
        get => _type;
        set => SetProperty(ref _type, value);
    }

    /// <summary>
    /// Start point inside the source asset.
    /// </summary>
    public TimeSpan InPoint
    {
        get => _inPoint;
        set
        {
            if (SetProperty(ref _inPoint, value))
            {
                OnPropertyChanged(nameof(TimelineDuration));
                OnPropertyChanged(nameof(TimelineEnd));
            }
        }
    }

    /// <summary>
    /// End point inside the source asset.
    /// </summary>
    public TimeSpan OutPoint
    {
        get => _outPoint;
        set
        {
            if (SetProperty(ref _outPoint, value))
            {
                OnPropertyChanged(nameof(TimelineDuration));
                OnPropertyChanged(nameof(TimelineEnd));
            }
        }
    }

    /// <summary>
    /// Time where this clip starts on the timeline track.
    /// </summary>
    public TimeSpan TimelineStart
    {
        get => _timelineStart;
        set
        {
            if (SetProperty(ref _timelineStart, value))
            {
                OnPropertyChanged(nameof(TimelineEnd));
            }
        }
    }

    /// <summary>
    /// Playback speed multiplier (1.0 = normal, 0.5 = 2x slow motion, 2.0 = 2x speed).
    /// </summary>
    public double Speed
    {
        get => _speed;
        set
        {
            if (SetProperty(ref _speed, value))
            {
                OnPropertyChanged(nameof(TimelineDuration));
                OnPropertyChanged(nameof(TimelineEnd));
            }
        }
    }

    /// <summary>
    /// Duration of the clip on the timeline considering speed.
    /// </summary>
    [JsonIgnore]
    public TimeSpan TimelineDuration
    {
        get
        {
            var rawDuration = OutPoint - InPoint;
            if (rawDuration <= TimeSpan.Zero) return TimeSpan.FromMilliseconds(100);
            var safeSpeed = Math.Max(0.1, Speed);
            return TimeSpan.FromSeconds(rawDuration.TotalSeconds / safeSpeed);
        }
    }

    [JsonIgnore]
    public TimeSpan TimelineEnd => TimelineStart + TimelineDuration;

    /// <summary>
    /// Volume multiplier (1.0 = 100%, 0.0 = muted).
    /// </summary>
    public double Volume
    {
        get => _volume;
        set => SetProperty(ref _volume, value);
    }

    public bool IsMuted
    {
        get => _isMuted;
        set => SetProperty(ref _isMuted, value);
    }

    public double Opacity
    {
        get => _opacity;
        set => SetProperty(ref _opacity, value);
    }

    // PiP / Overlay positioning
    public double PositionX
    {
        get => _positionX;
        set => SetProperty(ref _positionX, value);
    }

    public double PositionY
    {
        get => _positionY;
        set => SetProperty(ref _positionY, value);
    }

    public double Scale
    {
        get => _scale;
        set => SetProperty(ref _scale, value);
    }

    public ObservableCollection<ClipEffect> Effects
    {
        get => _effects;
        set => SetProperty(ref _effects, value ?? new ObservableCollection<ClipEffect>());
    }

    public Transition? TransitionIn
    {
        get => _transitionIn;
        set => SetProperty(ref _transitionIn, value);
    }

    public Transition? TransitionOut
    {
        get => _transitionOut;
        set => SetProperty(ref _transitionOut, value);
    }

    // Phase 8: Audio Fade In & Fade Out
    public double AudioFadeIn
    {
        get => _audioFadeIn;
        set => SetProperty(ref _audioFadeIn, value);
    }

    public double AudioFadeOut
    {
        get => _audioFadeOut;
        set => SetProperty(ref _audioFadeOut, value);
    }

    // Phase 9: Clip Transformations & Orientation
    public int Rotation
    {
        get => _rotation;
        set => SetProperty(ref _rotation, value);
    }

    public bool FlipHorizontal
    {
        get => _flipHorizontal;
        set => SetProperty(ref _flipHorizontal, value);
    }

    public bool FlipVertical
    {
        get => _flipVertical;
        set => SetProperty(ref _flipVertical, value);
    }

    public PanZoomType PanZoom
    {
        get => _panZoom;
        set => SetProperty(ref _panZoom, value);
    }

    public Clip Clone()
    {
        return new Clip
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = this.Name,
            AssetId = this.AssetId,
            AssetPath = this.AssetPath,
            Type = this.Type,
            InPoint = this.InPoint,
            OutPoint = this.OutPoint,
            TimelineStart = this.TimelineStart,
            Speed = this.Speed,
            Volume = this.Volume,
            IsMuted = this.IsMuted,
            Opacity = this.Opacity,
            PositionX = this.PositionX,
            PositionY = this.PositionY,
            Scale = this.Scale,
            AudioFadeIn = this.AudioFadeIn,
            AudioFadeOut = this.AudioFadeOut,
            Rotation = this.Rotation,
            FlipHorizontal = this.FlipHorizontal,
            FlipVertical = this.FlipVertical,
            PanZoom = this.PanZoom,
            Effects = new ObservableCollection<ClipEffect>(this.Effects.Select(e => new ClipEffect(e.Type, e.Parameters))),
            TransitionIn = this.TransitionIn != null ? new Transition { Type = this.TransitionIn.Type, Duration = this.TransitionIn.Duration } : null,
            TransitionOut = this.TransitionOut != null ? new Transition { Type = this.TransitionOut.Type, Duration = this.TransitionOut.Duration } : null
        };
    }
}
