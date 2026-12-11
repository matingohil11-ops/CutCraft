using System.Windows;
using CutCraft.Core.Accessibility;
using CutCraft.Core.Models;
using CutCraft.Media.Export;
using Microsoft.Win32;

namespace CutCraft.Wpf.Views;

public partial class RelinkMediaDialog : Window
{
    private readonly Project _project;
    private readonly TimelineAccessibilityNotifier? _notifier;

    public RelinkMediaDialog(Project project, TimelineAccessibilityNotifier? notifier = null)
    {
        InitializeComponent();
        _project = project;
        _notifier = notifier;
        RefreshMissingList();
        Loaded += (_, _) => PickFolderButton.Focus();
    }

    private void RefreshMissingList()
    {
        var missing = FFmpegFilterGraphBuilder.FindMissingMedia(_project);
        MissingFilesList.ItemsSource = missing.Select(m =>
            $"Clip '{m.ClipName}' ({m.TrackName}) — Missing file: {(string.IsNullOrWhiteSpace(m.AssetPath) ? "(empty path)" : m.AssetPath)}").ToList();

        if (missing.Count == 0)
        {
            SummaryTextBlock.Text = "All missing media files have been relinked. You can continue exporting.";
            ContinueExportButton.IsEnabled = true;
            ContinueExportButton.Focus();
        }
        else
        {
            SummaryTextBlock.Text = $"{missing.Count} clip(s) reference missing media files. Choose a folder to search by filename and relink them:";
            ContinueExportButton.IsEnabled = false;
        }
    }

    private void PickFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var folderDialog = new OpenFolderDialog
        {
            Title = "Select Folder Containing Missing Media Files"
        };

        if (folderDialog.ShowDialog(this) == true)
        {
            var result = MediaRelinkService.RelinkFromFolder(_project, folderDialog.FolderName);
            RefreshMissingList();

            var status = result.RemainingMissingCount == 0
                ? $"Relinked {result.RelinkedClipCount} clip(s). All media files found."
                : $"Relinked {result.RelinkedClipCount} clip(s). {result.RemainingMissingCount} clip(s) still missing.";

            StatusTextBlock.Text = status;
            _notifier?.Announce(status);
        }
    }

    private void ContinueExportButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
