using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0303: the target's own refusals of <c>REMOTE-CONTROL</c> rule 13, beside the <c>APP-COMMANDS</c> reasons of
/// <see cref="AppCommandReason"/>. Each carries the status and exit code rule 13 gives it.
/// </summary>
public static class RemoteCommandReason
{
    /// <summary>The switch is off, the controller is not ticked, or the class is not granted to it. Refused, exit 12.</summary>
    public const string NotPermitted = "not-permitted";

    /// <summary>The person declined on the target, or did not answer in time. Refused, exit 16.</summary>
    public const string Declined = "declined";

    /// <summary>The request is outside the time window of rule 12. Refused, exit 2.</summary>
    public const string Expired = "expired";

    /// <summary>
    /// STRWIN-0341 / rule 22: a power action was stopped before it ran - the countdown's <c>Cancel</c>, out-of-band
    /// <c>device power-cancel</c>, or a person present at the device. Refused, exit 16 (rule 13).
    /// </summary>
    public const string PowerCancelled = "power-cancelled";
}

/// <summary>STRWIN-0303: the English sentences of a remote answer. A controller shows its own words, never these (rule 5).</summary>
public static class RemoteCommandMessages
{
    public const string NotPermitted = "This program does not accept this command from this device.";
    public const string Declined = "The person on the other device did not accept this command.";
    public const string Expired = "The command arrived outside its time window and was not run.";
    public const string PowerCancelled = "The power action was cancelled before it ran.";
    public const string Malformed = "The command request is not one this program reads.";
    public const string Newer = "The command request is newer than this program reads.";
    public const string RingFull = "Too many commands arrived in a short time; send it again later.";
}

/// <summary>
/// STRWIN-0303: the clear payload of a <c>command-request</c> box (<c>REMOTE-CONTROL</c> rule 5): <c>v</c>, <c>verb</c>,
/// <c>args</c>, <c>issuedAt</c> and <c>ttlSeconds</c>. An unknown member is never ignored (section 3).
/// </summary>
public sealed record RemoteCommandRequest(string Verb, JsonElement Args, DateTimeOffset IssuedAt, int TtlSeconds)
{
    public const int CurrentVersion = 1;
    public const int DefaultTtlSeconds = 120;
    public const int MinimumTtlSeconds = 10;
    public const int MaximumTtlSeconds = 600;

    private static readonly HashSet<string> Members = new(StringComparer.Ordinal) { "v", "verb", "args", "issuedAt", "ttlSeconds" };

    /// <summary>
    /// Reads the opened payload. On failure <paramref name="refusal"/> is the answer: <c>schema</c> for a <c>v</c> above 1,
    /// <c>bad-argument</c> for anything else that is not a request. Never throws.
    /// </summary>
    public static RemoteCommandRequest? TryParse(ReadOnlySpan<byte> payload, string requestId, out AppCommandResponse? refusal)
    {
        refusal = AppCommandResponse.Refused(requestId, AppCommandReason.BadArgument, AppCommandExit.Usage, RemoteCommandMessages.Malformed);
        if (payload.Length > RemoteCommandAnswer.MaximumPayloadBytes)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(payload));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("v", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var v) || v < 1)
            {
                return null;
            }

            if (v > CurrentVersion)
            {
                refusal = AppCommandResponse.Refused(requestId, AppCommandReason.Schema, AppCommandExit.NotProven, RemoteCommandMessages.Newer);
                return null;
            }

            if (root.EnumerateObject().Any(member => !Members.Contains(member.Name))
                || !root.TryGetProperty("verb", out var verb) || verb.ValueKind != JsonValueKind.String
                || verb.GetString() is not { Length: > 0 } verbName || !AppCommandLine.IsVerb(verbName)
                || !root.TryGetProperty("issuedAt", out var issued) || issued.ValueKind != JsonValueKind.String
                || !DateTimeOffset.TryParse(issued.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var issuedAt))
            {
                return null;
            }

            var ttl = DefaultTtlSeconds;
            if (root.TryGetProperty("ttlSeconds", out var ttlElement)
                && (ttlElement.ValueKind != JsonValueKind.Number || !ttlElement.TryGetInt32(out ttl)
                    || ttl < MinimumTtlSeconds || ttl > MaximumTtlSeconds))
            {
                return null;
            }

            var args = root.TryGetProperty("args", out var argsElement) ? argsElement : default;
            if (args.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object))
            {
                return null;
            }

            refusal = null;
            return new RemoteCommandRequest(verbName, args.ValueKind == JsonValueKind.Object ? args.Clone() : default,
                issuedAt, ttl);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException
                                              or DecoderFallbackException)
        {
            return null;
        }
    }
}

