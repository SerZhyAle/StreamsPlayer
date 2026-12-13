using System.Text.Json;

namespace StreamsPlayer.Core;

/// <summary>
/// SP-0217: the answer to a cast this device sent, as `DEVICE-EXCHANGE` 7.8 writes it - `cast-result`
/// with `broadcastId`, `receiverDeviceId`, `accepted`, `reason`. The reason vocabulary is item R:
/// `unavailable`, `declined`, `timeout`, `unsupported`; an unknown value reads as the generic one.
/// </summary>
public sealed record ExchangeCastResult(
    string BroadcastId,
    string ReceiverDeviceId,
    bool Accepted,
    string Reason)
{
    private const int MaximumIdLength = 128;

    /// <summary>Each of the four refusal reasons, plus the acceptance, mapped to its own localized key.</summary>
    public string MessageKey => Accepted ? "BroadcastCastAccepted" : Reason switch
    {
        "declined" => "BroadcastCastDeclined",
        "timeout" => "BroadcastCastTimeout",
        "unsupported" => "BroadcastCastUnsupported",
        "unavailable" => "BroadcastCastUnavailable",
        _ => "BroadcastCastUnavailable"
    };

    public static ExchangeCastResult? TryParse(JsonElement root)
    {
        if (ExchangeProtocol.String(root, "type") != "cast-result")
        {
            return null;
        }

        var broadcastId = ExchangeProtocol.String(root, "broadcastId");
        var receiverDeviceId = ExchangeProtocol.String(root, "receiverDeviceId");
        if (string.IsNullOrWhiteSpace(broadcastId) || broadcastId.Length > MaximumIdLength
            || string.IsNullOrWhiteSpace(receiverDeviceId) || receiverDeviceId.Length > MaximumIdLength)
        {
            return null;
        }

        var accepted = root.TryGetProperty("accepted", out var value) && value.ValueKind == JsonValueKind.True;
        var reason = ExchangeProtocol.String(root, "reason") ?? "unavailable";
        return new ExchangeCastResult(broadcastId, receiverDeviceId, accepted, reason);
    }
}

/// <summary>
/// SP-0217: the tunnel request of `DEVICE-EXCHANGE` 7.5 - `open` on this device's control stream, with
/// `tunnelId` and the `broadcastId` plus `scheme` it is for. The producer opens its own data stream,
/// sends `hello` then `attach {tunnelId}`, and bridges to the broadcast's local service.
/// </summary>
public sealed record ExchangeTunnelOpen(string TunnelId, string BroadcastId, string Scheme)
{
    private const int MaximumIdLength = 128;
    private const int MaximumTunnelsPerBroadcast = 16;

    /// <summary>Item L: at most 16 tunnels per resource; the producer holds the same bound.</summary>
    public static int TunnelsPerBroadcast => MaximumTunnelsPerBroadcast;

    public static ExchangeTunnelOpen? TryParse(JsonElement root)
    {
        if (ExchangeProtocol.String(root, "type") != "open")
        {
            return null;
        }

        var tunnelId = ExchangeProtocol.String(root, "tunnelId");
        var broadcastId = ExchangeProtocol.String(root, "broadcastId");
        var scheme = ExchangeProtocol.String(root, "scheme") ?? BroadcastDescriptorWriter.HttpTunnelScheme;
        if (string.IsNullOrWhiteSpace(tunnelId) || tunnelId.Length > MaximumIdLength
            || string.IsNullOrWhiteSpace(broadcastId) || broadcastId.Length > MaximumIdLength)
        {
            return null;
        }

        return new ExchangeTunnelOpen(tunnelId, broadcastId, scheme);
    }
}

/// <summary>
/// SP-0217 requirement 5 / `LIVE-BROADCAST` item F: a cast goes only to a receiver whose declared
/// pairs cover one of the broadcast's endpoints - so a receiver that cannot play it is never sent an
/// offer. The judgment is here, in Core, so the UI that greys a receiver out and the wire that would
/// send the offer cannot disagree.
/// </summary>
public static class ExchangeCastEligibility
{
    /// <summary>
    /// Whether a cast may be offered to a receiver (items E and CJ): its declaration must cover an endpoint, and a device
    /// that declared nothing usable (<paramref name="receiverPlays"/> null) has covered none, so it is not offered one - the
    /// server would only answer <c>unsupported</c>, and the person would have spent an offer on a device that cannot play.
    /// </summary>
    public static bool CanOffer(IReadOnlyList<ExchangePlayPair>? receiverPlays, IReadOnlyList<FastMediaSorterBroadcastEndpoint> endpoints) =>
        receiverPlays is not null && CanPlay(receiverPlays, endpoints);

    public static bool CanPlay(IReadOnlyList<ExchangePlayPair> receiverPlays, IReadOnlyList<FastMediaSorterBroadcastEndpoint> endpoints)
    {
        foreach (var endpoint in endpoints)
        {
            if (endpoint.Transport is null || endpoint.Mode is null)
            {
                continue;
            }

            if (receiverPlays.Any(pair =>
                    string.Equals(pair.Mode, endpoint.Mode, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(pair.Transport, endpoint.Transport, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return endpoints.Count == 0;
    }
}

/// <summary>
/// STRWIN-0372 / <c>DEVICE-EXCHANGE</c> 1.34 item HR (<c>LIVE-BROADCAST</c> 1.11 item AC): best-effort server hint on
/// the broadcaster's control stream when a relay listener is admitted.
/// </summary>
public static class ExchangeBroadcastKeyframeHint
{
    public const string EnvelopeType = "broadcast-keyframe-hint";
    private const int MaximumIdLength = 128;

    public static string? TryParse(JsonElement root)
    {
        if (ExchangeProtocol.String(root, "type") != EnvelopeType)
        {
            return null;
        }

        var broadcastId = ExchangeProtocol.String(root, "broadcastId");
        return string.IsNullOrWhiteSpace(broadcastId) || broadcastId.Length > MaximumIdLength ? null : broadcastId;
    }
}

/// <summary>
/// <c>LIVE-BROADCAST</c> 1.11 item AC rule 4: LAN, tunnel, and relay listener attaches share one keyframe-request
/// cooldown in the producer (working value 250 ms), so many listeners cannot turn the stream into keyframes alone.
/// </summary>
public sealed class BroadcastKeyframeLimiter
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(250);

    private readonly long _minTicks;
    private readonly Func<long> _timestamp;
    private readonly object _gate = new();
    private long _lastAccepted;
    private bool _hasAccepted;

    public BroadcastKeyframeLimiter(TimeSpan? interval = null, Func<long>? timestamp = null, long? frequency = null)
    {
        var span = interval ?? DefaultInterval;
        if (span < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "Cooldown interval cannot be negative.");
        }

        var tickFrequency = frequency ?? System.Diagnostics.Stopwatch.Frequency;
        if (tickFrequency <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frequency), "Timestamp frequency must be positive.");
        }

        _minTicks = (long)Math.Ceiling(span.TotalSeconds * tickFrequency);
        _timestamp = timestamp ?? System.Diagnostics.Stopwatch.GetTimestamp;
    }

    public bool TryAcquire()
    {
        var now = _timestamp();
        lock (_gate)
        {
            if (!_hasAccepted || now - _lastAccepted >= _minTicks)
            {
                _lastAccepted = now;
                _hasAccepted = true;
                return true;
            }

            return false;
        }
    }
}
