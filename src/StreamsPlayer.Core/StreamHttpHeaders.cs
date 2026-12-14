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
}
