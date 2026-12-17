using System.Text.RegularExpressions;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> sections 1, 2.7, 3 rule 12, and 4.1 rule 18:
/// deterministic address keys, channel identities, loadability checks, privacy detection, and field normalization.
/// </summary>
public static partial class LibraryBackupAddress
{
    private static readonly HashSet<string> SecretQueryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "token", "auth", "authorization", "password", "pass", "pwd", "key", "secret", "sig", "signature", "apikey",
        "access_token", "api_key", "client_secret", "refresh_token",
        "x-amz-signature", "x-amz-credential", "x-amz-security-token",
        "wmsauthsign", "hdnts", "hdnea", "policy", "key-pair-id"
    };

    public readonly record struct SplitUrl(string Scheme, string? UserInfo, string Host, string Port, string Rest);

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9+.\-]*)://([^/?#]*)(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex SchemeAuthorityRegex();

    [GeneratedRegex(@"^(.*?):(\d*)$", RegexOptions.CultureInvariant)]
    private static partial Regex HostPortRegex();

    [GeneratedRegex(@"^/(live|movie|series)/[^/]+/[^/]+/[^/]+$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CredentialPathRegex();

    [GeneratedRegex(@"[\x00-\x1F\x7F]", RegexOptions.CultureInvariant)]
    private static partial Regex ControlCharRegex();

    public static SplitUrl? Split(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var match = SchemeAuthorityRegex().Match(address.Trim());
        if (!match.Success)
        {
            return null;
        }

        var scheme = match.Groups[1].Value.ToLowerInvariant();
        var authority = match.Groups[2].Value;
        var rest = match.Groups[3].Value;
        var at = authority.LastIndexOf('@');
        var userInfo = at >= 0 ? authority[..at] : null;
        var hostPort = authority[(at + 1)..].ToLowerInvariant();
        var port = string.Empty;

        var portMatch = HostPortRegex().Match(hostPort);
        if (portMatch.Success)
        {
            hostPort = portMatch.Groups[1].Value;
            port = portMatch.Groups[2].Value;
        }

        return new SplitUrl(scheme, userInfo, hostPort, port, rest);
    }

    /// <summary>
    /// <c>USER-PLAYLIST</c> section 11 comparison key: scheme and host lowercased, default port elided,
    /// leading slash added for empty HTTP/HTTPS paths; userinfo, non-default port, path, query and fragment verbatim.
    /// </summary>
    public static string ComparisonKey(string address)
    {
        var split = Split(address);
        if (split is not { Host.Length: > 0 } parts)
        {
            return address.Trim();
        }

        var defaultPort = parts.Scheme switch
        {
            "http" => "80",
            "https" => "443",
            "rtsp" => "554",
            _ => null
        };
        var port = parts.Port.Length > 0 && parts.Port != defaultPort ? ":" + parts.Port : string.Empty;
        var rest = parts.Rest;
        if (parts.Scheme is "http" or "https" && !rest.StartsWith('/'))
        {
            rest = "/" + rest;
        }

        var user = parts.UserInfo is not null ? parts.UserInfo + "@" : string.Empty;
        return $"{parts.Scheme}://{user}{parts.Host}{port}{rest}";
    }

    /// <summary>
    /// <c>STREAM-BANK</c> channel identity: <see cref="ComparisonKey"/> with trailing slashes trimmed and
    /// <c>http</c> / <c>https</c> collapsed to one token (<c>web://</c>).
    /// </summary>
    public static string ChannelIdentity(string address) => IdentityOfKey(ComparisonKey(address));

    /// <summary><see cref="ChannelIdentity"/> of an address whose <see cref="ComparisonKey"/> is already at hand.</summary>
    internal static string IdentityOfKey(string comparisonKey)
    {
        var key = comparisonKey.TrimEnd('/');
        if (key.StartsWith("https://", StringComparison.Ordinal))
        {
            return "web://" + key["https://".Length..];
        }

        if (key.StartsWith("http://", StringComparison.Ordinal))
        {
            return "web://" + key["http://".Length..];
        }

        return key;
    }

    public static bool IsLoadable(string? address, bool allowBroadcastFmsx)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Length > LibraryBackupFormat.MaxAddressLength)
        {
            return false;
        }

        var split = Split(address);
        return split is { Host.Length: > 0 } parts &&
            (parts.Scheme is "http" or "https" or "rtsp" || (allowBroadcastFmsx && parts.Scheme == "fmsx"));
    }

    /// <summary>
    /// Distinguishes local filesystem and UNC share paths from other unsupported schemes for export reporting (rule 15).
    /// </summary>
    public static bool IsLocalFileOrShare(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        var trimmed = address.Trim();
        if (trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }

        return trimmed.Length >= 2 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':';
    }

    /// <summary>
    /// <c>STREAM-LIBRARY-BACKUP</c> rule 12: returns true when an address may carry a login, secret query parameter,
    /// credential path segment, or exchange broadcast capability. Errs on the side of returning true when in doubt.
    /// </summary>
    public static bool IsPrivateAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        var split = Split(address);
        if (split is not { } parts)
        {
            return address.Contains('@', StringComparison.Ordinal);
        }

        if (parts.UserInfo is not null ||
            (parts.Port.Length == 0 && parts.Host.Contains(':', StringComparison.Ordinal) && !parts.Host.StartsWith('[')))
        {
            return true;
        }

        if (parts.Scheme == "fmsx")
        {
            return true;
        }

        var queryOrFragment = parts.Rest.IndexOfAny(['?', '#']);
        var path = queryOrFragment >= 0 ? parts.Rest[..queryOrFragment] : parts.Rest;
        if (parts.Scheme == "https" && path.StartsWith("/v2/b/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (CredentialPathRegex().IsMatch(path))
        {
            return true;
        }

        var queryStart = parts.Rest.IndexOf('?');
        if (queryStart >= 0)
        {
            var fragmentStart = parts.Rest.IndexOf('#', queryStart + 1);
            var query = fragmentStart >= 0
                ? parts.Rest[(queryStart + 1)..fragmentStart]
                : parts.Rest[(queryStart + 1)..];
            foreach (var pair in query.Split('&'))
            {
                var eq = pair.IndexOf('=');
                if (eq <= 0 || eq == pair.Length - 1)
                {
                    continue;
                }

                var name = pair[..eq];
                if (name.StartsWith("amp;", StringComparison.OrdinalIgnoreCase))
                {
                    name = name[4..];
                }

                if (SecretQueryNames.Contains(name))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsPrivateChannel(LibraryBackupChannel channel)
    {
        if (channel.Resource is not null || channel.HttpUserAgent is not null || channel.HttpReferrer is not null)
        {
            return true;
        }

        if (IsPrivateAddress(channel.Url))
        {
            return true;
        }

        return channel.Homepage is not null && IsPrivateAddress(channel.Homepage);
    }

    public static int CountPrivateEntries(
        LibraryBackupDocument document,
        IReadOnlySet<string> publishedBankIdentities)
    {
        var count = 0;
        foreach (var channel in document.Channels)
        {
            if (IsPrivateChannel(channel))
            {
                count++;
            }
        }

        var seenCatalogIdentities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in EnumerateAllReferences(document))
        {
            if (!reference.IsCatalog || reference.CatalogUrl is null)
            {
                continue;
            }

            var identity = ChannelIdentity(reference.CatalogUrl);
            if (!seenCatalogIdentities.Add(identity) || publishedBankIdentities.Contains(identity))
            {
                continue;
            }

            if (IsPrivateAddress(reference.CatalogUrl))
            {
                count++;
            }
        }

        return count;
    }

    public static IEnumerable<LibraryBackupReference> EnumerateAllReferences(LibraryBackupDocument document)
    {
        foreach (var pin in document.Pins)
        {
            yield return pin;
        }

        foreach (var collection in document.Collections)
        {
            foreach (var member in collection.Members)
            {
                yield return member;
            }
        }

        foreach (var hidden in document.Hidden)
        {
            yield return hidden;
        }

        foreach (var pairing in document.SchedulePairings)
        {
            yield return pairing.Reference;
        }
    }

    /// <summary>
    /// Tells a repeated reference (rule 18). A catalog reference is told by the exact address it carries: the bank can
    /// list an <c>http</c> and an <c>https</c> row, or a slash twin, and those are two channels (rules 5 and 22).
    /// </summary>
    public static string ReferenceKey(LibraryBackupReference reference) =>
        reference.IsChannel
            ? "channel " + reference.ChannelId!.Value.ToString("D")
            : "catalog " + ComparisonKey(reference.CatalogUrl!);

    public static IEnumerable<string> ChannelMatchKeys(LibraryBackupChannel channel)
    {
        yield return "key " + ComparisonKey(channel.Url);
        if (!string.IsNullOrWhiteSpace(channel.Broadcast?.SourceId))
        {
            yield return "source " + channel.Broadcast.SourceId;
        }

        if (!string.IsNullOrWhiteSpace(channel.Resource?.Path))
        {
            yield return "resource " + channel.Resource.Path;
        }
    }

    public static IEnumerable<string> ChannelMatchKeys(StreamChannel channel)
    {
        yield return "key " + ComparisonKey(channel.Url);
        if (!string.IsNullOrWhiteSpace(channel.FastMediaSorterBroadcast?.SourceId))
        {
            yield return "source " + channel.FastMediaSorterBroadcast.SourceId;
        }

        if (!string.IsNullOrWhiteSpace(channel.ResourceKey))
        {
            yield return "resource " + channel.ResourceKey;
        }
    }

    public static string? NormalizeCollectionName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var folded = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (folded.Length == 0)
        {
            return null;
        }

        return folded.Length <= LibraryBackupFormat.MaxCollectionNameLength
            ? folded
            : folded[..LibraryBackupFormat.MaxCollectionNameLength];
    }

    public static bool IsValidHeader(string? value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= maxLength &&
        !ControlCharRegex().IsMatch(value);

    public static bool IsValidText(string? value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength;

    public static string HostFallback(string address) =>
        Split(address) is { Host.Length: > 0 } parts ? parts.Host : address.Trim();
}
