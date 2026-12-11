using System.Windows;
using CutCraft.Core.Serialization;

namespace CutCraft.Wpf.Views;

public partial class AutosaveRecoveryDialog : Window
{
    public bool ShouldRestore { get; private set; }

    public AutosaveRecoveryDialog(AutosaveRecoveryInfo info)
    {
        InitializeComponent();
        var name = string.IsNullOrWhiteSpace(info.Metadata.ProjectName) ? "Untitled Project" : info.Metadata.ProjectName;
        var localTime = info.Metadata.SavedAtUtc.ToLocalTime().ToString("g");
        RecoveryMessageText.Text =
            $"CutCraft did not close cleanly during the previous session. An autosaved copy of '{name}' from {localTime} was found. Would you like to restore it?";
        Loaded += (_, _) => RestoreButton.Focus();
    }

    private void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        ShouldRestore = true;
        DialogResult = true;
        Close();
    }

    private void DiscardButton_Click(object sender, RoutedEventArgs e)
    {
        ShouldRestore = false;
        DialogResult = false;
        Close();
    }
}
