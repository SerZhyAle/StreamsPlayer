using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0221 requirement 3, the seam the acceptance asks for: the face of the sign-in prompt shows no
/// address and no port, and its details show both. The face is composed in WPF code this project does
/// not load, so it is pinned over the App's own sources read as text on the <see cref="AppSourceFile"/>
/// terms (SP-0057): the four face lines are composed only of localized words and the string's own
/// display name, the endpoint may decide only which known/trust wording is shown, and the address and
/// port boxes live inside the collapsed details expander alone.
/// </summary>
public sealed class ExchangePromptFaceSourceTests
{
    private static AppSourceFile Source(string fileName) => Assert.Single(AppSourceFile.LoadAll(fileName));

    [Theory]
    [InlineData("var nameLine =")]
    [InlineData("var trustLine =")]
    [InlineData("return data.HasInvitation")]
    public void TheFaceLinesAreWordsAndTheDisplayName_NeverTheEndpoint(string marker)
    {
        var file = Source("KitSettingsSession.ExchangeExtras.cs");
        var (faceStart, faceEnd) = RangeOf(file, "internal string ExchangePreviewSummary()");
        var body = file.Masked[faceStart..faceEnd];

        var statementStart = body.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(statementStart >= 0, $"The preview segment '{marker}' is gone from ExchangePreviewSummary.");
        var statement = body[statementStart..(body.IndexOf(';', statementStart) + 1)];

        Assert.DoesNotContain("Host", statement, StringComparison.Ordinal);
        Assert.DoesNotContain("Port", statement, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFaceCompositionNeverTouchesTheAddressOrThePortBoxes()
    {
        var file = Source("KitSettingsSession.ExchangeExtras.cs");
        var (faceStart, faceEnd) = RangeOf(file, "internal string ExchangePreviewSummary()");
        var body = file.Masked[faceStart..faceEnd];

        Assert.DoesNotContain("_exchangeAddress", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_exchangePort", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAddressAndThePortLiveOnlyInsideTheDetailsExpander()
    {
        var file = Source("KitSettingsExchangePage.cs");
        var server = RangeOf(file, "private static SettingGroup BuildServerGroup(KitSettingsSession session)");
        var details = RangeOf(file, "private static SettingGroup BuildDetailsGroup(KitSettingsSession session) =>");

        var serverCode = file.Text[server.Start..server.End];
        var detailsCode = file.Text[details.Start..details.End];

        Assert.True(server.End <= details.Start, "BuildServerGroup does not precede BuildDetailsGroup.");
        Assert.Contains("\"exchange.preview\"", serverCode, StringComparison.Ordinal);
        Assert.DoesNotContain("\"exchange.address\"", serverCode, StringComparison.Ordinal);
        Assert.DoesNotContain("\"exchange.port\"", serverCode, StringComparison.Ordinal);

        Assert.Contains("\"exchange.address\"", detailsCode, StringComparison.Ordinal);
        Assert.Contains("\"exchange.port\"", detailsCode, StringComparison.Ordinal);
        // Collapsed by default: the details stay one control away until the person opens them.
        Assert.Contains("Collapsible = true", detailsCode, StringComparison.Ordinal);
        Assert.Contains("InitiallyOpen = false", detailsCode, StringComparison.Ordinal);
    }

    private static (int Start, int End) RangeOf(AppSourceFile file, string declaration)
    {
        var match = Regex.Match(file.Masked, Regex.Escape(declaration));
        Assert.True(match.Success, $"{file.Name}: no declaration matches {declaration}");
        if (declaration.EndsWith("=>", StringComparison.Ordinal))
        {
            var end = file.Masked.IndexOf("};", match.Index, StringComparison.Ordinal);
            Assert.True(end > match.Index, $"{file.Name}: expression body did not end with '}};' after {declaration}");
            return (match.Index, end + 2);
        }

        var open = file.Masked.IndexOf('{', match.Index);
        Assert.True(open >= 0, $"{file.Name}: no opening brace after {declaration}");
        var depth = 0;
        for (var position = open; position < file.Masked.Length; position++)
        {
            depth += file.Masked[position] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return (match.Index, position + 1);
            }
        }

        throw new InvalidOperationException($"{file.Name}: unbalanced braces after {declaration}");
    }
}