/// <summary>STRWIN-0303: the clear payload of a <c>command-result</c> box (<c>REMOTE-CONTROL</c> rule 5).</summary>
public static class RemoteCommandAnswer
{
    /// <summary>Item GD and rule 5: the clear payload of a box, request or answer, is at most 65536 bytes of UTF-8.</summary>
    public const int MaximumPayloadBytes = 65536;

    /// <summary>
    /// The UTF-8 bytes of the answer to <paramref name="response"/>. A member the response names as trimmable is cut to
    /// the longest beginning that fits (rule 27); after that <c>data</c> members are dropped from the end until it fits.
    /// <c>truncated</c> says either.
    /// </summary>
    public static byte[] Serialize(AppCommandResponse response)
    {
        var data = response.Data?.DeepClone().AsObject();
        var truncated = response.Truncated;
        var bytes = Write(response, data, truncated);
        if (bytes.Length > MaximumPayloadBytes && data is not null && response.TrimmableData is { } member
            && data[member] is JsonValue value && value.TryGetValue<string>(out var text))
        {
            truncated = true;
            var fits = 0;
            var tooLong = text.Length;
            while (tooLong - fits > 1)
            {
                var half = fits + (tooLong - fits) / 2;
                data[member] = Beginning(text, half);
                if (Write(response, data, truncated).Length <= MaximumPayloadBytes)
                {
                    fits = half;
                }
                else
                {
                    tooLong = half;
                }
            }

            data[member] = Beginning(text, fits);
            bytes = Write(response, data, truncated);
        }

        while (bytes.Length > MaximumPayloadBytes && data is { Count: > 0 })
        {
            data.Remove(data.Last().Key);
            truncated = true;
            bytes = Write(response, data, truncated);
        }

        return bytes;
    }

    /// <summary>The first <paramref name="length"/> characters, never ending in half of a surrogate pair.</summary>
    private static string Beginning(string text, int length) =>
        text[..(length > 0 && length < text.Length && char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    private static byte[] Write(AppCommandResponse response, JsonObject? data, bool truncated)
    {
        var answer = new JsonObject
        {
            ["v"] = RemoteCommandRequest.CurrentVersion,
            ["status"] = response.Status,
            ["exit"] = response.ExitCode,
            ["message"] = AppCommandText.Scrub(response.Message),
            ["truncated"] = truncated
        };
        if (response.Reason is { } reason)
        {
            answer["reason"] = reason;
        }

        if (data is not null)
        {
            answer["data"] = data.DeepClone();
        }

        // The answer travels sealed, never inside a page: text is written as itself, so the bound holds the most of it.
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            answer.WriteTo(writer);
        }

        return buffer.ToArray();
    }

    public static AppCommandResponse NotPermitted(string requestId) =>
        AppCommandResponse.Refused(requestId, RemoteCommandReason.NotPermitted, AppCommandExit.Permission, RemoteCommandMessages.NotPermitted);

    public static AppCommandResponse Declined(string requestId) =>
        AppCommandResponse.Refused(requestId, RemoteCommandReason.Declined, AppCommandExit.Stopped, RemoteCommandMessages.Declined);

    public static AppCommandResponse Expired(string requestId) =>
        AppCommandResponse.Refused(requestId, RemoteCommandReason.Expired, AppCommandExit.NotProven, RemoteCommandMessages.Expired);

    public static AppCommandResponse PowerCancelled(string requestId) =>
        AppCommandResponse.Refused(requestId, RemoteCommandReason.PowerCancelled, AppCommandExit.Stopped, RemoteCommandMessages.PowerCancelled);
}

/// <summary>
/// STRWIN-0341: the controller's own wait budget (<c>REMOTE-CONTROL</c> rules 13 and 22 as 0.13 settles them) and the
/// inclusive 15-second floor of a power wait.
/// </summary>
public static class RemoteCommandWaits
{
    /// <summary>Rule 13: possible confirmation time on the target.</summary>
    public static readonly TimeSpan ConsentMargin = TimeSpan.FromSeconds(60);

    /// <summary>Rule 13: execution and observation margin of a <c>device-power</c> verb.</summary>
    public static readonly TimeSpan PowerMargin = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Rule 22: <c>effectiveWait = max(15, delaySeconds)</c>, 15 to 600 seconds - <c>--delay-seconds 0</c> or an
    /// omitted argument still runs a full 15-second countdown, and a longer delay counts down its final 15 seconds.
    /// </summary>
    public static int EffectiveWait(int delaySeconds) => Math.Clamp(Math.Max(15, delaySeconds), 15, 600);

