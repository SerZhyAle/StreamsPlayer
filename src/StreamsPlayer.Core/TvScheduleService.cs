using System.Net.Http;
using System.Runtime.ExceptionServices;

namespace StreamsPlayer.Core;

/// <summary>
/// SP-0075: one explicit download of a user-supplied XMLTV address. There is no other caller and no
/// schedule of calls: the product never fetches a schedule on its own (strategic constraint, and the
/// same rule the catalog follows).
/// </summary>
public sealed class TvScheduleService(HttpClient httpClient)
{
    /// <summary>
    /// A usable schedule address: absolute http or https. Anything else is refused before any request,
    /// so a typo cannot turn into a file read or an unexpected protocol.
    /// </summary>
    public static bool TryParseSource(string? text, out Uri source)
    {
        source = null!;
        if (string.IsNullOrWhiteSpace(text) ||
            !Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        source = uri;
        return true;
    }

    /// <summary>
    /// STRWIN-0400: parses one or more newline-separated XMLTV addresses (up to <see cref="TvScheduleLimits.MaximumSources"/>),
    /// deduplicating repeated addresses while keeping first-seen priority order.
    /// </summary>
    public static bool TryParseSources(
        string? text,
        out IReadOnlyList<Uri> sources,
        out TvScheduleSourcesError error,
        out string? invalidEntry)
    {
        sources = [];
        invalidEntry = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = TvScheduleSourcesError.Empty;
            return false;
        }

        var parsed = new List<Uri>();
        // STRWIN-0448 (S20-6): Uri.ToString() already folds scheme and host case; path and query case is significant.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (!TryParseSource(trimmed, out var uri))
            {
                error = TvScheduleSourcesError.InvalidAddress;
                invalidEntry = trimmed;
                return false;
            }

            if (seen.Add(uri.ToString()))
            {
                parsed.Add(uri);
            }
        }

        if (parsed.Count == 0)
        {
            error = TvScheduleSourcesError.Empty;
            return false;
        }

        if (parsed.Count > TvScheduleLimits.MaximumSources)
        {
            error = TvScheduleSourcesError.TooManySources;
            return false;
        }

