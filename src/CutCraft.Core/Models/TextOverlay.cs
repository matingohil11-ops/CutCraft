using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CutCraft.Core.Models;

public enum TitleCardStyle
{
    Custom,
    LowerThird,
    CinematicHeader,
    BoldHeadline,
    Minimalist,
    NeonGlow,
    VintageRetro
}

public enum TextAnimationType
{
    None,
    Fade,
    SlideUp,
    SlideLeft,
    ZoomIn,
    Typewriter
}

public enum OverlayAlignment
{
    Center,
    Left,
    Right
}

public class TextOverlay : ObservableObject
{
    private string _id = Guid.NewGuid().ToString("N");
    private string _text = "Title Text";
    private string? _subtitleText;
    private string _fontName = "Segoe UI";
    private double _fontSize = 48.0;
    private string _colorHex = "#FFFFFFFF";
    private string? _backgroundColorHex;
    private double _positionX = 0.5;
    private double _positionY = 0.5;
    private TimeSpan _startTime = TimeSpan.Zero;
    private TimeSpan _duration = TimeSpan.FromSeconds(4.0);
    private TitleCardStyle _style = TitleCardStyle.Custom;
    private TextAnimationType _animation = TextAnimationType.Fade;
    private double _animationDuration = 0.6;
    private OverlayAlignment _alignment = OverlayAlignment.Center;
    private bool _isBold;
    private bool _isItalic;
    private string? _borderColorHex;
    private int _borderWidth;
    private string? _shadowColorHex;
    private int _shadowDepth;
    private int _boxPadding = 12;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string Text { get => _text; set => SetProperty(ref _text, value); }
    public string? SubtitleText { get => _subtitleText; set => SetProperty(ref _subtitleText, value); }
    public string FontName { get => _fontName; set => SetProperty(ref _fontName, value); }
    public double FontSize { get => _fontSize; set => SetProperty(ref _fontSize, value); }
    public string ColorHex { get => _colorHex; set => SetProperty(ref _colorHex, value); }
    public string? BackgroundColorHex { get => _backgroundColorHex; set => SetProperty(ref _backgroundColorHex, value); }
    public double PositionX { get => _positionX; set => SetProperty(ref _positionX, value); } // Normalized (0.0 to 1.0)
    public double PositionY { get => _positionY; set => SetProperty(ref _positionY, value); } // Normalized (0.0 to 1.0)

    public TimeSpan StartTime
    {
        get => _startTime;
        set
        {
            if (SetProperty(ref _startTime, value))
            {
                OnPropertyChanged(nameof(EndTime));
            }
        }
    }

    public TimeSpan Duration
    {
        get => _duration;
        set
        {
            if (SetProperty(ref _duration, value))
            {
                OnPropertyChanged(nameof(EndTime));
            }
        }
    }

    // Styling & Presentation
    public TitleCardStyle Style { get => _style; set => SetProperty(ref _style, value); }
    public TextAnimationType Animation { get => _animation; set => SetProperty(ref _animation, value); }
    public double AnimationDuration { get => _animationDuration; set => SetProperty(ref _animationDuration, value); }
    public OverlayAlignment Alignment { get => _alignment; set => SetProperty(ref _alignment, value); }
    public bool IsBold { get => _isBold; set => SetProperty(ref _isBold, value); }
    public bool IsItalic { get => _isItalic; set => SetProperty(ref _isItalic, value); }
    public string? BorderColorHex { get => _borderColorHex; set => SetProperty(ref _borderColorHex, value); }
    public int BorderWidth { get => _borderWidth; set => SetProperty(ref _borderWidth, value); }
    public string? ShadowColorHex { get => _shadowColorHex; set => SetProperty(ref _shadowColorHex, value); }
    public int ShadowDepth { get => _shadowDepth; set => SetProperty(ref _shadowDepth, value); }
    public int BoxPadding { get => _boxPadding; set => SetProperty(ref _boxPadding, value); }

    [JsonIgnore]
    public TimeSpan EndTime => StartTime + Duration;

    public TextOverlay Clone()
    {
        return new TextOverlay
        {
            Id = Guid.NewGuid().ToString("N"),
            Text = Text,
            SubtitleText = SubtitleText,
            FontName = FontName,
            FontSize = FontSize,
            ColorHex = ColorHex,
            BackgroundColorHex = BackgroundColorHex,
            PositionX = PositionX,
            PositionY = PositionY,
            StartTime = StartTime,
            Duration = Duration,
            Style = Style,
            Animation = Animation,
            AnimationDuration = AnimationDuration,
            Alignment = Alignment,
            IsBold = IsBold,
            IsItalic = IsItalic,
            BorderColorHex = BorderColorHex,
            BorderWidth = BorderWidth,
            ShadowColorHex = ShadowColorHex,
            ShadowDepth = ShadowDepth,
            BoxPadding = BoxPadding
        };
    }

    public override string ToString() => Text ?? string.Empty;
}

