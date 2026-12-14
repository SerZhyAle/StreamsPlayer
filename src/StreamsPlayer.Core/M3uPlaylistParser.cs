namespace StreamsPlayer.Core;

/// <summary>
/// Outcome of analysing an M3U/M3U8 body for import. <see cref="Status"/> distinguishes a normal list from
/// an HLS media manifest (import zero) and an empty list. Counts are disjoint per source line:
/// New = launchable and not already stored; Duplicate = launchable but the same URL identity is already stored;
/// Invalid = a non-comment line that is not a launchable http/https/rtsp URL; Skipped = a launchable URL
/// repeated within the same file (by URL identity, not spelling). <see cref="Truncated"/> is set when the body
/// held more new channels than <see cref="M3uPlaylistParser.MaximumNewEntries"/>: reading stopped there, so
/// the counts cover only the lines read up to that point (SP-0184, S14-2).
/// </summary>
public sealed record M3uImportPreview(
    M3uImportStatus Status,
    IReadOnlyList<CatalogEntry> NewEntries,
    int NewCount,
    int DuplicateCount,
    int InvalidCount,
    int SkippedCount,
    bool Truncated = false,
    int IgnoredHeaderCount = 0);

public enum M3uImportStatus
{
    Ok,
    HlsManifest,
    Empty,

    /// <summary>
    /// USER-PLAYLIST section 10 item 2: the file is named as the JSON carrier, which this product does not read.
    /// Refused once, for the file, before any line is read as Extended M3U8.
    /// </summary>
    JsonCarrierUnread
}

public static class M3uPlaylistParser
{
    internal const string UserAgentDirective = "#EXTVLCOPT:http-user-agent=";
    internal const string ReferrerDirective = "#EXTVLCOPT:http-referrer=";
    /// <summary>
    /// The most new channels one import takes. The byte ceiling of <see cref="M3uImportService"/> alone
    /// still admits millions of one-line entries, each of which becomes a stored channel and a row in a
    /// document that every save rewrites whole; the shipped bank is an order of magnitude below this.
    /// </summary>
    public const int MaximumNewEntries = 100_000;

    /// <summary>
    /// SP-0212 (L27): the longest single field one import takes. The body ceiling of
    /// <see cref="M3uImportService.MaximumPlaylistBytes"/> bounds the whole file, but a hostile or broken
    /// playlist can spend it on one address or one title - a stored channel whose field then dominates
    /// every whole-document save and every hand-out of the sheet. An address over the bound is refused as
    /// invalid; a title over it is dropped, and the channel imports under its host's name.
    /// </summary>
    public const int MaximumFieldLength = 4096;

    /// <summary>Launchable, in-file-deduplicated channels from an M3U body, ignoring what is already stored.</summary>
    public static IReadOnlyList<CatalogEntry> Parse(string text) =>
        Analyze(text, new HashSet<string>(StringComparer.Ordinal)).NewEntries;

    /// <summary>The extension of the USER-PLAYLIST JSON carrier (rule 1).</summary>
    private const string JsonCarrierExtension = ".sza-playlist.json";

