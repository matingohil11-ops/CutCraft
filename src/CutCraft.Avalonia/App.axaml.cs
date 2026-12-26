using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CutCraft.Core.Accessibility;
using CutCraft.Core.ViewModels;
using CutCraft.Media.Playback;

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
                speechService: PlatformSpeechServiceFactory.Create(),
                audioPlayer: new LibVlcAudioPlayer(),
                filePicker: new AvaloniaProjectFilePicker(mainWindow),
                uiDispatcher: action => Dispatcher.UIThread.Post(action));

            mainWindow.DataContext = viewModel;
            mainWindow.Opened += (_, _) => viewModel.ReportStartupSpeechBackend();
            mainWindow.Closed += (_, _) => viewModel.Dispose();
            desktop.MainWindow = mainWindow;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
