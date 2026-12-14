using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0380 (S05-10, S06-3, S07-5, S15-1, S17-3, S19-3, L1): pins kit-dialog carrier lifecycle
/// hygiene and Collections window labels over the App's own sources read as text.
/// </summary>
public sealed class KitDialogLifecycleSourceTests
{
    private static AppSourceFile Source(string fileName) => Assert.Single(AppSourceFile.LoadAll(fileName));

    private static string Body(AppSourceFile file, string declarationPattern)
    {
        var match = Regex.Match(file.Masked, declarationPattern);
        Assert.True(match.Success, $"{file.Name}: no declaration matches {declarationPattern}");

        var open = file.Masked.IndexOf('{', match.Index);
        var arrow = file.Masked.IndexOf("=>", match.Index, StringComparison.Ordinal);
        if (arrow >= 0 && (open < 0 || arrow < open))
        {
            return file.Masked[arrow..file.Masked.IndexOf(';', arrow)];
        }

        var depth = 0;
        for (var position = open; position < file.Masked.Length; position++)
        {
            depth += file.Masked[position] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return file.Masked[open..(position + 1)];
            }
        }

        throw new InvalidOperationException($"{file.Name}: unbalanced braces after {declarationPattern}");
    }

    [Theory]
    [InlineData("BroadcastPasswordWindow.xaml.cs", "BroadcastPasswordWindow")]
    [InlineData("CollectionsWindow.xaml.cs", "CollectionsWindow")]
    [InlineData("BroadcastQrWindow.xaml.cs", "BroadcastQrWindow")]
    [InlineData("ChannelInfoWindow.xaml.cs", "ChannelInfoWindow")]
    [InlineData("ExchangeDiagnosisWindow.xaml.cs", "ExchangeDiagnosisWindow")]
    [InlineData("ExchangeFailureWindow.xaml.cs", "ExchangeFailureWindow")]
    [InlineData("StreamPreferencesWindow.xaml.cs", "StreamPreferencesWindow")]
    [InlineData("TvScheduleBindingWindow.xaml.cs", "TvScheduleBindingWindow")]
    [InlineData("ListeningHistoryWindow.xaml.cs", "ListeningHistoryWindow")]
    [InlineData("LogArchiveReadyWindow.xaml.cs", "LogArchiveReadyWindow")]
    [InlineData("LogArchiveReviewWindow.xaml.cs", "LogArchiveReviewWindow")]
    [InlineData("PlaybackFailureDialog.xaml.cs", "PlaybackFailureDialog")]
    [InlineData("AddStreamWindow.xaml.cs", "AddStreamWindow")]
    [InlineData("ImportPreviewWindow.xaml.cs", "ImportPreviewWindow")]
    [InlineData("ImportUrlWindow.xaml.cs", "ImportUrlWindow")]
    [InlineData("ExchangePasswordWindow.xaml.cs", "ExchangePasswordWindow")]
    [InlineData("FirstRunCatalogWindow.xaml.cs", "FirstRunCatalogWindow")]
    [InlineData("HiddenChannelsWindow.xaml.cs", "HiddenChannelsWindow")]
    public void KitDialogCarriersSkipLegacyInitializeComponentAndCloseInShowDialogFinally(string fileName, string className)
    {
        var file = Source(fileName);
        var ctor = Body(file, $@"(?:public|internal)\s+{className}\s*\(");
        Assert.DoesNotContain("InitializeComponent(", ctor, StringComparison.Ordinal);

        var showDialog = Body(file, @"public\s+new\s+bool\?\s+ShowDialog\s*\(\s*\)");
        var tryAt = showDialog.IndexOf("try", StringComparison.Ordinal);
        var finallyAt = showDialog.IndexOf("finally", Math.Max(0, tryAt), StringComparison.Ordinal);
        var closeAt = showDialog.IndexOf("Close()", Math.Max(0, finallyAt), StringComparison.Ordinal);
        Assert.True(
            tryAt >= 0 && finallyAt > tryAt && closeAt > finallyAt,
            $"{fileName}: ShowDialog() must close the carrier window inside a finally block.");
    }

    [Fact]
    public void TvScheduleBindingWindowDefersOptionAllocationUntilShowDialog()
    {
        var file = Source("TvScheduleBindingWindow.xaml.cs");
        var ctor = Body(file, @"internal\s+TvScheduleBindingWindow\s*\(");

        Assert.DoesNotContain("new Option(", ctor, StringComparison.Ordinal);
        Assert.DoesNotContain("Filter(", ctor, StringComparison.Ordinal);
    }

    [Fact]
    public void ImportUrlWindowPlaylistUrlDoesNotTouchUninitializedLegacyTextBox()
    {
        var file = Source("ImportUrlWindow.xaml.cs");
        var prop = Body(file, @"public\s+string\s+PlaylistUrl\b");

        Assert.DoesNotContain("UrlBox", prop, StringComparison.Ordinal);
    }

    [Fact]
    public void ChannelInfoWindowHandOutConfirmationUsesOwnerInsteadOfUnshownCarrier()
    {
        var file = Source("ChannelInfoWindow.xaml.cs");
        var body = Body(file, @"private\s+bool\s+ConfirmAddressHandOut\s*\(");

        Assert.DoesNotContain("MessageBox.Show(this,", body, StringComparison.Ordinal);
        Assert.Contains("ConfirmQuestionDialog.Show(Owner,", body, StringComparison.Ordinal);
    }

    [Fact]
    public void CollectionsWindowUsesRenameActionLabelCanonicalGlyphAndChannelsHeading()
    {
        var text = Source("CollectionsWindow.xaml.cs").Text;

        Assert.Contains("new KitCommand(\"rename\", LocalizationService.Get(\"CollectionRenameAction\")", text, StringComparison.Ordinal);
        Assert.Contains("Glyph = \"action.rename\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Glyph = \"app.settings\"", text, StringComparison.Ordinal);
        Assert.Contains("new ListColumn<CollectionRowView>(\"count\", LocalizationService.Get(\"MainSectionHeader\")", text, StringComparison.Ordinal);
        Assert.DoesNotContain("FieldCollections", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ExchangePasswordWindowCreatesMarkInKitBodyWithoutLegacyBoxSubscriptions()
    {
        var file = Source("ExchangePasswordWindow.xaml.cs");
        var ctor = Body(file, @"internal\s+ExchangePasswordWindow\s*\(");
        Assert.DoesNotContain("OldBox", ctor, StringComparison.Ordinal);
        Assert.DoesNotContain("NewBox", ctor, StringComparison.Ordinal);
        Assert.DoesNotContain("AgainBox", ctor, StringComparison.Ordinal);

        var kitBody = Body(file, @"private\s+FrameworkElement\s+BuildKitBody\s*\(");
        Assert.Contains("new ExchangeMarkIcon", kitBody, StringComparison.Ordinal);
        Assert.DoesNotContain("HeaderMark", kitBody, StringComparison.Ordinal);
    }
}
