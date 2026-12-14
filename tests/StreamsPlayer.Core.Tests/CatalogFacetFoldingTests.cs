using System.Security.Cryptography;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0239 / STREAM-BANK 2.13 rule 14 (item W, item AC): verifies the embedded facet tables against
/// their published SHA-256 digests, replays every row of <c>facet-golden.tsv</c>, and guards user-authored
/// preservation and filter selection remapping.
/// </summary>
public sealed class CatalogFacetFoldingTests
{
    private static readonly (string Resource, string ExpectedSha256)[] EmbeddedTables =
    [
        (CatalogFacetFolding.LanguageVocabularyResource, "9dce61314e0b2ac5426221b2cbc1db0f2ace5751313b9d6bd11c038e4d56d016"),
        (CatalogFacetFolding.LanguageAliasesResource, "e8490d425ff98c518829e0be47bad0769d452bf422ae1ee1517bfeeae8aa8f27"),
        (CatalogFacetFolding.CountryAssignedResource, "44402a5d54d260b3e90bba818fc5e36bcee8d6baaead4b1da3280791f6b08d64"),
        (CatalogFacetFolding.CountryAliasesResource, "19d22f5a8b4abc8952659833839b48f14999d0447ac9f830b4d3925d45ae9643"),
        (CatalogFacetFolding.CountryNamesResource, "162d624c3f73e32392bf46175f4ea3803cdf4bc9d20c3a405cadcea8d72ca77d")
    ];

    private const string GoldenVectorSha256 = "1e02d02cb83ed4289eb523ba3d1f2d9588e71b833853d96dab08bd1ce5ea5a53";

    [Fact]
    public void VendoredTablesAndVectors_MatchPublishedStreamBank213Digests()
    {
        var assembly = typeof(CatalogFacetFolding).Assembly;
        foreach (var (resource, expected) in EmbeddedTables)
        {
            using var stream = assembly.GetManifestResourceStream(resource);
            Assert.NotNull(stream);
            var actual = Convert.ToHexStringLower(SHA256.HashData(stream));
            Assert.Equal(expected, actual);
        }

        var goldenPath = Path.Combine(AppContext.BaseDirectory, "Vectors", "stream-bank", "facet-golden.tsv");
        Assert.True(File.Exists(goldenPath));
        using var goldenStream = File.OpenRead(goldenPath);
        Assert.Equal(GoldenVectorSha256, Convert.ToHexStringLower(SHA256.HashData(goldenStream)));
    }

    [Fact]
    public void GoldenVectors_ReplayEveryRowExactly()
    {
        var goldenPath = Path.Combine(AppContext.BaseDirectory, "Vectors", "stream-bank", "facet-golden.tsv");
        var lines = File.ReadAllLines(goldenPath);
        var checkedRows = 0;

        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split('\t');
            Assert.Equal(3, parts.Length);
            var kind = parts[0];
            var raw = parts[1];
            var expected = parts[2].Length == 0 ? null : parts[2];

            var actual = kind switch
            {
                "language" => CatalogFacetFolding.FoldLanguage(raw),
                "country" => CatalogFacetFolding.FoldCountry(raw),
                _ => throw new InvalidOperationException($"Unexpected vector kind '{kind}'.")
            };

            Assert.True(
                string.Equals(expected, actual, StringComparison.Ordinal),
                $"Vector mismatch for {kind} '{raw}': expected '{expected ?? "<null>"}', actual '{actual ?? "<null>"}'.");
            checkedRows++;
        }

