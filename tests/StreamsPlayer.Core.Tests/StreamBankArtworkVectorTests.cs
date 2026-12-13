using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0327: replays the vendored STREAM-BANK 2.14 item AE (scope clarified in 2.15) artwork
/// conformance vectors for rules 8, 9 and 12 through <see cref="ArtworkManifest"/>,
/// <see cref="ChannelPreviewTilePack"/>, <see cref="ChannelPreviewCoords"/> and
/// <see cref="StreamBankReader"/>.
/// </summary>
public sealed class StreamBankArtworkVectorTests
{
    private static string VectorPath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Vectors", "artwork", fileName);

    private static byte[] ReadVectorBytes(string fileName) =>
        File.ReadAllBytes(VectorPath(fileName));

    private static string ReadVectorText(string fileName) =>
        File.ReadAllText(VectorPath(fileName), Encoding.UTF8);

    [Fact]
    public void VendoredVectors_MatchProvenanceDigests()
    {
        var lines = File.ReadAllLines(VectorPath("PROVENANCE.txt"), Encoding.UTF8);
        var checkedCount = 0;

        foreach (var line in lines)
        {
            if (!line.StartsWith("- ", StringComparison.Ordinal) || !line.Contains(" sha256=", StringComparison.Ordinal))
            {
                continue;
            }

            var rest = line[2..];
            var fileName = rest[..rest.IndexOf(' ')];
            var expectedSha256 = rest[(rest.IndexOf("sha256=", StringComparison.Ordinal) + "sha256=".Length)..].Trim();
            var actualSha256 = Convert.ToHexStringLower(SHA256.HashData(ReadVectorBytes(fileName)));

            Assert.Equal(expectedSha256, actualSha256);
            checkedCount++;
        }

        Assert.Equal(11, checkedCount);
    }

    [Fact]
    public void ManifestValid_ParsesSupportedSchemaAndDiagnosesMatchingPacks()
    {
        var manifest = ArtworkManifest.Parse(ReadVectorText("manifest-valid.json"));
        manifest.EnsureSupported();

        Assert.Equal(1, manifest.SchemaVersion);
        var previewSet = manifest.Set(ArtworkManifest.ChannelPreviewSet);
        Assert.Equal("b306d0431c96447a3bc4b8c51bc19c2662b593640cd6dde4163a6f314ed2af90", previewSet.Stamp);

        var tilesFile = previewSet.File("channel-preview-tiles-valid.zip");
        var coordsFile = previewSet.File("channel-preview-coords-valid.json");

        Assert.Null(tilesFile.Diagnose(ReadVectorBytes("channel-preview-tiles-valid.zip")));
        Assert.Null(coordsFile.Diagnose(ReadVectorBytes("channel-preview-coords-valid.json")));
    }

    [Fact]
    public void ManifestUnparseable_ThrowsJsonExceptionForNothingNewHandling()
    {
        Assert.ThrowsAny<JsonException>(() => ArtworkManifest.Parse(ReadVectorText("manifest-unparseable.json")));
    }

    [Fact]
    public void ManifestHigherSchema_IsRefusedByEnsureSupported()
    {
        var manifest = ArtworkManifest.Parse(ReadVectorText("manifest-higher-schema.json"));

        var error = Assert.Throws<UnsupportedArtworkManifestException>(() => manifest.EnsureSupported());
        Assert.Equal(2, error.SchemaVersion);
    }

    [Fact]
    public void ManifestUnknownSet_ParsesCleanlyWithoutBreakingKnownSets()
    {
        var manifest = ArtworkManifest.Parse(ReadVectorText("manifest-unknown-set.json"));
        manifest.EnsureSupported();

        Assert.True(manifest.Sets.ContainsKey("channelBanner"));
        Assert.True(manifest.Sets.ContainsKey(ArtworkManifest.StreamLogoSet));
        Assert.Throws<InvalidDataException>(() => manifest.Set(ArtworkManifest.ChannelPreviewSet));
    }

    [Fact]
    public void ManifestOverCap_DeclaresTilePackAboveConsumerCeiling()
    {
        var manifest = ArtworkManifest.Parse(ReadVectorText("manifest-over-cap.json"));
        manifest.EnsureSupported();

        var tilesFile = manifest.Set(ArtworkManifest.ChannelPreviewSet).File("channel-preview-tiles-valid.zip");
        Assert.Equal(67_108_865L, tilesFile.Size);
        Assert.True(tilesFile.Size > ChannelPreviewArtworkService.MaximumTilePackBytes);
    }

    [Fact]
    public void ChannelPreviewTilesValid_OpensDecimalSlotsWithWebpPayloads()
    {
        using var pack = ChannelPreviewTilePack.Open(ReadVectorBytes("channel-preview-tiles-valid.zip"));

        Assert.Equal(2, pack.Count);
        Assert.Equal([0, 1], pack.Slots.Order());

        foreach (var slot in new[] { 0, 1 })
        {
            var bytes = pack.Read(slot);
            Assert.NotNull(bytes);
            Assert.True(bytes.Length >= 12);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(bytes, 0, 4));
            Assert.Equal("WEBP", Encoding.ASCII.GetString(bytes, 8, 4));
        }
    }

    [Fact]
    public void TilePackNonDecimalEntry_IgnoresNonDecimalCoverEntry()
    {
        using var pack = ChannelPreviewTilePack.Open(ReadVectorBytes("tile-pack-non-decimal-entry.zip"));

        Assert.Equal(1, pack.Count);
        Assert.Equal([0], pack.Slots.Order());
        Assert.NotNull(pack.Read(0));
    }

    [Fact]
    public void TilePackTruncated_ThrowsInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => ChannelPreviewTilePack.Open(ReadVectorBytes("tile-pack-truncated.zip")));
    }

    [Fact]
    public void ChannelPreviewCoordsValid_MapsSyntheticUrlsToSlots()
    {
        var coords = ChannelPreviewCoords.Parse(ReadVectorText("channel-preview-coords-valid.json"));

        Assert.Equal(2, coords.Count);
        Assert.Equal(0, coords["https://vector.example/tv-a.m3u8"]);
        Assert.Equal(1, coords["https://vector.example/tv-b.m3u8"]);
    }

    [Fact]
    public void CoordsStaleIndex_DegradesOutOfRangeAndNegativeSlotsToNull()
    {
        var coords = ChannelPreviewCoords.Parse(ReadVectorText("coords-stale-index.json"));
        using var pack = ChannelPreviewTilePack.Open(ReadVectorBytes("channel-preview-tiles-valid.zip"));

        Assert.NotNull(pack.Read(coords["https://vector.example/radio-a"]));
        Assert.Null(pack.Read(coords["https://vector.example/stale-past-end"]));
        Assert.Null(pack.Read(coords["https://vector.example/stale-negative"]));
        Assert.Null(pack.Read(coords["https://vector.example/stale-int-max"]));
    }

    [Fact]
    public void CatalogSheetOverCap_KeepsCsvAndDropsOversizedFaviconAtlas()
    {
        using var stream = new MemoryStream(ReadVectorBytes("catalog-sheet-over-cap.zip"), writable: false);
        var bank = StreamBankReader.Read(stream);

        Assert.NotEmpty(bank.Entries);
        Assert.True(bank.CsvWasFirstEntry);
        Assert.Null(bank.FaviconAtlas);
    }
}
