namespace StreamsPlayer.Core;

public static partial class LibraryBackupRestorer
{
    // Rule 22 for a catalog address of the file, over the bank rows still on offer.
    private static LibraryBackupReference? ResolveCatalog(WorkingLibrary library, string address, bool hiddenOnly) =>
        library.ResolveOfferedBank(address) ?? (hiddenOnly ? null : library.ResolveOwn(address));

    /// <summary>
    /// <c>STREAM-LIBRARY-BACKUP</c> rule 18: a repeated reference of the file counts once. The contract's reference reader
    /// tells a catalog reference by its channel identity, so two spellings are one reference here too - unless this device
    /// holds a row of its own for each, which rules 5 and 22 make two channels. The first one wins; the order stays.
    /// </summary>
    private static LibraryBackupDocument WithoutRepeats(LibraryBackupDocument document, CatalogState state)
    {
        var rows = new LibraryBackupRowIndex(state.Channels.Where(channel =>
            channel.SourceOrigin is SourceOrigin.Catalog or SourceOrigin.LocalCatalog));

        string Name(LibraryBackupReference reference) =>
            reference.IsChannel ? LibraryBackupAddress.ReferenceKey(reference)
            : rows.Find(reference.CatalogUrl!) is { } row ? "row " + LibraryBackupAddress.ComparisonKey(row.Url)
            : "waiting " + LibraryBackupAddress.ChannelIdentity(reference.CatalogUrl!);

        List<LibraryBackupReference> Once(IReadOnlyList<LibraryBackupReference> references) =>
            references.DistinctBy(Name, StringComparer.Ordinal).ToList();

        return document with
        {
            Pins = Once(document.Pins),
            Collections = document.Collections
                .Select(collection => collection with { Members = Once(collection.Members) })
                .ToList(),
            Hidden = Once(document.Hidden),
            SchedulePairings = document.SchedulePairings
                .DistinctBy(pairing => Name(pairing.Reference), StringComparer.Ordinal)
                .ToList()
        };
    }

    /// <summary>An ordered list of references with no repeat; the key of each is computed once.</summary>
    private sealed class ReferenceList(Func<LibraryBackupReference, string> keyOf)
    {
        private readonly List<(LibraryBackupReference Reference, string Key)> _entries = [];
        private readonly HashSet<string> _keys = new(StringComparer.Ordinal);

        public IEnumerable<LibraryBackupReference> Items => _entries.Select(entry => entry.Reference);

        public void Append(LibraryBackupReference reference)
        {
            var key = keyOf(reference);
            if (_keys.Add(key))
            {
                _entries.Add((reference, key));
            }
        }

