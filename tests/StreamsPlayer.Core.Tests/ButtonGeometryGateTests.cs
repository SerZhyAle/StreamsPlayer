using System.Xml.Linq;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0231, phase P3 (<c>BUTTONS</c> 2.4 section 3): verifies shared button styles in <c>App.xaml</c>
/// use <c>Ui*</c> geometry tokens, wrap captions, keep constant borders across states, and avoid pill ends.
/// </summary>
public sealed class ButtonGeometryGateTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void BaseButtonStylesUseSharedTokensWrapCaptionsAndKeepBorderConstant()
    {
        var appText = AppSourceFile.LoadAll("App.xaml").Single().Text;
        var document = XDocument.Parse(appText);

        var baseButton = document.Descendants().Single(e =>
            e.Name.LocalName == "Style"
            && e.Attribute("TargetType")?.Value == "Button"
            && e.Attribute(Xaml + "Key") is null);
        var baseXml = baseButton.ToString();

        Assert.Contains("Value=\"{DynamicResource UiTargetHeight}\"", baseXml, StringComparison.Ordinal);
        Assert.Contains("Value=\"{DynamicResource UiButtonPadding}\"", baseXml, StringComparison.Ordinal);
        Assert.Contains("Value=\"{DynamicResource UiButtonMargin}\"", baseXml, StringComparison.Ordinal);
        Assert.Contains("Value=\"{DynamicResource UiBorderThickness}\"", baseXml, StringComparison.Ordinal);
        Assert.Contains("CornerRadius=\"{DynamicResource UiCornerRadius}\"", baseXml, StringComparison.Ordinal);

        var glyphButton = document.Descendants().Single(e =>
            e.Name.LocalName == "Style" && e.Attribute(Xaml + "Key")?.Value == "GlyphButton").ToString();
        Assert.Contains("Width=\"{DynamicResource UiGlyphSize}\"", glyphButton, StringComparison.Ordinal);
        Assert.Contains("Margin=\"{DynamicResource UiGlyphGapMargin}\"", glyphButton, StringComparison.Ordinal);
        Assert.Contains("TextWrapping=\"Wrap\"", glyphButton, StringComparison.Ordinal);

        var glyphOnly = document.Descendants().Single(e =>
            e.Name.LocalName == "Style" && e.Attribute(Xaml + "Key")?.Value == "GlyphOnlyButton").ToString();
        Assert.Contains("Width=\"{DynamicResource UiGlyphSize}\"", glyphOnly, StringComparison.Ordinal);

        var mainXaml = AppSourceFile.LoadAll("MainWindow.xaml").Single().Text;
        var mainDoc = XDocument.Parse(mainXaml);
        var filtersReveal = mainDoc.Descendants().Single(e =>
            e.Name.LocalName == "Style" && e.Attribute(Xaml + "Key")?.Value == "FiltersRevealButton").ToString();
        Assert.DoesNotContain("BorderThickness", filtersReveal, StringComparison.Ordinal);
    }

    [Fact]
    public void FirstRunCatalogWindowUsesWrappedContentFitAnswerRow()
    {
        var xaml = AppSourceFile.LoadAll("FirstRunCatalogWindow.xaml").Single().Text;
        var document = XDocument.Parse(xaml);
        var wrap = document.Descendants().SingleOrDefault(e => e.Name.LocalName == "WrapPanel");
        Assert.NotNull(wrap);

        var buttonNames = wrap!.Descendants().Where(e => e.Name.LocalName == "Button")
            .Select(b => b.Attribute(Xaml + "Name")?.Value)
            .ToArray();
        Assert.Equal(["SkipButton", "BundledButton", "InternetButton"], buttonNames);

        var code = AppSourceFile.LoadAll("FirstRunCatalogWindow.xaml.cs").Single().Text;
        var skip = code.IndexOf("new DialogAnswer(\"skip\"", StringComparison.Ordinal);
        var bundled = code.IndexOf("new DialogAnswer(\"bundled\"", StringComparison.Ordinal);
        var internet = code.IndexOf("new DialogAnswer(\"internet\"", StringComparison.Ordinal);
        Assert.True(skip > 0 && bundled > skip && internet > bundled,
            "FirstRunCatalogWindow.xaml.cs kit answers must keep skip -> bundled -> internet reading order.");
        Assert.Contains("KitDialogHelper.ShowDialog", code, StringComparison.Ordinal);
    }
}
