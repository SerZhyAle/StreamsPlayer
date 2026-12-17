using System.Globalization;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> 0.1 sections 4.2 to 4.5:
/// preview computation, Merge and Replace restore over catalog state and TV schedule bindings, and waiting-reference settling.
/// </summary>
public static partial class LibraryBackupRestorer
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, LibraryBackupReader.PreferenceRule>> PreferenceRules =
        LibraryBackupReader.BuildPreferenceRules();

    public static LibraryBackupLibrarySummary SummarizeCurrentLibrary(
        CatalogState state,
        IReadOnlyList<TvScheduleBinding> bindings,
        IReadOnlyCollection<string>? publishedBankUrls = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(bindings);

        var export = LibraryBackupWriter.PrepareExport(
            state,
            bindings,
            includePreferences: false,
            producerVersion: null,
            DateTimeOffset.UtcNow,
            publishedBankUrls);

        if (!export.Succeeded || export.Document is null)
        {
            var fallbackChannels = state.Channels.Count(channel => channel.SourceOrigin != SourceOrigin.Catalog);
            var fallbackPins = state.Channels.Count(channel => channel.Pinned) +
                (state.PinnedOrder?.Count(item => item.IsCatalog) ?? 0);
            var fallbackMembers = state.Collections.Sum(collection =>
                collection.PendingMemberOrder?.Count ?? collection.ChannelIds.Count);
            return new LibraryBackupLibrarySummary(
                fallbackChannels,
                fallbackPins,
                state.Collections.Count,
                fallbackMembers,
                state.HiddenCatalogUrls.Count,
                bindings.Count,
                CountWaitingReferences(state, bindings));
        }

        var doc = export.Document;
        return new LibraryBackupLibrarySummary(
            doc.Channels.Count,
            doc.Pins.Count,
            doc.Collections.Count,
            doc.TotalCollectionMembers,
            doc.Hidden.Count,
            doc.SchedulePairings.Count,
            CountWaitingReferences(state, bindings));
    }

    public static LibraryBackupPreview BuildPreview(
        LibraryBackupReadResult readResult,
        CatalogState currentState,
        IReadOnlyList<TvScheduleBinding> currentBindings,
        IReadOnlyCollection<string>? publishedBankUrls = null)
    {
        ArgumentNullException.ThrowIfNull(readResult);
        if (!readResult.Accepted || readResult.Document is null)
        {
            throw new InvalidOperationException("Cannot build a restore preview from a refused backup file.");
        }

        var document = WithoutRepeats(readResult.Document, currentState);
        var bankIdentities = LibraryBackupWriter.PublishedIdentities(currentState, publishedBankUrls);
        var privateEntries = LibraryBackupAddress.CountPrivateEntries(document, bankIdentities);
        var waitingReferences = CountWaitingInDocument(document, currentState);
        var currentSummary = SummarizeCurrentLibrary(currentState, currentBindings, publishedBankUrls);
        return new LibraryBackupPreview(
            document,
            readResult.SkippedEntries,
            waitingReferences,
            privateEntries,
            currentSummary);
    }

    public static LibraryBackupRestoreResult Apply(
        CatalogState currentState,
        IReadOnlyList<TvScheduleBinding> currentBindings,
        LibraryBackupDocument file,
        LibraryBackupRestoreMode mode,
        DateTimeOffset now,
        Func<Guid>? mintId = null,
        IReadOnlyCollection<string>? publishedBankUrls = null)
    {
        ArgumentNullException.ThrowIfNull(currentState);
        ArgumentNullException.ThrowIfNull(currentBindings);
        ArgumentNullException.ThrowIfNull(file);

        file = WithoutRepeats(file, currentState);
        var working = mode == LibraryBackupRestoreMode.Replace
            ? WorkingLibrary.ForReplace(currentState, currentBindings, publishedBankUrls)
            : WorkingLibrary.FromState(currentState, currentBindings);
        var removedChannelIds = mode == LibraryBackupRestoreMode.Replace
            ? currentState.Channels
                .Where(channel => channel.SourceOrigin != SourceOrigin.Catalog && !working.Stays(channel.Id))
                .Select(channel => channel.Id)
                .ToList()
            : new List<Guid>();

        var hiddenBefore = working.Hidden.Items.Select(working.KeyOf).ToHashSet(StringComparer.Ordinal);
        var heldBefore = working.Pins.Items
            .Concat(working.Collections.SelectMany(collection => collection.Members.Items))
            .Select(working.KeyOf)
            .ToHashSet(StringComparer.Ordinal);

        var added = 0;
        var present = 0;
        var takenOver = 0;
        var kept = 0;
        var mintedIds = new List<Guid>();
        var targets = new Dictionary<Guid, LibraryBackupReference>();

        foreach (var source in file.Channels)
        {
            var isOwn = source.Origin != SourceOrigin.LocalCatalog;

            var sameOwn = working.FindOwn(LibraryBackupAddress.ChannelMatchKeys(source));
            if (sameOwn is not null)
            {
                targets[source.Id] = LibraryBackupReference.ForChannel(sameOwn.Id);
                present++;
                continue;
            }

            var hit = ResolveCatalog(working, source.Url, hiddenOnly: true);
            if (isOwn && hit is not null)
            {
                // Rule 24: an own channel takes over a bank channel only on the same comparison key, not looser identity.
                var hitAddress = hit.IsCatalog ? hit.CatalogUrl! : working.Row(hit.ChannelId!.Value).Url;
                if (!string.Equals(
                        LibraryBackupAddress.ComparisonKey(hitAddress),
                        LibraryBackupAddress.ComparisonKey(source.Url),
                        StringComparison.Ordinal))
                {
                    hit = null;
                }
            }

            if (hit is not null && (!isOwn || hiddenBefore.Contains(working.KeyOf(hit))))
            {
                targets[source.Id] = hit;
                if (isOwn)
                {
                    kept++;
                }
                else
                {
                    present++;
                }

                continue;
            }

            Guid assignedId;
            if (hit is not null)
            {
                takenOver++;
                var hitKey = working.KeyOf(hit);
                if (hit.IsCatalog)
                {
                    assignedId = working.TakeOverBankRow(hit.CatalogUrl!);
                }
                else
                {
                    assignedId = hit.ChannelId!.Value;
                    working.RemoveRow(assignedId);
                }

                working.RewriteReferences(hitKey, LibraryBackupReference.ForChannel(assignedId));
            }
            else
            {
                added++;
                assignedId = source.Id;
                if (working.IsIdTaken(assignedId))
                {
                    do
                    {
                        assignedId = mintId?.Invoke() ?? Guid.NewGuid();
                    }
                    while (working.IsIdTaken(assignedId));

                    mintedIds.Add(assignedId);
                }
            }

            working.Carry(MaterializeChannel(source, assignedId, now));
            targets[source.Id] = LibraryBackupReference.ForChannel(assignedId);
        }

        LibraryBackupReference MapReference(LibraryBackupReference reference, bool hiddenOnly)
        {
            if (reference.IsChannel)
            {
                return targets[reference.ChannelId!.Value];
            }

            var hit = ResolveCatalog(working, reference.CatalogUrl!, hiddenOnly);
            return hit ?? LibraryBackupReference.ForCatalog(reference.CatalogUrl!);
        }

        foreach (var sourceCollection in file.Collections)
        {
            var existingCollection = working.Collections.FirstOrDefault(item => item.Id == sourceCollection.Id)
                ?? working.Collections.FirstOrDefault(item =>
                    string.Equals(item.Name, sourceCollection.Name, StringComparison.OrdinalIgnoreCase));
            if (existingCollection is null)
            {
                existingCollection = working.AddCollection(sourceCollection.Id, sourceCollection.Name);
            }

            foreach (var member in sourceCollection.Members)
            {
                existingCollection.Members.Append(MapReference(member, hiddenOnly: false));
            }
        }

        foreach (var pin in file.Pins)
        {
            working.Pins.Append(MapReference(pin, hiddenOnly: false));
        }

        foreach (var hiddenRef in file.Hidden)
        {
            var mapped = MapReference(hiddenRef, hiddenOnly: true);
            if (heldBefore.Contains(working.KeyOf(mapped)))
            {
                kept++;
                continue;
            }

            // Rule 6: an own channel is deleted, never hidden.
            if (mapped.IsChannel && working.IsOwn(mapped.ChannelId!.Value))
            {
                continue;
            }

            working.Hidden.Append(mapped);
        }

        foreach (var sourcePairing in file.SchedulePairings)
        {
            var mappedRef = MapReference(sourcePairing.Reference, hiddenOnly: false);
            var existingPairing = working.AddPairing(mappedRef, sourcePairing.ScheduleChannelId);
            if (existingPairing is not null &&
                !string.Equals(existingPairing.ScheduleChannelId, sourcePairing.ScheduleChannelId, StringComparison.Ordinal))
            {
                kept++;
            }
        }

        if (mode == LibraryBackupRestoreMode.Replace)
        {
            working.AppendRetained();
        }

        var takePreferences = mode == LibraryBackupRestoreMode.Replace;
        var nextState = ApplyPreferences(currentState, file.Preferences, takePreferences, ref kept);
        var (finalState, finalBindings) = working.Materialize(nextState);
        var waitingCount = CountWaitingReferences(finalState, finalBindings);

        return new LibraryBackupRestoreResult(
            finalState,
            finalBindings,
            removedChannelIds,
            new LibraryBackupRestoreNumbers(added, present, takenOver, kept, Skipped: 0, waitingCount),
            mintedIds);
    }

    /// <summary>
    /// <c>STREAM-LIBRARY-BACKUP</c> rule 23: settles waiting catalog references in pins, collections, hidden list,
    /// and TV schedule bindings against newly arrived bank rows without touching the network.
    /// </summary>
    public static LibraryBackupSettleResult SettlePendingReferences(
        CatalogState state,
        IReadOnlyList<TvScheduleBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(bindings);

        var hasBankRows = state.Channels.Any(channel => channel.SourceOrigin is SourceOrigin.Catalog or SourceOrigin.LocalCatalog);
        if (!hasBankRows || !HasUnsettledReferences(state, bindings))
        {
            return new LibraryBackupSettleResult(state, bindings, SettledCount: 0, WaitingCount: CountWaitingReferences(state, bindings));
        }

        // FromState already points every reference the bank answers at its row. What is left for this step is a waiting
        // pin or member that an own channel answers (rule 22).
        var working = WorkingLibrary.FromState(state, bindings);
        var unsettledBefore = CountUnsettledCatalogSlots(state);
        var changed = working.SettleOntoOwnChannels();

        var (settledState, settledBindings) = working.Materialize(state);
        var unsettledAfter = CountUnsettledCatalogSlots(settledState);
        var waitingAfter = CountWaitingReferences(settledState, settledBindings);
        var settledCount = Math.Max(0, unsettledBefore - unsettledAfter);

        if (!changed && settledCount == 0)
        {
            // A hidden address or a pairing that only takes the bank row's spelling empties no counted slot, so the two
            // lists are compared themselves - without this the restored hide or pairing would never take effect. The
            // rows, their order and the pins stay as they are.
            var respelt = settledState.HiddenCatalogUrls.SequenceEqual(state.HiddenCatalogUrls, StringComparer.Ordinal)
                ? state
                : state with { HiddenCatalogUrls = settledState.HiddenCatalogUrls };
            return new LibraryBackupSettleResult(
                respelt,
                settledBindings.SequenceEqual(bindings) ? bindings : settledBindings,
                SettledCount: 0,
                WaitingCount: waitingAfter);
        }

        return new LibraryBackupSettleResult(settledState, settledBindings, settledCount, waitingAfter);
    }

    private static bool HasUnsettledReferences(CatalogState state, IReadOnlyList<TvScheduleBinding> bindings)
    {
        if (state.PinnedOrder?.Any(item => item.IsCatalog) == true)
        {
            return true;
        }

        if (state.Collections.Any(collection => collection.PendingMemberOrder is { Count: > 0 }))
        {
            return true;
        }

        var bankKeys = new HashSet<string>(StringComparer.Ordinal);
        var bankIdentities = new HashSet<string>(StringComparer.Ordinal);
        var ownKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var channel in state.Channels)
        {
            var key = LibraryBackupAddress.ComparisonKey(channel.Url);
            if (channel.SourceOrigin is SourceOrigin.Catalog or SourceOrigin.LocalCatalog)
            {
                bankKeys.Add(key);
                bankIdentities.Add(LibraryBackupAddress.IdentityOfKey(key));
            }
            else
            {
                ownKeys.Add(key);
            }
        }

        // Spelled unlike every bank row (scheme, trailing slash) but one row has the same channel identity.
        bool IsRespelt(string url)
        {
            var key = LibraryBackupAddress.ComparisonKey(url);
            return !bankKeys.Contains(key) && bankIdentities.Contains(LibraryBackupAddress.IdentityOfKey(key));
        }

        return state.HiddenCatalogUrls.Any(IsRespelt) ||
            bindings.Any(binding =>
                !ownKeys.Contains(LibraryBackupAddress.ComparisonKey(binding.Url)) && IsRespelt(binding.Url));
    }

    private static int CountUnsettledCatalogSlots(CatalogState state)
    {
        var count = 0;
        if (state.PinnedOrder is not null)
        {
            count += state.PinnedOrder.Count(item => item.IsCatalog);
        }

        foreach (var collection in state.Collections)
        {
            if (collection.PendingMemberOrder is not null)
            {
                count += collection.PendingMemberOrder.Count(item => item.IsCatalog);
            }
        }

        return count;
    }

    /// <summary>
    /// Settles waiting pins, collection members, and hidden URLs inside <see cref="CatalogState"/> during a bank merge.
    /// </summary>
    public static CatalogState SettlePendingCatalogState(CatalogState state) =>
        SettlePendingReferences(state, []).State;

    /// <summary>
    /// Counts distinct catalog channel identities still waiting for a bank install or refresh (rule 23).
    /// </summary>
    public static int CountWaitingReferences(CatalogState state, IReadOnlyList<TvScheduleBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(bindings);

        var listedIdentities = new HashSet<string>(StringComparer.Ordinal);
        var ownKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var channel in state.Channels)
        {
            if (channel.SourceOrigin is SourceOrigin.Catalog or SourceOrigin.LocalCatalog)
            {
                listedIdentities.Add(LibraryBackupAddress.ChannelIdentity(channel.Url));
            }
            else
            {
                ownKeys.Add(LibraryBackupAddress.ComparisonKey(channel.Url));
            }
        }

        var waiting = new HashSet<string>(StringComparer.Ordinal);

        void ConsiderCatalogUrl(string? url, bool hiddenOnly)
        {
            if (!LibraryBackupAddress.IsLoadable(url, allowBroadcastFmsx: false))
            {
                return;
            }

            var identity = LibraryBackupAddress.ChannelIdentity(url!);
            if (listedIdentities.Contains(identity))
            {
                return;
            }

            if (!hiddenOnly && ownKeys.Contains(LibraryBackupAddress.ComparisonKey(url!)))
            {
                return;
            }

            waiting.Add(identity);
        }

        if (state.PinnedOrder is not null)
        {
            foreach (var pin in state.PinnedOrder)
            {
                if (pin.IsCatalog)
                {
                    ConsiderCatalogUrl(pin.CatalogUrl, hiddenOnly: false);
                }
            }
        }

        foreach (var collection in state.Collections)
        {
            if (collection.PendingMemberOrder is null)
            {
                continue;
            }

            foreach (var member in collection.PendingMemberOrder)
            {
                if (member.IsCatalog)
                {
                    ConsiderCatalogUrl(member.CatalogUrl, hiddenOnly: false);
                }
            }
        }

        foreach (var hiddenUrl in state.HiddenCatalogUrls)
        {
            ConsiderCatalogUrl(hiddenUrl, hiddenOnly: true);
        }

        foreach (var binding in bindings)
        {
            ConsiderCatalogUrl(binding.Url, hiddenOnly: false);
        }

        return waiting.Count;
    }

    /// <summary>
    /// Rule 23: explicitly drops all waiting catalog references across pins, collections, hidden list, and schedule bindings.
    /// </summary>
    public static (CatalogState State, IReadOnlyList<TvScheduleBinding> Bindings) DropWaitingReferences(
        CatalogState state,
        IReadOnlyList<TvScheduleBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(bindings);

        var bankIdentities = new HashSet<string>(
            state.Channels
                .Where(channel => channel.SourceOrigin is SourceOrigin.Catalog or SourceOrigin.LocalCatalog)
                .Select(channel => LibraryBackupAddress.ChannelIdentity(channel.Url)),
            StringComparer.Ordinal);
        var ownKeys = new HashSet<string>(
            state.Channels
                .Where(channel => channel.SourceOrigin is SourceOrigin.Manual or SourceOrigin.Imported)
                .Select(channel => LibraryBackupAddress.ComparisonKey(channel.Url)),
            StringComparer.Ordinal);

        List<LibraryBackupReference>? nextPinOrder = state.PinnedOrder?
            .Where(item => !item.IsCatalog || bankIdentities.Contains(LibraryBackupAddress.ChannelIdentity(item.CatalogUrl!)))
            .ToList();
        if (nextPinOrder is { Count: 0 })
        {
            nextPinOrder = null;
        }

        var nextCollections = state.Collections
            .Select(collection => collection.PendingMemberOrder is null
                ? collection
                : collection with { PendingMemberOrder = null })
            .ToList();

        var nextHidden = state.HiddenCatalogUrls
            .Where(url => bankIdentities.Contains(LibraryBackupAddress.ChannelIdentity(url)))
            .ToList();

        var nextBindings = bindings
            .Where(binding =>
                ownKeys.Contains(LibraryBackupAddress.ComparisonKey(binding.Url)) ||
                bankIdentities.Contains(LibraryBackupAddress.ChannelIdentity(binding.Url)))
            .ToList();

        var nextState = state with
        {
            PinnedOrder = nextPinOrder,
            Collections = nextCollections,
            HiddenCatalogUrls = nextHidden
        };
        return (nextState, nextBindings);
    }

    private static int CountWaitingInDocument(LibraryBackupDocument document, CatalogState currentState)
    {
        var listed = new HashSet<string>(
            currentState.Channels
                .Where(channel => channel.SourceOrigin is SourceOrigin.Catalog or SourceOrigin.LocalCatalog)
                .Select(channel => LibraryBackupAddress.ChannelIdentity(channel.Url)),
            StringComparer.Ordinal);
        foreach (var channel in document.Channels)
        {
            if (channel.Origin == SourceOrigin.LocalCatalog)
            {
                listed.Add(LibraryBackupAddress.ChannelIdentity(channel.Url));
            }
        }

        var waiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in LibraryBackupAddress.EnumerateAllReferences(document))
        {
            if (reference.IsCatalog && reference.CatalogUrl is not null)
            {
                var identity = LibraryBackupAddress.ChannelIdentity(reference.CatalogUrl);
                if (!listed.Contains(identity))
                {
                    waiting.Add(identity);
                }
            }
        }

        return waiting.Count;
    }

    private static StreamChannel MaterializeChannel(LibraryBackupChannel source, Guid id, DateTimeOffset now)
    {
        var addedAt = source.AddedAt is not null &&
            DateTimeOffset.TryParse(source.AddedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedAddedAt)
            ? parsedAddedAt
            : now;

        DateTimeOffset? resourceExpiresAt = source.Resource?.ExpiresAt is { } expires &&
            DateTimeOffset.TryParse(expires, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedExpires)
            ? parsedExpires
            : null;

        FastMediaSorterBroadcastInfo? broadcast = source.Broadcast is { } b
            ? new FastMediaSorterBroadcastInfo
            {
                Mode = b.Mode,
                SourceId = b.SourceId,
                TargetLatencyMs = b.TargetLatencyMs
            }
            : null;

        StreamHttpHeaders? headers = broadcast is null && source.Resource is null
            ? StreamHttpHeaders.Create(source.HttpUserAgent, source.HttpReferrer)
            : null;

        var mediaKind = source.MediaKind ?? StreamMediaKindClassifier.Classify(source.Url);

        return new StreamChannel
        {
            Id = id,
            Url = source.Url,
            Title = source.Title,
            MediaKind = mediaKind,
            SourceOrigin = source.Origin,
            AddedAt = addedAt,
            Category = source.Category,
            Topic = source.Topic,
            Language = source.Language,
            Country = source.Country,
            Homepage = source.Homepage,
            TvgId = source.TvgId,
            HttpHeaders = headers,
            Protocol = source.Protocol,
            Format = source.Format,
            Bitrate = source.Bitrate,
            IsLive = source.IsLive,
            Access = source.Access ?? ChannelAccess.Open,
            FastMediaSorterBroadcast = broadcast,
            ResourceKey = source.Resource?.Path,
            AlternateUrls = source.Resource?.AlternateUrls,
            ResourceExpiresAt = resourceExpiresAt,
            IsPlaylistResource = source.Resource?.Playlist ?? false,
            ResourceAccessNote = source.Resource?.AccessNote
        };
    }

    private static CatalogState ApplyPreferences(
        CatalogState state,
        LibraryBackupPreferences? preferences,
        bool takeAll,
        ref int kept)
    {
        if (preferences is null)
        {
            return state;
        }

        var result = state;
        foreach (var group in StandardSettings.Groups)
        {
            if (!preferences.Groups.TryGetValue(group, out var fileGroup) ||
                !PreferenceRules.TryGetValue(group, out var rules))
            {
                continue;
            }

            foreach (var declaration in StandardSettings.Declarations.Where(item => item.Group == group))
            {
                if (!fileGroup.TryGetValue(declaration.Key, out var fileValue) ||
                    !rules.TryGetValue(declaration.Key, out var rule))
                {
                    continue;
                }

                var localValue = declaration.Read(result);
                if (takeAll || Equals(localValue, rule.DefaultValue))
                {
                    result = SetPreferenceValue(result, declaration.Group, declaration.Key, fileValue);
                }
                else if (!Equals(localValue, fileValue))
                {
                    kept++;
                }
            }
        }

        return result;
    }

    private static CatalogState SetPreferenceValue(CatalogState state, string group, string key, object value) =>
        (group, key, value) switch
        {
            (StandardSettings.Appearance, "theme", string text) when Enum.TryParse<AppTheme>(text, false, out var v) => state with { Theme = v },
            (StandardSettings.Appearance, "tileSize", string text) when Enum.TryParse<StreamTileSize>(text, false, out var v) => state with { TileSize = v },
            (StandardSettings.Appearance, "viewMode", string text) when Enum.TryParse<CatalogViewMode>(text, false, out var v) => state with { ViewMode = v },
            (StandardSettings.Appearance, "animatedBackdrop", bool v) => state with { AnimatedBackdrop = v },
            (StandardSettings.Appearance, "hideAdultContent", bool v) => state with { HideAdultContent = v },
            (StandardSettings.Appearance, "mainWindowTopmost", bool v) => state with { MainWindowTopmost = v },
            (StandardSettings.Appearance, "playerWindowTopmost", bool v) => state with { PlayerWindowTopmost = v },
            (StandardSettings.Appearance, "keepPlayerControlsVisible", bool v) => state with { KeepPlayerControlsVisible = v },
            (StandardSettings.Playback, "videoVolume", int v) => state with { VideoVolume = v },
            (StandardSettings.Playback, "videoMuted", bool v) => state with { VideoMuted = v },
            (StandardSettings.Playback, "audioVolume", int v) => state with { AudioVolume = v },
            (StandardSettings.Playback, "audioChannelMode", string text) when Enum.TryParse<AudioChannelMode>(text, false, out var v) => state with { AudioChannelMode = v },
            (StandardSettings.Playback, "keepAwakeDuringPlayback", bool v) => state with { KeepAwakeDuringPlayback = v },
            (StandardSettings.Playback, "systemMediaControls", bool v) => state with { SystemMediaControls = v },
            (StandardSettings.Playback, "videoBackend", string text) when Enum.TryParse<MediaBackend>(text, false, out var v) => state with { VideoBackend = v },
            (StandardSettings.Playback, "updateStreamPreviews", bool v) => state with { UpdateStreamPreviews = v },
            (StandardSettings.Interface, "language", string text) when Enum.TryParse<AppLanguage>(text, false, out var v) => state with { Language = v },
            _ => state
        };
}
