using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> 0.1 sections 2 and 3:
/// builds a portable, allowlist-only <c>sza-stream-library</c> 1.0 document from local state and writes it atomically.
/// </summary>
public static class LibraryBackupWriter
{
    public static LibraryBackupExportPlan PrepareExport(
        CatalogState state,
        IReadOnlyList<TvScheduleBinding> bindings,
        bool includePreferences,
        string? producerVersion,
        DateTimeOffset createdAt,
        IReadOnlyCollection<string>? publishedBankUrls = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(bindings);

        var publishedIdentities = new HashSet<string>(StringComparer.Ordinal);
        var publishedByIdentity = new Dictionary<string, StreamChannel>(StringComparer.Ordinal);
        var channelsById = new Dictionary<Guid, StreamChannel>();

        foreach (var channel in state.Channels)
        {
            channelsById[channel.Id] = channel;
            if (channel.SourceOrigin == SourceOrigin.Catalog)
            {
                var identity = LibraryBackupAddress.ChannelIdentity(channel.Url);
                publishedIdentities.Add(identity);
                publishedByIdentity.TryAdd(identity, channel);
            }
        }

        if (publishedBankUrls is not null)
        {
            foreach (var url in publishedBankUrls)
            {
                if (!string.IsNullOrWhiteSpace(url))
                {
                    publishedIdentities.Add(LibraryBackupAddress.ChannelIdentity(url));
                }
            }
        }

        var excludedLocalPaths = 0;
        var excludedUnsupportedSchemes = 0;
        var carriedChannels = new List<LibraryBackupChannel>();
        var carriedIds = new HashSet<Guid>();
        var carriedByKey = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var carriedLocalCatalogByIdentity = new Dictionary<string, Guid>(StringComparer.Ordinal);

        // Rule 4: carried channels in the person's own order; published bank rows are never carried.
        var candidateChannels = state.Channels
            .Select((channel, index) => (Channel: channel, Index: index))
            .OrderBy(item => item.Channel.SortIndex)
            .ThenBy(item => item.Index)
            .Select(item => item.Channel);

        foreach (var channel in candidateChannels)
        {
            if (channel.SourceOrigin == SourceOrigin.Catalog)
            {
                continue;
            }

            if (channel.SourceOrigin == SourceOrigin.LocalCatalog &&
                publishedIdentities.Contains(LibraryBackupAddress.ChannelIdentity(channel.Url)))
            {
                continue;
            }

            var hasBroadcast = channel.FastMediaSorterBroadcast is not null;
            if (!LibraryBackupAddress.IsLoadable(channel.Url, hasBroadcast))
            {
                if (LibraryBackupAddress.IsLocalFileOrShare(channel.Url))
                {
                    excludedLocalPaths++;
                }
                else
                {
                    excludedUnsupportedSchemes++;
                }

                continue;
            }

            var backupChannel = ToBackupChannel(channel);
            carriedChannels.Add(backupChannel);
            carriedIds.Add(channel.Id);
            carriedByKey.TryAdd(LibraryBackupAddress.ComparisonKey(channel.Url), channel.Id);
            if (channel.SourceOrigin == SourceOrigin.LocalCatalog)
            {
                carriedLocalCatalogByIdentity.TryAdd(LibraryBackupAddress.ChannelIdentity(channel.Url), channel.Id);
            }
        }

        LibraryBackupReference? ResolveChannelId(Guid id)
        {
            if (carriedIds.Contains(id))
            {
                return LibraryBackupReference.ForChannel(id);
            }

            if (channelsById.TryGetValue(id, out var channel))
            {
                if (publishedByIdentity.TryGetValue(LibraryBackupAddress.ChannelIdentity(channel.Url), out var bankRow))
                {
                    return LibraryBackupReference.ForCatalog(bankRow.Url);
                }

                if (LibraryBackupAddress.IsLoadable(channel.Url, allowBroadcastFmsx: false))
                {
                    return LibraryBackupReference.ForCatalog(channel.Url);
                }
            }

            return null;
        }

        LibraryBackupReference? ResolveReference(LibraryBackupReference reference, bool hiddenOnly)
        {
            if (reference.IsChannel)
            {
                var resolved = ResolveChannelId(reference.ChannelId!.Value);
                if (resolved is null)
                {
                    return null;
                }

                if (hiddenOnly && resolved.IsChannel &&
                    channelsById.TryGetValue(resolved.ChannelId!.Value, out var ch) &&
                    ch.SourceOrigin != SourceOrigin.LocalCatalog)
                {
                    return null;
                }

                return resolved;
            }

            if (reference.IsCatalog && LibraryBackupAddress.IsLoadable(reference.CatalogUrl, allowBroadcastFmsx: false))
            {
                var identity = LibraryBackupAddress.ChannelIdentity(reference.CatalogUrl!);
                if (publishedByIdentity.TryGetValue(identity, out var bankRow))
                {
                    return LibraryBackupReference.ForCatalog(bankRow.Url);
                }

                if (carriedLocalCatalogByIdentity.TryGetValue(identity, out var localCatalogId))
                {
                    return LibraryBackupReference.ForChannel(localCatalogId);
                }

                if (!hiddenOnly && carriedByKey.TryGetValue(LibraryBackupAddress.ComparisonKey(reference.CatalogUrl!), out var ownId))
                {
                    return LibraryBackupReference.ForChannel(ownId);
                }

                return LibraryBackupReference.ForCatalog(reference.CatalogUrl!);
            }

            return null;
        }

        // Pins: honour PinnedOrder (including waiting catalog pins), then append any remaining pinned channels.
        var pins = new List<LibraryBackupReference>();
        var seenPins = new HashSet<string>(StringComparer.Ordinal);
        if (state.PinnedOrder is not null)
        {
            foreach (var entry in state.PinnedOrder)
            {
                if (entry.IsChannel)
                {
                    if (!channelsById.TryGetValue(entry.ChannelId!.Value, out var channel) || !channel.Pinned)
                    {
                        continue;
                    }
                }

                var resolved = ResolveReference(entry, hiddenOnly: false);
                if (resolved is not null && seenPins.Add(LibraryBackupAddress.ReferenceKey(resolved)))
                {
                    pins.Add(resolved);
                }
            }
        }

        foreach (var channel in state.Channels
                     .Select((channel, index) => (Channel: channel, Index: index))
                     .Where(item => item.Channel.Pinned)
                     .OrderBy(item => item.Channel.SortIndex)
                     .ThenBy(item => item.Index)
                     .Select(item => item.Channel))
        {
            var resolved = ResolveChannelId(channel.Id);
            if (resolved is not null && seenPins.Add(LibraryBackupAddress.ReferenceKey(resolved)))
            {
                pins.Add(resolved);
            }
        }

        // Collections: preserve member order including waiting catalog members.
        var collections = new List<LibraryBackupCollection>();
        var totalCollectionMembers = 0;
        foreach (var collection in state.Collections)
        {
            var normalizedName = LibraryBackupAddress.NormalizeCollectionName(collection.Name);
            if (normalizedName is null)
            {
                continue;
            }

            var members = new List<LibraryBackupReference>();
            var seenMembers = new HashSet<string>(StringComparer.Ordinal);
            var liveIds = new HashSet<Guid>(collection.ChannelIds);

            if (collection.PendingMemberOrder is { Count: > 0 })
            {
                foreach (var slot in collection.PendingMemberOrder)
                {
                    if (slot.IsChannel && !liveIds.Contains(slot.ChannelId!.Value))
                    {
                        continue;
                    }

                    var resolved = ResolveReference(slot, hiddenOnly: false);
                    if (resolved is not null && seenMembers.Add(LibraryBackupAddress.ReferenceKey(resolved)))
                    {
                        members.Add(resolved);
                    }
                }
            }

            foreach (var channelId in collection.ChannelIds)
            {
                var resolved = ResolveChannelId(channelId);
                if (resolved is not null && seenMembers.Add(LibraryBackupAddress.ReferenceKey(resolved)))
                {
                    members.Add(resolved);
                }
            }

            totalCollectionMembers += members.Count;
            collections.Add(new LibraryBackupCollection(collection.Id, normalizedName, members));
        }

        // Hidden: published bank channels (or waiting catalog refs) as catalog ref; carried localCatalog as channel ref.
        var hidden = new List<LibraryBackupReference>();
        var seenHidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hiddenUrl in state.HiddenCatalogUrls)
        {
            var resolved = ResolveReference(LibraryBackupReference.ForCatalog(hiddenUrl), hiddenOnly: true);
            if (resolved is not null && seenHidden.Add(LibraryBackupAddress.ReferenceKey(resolved)))
            {
                hidden.Add(resolved);
            }
        }

