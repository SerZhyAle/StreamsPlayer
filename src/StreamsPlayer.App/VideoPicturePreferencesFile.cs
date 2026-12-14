using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0401: process-wide serialized access over <c>picture-preferences.json</c>, mirroring
/// <see cref="QualityMemoryFile"/> so concurrent player windows never clobber one another's saves.
/// </summary>
internal static class VideoPicturePreferencesFile
{
    private static readonly VideoPicturePreferencesStore Store = new(AppPaths.DataDirectory);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    internal static async Task<VideoPictureSettings> RecallAsync(string url)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var entries = await Store.LoadAsync().ConfigureAwait(false);
            return VideoPicturePreferences.Recall(entries, url);
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static async Task<bool> RecordAsync(string url, VideoPictureSettings settings, DateTimeOffset now)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var entries = await Store.LoadAsync().ConfigureAwait(false);
            return await Store.SaveAsync(VideoPicturePreferences.Record(entries, url, settings, now))
                .ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }
}
