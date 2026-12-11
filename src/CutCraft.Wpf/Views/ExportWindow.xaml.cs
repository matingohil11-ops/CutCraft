using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using CutCraft.Core.Accessibility;
using CutCraft.Core.Models;
using CutCraft.Media.Export;
using Microsoft.Win32;

namespace CutCraft.Wpf.Views;

public partial class ExportWindow : Window
{
    private readonly Project _project;
    private readonly IMediaExporter _exporter = new FFmpegProcessExporter();
    private readonly TimelineAccessibilityNotifier? _notifier;
    private CancellationTokenSource? _exportCts;
    private bool _isExporting;

    public ExportWindow(Project project, TimelineAccessibilityNotifier? notifier = null)
    {
        InitializeComponent();
        _project = project;
        _notifier = notifier;

        var safeName = SanitizeFileName(project.Name);
        var defaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            $"{safeName}_export.mp4");

        OutputPathTextBox.Text = defaultPath;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Replace(" ", "_").Trim('_');
        return string.IsNullOrWhiteSpace(cleaned) ? "cutcraft" : cleaned;
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedTag = (PresetComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "1080p";
        var (filter, defaultExt) = selectedTag switch
        {
            "gif" => ("Animated GIF (*.gif)|*.gif|All files (*.*)|*.*", ".gif"),
            "mp3" => ("MP3 Audio (*.mp3)|*.mp3|All files (*.*)|*.*", ".mp3"),
            _ => ("MP4 Video (*.mp4)|*.mp4|All files (*.*)|*.*", ".mp4")
        };

        var currentFile = Path.GetFileName(OutputPathTextBox.Text);
        if (string.IsNullOrWhiteSpace(currentFile))
        {
            currentFile = $"cutcraft_export{defaultExt}";
        }

        var sfd = new SaveFileDialog
        {
            Filter = filter,
            FileName = currentFile,
            DefaultExt = defaultExt
        };

        if (sfd.ShowDialog() == true)
        {
            OutputPathTextBox.Text = sfd.FileName;
        }
    }

    private void PresetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (OutputPathTextBox == null || FormatInfoTextBlock == null) return;

        var selectedTag = (PresetComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "1080p";
        var currentPath = OutputPathTextBox.Text;
        var dir = Path.GetDirectoryName(currentPath);
        if (string.IsNullOrWhiteSpace(dir))
        {
            dir = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        }
        var baseName = Path.GetFileNameWithoutExtension(currentPath);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = $"{SanitizeFileName(_project.Name)}_export";
        }

