using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CutCraft.Core.Accessibility;
using CutCraft.Core.ViewModels;

namespace CutCraft.Avalonia;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindow = new MainWindow();
            var viewModel = new ProjectViewerViewModel(
                speechService: NoOpSpeechService.Instance,
                playbackTimer: new AvaloniaPlaybackTimer(),
                filePicker: new AvaloniaProjectFilePicker(mainWindow));

            mainWindow.DataContext = viewModel;
            mainWindow.Closed += (_, _) => viewModel.Dispose();
            desktop.MainWindow = mainWindow;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
