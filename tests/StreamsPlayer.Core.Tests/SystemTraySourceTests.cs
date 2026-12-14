using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0398: source-level guard tests for the Windows notification-area icon lifecycle,
/// popup suppression while hidden, close-button exit preservation, and Settings wiring.
/// </summary>
public sealed class SystemTraySourceTests
{
    private static AppSourceFile Source(string name) => Assert.Single(AppSourceFile.LoadAll(name));

    [Fact]
    public void TrayIcon_is_removed_on_close_closework_and_fatal_termination()
    {
        Assert.Contains("DisposeTrayIcon();", Source("MainWindow.ResumePlayback.cs").Masked, StringComparison.Ordinal);
        Assert.Contains("DisposeTrayIcon();", Source("MainWindow.Previews.cs").Masked, StringComparison.Ordinal);
        Assert.Contains("_mainWindow?.DisposeTrayIcon();", Source("App.xaml.cs").Masked, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_Closing_never_cancels_exit_for_tray()
    {
        var closing = Source("MainWindow.ResumePlayback.cs").Masked;

        Assert.DoesNotContain("e.Cancel = true", closing, StringComparison.Ordinal);
    }

    [Fact]
    public void SystemTrayIcon_recovers_on_TaskbarCreated_and_deletes_icon_on_dispose()
    {
        var tray = Source("SystemTrayIcon.cs");

        Assert.Contains("\"TaskbarCreated\"", tray.Text, StringComparison.Ordinal);
        Assert.Contains("Shell_NotifyIcon(NimDelete", tray.Masked, StringComparison.Ordinal);
        Assert.Contains("DestroyIcon(", tray.Masked, StringComparison.Ordinal);
        Assert.Contains("DestroyMenu(", tray.Masked, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_SystemTray_guards_hide_on_active_icon_and_clamps_on_restore()
    {
        var tray = Source("MainWindow.SystemTray.cs").Masked;

        Assert.Contains("_trayIcon is { IsActive: true }", tray, StringComparison.Ordinal);
        Assert.Contains("EnsureCatalogOnActiveDisplay();", tray, StringComparison.Ordinal);
        Assert.Contains("ScreenPlacement.Fit(", tray, StringComparison.Ordinal);
    }

    [Fact]
    public void Hidden_catalog_suppresses_modal_alerts_and_defers_catalog_dialogs()
    {
        Assert.Contains("if (IsCatalogHidden)", Source("MainWindow.xaml.cs").Masked, StringComparison.Ordinal);
        Assert.Contains("else if (IsCatalogHidden)", Source("MainWindow.xaml.cs").Masked, StringComparison.Ordinal);
        Assert.Contains("if (IsCatalogHidden)", Source("MainWindow.Launch.cs").Masked, StringComparison.Ordinal);
        Assert.Contains("if (!IsCatalogHidden)", Source("MainWindow.CompactPanel.cs").Masked, StringComparison.Ordinal);
    }

    [Fact]
    public void General_settings_wires_MinimizeToTray_with_help_anchor_and_keywords()
    {
        var general = Source("KitSettingsGeneralPage.cs").Text;
        Assert.Contains("\"general.minimize-to-tray\"", general, StringComparison.Ordinal);
        Assert.Contains("\"e-minimize-to-tray\"", general, StringComparison.Ordinal);
        Assert.Contains("ApplyMinimizeToTrayFromSettingsAsync", general, StringComparison.Ordinal);

        var shell = Source("KitSettingsShell.cs").Text;
        Assert.Contains("\"MinimizeToTray\"", shell, StringComparison.Ordinal);
        Assert.Contains("\"MinimizeToTrayHint\"", shell, StringComparison.Ordinal);
    }

    [Fact]
    public void Tray_menu_contains_all_required_radio_and_window_controls()
    {
        var tray = Source("MainWindow.SystemTray.cs").Text;
        foreach (var key in new[]
        {
            "TrayMenuStopRadio",
            "TrayMenuResumeRadio",
            "PrevStationTip",
            "NextStationTip",
            "RandomStation",
            "Mute",
            "SleepTimer",
            "TrayMenuShowCatalog",
            "TrayMenuQuit"
        })
        {
            Assert.Contains($"\"{key}\"", tray, StringComparison.Ordinal);
        }

        Assert.Matches(new Regex(@"\bUpdateTrayTooltip\s*\("), Source("MainWindow.Localization.cs").Masked);
        Assert.Matches(new Regex(@"\bUpdateTrayTooltip\s*\("), Source("MainWindow.SystemMedia.cs").Masked);
    }
}