    /// <summary>
    /// Categorise an M3U body against the URLs already stored. Two URLs are the same stream when their
    /// <see cref="DedupKey"/> values match (USER-PLAYLIST 0.14 section 11) - not the hidden-channel identity of
    /// <see cref="CatalogUrlIdentity.Normalize"/>, which strips userinfo on purpose. Never mutates state; the
    /// caller applies <see cref="M3uImportPreview.NewEntries"/>. <paramref name="sourceName"/> is the file name
    /// when the body came from a file: a name that ends in the JSON carrier's extension is refused before the
    /// body is read (section 10 item 2).
    /// </summary>
    public static M3uImportPreview Analyze(string text, ISet<string> existingUrls, string? sourceName = null)
    {
        if (sourceName is not null && sourceName.EndsWith(JsonCarrierExtension, StringComparison.OrdinalIgnoreCase))
        {
            return new M3uImportPreview(M3uImportStatus.JsonCarrierUnread, [], 0, 0, 0, 0);
        }

        if (IsHlsManifest(LinesOf(text)))
        {
            return new M3uImportPreview(M3uImportStatus.HlsManifest, [], 0, 0, 0, 0);
        }

        var existingIdentities = new HashSet<string>(
            existingUrls.Select(DedupKey), StringComparer.Ordinal);
        var newEntries = new List<CatalogEntry>();
        var seenInFile = new HashSet<string>(StringComparer.Ordinal);
        var duplicate = 0;
        var invalid = 0;
        var skipped = 0;
        var candidateLines = 0;
        var truncated = false;
        var ignoredHeaders = 0;
        (string? Title, string? TvgId, string? Group, string? UserAgent, string? Referrer) pending = default;

        foreach (var originalLine in LinesOf(text))
        {
            var line = originalLine.Trim();
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                // SP-0212 (L27): a title over the field cap is dropped, not stored; the channel that
                // follows still imports, under its host's name.
                pending.Title = TitleOf(line) is { Length: <= MaximumFieldLength } cappedTitle ? cappedTitle : null;
                pending.TvgId = AttributeOf(line, "tvg-id");
                pending.Group = AttributeOf(line, "group-title");
                continue;
            }

            // Trim only before the directive so trailing controls remain visible to the validator.
            if (TryReadHeader(originalLine.TrimStart(), UserAgentDirective,
                    StreamHttpHeaders.MaximumUserAgentLength, ref pending.UserAgent, ref ignoredHeaders)
                || TryReadHeader(originalLine.TrimStart(), ReferrerDirective,
                    StreamHttpHeaders.MaximumReferrerLength, ref pending.Referrer, ref ignoredHeaders))
            {
                continue;
            }

            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            candidateLines++;
            var entry = pending;
            pending = default;
            // SP-0212 (L27): the per-field cap - checked before the launch test, so a line that spends
            // the whole body ceiling on one address is refused without being parsed.
            if (line.Length > MaximumFieldLength)
            {
                invalid++;
                continue;
            }

            if (!StreamMediaKindClassifier.IsLaunchable(line))
            {
                invalid++;
                continue;
            }

            var identity = DedupKey(line);
            if (!seenInFile.Add(identity))
            {
                skipped++;
                continue;
            }

            if (existingIdentities.Contains(identity))
            {
                duplicate++;
                continue;
            }

            if (newEntries.Count >= MaximumNewEntries)
            {
                truncated = true;
                break;
            }

            var title = string.IsNullOrWhiteSpace(entry.Title) ? LaunchableAddress.HostOf(line) : entry.Title;
            newEntries.Add(new CatalogEntry(
                title,
                line,
                StreamMediaKindClassifier.Classify(line),
                entry.Group,
                null,
                null,
                null,
                null,
                null,
                TvgId: entry.TvgId,
                HttpHeaders: StreamHttpHeaders.Create(entry.UserAgent, entry.Referrer)));
        }

