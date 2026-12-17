using System.Text.Json;

namespace StreamsPlayer.Core;

/// <summary>
/// SP-0075: <c>tv-schedule.json</c> and <c>tv-schedule-bindings.json</c> beside the catalog state.
///
/// <para>Deliberately not fields of <see cref="CatalogState"/>: the schedule is external data that is
/// replaced wholesale on every download, and the user's bindings are keyed by URL beside it - the same
/// split SP-0071 made for quality memory. Neither file can reach a catalog row, so a refresh, a merge or
/// a corrupt schedule never touches a MANUAL or IMPORTED channel.</para>
///
/// <para>Reads are tolerant: an absent, unreadable or newer-schema file reads as "no schedule" / "no
/// bindings". Writes are atomic (temp file then move) and report failure as <c>false</c>. One boundary
/// (SP-0175): a file that could not be read is never written over - the store refuses the save as
/// <c>false</c> until a read has succeeded, so a transient lock cannot cost every manual binding.</para>
/// </summary>
public sealed class TvScheduleStore
{
    public const string ScheduleFileName = "tv-schedule.json";
    public const string BindingsFileName = "tv-schedule-bindings.json";
    private const string TemporaryFileExtension = ".tmp";

    private readonly string _directory;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    // Set by the matching load; read by the matching save. Volatile: loads and saves arrive from
    // independent UI handlers.
    private volatile bool _scheduleUnreadable;
    private volatile bool _bindingsUnreadable;

    // STRWIN-0448 (S12-3/S20-4): STREAM-LIBRARY-BACKUP rule 28 holds until the next start, so neither a later
    // successful read nor Delete clears it.
    private volatile bool _bindingsRecoveryFailed;

    public TvScheduleStore(string directory)
    {
        _directory = directory;
    }

    public string SchedulePath => Path.Combine(_directory, ScheduleFileName);
    public string BindingsPath => Path.Combine(_directory, BindingsFileName);

    public async Task<TvScheduleDocument?> LoadScheduleAsync(CancellationToken cancellationToken = default)
    {
        var (document, status, _) = await DurableFile
            .ReadAsync<TvScheduleDocument>(SchedulePath, _jsonOptions, cancellationToken)
            .ConfigureAwait(false);
        _scheduleUnreadable = status == FileReadStatus.Unreadable;
        return document is { SchemaVersion: TvScheduleDocument.CurrentSchemaVersion, Channels: not null }
            ? document
            : null;
    }

    public async Task<IReadOnlyList<TvScheduleBinding>> LoadBindingsAsync(CancellationToken cancellationToken = default)
    {
        var (bindings, status, _) = await DurableFile
            .ReadAsync<List<TvScheduleBinding>>(BindingsPath, _jsonOptions, cancellationToken)
            .ConfigureAwait(false);
        _bindingsUnreadable = status == FileReadStatus.Unreadable;
        return bindings?.Where(binding => !string.IsNullOrWhiteSpace(binding?.Url)).ToList() ?? [];
    }

    public Task<bool> SaveScheduleAsync(TvScheduleDocument document, CancellationToken cancellationToken = default) =>
        _scheduleUnreadable
            ? Task.FromResult(false)
            : WriteAsync(SchedulePath, document, cancellationToken);

    public Task<bool> SaveBindingsAsync(IReadOnlyList<TvScheduleBinding> bindings, CancellationToken cancellationToken = default) =>
        IsBindingsUnreadable
            ? Task.FromResult(false)
            : WriteAsync(BindingsPath, bindings, cancellationToken);

    /// <summary>Removes both files. Returns the number of files that existed and are now gone.</summary>
    /// <exception cref="IOException">A file exists and could not be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">A file exists and could not be deleted.</exception>
    public int Delete()
    {
        var removed = 0;
        foreach (var path in new[] { SchedulePath, BindingsPath })
        {
            if (path == BindingsPath && _bindingsRecoveryFailed)
            {
                continue; // fail closed: an unfinished restore may still need this file at the next start
            }

            if (File.Exists(path))
            {
                File.Delete(path);
                removed++;
            }

            // The file is gone, so there is no unreadable document left to protect: a later save may create it.
            // Cleared per file, so a failure on the second one does not keep the first one's refusal.
            if (path == SchedulePath)
            {
                _scheduleUnreadable = false;
            }
            else
            {
                _bindingsUnreadable = false;
            }
        }

        return removed;
    }

    public bool HasAnyFile => File.Exists(SchedulePath) || File.Exists(BindingsPath);

    /// <summary>STRWIN-0402: true when the bindings file could not be read or startup restore recovery failed.</summary>
    public bool IsBindingsUnreadable => _bindingsUnreadable || _bindingsRecoveryFailed;

    /// <summary>STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> rule 28: fail closed when startup recovery cannot finish.</summary>
    public void MarkBindingsUnreadable() => _bindingsRecoveryFailed = true;

    /// <summary>
    /// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> rule 11: reads bindings strictly and reports whether the file was
    /// unreadable so an export or restore never silently proceeds over a damaged or locked bindings store.
    /// </summary>
    public async Task<(IReadOnlyList<TvScheduleBinding> Bindings, bool Unreadable)> TryReadBindingsStrictAsync(
        CancellationToken cancellationToken = default)
    {
        var (bindings, status, _) = await DurableFile
            .ReadAsync<List<TvScheduleBinding>>(BindingsPath, _jsonOptions, cancellationToken)
            .ConfigureAwait(false);
        _bindingsUnreadable = status == FileReadStatus.Unreadable;
        if (status == FileReadStatus.Unreadable)
        {
            return ([], true);
        }

        return (bindings?.Where(binding => !string.IsNullOrWhiteSpace(binding?.Url)).ToList() ?? [], false);
    }

    internal byte[] SerializeBindings(IReadOnlyList<TvScheduleBinding> bindings) =>
        JsonSerializer.SerializeToUtf8Bytes(bindings, _jsonOptions);

    private async Task<bool> WriteAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        var temporaryPath = path + TemporaryFileExtension;
        try
        {
            Directory.CreateDirectory(_directory);
            await DurableFile.ReplaceAsync(
                path,
                temporaryPath,
                (stream, token) => JsonSerializer.SerializeAsync(stream, value, _jsonOptions, token),
                cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporaryPath);
            return false;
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
            // A stranded temp file is overwritten by the next save; it must not turn a failed write into a crash.
        }
    }
}
