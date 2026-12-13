using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0318: replays the USER-PLAYLIST 0.14 section 11 item 3 key cases through the importer.
/// </summary>
public sealed class M3uPlaylistDedupKeyTests
{
    private static HashSet<string> Existing(params string[] urls) => new(urls, StringComparer.Ordinal);

    [Theory]
    [InlineData("HTTP://EXAMPLE.test:80", "http://example.test/")]
    [InlineData("  https://Example.test:443/live  ", "https://example.test/live")]
    [InlineData("RTSP://Cam.test:554/stream", "rtsp://cam.test/stream")]
    [InlineData("http://example.test?x=1", "http://example.test/?x=1")]
    public void SpellingsOfOneKey_CompareEqual(string left, string right)
    {
        Assert.Equal(M3uPlaylistParser.DedupKey(left), M3uPlaylistParser.DedupKey(right));
    }

    [Theory]
    [InlineData("https://example.test/", "http://example.test/")]
    [InlineData("http://example.test/live", "http://example.test/live/")]
    [InlineData("http://example.test/Live", "http://example.test/live")]
    [InlineData("http://example.test/a?b=1&c=2", "http://example.test/a?c=2&b=1")]
    [InlineData("http://example.test/a?b=1", "http://example.test/a?B=1")]
    [InlineData("http://example.test/a#one", "http://example.test/a#two")]
    [InlineData("http://u:p@example.test/a", "http://example.test/a")]
    [InlineData("http://u:p@example.test/a", "http://u:q@example.test/a")]
    [InlineData("http://example.test/a%2Fb", "http://example.test/a/b")]
    [InlineData("http://example.test:8080/a", "http://example.test/a")]
    [InlineData("rtsp://cam.test", "rtsp://cam.test/")]
    public void DistinctSpellings_CompareDistinct(string left, string right)
    {
        Assert.NotEqual(M3uPlaylistParser.DedupKey(left), M3uPlaylistParser.DedupKey(right));
    }

    [Fact]
    public void AValueWithoutASchemeAndHost_KeepsItsTrimmedSpelling()
    {
        Assert.Equal("Not-A-Url", M3uPlaylistParser.DedupKey("  Not-A-Url "));
        Assert.Equal("http://", M3uPlaylistParser.DedupKey("http://"));
    }

    [Fact]
    public void TheStoredFirstSpelling_MakesALaterOccurrenceSkippedAndKeepsTheOldRow()
    {
        const string playlist = "HTTP://EXAMPLE.test:80\nhttp://example.test/\nhttp://example.test/live\nhttp://example.test/live/\n";

        var preview = M3uPlaylistParser.Analyze(playlist, Existing("http://example.test/live"));

        Assert.Equal(1, preview.DuplicateCount);
        Assert.Equal(1, preview.SkippedCount);
        Assert.Equal(2, preview.NewCount);
        Assert.Equal(["HTTP://EXAMPLE.test:80", "http://example.test/live/"], preview.NewEntries.Select(entry => entry.Url));
    }

    [Fact]
    public void AStoredRowWithUserinfo_IsNotADuplicateOfTheSameAddressWithout()
    {
        var preview = M3uPlaylistParser.Analyze("http://example.test/a\n", Existing("http://u:p@example.test/a"));

        Assert.Equal(0, preview.DuplicateCount);
        Assert.Equal(1, preview.NewCount);
    }
}
