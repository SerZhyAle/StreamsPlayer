using System.Globalization;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

public sealed class LiveStreamStatsTests
{
    private static readonly Dictionary<string, string> Strings = new(StringComparer.Ordinal)
    {
        ["FrameRateValue"] = "{0} fps",
        ["BitrateValue"] = "{0} kbps",
        ["PlayerStatsSeconds"] = "{0} s",
        ["SignalHealthUnknown"] = "Connecting..",
        ["SignalHealthGood"] = "Signal is good",
        ["SignalHealthDegraded"] = "Signal is unstable",
        ["SignalHealthLost"] = "No signal"
    };

    private static string Localize(string key) => Strings[key];

    [Fact]
    public void Format_AllMetricsAvailable_RendersFormattedValues()
    {
        var snapshot = new LiveStreamStatsSnapshot(
            Width: 1920,
            Height: 1080,
            FrameRate: 25.0,
            VideoCodec: "H264 - MPEG-4 AVC",
            BitrateKbps: 4250.4,
            DroppedFrames: 3,
            BufferSeconds: 6.5);

        var view = StreamStatsFormatter.Format(
            snapshot,
            SignalHealth.Good,
            bufferPercent: 100,
            Localize,
            CultureInfo.InvariantCulture);

        Assert.Equal("1920×1080", view.Resolution);
        Assert.Equal("25 fps", view.FrameRate);
        Assert.Equal("H264 - MPEG-4 AVC", view.Codec);
        Assert.Equal("4,250 kbps", view.Bitrate);
        Assert.Equal("6.5 s", view.Buffer);
        Assert.Equal("Signal is good", view.Signal);
        Assert.Equal("3", view.DroppedFrames);
    }

    [Fact]
    public void Format_UnavailableFields_RenderPlainDashWithoutError()
    {
        var partial = new LiveStreamStatsSnapshot(
            Width: 1280,
            Height: 720,
            FrameRate: null,
            VideoCodec: "h264",
            BitrateKbps: null,
            DroppedFrames: null);

        var view = StreamStatsFormatter.Format(
            partial,
            SignalHealth.Degraded,
            bufferPercent: 80,
            Localize,
            CultureInfo.InvariantCulture);

        Assert.Equal("1280×720", view.Resolution);
        Assert.Equal(StreamStatsFormatter.UnavailableDash, view.FrameRate);
        Assert.Equal("h264", view.Codec);
        Assert.Equal(StreamStatsFormatter.UnavailableDash, view.Bitrate);
        Assert.Equal("80%", view.Buffer);
        Assert.Equal("Signal is unstable", view.Signal);
        Assert.Equal(StreamStatsFormatter.UnavailableDash, view.DroppedFrames);
    }

    [Fact]
    public void Format_NullSnapshotAndNoBuffer_ShowsDashesAndSignalState()
    {
        var view = StreamStatsFormatter.Format(
            snapshot: null,
            SignalHealth.Unknown,
            bufferPercent: null,
            Localize,
            CultureInfo.InvariantCulture);

        Assert.Equal("-", view.Resolution);
        Assert.Equal("-", view.FrameRate);
        Assert.Equal("-", view.Codec);
        Assert.Equal("-", view.Bitrate);
        Assert.Equal("-", view.Buffer);
        Assert.Equal("Connecting..", view.Signal);
        Assert.Equal("-", view.DroppedFrames);
    }
}
