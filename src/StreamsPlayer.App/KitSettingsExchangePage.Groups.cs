using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0364: External control, STANDARD settings, Google Drive, guest accounts, and custom WPF row
/// factories for the <c>Sza.UiKit 0.6.0</c> Exchange page.
/// </summary>
internal static partial class KitSettingsExchangePage
{
    private static SettingGroup BuildRemoteGroup(KitSettingsSession session) =>
        KitSettingsSession.Group(
            "exchange.external-control",
            LocalizationService.Get("RemoteControlTitle"),
            session.AsyncBoolRow(
                "exchange.remote.listening",
                LocalizationService.Get("RemoteListening"),
                LocalizationService.Get("RemoteListeningNote"),
                () => session.IsRemoteListening,
                session.SetRemoteListeningAsync,
                helpAnchor: "e-remote-entry",
                enabledWhen: () => session.CanToggleRemoteListening),
            KitSettingsSession.ActionRow(
                "exchange.remote.open",
                LocalizationService.Get("RemoteOpen"),
                description: null,
                [
                    KitSettingsSession.Command(
                        "exchange.remote.open.run",
                        LocalizationService.Get("RemoteOpen"),
                        _ =>
                        {
                            session.OpenExternalControl();
                            return Task.CompletedTask;
                        },
                        glyph: "nav.open-external",
                        helpAnchor: "e-remote-entry")
                ],
                helpAnchor: "e-remote-entry"));

    private static SettingGroup BuildStandardSettingsGroup(KitSettingsSession session)
    {
        var group = KitSettingsSession.Group(
            "exchange.settings",
            LocalizationService.Get("ExchangeSettingsTitle"),
            KitSettingsSession.BoolRow(
                "exchange.settings.appearance",
                LocalizationService.Get("ExchangeSettingsGroupAppearance"),
                description: null,
                () => session.ExchangeSettingsAppearance,
                value => session.ExchangeSettingsAppearance = value,
                helpAnchor: "e-exchange-settings-groups",
                enabledWhen: () => !session.IsExchangeSettingsBusy,
                disabledReason: () => LocalizationService.Get("ExchangeBusy"),
                visibleWhen: () => session.Exchange.CanExchangeSettings),
            KitSettingsSession.BoolRow(
                "exchange.settings.playback",
                LocalizationService.Get("ExchangeSettingsGroupPlayback"),
                description: null,
                () => session.ExchangeSettingsPlayback,
                value => session.ExchangeSettingsPlayback = value,
                helpAnchor: "e-exchange-settings-groups",
                enabledWhen: () => !session.IsExchangeSettingsBusy,
                disabledReason: () => LocalizationService.Get("ExchangeBusy"),
                visibleWhen: () => session.Exchange.CanExchangeSettings),
            KitSettingsSession.BoolRow(
                "exchange.settings.interface",
                LocalizationService.Get("ExchangeSettingsGroupInterface"),
                description: null,
                () => session.ExchangeSettingsInterface,
                value => session.ExchangeSettingsInterface = value,
                helpAnchor: "e-exchange-settings-groups",
                enabledWhen: () => !session.IsExchangeSettingsBusy,
                disabledReason: () => LocalizationService.Get("ExchangeBusy"),
                visibleWhen: () => session.Exchange.CanExchangeSettings),
            KitSettingsSession.ActionRow(
                "exchange.settings.actions",
                LocalizationService.Get("ExchangeSettingsSave"),
                description: null,
                [
                    KitSettingsSession.Command(
                        "exchange.settings.save",
                        LocalizationService.Get("ExchangeSettingsSave"),
                        _ => session.ExchangeSettingsActAsync(save: true),
                        glyph: "app.settings",
                        canRun: _ => !session.IsExchangeSettingsBusy && session.Exchange.CanExchangeSettings,
                        helpAnchor: "e-exchange-settings-save"),
                    KitSettingsSession.Command(
                        "exchange.settings.read",
                        LocalizationService.Get("ExchangeSettingsRead"),
                        _ => session.ExchangeSettingsActAsync(save: false),
                        glyph: "app.settings",
                        canRun: _ => !session.IsExchangeSettingsBusy && session.Exchange.CanExchangeSettings,
                        helpAnchor: "e-exchange-settings-read")
                ],
                helpAnchor: "e-exchange-settings-save",
                visibleWhen: () => session.Exchange.CanExchangeSettings),
            KitSettingsSession.InfoRow(
                "exchange.settings.status",
                LocalizationService.Get("ExchangeSettingsTitle"),
                session.ExchangeSettingsStatusText,
                tone: session.ExchangeSettingsStatusTone,
                visibleWhen: () => !string.IsNullOrEmpty(session.ExchangeSettingsStatusText())));

        group.Description = LocalizationService.Get("ExchangeSettingsHint");
        group.VisibleWhen = () => session.Exchange.Account.Token is not null;
        return group;
    }