        // Schedule pairings: resolve against carried channels first, then published/waiting catalog URLs.
        var pairings = new List<LibraryBackupSchedulePairing>();
        var seenPairings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            if (!LibraryBackupAddress.IsLoadable(binding.Url, allowBroadcastFmsx: true))
            {
                continue;
            }

            var bindingKey = LibraryBackupAddress.ComparisonKey(binding.Url);
            LibraryBackupReference? resolved = null;
            if (carriedByKey.TryGetValue(bindingKey, out var carriedId))
            {
                resolved = LibraryBackupReference.ForChannel(carriedId);
            }
            else if (LibraryBackupAddress.IsLoadable(binding.Url, allowBroadcastFmsx: false))
            {
                var identity = LibraryBackupAddress.ChannelIdentity(binding.Url);
                if (publishedByIdentity.TryGetValue(identity, out var bankRow))
                {
                    resolved = LibraryBackupReference.ForCatalog(bankRow.Url);
                }
                else if (carriedLocalCatalogByIdentity.TryGetValue(identity, out var localCatalogId))
                {
                    resolved = LibraryBackupReference.ForChannel(localCatalogId);
                }
                else
                {
                    resolved = LibraryBackupReference.ForCatalog(binding.Url);
                }
            }

            if (resolved is null)
            {
                continue;
            }

