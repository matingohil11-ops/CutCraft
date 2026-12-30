using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace CutCraft.Wpf.Views;

public partial class ToolsSetupWindow : Window
{
    private int _lastAnnouncedMilestone = -1;

    public ToolsSetupWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => RaiseNotification("Setting up CutCraft media tools. One-time setup in progress.");
    }

    public void UpdateProgress(double percent, string status)
    {
        var clamped = Math.Clamp(percent, 0.0, 100.0);
        SetupProgressBar.Value = clamped;
        StatusTextBlock.Text = status;
        AutomationProperties.SetName(StatusTextBlock, status);

        int milestone = (int)(clamped / 25.0) * 25;
        if (milestone > _lastAnnouncedMilestone && milestone is 25 or 50 or 75 or 100)
        {
            _lastAnnouncedMilestone = milestone;
            RaiseNotification(milestone == 100
                ? "Media tools setup complete. Opening CutCraft."
                : $"Media tools setup {milestone} percent complete.");
        }
    }

    private void RaiseNotification(string message)
    {
        try
        {
            var peer = UIElementAutomationPeer.FromElement(this)
                       ?? UIElementAutomationPeer.CreatePeerForElement(this);
            peer?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted,
                AutomationNotificationProcessing.ImportantMostRecent,
                message,
                "CutCraftToolsSetup");
        }
        catch { }
    }
}
