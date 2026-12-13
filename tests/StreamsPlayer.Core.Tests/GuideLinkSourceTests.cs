using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0344 (<c>SITE-STRUCTURE</c> 0.5 section 10 item A, section 8 item E, rule 11): verifies every
/// setup, start, and repair screen links its anchored section of the on-site guide through the single
/// resolver and helper with English fallback. Pinned over the App's own sources read as text.
/// </summary>
public sealed class GuideLinkSourceTests
{
    private static AppSourceFile Source(string fileName) => Assert.Single(AppSourceFile.LoadAll(fileName));

    [Theory]
    [InlineData("FirstRunCatalogWindow", "FirstRun")]
    [InlineData("PlaybackFailureDialog", "Play")]
    [InlineData("AddStreamWindow", "Add")]
    [InlineData("ChannelInfoWindow", "Shortcuts")]
    [InlineData("ExternalControlWindow", "CommandLine")]
    [InlineData("LogArchiveReviewWindow", "Logs")]
    [InlineData("LogArchiveReadyWindow", "Logs")]
    public void EveryDialogAndWindowScreenCarriesAGuideLinkToItsTaskSection(string window, string section)
    {
        var markup = Source(window + ".xaml");
        var link = Regex.Match(markup.Text,
            @"<(?:local:LinkButton|Button)\b[^>]*Style=""\{StaticResource SettingsLinkButton\}""[^>]*Click=""Guide_Click""[^>]*Content=""\{DynamicResource Documentation\}""|" +
            @"<(?:local:LinkButton|Button)\b[^>]*Click=""Guide_Click""[^>]*Style=""\{StaticResource SettingsLinkButton\}""[^>]*Content=""\{DynamicResource Documentation\}""",
            RegexOptions.Singleline);
        Assert.True(link.Success, $"{window}.xaml has no SettingsLinkButton guide link wired to Guide_Click.");

        var code = Source(window + ".xaml.cs");
        Assert.Matches(
            @"void Guide_Click\(object sender, RoutedEventArgs e\)\s*=>\s*GuideHelp\.Open\(this, GuideSection\." + section + @"\)",
            code.Masked);
    }

    [Fact]
    public void MainWindowFilterPanelLinksToFindGuideSection()
    {
        var markup = Source("MainWindow.xaml").Text;
        Assert.Contains("Click=\"GuideFind_Click\"", markup, StringComparison.Ordinal);

        var code = Source("MainWindow.Operations.cs").Masked;
        Assert.Matches(
            @"void GuideFind_Click\(object sender, RoutedEventArgs e\)\s*=>\s*GuideHelp\.Open\(this, GuideSection\.Find\)",
            code);
    }

    [Fact]
    public void SettingsPagesLinkToTheirGuideSectionsThroughProductInfo()
    {
        var about = Source("KitSettingsAboutPage.cs").Text;
        var session = Source("KitSettingsSession.cs").Text;
        var general = Source("KitSettingsGeneralPage.cs").Text;
        var library = Source("KitSettingsLibraryPage.cs").Text;
        var playback = Source("KitSettingsPlaybackPage.cs").Text;
        var exchange = Source("KitSettingsExchangePage.cs").Text + Environment.NewLine + Source("KitSettingsExchangePage.Groups.cs").Text;

        Assert.Contains("ProductInfo.InstructionsUrl(LocalizationService.CurrentLanguage)", about, StringComparison.Ordinal);
        Assert.Contains("ProductInfo.GuideUrl(LocalizationService.CurrentLanguage, section)", session, StringComparison.Ordinal);

        Assert.Contains("GuideSection.CommandLine", general, StringComparison.Ordinal);
        Assert.Contains("GuideSection.FirstRun", library, StringComparison.Ordinal);
        Assert.Contains("GuideSection.Play", playback, StringComparison.Ordinal);
        Assert.Contains("GuideSection.Exchange", exchange, StringComparison.Ordinal);
        Assert.Contains("GuideSection.Logs", about, StringComparison.Ordinal);
    }

    [Fact]
    public void GuideAddressIsPickedInOnePlaceAndFallsBackToEnglish()
    {
        var info = Source("ProductInfo.cs").Text;
        Assert.Contains("InterfaceLanguages.IsShipped(language)", info, StringComparison.Ordinal);
        Assert.Contains("InterfaceLanguages.Fallback", info, StringComparison.Ordinal);
        Assert.Contains("GuideUrl(language, GuideSection.Home)", info, StringComparison.Ordinal);

        var help = Source("GuideHelp.cs").Masked;
        Assert.Contains("ProductInfo.GuideUrl(LocalizationService.CurrentLanguage, section)", help, StringComparison.Ordinal);
    }
}