            var target = binding.ScheduleChannelId;
            if (target is not null && !LibraryBackupAddress.IsValidText(target, LibraryBackupFormat.MaxTextLength))
            {
                continue;
            }

            if (seenPairings.Add(LibraryBackupAddress.ReferenceKey(resolved)))
            {
                pairings.Add(new LibraryBackupSchedulePairing(resolved, target));
            }
        }

        // Rule 10: refuse cleanly over any bound instead of truncating silently.
        if (carriedChannels.Count > LibraryBackupFormat.MaxEntriesPerSection)
        {
            return BoundExceeded("channels", excludedLocalPaths, excludedUnsupportedSchemes);
        }

        if (pins.Count > LibraryBackupFormat.MaxEntriesPerSection)
        {
            return BoundExceeded("pins", excludedLocalPaths, excludedUnsupportedSchemes);
        }

        if (collections.Count > LibraryBackupFormat.MaxCollections)
        {
            return BoundExceeded("collections", excludedLocalPaths, excludedUnsupportedSchemes);
        }

        if (collections.Any(collection => collection.Members.Count > LibraryBackupFormat.MaxEntriesPerSection) ||
            totalCollectionMembers > LibraryBackupFormat.MaxCollectionMembersTotal)
        {
            return BoundExceeded("collectionMembers", excludedLocalPaths, excludedUnsupportedSchemes);
        }

        if (hidden.Count > LibraryBackupFormat.MaxEntriesPerSection)
        {
            return BoundExceeded("hidden", excludedLocalPaths, excludedUnsupportedSchemes);
        }

        if (pairings.Count > LibraryBackupFormat.MaxEntriesPerSection)
        {
            return BoundExceeded("schedulePairings", excludedLocalPaths, excludedUnsupportedSchemes);
        }

        var preferences = includePreferences ? ExtractPreferences(state) : null;
        var validProducerVersion = LibraryBackupAddress.IsValidText(producerVersion, LibraryBackupFormat.MaxTextLength)
            ? producerVersion
            : null;

        var draft = new LibraryBackupDocument(
            LibraryBackupFormat.SupportedMajorVersion,
            LibraryBackupFormat.CurrentMinorVersion,
            LibraryBackupFormat.Producer,
            validProducerVersion,
            createdAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            PrivateAddressCount: 0,
            carriedChannels,
            pins,
            collections,
            hidden,
            pairings,
            preferences);

        var privateCount = LibraryBackupAddress.CountPrivateEntries(draft, publishedIdentities);
        var finalDocument = draft with { PrivateAddressCount = privateCount };
        var bytes = SerializeDocument(finalDocument);
        if (bytes.Length > LibraryBackupFormat.MaxFileBytes)
        {
            return BoundExceeded("file", excludedLocalPaths, excludedUnsupportedSchemes);
        }

        return new LibraryBackupExportPlan(
            Succeeded: true,
            bytes,
            finalDocument,
            privateCount,
            excludedLocalPaths,
            excludedUnsupportedSchemes);
    }

    /// <summary>
    /// <c>STREAM-LIBRARY-BACKUP</c> rule 14: writes beside destination, flushes to disk, and renames over destination.
    /// </summary>
    public static async Task WriteAtomicAsync(
        string destinationPath,
        byte[] bytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(bytes);

        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await DurableFile.ReplaceAsync(
                destinationPath,
                temporaryPath,
                (stream, token) => stream.WriteAsync(bytes, token).AsTask(),
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (Exception cleanupException) when (cleanupException is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup of temp file; surface original write failure.
            }

            throw;
        }
    }

    public static byte[] SerializeDocument(LibraryBackupDocument document)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            writer.WriteStartObject();
            writer.WriteString("format", LibraryBackupFormat.FormatName);
            writer.WriteStartObject("version");
            writer.WriteNumber("major", document.MajorVersion);
            writer.WriteNumber("minor", document.MinorVersion);
            writer.WriteEndObject();
            writer.WriteString("producer", document.Producer);
            if (document.ProducerVersion is not null)
            {
                writer.WriteString("producerVersion", document.ProducerVersion);
            }

            writer.WriteString("createdAt", document.CreatedAt);
            writer.WriteNumber("privateAddressCount", document.PrivateAddressCount);

            writer.WriteStartArray("channels");
            foreach (var channel in document.Channels)
            {
                WriteChannel(writer, channel);
            }

            writer.WriteEndArray();

            writer.WriteStartArray("pins");
            foreach (var pin in document.Pins)
            {
                WriteReferenceObject(writer, pin);
            }

            writer.WriteEndArray();

            writer.WriteStartArray("collections");
            foreach (var collection in document.Collections)
            {
                writer.WriteStartObject();
                writer.WriteString("id", collection.Id.ToString("D"));
                writer.WriteString("name", collection.Name);
                writer.WriteStartArray("members");
                foreach (var member in collection.Members)
                {
                    WriteReferenceObject(writer, member);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("hidden");
            foreach (var hidden in document.Hidden)
            {
                WriteReferenceObject(writer, hidden);
            }

            writer.WriteEndArray();

            writer.WriteStartArray("schedulePairings");
            foreach (var pairing in document.SchedulePairings)
            {
                writer.WriteStartObject();
                WriteReferenceMember(writer, pairing.Reference);
                if (pairing.ScheduleChannelId is null)
                {
                    writer.WriteNull("scheduleChannelId");
                }
                else
                {
                    writer.WriteString("scheduleChannelId", pairing.ScheduleChannelId);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            if (document.Preferences is not null)
            {
                WritePreferences(writer, document.Preferences);
            }

            writer.WriteEndObject();
        }

        // Rule 1: UTF-8 JSON without BOM.
        return buffer.ToArray();
    }

    private static void WriteChannel(Utf8JsonWriter writer, LibraryBackupChannel channel)
    {
        writer.WriteStartObject();
        writer.WriteString("id", channel.Id.ToString("D"));
        writer.WriteString("url", channel.Url);
        writer.WriteString("title", channel.Title);
        writer.WriteString("origin", channel.Origin switch
        {
            SourceOrigin.Manual => "manual",
            SourceOrigin.LocalCatalog => "localCatalog",
            _ => "imported"
        });

        if (channel.MediaKind is { } kind)
        {
            writer.WriteString("mediaKind", kind switch
            {
                MediaKind.Video => "video",
                MediaKind.Rtsp => "rtsp",
                _ => "audio"
            });
        }

        WriteOptionalString(writer, "category", channel.Category);
        WriteOptionalString(writer, "topic", channel.Topic);
        WriteOptionalString(writer, "language", channel.Language);
        WriteOptionalString(writer, "country", channel.Country);
        WriteOptionalString(writer, "homepage", channel.Homepage);
        WriteOptionalString(writer, "tvgId", channel.TvgId);
        WriteOptionalString(writer, "httpUserAgent", channel.HttpUserAgent);
        WriteOptionalString(writer, "httpReferrer", channel.HttpReferrer);
        WriteOptionalString(writer, "protocol", channel.Protocol);
        WriteOptionalString(writer, "format", channel.Format);
        WriteOptionalString(writer, "bitrate", channel.Bitrate);

        if (channel.IsLive is { } live)
        {
            writer.WriteBoolean("isLive", live);
        }

        if (channel.Access == ChannelAccess.GeoRestricted)
        {
            writer.WriteString("access", "geoRestricted");
        }

        WriteOptionalString(writer, "addedAt", channel.AddedAt);

        if (channel.Broadcast is { } broadcast)
        {
            writer.WriteStartObject("broadcast");
            writer.WriteString("mode", broadcast.Mode);
            WriteOptionalString(writer, "sourceId", broadcast.SourceId);
            if (broadcast.TargetLatencyMs is { } latency)
            {
                writer.WriteNumber("targetLatencyMs", latency);
            }

            writer.WriteEndObject();
        }

        if (channel.Resource is { } resource)
        {
            writer.WriteStartObject("resource");
            writer.WriteString("path", resource.Path);
            if (resource.AlternateUrls is { Count: > 0 })
            {
                writer.WriteStartArray("alternateUrls");
                foreach (var alt in resource.AlternateUrls)
                {
                    writer.WriteStringValue(alt);
                }

                writer.WriteEndArray();
            }

            WriteOptionalString(writer, "expiresAt", resource.ExpiresAt);
            if (resource.Playlist is { } playlist)
            {
                writer.WriteBoolean("playlist", playlist);
            }

            WriteOptionalString(writer, "accessNote", resource.AccessNote);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteReferenceObject(Utf8JsonWriter writer, LibraryBackupReference reference)
    {
        writer.WriteStartObject();
        WriteReferenceMember(writer, reference);
        writer.WriteEndObject();
    }

    private static void WriteReferenceMember(Utf8JsonWriter writer, LibraryBackupReference reference)
    {
        if (reference.IsChannel)
        {
            writer.WriteString("channel", reference.ChannelId!.Value.ToString("D"));
        }
        else
        {
            writer.WriteString("catalog", reference.CatalogUrl!);
        }
    }

    private static void WritePreferences(Utf8JsonWriter writer, LibraryBackupPreferences preferences)
    {
        writer.WriteStartObject("preferences");
        foreach (var group in StandardSettings.Groups)
        {
            if (!preferences.Groups.TryGetValue(group, out var values) || values.Count == 0)
            {
                continue;
            }

            writer.WriteStartObject(group);
            foreach (var declaration in StandardSettings.Declarations.Where(item => item.Group == group))
            {
                if (!values.TryGetValue(declaration.Key, out var value))
                {
                    continue;
                }

                switch (value)
                {
                    case bool flag:
                        writer.WriteBoolean(declaration.Key, flag);
                        break;
                    case int number:
                        writer.WriteNumber(declaration.Key, number);
                        break;
                    case string text:
                        writer.WriteString(declaration.Key, text);
                        break;
                }
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteOptionalString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    private static LibraryBackupChannel ToBackupChannel(StreamChannel channel)
    {
        LibraryBackupBroadcast? broadcast = null;
        if (channel.FastMediaSorterBroadcast is { } info &&
            LibraryBackupAddress.IsValidText(info.Mode, LibraryBackupFormat.MaxTextLength))
        {
            broadcast = new LibraryBackupBroadcast(
                info.Mode,
                LibraryBackupAddress.IsValidText(info.SourceId, LibraryBackupFormat.MaxTextLength) ? info.SourceId : null,
                info.TargetLatencyMs);
        }

        LibraryBackupResource? resource = null;
        if (LibraryBackupAddress.IsValidText(channel.ResourceKey, LibraryBackupFormat.MaxAddressLength))
        {
            var alternates = channel.AlternateUrls?
                .Where(url => LibraryBackupAddress.IsLoadable(url, allowBroadcastFmsx: false))
                .Take(LibraryBackupFormat.MaxAlternateUrls)
                .ToList();
            resource = new LibraryBackupResource(
                channel.ResourceKey!,
                alternates is { Count: > 0 } ? alternates : null,
                channel.ResourceExpiresAt?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                channel.IsPlaylistResource,
                TrimOptional(channel.ResourceAccessNote, LibraryBackupFormat.MaxTextLength));
        }

        string? userAgent = null;
        string? referrer = null;
        if (broadcast is null && resource is null && channel.HttpHeaders is { } headers)
        {
            if (LibraryBackupAddress.IsValidHeader(headers.UserAgent, LibraryBackupFormat.MaxTextLength))
            {
                userAgent = headers.UserAgent;
            }

            if (LibraryBackupAddress.IsValidHeader(headers.Referrer, LibraryBackupFormat.MaxReferrerLength))
            {
                referrer = headers.Referrer;
            }
        }

        var title = string.IsNullOrWhiteSpace(channel.Title)
            ? LibraryBackupAddress.HostFallback(channel.Url)
            : channel.Title.Length <= LibraryBackupFormat.MaxTextLength
                ? channel.Title
                : channel.Title[..LibraryBackupFormat.MaxTextLength];

        return new LibraryBackupChannel
        {
            Id = channel.Id,
            Url = channel.Url,
            Title = title,
            Origin = channel.SourceOrigin,
            MediaKind = channel.MediaKind,
            Category = TrimOptional(channel.Category, LibraryBackupFormat.MaxTextLength),
            Topic = TrimOptional(channel.Topic, LibraryBackupFormat.MaxTextLength),
            Language = TrimOptional(channel.Language, LibraryBackupFormat.MaxTextLength),
            Country = TrimOptional(channel.Country, LibraryBackupFormat.MaxTextLength),
            Homepage = TrimOptional(channel.Homepage, LibraryBackupFormat.MaxTextLength),
            TvgId = TrimOptional(channel.TvgId, LibraryBackupFormat.MaxTextLength),
            HttpUserAgent = userAgent,
            HttpReferrer = referrer,
            Protocol = TrimOptional(channel.Protocol, LibraryBackupFormat.MaxTextLength),
            Format = TrimOptional(channel.Format, LibraryBackupFormat.MaxTextLength),
            Bitrate = TrimOptional(channel.Bitrate, LibraryBackupFormat.MaxTextLength),
            IsLive = channel.IsLive,
            Access = channel.Access == ChannelAccess.GeoRestricted ? ChannelAccess.GeoRestricted : null,
            AddedAt = channel.AddedAt == default
                ? null
                : channel.AddedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            Broadcast = broadcast,
            Resource = resource
        };
    }

    private static string? TrimOptional(string? value, int maxLength) =>
        LibraryBackupAddress.IsValidText(value, maxLength) ? value : null;

    internal static LibraryBackupPreferences ExtractPreferences(CatalogState state)
    {
        var groups = new Dictionary<string, IReadOnlyDictionary<string, object>>(StringComparer.Ordinal);
        foreach (var group in StandardSettings.Groups)
        {
            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var declaration in StandardSettings.Declarations.Where(item => item.Group == group))
            {
                var value = declaration.Read(state);
                if (value is not null)
                {
                    values[declaration.Key] = value;
                }
            }

            if (values.Count > 0)
            {
                groups[group] = values;
            }
        }

        return new LibraryBackupPreferences(groups);
    }

    private static LibraryBackupExportPlan BoundExceeded(string bound, int localPaths, int unsupportedSchemes) =>
        new(false, null, null, 0, localPaths, unsupportedSchemes, bound);
}
