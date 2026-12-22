using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace CutCraft.Wpf.Controls;

/// <summary>
/// A Grid that exposes an AutomationPeer so AutomationProperties.Name and HelpText
/// are announced by screen readers (such as NVDA) when Focusable="True".
/// </summary>
public class AccessibleGrid : Grid
{
    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new AccessibleContainerAutomationPeer(this);
    }
}

/// <summary>
/// A Border that exposes an AutomationPeer so AutomationProperties.Name and HelpText
/// are announced by screen readers (such as NVDA) when Focusable="True".
/// </summary>
public class AccessibleBorder : Border
{
    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new AccessibleContainerAutomationPeer(this);
    }
}

internal sealed class AccessibleContainerAutomationPeer : FrameworkElementAutomationPeer
{
    public AccessibleContainerAutomationPeer(FrameworkElement owner) : base(owner)
    {
    }

    protected override AutomationControlType GetAutomationControlTypeCore()
    {
        return AutomationControlType.Group;
    }

    protected override string GetClassNameCore()
    {
        return Owner.GetType().Name;
    }

    protected override bool IsControlElementCore()
    {
        return true;
    }

    protected override bool IsContentElementCore()
    {
        return true;
    }
}

/// <summary>
/// An ItemsControl that exposes a List AutomationPeer so AutomationProperties.Name
/// and HelpText are announced by screen readers (such as NVDA) when it has focus.
/// </summary>
public class AccessibleItemsControl : ItemsControl
{
    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new AccessibleItemsControlAutomationPeer(this);
    }
}

internal sealed class AccessibleItemsControlAutomationPeer : FrameworkElementAutomationPeer
{
    public AccessibleItemsControlAutomationPeer(ItemsControl owner) : base(owner)
    {
    }

    protected override AutomationControlType GetAutomationControlTypeCore()
    {
        return AutomationControlType.List;
    }

    protected override string GetClassNameCore()
    {
        return Owner.GetType().Name;
    }

    protected override bool IsControlElementCore()
    {
        return true;
    }

    protected override bool IsContentElementCore()
    {
        return true;
    }
}

/// <summary>
/// A Slider whose AutomationPeer exposes a ValuePattern reporting the current value
/// as a percentage string (e.g. "100 percent") so screen readers announce it cleanly
/// instead of a bare number.
/// </summary>
public class PercentageSlider : Slider
{
    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new PercentageSliderAutomationPeer(this);
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);

        if (UIElementAutomationPeer.FromElement(this) is PercentageSliderAutomationPeer peer)
        {
            peer.RaisePercentageValueChanged(oldValue, newValue);
        }
    }
}

internal sealed class PercentageSliderAutomationPeer : SliderAutomationPeer, IValueProvider
{
    public PercentageSliderAutomationPeer(PercentageSlider owner) : base(owner)
    {
    }

    public override object GetPattern(PatternInterface patternInterface)
    {
        if (patternInterface == PatternInterface.Value)
        {
            return this;
        }
        return base.GetPattern(patternInterface);
    }

    public bool IsReadOnly => !Owner.IsEnabled;

    public string Value => FormatPercent(((Slider)Owner).Value);

    public void SetValue(string value)
    {
        if (IsReadOnly)
        {
            throw new ElementNotEnabledException();
        }

        if (string.IsNullOrWhiteSpace(value)) return;
        var cleaned = value.Replace("percent", "", StringComparison.OrdinalIgnoreCase)
                           .Replace("%", "", StringComparison.Ordinal)
                           .Trim();
        if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.CurrentCulture, out double parsed) ||
            double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
        {
            var slider = (Slider)Owner;
            slider.Value = Math.Clamp(parsed, slider.Minimum, slider.Maximum);
        }
    }

    internal void RaisePercentageValueChanged(double oldValue, double newValue)
    {
        var oldText = FormatPercent(oldValue);
        var newText = FormatPercent(newValue);
        if (!string.Equals(oldText, newText, StringComparison.Ordinal))
        {
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, oldText, newText);
        }
    }

    private static string FormatPercent(double value)
    {
        return $"{Math.Round(value):0} percent";
    }
}
