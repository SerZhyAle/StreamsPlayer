using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

public sealed class M3uPlaylistParserTests
{
    private static HashSet<string> Existing(params string[] urls) => new(urls, StringComparer.Ordinal);

    [Fact]
    public void Parse_AssociatesExtInfWithNextUrl()
    {
        const string playlist = "#EXTM3U\n#EXTINF:-1,Channel One\nhttps://example.test/live.m3u8\n" +
                                "https://radio.test/live\n";

        var entries = M3uPlaylistParser.Parse(playlist);

        Assert.Equal(2, entries.Count);
        Assert.Equal("Channel One", entries[0].Title);
        Assert.Equal(MediaKind.Video, entries[0].MediaKind);
        Assert.Equal("radio.test", entries[1].Title);
    }

    // SP-0212 (L27): the file ceiling bounds the whole body, not one field of it - an address that
    // spends it on a single line is refused as invalid, exactly like an unlaunchable one.
    [Fact]
    public void Parse_AnAddressOverTheFieldCapIsRefusedAsInvalid()
    {
        var longAddress = "https://example.test/" + new string('a', M3uPlaylistParser.MaximumFieldLength);
        var preview = M3uPlaylistParser.Analyze($"#EXTM3U\n{longAddress}\nhttps://example.test/live\n", Existing());

        Assert.Equal(1, preview.NewCount);
        Assert.Equal(1, preview.InvalidCount);
        Assert.Equal("https://example.test/live", preview.NewEntries[0].Url);
    }

    [Fact]
    public void Parse_ATitleOverTheFieldCapIsDroppedForTheHostsName()
    {
        var longTitle = new string('T', M3uPlaylistParser.MaximumFieldLength + 1);
        var preview = M3uPlaylistParser.Analyze($"#EXTM3U\n#EXTINF:-1,{longTitle}\nhttps://example.test/live\n", Existing());

        var entry = Assert.Single(preview.NewEntries);
        Assert.Equal("example.test", entry.Title);
    }

    [Fact]
    public void Parse_HlsManifestImportsNoChannels()
    {
        const string manifest = "#EXTM3U\n#EXT-X-VERSION:3\nsegment.ts";
        Assert.Empty(M3uPlaylistParser.Parse(manifest));
    }

    [Fact]
    public void Analyze_HlsManifestReportsManifestStatusAndZeroCounts()
    {
        var preview = M3uPlaylistParser.Analyze("#EXTM3U\n#EXT-X-VERSION:3\nsegment.ts", Existing());

        Assert.Equal(M3uImportStatus.HlsManifest, preview.Status);
        Assert.Empty(preview.NewEntries);
        Assert.Equal(0, preview.NewCount);
        Assert.Equal(0, preview.DuplicateCount);
        Assert.Equal(0, preview.InvalidCount);
        Assert.Equal(0, preview.SkippedCount);
    }

    [Fact]
    public void Analyze_CommentOnlyBodyReportsEmpty()
    {
        var preview = M3uPlaylistParser.Analyze("#EXTM3U\n# just a comment\n\n", Existing());
        Assert.Equal(M3uImportStatus.Empty, preview.Status);
    }

    // SP-0126: the title starts after the first comma outside a quoted attribute value.
    [Theory]
    [InlineData("#EXTINF:-1 group-title=\"News, Sport\",BBC", "BBC")]
    [InlineData("#EXTINF:-1 tvg-name=\"a,b\" group-title=\"c,d\",Radio, One", "Radio, One")]
    [InlineData("#EXTINF:-1,Plain", "Plain")]
    public void Analyze_TitleIgnoresCommasInsideQuotedAttributes(string extinf, string expected)
    {
        var preview = M3uPlaylistParser.Analyze($"#EXTM3U\n{extinf}\nhttps://a.test/live\n", Existing());

        Assert.Equal(expected, Assert.Single(preview.NewEntries).Title);
    }

