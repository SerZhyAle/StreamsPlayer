using System.Globalization;
using System.Text;

namespace StreamsPlayer.Core;

/// <summary>
/// SP-0075: binds catalog channels to schedule channels.
///
/// <para>The catalog carries no schedule identifier, so the automatic path is the channel name - and only
/// an exact match of the normalized name. A wrong programme under a channel's name reads as a bug of the
/// application, not of the source (strategic risk), so anything uncertain binds nothing: a name the
/// schedule publishes for more than one of its channels is ambiguous and dropped. The user's own binding
/// always wins, including an explicit "no schedule".</para>
/// </summary>
public static class TvScheduleMatcher
{
    // Picture-quality and format words carry no identity: "Channel One HD" and "Channel One" are the same
    // station. "TV" is deliberately not here - it distinguishes real stations ("TV5" / "5").
    private static readonly HashSet<string> NoiseTokens = new(StringComparer.Ordinal)
    {
        "hd", "fhd", "uhd", "sd", "hq", "4k", "8k", "hevc", "h264", "h265",
        "1080p", "1080i", "720p", "576p", "576i", "480p", "360p", "240p"
    };

    /// <summary>
    /// Lower-case, diacritics removed, bracketed remarks and quality words dropped, everything that is
    /// not a letter or digit removed. Null when nothing identifying is left.
    /// </summary>
    public static string? NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var withoutRemarks = StripBracketed(name);
        var decomposed = withoutRemarks.Normalize(NormalizationForm.FormKD);
        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                current.Append(char.ToLowerInvariant(character));
                continue;
            }

            Flush(current, tokens);
        }

        Flush(current, tokens);
        while (tokens.Count > 1 && NoiseTokens.Contains(tokens[^1]))
        {
            tokens.RemoveAt(tokens.Count - 1);
        }

        var result = string.Concat(tokens);
        return result.Length == 0 ? null : result;
    }

    /// <summary>
    /// Normalized name -> schedule channel id, with every name that two schedule channels share removed.
    /// </summary>
    public static IReadOnlyDictionary<string, string> BuildNameIndex(IEnumerable<TvScheduleChannel> channels)
    {
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (var channel in channels)
        {
            foreach (var name in channel.Names)
            {
                if (NormalizeName(name) is not { } key || ambiguous.Contains(key))
                {
                    continue;
                }

                if (index.TryGetValue(key, out var existing))
                {
                    if (!string.Equals(existing, channel.Id, StringComparison.Ordinal))
                    {
                        index.Remove(key);
                        ambiguous.Add(key);
                    }

                    continue;
                }

                index[key] = channel.Id;
            }
        }

        return index;
    }

    /// <summary>
    /// STRWIN-0400: case-insensitive guide identifier -> canonical schedule channel id, dropping any
    /// case-only collision so an uncertain case-folded match never binds the wrong channel.
    /// </summary>
    public static IReadOnlyDictionary<string, string> BuildIdIndex(IEnumerable<TvScheduleChannel> channels)
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var channel in channels)
        {
            var key = channel.Id.Trim();
            if (key.Length == 0 || ambiguous.Contains(key))
            {
                continue;
            }

            if (index.TryGetValue(key, out var existing))
            {
                if (!string.Equals(existing, channel.Id, StringComparison.Ordinal))
                {
                    index.Remove(key);
                    ambiguous.Add(key);
                }

                continue;
            }

            index[key] = channel.Id;
        }

        return index;
    }

    /// <summary>Only a picture channel gets a television schedule; radio never auto-matches.</summary>
    public static bool IsEligible(StreamChannel channel) => channel.MediaKind != MediaKind.Audio;

    /// <summary>
    /// The schedule channel id for a catalog channel: the user's binding when there is one (null meaning
    /// "no schedule"), otherwise the guide identifier match (<see cref="StreamChannel.TvgId"/>), otherwise
    /// the unambiguous name match, otherwise null.
    /// </summary>
    public static string? Resolve(
        StreamChannel channel,
        IReadOnlyDictionary<string, TvScheduleBinding> bindingsByUrl,
        IReadOnlyDictionary<string, TvScheduleChannel> channelsById,
        IReadOnlyDictionary<string, string> idIndex,
        IReadOnlyDictionary<string, string> nameIndex,
        Func<string, string>? normalize = null)
    {
        // SP-0171: with no user binding there is nothing to look up, so the address is not parsed at all -
        // a catalog of 20,000 rows paid that parse once per row on every index rebuild.
        if (bindingsByUrl.Count > 0 &&
            bindingsByUrl.TryGetValue((normalize ?? CatalogUrlIdentity.Normalize)(channel.Url), out var binding))
        {
            return binding.ScheduleChannelId;
        }

        if (!IsEligible(channel))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(channel.TvgId))
        {
            var guideId = channel.TvgId.Trim();
            if (channelsById.ContainsKey(guideId))
            {
                return guideId;
            }

            if (idIndex.TryGetValue(guideId, out var canonicalId))
            {
                return canonicalId;
            }
        }

        if (NormalizeName(channel.Title) is not { } key)
        {
            return null;
        }

        return nameIndex.TryGetValue(key, out var id) ? id : null;
    }

    /// <summary>
    /// Back-compatible overload resolving against manual bindings and unambiguous channel-name matching.
    /// </summary>
    public static string? Resolve(
        StreamChannel channel,
        IReadOnlyDictionary<string, TvScheduleBinding> bindingsByUrl,
        IReadOnlyDictionary<string, string> nameIndex,
        Func<string, string>? normalize = null) =>
        Resolve(
            channel,
            bindingsByUrl,
            EmptyChannelsById,
            EmptyIdIndex,
            nameIndex,
            normalize);

    private static readonly IReadOnlyDictionary<string, TvScheduleChannel> EmptyChannelsById =
        new Dictionary<string, TvScheduleChannel>(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, string> EmptyIdIndex =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private static void Flush(StringBuilder current, List<string> tokens)
    {
        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
            current.Clear();
        }
    }

    private static string StripBracketed(string name)
    {
        var builder = new StringBuilder(name.Length);
        var depth = 0;
        foreach (var character in name)
        {
            switch (character)
            {
                case '(' or '[' or '{':
                    depth++;
                    builder.Append(' ');
                    break;
                case ')' or ']' or '}' when depth > 0:
                    depth--;
                    break;
                default:
                    if (depth == 0)
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        return builder.ToString();
    }
}
