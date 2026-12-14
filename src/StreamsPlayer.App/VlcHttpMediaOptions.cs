using LibVLCSharp.Shared;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

internal static class VlcHttpMediaOptions
{
    public static void Apply(Media media, StreamHttpHeaders? headers)
    {
        if (headers?.UserAgent is { } userAgent)
        {
            media.AddOption($":http-user-agent={userAgent}");
        }

        if (headers?.Referrer is { } referrer)
        {
            media.AddOption($":http-referrer={referrer}");
        }
    }
}
