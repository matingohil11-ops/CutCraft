using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CutCraft.Core.ViewModels;

namespace CutCraft.Avalonia;

public partial class MainWindow : Window
{
    private ProjectViewerViewModel? ViewModel => DataContext as ProjectViewerViewModel;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnWindowKeyDownTunnel, RoutingStrategies.Tunnel);
    }

    private void OnWindowKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        var vm = ViewModel;
        if (vm == null)
        {
            return;
        }

        if (e.Key == Key.O && e.KeyModifiers == KeyModifiers.Control)
        {
            _ = vm.OpenProjectAsync();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.O && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            vm.AnnounceProjectOverview();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
        {
            vm.TogglePlayPause();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && vm.IsProjectOverviewSpeaking)
        {
            vm.StopProjectOverview();
            e.Handled = true;
            return;
        }

        if (IsInsideControl<TextBox>(e.Source))
        {
            return;
        }

        if (e.Key == Key.K && e.KeyModifiers == KeyModifiers.None)
        {
            vm.TogglePlayPause();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && !IsInsideControl<Button>(e.Source))
        {
            vm.TogglePlayPause();
            e.Handled = true;
        }
    }

    private static bool IsInsideControl<T>(object? source) where T : Control
    {
        if (source is not Visual visual)
        {
            return false;
        }

        if (visual is T)
        {
            return true;
        }

        return visual.FindAncestorOfType<T>() != null;
    }
}
