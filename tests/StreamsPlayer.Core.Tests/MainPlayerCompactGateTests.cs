using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0231, phase P4: verifies MainWindow, PlayerWindow, and CompactPanelWindow adopt <c>UiFontSize</c>,
/// keep command bars free of <c>Viewbox</c> shrinking, wire <c>ButtonStateWidth.Reserve</c>, and keep the
/// player overlay's Record glyph >= 3:1 against its normal, hover, and pressed faces.
/// </summary>
public sealed class MainPlayerCompactGateTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void PrimaryCompanionWindowsBindFontSizeToUiFontSizeAndAvoidCommandRowViewbox()
    {
        foreach (var name in new[] { "MainWindow.xaml", "PlayerWindow.xaml", "CompactPanelWindow.xaml" })
        {
            var xaml = AppSourceFile.LoadAll(name).Single().Text;
            var doc = XDocument.Parse(xaml);
            Assert.Equal("{DynamicResource UiFontSize}", doc.Root?.Attribute("FontSize")?.Value);
        }

        var playerDoc = XDocument.Parse(AppSourceFile.LoadAll("PlayerWindow.xaml").Single().Text);
        var overlay = playerDoc.Descendants().Single(e => e.Attribute(Xaml + "Name")?.Value == "ControlsOverlay");
        Assert.Equal("{DynamicResource UiFontSize}", overlay.Attribute("TextElement.FontSize")?.Value);

        var mainDoc = XDocument.Parse(AppSourceFile.LoadAll("MainWindow.xaml").Single().Text);
        foreach (var viewbox in mainDoc.Descendants().Where(e => e.Name.LocalName == "Viewbox"))
        {
            // Viewbox is only permitted for single icon Path wrappers or channel tile packs, never around command rows.
            Assert.False(viewbox.Descendants().Any(d => d.Name.LocalName is "Button" or "ToggleButton")
                && viewbox.Ancestors().Any(a => a.Attribute(Xaml + "Name")?.Value is "HeaderGrid" or "SearchTools" or "HeaderActions"),
                "A Viewbox wraps a command row in MainWindow.xaml.");
        }
    }

    [Fact]
    public void StatefulButtonsWireButtonStateWidthReservation()
    {
        var playerCode = AppSourceFile.LoadAll("PlayerWindow.xaml.cs").Single().Text;
        Assert.Contains("ButtonStateWidth.Reserve(MuteButton", playerCode, StringComparison.Ordinal);
        Assert.Contains("ButtonStateWidth.Reserve(FullscreenButton", playerCode, StringComparison.Ordinal);

        var mainHeaderCode = AppSourceFile.LoadAll("MainWindow.Header.cs").Single().Text;
        Assert.Contains("ButtonStateWidth.Reserve(AudioTransportButton", mainHeaderCode, StringComparison.Ordinal);
        Assert.Contains("ButtonStateWidth.ReserveCaptions(SleepTimerButton", mainHeaderCode, StringComparison.Ordinal);
    }

    [Fact]
    public void PlayerOverlayRecordButtonHoldsThreeToOneContrastAcrossAllStates()
    {
        var appDoc = XDocument.Parse(AppSourceFile.LoadAll("App.xaml").Single().Text);
        var recordStyle = appDoc.Descendants().Single(e =>
            e.Name.LocalName == "Style" && e.Attribute(Xaml + "Key")?.Value == "PlayerOverlayRecordGlyphButton");
        var hexMatches = Regex.Matches(recordStyle.ToString(), @"Value=""(?<hex>#[0-9A-Fa-f]{8})""");
        var fills = hexMatches.Select(m => m.Groups["hex"].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.NotEmpty(fills);

        foreach (var hex in fills)
        {
            var r = int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var g = int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var b = int.Parse(hex.AsSpan(7, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var contrast = IconographyConformanceTests.Contrast((255, 255, 255), (r, g, b));
            Assert.True(contrast >= 3.0, $"PlayerOverlayRecordGlyphButton contrast for {hex} is {contrast:0.00}:1 (< 3:1).");
        }
    }
}
