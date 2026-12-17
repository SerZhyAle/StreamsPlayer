using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

public sealed class StreamHttpHeadersTests
{
    [Fact]
    public void Validate_EnforcesLengthAndControlCharacterBounds()
    {
        var maxAgent = new string('a', StreamHttpHeaders.MaximumUserAgentLength);
        var maxReferrer = new string('b', StreamHttpHeaders.MaximumReferrerLength);

        Assert.Equal("Agent/1.0", StreamHttpHeaders.Validate("  Agent/1.0  ", StreamHttpHeaders.MaximumUserAgentLength));
        Assert.Equal(maxAgent, StreamHttpHeaders.Validate(maxAgent, StreamHttpHeaders.MaximumUserAgentLength));
        Assert.Equal(maxReferrer, StreamHttpHeaders.Validate(maxReferrer, StreamHttpHeaders.MaximumReferrerLength));

        Assert.Null(StreamHttpHeaders.Validate(null, StreamHttpHeaders.MaximumUserAgentLength));
        Assert.Null(StreamHttpHeaders.Validate(string.Empty, StreamHttpHeaders.MaximumUserAgentLength));
        Assert.Null(StreamHttpHeaders.Validate("   ", StreamHttpHeaders.MaximumUserAgentLength));
        Assert.Null(StreamHttpHeaders.Validate(new string('a', StreamHttpHeaders.MaximumUserAgentLength + 1), StreamHttpHeaders.MaximumUserAgentLength));
        Assert.Null(StreamHttpHeaders.Validate(new string('b', StreamHttpHeaders.MaximumReferrerLength + 1), StreamHttpHeaders.MaximumReferrerLength));

        Assert.Null(StreamHttpHeaders.Validate("Bad\tAgent", StreamHttpHeaders.MaximumUserAgentLength));
        Assert.Null(StreamHttpHeaders.Validate("Bad\rAgent", StreamHttpHeaders.MaximumUserAgentLength));
        Assert.Null(StreamHttpHeaders.Validate("Bad\nAgent", StreamHttpHeaders.MaximumUserAgentLength));
        Assert.Null(StreamHttpHeaders.Validate("Bad\0Agent", StreamHttpHeaders.MaximumUserAgentLength));
        // \u007f, not \x7f: a \x escape takes up to four hex digits and would swallow the 'A' that follows.
        Assert.Null(StreamHttpHeaders.Validate("Bad\u007fAgent", StreamHttpHeaders.MaximumUserAgentLength));
    }

    [Fact]
    public void AllowsAndForChannel_LimitHeadersToOrdinaryUserHttpChannels()
    {
        var headers = new StreamHttpHeaders("Player/1.0", "https://ref.example.test/");

        var manualHttp = Channel("http://stream.example.test/live.mp3", SourceOrigin.Manual, headers);
        var importedHttps = Channel("https://stream.example.test/live.m3u8", SourceOrigin.Imported, headers);
        var catalog = Channel("https://stream.example.test/cat.mp3", SourceOrigin.Catalog, headers);
        var localCatalog = Channel("https://stream.example.test/loc.mp3", SourceOrigin.LocalCatalog, headers);
        var broadcast = manualHttp with
        {
            FastMediaSorterBroadcast = new FastMediaSorterBroadcastInfo { Mode = "video", SourceId = "src-1" }
        };
        var resource = manualHttp with { ResourceKey = "res-1" };
        var rtsp = Channel("rtsp://stream.example.test/cam", SourceOrigin.Manual, headers);

        Assert.True(StreamHttpHeaders.Allows(manualHttp));
        Assert.Equal(headers, StreamHttpHeaders.ForChannel(manualHttp));
        Assert.True(StreamHttpHeaders.Allows(importedHttps));
        Assert.Equal(headers, StreamHttpHeaders.ForChannel(importedHttps));

        Assert.False(StreamHttpHeaders.Allows(catalog));
        Assert.Null(StreamHttpHeaders.ForChannel(catalog));
        Assert.False(StreamHttpHeaders.Allows(localCatalog));
        Assert.Null(StreamHttpHeaders.ForChannel(localCatalog));
        Assert.False(StreamHttpHeaders.Allows(broadcast));
        Assert.Null(StreamHttpHeaders.ForChannel(broadcast));
        Assert.False(StreamHttpHeaders.Allows(resource));
        Assert.Null(StreamHttpHeaders.ForChannel(resource));
        Assert.False(StreamHttpHeaders.Allows(rtsp));
        Assert.Null(StreamHttpHeaders.ForChannel(rtsp));
    }

    // STRWIN-0417 (S18-3): the player's own probes send what the engine sends.
    [Fact]
    public void ApplyTo_SetsOnlyTheHeadersThatArePresent()
    {
        using var both = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "https://stream.example.test/live.m3u8");
        new StreamHttpHeaders("Player/1.0", "https://ref.example.test/").ApplyTo(both);

        Assert.Equal("Player/1.0", Assert.Single(both.Headers.GetValues("User-Agent")));
        Assert.Equal("https://ref.example.test/", Assert.Single(both.Headers.GetValues("Referer")));

        using var agentOnly = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "https://stream.example.test/live.m3u8");
        new StreamHttpHeaders("Player/1.0", null).ApplyTo(agentOnly);

        Assert.False(agentOnly.Headers.Contains("Referer"));
    }

    private static StreamChannel Channel(string url, SourceOrigin origin, StreamHttpHeaders headers) => new()
    {
        Id = Guid.NewGuid(),
        Url = url,
        Title = "Channel",
        MediaKind = StreamMediaKindClassifier.Classify(url),
        SourceOrigin = origin,
        AddedAt = DateTimeOffset.UnixEpoch,
        HttpHeaders = headers
    };
}
