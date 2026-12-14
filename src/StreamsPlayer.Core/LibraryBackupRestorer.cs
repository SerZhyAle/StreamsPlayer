using System.Globalization;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> 0.1 sections 4.2 to 4.5:
/// preview computation, Merge and Replace restore over catalog state and TV schedule bindings, and waiting-reference settling.
/// </summary>
public static class LibraryBackupRestorer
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

        var document = readResult.Document;
        var bankIdentities = BuildPublishedBankIdentities(currentState, publishedBankUrls);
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
        Func<Guid>? mintId = null)
    {
        ArgumentNullException.ThrowIfNull(currentState);
        ArgumentNullException.ThrowIfNull(currentBindings);
        ArgumentNullException.ThrowIfNull(file);

        var bankRows = currentState.Channels
            .Where(channel => channel.SourceOrigin == SourceOrigin.Catalog)
            .ToList();
        var removedChannelIds = mode == LibraryBackupRestoreMode.Replace
            ? currentState.Channels
                .Where(channel => channel.SourceOrigin != SourceOrigin.Catalog)
                .Select(channel => channel.Id)
                .ToList()
            : new List<Guid>();

        var working = mode == LibraryBackupRestoreMode.Replace
            ? WorkingLibrary.CreateEmptyForReplace(currentState, bankRows)
            : WorkingLibrary.FromState(currentState, currentBindings, bankRows);

        var hiddenBefore = new HashSet<string>(
            working.Hidden.Select(LibraryBackupAddress.ReferenceKey),
            StringComparer.Ordinal);
        var heldBefore = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pin in working.Pins)
        {
            heldBefore.Add(LibraryBackupAddress.ReferenceKey(pin));
        }

        foreach (var collection in working.Collections)
        {
            foreach (var member in collection.Members)
            {
                heldBefore.Add(LibraryBackupAddress.ReferenceKey(member));
            }
        }

        var added = 0;
        var present = 0;
        var takenOver = 0;
        var kept = 0;
        var mintedIds = new List<Guid>();
        var targets = new Dictionary<Guid, LibraryBackupReference>();

        foreach (var source in file.Channels)
        {
            var keys = LibraryBackupAddress.ChannelMatchKeys(source).ToHashSet(StringComparer.Ordinal);
            var isOwn = source.Origin != SourceOrigin.LocalCatalog;

            var sameOwn = working.CarriedChannels.FirstOrDefault(existing =>
                existing.SourceOrigin != SourceOrigin.LocalCatalog &&
                LibraryBackupAddress.ChannelMatchKeys(existing).Any(keys.Contains));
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
                var hitAddress = hit.IsCatalog
                    ? hit.CatalogUrl!
                    : working.CarriedChannels.First(channel => channel.Id == hit.ChannelId!.Value).Url;
                if (!string.Equals(
                        LibraryBackupAddress.ComparisonKey(hitAddress),
                        LibraryBackupAddress.ComparisonKey(source.Url),
                        StringComparison.Ordinal))
                {
                    hit = null;
                }
            }

            if (hit is not null && (!isOwn || hiddenBefore.Contains(LibraryBackupAddress.ReferenceKey(hit))))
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
                if (hit.IsCatalog)
                {
                    var bankRow = working.BankRows.First(row => string.Equals(row.Url, hit.CatalogUrl, StringComparison.Ordinal));
                    assignedId = bankRow.Id;
                    working.TakenOverBankIds.Add(bankRow.Id);
                }
                else
                {
                    assignedId = hit.ChannelId!.Value;
                    working.CarriedChannels.RemoveAll(channel => channel.Id == assignedId);
                }

                var hitKey = LibraryBackupAddress.ReferenceKey(hit);
                var replacementTarget = LibraryBackupReference.ForChannel(assignedId);
                working.RewriteReferences(hitKey, replacementTarget);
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

            var materialized = MaterializeChannel(source, assignedId, now);
            working.CarriedChannels.Add(materialized);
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
                existingCollection = new WorkingCollection(sourceCollection.Id, sourceCollection.Name, []);
                working.Collections.Add(existingCollection);
            }

            foreach (var member in sourceCollection.Members)
            {
                AppendUniqueReference(existingCollection.Members, MapReference(member, hiddenOnly: false));
            }
        }

        foreach (var pin in file.Pins)
        {
            AppendUniqueReference(working.Pins, MapReference(pin, hiddenOnly: false));
        }

        foreach (var hiddenRef in file.Hidden)
        {
            var mapped = MapReference(hiddenRef, hiddenOnly: true);
            var key = LibraryBackupAddress.ReferenceKey(mapped);
            if (heldBefore.Contains(key))
            {
                kept++;
                continue;
            }

            // Rule 6: an own channel is deleted, never hidden.
            if (mapped.IsChannel &&
                working.CarriedChannels.Any(channel => channel.Id == mapped.ChannelId!.Value &&
                    channel.SourceOrigin != SourceOrigin.LocalCatalog))
            {
                continue;
            }

            AppendUniqueReference(working.Hidden, mapped);
        }

        foreach (var sourcePairing in file.SchedulePairings)
        {
            var mappedRef = MapReference(sourcePairing.Reference, hiddenOnly: false);
            var key = LibraryBackupAddress.ReferenceKey(mappedRef);
            var existingPairing = working.Pairings.FirstOrDefault(item =>
                string.Equals(LibraryBackupAddress.ReferenceKey(item.Reference), key, StringComparison.Ordinal));
            if (existingPairing is null)
            {
                working.Pairings.Add(new LibraryBackupSchedulePairing(mappedRef, sourcePairing.ScheduleChannelId));
            }
            else if (!string.Equals(existingPairing.ScheduleChannelId, sourcePairing.ScheduleChannelId, StringComparison.Ordinal))
            {
                kept++;
            }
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

        var bankRows = state.Channels.Where(channel => channel.SourceOrigin == SourceOrigin.Catalog).ToList();
        var hasBankRows = state.Channels.Any(channel => channel.SourceOrigin is SourceOrigin.Catalog or SourceOrigin.LocalCatalog);
        if (!hasBankRows || !HasUnsettledReferences(state, bindings))
        {
            return new LibraryBackupSettleResult(state, bindings, SettledCount: 0, WaitingCount: CountWaitingReferences(state, bindings));
        }

        var working = WorkingLibrary.FromState(state, bindings, bankRows);
        var unsettledBefore = CountUnsettledCatalogSlots(state);
        var changed = false;

        void SettleList(List<LibraryBackupReference> list, bool hiddenOnly)
        {
            for (var i = 0; i < list.Count; i++)
            {
                var current = list[i];
                if (!current.IsCatalog)
                {
                    continue;
                }

                var hit = ResolveCatalog(working, current.CatalogUrl!, hiddenOnly);
                if (hit is not null && !ReferencesEqual(current, hit))
                {
                    list[i] = hit;
                    changed = true;
                }
            }
        }

        SettleList(working.Pins, hiddenOnly: false);
        foreach (var collection in working.Collections)
        {
            SettleList(collection.Members, hiddenOnly: false);
        }

        SettleList(working.Hidden, hiddenOnly: true);
        for (var i = 0; i < working.Pairings.Count; i++)
        {
            var current = working.Pairings[i];
            if (!current.Reference.IsCatalog)
            {
                continue;
            }

            var hit = ResolveCatalog(working, current.Reference.CatalogUrl!, hiddenOnly: false);
            if (hit is not null && !ReferencesEqual(current.Reference, hit))
            {
                working.Pairings[i] = current with { Reference = hit };
                changed = true;
            }
        }

        var (settledState, settledBindings) = working.Materialize(state);
        var unsettledAfter = CountUnsettledCatalogSlots(settledState);
        var waitingAfter = CountWaitingReferences(settledState, settledBindings);
        var settledCount = Math.Max(0, unsettledBefore - unsettledAfter);
        if (!changed && settledCount == 0)
        {
            return new LibraryBackupSettleResult(state, bindings, SettledCount: 0, WaitingCount: waitingAfter);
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

        var bankByIdentity = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var channel in state.Channels)
        {
            if (channel.SourceOrigin is SourceOrigin.Catalog or SourceOrigin.LocalCatalog)
            {
                bankByIdentity.TryAdd(LibraryBackupAddress.ChannelIdentity(channel.Url), channel.Url);
            }
        }

        foreach (var hiddenUrl in state.HiddenCatalogUrls)
        {
            if (bankByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(hiddenUrl), out var bankUrl) &&
                !string.Equals(hiddenUrl, bankUrl, StringComparison.Ordinal))
            {
                return true;
            }
        }

        foreach (var binding in bindings)
        {
            if (bankByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(binding.Url), out var bankUrl) &&
                !string.Equals(binding.Url, bankUrl, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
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

    private static HashSet<string> BuildPublishedBankIdentities(
        CatalogState state,
        IReadOnlyCollection<string>? publishedBankUrls)
    {
        var set = new HashSet<string>(
            state.Channels
                .Where(channel => channel.SourceOrigin == SourceOrigin.Catalog)
                .Select(channel => LibraryBackupAddress.ChannelIdentity(channel.Url)),
            StringComparer.Ordinal);
        if (publishedBankUrls is not null)
        {
            foreach (var url in publishedBankUrls)
            {
                if (!string.IsNullOrWhiteSpace(url))
                {
                    set.Add(LibraryBackupAddress.ChannelIdentity(url));
                }
            }
        }

        return set;
    }

    private static LibraryBackupReference? ResolveCatalog(WorkingLibrary library, string address, bool hiddenOnly)
    {
        var offeredBank = library.OfferedBankRows().ToList();
        var importedBank = library.CarriedChannels
            .Where(channel => channel.SourceOrigin == SourceOrigin.LocalCatalog)
            .ToList();

        // Pass 1: comparison key (published bank before localCatalog).
        var wantedKey = LibraryBackupAddress.ComparisonKey(address);
        var keyBank = offeredBank.FirstOrDefault(row =>
            string.Equals(LibraryBackupAddress.ComparisonKey(row.Url), wantedKey, StringComparison.Ordinal));
        if (keyBank is not null)
        {
            return LibraryBackupReference.ForCatalog(keyBank.Url);
        }

        var keyImported = importedBank.FirstOrDefault(channel =>
            string.Equals(LibraryBackupAddress.ComparisonKey(channel.Url), wantedKey, StringComparison.Ordinal));
        if (keyImported is not null)
        {
            return LibraryBackupReference.ForChannel(keyImported.Id);
        }

        // Pass 2: channel identity (http/https equivalent, published bank before localCatalog).
        var wantedIdentity = LibraryBackupAddress.ChannelIdentity(address);
        var idBank = offeredBank.FirstOrDefault(row =>
            string.Equals(LibraryBackupAddress.ChannelIdentity(row.Url), wantedIdentity, StringComparison.Ordinal));
        if (idBank is not null)
        {
            return LibraryBackupReference.ForCatalog(idBank.Url);
        }

        var idImported = importedBank.FirstOrDefault(channel =>
            string.Equals(LibraryBackupAddress.ChannelIdentity(channel.Url), wantedIdentity, StringComparison.Ordinal));
        if (idImported is not null)
        {
            return LibraryBackupReference.ForChannel(idImported.Id);
        }

        // Pass 3: own channel with same comparison key (never for hidden).
        if (!hiddenOnly)
        {
            var own = library.CarriedChannels.FirstOrDefault(channel =>
                channel.SourceOrigin != SourceOrigin.LocalCatalog &&
                string.Equals(LibraryBackupAddress.ComparisonKey(channel.Url), wantedKey, StringComparison.Ordinal));
            if (own is not null)
            {
                return LibraryBackupReference.ForChannel(own.Id);
            }
        }

        return null;
    }

    private static bool AppendUniqueReference(List<LibraryBackupReference> list, LibraryBackupReference reference)
    {
        var key = LibraryBackupAddress.ReferenceKey(reference);
        if (list.Any(item => string.Equals(LibraryBackupAddress.ReferenceKey(item), key, StringComparison.Ordinal)))
        {
            return false;
        }

        list.Add(reference);
        return true;
    }

    private static bool ReferencesEqual(LibraryBackupReference left, LibraryBackupReference right) =>
        left.ChannelId == right.ChannelId && string.Equals(left.CatalogUrl, right.CatalogUrl, StringComparison.Ordinal);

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

    private sealed record WorkingCollection(Guid Id, string Name, List<LibraryBackupReference> Members);

    private sealed class WorkingLibrary
    {
        public required List<StreamChannel> BankRows { get; init; }
        public HashSet<Guid> TakenOverBankIds { get; } = [];
        public required List<StreamChannel> CarriedChannels { get; init; }
        public required List<LibraryBackupReference> Pins { get; init; }
        public required List<WorkingCollection> Collections { get; init; }
        public required List<LibraryBackupReference> Hidden { get; init; }
        public required List<LibraryBackupSchedulePairing> Pairings { get; init; }

        public static WorkingLibrary CreateEmptyForReplace(CatalogState state, List<StreamChannel> bankRows) =>
            new()
            {
                BankRows = bankRows.Select(row => row with { Pinned = false }).ToList(),
                CarriedChannels = [],
                Pins = [],
                Collections = [],
                Hidden = [],
                Pairings = []
            };

        public static WorkingLibrary FromState(
            CatalogState state,
            IReadOnlyList<TvScheduleBinding> bindings,
            List<StreamChannel> bankRows)
        {
            var publishedByIdentity = new Dictionary<string, StreamChannel>(StringComparer.Ordinal);
            foreach (var row in bankRows)
            {
                publishedByIdentity.TryAdd(LibraryBackupAddress.ChannelIdentity(row.Url), row);
            }

            var carried = state.Channels
                .Select((channel, index) => (Channel: channel, Index: index))
                .Where(item => item.Channel.SourceOrigin != SourceOrigin.Catalog &&
                    !(item.Channel.SourceOrigin == SourceOrigin.LocalCatalog &&
                      publishedByIdentity.ContainsKey(LibraryBackupAddress.ChannelIdentity(item.Channel.Url))))
                .OrderBy(item => item.Channel.SortIndex)
                .ThenBy(item => item.Index)
                .Select(item => item.Channel)
                .ToList();
            var carriedById = carried.ToDictionary(channel => channel.Id);
            var carriedByKey = new Dictionary<string, StreamChannel>(StringComparer.Ordinal);
            var localCatalogByIdentity = new Dictionary<string, StreamChannel>(StringComparer.Ordinal);
            foreach (var ch in carried)
            {
                carriedByKey.TryAdd(LibraryBackupAddress.ComparisonKey(ch.Url), ch);
                if (ch.SourceOrigin == SourceOrigin.LocalCatalog)
                {
                    localCatalogByIdentity.TryAdd(LibraryBackupAddress.ChannelIdentity(ch.Url), ch);
                }
            }

            var allById = state.Channels.ToDictionary(channel => channel.Id);

            LibraryBackupReference? ToRef(Guid id)
            {
                if (carriedById.ContainsKey(id))
                {
                    return LibraryBackupReference.ForChannel(id);
                }

                if (allById.TryGetValue(id, out var ch))
                {
                    if (publishedByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(ch.Url), out var bankRow))
                    {
                        return LibraryBackupReference.ForCatalog(bankRow.Url);
                    }

                    return LibraryBackupReference.ForCatalog(ch.Url);
                }

                return null;
            }

            LibraryBackupReference? NormalizeSlot(LibraryBackupReference slot)
            {
                if (slot.IsChannel)
                {
                    return ToRef(slot.ChannelId!.Value);
                }

                if (slot.IsCatalog && slot.CatalogUrl is not null)
                {
                    var identity = LibraryBackupAddress.ChannelIdentity(slot.CatalogUrl);
                    if (publishedByIdentity.TryGetValue(identity, out var bankRow))
                    {
                        return LibraryBackupReference.ForCatalog(bankRow.Url);
                    }

                    if (localCatalogByIdentity.TryGetValue(identity, out var localCat))
                    {
                        return LibraryBackupReference.ForChannel(localCat.Id);
                    }

                    return LibraryBackupReference.ForCatalog(slot.CatalogUrl);
                }

                return null;
            }

            var pins = new List<LibraryBackupReference>();
            if (state.PinnedOrder is not null)
            {
                foreach (var entry in state.PinnedOrder)
                {
                    if (entry.IsChannel && (!allById.TryGetValue(entry.ChannelId!.Value, out var ch) || !ch.Pinned))
                    {
                        continue;
                    }

                    if (NormalizeSlot(entry) is { } resolved)
                    {
                        AppendUniqueReference(pins, resolved);
                    }
                }
            }

            foreach (var ch in state.Channels.Where(channel => channel.Pinned))
            {
                if (ToRef(ch.Id) is { } resolved)
                {
                    AppendUniqueReference(pins, resolved);
                }
            }

            var collections = new List<WorkingCollection>();
            foreach (var col in state.Collections)
            {
                var members = new List<LibraryBackupReference>();
                var liveSet = new HashSet<Guid>(col.ChannelIds);
                if (col.PendingMemberOrder is { Count: > 0 })
                {
                    foreach (var slot in col.PendingMemberOrder)
                    {
                        if (slot.IsChannel && !liveSet.Contains(slot.ChannelId!.Value))
                        {
                            continue;
                        }

                        if (NormalizeSlot(slot) is { } resolved)
                        {
                            AppendUniqueReference(members, resolved);
                        }
                    }
                }

                foreach (var memberId in col.ChannelIds)
                {
                    if (ToRef(memberId) is { } resolved)
                    {
                        AppendUniqueReference(members, resolved);
                    }
                }

                collections.Add(new WorkingCollection(col.Id, col.Name, members));
            }

            var hidden = new List<LibraryBackupReference>();
            foreach (var url in state.HiddenCatalogUrls)
            {
                if (NormalizeSlot(LibraryBackupReference.ForCatalog(url)) is { } resolved)
                {
                    AppendUniqueReference(hidden, resolved);
                }
            }

            var pairings = new List<LibraryBackupSchedulePairing>();
            var seenPairings = new HashSet<string>(StringComparer.Ordinal);
            foreach (var binding in bindings)
            {
                LibraryBackupReference reference;
                if (carriedByKey.TryGetValue(LibraryBackupAddress.ComparisonKey(binding.Url), out var carriedCh))
                {
                    reference = LibraryBackupReference.ForChannel(carriedCh.Id);
                }
                else if (publishedByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(binding.Url), out var bankRow))
                {
                    reference = LibraryBackupReference.ForCatalog(bankRow.Url);
                }
                else if (localCatalogByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(binding.Url), out var localCat))
                {
                    reference = LibraryBackupReference.ForChannel(localCat.Id);
                }
                else
                {
                    reference = LibraryBackupReference.ForCatalog(binding.Url);
                }

                if (seenPairings.Add(LibraryBackupAddress.ReferenceKey(reference)))
                {
                    pairings.Add(new LibraryBackupSchedulePairing(reference, binding.ScheduleChannelId));
                }
            }

            return new WorkingLibrary
            {
                BankRows = bankRows,
                CarriedChannels = carried,
                Pins = pins,
                Collections = collections,
                Hidden = hidden,
                Pairings = pairings
            };
        }

        public IEnumerable<StreamChannel> OfferedBankRows()
        {
            var ownKeys = new HashSet<string>(
                CarriedChannels
                    .Where(channel => channel.SourceOrigin != SourceOrigin.LocalCatalog)
                    .Select(channel => LibraryBackupAddress.ComparisonKey(channel.Url)),
                StringComparer.Ordinal);

            foreach (var row in BankRows)
            {
                if (!TakenOverBankIds.Contains(row.Id) &&
                    !ownKeys.Contains(LibraryBackupAddress.ComparisonKey(row.Url)))
                {
                    yield return row;
                }
            }
        }

        public bool IsIdTaken(Guid id) =>
            CarriedChannels.Any(channel => channel.Id == id) || BankRows.Any(row => row.Id == id);

        public void RewriteReferences(string oldKey, LibraryBackupReference newTarget)
        {
            RewriteList(Pins, oldKey, newTarget);
            foreach (var col in Collections)
            {
                RewriteList(col.Members, oldKey, newTarget);
            }

            RewriteList(Hidden, oldKey, newTarget);
            for (var i = 0; i < Pairings.Count; i++)
            {
                if (string.Equals(LibraryBackupAddress.ReferenceKey(Pairings[i].Reference), oldKey, StringComparison.Ordinal))
                {
                    Pairings[i] = Pairings[i] with { Reference = newTarget };
                }
            }
        }

        private static void RewriteList(List<LibraryBackupReference> list, string oldKey, LibraryBackupReference newTarget)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(LibraryBackupAddress.ReferenceKey(list[i]), oldKey, StringComparison.Ordinal))
                {
                    list[i] = newTarget;
                }
            }
        }

        public (CatalogState State, List<TvScheduleBinding> Bindings) Materialize(CatalogState baseState)
        {
            var survivingBank = BankRows
                .Where(row => !TakenOverBankIds.Contains(row.Id))
                .ToList();
            var bankByIdentity = new Dictionary<string, StreamChannel>(StringComparer.Ordinal);
            foreach (var row in survivingBank)
            {
                bankByIdentity.TryAdd(LibraryBackupAddress.ChannelIdentity(row.Url), row);
            }

            var carriedById = CarriedChannels.ToDictionary(channel => channel.Id);
            var pinnedIds = new HashSet<Guid>();
            var pinnedOrder = new List<LibraryBackupReference>();

            foreach (var pin in Pins)
            {
                if (pin.IsChannel)
                {
                    pinnedIds.Add(pin.ChannelId!.Value);
                    pinnedOrder.Add(pin);
                }
                else if (bankByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(pin.CatalogUrl!), out var bankRow))
                {
                    pinnedIds.Add(bankRow.Id);
                    pinnedOrder.Add(LibraryBackupReference.ForChannel(bankRow.Id));
                }
                else
                {
                    pinnedOrder.Add(pin);
                }
            }

            var materializedChannels = new List<StreamChannel>(survivingBank.Count + CarriedChannels.Count);
            foreach (var row in survivingBank)
            {
                materializedChannels.Add(row with { Pinned = pinnedIds.Contains(row.Id) });
            }

            for (var i = 0; i < CarriedChannels.Count; i++)
            {
                var ch = CarriedChannels[i];
                materializedChannels.Add(ch with
                {
                    SortIndex = i,
                    Pinned = pinnedIds.Contains(ch.Id)
                });
            }

            var materializedCollections = new List<ChannelCollection>(Collections.Count);
            foreach (var col in Collections)
            {
                var liveIds = new List<Guid>();
                var pendingOrder = new List<LibraryBackupReference>();
                var hasWaiting = false;

                foreach (var member in col.Members)
                {
                    if (member.IsChannel)
                    {
                        liveIds.Add(member.ChannelId!.Value);
                        pendingOrder.Add(member);
                    }
                    else if (bankByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(member.CatalogUrl!), out var bankRow))
                    {
                        liveIds.Add(bankRow.Id);
                        pendingOrder.Add(LibraryBackupReference.ForChannel(bankRow.Id));
                    }
                    else
                    {
                        hasWaiting = true;
                        pendingOrder.Add(member);
                    }
                }

                materializedCollections.Add(new ChannelCollection
                {
                    Id = col.Id,
                    Name = col.Name,
                    ChannelIds = liveIds,
                    PendingMemberOrder = hasWaiting ? pendingOrder : null
                });
            }

            var hiddenUrls = new List<string>(Hidden.Count);
            foreach (var hiddenRef in Hidden)
            {
                if (hiddenRef.IsChannel && carriedById.TryGetValue(hiddenRef.ChannelId!.Value, out var ch))
                {
                    hiddenUrls.Add(ch.Url);
                }
                else if (hiddenRef.IsCatalog)
                {
                    hiddenUrls.Add(
                        bankByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(hiddenRef.CatalogUrl!), out var bankRow)
                            ? bankRow.Url
                            : hiddenRef.CatalogUrl!);
                }
            }

            var bindings = new List<TvScheduleBinding>(Pairings.Count);
            foreach (var pairing in Pairings)
            {
                string? url;
                if (pairing.Reference.IsChannel)
                {
                    url = carriedById.TryGetValue(pairing.Reference.ChannelId!.Value, out var ch) ? ch.Url : null;
                }
                else
                {
                    url = bankByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(pairing.Reference.CatalogUrl!), out var bankRow)
                        ? bankRow.Url
                        : pairing.Reference.CatalogUrl;
                }

                if (!string.IsNullOrWhiteSpace(url))
                {
                    bindings.Add(new TvScheduleBinding(url, pairing.ScheduleChannelId));
                }
            }

            var finalState = baseState with
            {
                Channels = materializedChannels,
                Collections = materializedCollections,
                HiddenCatalogUrls = hiddenUrls,
                PinnedOrder = pinnedOrder.Count > 0 ? pinnedOrder : null
            };
            return (finalState, bindings);
        }
    }
}
