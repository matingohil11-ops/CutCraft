using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CutCraft.Core.Diagnostics;
using CutCraft.Core.Updates;

namespace CutCraft.Wpf;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        CrashLogger.Initialize();

        // ── Windows 10 minimum version guard ────────────────────────────────────
        // Require Windows 10 1809 (build 17763) or later.
        // Windows 7 / 8 / early Windows 10 builds lack required WMF APIs.
        var osVersion = Environment.OSVersion.Version;
        if (osVersion.Major < 10 || (osVersion.Major == 10 && osVersion.Build < 17763))
        {
            MessageBox.Show(
                $"CutCraft requires Windows 10 version 1809 (build 17763) or later.\n\n" +
                $"Your Windows version: {osVersion}\n\n" +
                $"Please update Windows to run CutCraft.",
                "CutCraft — Unsupported Windows Version",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        // ── Hardware rendering tier diagnostics ──────────────────────────────────
        // Tier 0 = software only, Tier 1 = partial HW, Tier 2 = full HW
        // Force Default (hardware-accelerated) rendering mode — prevents WPF falling
        // back to software renderer on Windows 10/11 with certain GPU drivers.
        RenderOptions.ProcessRenderMode = RenderMode.Default;

        int renderingTier = RenderCapability.Tier >> 16;
        CrashLogger.LogInfo($"WPF Rendering Tier: {renderingTier} (0=SW, 1=Partial HW, 2=Full HW)");
        CrashLogger.LogInfo($"OS Version: {osVersion}");
        CrashLogger.LogInfo($"CutCraft v{UpdateManager.CurrentVersionString} starting...");

        // ── Global exception handlers ────────────────────────────────────────────
        DispatcherUnhandledException += (s, args) =>
        {
            CrashLogger.LogError("Dispatcher unhandled exception caught", args.Exception);
            MessageBox.Show(
                $"CutCraft encountered an unexpected issue:\n\n{args.Exception.Message}\n\nThe application will attempt to keep your project safe.",
                "CutCraft Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                CrashLogger.LogError("AppDomain unhandled exception caught", ex);
            }
        };
    }
}
