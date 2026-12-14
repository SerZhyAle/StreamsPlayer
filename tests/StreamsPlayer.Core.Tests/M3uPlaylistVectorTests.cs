using System.Security.Cryptography;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0247: replays the USER-PLAYLIST conformance vectors (contract section 4 and the section 9 clarification)
/// through the importer. The files are byte-for-byte copies of the contract store, pinned in
/// <c>Vectors/user-playlist/PROVENANCE.txt</c>.
/// </summary>
public sealed class M3uPlaylistVectorTests
{
    private static string VectorPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Vectors", "user-playlist", name);

    private static M3uImportPreview Import(string name) =>
        M3uPlaylistParser.Analyze(File.ReadAllText(VectorPath(name)), new HashSet<string>(StringComparer.Ordinal), name);

    [Theory]
    [InlineData("hls-manifest-rejection.m3u8", "edd8c5057b07db68d97848fb6ef0f59829ad645ab9731159c210bba5353eeebc")]
    [InlineData("valid-extended-hls-entry.m3u8", "161fbae86acda2bbcdd0a8bc8d32ad6f184d65003cb6eb9dc27c780c94f9340e")]
    [InlineData("valid-extended.m3u8", "dea1d85abc6d34afc51d02d5d4772f2f572977c9014354f663eda61eba36ca15")]
    [InlineData("valid-playlist.sza-playlist.json", "96f8ba19cbde5348c1465b0cabaae531e41f1303b0fc784fcbd0a520ed5b4067")]
    [InlineData("valid-rich-attributes-headers.m3u8", "7d00736901090d1e3be4ea22f1fd420e53e07f3cd35ca3f81c72a3b4efb4b142")]
    public void Vectors_HaveTheirRecordedHashes(string name, string sha256)
    {
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(VectorPath(name)))));
    }

    [Fact]
    public void RichVector_ImportsSafeFieldsWithoutLeakingToTheNextEntry()
    {
        var preview = Import("valid-rich-attributes-headers.m3u8");

        Assert.Equal(3, preview.NewCount);
        Assert.Equal(1, preview.IgnoredHeaderCount);
        Assert.Collection(preview.NewEntries,
            news =>
            {
                Assert.Equal("World News HD", news.Title);
                Assert.Equal("News, Live", news.Category);
                Assert.Equal("news.hd.01", news.TvgId);
                Assert.Equal(new StreamHttpHeaders("StreamsPlayerTest/1.0 (Desktop)",
                    "https://portal.example.test/watch"), news.HttpHeaders);
            },
            jazz =>
            {
                Assert.Equal("Jazz Radio", jazz.Title);
                Assert.Equal("Music", jazz.Category);
                Assert.Equal("music.jazz", jazz.TvgId);
                Assert.Equal(new StreamHttpHeaders(null, "https://music.example.test/player"), jazz.HttpHeaders);
            },
            plain =>
            {
                Assert.Equal("Plain Fallback Station", plain.Title);
                Assert.Null(plain.Category);
                Assert.Null(plain.TvgId);
                Assert.Null(plain.HttpHeaders);
            });
    }

    [Fact]
    public void HlsManifestVector_IsRefusedWithNoRows()
    {
        var preview = Import("hls-manifest-rejection.m3u8");

        Assert.Equal(M3uImportStatus.HlsManifest, preview.Status);
        Assert.Empty(preview.NewEntries);
    }

    [Fact]
    public void HlsEntryVector_ImportsAllThreeRows()
    {
        var preview = Import("valid-extended-hls-entry.m3u8");

        Assert.Equal(M3uImportStatus.Ok, preview.Status);
        Assert.Equal(
            ["https://example.com/news/index.m3u8", "https://example.com/sport/master.m3u8", "https://example.com/audio/live.mp3"],
            preview.NewEntries.Select(entry => entry.Url));
        Assert.Equal("Sport Live (mentions #EXT-X-VERSION in its title)", preview.NewEntries[1].Title);
    }

    [Fact]
    public void ExtendedVector_ImportsAllThreeRowsWithTheirTitles()
    {
        var preview = Import("valid-extended.m3u8");

        Assert.Equal(M3uImportStatus.Ok, preview.Status);
        Assert.Equal(
            ["Radio Paradise (Main Mix)", "Public News Stream", "Local Studio Camera"],
            preview.NewEntries.Select(entry => entry.Title));
        Assert.Equal(MediaKind.Rtsp, preview.NewEntries[2].MediaKind);
    }

    [Fact]
    public void JsonCarrierVector_IsRefusedByNameWithNoRows()
    {
        // USER-PLAYLIST section 10 item 2: this product has no JSON reader, so a file named with the carrier's
        // extension is refused once - by its name, before the body is read as Extended M3U8.
        var preview = Import("valid-playlist.sza-playlist.json");

        Assert.Equal(M3uImportStatus.JsonCarrierUnread, preview.Status);
        Assert.Empty(preview.NewEntries);
        Assert.Equal(0, preview.NewCount + preview.DuplicateCount + preview.InvalidCount + preview.SkippedCount);
    }

    [Fact]
    public void JsonCarrierName_IsDecidedBeforeTheBodyIsRead()
    {
        var preview = M3uPlaylistParser.Analyze(
            "#EXTM3U\nhttps://a.test/live\n", new HashSet<string>(StringComparer.Ordinal), "Mine.SZA-PLAYLIST.JSON");

        Assert.Equal(M3uImportStatus.JsonCarrierUnread, preview.Status);
        Assert.Empty(preview.NewEntries);
    }

    [Fact]
    public void ThePlainJsonBodyWithoutTheCarrierName_IsNotRefusedByName()
    {
        var preview = M3uPlaylistParser.Analyze(
            "#EXTM3U\nhttps://a.test/live\n", new HashSet<string>(StringComparer.Ordinal), "list.json");

        Assert.Equal(M3uImportStatus.Ok, preview.Status);
    }

    [Theory]
    [InlineData("#EXTM3U\n  #EXT-X-TARGETDURATION:10\nseg.ts")]
    [InlineData("#EXTM3U\r\n#ext-x-version:3\r\nseg.ts")]
    public void ALineThatBeginsWithTheTag_MakesAManifest(string body)
    {
        var preview = M3uPlaylistParser.Analyze(body, new HashSet<string>(StringComparer.Ordinal));

        Assert.Equal(M3uImportStatus.HlsManifest, preview.Status);
    }

    [Fact]
    public void TheTagInsideAnAttributeOrUrl_DoesNotMakeAManifest()
    {
        const string body = "#EXTM3U\n#EXTINF:-1 tvg-name=\"#EXT-X-STREAM-INF\",Odd\nhttps://a.test/live?tag=#EXT-X-KEY\n";

        var preview = M3uPlaylistParser.Analyze(body, new HashSet<string>(StringComparer.Ordinal));

        Assert.Equal(M3uImportStatus.Ok, preview.Status);
        Assert.Single(preview.NewEntries);
    }
}
