using StreamsPlayer.App;
using StreamsPlayer.Core;

namespace StreamsPlayer.Exchange.Tests;

/// <summary>
/// STRWIN-0344 (<c>SITE-STRUCTURE</c> rule 11, section 8 item C, section 10 item A): verifies the guide URL
/// resolver emits the 13 shipped language routes, maps every section anchor, falls back to English for
/// unshipped values, and switches <c>InstructionsUrl</c> to the on-site guide.
/// </summary>
public sealed class GuideLinkTests
{
    public static IEnumerable<object[]> ShippedGuideRoutes()
    {
        var sections = new (GuideSection Section, string Fragment)[]
        {
            (GuideSection.Home, string.Empty),
            (GuideSection.FirstRun, "#first-run"),
            (GuideSection.Find, "#find"),
            (GuideSection.Play, "#play"),
            (GuideSection.Add, "#add"),
            (GuideSection.Shortcuts, "#shortcuts"),
            (GuideSection.CommandLine, "#command-line"),
            (GuideSection.Exchange, "#exchange"),
            (GuideSection.Logs, "#logs")
        };

        foreach (var entry in InterfaceLanguages.All)
        {
            var prefix = entry.Language == InterfaceLanguages.Fallback ? string.Empty : $"{entry.DictionaryCode}/";
            foreach (var (section, fragment) in sections)
            {
                yield return [entry.Language, section, $"{prefix}guide.html{fragment}"];
            }
        }
    }

    [Theory]
    [MemberData(nameof(ShippedGuideRoutes))]
    public void ChoosesThePublishedLocaleAndSectionRoute(AppLanguage language, GuideSection section, string route)
    {
        Assert.Equal(ProductInfo.WebsiteUrl + route, ProductInfo.GuideUrl(language, section));
    }

    [Fact]
    public void UnshippedLanguageFallsBackToEnglishForEverySection()
    {
        const AppLanguage unshipped = (AppLanguage)999;
        foreach (var section in Enum.GetValues<GuideSection>())
        {
            Assert.Equal(ProductInfo.GuideUrl(AppLanguage.English, section), ProductInfo.GuideUrl(unshipped, section));
        }
    }

    [Fact]
    public void InstructionsUrlPointsToTheGuideInEveryLanguageAndFallsBackToEnglish()
    {
        foreach (var entry in InterfaceLanguages.All)
        {
            Assert.Equal(
                ProductInfo.GuideUrl(entry.Language, GuideSection.Home),
                ProductInfo.InstructionsUrl(entry.Language));
        }

        Assert.Equal(
            ProductInfo.GuideUrl(AppLanguage.English, GuideSection.Home),
            ProductInfo.InstructionsUrl((AppLanguage)999));
    }
}
