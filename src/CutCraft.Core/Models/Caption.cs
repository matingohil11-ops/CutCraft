using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CutCraft.Core.Models;

public enum CaptionStylePreset
{
    Default,
    YellowCinema,
    HighContrastWhite,
    BoxedDark,
    TopHeader
}

public class CaptionItem : ObservableObject
{
    private string _id = Guid.NewGuid().ToString("N");
    private int _index = 1;
    private TimeSpan _startTime = TimeSpan.Zero;
    private TimeSpan _endTime = TimeSpan.FromSeconds(3);
    private string _text = string.Empty;
    private string? _speaker;
    private CaptionStylePreset _stylePreset = CaptionStylePreset.Default;
    private bool _hasOverlapWarning;

    public string Id
    {
        get => _id;
        set => SetProperty(ref _id, value);
    }

    public int Index
    {
        get => _index;
        set => SetProperty(ref _index, value);
    }

    public TimeSpan StartTime
    {
        get => _startTime;
        set
        {
            if (SetProperty(ref _startTime, value))
            {
                OnPropertyChanged(nameof(Duration));
                OnPropertyChanged(nameof(CharactersPerSecond));
                OnPropertyChanged(nameof(HasReadingSpeedWarning));
            }
        }
    }

    public TimeSpan EndTime
    {
        get => _endTime;
        set
        {
            if (SetProperty(ref _endTime, value))
            {
                OnPropertyChanged(nameof(Duration));
                OnPropertyChanged(nameof(CharactersPerSecond));
                OnPropertyChanged(nameof(HasReadingSpeedWarning));
            }
        }
    }

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value))
            {
                OnPropertyChanged(nameof(CharactersPerSecond));
                OnPropertyChanged(nameof(HasReadingSpeedWarning));
            }
        }
    }

    public string? Speaker
    {
        get => _speaker;
        set => SetProperty(ref _speaker, value);
    }

    public CaptionStylePreset StylePreset
    {
        get => _stylePreset;
        set => SetProperty(ref _stylePreset, value);
    }

    [JsonIgnore]
    public TimeSpan Duration => EndTime > StartTime ? EndTime - StartTime : TimeSpan.Zero;

    [JsonIgnore]
    public double CharactersPerSecond => Duration.TotalSeconds > 0.05
        ? (Text?.Length ?? 0) / Duration.TotalSeconds
        : 0.0;

    [JsonIgnore]
    public bool HasReadingSpeedWarning => CharactersPerSecond > 26.0;

    [JsonIgnore]
    public bool HasOverlapWarning
    {
        get => _hasOverlapWarning;
        set => SetProperty(ref _hasOverlapWarning, value);
    }

    public CaptionItem() { }

    public CaptionItem(int index, TimeSpan start, TimeSpan end, string text, string? speaker = null, CaptionStylePreset style = CaptionStylePreset.Default)
    {
        Index = index;
        StartTime = start;
        EndTime = end;
        Text = text;
        Speaker = speaker;
        StylePreset = style;
    }

    public CaptionItem Clone()
    {
        return new CaptionItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Index = Index,
            StartTime = StartTime,
            EndTime = EndTime,
            Text = Text,
            Speaker = Speaker,
            StylePreset = StylePreset
        };
    }

    public override string ToString() => Text ?? string.Empty;
}
