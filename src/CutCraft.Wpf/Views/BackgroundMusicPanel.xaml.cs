using System.Windows;
using System.Windows.Controls;

namespace CutCraft.Wpf.Views;

public partial class BackgroundMusicPanel : UserControl
{
    public BackgroundMusicPanel()
    {
        InitializeComponent();
    }

    private void ImportBackgroundMusicButton_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow mainWindow)
        {
            mainWindow.ImportBackgroundMusicFromPanel();
        }
    }
}
