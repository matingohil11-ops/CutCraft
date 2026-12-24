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
        Loaded += ExportWindow_Loaded;
        UpdatePresetUi(announceMismatch: false);
    }

    private void ExportWindow_Loaded(object sender, RoutedEventArgs e)
    {
        UpdatePresetUi(announceMismatch: true);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Replace(" ", "_").Trim('_');
        return string.IsNullOrWhiteSpace(cleaned) ? "cutcraft" : cleaned;
    }

    private string GetSelectedPresetTag()
    {
        return (PresetComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "match";
    }

    private ExportQuality GetSelectedQuality()
    {
        var tag = (QualityComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "high";
        return tag switch
        {
            "draft" => ExportQuality.Draft,
            "standard" => ExportQuality.Standard,
            _ => ExportQuality.High
        };
    }

    private void ApplyPresetToSettings(string selectedTag, ExportSettings settings)
    {
        switch (selectedTag)
        {
            case "1080p":
                settings.Resolution = ExportResolution.Fhd1080p;
                settings.VideoBitrateKbps = 9000;
                break;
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
                settings.Resolution = ExportResolution.MatchSource;
                break;
        }
    }

    private void UpdateControlStatesForPreset(string selectedTag)
    {
        if (MatchSourceFrameRateCheckBox == null || QualityComboBox == null) return;

        bool isAudioOnly = selectedTag == "mp3";
        bool isGif = selectedTag == "gif";

        MatchSourceFrameRateCheckBox.IsEnabled = !_isExporting && !isAudioOnly;
        QualityComboBox.IsEnabled = !_isExporting && !isAudioOnly && !isGif;
        if (FitPadRadioButton != null) FitPadRadioButton.IsEnabled = !_isExporting && !isAudioOnly;
        if (FitCropRadioButton != null) FitCropRadioButton.IsEnabled = !_isExporting && !isAudioOnly;
        if (NormalizeAudioCheckBox != null) NormalizeAudioCheckBox.IsEnabled = !_isExporting && !isGif;
        if (AudioDuckingCheckBox != null) AudioDuckingCheckBox.IsEnabled = !_isExporting && !isGif;
    }

    private void UpdatePresetUi(bool announceMismatch)
    {
        if (OutputPathTextBox == null || FormatInfoTextBlock == null || AspectMismatchPanel == null) return;

        var selectedTag = GetSelectedPresetTag();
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

        var tempSettings = new ExportSettings();
        ApplyPresetToSettings(selectedTag, tempSettings);
        var (targetWidth, targetHeight) = tempSettings.GetDimensions(_project);
        var firstVideoAsset = ExportSettings.FindFirstVideoAsset(_project);
        var matchFps = MatchSourceFrameRateCheckBox?.IsChecked == true;
        var displayFps = matchFps && firstVideoAsset != null && firstVideoAsset.FrameRate > 0
            ? firstVideoAsset.FrameRate
            : 30.0;

        if (selectedTag == "gif")
        {
            OutputPathTextBox.Text = Path.Combine(dir, $"{baseName}.gif");
            FormatInfoTextBlock.Text = $"Format: Animated GIF ({targetWidth}x{targetHeight}, {displayFps:0.##} fps, No Audio)";
        }
        else if (selectedTag == "mp3")
        {
            OutputPathTextBox.Text = Path.Combine(dir, $"{baseName}.mp3");
            FormatInfoTextBlock.Text = "Format: MP3 Audio Only (192 kbps)";
        }
        else
        {
            OutputPathTextBox.Text = Path.Combine(dir, $"{baseName}.mp4");
            var label = selectedTag == "match" ? "Match source" : $"{targetWidth}x{targetHeight}";
            FormatInfoTextBlock.Text = $"Format: MP4 ({label}: {targetWidth}x{targetHeight}, {displayFps:0.##} fps, H.264 CRF + AAC Stereo Audio)";
        }

        UpdateControlStatesForPreset(selectedTag);

        bool shouldCheckMismatch = selectedTag != "mp3" && selectedTag != "match" && firstVideoAsset != null;
        if (shouldCheckMismatch && ExportSettings.HasAspectMismatch(firstVideoAsset!.Width, firstVideoAsset.Height, targetWidth, targetHeight))
        {
            var msg = $"Aspect ratio mismatch: source is {firstVideoAsset.Width}x{firstVideoAsset.Height}, preset is {targetWidth}x{targetHeight}. Choose Fit (black bars) or Fill (crop).";
            AspectMismatchTextBlock.Text = msg;
            AspectMismatchPanel.Visibility = Visibility.Visible;
            if (announceMismatch)
            {
                _notifier?.Announce(msg);
            }
        }
        else
        {
            AspectMismatchPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedTag = GetSelectedPresetTag();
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
        UpdatePresetUi(announceMismatch: IsLoaded);
    }

    private void MatchSourceFrameRateCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        UpdatePresetUi(announceMismatch: false);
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

        var matchSourceFps = MatchSourceFrameRateCheckBox.IsChecked == true;
        var firstVideoAsset = ExportSettings.FindFirstVideoAsset(_project);
        var exportFrameRate = matchSourceFps && firstVideoAsset != null && firstVideoAsset.FrameRate > 0
            ? firstVideoAsset.FrameRate
            : 30.0;

        var selectedTag = GetSelectedPresetTag();
        var settings = new ExportSettings
        {
            OutputPath = outputPath,
            Quality = GetSelectedQuality(),
            MatchSourceFrameRate = matchSourceFps,
            FrameRate = exportFrameRate,
            FitMode = AspectMismatchPanel.Visibility == Visibility.Visible && FitCropRadioButton.IsChecked == true
                ? ExportFitMode.Crop
                : ExportFitMode.Pad,
            NormalizeAudio = NormalizeAudioCheckBox.IsChecked == true,
            EnableAudioDucking = AudioDuckingCheckBox.IsChecked == true
        };

        ApplyPresetToSettings(selectedTag, settings);

        _exportCts = new CancellationTokenSource();
        _isExporting = true;
        StartExportButton.IsEnabled = false;
        BrowseButton.IsEnabled = false;
        PresetComboBox.IsEnabled = false;
        UpdateControlStatesForPreset(selectedTag);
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
            UpdateControlStatesForPreset(GetSelectedPresetTag());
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