        public void Rewrite(string oldKey, LibraryBackupReference target)
        {
            if (!_keys.Remove(oldKey))
            {
                return;
            }

            var key = keyOf(target);
            for (var i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].Key, oldKey, StringComparison.Ordinal))
                {
                    _entries[i] = (target, key);
                }
            }

            _keys.Add(key);
        }

        /// <summary>Replaces each reference the map answers for; true when it answered for any.</summary>
        public bool Remap(Func<LibraryBackupReference, LibraryBackupReference?> map)
        {
            var changed = false;
            for (var i = 0; i < _entries.Count; i++)
            {
                if (map(_entries[i].Reference) is { } target)
                {
                    _keys.Remove(_entries[i].Key);
                    _entries[i] = (target, keyOf(target));
                    _keys.Add(_entries[i].Key);
                    changed = true;
                }
            }

            return changed;
        }
    }

    private sealed record WorkingCollection(Guid Id, string Name, ReferenceList Members);

    /// <summary>
    /// The library while a restore or a settle works on it. Every lookup goes through an index built once and kept in
    /// step, because a bank holds tens of thousands of rows and a file up to 50 000 entries per section.
    /// </summary>
    private sealed class WorkingLibrary
    {
        private readonly List<StreamChannel> _bankRows;
        private readonly LibraryBackupRowIndex _published;
        private readonly Dictionary<string, StreamChannel> _publishedByUrl = new(StringComparer.Ordinal);
        private readonly HashSet<Guid> _publishedIds = [];
        private readonly HashSet<Guid> _takenOver = [];

        // Rows of an imported bank file, carried or staying; the person's own carried rows.
        private readonly LibraryBackupRowIndex _imports = new();
        private readonly LibraryBackupRowIndex _own = new();
        private readonly Dictionary<string, StreamChannel> _ownByMatchKey = new(StringComparer.Ordinal);

        // _carried is the person's library; _kept is what this operation leaves exactly as it is.
        private readonly List<StreamChannel> _carried = [];
        private readonly List<StreamChannel> _kept = [];
        private readonly HashSet<Guid> _keptIds = [];
        private readonly Dictionary<Guid, StreamChannel> _rows = [];
        private readonly Dictionary<Guid, int> _ownPosition = [];

        private readonly Dictionary<string, int> _pairingByKey = new(StringComparer.Ordinal);
        private readonly List<LibraryBackupSchedulePairing> _pairings = [];

        // Rule 25: what an export would not carry, put back after the file when the mode is Replace.
        private readonly List<Guid> _retainedPins = [];
        private readonly List<ChannelCollection> _retainedCollections = [];
        private readonly List<string> _retainedHidden = [];
        private readonly List<TvScheduleBinding> _retainedBindings = [];

        private WorkingLibrary(List<StreamChannel> bankRows)
        {
            _bankRows = bankRows;
            _published = new LibraryBackupRowIndex(bankRows);
            foreach (var row in bankRows)
            {
                _publishedByUrl.TryAdd(row.Url, row);
                _publishedIds.Add(row.Id);
            }

            Pins = new ReferenceList(KeyOf);
            Hidden = new ReferenceList(KeyOf);
        }

        public ReferenceList Pins { get; }
        public ReferenceList Hidden { get; }
        public List<WorkingCollection> Collections { get; } = [];

        public static WorkingLibrary ForReplace(
            CatalogState state,
            IReadOnlyList<TvScheduleBinding> bindings,
            IReadOnlyCollection<string>? publishedBankUrls)
        {
            var library = new WorkingLibrary(state.Channels
                .Where(channel => channel.SourceOrigin == SourceOrigin.Catalog)
                .Select(row => row with { Pinned = false })
                .ToList());

            // Rule 25: only what an export made now would carry goes away. A row it would not carry stays, and so
            // does everything the export would not say about it.
            var identities = LibraryBackupWriter.PublishedIdentities(state, publishedBankUrls);
            var unnameable = new Dictionary<Guid, StreamChannel>();
            foreach (var channel in state.Channels.Where(channel => channel.SourceOrigin != SourceOrigin.Catalog))
            {
                if (LibraryBackupWriter.IsPublishedImport(channel, identities))
                {
                    library.Keep(channel);
                }
                else if (!LibraryBackupWriter.HasCarriableAddress(channel))
                {
                    library.Keep(channel);
                    unnameable[channel.Id] = channel;
                }
            }

            library._retainedPins.AddRange((state.PinnedOrder ?? [])
                .Where(entry => entry.IsChannel)
                .Select(entry => entry.ChannelId!.Value)
                .Concat(state.Channels.Select(channel => channel.Id))
                .Where(id => unnameable.TryGetValue(id, out var row) && row.Pinned)
                .Distinct());
            library._retainedCollections.AddRange(state.Collections
                .Select(collection => collection with
                {
                    ChannelIds = collection.ChannelIds.Where(unnameable.ContainsKey).ToList()
                })
                .Where(collection => collection.ChannelIds.Count > 0));
            library._retainedHidden.AddRange(state.HiddenCatalogUrls
                .Where(url => !LibraryBackupAddress.IsLoadable(url, allowBroadcastFmsx: false)));
            library._retainedBindings.AddRange(bindings
                .Where(binding => !LibraryBackupAddress.IsLoadable(binding.Url, allowBroadcastFmsx: true)));
            return library;
        }

        public static WorkingLibrary FromState(CatalogState state, IReadOnlyList<TvScheduleBinding> bindings)
        {
            var library = new WorkingLibrary(state.Channels
                .Where(channel => channel.SourceOrigin == SourceOrigin.Catalog)
                .ToList());

            var mine = state.Channels
                .Select((channel, index) => (Channel: channel, Index: index))
                .Where(item => item.Channel.SourceOrigin != SourceOrigin.Catalog)
                .ToList();

            // An imported row whose channel the published bank lists is not part of the person's library (rule 4), so
            // no merge touches it - but it is still on the device and stays, with its pin and memberships.
            bool IsListedImport(StreamChannel channel) =>
                channel.SourceOrigin == SourceOrigin.LocalCatalog &&
                library._published.FindByIdentity(LibraryBackupAddress.ChannelIdentity(channel.Url)) is not null;

            var listed = mine.Select(item => item.Channel).Where(IsListedImport).ToList();
            var listedIds = listed.Select(channel => channel.Id).ToHashSet();
            foreach (var item in mine
                         .Where(item => !listedIds.Contains(item.Channel.Id))
                         .OrderBy(item => item.Channel.SortIndex)
                         .ThenBy(item => item.Index))
            {
                library.Carry(item.Channel);
            }

            foreach (var channel in listed)
            {
                library.Keep(channel);
            }

            var allById = state.Channels.ToDictionary(channel => channel.Id);

            LibraryBackupReference? ToRef(Guid id)
            {
                if (library._rows.ContainsKey(id))
                {
                    return LibraryBackupReference.ForChannel(id);
                }

                // What is left is a published row, named by its own address and never by its twin's (rule 5).
                return allById.TryGetValue(id, out var row) ? LibraryBackupReference.ForCatalog(row.Url) : null;
            }

            LibraryBackupReference? NormalizeSlot(LibraryBackupReference slot)
            {
                if (slot.IsChannel)
                {
                    return ToRef(slot.ChannelId!.Value);
                }

                return slot.CatalogUrl is { } url
                    ? library.ResolveStoredBank(url) ?? LibraryBackupReference.ForCatalog(url)
                    : null;
            }

            if (state.PinnedOrder is not null)
            {
                foreach (var entry in state.PinnedOrder)
                {
                    if (entry.IsChannel && (!allById.TryGetValue(entry.ChannelId!.Value, out var row) || !row.Pinned))
                    {
                        continue;
                    }

                    if (NormalizeSlot(entry) is { } resolved)
                    {
                        library.Pins.Append(resolved);
                    }
                }
            }

            foreach (var channel in state.Channels.Where(channel => channel.Pinned))
            {
                if (ToRef(channel.Id) is { } resolved)
                {
                    library.Pins.Append(resolved);
                }
            }

            foreach (var source in state.Collections)
            {
                var members = library.AddCollection(source.Id, source.Name).Members;
                var liveSet = new HashSet<Guid>(source.ChannelIds);
                foreach (var slot in source.PendingMemberOrder ?? [])
                {
                    if (slot.IsChannel && !liveSet.Contains(slot.ChannelId!.Value))
                    {
                        continue;
                    }

                    if (NormalizeSlot(slot) is { } resolved)
                    {
                        members.Append(resolved);
                    }
                }

                foreach (var memberId in source.ChannelIds)
                {
                    if (ToRef(memberId) is { } resolved)
                    {
                        members.Append(resolved);
                    }
                }
            }

            foreach (var url in state.HiddenCatalogUrls)
            {
                if (NormalizeSlot(LibraryBackupReference.ForCatalog(url)) is { } resolved)
                {
                    library.Hidden.Append(resolved);
                }
            }

            foreach (var binding in bindings)
            {
                library.AddPairing(
                    library.ResolveOwn(binding.Url)
                        ?? library.ResolveStoredBank(binding.Url)
                        ?? LibraryBackupReference.ForCatalog(binding.Url),
                    binding.ScheduleChannelId);
            }

            return library;
        }

        public void Carry(StreamChannel channel)
        {
            _carried.Add(channel);
            _rows[channel.Id] = channel;
            if (channel.SourceOrigin == SourceOrigin.LocalCatalog)
            {
                _imports.Add(channel);
                return;
            }

            _ownPosition[channel.Id] = _ownPosition.Count;
            _own.Add(channel);
            foreach (var matchKey in LibraryBackupAddress.ChannelMatchKeys(channel))
            {
                _ownByMatchKey.TryAdd(matchKey, channel);
            }
        }

        private void Keep(StreamChannel channel)
        {
            _kept.Add(channel);
            _keptIds.Add(channel.Id);
            _rows[channel.Id] = channel;
            if (channel.SourceOrigin == SourceOrigin.LocalCatalog)
            {
                _imports.Add(channel);
            }
        }

        public bool Stays(Guid id) => _keptIds.Contains(id);

        public StreamChannel Row(Guid id) => _rows[id];

        public bool IsOwn(Guid id) => _ownPosition.ContainsKey(id);

        /// <summary>The first of the person's own rows that answers to any of these names (rule 24).</summary>
        public StreamChannel? FindOwn(IEnumerable<string> matchKeys)
        {
            StreamChannel? first = null;
            foreach (var matchKey in matchKeys)
            {
                if (_ownByMatchKey.TryGetValue(matchKey, out var row) &&
                    (first is null || _ownPosition[row.Id] < _ownPosition[first.Id]))
                {
                    first = row;
                }
            }

            return first;
        }

        public bool IsIdTaken(Guid id) => _rows.ContainsKey(id) || _publishedIds.Contains(id);

        public LibraryBackupReference? ResolveOwn(string address) =>
            _own.FindByKey(LibraryBackupAddress.ComparisonKey(address)) is { } row
                ? LibraryBackupReference.ForChannel(row.Id)
                : null;

        // What the library itself already says about an address: every bank row of the device counts.
        private LibraryBackupReference? ResolveStoredBank(string address) =>
            LibraryBackupRowIndex.ResolveBank(_published, _imports, address);

        // A published row is off offer once it was taken over, or while an own channel with its key stands for it.
        public LibraryBackupReference? ResolveOfferedBank(string address) =>
            LibraryBackupRowIndex.ResolveBank(
                _published,
                _imports,
                address,
                row => !_takenOver.Contains(row.Id) &&
                    _own.FindByKey(LibraryBackupAddress.ComparisonKey(row.Url)) is null);

        /// <summary>
        /// What makes two references one: the channel, or the exact address of a bank row, or - for a reference that
        /// still waits, where no row tells two spellings apart - the channel identity.
        /// </summary>
        public string KeyOf(LibraryBackupReference reference)
        {
            if (reference.IsChannel)
            {
                return LibraryBackupAddress.ReferenceKey(reference);
            }

            var key = LibraryBackupAddress.ComparisonKey(reference.CatalogUrl!);
            return _published.FindByKey(key) is not null || _imports.FindByKey(key) is not null
                ? LibraryBackupAddress.ReferenceKey(reference)
                : "waiting " + LibraryBackupAddress.IdentityOfKey(key);
        }

        public WorkingCollection AddCollection(Guid id, string name)
        {
            var collection = new WorkingCollection(id, name, new ReferenceList(KeyOf));
            Collections.Add(collection);
            return collection;
        }

        /// <summary>Adds a pairing unless the channel has one; returns the one it already has.</summary>
        public LibraryBackupSchedulePairing? AddPairing(LibraryBackupReference reference, string? scheduleChannelId)
        {
            var key = KeyOf(reference);
            if (_pairingByKey.TryGetValue(key, out var index))
            {
                return _pairings[index];
            }

            _pairingByKey[key] = _pairings.Count;
            _pairings.Add(new LibraryBackupSchedulePairing(reference, scheduleChannelId));
            return null;
        }

        /// <summary>The published row at this address becomes the person's own; returns the id it keeps.</summary>
        public Guid TakeOverBankRow(string url)
        {
            var row = _publishedByUrl[url];
            _takenOver.Add(row.Id);
            return row.Id;
        }

        /// <summary>Removes an imported row whose id the person's own channel is about to keep.</summary>
        public void RemoveRow(Guid id)
        {
            if (_rows.Remove(id, out var row))
            {
                _carried.RemoveAll(channel => channel.Id == id);
                _kept.RemoveAll(channel => channel.Id == id);
                _imports.Remove(row);
            }
        }

        public void RewriteReferences(string oldKey, LibraryBackupReference newTarget)
        {
            Pins.Rewrite(oldKey, newTarget);
            foreach (var collection in Collections)
            {
                collection.Members.Rewrite(oldKey, newTarget);
            }

            Hidden.Rewrite(oldKey, newTarget);
            if (_pairingByKey.Remove(oldKey, out var index))
            {
                _pairings[index] = _pairings[index] with { Reference = newTarget };
                _pairingByKey[KeyOf(newTarget)] = index;
            }
        }

        /// <summary>A waiting pin or member moves onto the own channel that has its address (rule 22).</summary>
        public bool SettleOntoOwnChannels()
        {
            LibraryBackupReference? Settle(LibraryBackupReference reference) =>
                reference.IsCatalog && ResolveStoredBank(reference.CatalogUrl!) is null
                    ? ResolveOwn(reference.CatalogUrl!)
                    : null;

            var changed = Pins.Remap(Settle);
            foreach (var collection in Collections)
            {
                changed |= collection.Members.Remap(Settle);
            }

            return changed;
        }

        public void AppendRetained()
        {
            foreach (var id in _retainedPins)
            {
                Pins.Append(LibraryBackupReference.ForChannel(id));
            }

            foreach (var source in _retainedCollections)
            {
                var target = Collections.FirstOrDefault(item => item.Id == source.Id)
                    ?? Collections.FirstOrDefault(item =>
                        string.Equals(item.Name, source.Name, StringComparison.OrdinalIgnoreCase))
                    ?? AddCollection(source.Id, source.Name);
                foreach (var id in source.ChannelIds)
                {
                    target.Members.Append(LibraryBackupReference.ForChannel(id));
                }
            }

            foreach (var url in _retainedHidden)
            {
                Hidden.Append(LibraryBackupReference.ForCatalog(url));
            }

            foreach (var binding in _retainedBindings)
            {
                AddPairing(LibraryBackupReference.ForCatalog(binding.Url), binding.ScheduleChannelId);
            }
        }

        public (CatalogState State, List<TvScheduleBinding> Bindings) Materialize(CatalogState baseState)
        {
            // The published row a catalog reference now means, or null while it waits.
            StreamChannel? BankRow(string url)
            {
                var key = LibraryBackupAddress.ComparisonKey(url);
                bool Survives(StreamChannel row) => !_takenOver.Contains(row.Id);
                return _published.FindByKey(key, Survives)
                    ?? _published.FindByIdentity(LibraryBackupAddress.IdentityOfKey(key), Survives);
            }

            string? UrlOf(LibraryBackupReference reference) =>
                reference.IsChannel
                    ? _rows.GetValueOrDefault(reference.ChannelId!.Value)?.Url
                    : BankRow(reference.CatalogUrl!)?.Url ?? reference.CatalogUrl;

            Guid? IdOf(LibraryBackupReference reference) =>
                reference.IsChannel ? reference.ChannelId : BankRow(reference.CatalogUrl!)?.Id;

            var pinnedIds = new HashSet<Guid>();
            var pinnedOrder = new List<LibraryBackupReference>();
            foreach (var pin in Pins.Items)
            {
                if (IdOf(pin) is not { } id)
                {
                    pinnedOrder.Add(pin);
                }
                else if (pinnedIds.Add(id))
                {
                    pinnedOrder.Add(LibraryBackupReference.ForChannel(id));
                }
            }

            var materializedChannels = new List<StreamChannel>(_bankRows.Count + _carried.Count + _kept.Count);
            materializedChannels.AddRange(_bankRows
                .Where(row => !_takenOver.Contains(row.Id))
                .Select(row => row with { Pinned = pinnedIds.Contains(row.Id) }));
            materializedChannels.AddRange(_carried
                .Select((channel, index) => channel with { SortIndex = index, Pinned = pinnedIds.Contains(channel.Id) }));
            materializedChannels.AddRange(_kept
                .Select(channel => channel with { Pinned = pinnedIds.Contains(channel.Id) }));

            var materializedCollections = new List<ChannelCollection>(Collections.Count);
            foreach (var collection in Collections)
            {
                var liveIds = new List<Guid>();
                var seenIds = new HashSet<Guid>();
                var pendingOrder = new List<LibraryBackupReference>();
                var hasWaiting = false;

                foreach (var member in collection.Members.Items)
                {
                    if (IdOf(member) is not { } id)
                    {
                        hasWaiting = true;
                        pendingOrder.Add(member);
                    }
                    else if (seenIds.Add(id))
                    {
                        liveIds.Add(id);
                        pendingOrder.Add(LibraryBackupReference.ForChannel(id));
                    }
                }

                materializedCollections.Add(new ChannelCollection
                {
                    Id = collection.Id,
                    Name = collection.Name,
                    ChannelIds = liveIds,
                    PendingMemberOrder = hasWaiting ? pendingOrder : null
                });
            }

            var hiddenUrls = Hidden.Items.Select(UrlOf).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

            var bindings = new List<TvScheduleBinding>(_pairings.Count);
            foreach (var pairing in _pairings)
            {
                if (UrlOf(pairing.Reference) is { } url && !string.IsNullOrWhiteSpace(url))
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
