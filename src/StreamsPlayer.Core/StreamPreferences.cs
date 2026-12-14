using System.Text.Json;

namespace StreamsPlayer.Core;

/// <summary>
/// User topic preferences used to order streams by preferred music genres and topics (STRWIN-0349).
/// Stored in its own small sibling file (<c>stream-preferences.json</c>) beside <c>browsing-session.json</c>
/// so changing preferences never rewrites the multi-megabyte channel catalog.
/// </summary>
public sealed record StreamPreferences
{
    public int SchemaVersion { get; init; } = 1;

    /// <summary>
    /// Ordered list of preferred canonical rubric identifiers (as in <see cref="CatalogTopics"/>).
    /// Earlier entries rank ahead of later entries when sorting by preferences.
    /// </summary>
    public IReadOnlyList<string> PreferredTopics { get; init; } = [];

    /// <summary>
    /// Whether the one-time launch preference prompt has already been answered (saved or skipped).
    /// </summary>
    public bool PromptCompleted { get; init; }

    /// <summary>
    /// Returns a normalized copy with trimmed, non-empty, case-insensitively deduplicated topics.
    /// </summary>
    public StreamPreferences Normalize() =>
        this with { PreferredTopics = NormalizeTopics(PreferredTopics) };

    public static IReadOnlyList<string> NormalizeTopics(IEnumerable<string?>? topics)
    {
        if (topics is null)
        {
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in topics)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed) || !seen.Add(trimmed))
            {
                continue;
            }

            result.Add(trimmed);
        }

        return result;
    }

    /// <summary>
    /// Combines visible dialog selections with hidden adult selections when <paramref name="hideAdultContent"/>
    /// is enabled so saving never silently drops a previously chosen adult preference (STRWIN-0386 S07-4).
    /// </summary>
    public static IReadOnlyList<string> MergeVisibleSelection(
        IEnumerable<string?>? visibleSelected,
        IEnumerable<string?>? initialTopics,
        bool hideAdultContent)
    {
        var visible = NormalizeTopics(visibleSelected);
        if (!hideAdultContent || initialTopics is null)
        {
            return visible;
        }

        var hiddenAdult = NormalizeTopics(initialTopics).Where(CatalogTopics.IsAdult);
        return NormalizeTopics(visible.Concat(hiddenAdult));
    }
}

/// <summary>
/// Reads and writes <see cref="StreamPreferences"/> in <c>stream-preferences.json</c> using atomic replace
/// and SP-0175 unreadable-file preservation.
/// </summary>
public sealed class StreamPreferencesStore
{
    private const string TemporaryFilePrefix = "stream-preferences-";
    private const string TemporaryFileExtension = ".tmp";
    private const string UnreadablePreferencesMessage =
        "The stream-preferences file could not be read, so it is preserved untouched until a read succeeds (SP-0175).";

    private readonly string _directory;
    private readonly string _preferencesPath;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private volatile bool _unreadable;

    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public StreamPreferencesStore(string directory)
    {
        _directory = directory;
        _preferencesPath = Path.Combine(directory, "stream-preferences.json");
    }

    public string PreferencesPath => _preferencesPath;

    public bool IsUnreadable => _unreadable;

    public async Task<StreamPreferences> LoadAsync(CancellationToken cancellationToken = default)
    {
        var (preferences, status, _) = await DurableFile
            .ReadAsync<StreamPreferences>(_preferencesPath, _jsonOptions, cancellationToken)
            .ConfigureAwait(false);
        if (status == FileReadStatus.Read)
        {
            _unreadable = false;
            return (preferences ?? new StreamPreferences()).Normalize();
        }

        if (status == FileReadStatus.Unreadable)
        {
            _unreadable = true;
            return new StreamPreferences();
        }

        _unreadable = false;
        return new StreamPreferences();
    }

    public async Task SaveAsync(StreamPreferences preferences, CancellationToken cancellationToken = default)
    {
        await _saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_unreadable)
            {
                // STRWIN-0386 S20-5: re-probe under the gate so a fixed or removed file recovers in-session
                // while a still-unreadable file stays preserved untouched (SP-0175).
                var (_, status, _) = await DurableFile
                    .ReadAsync<StreamPreferences>(_preferencesPath, _jsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                if (status == FileReadStatus.Unreadable)
                {
                    throw new IOException(UnreadablePreferencesMessage);
                }

                _unreadable = false;
            }

            var normalized = preferences.Normalize();
            Directory.CreateDirectory(_directory);
            var temporaryPath = Path.Combine(
                _directory, $"{TemporaryFilePrefix}{Guid.NewGuid():N}{TemporaryFileExtension}");
            try
            {
                await DurableFile.ReplaceAsync(
                    _preferencesPath,
                    temporaryPath,
                    (stream, token) => JsonSerializer.SerializeAsync(stream, normalized, _jsonOptions, token),
                    cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                TryDelete(temporaryPath);
                throw;
            }

            RemoveStrandedTemporaryFiles();
        }
        finally
        {
            _saveGate.Release();
        }
    }

    private void RemoveStrandedTemporaryFiles()
    {
        var staleBefore = DateTime.UtcNow - TimeSpan.FromHours(1);
        foreach (var path in Directory.EnumerateFiles(_directory, $"{TemporaryFilePrefix}*{TemporaryFileExtension}"))
        {
            if (File.GetLastWriteTimeUtc(path) < staleBefore)
            {
                TryDelete(path);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup; never fail a completed save.
        }
    }
}

/// <summary>
/// Pure preference-first channel ordering (STRWIN-0349). Channels matching a preferred topic appear first
/// in preference rank order, followed by non-matching channels; ties break alphabetically by title.
/// </summary>
public static class StreamPreferenceSorter
{
    public const string SortModeValue = "Preferences";

    public static IEnumerable<StreamChannel> Sort(
        IEnumerable<StreamChannel> channels,
        IReadOnlyList<string>? preferredTopics)
    {
        var normalized = StreamPreferences.NormalizeTopics(preferredTopics);
        if (normalized.Count == 0)
        {
            return channels.OrderBy(channel => channel.Title, StringComparer.OrdinalIgnoreCase);
        }

        var ranks = new Dictionary<string, int>(normalized.Count, StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < normalized.Count; index++)
        {
            ranks[normalized[index]] = index;
        }

        var fallbackRank = normalized.Count;
        return channels
            .OrderBy(channel => RankOf(channel.Topic, ranks, fallbackRank))
            .ThenBy(channel => channel.Title, StringComparer.OrdinalIgnoreCase);
    }

    private static int RankOf(string? topic, Dictionary<string, int> ranks, int fallbackRank)
    {
        if (string.IsNullOrWhiteSpace(topic))
        {
            return fallbackRank;
        }

        return ranks.TryGetValue(topic.Trim(), out var rank) ? rank : fallbackRank;
    }
}
