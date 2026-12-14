namespace StreamsPlayer.Core;

/// <summary>
/// SP-0030, SP-0098 &amp; STRWIN-0348: explicit, user-confirmed removal of catalog rows:
/// - <see cref="RemoveDownloaded"/> removes only <see cref="SourceOrigin.Catalog"/> rows that are not user-authored.
/// - <see cref="RemoveImportedBank"/> removes only <see cref="SourceOrigin.LocalCatalog"/> rows that are not user-authored.
/// - <see cref="ClearBroadcastDatabase"/> deletes every channel (all origins, including user-authored), collections,
///   listening history, hidden catalog URLs, and catalog atlases/dates while keeping application settings.
/// </summary>
public static class CatalogPurge
{
    public static int CountDownloaded(CatalogState state)
    {
        // SP-0183: only count downloadable channels that are not user-authored
        var authoredIds = UserAuthoredChannels.Identify(state);
        return state.Channels.Count(channel => 
            channel.SourceOrigin == SourceOrigin.Catalog && !authoredIds.Contains(channel.Id));
    }

    public static CatalogPurgeResult RemoveDownloaded(CatalogState state)
    {
        // SP-0183: do not delete user-authored content - channels marked by UserAuthoredChannels
        var authoredIds = UserAuthoredChannels.Identify(state);
        
        var removableChannels = state.Channels
            .Where(channel => channel.SourceOrigin == SourceOrigin.Catalog && !authoredIds.Contains(channel.Id))
            .ToList();
            
        var removedIds = removableChannels.Select(channel => channel.Id).ToList();

        if (removedIds.Count == 0)
        {
            return new CatalogPurgeResult(state, []);
        }

        var kept = state.Channels
            .Where(channel => channel.SourceOrigin != SourceOrigin.Catalog || authoredIds.Contains(channel.Id))
            .ToList();

        // SP-0177: the downloaded rows' bookkeeping leaves with them - the atlases nothing indexes any more
        // (the save sweeps their files), and the download and snapshot dates, which describe no row now and
        // would otherwise keep the provenance line claiming a refresh and the first-run offer away for good.
        return new CatalogPurgeResult(
            FaviconAtlasReferences.ReleaseUnreferenced(state with
            {
                Channels = kept,
                LastCatalogRefreshAt = null,
                AppliedSnapshotDate = null
            }, writtenSlot: null),
            removedIds);
    }

    /// <summary>
    /// SP-0184 A14-1: counts the imported-bank rows a purge would remove - those carrying nothing the user made,
    /// the same rule <see cref="CountDownloaded"/> applies.
    /// </summary>
    public static int CountImportedBank(CatalogState state)
    {
        var authoredIds = UserAuthoredChannels.Identify(state);
        return state.Channels.Count(channel =>
            channel.SourceOrigin == SourceOrigin.LocalCatalog && !authoredIds.Contains(channel.Id));
    }

    public static CatalogPurgeResult RemoveImportedBank(CatalogState state)
    {
        // SP-0184 A14-1: a pinned, collected or listened-to row is the user's work and stays, as in RemoveDownloaded.
        var authoredIds = UserAuthoredChannels.Identify(state);
        var removedIds = state.Channels
            .Where(channel => channel.SourceOrigin == SourceOrigin.LocalCatalog && !authoredIds.Contains(channel.Id))
            .Select(channel => channel.Id)
            .ToList();

        if (removedIds.Count == 0)
        {
            return new CatalogPurgeResult(state, []);
        }

        var removed = removedIds.ToHashSet();
        var kept = state.Channels
            .Where(channel => !removed.Contains(channel.Id))
            .ToList();

        var newState = state with { Channels = kept };
        if (!kept.Any(channel => channel.FaviconSource == FaviconSource.Imported))
        {
            newState = newState with { ImportedAtlasFileName = null };
        }

        return new CatalogPurgeResult(newState, removedIds);
    }

    /// <summary>
    /// STRWIN-0348: reports whether the broadcast database holds any channels, collections,
    /// listening history, hidden catalog URLs, or catalog atlases/dates to clear.
    /// </summary>
    public static bool HasBroadcastDatabaseContent(CatalogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Channels.Count > 0 ||
            state.Collections.Count > 0 ||
            state.ListeningHistory.Count > 0 ||
            state.HiddenCatalogUrls.Count > 0 ||
            state.PinnedOrder is { Count: > 0 } ||
            state.AtlasFileName is not null ||
            state.SnapshotAtlasFileName is not null ||
            state.ImportedAtlasFileName is not null ||
            state.LastCatalogRefreshAt is not null ||
            state.AppliedSnapshotDate is not null;
    }

    /// <summary>
    /// STRWIN-0348: explicit, user-confirmed full clear of the broadcast database - removes every
    /// channel (downloaded, imported catalog, M3U/file-imported, and manually added), all collections,
    /// listening history, hidden catalog URLs, resume channel ids, and catalog atlases/dates while
    /// preserving all application preferences.
    /// </summary>
    public static CatalogPurgeResult ClearBroadcastDatabase(CatalogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!HasBroadcastDatabaseContent(state))
        {
            return new CatalogPurgeResult(state, []);
        }

        var removedIds = state.Channels.Select(channel => channel.Id).ToList();
        var cleared = state with
        {
            Channels = [],
            Collections = [],
            ListeningHistory = [],
            HiddenCatalogUrls = [],
            PinnedOrder = null,
            AtlasFileName = null,
            SnapshotAtlasFileName = null,
            ImportedAtlasFileName = null,
            LastCatalogRefreshAt = null,
            AppliedSnapshotDate = null,
            ResumeChannelIds = []
        };

        return new CatalogPurgeResult(cleared, removedIds);
    }
}