    /// <summary>
    /// Rule 13: when a controller gives up on an answer - <c>verb.timeoutMs</c> plus 60 seconds for an ordinary
    /// verb; <c>effectiveWait</c> plus 60 plus 30 seconds for a <c>device-power</c> verb (at most 690 seconds over
    /// the exchange server). A wait that ends this way is <c>timeout</c>, <c>failed</c>, exit 2: the outcome is not
    /// proven, never <c>done</c>.
    /// </summary>
    public static TimeSpan ControllerWait(int timeoutMs, int delaySeconds, bool devicePower)
    {
        var verbWait = TimeSpan.FromMilliseconds(Math.Max(0, timeoutMs));
        if (!devicePower)
        {
            return verbWait + ConsentMargin;
        }

        return TimeSpan.FromSeconds(EffectiveWait(delaySeconds)) + ConsentMargin + PowerMargin;
    }
}

/// <summary>
/// STRWIN-0341 / rule 5: the clear payload of a <c>command-request</c> as the controller writes it. The target reads
/// it with <see cref="RemoteCommandRequest.TryParse"/>, which also refuses a member this builder never writes.
/// </summary>
public static class RemoteCommandOutgoing
{
    /// <summary>
    /// The UTF-8 bytes of a request: <c>v</c>, <c>verb</c>, <c>args</c> (one member per manifest option, named and
    /// typed as the manifest's <c>args[]</c>), <c>issuedAt</c> (RFC 3339 in UTC, this controller's clock) and
    /// <c>ttlSeconds</c>. A payload above the bound of item GD throws - the caller checks the verb's arguments.
    /// </summary>
    public static byte[] Build(string verb, JsonObject args, int ttlSeconds)
    {
        if (ttlSeconds is < RemoteCommandRequest.MinimumTtlSeconds or > RemoteCommandRequest.MaximumTtlSeconds)
        {
            ttlSeconds = RemoteCommandRequest.DefaultTtlSeconds;
        }

        var request = new JsonObject
        {
            ["v"] = RemoteCommandRequest.CurrentVersion,
            ["verb"] = verb,
            ["args"] = args.DeepClone(),
            ["issuedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.FFF'Z'", System.Globalization.CultureInfo.InvariantCulture),
            ["ttlSeconds"] = ttlSeconds
        };
        var payload = System.Text.Encoding.UTF8.GetBytes(request.ToJsonString());
        if (payload.Length > RemoteCommandAnswer.MaximumPayloadBytes)
        {
            throw new ArgumentException("The command request is above the payload bound.", nameof(args));
        }

        return payload;
    }
}

/// <summary>STRWIN-0341: one answer of another device, as the controller reads it from an opened box (rule 5).</summary>
public sealed record RemoteCommandReply(string Status, int Exit, string? Reason, JsonElement Data, bool Truncated, string Message)
{
    private static readonly HashSet<string> Members = new(StringComparer.Ordinal)
        { "v", "status", "exit", "reason", "message", "data", "truncated" };

    /// <summary>
    /// Reads an opened answer. False with <paramref name="malformed"/> set for anything that is not an answer of
    /// <c>v</c> 1; the clear reasons of the server never reach here (they are read from the frame, not a box).
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> payload, out RemoteCommandReply? reply, out bool malformed)
    {
        reply = null;
        malformed = false;
        if (payload.Length > RemoteCommandAnswer.MaximumPayloadBytes)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(System.Text.Encoding.UTF8.GetString(payload));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("v", out var version) || !version.TryGetInt32(out var v) || v != 1
                || !root.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("exit", out var exit) || exit.ValueKind != JsonValueKind.Number || !exit.TryGetInt32(out var exitCode)
                || !root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.String
                || root.EnumerateObject().Any(member => !Members.Contains(member.Name)))
            {
                malformed = true;
                return false;
            }

            var reason = root.TryGetProperty("reason", out var reasonElement) && reasonElement.ValueKind == JsonValueKind.String
                ? reasonElement.GetString() : null;
            var truncated = root.TryGetProperty("truncated", out var truncatedElement) && truncatedElement.ValueKind == JsonValueKind.True;
            var data = root.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == JsonValueKind.Object
                ? dataElement.Clone() : default;
            reply = new RemoteCommandReply(status.GetString()!, exitCode, reason, data, truncated, message.GetString() ?? string.Empty);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException
                                              or DecoderFallbackException)
        {
            malformed = true;
            return false;
        }
    }
}