        Assert.True(checkedRows >= 108);
    }

    [Fact]
    public void CsvParser_FoldsLanguageAndCountryForCatalogEntries()
    {
        const string csv = "name,url,language,country\r\n" +
                           "Channel One,https://example.test/one,\"English, Gernan\",UK\r\n" +
                           "Channel Two,https://example.test/two,klingon,ZZ\r\n" +
                           "Channel Three,https://example.test/three,,\"US;CA\"\r\n";

        var entries = StreamCatalogCsvParser.Parse(csv);

        Assert.Equal(3, entries.Count);
        Assert.Equal("english,german", entries[0].Language);
        Assert.Equal("GB", entries[0].Country);

        Assert.Equal("english", entries[1].Language);
        Assert.Null(entries[1].Country);

        Assert.Null(entries[2].Language);
        Assert.Null(entries[2].Country);
    }

    [Fact]
    public void Merger_PreservesManualAndImportedFacetsWhileCatalogRowsFold()
    {
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var manual = new StreamChannel
        {
            Id = Guid.NewGuid(),
            Url = "https://manual.test/live",
            Title = "Manual",
            MediaKind = MediaKind.Audio,
            SourceOrigin = SourceOrigin.Manual,
            AddedAt = now,
            Language = "deutsch",
            Country = "Neverland"
        };
        var imported = new StreamChannel
        {
            Id = Guid.NewGuid(),
            Url = "https://imported.test/live",
            Title = "Imported",
            MediaKind = MediaKind.Audio,
            SourceOrigin = SourceOrigin.Imported,
            AddedAt = now,
            Language = "klingon",
            Country = "XX"
        };

        var parsed = StreamCatalogCsvParser.Parse(
            "name,url,language,country\r\n" +
            "Manual,https://manual.test/live,english,US\r\n" +
            "Catalog,https://catalog.test/live,español argentina,Czech Republic\r\n");

        var merged = CatalogMerger.Merge([manual, imported], parsed, now);

        var keptManual = merged.Channels.Single(c => c.Id == manual.Id);
        Assert.Equal("deutsch", keptManual.Language);
        Assert.Equal("Neverland", keptManual.Country);

        var keptImported = merged.Channels.Single(c => c.Id == imported.Id);
        Assert.Equal("klingon", keptImported.Language);
        Assert.Null(CatalogFacetFolding.CanonicalCountryForFilter(keptImported.Country, keptImported.SourceOrigin));

        var catalogRow = merged.Channels.Single(c => c.Url == "https://catalog.test/live");
        Assert.Equal("spanish", catalogRow.Language);
        Assert.Equal("CZ", catalogRow.Country);
    }

    [Fact]
    public void FilterHelpers_PreserveUserOriginAndRemapSavedSelections()
    {
        Assert.Equal(["deutsch"], CatalogFacetFolding.CanonicalLanguagesForFilter("deutsch", SourceOrigin.Manual));
        Assert.Equal(["german"], CatalogFacetFolding.CanonicalLanguagesForFilter("deutsch", SourceOrigin.Catalog));
        Assert.Equal("Neverland", CatalogFacetFolding.CanonicalCountryForFilter("Neverland", SourceOrigin.Manual));
        Assert.Null(CatalogFacetFolding.CanonicalCountryForFilter("Neverland", SourceOrigin.Catalog));

        string[] available = ["english", "german", "spanish"];
        Assert.Equal("german", CatalogFacetFolding.RemapLanguageFilterSelection("deutsch", available));
        Assert.Equal("spanish", CatalogFacetFolding.RemapLanguageFilterSelection("Spanish", available));
        Assert.Equal("klingon", CatalogFacetFolding.RemapLanguageFilterSelection("klingon", available));
    }

    [Fact]
    public void FoldCache_MatchesDirectHelpersMemoisesRepeatedLookupsAndClears()
    {
        var cache = new CatalogFacetFoldCache();

        var firstCatalogLang = cache.Languages("English, deutsch", SourceOrigin.Catalog);
        var secondCatalogLang = cache.Languages("English, deutsch", SourceOrigin.Catalog);
        Assert.Equal(CatalogFacetFolding.CanonicalLanguagesForFilter("English, deutsch", SourceOrigin.Catalog), firstCatalogLang);
        Assert.Same(firstCatalogLang, secondCatalogLang);
        Assert.Equal(1, cache.LanguageFoldCount);

        var manualLang = cache.Languages("English, deutsch", SourceOrigin.Manual);
        Assert.Equal(CatalogFacetFolding.CanonicalLanguagesForFilter("English, deutsch", SourceOrigin.Manual), manualLang);
        Assert.Equal(2, cache.LanguageFoldCount);

        var firstCountry = cache.Country("Czech Republic", SourceOrigin.Catalog);
        var secondCountry = cache.Country("Czech Republic", SourceOrigin.Catalog);
        Assert.Equal("CZ", firstCountry);
        Assert.Equal(firstCountry, secondCountry);
        Assert.Equal(1, cache.CountryFoldCount);

        Assert.Equal("Neverland", cache.Country("Neverland", SourceOrigin.Imported));
        Assert.Equal(2, cache.CountryFoldCount);

        // Blank values never enter the cache or trigger folds.
        Assert.Empty(cache.Languages("   ", SourceOrigin.Catalog));
        Assert.Null(cache.Country(null, SourceOrigin.Catalog));
        Assert.Equal(2, cache.LanguageFoldCount);
        Assert.Equal(2, cache.CountryFoldCount);

        cache.Clear();
        Assert.Equal(0, cache.LanguageFoldCount);
        Assert.Equal(0, cache.CountryFoldCount);
        cache.Languages("English, deutsch", SourceOrigin.Catalog);
        Assert.Equal(1, cache.LanguageFoldCount);
    }
}
