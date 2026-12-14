using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace StreamsPlayer.App;

// SP-0050: the header's rare and mode-conditional actions live in one named menu. Nothing here
// re-implements a behaviour - every entry is wired to the handler its former header button used.
public partial class MainWindow
{
    private void OperationsButton_Click(object sender, RoutedEventArgs e)
    {
        if (OperationsButton.ContextMenu is not { } menu)
        {
            return;
        }

        BuildOperationsMenu(menu);
        menu.PlacementTarget = OperationsButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OperationsButton_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (OperationsButton.ContextMenu is { } menu)
        {
            BuildOperationsMenu(menu);
        }
    }

    /// <summary>
    /// Rebuilt on every open rather than mounted once and kept in sync. That is what lets the
    /// always-on-top check mark read the live window state and the preview-refresh entry appear only in
    /// grid mode, without a single subscription to keep correct.
    /// </summary>
    private void BuildOperationsMenu(ContextMenu menu)
    {
        menu.Items.Clear();

        var alwaysOnTop = new MenuItem
        {
            Header = LocalizationService.Get("AlwaysOnTop"),
            IsCheckable = true,
            IsChecked = Topmost,
            ToolTip = LocalizationService.Get("MainAlwaysOnTopName")
        };
        AutomationProperties.SetName(alwaysOnTop, LocalizationService.Get("MainAlwaysOnTopName"));
        alwaysOnTop.Click += AlwaysOnTopMenuItem_Click;
        menu.Items.Add(alwaysOnTop);

        if (CanRefreshPreviews)
        {
            menu.Items.Add(BuildEntry("RefreshPreviews", "RefreshPreviewsTip", "RefreshPreviewsName", RefreshPreviewsButton_Click));
        }

        // SP-0086: a playback action, so it leads the entries below it, which are catalog and window
        // actions. Unconditional unlike RefreshPreviews above - there is no mode in which it is
        // meaningless, and an empty catalog is answered by a status line rather than a missing entry.
        menu.Items.Add(BuildEntry("RandomStation", "RandomStationTip", "RandomStationTip", PlayRandomStationMenuItem_Click));

        menu.Items.Add(BuildEntry("HistoryOpen", "HistoryTip", "HistoryTip", HistoryButton_Click));
        menu.Items.Add(BuildEntry("AddStreamPlain", "AddStreamTip", "AddStreamTip", AddButton_Click));
        menu.Items.Add(BuildEntry("PasteChannelPlain", "PasteChannelTip", "PasteChannelTip", PasteChannelButton_Click));
        // SP-0188: the operations menu opens the unified settings window on the Library page.
        menu.Items.Add(BuildEntry("LibrarySettings", "LibrarySettingsTip", "LibrarySettingsTip", LibrarySettingsMenuItem_Click));

        // The catalog refresh keeps the emphasis it had as a header button: last, fenced off, and the
        // only entry allowed to carry the accent. It is the one action a first-time user is looking for.
        menu.Items.Add(new Separator());
        var refresh = BuildEntry("UpdateCatalogPlain", "UpdateCatalogTip", "UpdateCatalogTip", RefreshButton_Click);
        refresh.SetResourceReference(FrameworkElement.StyleProperty, "AccentMenuItem");
        menu.Items.Add(refresh);
    }

    // Like Settings, not gated on the state load: PersistAsync already discards writes until the load has
    // finished, and the log report inside is exactly what a user whose load failed is told to send.
    private void LibrarySettingsMenuItem_Click(object sender, RoutedEventArgs e) =>
        OpenSettings(1);

    private static MenuItem BuildEntry(string headerKey, string tooltipKey, string nameKey, RoutedEventHandler handler)
    {
        var item = new MenuItem
        {
            Header = LocalizationService.Get(headerKey),
            ToolTip = LocalizationService.Get(tooltipKey)
        };
        AutomationProperties.SetName(item, LocalizationService.Get(nameKey));
        item.Click += handler;
        return item;
    }

    /// <summary>
    /// The markup guard the header checkbox carried - disabled until the state load finished - is gone
    /// with the checkbox, so the guard has to live here. A click before the load must not write a
    /// preference derived from an empty state, and the entry must not be left showing a state the window
    /// does not have.
    /// </summary>
    private async void AlwaysOnTopMenuItem_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item)
            {
                return;
            }

            if (!_preferencesLoaded)
            {
                item.IsChecked = Topmost;
                return;
            }

            Topmost = item.IsChecked;
            var topmost = Topmost;
            await PersistAsync(state => state.MainWindowTopmost == topmost
                ? state : state with { MainWindowTopmost = topmost });
            Topmost = (_stateCommitter?.Requested ?? _state).MainWindowTopmost;
            item.IsChecked = Topmost;
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(AlwaysOnTopMenuItem_Click), exception);
        }
    }

    private void GuideFind_Click(object sender, RoutedEventArgs e) => GuideHelp.Open(this, GuideSection.Find);
}
