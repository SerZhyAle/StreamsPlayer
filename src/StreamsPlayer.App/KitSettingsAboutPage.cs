using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0365: builds the About page on the <c>Sza.UiKit 0.6.0</c> settings shell
/// (<c>ABOUT-PAGE 1.1</c>, <c>STRWIN-0315</c>: product name, version, author block, licence,
/// resource/related-product links, and redacted log diagnostics with zero network calls on open).
/// </summary>
internal static class KitSettingsAboutPage
{
    internal static SettingsPage Build(KitSettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return new SettingsPage
        {
            Groups =
            [
                BuildProductGroup(session),
                BuildDiagnosticsGroup(session)
            ]
        };
    }

    private static SettingGroup BuildProductGroup(KitSettingsSession session) =>
        KitSettingsSession.Group(
            "about.product",
            LocalizationService.Get("ProductName"),
            new CustomSetting("about.header", string.Empty)
            {
                Create = CreateProductHeader,
                Keywords =
                [
                    LocalizationService.Get("ProductName"),
                    LocalizationService.Get("MainSubtitle")
                ]
            },
            KitSettingsSession.InfoRow(
                "about.version",
                LocalizationService.Get("VersionLabel"),
                () => ProductInfo.Version,
                isData: true,
                ltrValue: true),
            new CustomSetting("about.author", LocalizationService.Get("AuthorLabel"))
            {
                HelpAnchor = "e-author-page",
                Create = () => CreateAuthorBlock(session),
                Keywords =
                [
                    ProductInfo.Author,
                    ProductInfo.AuthorUrl,
                    LocalizationService.Get("AuthorPage")
                ]
            },
            new CustomSetting("about.licence", LocalizationService.Get("LicenceLabel"))
            {
                HelpAnchor = "e-licence",
                Create = () => CreateLicenceLink(session),
                Keywords = [LocalizationService.Get("Licence")]
            },
            new CustomSetting("about.links", string.Empty)
            {
                Create = () => CreateResourceLinks(session),
                Keywords =
                [
                    LocalizationService.Get("Documentation"),
                    LocalizationService.Get("SourceCode"),
                    LocalizationService.Get("Website"),
                    LocalizationService.Get("AboutSupport"),
                    LocalizationService.Get("AboutDownloads"),
                    LocalizationService.Get("Privacy"),
                    LocalizationService.Get("MediaExchange"),
                    LocalizationService.Get("FastMediaSorterName")
                ]
            });

    private static SettingGroup BuildDiagnosticsGroup(KitSettingsSession session) =>
        KitSettingsSession.Group(
            "about.diagnostics",
            LocalizationService.Get("DiagnosticsHeading"),
            [session.GuideCommand("about.diagnostics.guide", GuideSection.Logs)],
            KitSettingsSession.ActionRow(
                "about.send-logs",
                LocalizationService.Get("SendLogs"),
                LocalizationService.Get("SendLogsHint"),
                [
                    session.ToolsActionCommand(
                        "about.send-logs.run",
                        LocalizationService.Get("SendLogs"),
                        ToolsAction.SendLogsToAuthor,
                        glyph: "action.email",
                        hint: LocalizationService.Get("SendLogsTip"),
                        helpAnchor: "e-send-logs")
                ],
                helpAnchor: "e-send-logs"));

    private static FrameworkElement CreateProductHeader()
    {
        var stack = new StackPanel();
        var title = new TextBlock
        {
            Text = LocalizationService.Get("ProductName"),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        title.SetResourceReference(TextBlock.FontSizeProperty, "UiFontHeading");
        title.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        stack.Children.Add(title);

        var subtitle = new TextBlock
        {
            Text = LocalizationService.Get("MainSubtitle"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };
        subtitle.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        stack.Children.Add(subtitle);
        return stack;
    }

    private static FrameworkElement CreateAuthorBlock(KitSettingsSession session)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        var authorText = new TextBlock
        {
            Text = ProductInfo.Author,
            FlowDirection = FlowDirection.LeftToRight,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        authorText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        panel.Children.Add(authorText);

        var siteButton = KitDialogHelper.CreateLinkButton(
            ProductInfo.AuthorUrl,
            LocalizationService.Get("AuthorPageTip"),
            () => session.OpenExternalUrl(ProductInfo.AuthorUrl));
        siteButton.FlowDirection = FlowDirection.LeftToRight;
        AutomationProperties.SetName(siteButton, LocalizationService.Get("AuthorPage"));
        HelpAnchor.SetId(siteButton, "e-author-page");
        panel.Children.Add(siteButton);
        return panel;
    }

    private static FrameworkElement CreateLicenceLink(KitSettingsSession session)
    {
        var button = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get("Licence"),
            LocalizationService.Get("LicenceTip"),
            () => session.OpenExternalUrl(ProductInfo.LicenceUrl));
        button.HorizontalAlignment = HorizontalAlignment.Left;
        HelpAnchor.SetId(button, "e-licence");
        return button;
    }

    private static FrameworkElement CreateResourceLinks(KitSettingsSession session)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        AddResourceLink(panel, session, "Documentation", "DocumentationTip",
            () => ProductInfo.InstructionsUrl(LocalizationService.CurrentLanguage), "e-instructions");
        AddResourceLink(panel, session, "SourceCode", "SourceCodeTip",
            () => ProductInfo.SourceUrl, "e-source-code");
        AddResourceLink(panel, session, "Website", "WebsiteTip",
            () => ProductInfo.WebsiteUrl, "e-website");
        AddResourceLink(panel, session, "AboutSupport", "AboutSupportTip",
            () => ProductInfo.SupportUrl);
        AddResourceLink(panel, session, "AboutDownloads", "AboutDownloadsTip",
            () => ProductInfo.ReleasesUrl);
        AddResourceLink(panel, session, "Privacy", "PrivacyTip",
            () => ProductInfo.PrivacyUrl, "e-privacy-policy");
        AddResourceLink(panel, session, "MediaExchange", "MediaExchangeTip",
            () => ProductInfo.ExchangePortalUrl(LocalizationService.CurrentLanguage), "e-media-exchange");
        AddResourceLink(panel, session, "FastMediaSorterName", "AboutRelatedTip",
            () => ProductInfo.FastMediaSorterUrl);
        return panel;
    }

    private static void AddResourceLink(
        WrapPanel panel,
        KitSettingsSession session,
        string captionKey,
        string tipKey,
        Func<string> url,
        string? helpAnchor = null)
    {
        var button = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get(captionKey),
            LocalizationService.Get(tipKey),
            () => session.OpenExternalUrl(url()));
        button.Margin = new Thickness(0, 0, 18, 4);
        if (!string.IsNullOrEmpty(helpAnchor))
        {
            HelpAnchor.SetId(button, helpAnchor);
        }

        panel.Children.Add(button);
    }
}