    [Fact]
    public void Analyze_CategorisesNewDuplicateInvalidAndSkipped()
    {
        const string playlist =
            "#EXTM3U\n" +
            "#EXTINF:-1,Fresh\nhttps://a.test/live\n" +   // new
            "https://known.test/live\n" +                 // duplicate (already stored)
            "https://a.test/live\n" +                     // skipped (repeat within file)
            "not-a-url\n" +                               // invalid
            "ftp://nope.test/x\n";                        // invalid (unlaunchable scheme)

        var preview = M3uPlaylistParser.Analyze(playlist, Existing("https://known.test/live"));

        Assert.Equal(M3uImportStatus.Ok, preview.Status);
        Assert.Equal(1, preview.NewCount);
        Assert.Equal("Fresh", preview.NewEntries[0].Title);
        Assert.Equal(1, preview.DuplicateCount);
        Assert.Equal(2, preview.InvalidCount);
        Assert.Equal(1, preview.SkippedCount);
    }

    // SP-0184 S11-7: the same stream spelled with another scheme/host case or an explicit default port is a duplicate.
    [Fact]
    public void Analyze_DeduplicatesByUrlIdentityNotSpelling()
    {
        const string playlist =
            "HTTPS://Known.Test:443/live\n" +   // duplicate of the stored row
            "http://Fresh.test/a\n" +           // new
            "http://fresh.test:80/a\n";          // same identity repeated within the file

        var preview = M3uPlaylistParser.Analyze(playlist, Existing("https://known.test/live"));

        Assert.Equal(1, preview.DuplicateCount);
        Assert.Equal(1, preview.NewCount);
        Assert.Equal(1, preview.SkippedCount);
        Assert.Equal("http://Fresh.test/a", preview.NewEntries[0].Url);
    }

    [Fact]
    public void Analyze_ImportedProvenanceIsAppliedByCaller_EntriesCarryNoOrigin()
    {
        // CatalogEntry has no provenance; the App stamps SourceOrigin.Imported. Guard the parser contract:
        // it emits launchable entries only, classified by URL.
        var preview = M3uPlaylistParser.Analyze("rtsp://cam.test/stream\n", Existing());
        Assert.Single(preview.NewEntries);
        Assert.Equal(MediaKind.Rtsp, preview.NewEntries[0].MediaKind);
    }

    // SP-0184 (S14-2): a body of millions of one-line entries must not become millions of channels.
    [Fact]
    public void Analyze_StopsAtTheEntryCeilingAndSaysSo()
    {
        var lines = Enumerable.Range(0, M3uPlaylistParser.MaximumNewEntries + 5)
            .Select(index => $"https://host.test/{index}");

        var preview = M3uPlaylistParser.Analyze(string.Join('\n', lines), Existing());

        Assert.Equal(M3uImportStatus.Ok, preview.Status);
        Assert.Equal(M3uPlaylistParser.MaximumNewEntries, preview.NewEntries.Count);
        Assert.Equal(M3uPlaylistParser.MaximumNewEntries, preview.NewCount);
        Assert.True(preview.Truncated);
    }

    [Fact]
    public void Analyze_ADuplicateAtTheCeilingDoesNotTruncate()
    {
        var lines = Enumerable.Range(0, M3uPlaylistParser.MaximumNewEntries)
            .Select(index => $"https://host.test/{index}")
            .Append("https://host.test/0");

        var preview = M3uPlaylistParser.Analyze(string.Join('\n', lines), Existing());

        Assert.Equal(M3uPlaylistParser.MaximumNewEntries, preview.NewCount);
        Assert.Equal(1, preview.SkippedCount);
        Assert.False(preview.Truncated);
    }

    [Fact]
    public void Parse_CapturesTvgIdWithoutLeakingToUntaggedEntries()
    {
        const string playlist =
            "#EXTM3U\n" +
            "#EXTINF:-1 tvg-id=\"One.uk\" tvg-name=\"Channel One\",Channel One\n" +
            "https://example.test/one.m3u8\n" +
            "#EXTINF:-1,Channel Two\n" +
            "https://example.test/two.m3u8\n";

        var entries = M3uPlaylistParser.Parse(playlist);

        Assert.Equal(2, entries.Count);
        Assert.Equal("One.uk", entries[0].TvgId);
        Assert.Null(entries[1].TvgId);
    }

