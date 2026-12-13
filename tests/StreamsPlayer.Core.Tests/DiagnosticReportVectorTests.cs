using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0336: replays the three vendored <c>DIAGNOSTIC-REPORT</c> 0.16 reference artifacts
/// (<c>Vectors/diagnostic-report/</c>) against StreamsPlayer's producer behavior and verifies byte-for-byte
/// provenance against <c>PROVENANCE.txt</c>.
/// <para>
/// Producer vs consumer coverage:
/// - <c>environment-sample.txt</c>: producer replayed via <see cref="DiagnosticEnvironmentSummary.Render"/>; consumer n/a.
/// - <c>redaction-structured-value.txt</c>: producer replayed via <see cref="DiagnosticArchiveBuilder.BuildForReview"/>
///   and <see cref="StreamsPlayer.App.CurrentLog"/>; consumer n/a.
/// - <c>diagnostic-envelope.json</c>: producer n/a and consumer n/a (optional JSON clipboard carrier under section 8 A);
///   held byte-for-byte by SHA-256 and count-only schema verification.
/// </para>
/// </summary>
public sealed partial class DiagnosticReportVectorTests
{
    private static string VectorsDir => Path.Combine(AppContext.BaseDirectory, "Vectors", "diagnostic-report");

    [Fact]
    public void VendoredArtifactsMatchRecordedProvenanceHashes()
    {
        var provenancePath = Path.Combine(VectorsDir, "PROVENANCE.txt");
        Assert.True(File.Exists(provenancePath), "Missing Vectors/diagnostic-report/PROVENANCE.txt");

        var entries = ProvenanceHashPattern()
            .Matches(File.ReadAllText(provenancePath))
            .Select(match => (File: match.Groups["file"].Value, Sha256: match.Groups["hash"].Value))
            .ToArray();

        Assert.Equal(3, entries.Length);
        foreach (var (file, expectedHash) in entries)
        {
            var fullPath = Path.Combine(VectorsDir, file);
            Assert.True(File.Exists(fullPath), $"Missing vendored reference artifact: {file}");
            var actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fullPath))).ToLowerInvariant();
            Assert.Equal(expectedHash, actualHash);
        }
    }

    [Fact]
    public void EnvironmentSample_ProducerMatchesReferenceArtifactLineForLine()
    {
        var expectedLines = File.ReadAllText(Path.Combine(VectorsDir, "environment-sample.txt"))
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        var environment = new DiagnosticEnvironment(
            AppVersion: "26.0924.1200",
            OperatingSystem: "Microsoft Windows 11 Pro 10.0.22631",
            Architecture: "X64",
            InterfaceLanguage: AppLanguage.English,
            MediaBackend: MediaBackend.LibVlc,
            SchemaVersion: 3,
            TotalChannels: 19371,
            CatalogChannels: 19350,
            LocalCatalogChannels: 0,
            ManualChannels: 14,
            ImportedChannels: 7,
            PinnedChannels: 5,
            HiddenChannels: 2,
            Collections: 3,
            HistoryEntries: 28,
            CatalogRefreshedUtc: new DateTimeOffset(2026, 9, 23, 14, 30, 0, TimeSpan.Zero),
            GeneratedUtc: new DateTimeOffset(2026, 9, 24, 12, 0, 0, TimeSpan.Zero));

        var actualLines = DiagnosticEnvironmentSummary.Render(environment)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(expectedLines, actualLines);
    }

    [Fact]
    public void RedactionStructuredValue_ArchiveAndLiveSinkMatchReferenceVectors()
    {
        var vectors = ParseRedactionVectors(File.ReadAllText(Path.Combine(VectorsDir, "redaction-structured-value.txt")));
        Assert.Equal(3, vectors.Count);

        RunInTempDirectory(directory =>
        {
            var archiveStateDir = Path.Combine(directory, "archive-state");
            var stagingDir = Path.Combine(directory, "staging");
            Directory.CreateDirectory(archiveStateDir);
            File.WriteAllText(
                Path.Combine(archiveStateDir, DiagnosticLogFiles.CurrentLogName),
                string.Join("\r\n", vectors.Select(v => v.Input)) + "\r\n");

            var package = DiagnosticArchiveBuilder.BuildForReview(
                archiveStateDir,
                stagingDir,
                "app_version=26.1204.0000\r\n",
                new DateTimeOffset(2026, 12, 4, 2, 0, 0, TimeSpan.Zero));

            using var archive = ZipFile.OpenRead(package.ArchivePath);
            using var reader = new StreamReader(archive.GetEntry(DiagnosticLogFiles.CurrentLogName)!.Open());
            var archiveLines = reader.ReadToEnd()
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);

            Assert.Equal(vectors.Count, archiveLines.Length);
            for (var index = 0; index < vectors.Count; index++)
            {
                var vector = vectors[index];
                var actual = archiveLines[index];
                Assert.True(
                    actual == vector.ExpectedField || actual == vector.ExpectedDrop,
                    $"Archive vector #{index + 1} mismatch.\n  expected field: {vector.ExpectedField}\n  expected drop:  {vector.ExpectedDrop}\n  actual:         {actual}");
            }

            var sinkDir = Path.Combine(directory, "sink-state");
            using (var log = new StreamsPlayer.App.CurrentLog(sinkDir))
            {
                foreach (var vector in vectors)
                {
                    log.Information(vector.Input);
                }
            }

            var sinkLines = File.ReadAllLines(Path.Combine(sinkDir, DiagnosticLogFiles.CurrentLogName));
            Assert.Equal(vectors.Count, sinkLines.Length);
            for (var index = 0; index < vectors.Count; index++)
            {
                var vector = vectors[index];
                var line = sinkLines[index];
                const string marker = " [Information] ";
                var markerOffset = line.IndexOf(marker, StringComparison.Ordinal);
                Assert.True(markerOffset > 0, $"Unexpected CurrentLog line shape: {line}");
                var actual = line[(markerOffset + marker.Length)..];
                Assert.True(
                    actual == vector.ExpectedField || actual == vector.ExpectedDrop,
                    $"Live sink vector #{index + 1} mismatch.\n  expected field: {vector.ExpectedField}\n  expected drop:  {vector.ExpectedDrop}\n  actual:         {actual}");
            }
        });
    }

    [Fact]
    public void DiagnosticEnvelope_ReferenceSchemaIsValidCountOnly_CarrierNotImplemented()
    {
        // Producer n/a, consumer n/a: StreamsPlayer does not implement the optional JSON clipboard carrier
        // (DIAGNOSTIC-REPORT section 8 A). This test pins the vendored artifact's schema and count-only shape.
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(VectorsDir, "diagnostic-envelope.json")));
        var root = document.RootElement;

        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("streams-player", root.GetProperty("app").GetProperty("id").GetString());
        Assert.Equal("LibVlc", root.GetProperty("app").GetProperty("mediaBackend").GetString());

        var metrics = root.GetProperty("volumeMetrics");
        foreach (var property in metrics.EnumerateObject())
        {
            Assert.Equal(JsonValueKind.Number, property.Value.ValueKind);
        }
    }

    private static List<RedactionVector> ParseRedactionVectors(string text)
    {
        var vectors = new List<RedactionVector>();
        string? input = null;
        string? expectedField = null;
        string? expectedDrop = null;

        void Flush()
        {
            if (input is not null && expectedField is not null && expectedDrop is not null)
            {
                vectors.Add(new RedactionVector(input, expectedField, expectedDrop));
                input = null;
                expectedField = null;
                expectedDrop = null;
            }
        }

        foreach (var rawLine in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("INPUT=", StringComparison.Ordinal))
            {
                Flush();
                input = line["INPUT=".Length..];
            }
            else if (line.StartsWith("EXPECTED-FIELD=", StringComparison.Ordinal))
            {
                expectedField = line["EXPECTED-FIELD=".Length..];
            }
            else if (line.StartsWith("EXPECTED-DROP=", StringComparison.Ordinal))
            {
                expectedDrop = line["EXPECTED-DROP=".Length..];
                Flush();
            }
        }

        Flush();
        return vectors;
    }

    private static void RunInTempDirectory(Action<string> test)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"StreamsPlayer.DiagVectors.{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            test(directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed record RedactionVector(string Input, string ExpectedField, string ExpectedDrop);

    [GeneratedRegex(@"^\s+(?<file>[A-Za-z0-9._-]+)\s+(?<hash>[0-9a-f]{64})\s+\(\d+\s+bytes\)$", RegexOptions.Multiline)]
    private static partial Regex ProvenanceHashPattern();
}