    private static SettingGroup BuildDriveGroup(KitSettingsSession session)
    {
        var group = KitSettingsSession.Group(
            "exchange.drive",
            LocalizationService.Get("DriveTitle"),
            KitSettingsSession.ActionRow(
                "exchange.drive.actions",
                LocalizationService.Get("DriveSignIn"),
                description: null,
                [
                    KitSettingsSession.Command(
                        "exchange.drive.sign-in",
                        LocalizationService.Get("DriveSignIn"),
                        _ => session.DriveSignInAsync(),
                        glyph: "action.connect-device",
                        canRun: _ => session.Drive.Available && !session.Drive.SignedIn && !session.IsDriveBusy,
                        helpAnchor: "e-drive-sign-in"),
                    KitSettingsSession.Command(
                        "exchange.drive.sign-out",
                        LocalizationService.Get("DriveSignOut"),
                        _ => session.DriveSignOutAsync(),
                        glyph: "action.remove",
                        rank: CommandRank.Destructive,
                        canRun: _ => session.Drive.SignedIn && !session.IsDriveBusy,
                        helpAnchor: "e-drive-sign-out")
                ],
                helpAnchor: "e-drive-sign-in"),
            KitSettingsSession.ActionRow(
                "exchange.drive.cancel",
                LocalizationService.Get("Cancel"),
                description: null,
                [
                    KitSettingsSession.Command(
                        "exchange.drive.cancel.run",
                        LocalizationService.Get("Cancel"),
                        _ =>
                        {
                            session.CancelDriveSignIn();
                            return Task.CompletedTask;
                        },
                        glyph: "action.cancel")
                ],
                visibleWhen: () => session.IsDriveSigningIn),
            KitSettingsSession.InfoRow(
                "exchange.drive.status",
                LocalizationService.Get("DriveTitle"),
                session.DriveStatusText,
                tone: session.DriveStatusTone));

        group.Description = LocalizationService.Get("DriveHint");
        group.VisibleWhen = () => session.Drive.Available;
        return group;
    }

    private static SettingGroup BuildGuestsGroup(KitSettingsSession session) =>
        new("exchange.guests", LocalizationService.Get("ExchangeGuests"))
        {
            Collapsible = true,
            InitiallyOpen = true,
            Description = LocalizationService.Format("ExchangeGuestBound", ExchangeEntryLimits.MaximumGuestEntries),
            DynamicRows = () => BuildGuestRows(session)
        };

    private static SettingBase[] BuildGuestRows(KitSettingsSession session)
    {
        session.ClearExchangeGuestUpdaters();
        var entries = session.Exchange.Guests.Entries;
        var rows = new List<SettingBase>(entries.Count + 2);
        if (entries.Count == 0)
        {
            rows.Add(KitSettingsSession.InfoRow(
                "exchange.guests.empty",
                LocalizationService.Get("ExchangeGuests"),
                () => LocalizationService.Get("ExchangeGuestEmpty"),
                helpAnchor: "e-exchange-guests"));
        }
        else
        {
            var forgetCaption = LocalizationService.Get("ExchangeForget");
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var index = i;
                var label = KitSettingsSession.GuestLabel(entry);
                rows.Add(new CustomSetting($"exchange.guests.entry.{index}", string.Empty)
                {
                    HelpAnchor = "e-exchange-guests",
                    Create = () => CreateGuestEntryRow(session, entry, index, label, forgetCaption)
                });
            }
        }

        if (!string.IsNullOrEmpty(session.ExchangeGuestStatusText()))
        {
            rows.Add(new CustomSetting("exchange.guests.status", string.Empty)
            {
                HelpAnchor = "e-exchange-guests",
                Create = () => CreateStatusBanner("exchange.guests.status", session.ExchangeGuestStatusText, session.RegisterExchangeViewUpdater)
            });
        }

