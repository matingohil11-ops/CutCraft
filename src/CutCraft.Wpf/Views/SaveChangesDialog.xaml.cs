using System.Windows;

namespace CutCraft.Wpf.Views;

public enum SaveChangesDecision
{
    Save,
    DontSave,
    Cancel
}

public partial class SaveChangesDialog : Window
{
    public SaveChangesDecision Decision { get; private set; } = SaveChangesDecision.Cancel;

    public SaveChangesDialog(string projectName)
    {
        InitializeComponent();
        var displayName = string.IsNullOrWhiteSpace(projectName) ? "this project" : $"'{projectName}'";
        PromptMessageText.Text = $"You have unsaved changes in {displayName}. Do you want to save them before continuing?";
        Loaded += (_, _) => SaveButton.Focus();
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        Decision = SaveChangesDecision.Save;
        DialogResult = true;
        Close();
    }

    private void DontSaveButton_Click(object sender, RoutedEventArgs e)
    {
        Decision = SaveChangesDecision.DontSave;
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Decision = SaveChangesDecision.Cancel;
        DialogResult = false;
        Close();
    }
}