public static class TitleCardPresets
{
    public static TextOverlay CreateLowerThird(string title = "Presenter Name", string subtitle = "Title / Designation", TimeSpan? start = null, TimeSpan? duration = null)
    {
        return new TextOverlay
        {
            Text = title,
            SubtitleText = subtitle,
            FontName = "Segoe UI",
            FontSize = 36.0,
            ColorHex = "#FFFFFFFF",
            BackgroundColorHex = "#CC111827", // Translucent slate dark
            PositionX = 0.08,
            PositionY = 0.80,
            StartTime = start ?? TimeSpan.Zero,
            Duration = duration ?? TimeSpan.FromSeconds(5.0),
            Style = TitleCardStyle.LowerThird,
            Animation = TextAnimationType.SlideUp,
            AnimationDuration = 0.5,
            Alignment = OverlayAlignment.Left,
            IsBold = true,
            BorderColorHex = "#FF00BCF9", // Cyan accent bar
            BorderWidth = 4,
            BoxPadding = 14
        };
    }

    public static TextOverlay CreateCinematicHeader(string title = "EPISODE TITLE", TimeSpan? start = null, TimeSpan? duration = null)
    {
        return new TextOverlay
        {
            Text = title.ToUpperInvariant(),
            SubtitleText = null,
            FontName = "Georgia",
            FontSize = 62.0,
            ColorHex = "#FFF5E6C8", // Warm champagne gold
            BackgroundColorHex = null,
            PositionX = 0.5,
            PositionY = 0.45,
            StartTime = start ?? TimeSpan.Zero,
            Duration = duration ?? TimeSpan.FromSeconds(4.5),
            Style = TitleCardStyle.CinematicHeader,
            Animation = TextAnimationType.Fade,
            AnimationDuration = 1.0,
            Alignment = OverlayAlignment.Center,
            IsBold = false,
            IsItalic = false,
            ShadowColorHex = "#AA000000",
            ShadowDepth = 3
        };
    }

    public static TextOverlay CreateBoldHeadline(string title = "BREAKING HIGHLIGHT", TimeSpan? start = null, TimeSpan? duration = null)
    {
        return new TextOverlay
        {
            Text = title.ToUpperInvariant(),
            SubtitleText = null,
            FontName = "Impact",
            FontSize = 56.0,
            ColorHex = "#FFFFFFFF",
            BackgroundColorHex = "#EE0F172A",
            PositionX = 0.5,
            PositionY = 0.5,
            StartTime = start ?? TimeSpan.Zero,
            Duration = duration ?? TimeSpan.FromSeconds(4.0),
            Style = TitleCardStyle.BoldHeadline,
            Animation = TextAnimationType.ZoomIn,
            AnimationDuration = 0.4,
            Alignment = OverlayAlignment.Center,
            IsBold = true,
            BorderColorHex = "#FFFFCC00", // Yellow highlight border
            BorderWidth = 3,
            BoxPadding = 16
        };
    }

    public static TextOverlay CreateMinimalist(string title = "Chapter One: The Beginning", TimeSpan? start = null, TimeSpan? duration = null)
    {
        return new TextOverlay
        {
            Text = title,
            SubtitleText = null,
            FontName = "Segoe UI",
            FontSize = 38.0,
            ColorHex = "#FFF1F5F9",
            BackgroundColorHex = null,
            PositionX = 0.5,
            PositionY = 0.85,
            StartTime = start ?? TimeSpan.Zero,
            Duration = duration ?? TimeSpan.FromSeconds(3.5),
            Style = TitleCardStyle.Minimalist,
            Animation = TextAnimationType.Fade,
            AnimationDuration = 0.6,
            Alignment = OverlayAlignment.Center,
            IsBold = false,
            ShadowColorHex = "#CC000000",
            ShadowDepth = 2
        };
    }

    public static TextOverlay CreateNeonGlow(string title = "CYBER SOUNDS", TimeSpan? start = null, TimeSpan? duration = null)
    {
        return new TextOverlay
        {
            Text = title,
            SubtitleText = null,
            FontName = "Consolas",
            FontSize = 52.0,
            ColorHex = "#FF00F0FF", // Bright Neon Cyan
            BackgroundColorHex = "#DD050814",
            PositionX = 0.5,
            PositionY = 0.46,
            StartTime = start ?? TimeSpan.Zero,
            Duration = duration ?? TimeSpan.FromSeconds(4.0),
            Style = TitleCardStyle.NeonGlow,
            Animation = TextAnimationType.Fade,
            AnimationDuration = 0.5,
            Alignment = OverlayAlignment.Center,
            IsBold = true,
            BorderColorHex = "#FFFF007F", // Neon Magenta glow border
            BorderWidth = 3,
            ShadowColorHex = "#FF00F0FF",
            ShadowDepth = 4,
            BoxPadding = 14
        };
    }

    public static TextOverlay CreateVintageRetro(string title = "Classic Chronicles", TimeSpan? start = null, TimeSpan? duration = null)
    {
        return new TextOverlay
        {
            Text = title,
            SubtitleText = null,
            FontName = "Times New Roman",
            FontSize = 48.0,
            ColorHex = "#FFFFE0B2", // Warm amber
            BackgroundColorHex = "#CC2B1B17", // Vintage dark sepia
            PositionX = 0.5,
            PositionY = 0.5,
            StartTime = start ?? TimeSpan.Zero,
            Duration = duration ?? TimeSpan.FromSeconds(4.0),
            Style = TitleCardStyle.VintageRetro,
            Animation = TextAnimationType.Fade,
            AnimationDuration = 0.8,
            Alignment = OverlayAlignment.Center,
            IsBold = false,
            IsItalic = true,
            BorderColorHex = "#FFB8860B", // Dark golden rod
            BorderWidth = 2,
            BoxPadding = 12
        };
    }
}
