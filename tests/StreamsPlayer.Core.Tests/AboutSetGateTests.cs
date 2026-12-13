using System;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0231, phase P2 (<c>SETTINGS-NAVIGATION</c> 2.7 section 3 rules 3-4; <c>ABOUT-PAGE</c> 1.1):
/// verifies that Settings > About carries the complete resource/author/diagnostics/related-product set
/// and issues no network call when opened.
/// </summary>
public sealed class AboutSetGateTests
{
    [Fact]
    public void PageAboutIncludesTheCompleteRequiredSet()
    {
        var about = AppSourceFile.LoadAll("KitSettingsAboutPage.cs").Single().Text;

        foreach (var required in new[]
                 {
                     "ProductInfo.Version",
                     "ProductInfo.Author",
                     "ProductInfo.AuthorUrl",
                     "ProductInfo.LicenceUrl",
                     "ProductInfo.InstructionsUrl",
                     "ProductInfo.SourceUrl",
                     "ProductInfo.WebsiteUrl",
                     "ProductInfo.SupportUrl",
                     "ProductInfo.ReleasesUrl",
                     "ProductInfo.PrivacyUrl",
                     "ProductInfo.ExchangePortalUrl",
                     "ProductInfo.FastMediaSorterUrl",
                     "ToolsAction.SendLogsToAuthor"
                 })
        {
            Assert.Contains(required, about, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OpeningSettingsOrAboutMakesNoNetworkCall()
    {
        foreach (var fileName in new[] { "KitSettingsShell.cs", "KitSettingsSession.cs", "KitSettingsAboutPage.cs" })
        {
            var source = AppSourceFile.LoadAll(fileName).Single().Text;
            Assert.DoesNotContain("HttpClient", source, StringComparison.Ordinal);
        }
    }
}