        sources = parsed;
        error = TvScheduleSourcesError.None;
        return true;
    }
    /// <summary>How many redirects on the consented host are followed before the address is given up on.</summary>
    public const int MaximumRedirects = 5;

    /// <summary>
    /// Whether a redirect may be followed: the user agreed to download from one host, so the target keeps that
    /// host and never steps from https down to http.
    /// </summary>
    public static bool IsRedirectAllowed(Uri source, Uri target) =>
        string.Equals(source.Host, target.Host, StringComparison.OrdinalIgnoreCase) &&
        (target.Scheme == Uri.UriSchemeHttps ||
         (target.Scheme == Uri.UriSchemeHttp && source.Scheme == Uri.UriSchemeHttp));

    /// <remarks>
    /// <paramref name="httpClient"/> must not follow redirects itself (<c>AllowAutoRedirect = false</c>): they are
    /// followed here, one hop at a time, so that none reaches a host the user did not agree to.
    /// </remarks>
    /// <exception cref="HttpRequestException">The server refused or could not be reached, or redirected away from the consented host.</exception>
    /// <exception cref="InvalidDataException">Too large, not XML, or not XMLTV.</exception>
    /// <exception cref="TimeoutException">No response head in time, or the transfer went silent.</exception>
    /// <exception cref="OperationCanceledException">Cancelled by the user.</exception>
    public async Task<TvScheduleDocument> DownloadAsync(
        Uri source,
        DateTimeOffset now,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await GetFollowingConsentedRedirectsAsync(source, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await HttpDownload.ReadAllBytesAsync(
                response, progress, TvScheduleLimits.MaximumDownloadBytes, TvScheduleLimits.IdleTimeout, cancellationToken)
            .ConfigureAwait(false);
        var channels = await Task.Run(() => XmltvParser.Parse(body, now, cancellationToken), cancellationToken).ConfigureAwait(false);
        return new TvScheduleDocument(TvScheduleDocument.CurrentSchemaVersion, source.ToString(), now, channels, [source.ToString()]);
    }

    /// <summary>
    /// STRWIN-0400: downloads and merges 1..<see cref="TvScheduleLimits.MaximumSources"/> explicit XMLTV
    /// sources sequentially. A failed source does not abort the remaining sources; a single failing source
    /// rethrows so single-source callers keep their original exception behaviour.
    /// </summary>
    public async Task<TvScheduleDownloadResult> DownloadManyAsync(
        IReadOnlyList<Uri> sources,
        DateTimeOffset now,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count == 0 || sources.Count > TvScheduleLimits.MaximumSources)
        {
            throw new ArgumentOutOfRangeException(nameof(sources));
        }

        var loadedSources = new List<Uri>(sources.Count);
        var loadedChannelLists = new List<IReadOnlyList<TvScheduleChannel>>(sources.Count);
        var failures = new List<TvScheduleSourceFailure>();
        ExceptionDispatchInfo? singleFailure = null;

        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var doc = await DownloadAsync(source, now, progress, cancellationToken).ConfigureAwait(false);
                loadedSources.Add(source);
                loadedChannelLists.Add(doc.Channels);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is HttpRequestException or InvalidDataException
                or TimeoutException or OperationCanceledException or IOException or UnauthorizedAccessException)
            {
                if (sources.Count == 1)
                {
                    singleFailure = ExceptionDispatchInfo.Capture(exception);
                }

                failures.Add(new TvScheduleSourceFailure(source, exception));
            }
        }

        if (singleFailure is not null)
        {
            singleFailure.Throw();
        }

        var sourceUrls = sources.Select(uri => uri.ToString()).ToArray();
        if (loadedChannelLists.Count == 0)
        {
            var emptyDoc = new TvScheduleDocument(TvScheduleDocument.CurrentSchemaVersion, sourceUrls[0], now, [], sourceUrls);
            return new TvScheduleDownloadResult(emptyDoc, loadedSources, failures);
        }

        var merged = loadedChannelLists.Count == 1
            ? loadedChannelLists[0]
            : TvScheduleMerger.Merge(loadedChannelLists, now);
        var document = new TvScheduleDocument(TvScheduleDocument.CurrentSchemaVersion, sourceUrls[0], now, merged, sourceUrls);
        return new TvScheduleDownloadResult(document, loadedSources, failures);
    }

    private async Task<HttpResponseMessage> GetFollowingConsentedRedirectsAsync(Uri source, CancellationToken cancellationToken)
    {
        var current = source;
        for (var hop = 0; ; hop++)
        {
            var response = await HttpDownload
                .GetForHeadersAsync(httpClient, current, TvScheduleLimits.HeaderTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (!IsRedirectStatus(response.StatusCode) || response.Headers.Location is not { } location)
            {
                return response;
            }

            using (response)
            {
                var target = location.IsAbsoluteUri ? location : new Uri(current, location);
                if (!IsRedirectAllowed(source, target))
                {
                    throw new HttpRequestException(
                        $"The schedule address redirected to {target.Host}, which is not the host that was agreed to ({source.Host}).");
                }

                if (hop >= MaximumRedirects)
                {
                    throw new HttpRequestException("The schedule address redirected too many times.");
                }

                current = target;
            }
        }
    }

    private static bool IsRedirectStatus(System.Net.HttpStatusCode status) =>
        status is System.Net.HttpStatusCode.MovedPermanently or System.Net.HttpStatusCode.Found
            or System.Net.HttpStatusCode.SeeOther or System.Net.HttpStatusCode.TemporaryRedirect
            or System.Net.HttpStatusCode.PermanentRedirect;
}
