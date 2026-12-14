using System.Text.Json;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0401: reads and writes <c>picture-preferences.json</c> beside <c>quality-memory.json</c>.
/// Kept separate from <see cref="CatalogState"/> so catalog refreshes never depend on it and picture
/// adjustments never rewrite the whole catalog file. Follows the same atomic replace and SP-0175
/// unreadable-file refusal discipline as <see cref="QualityMemoryStore"/>.
/// </summary>
public sealed class VideoPicturePreferencesStore
{
    private const string StateFileName = "picture-preferences.json";
    private const string TemporaryFileExtension = ".tmp";

    private readonly string _directory;
    private readonly string _path;
    private volatile bool _unreadable;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        Converters =
        {
            new TolerantEnumConverter<VideoAspectMode>(VideoAspectMode.Default),
            new TolerantEnumConverter<VideoDeinterlaceMode>(VideoDeinterlaceMode.Auto)
        }
    };

    public VideoPicturePreferencesStore(string directory)
    {
        _directory = directory;
        _path = Path.Combine(directory, StateFileName);
    }

    /// <summary>The file this store reads and writes.</summary>
    public string FilePath => _path;

    /// <summary>
    /// Reads all stored picture preferences, or an empty list when absent, empty, or unreadable.
    /// An unreadable file is left untouched and blocks writes until a subsequent load succeeds.
    /// </summary>
    public async Task<IReadOnlyList<ChannelPicturePreference>> LoadAsync(CancellationToken cancellationToken = default)
    {
        var (entries, status, _) = await DurableFile
            .ReadAsync<List<ChannelPicturePreference>>(_path, _jsonOptions, cancellationToken)
            .ConfigureAwait(false);
        _unreadable = status == FileReadStatus.Unreadable;
        return Sanitize(entries);
    }

    /// <summary>
    /// Atomically replaces the preference file. Returns false when writing failed or was refused
    /// because the last read could not parse the existing file.
    /// </summary>
    public async Task<bool> SaveAsync(
        IReadOnlyList<ChannelPicturePreference> entries,
        CancellationToken cancellationToken = default)
    {
        if (_unreadable)
        {
            return false;
        }

        var temporaryPath = _path + TemporaryFileExtension;
        try
        {
            Directory.CreateDirectory(_directory);
            await DurableFile.ReplaceAsync(
                _path,
                temporaryPath,
                (stream, token) => JsonSerializer.SerializeAsync(stream, entries, _jsonOptions, token),
                cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            TryDelete(temporaryPath);
            return false;
        }
    }

    private static IReadOnlyList<ChannelPicturePreference> Sanitize(List<ChannelPicturePreference>? entries) =>
        entries?
            .Where(entry => entry is not null && !string.IsNullOrWhiteSpace(entry.Url))
            .ToList()
        ?? [];

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // A stranded temp file is overwritten by the next save; failing cleanup must not report an error.
        }
    }
}
