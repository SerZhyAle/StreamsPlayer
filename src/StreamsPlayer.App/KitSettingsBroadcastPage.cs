using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0365: builds the Broadcast page on the <c>Sza.UiKit 0.6.0</c> settings shell
/// (broadcast permission, guest-only guard, start-with-app, Broadcast window launcher,
/// LAN listening and port, listener cap, audio quality, and link password options).
/// </summary>
internal static class KitSettingsBroadcastPage
{
    internal static SettingsPage Build(KitSettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var qualityKeyword = LocalizationService.Get("BroadcastQuality");

        return new SettingsPage
        {
            Subscribe = session.SubscribeBroadcastPage,
            Groups =
            [
                KitSettingsSession.StaticGroup(
                    "library.broadcast",
                    LocalizationService.Get("BroadcastTitle"),
                    new CustomSetting("broadcast.intro", string.Empty)
                    {
                        HelpAnchor = "e-broadcast-guide",
                        Create = () => CreateIntroBanner(session),
                        Keywords =
                        [
                            LocalizationService.Get("BroadcastHint"),
                            LocalizationService.Get("MediaExchange")
                        ]
                    },
                    KitSettingsSession.InfoRow(
                        "broadcast.guest-only",
                        LocalizationService.Get("BroadcastTitle"),
                        () => LocalizationService.Get("BroadcastGuestOnly"),
                        tone: () => Tone.Warning,
                        visibleWhen: () => session.Broadcast.IsGuestOnly),
                    KitSettingsSession.BoolRow(
                        "broadcast.allow",
                        LocalizationService.Get("BroadcastAllow"),
                        description: null,
                        () => session.Broadcast.Settings.Allowed,
                        session.SetBroadcastAllowed,
                        helpAnchor: "e-broadcast-allow"),
                    KitSettingsSession.BoolRow(
                        "broadcast.start-with-app",
                        LocalizationService.Get("BroadcastStartWithApp"),
                        description: null,
                        () => session.Broadcast.Settings.StartWithApplication,
                        session.SetBroadcastStartWithApp,
                        helpAnchor: "e-broadcast-start-with-app",
                        visibleWhen: () => session.ShowBroadcastControls),
                    KitSettingsSession.ActionRow(
                        "broadcast.open-window",
                        LocalizationService.Get("BroadcastOpenWindow"),
                        description: null,
                        [
                            KitSettingsSession.Command(
                                "broadcast.open-window.run",
                                LocalizationService.Get("BroadcastOpenWindow"),
                                _ =>
                                {
                                    session.OpenBroadcastWindow();
                                    return Task.CompletedTask;
                                },
                                glyph: "feature.live-broadcast",
                                helpAnchor: "e-broadcast-window")
                        ],
                        helpAnchor: "e-broadcast-window",
                        visibleWhen: () => session.ShowBroadcastControls),
                    KitSettingsSession.BoolRow(
                        "broadcast.lan",
                        LocalizationService.Get("BroadcastLanListening"),
                        description: null,
                        () => session.Broadcast.Settings.LanListening,
                        session.SetBroadcastLanListening,
                        helpAnchor: "e-broadcast-lan",
                        visibleWhen: () => session.ShowBroadcastControls),
                    new CustomSetting("broadcast.lan-port", LocalizationService.Get("BroadcastLanPort"))
                    {
                        HelpAnchor = "e-broadcast-lan-port",
                        VisibleWhen = () => session.ShowBroadcastControls,
                        Create = () => CreateLanPortBox(session)
                    },
                    KitSettingsSession.TextRow(
                        "broadcast.cap",
                        LocalizationService.Get("BroadcastCap"),
                        LocalizationService.Get("BroadcastCapHint"),
                        () => session.BroadcastCapText,
                        session.SetBroadcastCapText,
                        ltrValue: true,
                        helpAnchor: "e-broadcast-cap",
                        visibleWhen: () => session.ShowBroadcastControls),
                    KitSettingsSession.ChoiceRow(
                        "broadcast.sample-rate",
                        LocalizationService.Get("BroadcastSampleRate"),
                        description: null,
                        BuildSampleRateChoices,
                        () => session.Broadcast.Settings.SampleRate == 48000 ? "48000" : "44100",
                        session.SetBroadcastSampleRate,
                        helpAnchor: "e-broadcast-sample-rate",
                        keywords: [qualityKeyword],
                        visibleWhen: () => session.ShowBroadcastControls),
                    KitSettingsSession.ChoiceRow(
                        "broadcast.mic-channels",
                        LocalizationService.Get("BroadcastMicChannels"),
                        description: null,
                        BuildChannelChoices,
                        () => session.Broadcast.Settings.MicrophoneChannels == 2 ? "2" : "1",
                        session.SetBroadcastMicChannels,
                        helpAnchor: "e-broadcast-mic-channels",
                        keywords: [qualityKeyword],
                        visibleWhen: () => session.ShowBroadcastControls),
                    KitSettingsSession.ChoiceRow(
                        "broadcast.sound-channels",
                        LocalizationService.Get("BroadcastSoundChannels"),
                        description: null,
                        BuildChannelChoices,
                        () => session.Broadcast.Settings.SystemSoundChannels == 2 ? "2" : "1",
                        session.SetBroadcastSoundChannels,
                        helpAnchor: "e-broadcast-sound-channels",
                        keywords: [qualityKeyword],
                        visibleWhen: () => session.ShowBroadcastControls),
                    KitSettingsSession.ChoiceRow(
                        "broadcast.bitrate",
                        LocalizationService.Get("BroadcastBitrate"),
                        description: null,
                        BuildBitrateChoices,
                        session.ReadBroadcastBitrate,
                        session.SetBroadcastBitrate,
                        helpAnchor: "e-broadcast-bitrate",
                        keywords: [qualityKeyword],
                        visibleWhen: () => session.ShowBroadcastControls),
                    KitSettingsSession.ChoiceRow(
                        "broadcast.link-choice",
                        LocalizationService.Get("BroadcastLinkPassword"),
                        LocalizationService.Get("BroadcastLinkHint"),
                        BuildLinkChoices,
                        () => session.Broadcast.Settings.Choice.ToString(),
                        session.SetBroadcastLinkChoice,
                        helpAnchor: "e-broadcast-link-password",
                        visibleWhen: () => session.ShowBroadcastControls),
                    new CustomSetting("broadcast.link-custom", LocalizationService.Get("BroadcastLinkPasswordField"))
                    {
                        HelpAnchor = "e-broadcast-link-custom",
                        VisibleWhen = () => session.IsBroadcastLinkCustom,
                        Create = () => CreateLinkPasswordBox(session)
                    },
                    KitSettingsSession.ActionRow(
                        "broadcast.link-save",
                        LocalizationService.Get("BroadcastLinkPasswordSave"),
                        description: null,
                        [
                            KitSettingsSession.Command(
                                "broadcast.link-save.run",
                                LocalizationService.Get("BroadcastLinkPasswordSave"),
                                _ =>
                                {
                                    session.SaveBroadcastLinkPassword();
                                    return Task.CompletedTask;
                                },
                                glyph: "action.save",
                                helpAnchor: "e-broadcast-link-save")
                        ],
                        helpAnchor: "e-broadcast-link-save",
                        visibleWhen: () => session.IsBroadcastLinkCustom),
                    KitSettingsSession.ActionRow(
                        "broadcast.link-renew",
                        LocalizationService.Get("BroadcastLinkRenew"),
                        description: null,
                        [
                            KitSettingsSession.Command(
                                "broadcast.link-renew.run",
                                LocalizationService.Get("BroadcastLinkRenew"),
                                _ =>
                                {
                                    session.RenewBroadcastLinkPassword();
                                    return Task.CompletedTask;
                                },
                                glyph: "feature.live-broadcast",
                                canRun: _ => session.Broadcast.Running.Count > 0,
                                helpAnchor: "e-broadcast-link-renew")
                        ],
                        helpAnchor: "e-broadcast-link-renew",
                        visibleWhen: () => session.IsBroadcastLinkGenerated),
                    KitSettingsSession.InfoRow(
                        "broadcast.link-none-warning",
                        LocalizationService.Get("BroadcastLinkNone"),
                        () => LocalizationService.Get("BroadcastLinkNoneWarning"),
                        tone: () => Tone.Warning,
                        helpAnchor: "e-broadcast-link-password",
                        visibleWhen: () => session.IsBroadcastLinkNone),
                    KitSettingsSession.InfoRow(
                        "broadcast.link-status",
                        LocalizationService.Get("BroadcastLinkPassword"),
                        session.BroadcastLinkStatusText,
                        tone: session.BroadcastLinkStatusTone,
                        helpAnchor: "e-broadcast-link-password",
                        visibleWhen: () => !string.IsNullOrEmpty(session.BroadcastLinkStatusText())))
            ]
        };
    }

