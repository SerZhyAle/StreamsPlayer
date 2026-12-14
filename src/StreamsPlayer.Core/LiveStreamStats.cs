using System.Globalization;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0401: engine-neutral live statistics snapshot for the non-blocking video stats overlay.
/// Any field an engine does not expose stays null (or non-positive for dimensions) and renders as a dash.
/// </summary>
public sealed record LiveStreamStatsSnapshot(
    int Width,
    int Height,
    double? FrameRate,
    string? VideoCodec,
    double? BitrateKbps,
    int? DroppedFrames,
    double? BufferSeconds = null);

/// <summary>
/// Formatted values ready for display in the corner Stream stats overlay.
/// </summary>
public sealed record LiveStreamStatsView(
    string Resolution,
    string FrameRate,
    string Codec,
    string Bitrate,
    string Buffer,
    string Signal,
    string DroppedFrames);

/// <summary>
/// Formats <see cref="LiveStreamStatsSnapshot"/> for the Stream stats overlay, showing a clear plain hyphen
/// (<see cref="UnavailableDash"/>) for any metric the active engine does not expose.
/// </summary>
public static class StreamStatsFormatter
{
    public const string UnavailableDash = "-";

    public static LiveStreamStatsView Format(
        LiveStreamStatsSnapshot? snapshot,
        SignalHealth signalHealth,
        int? bufferPercent,
        Func<string, string> localize,
        IFormatProvider? formats = null)
    {
        ArgumentNullException.ThrowIfNull(localize);
        var culture = formats ?? CultureInfo.CurrentCulture;

        var resolution = snapshot is { Width: > 0, Height: > 0 }
            ? string.Format(culture, "{0}×{1}", snapshot.Width, snapshot.Height)
            : UnavailableDash;

        var frameRate = snapshot?.FrameRate is > 0 and var fps && double.IsFinite(fps)
            ? LocalizedFormat.Apply(culture, localize("FrameRateValue"), fps.ToString("0.##", culture))
            : UnavailableDash;

        var codec = !string.IsNullOrWhiteSpace(snapshot?.VideoCodec)
            ? snapshot.VideoCodec.Trim()
            : UnavailableDash;

        var bitrate = snapshot?.BitrateKbps is > 0 and var kbps && double.IsFinite(kbps)
            ? LocalizedFormat.Apply(culture, localize("BitrateValue"), Math.Round(kbps).ToString("N0", culture))
            : UnavailableDash;

        var buffer = FormatBuffer(snapshot?.BufferSeconds, bufferPercent, localize, culture);

        var signal = localize(SignalHealthKey(signalHealth));

        var dropped = snapshot?.DroppedFrames is >= 0 and var lost
            ? lost.ToString("N0", culture)
            : UnavailableDash;

        return new LiveStreamStatsView(resolution, frameRate, codec, bitrate, buffer, signal, dropped);
    }

    private static string FormatBuffer(
        double? bufferSeconds,
        int? bufferPercent,
        Func<string, string> localize,
        IFormatProvider culture)
    {
        var hasSeconds = bufferSeconds is > 0 and var seconds && double.IsFinite(seconds);
        var hasPercent = bufferPercent is >= 0 and <= 100;

        if (hasSeconds)
        {
            var duration = LocalizedFormat.Apply(
                culture,
                localize("PlayerStatsSeconds"),
                bufferSeconds!.Value.ToString("0.#", culture));
            return hasPercent && bufferPercent!.Value < 100
                ? string.Format(culture, "{0}% ({1})", bufferPercent.Value, duration)
                : duration;
        }

        return hasPercent
            ? string.Format(culture, "{0}%", bufferPercent!.Value)
            : UnavailableDash;
    }

    public static string SignalHealthKey(SignalHealth health) => health switch
    {
        SignalHealth.Good => "SignalHealthGood",
        SignalHealth.Degraded => "SignalHealthDegraded",
        SignalHealth.Lost => "SignalHealthLost",
        _ => "SignalHealthUnknown"
    };
}
