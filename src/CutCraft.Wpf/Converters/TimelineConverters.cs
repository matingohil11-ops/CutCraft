using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using CutCraft.Core.Models;

namespace CutCraft.Wpf.Converters;

public class TimeToPixelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is TimeSpan time)
        {
            double scale = 50.0;
            if (parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedScale))
            {
                scale = parsedScale;
            }
            return time.TotalSeconds * scale;
        }
        return 0.0;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is double pixels)
        {
            double scale = 50.0;
            if (parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedScale))
            {
                scale = parsedScale;
            }
            return TimeSpan.FromSeconds(pixels / scale);
        }
        return TimeSpan.Zero;
    }
}

public class DurationToWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is TimeSpan time)
        {
            double scale = 50.0;
            if (parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedScale))
            {
                scale = parsedScale;
            }
            return Math.Max(60.0, time.TotalSeconds * scale);
        }
        return 60.0;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class AssetTypeToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush VideoBrush = new(Color.FromRgb(0x2D, 0x7D, 0x9A));
    private static readonly SolidColorBrush AudioBrush = new(Color.FromRgb(0x2E, 0x8B, 0x57));
    private static readonly SolidColorBrush ImageBrush = new(Color.FromRgb(0x7B, 0x68, 0xEE));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is AssetType type)
        {
            return type switch
            {
                AssetType.Audio => AudioBrush,
                AssetType.Image => ImageBrush,
                _ => VideoBrush
            };
        }
        return VideoBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class AssetTypeToIconConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is AssetType type)
        {
            return type switch
            {
                AssetType.Audio => "🎵",
                AssetType.Image => "🖼",
                _ => "🎬"
            };
        }
        return "🎬";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool b)
        {
            return b ? Visibility.Collapsed : Visibility.Visible;
        }
        return Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is Visibility v)
        {
            return v != Visibility.Visible;
        }
        return false;
    }
}

public class HexToBrushConverter : IValueConverter
{
    private static readonly BrushConverter BrushConv = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                var brush = (Brush?)BrushConv.ConvertFromString(hex);
                if (brush != null) return brush;
            }
            catch
            {
                // Fallback below
            }
        }

        if (parameter is string defaultColor)
        {
            try
            {
                var defBrush = (Brush?)BrushConv.ConvertFromString(defaultColor);
                if (defBrush != null) return defBrush;
            }
            catch { }
        }

        return Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class NullOrEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value == null) return Visibility.Collapsed;
        if (value is string s && string.IsNullOrWhiteSpace(s)) return Visibility.Collapsed;
        return Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class ScaledTimeToPixelConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length >= 2 && values[0] is TimeSpan time && values[1] is double zoom && zoom > 0)
        {
            return Math.Max(0.0, time.TotalSeconds * zoom);
        }
        return 0.0;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class ScaledDurationToWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length >= 2 && values[0] is TimeSpan duration && values[1] is double zoom && zoom > 0)
        {
            return Math.Max(36.0, duration.TotalSeconds * zoom);
        }
        return 60.0;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class TimelineCanvasWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        double zoom = values.Length >= 2 && values[1] is double z && z > 0 ? z : 100.0;
        double seconds = values.Length >= 1 && values[0] is TimeSpan dur ? dur.TotalSeconds : 0.0;
        return Math.Max(900.0, seconds * zoom + 240.0);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class ClipSelectionBrushConverter : IMultiValueConverter
{
    private static readonly SolidColorBrush SelectedBrush = new(Color.FromRgb(0xFF, 0xCC, 0x00));
    private static readonly SolidColorBrush NormalBrush = new(Color.FromRgb(0xFF, 0xFF, 0xFF));

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length >= 2 && values[0] is Clip current && values[1] is Clip selected && ReferenceEquals(current, selected))
        {
            return SelectedBrush;
        }
        return NormalBrush;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class ClipSelectionThicknessConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length >= 2 && values[0] is Clip current && values[1] is Clip selected && ReferenceEquals(current, selected))
        {
            return new Thickness(2.5);
        }
        return new Thickness(1.0);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class VolumeRatioToPercentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is double ratio && double.IsFinite(ratio))
        {
            return Math.Round(Math.Max(0.0, ratio) * 100.0);
        }
        return 0.0;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is double percent && double.IsFinite(percent))
        {
            return Math.Clamp(Math.Round(percent) / 100.0, 0.0, 2.0);
        }
        return Binding.DoNothing;
    }
}