    private static ChoiceItem[] BuildSampleRateChoices() =>
    [
        new("44100", "44100"),
        new("48000", "48000")
    ];

    private static ChoiceItem[] BuildChannelChoices() =>
    [
        new("1", LocalizationService.Get("BroadcastMono")),
        new("2", LocalizationService.Get("BroadcastStereo"))
    ];

    private static ChoiceItem[] BuildBitrateChoices() =>
    [
        new("96", "96"),
        new("128", "128"),
        new("160", "160"),
        new("192", "192")
    ];

    private static ChoiceItem[] BuildLinkChoices() =>
    [
        new(nameof(BroadcastLinkChoice.Generated), LocalizationService.Get("BroadcastLinkGenerated")),
        new(nameof(BroadcastLinkChoice.Custom), LocalizationService.Get("BroadcastLinkCustom")),
        new(nameof(BroadcastLinkChoice.None), LocalizationService.Get("BroadcastLinkNone"))
    ];

    private static FrameworkElement CreateIntroBanner(KitSettingsSession session)
    {
        var gap = KitDialogHelper.MetricGap();
        var stack = new StackPanel();

        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, gap) };
        var relayIcon = new Path
        {
            Width = 24,
            Height = 24,
            Stretch = System.Windows.Media.Stretch.Uniform,
            FlowDirection = FlowDirection.LeftToRight,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 8, 0)
        };
        relayIcon.SetResourceReference(Path.DataProperty, "Icon.feature.server-relay");
        relayIcon.SetResourceReference(Shape.FillProperty, "Theme.TextPrimary");
        DockPanel.SetDock(relayIcon, Dock.Left);
        dock.Children.Add(relayIcon);

        var hint = new TextBlock
        {
            Text = LocalizationService.Get("BroadcastHint"),
            TextWrapping = TextWrapping.Wrap
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        dock.Children.Add(hint);
        stack.Children.Add(dock);

        var portalLink = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get("MediaExchange"),
            LocalizationService.Get("MediaExchangeTip"),
            () => session.OpenExternalUrl(
                ProductInfo.ExchangePortalUrl(LocalizationService.CurrentLanguage, ExchangePortalPage.Broadcasts)));
        portalLink.HorizontalAlignment = HorizontalAlignment.Left;
        HelpAnchor.SetId(portalLink, "e-broadcast-guide");
        stack.Children.Add(portalLink);

        return stack;
    }

    private static FrameworkElement CreateLanPortBox(KitSettingsSession session)
    {
        var box = new TextBox
        {
            Width = 84,
            FlowDirection = FlowDirection.LeftToRight,
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = KitSettingsLook.BesideCaption
        };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Kit.TextBox");
        AutomationProperties.SetName(box, LocalizationService.Get("BroadcastLanPort"));
        HelpAnchor.SetId(box, "e-broadcast-lan-port");
        session.BindBroadcastLanPortBox(box);
        return box;
    }

    private static FrameworkElement CreateLinkPasswordBox(KitSettingsSession session)
    {
        var box = new PasswordBox { MaxLength = 256 };
        AutomationProperties.SetName(box, LocalizationService.Get("BroadcastLinkPasswordField"));
        HelpAnchor.SetId(box, "e-broadcast-link-custom");
        session.BindBroadcastLinkPasswordBox(box);
        return KitDialogHelper.AsSettingsEditor(box);
    }
}
