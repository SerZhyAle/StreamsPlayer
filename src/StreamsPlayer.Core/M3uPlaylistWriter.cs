using System.Text;

namespace StreamsPlayer.Core;

/// <summary>
/// Serialises channels to a portable extended-M3U body (UTF-8 text, no BOM added here). Titles are written
/// on an <c>#EXTINF:-1,</c> line with newlines flattened so one channel never spans playlist entries; the
/// URL follows verbatim so a round-trip through <see cref="M3uPlaylistParser"/> preserves title and order.
/// </summary>
public static class M3uPlaylistWriter
{
    public static string Write(IEnumerable<StreamChannel> channels, bool includeHttpHeaders = false)
    {
        var builder = new StringBuilder();
        builder.Append("#EXTM3U\r\n");
        foreach (var channel in channels)
        {
            var title = channel.Title.Replace('\r', ' ').Replace('\n', ' ').Trim();
            builder.Append("#EXTINF:-1");
            AppendAttribute(builder, "tvg-id", channel.TvgId);
            AppendAttribute(builder, "group-title", channel.Category);
            builder.Append(',').Append(title).Append("\r\n");

            if (includeHttpHeaders && StreamHttpHeaders.ForChannel(channel) is { } headers)
            {
                if (headers.UserAgent is { } userAgent)
                {
                    builder.Append(M3uPlaylistParser.UserAgentDirective).Append(userAgent).Append("\r\n");
                }

                if (headers.Referrer is { } referrer)
                {
                    builder.Append(M3uPlaylistParser.ReferrerDirective).Append(referrer).Append("\r\n");
                }
            }

            builder.Append(channel.Url).Append("\r\n");
        }

        return builder.ToString();
    }

    private static void AppendAttribute(StringBuilder builder, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var cleaned = value.Replace('\r', ' ').Replace('\n', ' ').Replace("\"", string.Empty).Trim();
        if (cleaned.Length > 0)
        {
            builder.Append(' ').Append(key).Append("=\"").Append(cleaned).Append('"');
        }
    }
}
