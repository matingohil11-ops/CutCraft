using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CutCraft.Core.Accessibility;

namespace CutCraft.Wpf.Views;

/// <summary>
/// Accessible Help window (opened with F1 or the Help menu).
/// Keyboard-only friendly: focus lands on the help list when it opens,
/// Escape closes it, and the owner restores focus when it closes.
/// </summary>
public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();
        HelpList.ItemsSource = HelpContent.BuildLines();
        HelpList.SelectedIndex = 0;
        CloseButton.Click += (_, _) => Close();
        Loaded += (_, _) => FocusHelpList();
        Activated += (_, _) => FocusHelpList();
    }

    /// <summary>
    /// Puts keyboard focus on the help list (and its selected item once realized) when the
    /// window opens. Leaves focus alone if the user has already moved it to another control
    /// in this window (for example the Close button).
    /// </summary>
    private void FocusHelpList()
    {
        var focused = Keyboard.FocusedElement;
        if (focused != null && focused != this && !HelpList.IsKeyboardFocusWithin)
            return;

        if (focused is ListBoxItem)
            return;

        var index = HelpList.SelectedIndex >= 0 ? HelpList.SelectedIndex : 0;
        if (HelpList.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem item && item.Focus())
            return;

        HelpList.Focus();

        // Item containers can still be unrealized while Loaded runs; retry once input is idle.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            var currentFocus = Keyboard.FocusedElement;
            if (currentFocus != null && currentFocus != this && !HelpList.IsKeyboardFocusWithin)
                return;

            if (currentFocus is ListBoxItem)
                return;

            var currentIndex = HelpList.SelectedIndex >= 0 ? HelpList.SelectedIndex : 0;
            if (HelpList.ItemContainerGenerator.ContainerFromIndex(currentIndex) is ListBoxItem realized && realized.Focus())
                return;

            HelpList.Focus();
        }));
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }
}
