using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0231, phase P2 (<c>SETTINGS-NAVIGATION</c> 2.7, <c>COLLAPSIBLE-GROUP</c> 1.3, <c>UI-SIZING</c> 1.5):
/// static gates for the Settings navigation rail, narrow-width drawer adaptation, non-color selected cue,
/// per-toggle header anchoring, OS text-scale ingestion, and navigation side-effect isolation.
/// </summary>
public sealed class SettingsNavigationGateTests
{
    private static string App(string name) => AppSourceFile.LoadAll(name).Single().Text;

    [Fact]
    public void TheNavigationRailUsesSharedTokensNonColorSelectionCueAndNarrowDrawer()
    {
        var shell = App("KitSettingsShell.cs");

        var pageMatches = Regex.Matches(shell, @"new\(\s*[A-Za-z]+PageId,\s*RailIndex:\s*\d+,\s*PersistedIndex:\s*\d+,\s*""(?<name>[^""]+)"",\s*""(?<desc>[^""]+)"",\s*""(?<glyph>[^""]+)"",\s*""(?<ink>NavInk\w+)"",\s*""(?<help>settings\.\w+)""");
        Assert.Equal(8, pageMatches.Count);

        Assert.Contains("Kind = WindowKind.Shell", shell, StringComparison.Ordinal);
        Assert.Contains("Searchable = true", shell, StringComparison.Ordinal);
        Assert.Contains("HelpSurface = WindowId", shell, StringComparison.Ordinal);
        Assert.Contains("PlacementKey = WindowId", shell, StringComparison.Ordinal);
        Assert.Contains("ContextKey = WindowId", shell, StringComparison.Ordinal);
        Assert.Contains("Aliases = PageAliases", shell, StringComparison.Ordinal);
        Assert.Contains("MayClose = session.CanClose", shell, StringComparison.Ordinal);

        var host = App("StreamsPlayerKitHost.cs");
        Assert.Contains("LoadNavState(", host, StringComparison.Ordinal);
        Assert.Contains("SaveNavState(", host, StringComparison.Ordinal);
        Assert.Contains("LoadPlacement(", host, StringComparison.Ordinal);
        Assert.Contains("SavePlacement(", host, StringComparison.Ordinal);
        Assert.Contains("IdentityInk(", host, StringComparison.Ordinal);
        Assert.Contains("KitMetrics.ForProfile(Profile, UiProfileService.Current.Scale, UiProfileService.TextScale)", host, StringComparison.Ordinal);
        Assert.Contains("TimingBegin()", host, StringComparison.Ordinal);
        Assert.Contains("TimingComplete(", host, StringComparison.Ordinal);
        Assert.Contains("KitSettingsShell.TimingLogVariable", host, StringComparison.Ordinal);

        var bridge = App("SettingsUiStateBridge.cs");
        Assert.Contains("ScreenPlacement.Fit", bridge, StringComparison.Ordinal);
        Assert.Contains("placement.Maximized", bridge, StringComparison.Ordinal);
        Assert.Contains("new(\"about\", 5, \"page5\")", bridge, StringComparison.Ordinal);
    }

    [Fact]
    public void SelectingAPageCommitsNothingAndStartsNoNetworkOperation()
    {
        var shell = App("KitSettingsShell.cs");
        foreach (var method in new[] { "BuildNavTree", "BuildSpec", "BuildPageContent" })
        {
            var body = ExtractMethod(shell, method);
            foreach (var forbidden in new[] { "SaveAsync", "HttpClient", "Process.Start", "UpdateSettingsAsync", "PersistAsync", "EnrollExchangeAsync" })
            {
                Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void UiProfileServiceReadsSystemTextScaleOnceAndPassesItToResolver()
    {
        var service = App("UiProfileService.cs");
        Assert.Contains("TextScaleFactor", service, StringComparison.Ordinal);
        Assert.Contains("UiMetricsResolver.Resolve(profile, _textScale)", service, StringComparison.Ordinal);
    }

    private static string ExtractMethod(string source, string methodName)
    {
        var start = source.IndexOf(methodName + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method {methodName} not found.");
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{') depth++;
            else if (source[index] == '}' && --depth == 0)
            {
                return source[start..(index + 1)];
            }
        }

        throw new InvalidOperationException($"Unclosed method {methodName}.");
    }
}
