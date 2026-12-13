using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0231, phase P3 (<c>BUTTONS</c> 2.4 sections 2 &amp; 4): verifies trailing markers on menus/external
/// links, link semantics, real <c>ToggleButton</c> controls, destructive button group separation, and safe
/// defaults on two-answer system message boxes.
/// </summary>
public sealed class ButtonSemanticsGateTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void MenuAndExternalLinkStylesCarryRequiredTrailingMarkersAndLinkSemantics()
    {
        var document = XDocument.Parse(AppSourceFile.LoadAll("App.xaml").Single().Text);

        foreach (var menuStyle in new[] { "OperationsGlyphButton", "SleepTimerGlyphButton" })
        {
            var style = document.Descendants().Single(e =>
                e.Name.LocalName == "Style" && e.Attribute(Xaml + "Key")?.Value == menuStyle).ToString();
            Assert.Contains("Icon.nav.dropdown", style, StringComparison.Ordinal);
            Assert.Contains("UiTrailingMarkerMargin", style, StringComparison.Ordinal);
        }

        var openFolder = document.Descendants().Single(e =>
            e.Name.LocalName == "Style" && e.Attribute(Xaml + "Key")?.Value == "OpenFolderGlyphButton").ToString();
        Assert.Contains("Icon.nav.open-external", openFolder, StringComparison.Ordinal);
        Assert.Contains("UiTrailingMarkerMargin", openFolder, StringComparison.Ordinal);

        var link = document.Descendants().Single(e =>
            e.Name.LocalName == "Style" && e.Attribute(Xaml + "Key")?.Value == "SettingsLinkButton").ToString();
        Assert.Contains("Icon.nav.open-external", link, StringComparison.Ordinal);

        var linkButtonSource = AppSourceFile.LoadAll("LinkButton.cs").Single().Text;
        Assert.Contains("AutomationControlType.Hyperlink", linkButtonSource, StringComparison.Ordinal);
        Assert.Contains("OnCreateAutomationPeer", linkButtonSource, StringComparison.Ordinal);

        foreach (var xamlFile in AppSourceFile.LoadAll("*.xaml"))
        {
            if (xamlFile.Name == "App.xaml")
            {
                continue;
            }

            var xamlDoc = XDocument.Parse(xamlFile.Text);
            foreach (var el in xamlDoc.Descendants().Where(e =>
                e.Attribute("Style")?.Value.Contains("SettingsLinkButton", StringComparison.Ordinal) == true))
            {
                Assert.Equal("LinkButton", el.Name.LocalName);
            }
        }
    }

    [Fact]
    public void QuickFiltersAndPlayerControlsPinAreToggleButtonsAndDestructiveRowActionIsSeparatedLast()
    {
        var mainDoc = XDocument.Parse(AppSourceFile.LoadAll("MainWindow.xaml").Single().Text);
        foreach (var toggleName in new[] { "QuickVideoButton", "QuickAudioButton", "QuickOwnButton" })
        {
            var el = mainDoc.Descendants().Single(e => e.Attribute(Xaml + "Name")?.Value == toggleName);
            Assert.Equal("ToggleButton", el.Name.LocalName);
        }

        var playerDoc = XDocument.Parse(AppSourceFile.LoadAll("PlayerWindow.xaml").Single().Text);
        var pin = playerDoc.Descendants().Single(e => e.Attribute(Xaml + "Name")?.Value == "PinControlsButton");
        Assert.Equal("ToggleButton", pin.Name.LocalName);

        var exchangePage = AppSourceFile.LoadAll("KitSettingsExchangePage.cs").Single().Text;
        var actionsMatch = Regex.Match(exchangePage, @"""exchange\.actions""[\s\S]*?\],\s*helpAnchor:\s*""e-exchange-enroll""\)\s*,");
        Assert.True(actionsMatch.Success, "KitSettingsExchangePage.cs no longer declares the exchange.actions row.");
        var commandIds = Regex.Matches(actionsMatch.Value, @"(?:KitSettingsSession\.Command\s*\(\s*""(?<id>[^""]+)""|(?<cancel>CancelExchangeCommand)\(\))")
            .Select(m => m.Groups["cancel"].Success ? "exchange.cancel.run" : m.Groups["id"].Value)
            .ToArray();
        Assert.Equal("exchange.forget", commandIds.Last());
        Assert.Contains("rank: CommandRank.Destructive", actionsMatch.Value, StringComparison.Ordinal);
        Assert.Contains("SetStartsGroup(group.Rows[^2], \"exchange.forget\")", exchangePage, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryTwoAnswerSystemMessageBoxPassesAnExplicitSafeDefault()
    {
        var problems = new List<string>();
        var callPattern = new Regex(@"MessageBox\.Show\s*\((?<args>[^;]*?)\)", RegexOptions.Singleline);
        foreach (var file in AppSourceFile.LoadAll("*.cs"))
        {
            foreach (Match match in callPattern.Matches(file.Masked))
            {
                var args = match.Groups["args"].Value;
                if (!Regex.IsMatch(args, @"MessageBoxButton\.(YesNo|OKCancel|YesNoCancel)\b"))
                {
                    continue;
                }

                if (!Regex.IsMatch(args, @"MessageBoxResult\.(No|Cancel)\b"))
                {
                    problems.Add($"{file.Name}:{file.LineAt(match.Index)}: two-answer MessageBox.Show lacks MessageBoxResult.No/Cancel.");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}
