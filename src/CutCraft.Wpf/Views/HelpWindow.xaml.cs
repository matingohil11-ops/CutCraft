using System.Windows;
using System.Windows.Input;
using CutCraft.Core.Accessibility;

namespace CutCraft.Wpf.Views;

/// <summary>
/// Accessible Help window (opened with F1 or the Help menu).
/// Keyboard-only friendly: focus lands on the help text when it opens,
/// Escape closes it, and the owner restores focus when it closes.
/// </summary>
public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();
        HelpTextBox.Text = HelpContent.BuildPlainText();
        Loaded += HelpWindow_Loaded;
    }

    private void HelpWindow_Loaded(object sender, RoutedEventArgs e)
    {
        HelpTextBox.Focus();
        HelpTextBox.CaretIndex = 0;
    }
}