    [Fact]
    public void Parse_ExtractsGroupTitleAndCaseInsensitiveAttributes()
    {
        const string playlist =
            "#EXTM3U\n" +
            "#EXTINF:-1 GROUP-TITLE=\"News, Sport\" TVG-ID=\" news.01 \",Morning Show\n" +
            "https://example.test/news.m3u8\n" +
            "#EXTINF:-1 group-title=\"   \" tvg-id=\"\",Plain Show\n" +
            "https://example.test/plain.mp3\n";

        var entries = M3uPlaylistParser.Parse(playlist);

        Assert.Equal(2, entries.Count);
        Assert.Equal("News, Sport", entries[0].Category);
        Assert.Equal("news.01", entries[0].TvgId);
        Assert.Equal("Morning Show", entries[0].Title);
        Assert.Null(entries[1].Category);
        Assert.Null(entries[1].TvgId);
        Assert.Equal("Plain Show", entries[1].Title);
    }

    [Fact]
    public void Analyze_CapturesEntryScopedHttpHeadersAndRejectsUnsafeWithoutAborting()
    {
        var tooLongAgent = new string('A', StreamHttpHeaders.MaximumUserAgentLength + 1);
        var tooLongReferrer = "https://example.test/" + new string('r', StreamHttpHeaders.MaximumReferrerLength);
        var playlist =
            "#EXTM3U\n" +
            "#EXTINF:-1,First\n" +
            "#extvlcopt:http-user-agent=  FirstAgent/1.0  \n" +
            "#EXTVLCOPT:http-user-agent=SecondAgent/2.0\n" +
            "#EXTVLCOPT:http-user-agent=Bad\tTab\n" +
            "#EXTVLCOPT:http-user-agent=Bad\0Null\n" +
            "#EXTVLCOPT:http-user-agent=Bad\u007fDel\n" +
            $"#EXTVLCOPT:http-user-agent={tooLongAgent}\n" +
            "#EXTVLCOPT:http-user-agent=   \n" +
            "#EXTVLCOPT:http-referrer=  https://first.test/page  \n" +
            $"#EXTVLCOPT:http-referrer={tooLongReferrer}\n" +
            "https://example.test/first.m3u8\n" +
            "#EXTINF:-1,Invalid Url\n" +
            "#EXTVLCOPT:http-user-agent=LeakedFromInvalid/1.0\n" +
            "ftp://example.test/invalid.mp3\n" +
            "#EXTINF:-1,Duplicate Url\n" +
            "#EXTVLCOPT:http-referrer=https://leaked-dup.test/\n" +
            "https://example.test/existing.mp3\n" +
            "#EXTINF:-1,Skipped Url\n" +
            "#EXTVLCOPT:http-user-agent=LeakedFromSkipped/1.0\n" +
            "https://example.test/first.m3u8\n" +
            "#EXTINF:-1,Clean Tail\n" +
            "https://example.test/tail.mp3\n";

        var preview = M3uPlaylistParser.Analyze(
            playlist,
            new HashSet<string>(["https://example.test/existing.mp3"], StringComparer.Ordinal));

        Assert.Equal(M3uImportStatus.Ok, preview.Status);
        Assert.Equal(2, preview.NewCount);
        Assert.Equal(1, preview.InvalidCount);
        Assert.Equal(1, preview.DuplicateCount);
        Assert.Equal(1, preview.SkippedCount);
        Assert.Equal(6, preview.IgnoredHeaderCount);

        var first = preview.NewEntries[0];
        Assert.Equal("SecondAgent/2.0", first.HttpHeaders?.UserAgent);
        Assert.Equal("https://first.test/page", first.HttpHeaders?.Referrer);

        var tail = preview.NewEntries[1];
        Assert.Null(tail.HttpHeaders);
    }
}