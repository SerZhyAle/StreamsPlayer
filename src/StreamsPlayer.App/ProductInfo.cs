using System.Reflection;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

public enum ExchangePortalPage { Home, Account, AccountDeletion, Broadcasts }

public enum GuideSection { Home, FirstRun, Find, Play, Add, Shortcuts, CommandLine, Exchange, Logs }

public static class ProductInfo
{
    // ABOUT-PAGE 1.1 rule 3: Latin name in every locale and personal site only, no handle or profile.
    public const string Author = "Serhii Zhyhunenko";
    // SP-0040: the log-report recipient. Until now the address lived only in the README and the site copy,
    // so the application had no way to name the person it tells users to contact.
    public const string AuthorEmail = "sza@ukr.net";
    public const string AuthorUrl = "https://sza.od.ua";
    public const string SourceUrl = "https://github.com/SerZhyAle/StreamsPlayer";
    public const string WebsiteUrl = "https://serzhyale.github.io/StreamsPlayer/";
    public const string PrivacyUrl = "https://serzhyale.github.io/StreamsPlayer/privacy.html";
    public const string LicenceUrl = "https://github.com/SerZhyAle/StreamsPlayer/blob/main/LICENSE";

    // STRWIN-0344 (SITE-STRUCTURE 0.5 section 10 item A with rule 8): canonical English guide addresses
    // held by the application, kept as full literals so HeldAddresses.ps1 checks every page and anchor.
    public const string GuideHomeUrl = "https://serzhyale.github.io/StreamsPlayer/guide.html";
    public const string GuideFirstRunUrl = "https://serzhyale.github.io/StreamsPlayer/guide.html#first-run";
    public const string GuideFindUrl = "https://serzhyale.github.io/StreamsPlayer/guide.html#find";
    public const string GuidePlayUrl = "https://serzhyale.github.io/StreamsPlayer/guide.html#play";
    public const string GuideAddUrl = "https://serzhyale.github.io/StreamsPlayer/guide.html#add";
    public const string GuideShortcutsUrl = "https://serzhyale.github.io/StreamsPlayer/guide.html#shortcuts";
    public const string GuideCommandLineUrl = "https://serzhyale.github.io/StreamsPlayer/guide.html#command-line";
    public const string GuideExchangeUrl = "https://serzhyale.github.io/StreamsPlayer/guide.html#exchange";
    public const string GuideLogsUrl = "https://serzhyale.github.io/StreamsPlayer/guide.html#logs";

    // SP-0231 (SETTINGS-NAVIGATION 2.4, the About set): the support page is the site's own (contact address,
    // bug reporting, how to send logs); the releases page is the official download and update record.
    public const string SupportUrl = "https://serzhyale.github.io/StreamsPlayer/support.html";
    public const string ReleasesUrl = "https://github.com/SerZhyAle/StreamsPlayer/releases";
    // The related product of the set: the Android launcher whose site also hosts the media exchange portal
    // this product's exchange feature is documented through.
    public const string FastMediaSorterUrl = "https://serzhyale.github.io/FastMediaSorter_mob_v2/";

    public static string Version => BuildVersion.Of(Assembly.GetEntryAssembly());

    // The media exchange portal is one page set several products link to, hosted on the FastMediaSorter
    // Android site (shared pages proposal 2026-10-10). It has three editions - English, Russian, Ukrainian.
    private const string ExchangePortalBase =
        "https://serzhyale.github.io/FastMediaSorter_mob_v2/docs/media-exchange-portal/";

    // Russian and Ukrainian have their own edition on the portal; every other language reads English.
    public static string ExchangePortalUrl(AppLanguage language, ExchangePortalPage page = ExchangePortalPage.Home)
    {
        var stem = page switch
        {
            ExchangePortalPage.Account => "exchange-server",
            // SP-0221 requirement 10: this product deletes no account; the portal page says where one is deleted.
            ExchangePortalPage.AccountDeletion => "account-deletion",
            ExchangePortalPage.Broadcasts => "live-broadcast",
            _ => "index"
        };
        var suffix = language switch
        {
            AppLanguage.Russian => "-ru",
            AppLanguage.Ukrainian => "-uk",
            _ => ""
        };
        return stem == "index" && suffix.Length == 0
            ? ExchangePortalBase : $"{ExchangePortalBase}{stem}{suffix}.html";
    }

    // STRWIN-0344 (SITE-STRUCTURE rule 11 and section 8 item C): the site publishes guide.html in all
    // 13 shipped languages declared by InterfaceLanguages.All; any unshipped language falls back to
    // InterfaceLanguages.Fallback (English).
    public static string GuideUrl(AppLanguage language, GuideSection section = GuideSection.Home)
    {
        var englishUrl = section switch
        {
            GuideSection.FirstRun => GuideFirstRunUrl,
            GuideSection.Find => GuideFindUrl,
            GuideSection.Play => GuidePlayUrl,
            GuideSection.Add => GuideAddUrl,
            GuideSection.Shortcuts => GuideShortcutsUrl,
            GuideSection.CommandLine => GuideCommandLineUrl,
            GuideSection.Exchange => GuideExchangeUrl,
            GuideSection.Logs => GuideLogsUrl,
            _ => GuideHomeUrl
        };

        if (!InterfaceLanguages.IsShipped(language) || language == InterfaceLanguages.Fallback)
        {
            return englishUrl;
        }

        var code = InterfaceLanguages.For(language).DictionaryCode;
        return englishUrl.Insert(WebsiteUrl.Length, $"{code}/");
    }

    public static string InstructionsUrl(AppLanguage language) => GuideUrl(language, GuideSection.Home);
}