        if (selectedTag == "gif")
        {
            OutputPathTextBox.Text = Path.Combine(dir, $"{baseName}.gif");
            FormatInfoTextBlock.Text = "Format: High-Quality Animated GIF (No Audio)";
        }
        else if (selectedTag == "mp3")
        {
            OutputPathTextBox.Text = Path.Combine(dir, $"{baseName}.mp3");
            FormatInfoTextBlock.Text = "Format: MP3 Audio Only (192 kbps)";
        }
        else
        {
            OutputPathTextBox.Text = Path.Combine(dir, $"{baseName}.mp4");
            FormatInfoTextBlock.Text = "Format: MP4 (H.264 Video + AAC Stereo Audio)";
        }
    }

    private async void StartExportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isExporting) return;

        var outputPath = OutputPathTextBox.Text;
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            MessageBox.Show(this, "Please choose a valid output destination file.", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Verify all media files exist before building the FFmpeg command
        var missing = FFmpegFilterGraphBuilder.FindMissingMedia(_project);
        if (missing.Count > 0)
        {
            var missingMessage = MissingMediaException.BuildMessage(missing);
            StatusTextBlock.Text = "Export stopped: missing media files.";
            _notifier?.Announce(missingMessage);

            var relinkDialog = new RelinkMediaDialog(_project, _notifier)
            {
                Owner = this
            };
            var relinkConfirmed = relinkDialog.ShowDialog();
            var remaining = FFmpegFilterGraphBuilder.FindMissingMedia(_project);
            if (relinkConfirmed != true || remaining.Count > 0)
            {
                if (remaining.Count > 0)
                {
                    var stillMissingMsg = $"Export stopped. {remaining.Count} missing media file(s) remain.";
                    StatusTextBlock.Text = stillMissingMsg;
                    _notifier?.Announce(stillMissingMsg);
                }
                return;
            }
        }

        var settings = new ExportSettings
        {
            OutputPath = outputPath,
            Quality = ExportQuality.High,
            FrameRate = _project.FrameRate,
            NormalizeAudio = NormalizeAudioCheckBox.IsChecked == true,
            EnableAudioDucking = AudioDuckingCheckBox.IsChecked == true
        };

        var selectedTag = (PresetComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "1080p";
        switch (selectedTag)
        {
            case "4k":
                settings.Resolution = ExportResolution.Uhd4k;
                settings.VideoBitrateKbps = 24000;
                break;
            case "720p":
                settings.Resolution = ExportResolution.Hd720p;
                settings.VideoBitrateKbps = 4500;
                break;
            case "vertical":
                settings.Resolution = ExportResolution.VerticalShorts;
                settings.VideoBitrateKbps = 8000;
                break;
            case "square":
                settings.Resolution = ExportResolution.Square;
                settings.VideoBitrateKbps = 7000;
                break;
            case "gif":
                settings.Format = ExportFormat.Gif;
                settings.Resolution = ExportResolution.Hd720p;
                break;
            case "mp3":
                settings.Format = ExportFormat.AudioOnlyMp3;
                settings.AudioBitrateKbps = 192;
                break;
            default:
                settings.Resolution = ExportResolution.Fhd1080p;
                settings.VideoBitrateKbps = 9000;
                break;
        }

        _exportCts = new CancellationTokenSource();
        _isExporting = true;
        StartExportButton.IsEnabled = false;
        BrowseButton.IsEnabled = false;
        PresetComboBox.IsEnabled = false;
        CancelButton.Content = "Cancel Export";
        AutomationProperties.SetName(CancelButton, "Cancel export");
        ExportProgressBar.Value = 0;
        StatusTextBlock.Text = "Rendering & encoding video with FFmpeg...";
        _notifier?.Announce($"Exporting to {Path.GetFileName(outputPath)}...");

        var progress = new Progress<double>(p =>
        {
            ExportProgressBar.Value = p * 100;
            StatusTextBlock.Text = $"Exporting: {Math.Round(p * 100)}%";
        });

        try
        {
            var result = await _exporter.ExportProjectAsync(_project, settings, progress, _exportCts.Token);

            if (result.WasCancelled)
            {
                ExportProgressBar.Value = 0;
                StatusTextBlock.Text = "Export cancelled.";
                _notifier?.Announce("Export cancelled.");
            }
            else if (result.Success)
            {
                StatusTextBlock.Text = "Export completed successfully!";
                _notifier?.Announce($"Export completed successfully. Saved to {Path.GetFileName(result.OutputFilePath)}.");
                MessageBox.Show(this, $"Video export succeeded!\n\nFile saved to:\n{result.OutputFilePath}", "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
                Close();
            }
            else
            {
                StatusTextBlock.Text = "Export encountered an error.";
                _notifier?.Announce($"Export failed: {result.ErrorMessage}");
                MessageBox.Show(this, $"Export failed:\n{result.ErrorMessage}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        finally
        {
            _isExporting = false;
            _exportCts.Dispose();
            _exportCts = null;
            StartExportButton.IsEnabled = true;
            BrowseButton.IsEnabled = true;
            PresetComboBox.IsEnabled = true;
            CancelButton.IsEnabled = true;
            CancelButton.Content = "Close";
            AutomationProperties.SetName(CancelButton, "Close export window");
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isExporting && _exportCts != null)
        {
            CancelButton.IsEnabled = false;
            StatusTextBlock.Text = "Cancelling export...";
            _exportCts.Cancel();
            return;
        }

        Close();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CancelButton_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_isExporting && _exportCts != null && !_exportCts.IsCancellationRequested)
        {
            _exportCts.Cancel();
        }
        base.OnClosing(e);
    }
}