        var status = candidateLines == 0 ? M3uImportStatus.Empty : M3uImportStatus.Ok;
        return new M3uImportPreview(status, newEntries, newEntries.Count, duplicate, invalid, skipped, truncated,
            ignoredHeaders);
    }

    private static bool TryReadHeader(string line, string prefix, int maximumLength, ref string? value, ref int ignored)
    {
        if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var valid = StreamHttpHeaders.Validate(line[prefix.Length..], maximumLength);
        if (valid is null)
        {
            ignored++;
        }
        else
        {
            value = valid;
        }

        return true;
    }

    /// <summary>
    /// USER-PLAYLIST 0.14 section 11 item 1: the private duplicate key. Trim; fold only scheme and host case; elide
    /// an explicit default port (HTTP 80, HTTPS 443, RTSP 554); in HTTP and HTTPS an empty path and a single slash at
    /// the origin are one. Userinfo, other ports, the rest of the path, escapes, query and fragment stay verbatim -
    /// the components are split by hand because <see cref="Uri"/> rewrites them. A value without a scheme and a host
    /// keeps its trimmed spelling. The key never leaves the parser, so userinfo in it reaches no log or file.
    /// </summary>
    internal static string DedupKey(string url)
    {
        var trimmed = url.Trim();
        var schemeEnd = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd <= 0)
        {
            return trimmed;
        }

        var scheme = trimmed[..schemeEnd];
        var defaultPort = scheme.ToLowerInvariant() switch
        {
            "http" => 80,
            "https" => 443,
            "rtsp" => 554,
            _ => -1
        };
        if (defaultPort < 0)
        {
            return trimmed;
        }

        var afterScheme = trimmed[(schemeEnd + 3)..];
        var authorityEnd = afterScheme.IndexOfAny(['/', '?', '#']);
        var authority = authorityEnd < 0 ? afterScheme : afterScheme[..authorityEnd];
        var rest = authorityEnd < 0 ? string.Empty : afterScheme[authorityEnd..];

        var userinfoEnd = authority.LastIndexOf('@');
        var userinfo = userinfoEnd < 0 ? string.Empty : authority[..(userinfoEnd + 1)];
        var hostPort = authority[(userinfoEnd + 1)..];

        var portStart = hostPort.LastIndexOf(':');
        var host = hostPort;
        var port = string.Empty;
        if (portStart >= 0 && !hostPort.AsSpan(portStart).Contains(']'))
        {
            host = hostPort[..portStart];
            port = hostPort[(portStart + 1)..];
        }

        if (host.Length == 0)
        {
            return trimmed;
        }

        var portSuffix = int.TryParse(port, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) && number == defaultPort
            ? string.Empty
            : port.Length == 0 ? string.Empty : ":" + port;

        var isHttp = defaultPort != 554;
        if (isHttp && (rest.Length == 0 || rest[0] is '?' or '#'))
        {
            rest = "/" + rest;
        }

        return $"{scheme.ToLowerInvariant()}://{userinfo}{host.ToLowerInvariant()}{portSuffix}{rest}";
    }

    /// <summary>
    /// SP-0263 (S12-3): the lines of a body, one at a time. Splitting the whole body into an array before any cap applied
    /// made a body of one-character lines cost about twenty times its own size in strings; a reader holds one line, and
    /// breaks on <c>\r\n</c>, <c>\r</c> and <c>\n</c> exactly as the replacement it stands in for did.
    /// </summary>
    private static IEnumerable<string> LinesOf(string text)
    {
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    /// <summary>
    /// USER-PLAYLIST section 9: a file is an HLS media manifest only when one of its own lines begins with
    /// <c>#EXT-X-</c>. The same text inside a title, an attribute value or a URL is content, and an entry URL
    /// ending <c>.m3u8</c> is an ordinary channel - matching anywhere in the text refused real playlists.
    /// </summary>
    private static bool IsHlsManifest(IEnumerable<string> lines) =>
        lines.Any(line => line.TrimStart().StartsWith("#EXT-X-", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The display title of an <c>#EXTINF</c> line: whatever follows the first comma outside a quoted attribute
    /// value (SP-0126), so <c>group-title="News, Sport",BBC</c> is titled <c>BBC</c>. Null when there is none.
    /// </summary>
    private static string? TitleOf(string extinfLine)
    {
        var comma = HeaderCommaIndex(extinfLine);
        return comma >= 0 ? extinfLine[(comma + 1)..].Trim() : null;
    }

    private static string? AttributeOf(string extinfLine, string attributeName)
    {
        var comma = HeaderCommaIndex(extinfLine);
        var header = comma >= 0 ? extinfLine.AsSpan(0, comma) : extinfLine.AsSpan();
        var pos = 0;
        while (pos < header.Length)
        {
            while (pos < header.Length && char.IsWhiteSpace(header[pos]))
            {
                pos++;
            }

            if (pos >= header.Length)
            {
                break;
            }

            // Skip token up to '=' or whitespace.
            var nameStart = pos;
            while (pos < header.Length && header[pos] != '=' && !char.IsWhiteSpace(header[pos]))
            {
                pos++;
            }

            if (pos >= header.Length || header[pos] != '=')
            {
                continue;
            }

            var key = header[nameStart..pos];
            pos++; // skip '='
            if (pos < header.Length && header[pos] == '"')
            {
                pos++;
                var valueStart = pos;
                while (pos < header.Length && header[pos] != '"')
                {
                    pos++;
                }

                if (pos == header.Length)
                {
                    return null;
                }

                var value = header[valueStart..pos].Trim();
                pos++;
                if (key.Equals(attributeName, StringComparison.OrdinalIgnoreCase))
                {
                    return value.Length is > 0 and <= MaximumFieldLength ? value.ToString() : null;
                }
            }
            else
            {
                while (pos < header.Length && !char.IsWhiteSpace(header[pos]))
                {
                    pos++;
                }

            }
        }

        return null;
    }

    private static int HeaderCommaIndex(string extinfLine)
    {
        var quoted = false;
        for (var i = 0; i < extinfLine.Length; i++)
        {
            switch (extinfLine[i])
            {
                case '"':
                    quoted = !quoted;
                    break;
                case ',' when !quoted:
                    return i;
            }
        }

        return -1;
    }
}
