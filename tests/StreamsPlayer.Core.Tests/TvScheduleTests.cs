using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// SP-0075: parsing, binding and storage of the TV schedule. Every case is a way the feature could show a
/// wrong programme (worse than none), keep more than it promised, or reach into the user's catalog.
/// </summary>
public sealed class TvScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 25, 12, 0, 0, TimeSpan.Zero);

    private const string Sample = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE tv SYSTEM "xmltv.dtd">
        <tv generator-info-name="test">
          <channel id="One.uk"><display-name>Channel One</display-name><display-name>C1</display-name></channel>
          <channel id="Two.uk"><display-name>Channel Two HD</display-name></channel>
          <channel id="Dup.a"><display-name>Shared</display-name></channel>
          <channel id="Dup.b"><display-name>Shared</display-name></channel>
          <programme start="20260925140000 +0200" stop="20260925150000 +0200" channel="One.uk"><title lang="en">News</title></programme>
          <programme start="20260925150000 +0200" stop="20260925160000 +0200" channel="One.uk"><title>Film</title><title>Other</title></programme>
          <programme start="20260925100000 +0000" stop="20260925110000 +0000" channel="One.uk"><title>Ended</title></programme>
          <programme start="20260928100000 +0000" stop="20260928110000 +0000" channel="One.uk"><title>Too far</title></programme>
          <programme start="20260925113000" channel="Two.uk"><title>Open</title></programme>
          <programme start="20260925123000" stop="20260925130000" channel="Two.uk"><title>After</title></programme>
          <programme start="20260925120000 +0000" stop="20260925130000 +0000"><title>No channel</title></programme>
          <programme start="bad" stop="20260925130000 +0000" channel="One.uk"><title>Bad time</title></programme>
        </tv>
        """;

    private static IReadOnlyList<TvScheduleChannel> ParseSample() =>
        XmltvParser.Parse(Encoding.UTF8.GetBytes(Sample), Now);

    private static StreamChannel Channel(string title, MediaKind kind = MediaKind.Video, string? url = null) => new()
    {
        Id = Guid.NewGuid(),
        Url = url ?? $"https://example.test/{Uri.EscapeDataString(title)}.m3u8",
        Title = title,
        MediaKind = kind,
        SourceOrigin = SourceOrigin.Manual,
        AddedAt = Now
    };

    [Fact]
    public void ParseKeepsOffsetsAndTheWindowAndDropsBrokenProgrammes()
    {
        var channels = ParseSample();
        var one = channels.Single(channel => channel.Id == "One.uk");

        Assert.Equal(["Channel One", "C1"], one.Names);
        Assert.Equal(["News", "Film"], one.Programmes.Select(programme => programme.Title));
        Assert.Equal(new DateTimeOffset(2026, 9, 25, 12, 0, 0, TimeSpan.Zero), one.Programmes[0].Start.ToUniversalTime());
        Assert.Equal(TimeSpan.FromHours(2), one.Programmes[0].Start.Offset);
    }

    [Fact]
    public void OpenEndedProgrammeIsClosedByItsSuccessorAndATimeWithoutOffsetIsUtc()
    {
        var two = ParseSample().Single(channel => channel.Id == "Two.uk");

        Assert.Equal("Open", two.Programmes[0].Title);
        Assert.Equal(new DateTimeOffset(2026, 9, 25, 12, 30, 0, TimeSpan.Zero), two.Programmes[0].Stop);
    }

    [Fact]
    public void AnOpenEndedProgrammeIsClosedByItsRealSuccessorEvenWhenThatHasEnded()
    {
        // A has no stop; B, which really follows it, is already over. If B were dropped before A is closed,
        // C would close A instead and A would read as on air now - a wrong title, worse than none.
        const string body = """
            <tv>
              <programme start="20260925100000 +0000" channel="x"><title>A</title></programme>
              <programme start="20260925110000 +0000" stop="20260925113000 +0000" channel="x"><title>B</title></programme>
              <programme start="20260925130000 +0000" stop="20260925140000 +0000" channel="x"><title>C</title></programme>
            </tv>
            """;

        var channel = Assert.Single(XmltvParser.Parse(Encoding.UTF8.GetBytes(body), Now));
        var reading = TvScheduleQueries.NowAndNext(channel.Programmes, Now);

        Assert.Null(reading.Now);
        Assert.Equal("C", reading.Next?.Title);
    }

    // SP-0184 (S16-4): one text element longer than the limit clips to nothing, which is "no title".
    [Fact]
    public void ATitleThatClipsToNothingIsNoTitleAndDropsTheProgramme()
    {
        var oversizedElement = "e" + new string('\u0301', TvScheduleLimits.MaximumTextLength + 80);
        var body = $"""
            <tv>
              <programme start="20260925130000 +0000" stop="20260925140000 +0000" channel="x"><title>{oversizedElement}</title></programme>
              <programme start="20260925140000 +0000" stop="20260925150000 +0000" channel="x"><title>Fine</title></programme>
            </tv>
            """;

        var channel = Assert.Single(XmltvParser.Parse(Encoding.UTF8.GetBytes(body), Now));

        Assert.Equal("Fine", Assert.Single(channel.Programmes).Title);
    }

    [Fact]
    public void GzipBodyIsReadTheSameAsPlain()
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(Encoding.UTF8.GetBytes(Sample));
        }

        var channels = XmltvParser.Parse(buffer.ToArray(), Now);

        Assert.Equal(ParseSample().Count, channels.Count);
    }

    [Theory]
    [InlineData("<html><body>not a schedule</body></html>")]
    [InlineData("this is not xml")]
    public void NonXmltvIsRejected(string body)
    {
        Assert.Throws<InvalidDataException>(() => XmltvParser.Parse(Encoding.UTF8.GetBytes(body), Now));
    }

    [Theory]
    [InlineData("20260925140000 +0200", 12)]
    [InlineData("20260925140000 -0130", 15)]
    [InlineData("20260925140000", 14)]
    [InlineData("20260925140000 UTC", 14)]
    [InlineData("20260925140000 +1400", 0)]
    public void TimesResolveToTheRightUtcHour(string value, int utcHour)
    {
        var parsed = XmltvParser.ParseTime(value);

        Assert.NotNull(parsed);
        Assert.Equal(utcHour, parsed.Value.UtcDateTime.Hour);
    }

    [Theory]
    [InlineData("20260925140000 CEST")]
    [InlineData("2026-09-25")]
    [InlineData("")]
    [InlineData("20260925140000 +1430")]
    [InlineData("20260925140000 -1430")]
    [InlineData("00010101000000 +0100")]
    [InlineData("99991231235959 -0100")]
    public void UnreadableTimesAreRefusedRatherThanGuessed(string value)
    {
        Assert.Null(XmltvParser.ParseTime(value));
    }

    [Fact]
    public void AProgrammeWithAnUnrepresentableTimeCostsOnlyItself()
    {
        const string body = """
            <tv>
              <programme start="20260925130000 +1430" stop="20260925140000 +0000" channel="x"><title>Bad start</title></programme>
              <programme start="20260925130000 +0000" stop="20260925140000 +1430" channel="x"><title>Bad stop</title></programme>
              <programme start="00010101000000 +0100" stop="20260925140000 +0000" channel="x"><title>Year one</title></programme>
              <programme start="20260925130000 +0000" stop="20260925140000 +0000" channel="x"><title>Good</title></programme>
            </tv>
            """;
        var report = new XmltvParseReport();

        var channel = Assert.Single(XmltvParser.Parse(Encoding.UTF8.GetBytes(body), Now, report: report));

        Assert.Equal(["Good"], channel.Programmes.Select(programme => programme.Title));
        Assert.Equal(3, report.SkippedProgrammes);
    }

    [Fact]
    public void ATitleIsCutOnACharacterBoundary()
    {
        // The emoji is two UTF-16 units starting at index 119, so the 120-unit limit falls inside it.
        var title = new string('a', TvScheduleLimits.MaximumTextLength - 1) + "\U0001F600" + "tail";
        var body = $"""
            <tv>
              <channel id="x"><display-name>{title}</display-name></channel>
              <programme start="20260925130000 +0000" stop="20260925140000 +0000" channel="x"><title>{title}</title></programme>
            </tv>
            """;

        var channel = Assert.Single(XmltvParser.Parse(Encoding.UTF8.GetBytes(body), Now));

        var expected = new string('a', TvScheduleLimits.MaximumTextLength - 1);
        Assert.Equal(expected, channel.Programmes.Single().Title);
        Assert.Equal(expected, channel.Names.Single());
    }

    [Theory]
    [InlineData("Channel One HD", "channelone")]
    [InlineData("Channel One (1080p) [Geo-blocked]", "channelone")]
    [InlineData("Première  Télé", "premieretele")]
    [InlineData("TV5 Monde", "tv5monde")]
    [InlineData("HD", "hd")]
    [InlineData("  ", null)]
    public void NamesNormalize(string input, string? expected)
    {
        Assert.Equal(expected, TvScheduleMatcher.NormalizeName(input));
    }

    [Fact]
    public void AmbiguousNamesBindNothingAndRadioNeverAutoMatches()
    {
        var document = new TvScheduleDocument(TvScheduleDocument.CurrentSchemaVersion, "https://s.test/g.xml", Now, ParseSample());
        var catalog = new[]
        {
            Channel("Channel One FHD"),
            Channel("Channel Two"),
            Channel("Shared"),
            Channel("Channel One", MediaKind.Audio),
            Channel("Unknown station")
        };

        var index = TvScheduleIndex.Build(document, [], catalog);

        Assert.Equal("One.uk", index.ChannelFor(catalog[0].Url)?.Id);
        Assert.Equal("Two.uk", index.ChannelFor(catalog[1].Url)?.Id);
        Assert.Null(index.ChannelFor(catalog[2].Url));
        Assert.Null(index.ChannelFor(catalog[3].Url));
        Assert.Null(index.ChannelFor(catalog[4].Url));
        Assert.Equal(2, index.MatchedCount);
        Assert.Equal(4, index.EligibleCount);
    }

    [Fact]
    public void UserBindingWinsIncludingAnExplicitNone()
    {
        var document = new TvScheduleDocument(TvScheduleDocument.CurrentSchemaVersion, "https://s.test/g.xml", Now, ParseSample());
        var matched = Channel("Channel One");
        var rebound = Channel("Something else");

        var index = TvScheduleIndex.Build(
            document,
            [new TvScheduleBinding(matched.Url, null), new TvScheduleBinding(rebound.Url.Replace("https://example.test", "HTTPS://EXAMPLE.TEST"), "Two.uk")],
            [matched, rebound]);

        Assert.Null(index.ChannelFor(matched.Url));
        Assert.Equal("Two.uk", index.ChannelFor(rebound.Url)?.Id);
    }

    [Fact]
    public void NowAndNextFollowTheClockAndStaleDataShowsNothing()
    {
        var one = ParseSample().Single(channel => channel.Id == "One.uk");

        var atNoon = TvScheduleQueries.NowAndNext(one.Programmes, Now);
        Assert.Equal("News", atNoon.Now?.Title);
        Assert.Equal("Film", atNoon.Next?.Title);

        var atChange = TvScheduleQueries.NowAndNext(one.Programmes, Now.AddHours(1));
        Assert.Equal("Film", atChange.Now?.Title);
        Assert.Null(atChange.Next);

        Assert.True(TvScheduleQueries.NowAndNext(one.Programmes, Now.AddDays(1)).IsEmpty);
    }

    [Fact]
    public void RunningOutIsReportedNearTheEndOfTheData()
    {
        var document = new TvScheduleDocument(TvScheduleDocument.CurrentSchemaVersion, "https://s.test/g.xml", Now, ParseSample());
        var index = TvScheduleIndex.Build(document, [], []);

        Assert.True(index.IsRunningOut(Now));
        Assert.False(TvScheduleIndex.Empty.IsRunningOut(Now));
    }

    [Fact]
    public void ProgrammeCapKeepsTheEarliest()
    {
        var builder = new StringBuilder("<tv>");
        var total = TvScheduleLimits.MaximumProgrammes + 50;
        for (var index = 0; index < total; index++)
        {
            var start = Now.AddMinutes(index % 2000).ToString("yyyyMMddHHmmss") + " +0000";
            var stop = Now.AddMinutes(index % 2000 + 1).ToString("yyyyMMddHHmmss") + " +0000";
            builder.Append($"<programme start=\"{start}\" stop=\"{stop}\" channel=\"c{index / 2000}\"><title>t</title></programme>");
        }

        builder.Append("</tv>");

        var report = new XmltvParseReport();
        var channels = XmltvParser.Parse(Encoding.UTF8.GetBytes(builder.ToString()), Now, report: report);

        Assert.Equal(TvScheduleLimits.MaximumProgrammes, channels.Sum(channel => channel.Programmes.Count));
        Assert.Equal(TvScheduleLimits.MaximumProgrammes, report.PeakProgrammesHeld);
    }

    [Fact]
    public void ProgrammeCapIsEnforcedWhileReadingAndTheLatestStartsAreTheOnesDropped()
    {
        // Latest start first in the file: a parser that held everything and cut afterwards would still
        // pass a count check, so the survivors are checked too.
        var builder = new StringBuilder("<tv>");
        var total = TvScheduleLimits.MaximumProgrammes + 10;
        for (var index = total - 1; index >= 0; index--)
        {
            // One second apart, so all of them fall inside the reading window.
            var start = Now.AddSeconds(index).ToString("yyyyMMddHHmmss") + " +0000";
            var stop = Now.AddSeconds(index + 1).ToString("yyyyMMddHHmmss") + " +0000";
            builder.Append($"<programme start=\"{start}\" stop=\"{stop}\" channel=\"c\"><title>t{index}</title></programme>");
        }

        builder.Append("</tv>");
        var report = new XmltvParseReport();

        var channel = Assert.Single(XmltvParser.Parse(Encoding.UTF8.GetBytes(builder.ToString()), Now, report: report));

        Assert.Equal(TvScheduleLimits.MaximumProgrammes, report.PeakProgrammesHeld);
        Assert.Equal(TvScheduleLimits.MaximumProgrammes, channel.Programmes.Count);
        Assert.Equal("t0", channel.Programmes[0].Title);
        Assert.Equal($"t{TvScheduleLimits.MaximumProgrammes - 1}", channel.Programmes[^1].Title);
    }

    [Fact]
    public void ACancelledTokenStopsTheParseLongBeforeTheEndOfTheGuide()
    {
        var builder = new StringBuilder("<tv>");
        for (var index = 0; index < 20_000; index++)
        {
            var start = Now.AddMinutes(index % 1000).ToString("yyyyMMddHHmmss") + " +0000";
            builder.Append($"<programme start=\"{start}\" channel=\"c{index}\"><title>t</title></programme>");
        }

        builder.Append("</tv>");
        var bytes = Encoding.UTF8.GetBytes(builder.ToString());
        using var source = new CancellingStream(bytes);

        Assert.Throws<OperationCanceledException>(
            () => XmltvParser.Parse(source, Now, source.Token));

        Assert.True(source.BytesRead < bytes.Length / 2, $"read {source.BytesRead} of {bytes.Length} bytes");
    }

    [Fact]
    public void AnAlreadyCancelledTokenReadsNothing()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => XmltvParser.Parse(Encoding.UTF8.GetBytes(Sample), Now, cancelled.Token));
    }

    /// <summary>Cancels its own token on the first read, so the parser has to notice between reads.</summary>
    private sealed class CancellingStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream _inner = new(bytes, writable: false);
        private readonly CancellationTokenSource _cancellation = new();

        public CancellationToken Token => _cancellation.Token;
        public long BytesRead => _inner.Position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _inner.Position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _cancellation.Cancel();
            return _inner.Read(buffer, offset, count);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _cancellation.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task StoreRoundTripsReadsCorruptionAsNothingAndDeletesBothFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sp0075-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TvScheduleStore(directory);
            var document = new TvScheduleDocument(TvScheduleDocument.CurrentSchemaVersion, "https://s.test/g.xml", Now, ParseSample());

            Assert.True(await store.SaveScheduleAsync(document));
            Assert.True(await store.SaveBindingsAsync([new TvScheduleBinding("https://a.test/x", null)]));

            var loaded = await store.LoadScheduleAsync();
            Assert.NotNull(loaded);
            Assert.Equal(document.Channels.Count, loaded.Channels.Count);
            Assert.Equal(document.Channels[0].Programmes[0], loaded.Channels[0].Programmes[0]);
            Assert.Null((await store.LoadBindingsAsync()).Single().ScheduleChannelId);

            await File.WriteAllTextAsync(store.SchedulePath, "{ not json");
            Assert.Null(await store.LoadScheduleAsync());

            await File.WriteAllTextAsync(store.SchedulePath, "{\"schemaVersion\":99,\"sourceUrl\":\"x\",\"channels\":[]}");
            Assert.Null(await store.LoadScheduleAsync());

            Assert.Equal(2, store.Delete());
            Assert.False(store.HasAnyFile);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("https://example.test/guide.xml.gz", true)]
    [InlineData("http://example.test/guide.xml", true)]
    [InlineData("file:///C:/guide.xml", false)]
    [InlineData("ftp://example.test/guide.xml", false)]
    [InlineData("guide.xml", false)]
    [InlineData("", false)]
    public void OnlyHttpSourcesAreAccepted(string text, bool accepted)
    {
        Assert.Equal(accepted, TvScheduleService.TryParseSource(text, out _));
    }

    // SP-0175: a file that could not be read - locked or malformed - is never saved over. The next
    // manual bind used to write the in-memory bindings plus one entry over the file, silently losing
    // every binding the user had made; the store now refuses the save as false, exactly like a write
    // that did not land, and the file stays byte-identical until a read has succeeded.
    [Fact]
    public async Task AMalformedBindingsFile_RefusesTheNextSaveAndStaysByteIdentical()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sp0175-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TvScheduleStore(directory);
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(store.BindingsPath, "{ not json");
            var before = await File.ReadAllBytesAsync(store.BindingsPath);

            Assert.Empty(await store.LoadBindingsAsync());
            Assert.False(await store.SaveBindingsAsync([new TvScheduleBinding("https://a.test/x", null)]));

            Assert.Equal(before, await File.ReadAllBytesAsync(store.BindingsPath));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ALockedBindingsFile_RefusesTheNextSaveAndStaysByteIdentical()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sp0175-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TvScheduleStore(directory);
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(store.BindingsPath, "[]");
            using (File.Open(store.BindingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Empty(await store.LoadBindingsAsync());
                Assert.False(await store.SaveBindingsAsync([new TvScheduleBinding("https://a.test/x", null)]));
            }

            Assert.Equal("[]", await File.ReadAllTextAsync(store.BindingsPath));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    // The downloaded schedule is external data replaced wholesale, so a zero-byte file holds nothing to
    // preserve (SP-0175): both files count as absent and a save may create them.
    [Fact]
    public async Task ZeroByteFiles_CountAsAbsentAndMayBeSavedOver()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sp0175-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TvScheduleStore(directory);
            Directory.CreateDirectory(directory);
            await File.WriteAllBytesAsync(store.SchedulePath, []);
            await File.WriteAllBytesAsync(store.BindingsPath, []);

            Assert.Null(await store.LoadScheduleAsync());
            Assert.Empty(await store.LoadBindingsAsync());
            Assert.True(await store.SaveScheduleAsync(new TvScheduleDocument(
                TvScheduleDocument.CurrentSchemaVersion, "https://s.test/g.xml", Now, ParseSample())));
            Assert.True(await store.SaveBindingsAsync([new TvScheduleBinding("https://a.test/x", null)]));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    // Release audit 26.1001.0140: Remove is the escape from an unreadable file, so it must also clear the refusal,
    // or every later Bind or Download in the same session still fails with "could not be saved".
    [Fact]
    public async Task Delete_ClearsTheRefusalAnUnreadableFileSet()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sp0175-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TvScheduleStore(directory);
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(store.BindingsPath, "{ not json");
            await File.WriteAllTextAsync(store.SchedulePath, "{ not json");
            Assert.Empty(await store.LoadBindingsAsync());
            Assert.Null(await store.LoadScheduleAsync());
            Assert.False(await store.SaveBindingsAsync([new TvScheduleBinding("https://a.test/x", null)]));

            Assert.Equal(2, store.Delete());

            Assert.True(await store.SaveBindingsAsync([new TvScheduleBinding("https://a.test/x", null)]));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    // SP-0175: a document that parses but holds null entries must load as empty rather than throw in the
    // index build; the load already dropped such entries, and this pins it.
    [Fact]
    public async Task ADocumentOfNullBindingEntries_LoadsAsEmptyWithoutThrowing()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sp0175-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TvScheduleStore(directory);
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(store.BindingsPath, "[null]");

            Assert.Empty(await store.LoadBindingsAsync());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void TryParseSources_ParsesUpToFiveDeduplicatesAndRejectsInvalidOrExcess()
    {
        var validText = """

            https://one.test/a.xml
            http://two.test/b.xml.gz
            HTTPS://ONE.TEST/a.xml
            https://three.test/c.xml
            """;
        Assert.True(TvScheduleService.TryParseSources(validText, out var parsed, out var error, out var invalid));
        Assert.Equal(TvScheduleSourcesError.None, error);
        Assert.Null(invalid);
        Assert.Equal(3, parsed.Count);
        Assert.Equal("https://one.test/a.xml", parsed[0].ToString());

        Assert.False(TvScheduleService.TryParseSources("   \n  ", out _, out error, out _));
        Assert.Equal(TvScheduleSourcesError.Empty, error);

        Assert.False(TvScheduleService.TryParseSources("https://ok.test/a.xml\nftp://bad.test/b.xml", out _, out error, out invalid));
        Assert.Equal(TvScheduleSourcesError.InvalidAddress, error);
        Assert.Equal("ftp://bad.test/b.xml", invalid);

        var sixLines = string.Join('\n', Enumerable.Range(1, TvScheduleLimits.MaximumSources + 1).Select(i => $"https://s{i}.test/g.xml"));
        Assert.False(TvScheduleService.TryParseSources(sixLines, out _, out error, out _));
        Assert.Equal(TvScheduleSourcesError.TooManySources, error);
    }

    // STRWIN-0417 (S20-1): one station under a different identifier in each guide must not end up bound to neither.
    [Fact]
    public void TvScheduleMerger_SameStationUnderTwoIdsKeepsTheNameOnTheEarlierSource()
    {
        var first = new[] { new TvScheduleChannel("1tv", ["Station One"], [new TvProgramme(Now, Now.AddHours(1), "First")]) };
        var second = new[] { new TvScheduleChannel("ch001", ["Station One HD"], [new TvProgramme(Now, Now.AddHours(1), "Second")]) };

        var merged = TvScheduleMerger.Merge([first, second], Now);

        Assert.Equal(["1tv", "ch001"], merged.Select(c => c.Id));
        Assert.Equal("1tv", Assert.Single(TvScheduleMatcher.BuildNameIndex(merged)).Value);
        // The later identifier still resolves a channel that carries it.
        Assert.Equal("Second", Assert.Single(merged[1].Programmes).Title);
    }

    [Fact]
    public void TvScheduleMerger_AChannelWithNoProgrammesDoesNotTakeTheNameFromALaterSource()
    {
        var first = new[] { new TvScheduleChannel("1tv", ["Station One"], []) };
        var second = new[] { new TvScheduleChannel("ch001", ["Station One"], [new TvProgramme(Now, Now.AddHours(1), "Show")]) };

        var merged = TvScheduleMerger.Merge([first, second], Now);

        Assert.Equal("ch001", Assert.Single(TvScheduleMatcher.BuildNameIndex(merged)).Value);
    }

    // STRWIN-0417 (S20-3): priority covers overlapping programmes, not only identical slots; gaps are still filled.
    [Fact]
    public void TvScheduleMerger_LaterSourceProgrammeOverlappingAnEarlierOneIsDropped()
    {
        var first = new[]
        {
            new TvScheduleChannel("c1", ["One"], [
                new TvProgramme(Now, Now.AddHours(1), "News"),
                new TvProgramme(Now.AddHours(2), Now.AddHours(3), "Film")
            ])
        };
        var second = new[]
        {
            new TvScheduleChannel("c1", ["One"], [
                new TvProgramme(Now.AddMinutes(5), Now.AddHours(1), "News shifted"),
                new TvProgramme(Now.AddHours(1), Now.AddHours(2), "Gap filler"),
                new TvProgramme(Now.AddMinutes(150), Now.AddHours(4), "Overlaps film"),
                new TvProgramme(Now.AddHours(3), Now.AddHours(4), "After film")
            ])
        };

        var merged = TvScheduleMerger.Merge([first, second], Now);

        Assert.Equal(["News", "Gap filler", "Film", "After film"], Assert.Single(merged).Programmes.Select(p => p.Title));
    }

    [Fact]
    public void TvScheduleMerger_MergesSourcesAndEarlierSourceWinsDuplicateSlot()
    {
        var first = new[]
        {
            new TvScheduleChannel("c1", ["First Name"], [
                new TvProgramme(Now, Now.AddHours(1), "First Show"),
                new TvProgramme(Now.AddHours(40), Now.AddHours(41), "Beyond 36h")
            ])
        };
        var second = new[]
        {
            new TvScheduleChannel("c1", ["First Name", "Alt Name"], [
                new TvProgramme(Now, Now.AddHours(1), "Duplicate Overridden"),
                new TvProgramme(Now.AddHours(1), Now.AddHours(2), "Second Show")
            ]),
            new TvScheduleChannel("c2", ["Second Channel"], [
                new TvProgramme(Now.AddHours(2), Now.AddHours(3), "Other Show")
            ])
        };

        var merged = TvScheduleMerger.Merge([first, second], Now);

        Assert.Equal(2, merged.Count);
        var c1 = merged.Single(c => c.Id == "c1");
        Assert.Equal(["First Name", "Alt Name"], c1.Names);
        Assert.Equal(["First Show", "Second Show"], c1.Programmes.Select(p => p.Title));
        Assert.Single(merged.Single(c => c.Id == "c2").Programmes);
    }

    [Fact]
    public async Task DownloadManyAsync_MergesValidSourcesAndReportsPartialFailures()
    {
        var xmlA = $"""
            <tv>
              <channel id="a.tv"><display-name>Alpha</display-name></channel>
              <programme start="{Now:yyyyMMddHHmmss} +0000" stop="{Now.AddHours(1):yyyyMMddHHmmss} +0000" channel="a.tv"><title>Show A</title></programme>
            </tv>
            """;
        var xmlB = $"""
            <tv>
              <channel id="b.tv"><display-name>Beta</display-name></channel>
              <programme start="{Now.AddHours(1):yyyyMMddHHmmss} +0000" stop="{Now.AddHours(2):yyyyMMddHHmmss} +0000" channel="b.tv"><title>Show B</title></programme>
            </tv>
            """;

        using var handler = new StubHttpMessageHandler(uri => uri.Host switch
        {
            "a.test" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(xmlA, Encoding.UTF8, "application/xml") },
            "b.test" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(xmlB, Encoding.UTF8, "application/xml") },
            "bad.test" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not xml", Encoding.UTF8, "text/plain") }
        });
        using var client = new HttpClient(handler);
        var service = new TvScheduleService(client);

        var bothOk = await service.DownloadManyAsync(
            [new Uri("https://a.test/g.xml"), new Uri("https://b.test/g.xml")],
            Now, progress: null, CancellationToken.None);
        Assert.Equal(2, bothOk.LoadedSources.Count);
        Assert.Empty(bothOk.Failures);
        Assert.Equal(2, bothOk.Document.Channels.Count);
        Assert.Equal(["https://a.test/g.xml", "https://b.test/g.xml"], bothOk.Document.EffectiveSourceUrls);

        var partial = await service.DownloadManyAsync(
            [new Uri("https://a.test/g.xml"), new Uri("https://bad.test/g.xml"), new Uri("https://broken.test/g.xml")],
            Now, progress: null, CancellationToken.None);
        Assert.Single(partial.LoadedSources);
        Assert.Equal(2, partial.Failures.Count);
        Assert.Single(partial.Document.Channels);
        Assert.Equal("a.tv", partial.Document.Channels[0].Id);
    }

    [Fact]
    public void TvScheduleIndex_MatchesByTvgIdAheadOfNameAndHonoursManualOverride()
    {
        var document = new TvScheduleDocument(
            TvScheduleDocument.CurrentSchemaVersion,
            "https://s.test/g.xml",
            Now,
            ParseSample());
        var byGuideId = Channel("Completely Different Name") with { TvgId = "One.uk" };
        var byCaseFoldedGuideId = Channel("Another Name") with { TvgId = "two.uk" };
        var fallbackByName = Channel("Channel Two");
        var manualNoneBeatsTvgId = Channel("Manual Override") with { TvgId = "One.uk" };
        var radioWithTvgId = Channel("Radio One", MediaKind.Audio) with { TvgId = "One.uk" };

        var index = TvScheduleIndex.Build(
            document,
            [new TvScheduleBinding(manualNoneBeatsTvgId.Url, null)],
            [byGuideId, byCaseFoldedGuideId, fallbackByName, manualNoneBeatsTvgId, radioWithTvgId]);

        Assert.Equal("One.uk", index.ChannelFor(byGuideId.Url)?.Id);
        Assert.Equal("Two.uk", index.ChannelFor(byCaseFoldedGuideId.Url)?.Id);
        Assert.Equal("Two.uk", index.ChannelFor(fallbackByName.Url)?.Id);
        Assert.Null(index.ChannelFor(manualNoneBeatsTvgId.Url));
        Assert.Null(index.ChannelFor(radioWithTvgId.Url));
    }

    [Fact]
    public void TvGuideQueries_Builds36HourChronologicalListFiltersAndHandlesEmptySchedule()
    {
        var ch1 = Channel("Alpha TV") with { Pinned = true, TvgId = "One.uk" };
        var ch2 = Channel("Beta TV") with { Pinned = true, TvgId = "Two.uk" };
        var unpinned = Channel("Gamma TV") with { Pinned = false, TvgId = "One.uk" };
        var document = new TvScheduleDocument(TvScheduleDocument.CurrentSchemaVersion, "https://s.test/g.xml", Now, ParseSample());
        var index = TvScheduleIndex.Build(document, [], [ch1, ch2, unpinned]);

        Assert.Equal(TvGuideScope.SelectedChannel, TvGuideQueries.DefaultScope(ch1));
        Assert.Equal(TvGuideScope.PinnedChannels, TvGuideQueries.DefaultScope(null));

        var selectedEntries = TvGuideQueries.BuildEntries(index, [ch1, ch2, unpinned], TvGuideScope.SelectedChannel, unpinned, null, Now);
        Assert.Equal(["News", "Film"], selectedEntries.Select(e => e.Programme.Title));
        Assert.True(selectedEntries[0].IsOnNow);
        Assert.False(selectedEntries[1].IsOnNow);

        var pinnedEntries = TvGuideQueries.BuildEntries(index, [ch1, ch2, unpinned], TvGuideScope.PinnedChannels, ch1, null, Now);
        Assert.Equal(["Open", "News", "After", "Film"], pinnedEntries.Select(e => e.Programme.Title));

        var filtered = TvGuideQueries.BuildEntries(index, [ch1, ch2, unpinned], TvGuideScope.PinnedChannels, ch1, "film", Now);
        var match = Assert.Single(filtered);
        Assert.Equal("Film", match.Programme.Title);
        Assert.Equal(ch1.Id, match.Channel.Id);

        Assert.Empty(TvGuideQueries.BuildEntries(TvScheduleIndex.Empty, [ch1], TvGuideScope.SelectedChannel, ch1, null, Now));
    }

    private sealed class StubHttpMessageHandler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request.RequestUri!));
    }
}
