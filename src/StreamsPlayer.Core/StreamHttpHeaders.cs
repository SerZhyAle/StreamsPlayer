namespace StreamsPlayer.Core;

public sealed record StreamHttpHeaders(string? UserAgent, string? Referrer)
{
    public const int MaximumUserAgentLength = 1024;
    public const int MaximumReferrerLength = 2048;

    public static string? Validate(string? value, int maximumLength)
    {
        if (value is null)
        {
            return null;
        }

        value = value.Trim(' ');
        return value.Length > maximumLength || string.IsNullOrWhiteSpace(value)
            || value.Any(character => character < ' ' || character == '\x7f')
            ? null
            : value;
    }

    public static StreamHttpHeaders? Create(string? userAgent, string? referrer)
    {
        userAgent = Validate(userAgent, MaximumUserAgentLength);
        referrer = Validate(referrer, MaximumReferrerLength);
        return userAgent is null && referrer is null ? null : new(userAgent, referrer);
    }

    public static bool Allows(StreamChannel channel) =>
        channel.SourceOrigin is SourceOrigin.Manual or SourceOrigin.Imported
        && channel.FastMediaSorterBroadcast is null
        && channel.ResourceKey is null
        && LaunchableAddress.TryParseHttp(channel.Url, out _);

    public static StreamHttpHeaders? ForChannel(StreamChannel channel) => Allows(channel)
        ? Create(channel.HttpHeaders?.UserAgent, channel.HttpHeaders?.Referrer)
        : null;

    /// <summary>
    /// Puts this browser identity and referring page on a request the player makes itself, so that a source which
    /// requires them judges a probe as it judges the engine's own open. A request's own header wins over a client
    /// default; an absent value leaves the request as it was.
    /// </summary>
    public void ApplyTo(HttpRequestMessage request)
    {
        if (UserAgent is not null)
        {
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        }

        if (Referrer is not null)
        {
            request.Headers.TryAddWithoutValidation("Referer", Referrer);
        }
    }
}
