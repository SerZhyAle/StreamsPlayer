using System.Text.Json;

namespace StreamsPlayer.Core;

/// <summary>STRWIN-0303: a forwarded <c>command-request</c> (<c>DEVICE-EXCHANGE</c> 1.18 item GC). <see cref="FromDeviceId"/> is
/// routing only: the controller is the <c>from</c> of the box that opened (<c>REMOTE-CONTROL</c> rule 4).</summary>
public sealed record ExchangeCommandRequestFrame(string FromDeviceId, string RequestId, ExchangeSealedBox Box);

/// <summary>
/// STRWIN-0341: a <c>command-result</c> as the controller reads it (item GC, second hop) - either the box the target
/// sealed to this controller alone, or one of the server's clear reasons; exactly one of the two.
/// </summary>
public sealed record ExchangeCommandResultFrame(string FromDeviceId, string RequestId, ExchangeSealedBox? Box, string? Reason)
{
    public bool Sealed => Box is not null;
}

/// <summary>STRWIN-0303: the two frames of item GC as a target reads and writes them; STRWIN-0341 adds the controller half.</summary>
public static class ExchangeCommandFrames
{
    public const string RequestType = "command-request";
    public const string ResultType = "command-result";

    /// <summary>Item GE: the server's three clear reasons, the only ones a result frame carries without a box.</summary>
    public static readonly IReadOnlyList<string> ServerReasons = ["not-permitted", "unavailable", "unsupported"];

    private const int MaximumRequestIdLength = 64;

    /// <summary>Item GC: 1 to 64 characters of <c>[A-Za-z0-9_-]</c>.</summary>
    public static bool IsRequestId(string? value) =>
        value is { Length: > 0 and <= MaximumRequestIdLength }
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    /// <summary>A forwarded request, or null when a member is missing or mistyped (dropped: there is nobody to answer).</summary>
    public static ExchangeCommandRequestFrame? ReadRequest(JsonElement root)
    {
        var from = ExchangeProtocol.String(root, "fromDeviceId");
        var requestId = ExchangeProtocol.String(root, "requestId");
        if (from is not { Length: > 0 } || !IsRequestId(requestId)
            || !root.TryGetProperty("box", out var boxElement) || ExchangeSealedBox.TryRead(boxElement) is not { } box)
        {
            return null;
        }

        return new ExchangeCommandRequestFrame(from, requestId!, box);
    }

    /// <summary>The answer, sealed to the controller alone, addressed to it (item GC, first hop).</summary>
    public static object Result(string toDeviceId, string requestId, ExchangeSealedBox box) => new
    {
        schemaVersion = 2,
        type = ResultType,
        toDeviceId,
        requestId,
        box
    };

    /// <summary>
    /// STRWIN-0341 / item GC: the controller's <c>command-request</c> - <c>toDeviceId</c>, <c>requestId</c> and the
    /// box, addressed to the one device and no other. The server forwards it unchanged, adding <c>fromDeviceId</c>.
    /// </summary>
    public static object Request(string toDeviceId, string requestId, ExchangeSealedBox box) => new
    {
        schemaVersion = 2,
        type = RequestType,
        toDeviceId,
        requestId,
        box
    };

    /// <summary>
    /// STRWIN-0341 / item GC: a result on the controller's stream - the target's sealed answer (<c>box</c>), or the
    /// server's clear <c>reason</c> when it could not deliver the request. Null when the frame is not a result this
    /// build matches (no <c>requestId</c>, an unmatchable sender, or neither box nor reason): dropped with no answer.
    /// </summary>
    public static ExchangeCommandResultFrame? ReadResult(JsonElement root)
    {
        var from = ExchangeProtocol.String(root, "fromDeviceId");
        var requestId = ExchangeProtocol.String(root, "requestId");
        if (from is not { Length: > 0 } || !IsRequestId(requestId))
        {
            return null;
        }

        ExchangeSealedBox? box = null;
        if (root.TryGetProperty("box", out var boxElement))
        {
            box = ExchangeSealedBox.TryRead(boxElement);
            if (box is null)
            {
                return null;
            }
        }

        var reason = ExchangeProtocol.String(root, "reason");
        if (box is null && (reason is null || !ServerReasons.Contains(reason, StringComparer.Ordinal)))
        {
            return null;
        }

        return new ExchangeCommandResultFrame(from, requestId!, box, reason);
    }
}