        return [.. rows];
    }

    private static FrameworkElement CreateIntroBanner(KitSettingsSession session)
    {
        var gap = KitDialogHelper.MetricGap();
        var stack = new StackPanel();

        var titleDock = new DockPanel { Margin = new Thickness(0, 0, 0, gap * 0.5) };
        var headingMark = new ExchangeMarkIcon { DipSize = 24, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(headingMark, Dock.Left);
        titleDock.Children.Add(headingMark);
        var heading = new TextBlock
        {
            Text = LocalizationService.Get("ExchangeTitle"),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        titleDock.Children.Add(heading);
        stack.Children.Add(titleDock);

        stack.Children.Add(CreateBodyText(LocalizationService.Get("ExchangeHint"), "Theme.TextMuted", gap * 0.5));
        stack.Children.Add(CreateBodyText(LocalizationService.Get("ExchangeLoginOnly"), "Theme.TextPrimary", gap * 0.5));
        stack.Children.Add(CreateBodyText(LocalizationService.Get("ExchangeHonestText"), "Theme.TextMuted", gap));

        var links = new WrapPanel { Orientation = Orientation.Horizontal };
        var portalRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0) };
        portalRow.Children.Add(new ExchangeMarkIcon { DipSize = 16, Margin = new Thickness(0, 0, 6, 0) });
        var portalButton = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get("ExchangePortalLink"),
            toolTip: null,
            () => session.OpenExternalUrl(ProductInfo.ExchangePortalUrl(LocalizationService.CurrentLanguage, ExchangePortalPage.Account)));
        HelpAnchor.SetId(portalButton, "e-exchange-guide");
        portalRow.Children.Add(portalButton);
        links.Children.Add(portalRow);

        var deletionButton = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get("ExchangeAccountDeletionLink"),
            toolTip: null,
            () => session.OpenExternalUrl(ProductInfo.ExchangePortalUrl(LocalizationService.CurrentLanguage, ExchangePortalPage.AccountDeletion)));
        deletionButton.Margin = new Thickness(0, 0, 12, 0);
        HelpAnchor.SetId(deletionButton, "e-exchange-account-deletion");
        links.Children.Add(deletionButton);

        var guideButton = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get("Documentation"),
            LocalizationService.Get("DocumentationTip"),
            () => session.OpenExternalUrl(ProductInfo.GuideUrl(LocalizationService.CurrentLanguage, GuideSection.Exchange)));
        HelpAnchor.SetId(guideButton, "e-exchange-guide");
        links.Children.Add(guideButton);

        stack.Children.Add(links);
        return stack;
    }

    private static TextBlock CreateBodyText(string text, string foregroundKey, double bottomMargin)
    {
        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, bottomMargin)
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, foregroundKey);
        return block;
    }

    private static FrameworkElement CreateSecretBox(KitSettingsSession session)
    {
        var box = new PasswordBox();
        AutomationProperties.SetName(box, LocalizationService.Get("ExchangePassword"));
        HelpAnchor.SetId(box, "e-exchange-password");
        session.BindExchangeSecretBox(box);
        return KitDialogHelper.AsSettingsEditor(box);
    }

    private static FrameworkElement CreateStatusBanner(
        string updaterKey,
        Func<string> readText,
        Action<string, Action> registerUpdater)
    {
        var dock = new DockPanel();
        var mark = new ExchangeMarkIcon
        {
            DipSize = 16,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 6, 0)
        };
        DockPanel.SetDock(mark, Dock.Left);
        dock.Children.Add(mark);

        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        dock.Children.Add(text);

        registerUpdater(updaterKey, () =>
        {
            var current = readText();
            text.Text = current;
            var visibility = string.IsNullOrEmpty(current) ? Visibility.Collapsed : Visibility.Visible;
            mark.Visibility = visibility;
            dock.Visibility = visibility;
        });
        return dock;
    }

    private static FrameworkElement CreateGuestEntryRow(
        KitSettingsSession session,
        ExchangeAccount entry,
        int index,
        string label,
        string forgetCaption)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = true };
        var signOut = new Button
        {
            Content = forgetCaption,
            Margin = new Thickness(8, 0, 0, 0)
        };
        signOut.SetResourceReference(FrameworkElement.StyleProperty, "RemoveGlyphButton");
        AutomationProperties.SetName(signOut, label + " - " + forgetCaption);
        session.RegisterExchangeViewUpdater($"exchange.guests.entry.{index}", () => signOut.IsEnabled = !session.IsExchangeBusy);
        signOut.Click += (_, _) =>
            HandlerBoundary.Run("KitSettingsExchangePage.GuestSignOut", () => session.SignOutGuestAsync(entry));
        DockPanel.SetDock(signOut, Dock.Right);
        dock.Children.Add(signOut);

        var mark = new ExchangeMarkIcon { DipSize = 16, Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(mark, Dock.Left);
        dock.Children.Add(mark);

        var text = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            ToolTip = KitSettingsSession.AccountDisplay(entry)
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        dock.Children.Add(text);
        return dock;
    }
}
