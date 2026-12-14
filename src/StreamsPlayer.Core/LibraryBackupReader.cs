using System.Text;
using System.Text.Json;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> 0.1 sections 2, 4.1, and 5:
/// validates and parses a <c>sza-stream-library</c> 1.x backup file without touching any local store or network.
/// </summary>
public static class LibraryBackupReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, PreferenceRule>> PreferenceRules =
        BuildPreferenceRules();

    public static LibraryBackupReadResult ReadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.Damaged);
        }

        if (info.Length > LibraryBackupFormat.MaxFileBytes)
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.TooLarge);
        }

        return Read(File.ReadAllBytes(path));
    }

    public static LibraryBackupReadResult Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > LibraryBackupFormat.MaxFileBytes)
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.TooLarge);
        }

        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        string text;
        try
        {
            text = StrictUtf8.GetString(bytes[offset..]);
        }
        catch (DecoderFallbackException)
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.Damaged);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = LibraryBackupFormat.MaxJsonDepth });
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.Damaged);
        }

        using (document)
        {
            return ReadDocument(document.RootElement);
        }
    }

    private static LibraryBackupReadResult ReadDocument(JsonElement root)
    {
        // Rule 1 / 19: read the discriminator before judging the rest so a file of another kind is reported as NotALibraryBackup.
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("format", out var formatElement) ||
            formatElement.ValueKind != JsonValueKind.String ||
            !string.Equals(SafeString(formatElement), LibraryBackupFormat.FormatName, StringComparison.Ordinal))
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.NotALibraryBackup);
        }

        if (HasRepeatedMember(root))
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.Damaged);
        }

        if (!TryGetObject(root, "version", out var versionElement) ||
            !TryGetInt64(versionElement, "major", out var majorLong) ||
            !TryGetInt64(versionElement, "minor", out var minorLong) ||
            majorLong < 1 || minorLong < 0)
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.Damaged);
        }

        if (majorLong > LibraryBackupFormat.SupportedMajorVersion)
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.UnsupportedVersion);
        }

        var major = (int)majorLong;
        var minor = minorLong > int.MaxValue ? int.MaxValue : (int)minorLong;

        var producer = GetStringOrNull(root, "producer");
        var createdAt = GetStringOrNull(root, "createdAt");
        if (!LibraryBackupAddress.IsValidText(producer, LibraryBackupFormat.MaxTextLength) ||
            !LibraryBackupAddress.IsValidText(createdAt, 64) ||
            !TryGetInt64(root, "privateAddressCount", out var privateAddressCountLong) ||
            privateAddressCountLong < 0)
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.Damaged);
        }

        var producerVersion = GetStringOrNull(root, "producerVersion");
        if (!LibraryBackupAddress.IsValidText(producerVersion, LibraryBackupFormat.MaxTextLength))
        {
            producerVersion = null;
        }

        if (!TryGetArray(root, "channels", out var channelsElement) ||
            !TryGetArray(root, "pins", out var pinsElement) ||
            !TryGetArray(root, "collections", out var collectionsElement) ||
            !TryGetArray(root, "hidden", out var hiddenElement) ||
            !TryGetArray(root, "schedulePairings", out var pairingsElement))
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.Damaged);
        }

        if (channelsElement.GetArrayLength() > LibraryBackupFormat.MaxEntriesPerSection ||
            pinsElement.GetArrayLength() > LibraryBackupFormat.MaxEntriesPerSection ||
            collectionsElement.GetArrayLength() > LibraryBackupFormat.MaxCollections ||
            hiddenElement.GetArrayLength() > LibraryBackupFormat.MaxEntriesPerSection ||
            pairingsElement.GetArrayLength() > LibraryBackupFormat.MaxEntriesPerSection)
        {
            return new LibraryBackupReadResult(LibraryBackupVerdict.TooLarge);
        }

        var skipped = 0;
        var channels = new List<LibraryBackupChannel>();
        // File id -> resolved channel id (null when the channel entry itself was skipped).
        var fileIdMap = new Dictionary<string, Guid?>(StringComparer.Ordinal);
        var byMatchKey = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var originById = new Dictionary<Guid, SourceOrigin>();

        foreach (var item in channelsElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                return new LibraryBackupReadResult(LibraryBackupVerdict.Damaged);
            }

            var rawId = GetStringOrNull(item, "id");
            if (rawId is null || !Guid.TryParseExact(rawId, "D", out var parsedId) || fileIdMap.ContainsKey(rawId))
            {
                return new LibraryBackupReadResult(LibraryBackupVerdict.Damaged);
            }

            var channel = ReadChannel(item, parsedId);
            if (channel is null)
            {
                fileIdMap[rawId] = null;
                skipped++;
                continue;
            }

            Guid? duplicateTarget = null;
            foreach (var matchKey in LibraryBackupAddress.ChannelMatchKeys(channel))
            {
                if (byMatchKey.TryGetValue(matchKey, out var existingId))
                {
                    duplicateTarget = existingId;
                    break;
                }
            }

            if (duplicateTarget.HasValue)
            {
                fileIdMap[rawId] = duplicateTarget.Value;
                continue;
            }

            foreach (var matchKey in LibraryBackupAddress.ChannelMatchKeys(channel))
            {
                byMatchKey[matchKey] = channel.Id;
            }

            fileIdMap[rawId] = channel.Id;
            originById[channel.Id] = channel.Origin;
            channels.Add(channel);
        }

        var (pins, lostPins) = ReadReferenceList(pinsElement, fileIdMap, originById, hiddenOnly: false);
        skipped += lostPins;

        var collections = new List<LibraryBackupCollection>();
        var seenCollectionIds = new HashSet<string>(StringComparer.Ordinal);
        var totalMembers = 0;

        foreach (var item in collectionsElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                skipped++;
                continue;
            }

            var hasMembers = TryGetArray(item, "members", out var membersElement);
            if (hasMembers)
            {
                var count = membersElement.GetArrayLength();
                totalMembers += count;
                if (count > LibraryBackupFormat.MaxEntriesPerSection || totalMembers > LibraryBackupFormat.MaxCollectionMembersTotal)
                {
                    return new LibraryBackupReadResult(LibraryBackupVerdict.TooLarge);
                }
            }

            var name = LibraryBackupAddress.NormalizeCollectionName(GetStringOrNull(item, "name"));
            var rawId = GetStringOrNull(item, "id");
            if (name is null || !hasMembers || rawId is null || !Guid.TryParseExact(rawId, "D", out var collectionId) ||
                !seenCollectionIds.Add(rawId))
            {
                skipped++;
                continue;
            }

            var (members, lostMembers) = ReadReferenceList(membersElement, fileIdMap, originById, hiddenOnly: false);
            skipped += lostMembers;
            collections.Add(new LibraryBackupCollection(collectionId, name, members));
        }

        var (hidden, lostHidden) = ReadReferenceList(hiddenElement, fileIdMap, originById, hiddenOnly: true);
        skipped += lostHidden;

        var pairings = new List<LibraryBackupSchedulePairing>();
        var seenPairingKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in pairingsElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                skipped++;
                continue;
            }

            var reference = ReadReference(item, fileIdMap);
            if (reference is null || !item.TryGetProperty("scheduleChannelId", out var targetElement))
            {
                skipped++;
                continue;
            }

            string? scheduleChannelId;
            if (targetElement.ValueKind == JsonValueKind.Null)
            {
                scheduleChannelId = null;
            }
            else if (targetElement.ValueKind == JsonValueKind.String &&
                     LibraryBackupAddress.IsValidText(SafeString(targetElement), LibraryBackupFormat.MaxTextLength))
            {
                scheduleChannelId = SafeString(targetElement);
            }
            else
            {
                skipped++;
                continue;
            }

            if (seenPairingKeys.Add(LibraryBackupAddress.ReferenceKey(reference)))
            {
                pairings.Add(new LibraryBackupSchedulePairing(reference, scheduleChannelId));
            }
        }

        LibraryBackupPreferences? preferences = null;
        if (TryGetObject(root, "preferences", out var preferencesElement))
        {
            preferences = ReadPreferences(preferencesElement);
        }

        var resultDocument = new LibraryBackupDocument(
            major,
            minor,
            producer!,
            producerVersion,
            createdAt!,
            privateAddressCountLong > int.MaxValue ? int.MaxValue : (int)privateAddressCountLong,
            channels,
            pins,
            collections,
            hidden,
            pairings,
            preferences);

        return new LibraryBackupReadResult(LibraryBackupVerdict.Accept, resultDocument, skipped);
    }

    private static LibraryBackupChannel? ReadChannel(JsonElement source, Guid id)
    {
        LibraryBackupBroadcast? broadcast = null;
        if (TryGetObject(source, "broadcast", out var broadcastElement))
        {
            var mode = GetStringOrNull(broadcastElement, "mode");
            if (LibraryBackupAddress.IsValidText(mode, LibraryBackupFormat.MaxTextLength))
            {
                var sourceId = GetStringOrNull(broadcastElement, "sourceId");
                if (!LibraryBackupAddress.IsValidText(sourceId, LibraryBackupFormat.MaxTextLength))
                {
                    sourceId = null;
                }

                long? latency = TryGetInt64(broadcastElement, "targetLatencyMs", out var latencyValue)
                    ? latencyValue
                    : null;
                broadcast = new LibraryBackupBroadcast(mode!, sourceId, latency);
            }
        }

        var url = GetStringOrNull(source, "url");
        var rawTitle = GetStringOrNull(source, "title");
        var rawOrigin = GetStringOrNull(source, "origin");
        if (rawTitle is null || rawOrigin is null || !LibraryBackupAddress.IsLoadable(url, broadcast is not null))
        {
            return null;
        }

        var title = string.IsNullOrWhiteSpace(rawTitle)
            ? LibraryBackupAddress.HostFallback(url!)
            : rawTitle.Length <= LibraryBackupFormat.MaxTextLength
                ? rawTitle
                : rawTitle[..LibraryBackupFormat.MaxTextLength];

        var origin = rawOrigin switch
        {
            "manual" => SourceOrigin.Manual,
            "imported" => SourceOrigin.Imported,
            "localCatalog" => SourceOrigin.LocalCatalog,
            _ => SourceOrigin.Imported
        };

        MediaKind? mediaKind = GetStringOrNull(source, "mediaKind") switch
        {
            "audio" => MediaKind.Audio,
            "video" => MediaKind.Video,
            "rtsp" => MediaKind.Rtsp,
            _ => null
        };

        LibraryBackupResource? resource = null;
        if (TryGetObject(source, "resource", out var resourceElement))
        {
            var path = GetStringOrNull(resourceElement, "path");
            if (LibraryBackupAddress.IsValidText(path, LibraryBackupFormat.MaxAddressLength))
            {
                List<string>? alternateUrls = null;
                if (TryGetArray(resourceElement, "alternateUrls", out var alternatesElement))
                {
                    var validAlternates = new List<string>();
                    foreach (var alt in alternatesElement.EnumerateArray())
                    {
                        if (validAlternates.Count >= LibraryBackupFormat.MaxAlternateUrls)
                        {
                            break;
                        }

                        var altText = alt.ValueKind == JsonValueKind.String ? SafeString(alt) : null;
                        if (LibraryBackupAddress.IsLoadable(altText, allowBroadcastFmsx: false))
                        {
                            validAlternates.Add(altText!);
                        }
                    }

                    if (validAlternates.Count > 0)
                    {
                        alternateUrls = validAlternates;
                    }
                }

                var expiresAt = GetStringOrNull(resourceElement, "expiresAt");
                if (!LibraryBackupAddress.IsValidText(expiresAt, 64))
                {
                    expiresAt = null;
                }

                bool? playlist = TryGetBool(resourceElement, "playlist", out var playlistFlag) ? playlistFlag : null;
                var accessNote = ReadOptionalText(resourceElement, "accessNote", LibraryBackupFormat.MaxTextLength);
                resource = new LibraryBackupResource(path!, alternateUrls, expiresAt, playlist, accessNote);
            }
        }

        string? userAgent = null;
        string? referrer = null;
        if (broadcast is null && resource is null)
        {
            var candidateAgent = GetStringOrNull(source, "httpUserAgent");
            if (LibraryBackupAddress.IsValidHeader(candidateAgent, LibraryBackupFormat.MaxTextLength))
            {
                userAgent = candidateAgent;
            }

            var candidateReferrer = GetStringOrNull(source, "httpReferrer");
            if (LibraryBackupAddress.IsValidHeader(candidateReferrer, LibraryBackupFormat.MaxReferrerLength))
            {
                referrer = candidateReferrer;
            }
        }

        bool? isLive = TryGetBool(source, "isLive", out var liveFlag) ? liveFlag : null;
        ChannelAccess? access = string.Equals(GetStringOrNull(source, "access"), "geoRestricted", StringComparison.Ordinal)
            ? ChannelAccess.GeoRestricted
            : null;

        var addedAt = GetStringOrNull(source, "addedAt");
        if (!LibraryBackupAddress.IsValidText(addedAt, 64) || !DateTimeOffset.TryParse(addedAt, out _))
        {
            addedAt = null;
        }

        return new LibraryBackupChannel
        {
            Id = id,
            Url = url!,
            Title = title,
            Origin = origin,
            MediaKind = mediaKind,
            Category = ReadOptionalText(source, "category", LibraryBackupFormat.MaxTextLength),
            Topic = ReadOptionalText(source, "topic", LibraryBackupFormat.MaxTextLength),
            Language = ReadOptionalText(source, "language", LibraryBackupFormat.MaxTextLength),
            Country = ReadOptionalText(source, "country", LibraryBackupFormat.MaxTextLength),
            Homepage = ReadOptionalText(source, "homepage", LibraryBackupFormat.MaxTextLength),
            TvgId = ReadOptionalText(source, "tvgId", LibraryBackupFormat.MaxTextLength),
            HttpUserAgent = userAgent,
            HttpReferrer = referrer,
            Protocol = ReadOptionalText(source, "protocol", LibraryBackupFormat.MaxTextLength),
            Format = ReadOptionalText(source, "format", LibraryBackupFormat.MaxTextLength),
            Bitrate = ReadOptionalText(source, "bitrate", LibraryBackupFormat.MaxTextLength),
            IsLive = isLive,
            Access = access,
            AddedAt = addedAt,
            Broadcast = broadcast,
            Resource = resource
        };
    }

    private static (List<LibraryBackupReference> List, int Lost) ReadReferenceList(
        JsonElement array,
        IReadOnlyDictionary<string, Guid?> fileIdMap,
        IReadOnlyDictionary<Guid, SourceOrigin> originById,
        bool hiddenOnly)
    {
        var result = new List<LibraryBackupReference>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lost = 0;

        foreach (var item in array.EnumerateArray())
        {
            var reference = ReadReference(item, fileIdMap);
            if (reference is null ||
                (hiddenOnly && reference.IsChannel &&
                 (!originById.TryGetValue(reference.ChannelId!.Value, out var origin) || origin != SourceOrigin.LocalCatalog)))
            {
                lost++;
                continue;
            }

            if (seen.Add(LibraryBackupAddress.ReferenceKey(reference)))
            {
                result.Add(reference);
            }
        }

        return (result, lost);
    }

    private static LibraryBackupReference? ReadReference(
        JsonElement source,
        IReadOnlyDictionary<string, Guid?> fileIdMap)
    {
        if (source.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var hasChannel = source.TryGetProperty("channel", out var channelElement);
        var hasCatalog = source.TryGetProperty("catalog", out var catalogElement);
        if (hasChannel && !hasCatalog)
        {
            var rawId = channelElement.ValueKind == JsonValueKind.String ? SafeString(channelElement) : null;
            return rawId is not null && fileIdMap.TryGetValue(rawId, out var resolved) && resolved.HasValue
                ? LibraryBackupReference.ForChannel(resolved.Value)
                : null;
        }

        if (hasCatalog && !hasChannel)
        {
            var url = catalogElement.ValueKind == JsonValueKind.String ? SafeString(catalogElement) : null;
            return LibraryBackupAddress.IsLoadable(url, allowBroadcastFmsx: false)
                ? LibraryBackupReference.ForCatalog(url!)
                : null;
        }

        return null;
    }

    private static LibraryBackupPreferences ReadPreferences(JsonElement source)
    {
        var groups = new Dictionary<string, IReadOnlyDictionary<string, object>>(StringComparer.Ordinal);
        foreach (var (groupName, keyRules) in PreferenceRules)
        {
            if (!TryGetObject(source, groupName, out var groupElement))
            {
                continue;
            }

            var kept = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (keyName, rule) in keyRules)
            {
                if (!groupElement.TryGetProperty(keyName, out var valueElement))
                {
                    continue;
                }

                if (rule.TryRead(valueElement, out var parsed) && parsed is not null)
                {
                    kept[keyName] = parsed;
                }
            }

            if (kept.Count > 0)
            {
                groups[groupName] = kept;
            }
        }

        return new LibraryBackupPreferences(groups);
    }

    private static bool HasRepeatedMember(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name) || HasRepeatedMember(property.Value))
                    {
                        return true;
                    }
                }

                return false;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (HasRepeatedMember(item))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }

    private static bool TryGetObject(JsonElement element, string name, out JsonElement value) =>
        element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;

    private static bool TryGetArray(JsonElement element, string name, out JsonElement value) =>
        element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Array;

    private static bool TryGetInt64(JsonElement element, string name, out long value)
    {
        value = 0;
        return element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out value);
    }

    private static bool TryGetBool(JsonElement element, string name, out bool value)
    {
        value = false;
        if (!element.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.True)
        {
            value = true;
            return true;
        }

        if (prop.ValueKind == JsonValueKind.False)
        {
            value = false;
            return true;
        }

        return false;
    }

    private static string? GetStringOrNull(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? SafeString(prop)
            : null;

    private static string? ReadOptionalText(JsonElement element, string name, int maxLength)
    {
        var text = GetStringOrNull(element, name);
        return LibraryBackupAddress.IsValidText(text, maxLength) ? text : null;
    }

    private static string? SafeString(JsonElement element)
    {
        try
        {
            return element.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    internal sealed record PreferenceRule(
        string Group,
        string Key,
        object? DefaultValue,
        Func<JsonElement, object?> Parser)
    {
        public bool TryRead(JsonElement element, out object? value)
        {
            value = Parser(element);
            return value is not null;
        }
    }

    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, PreferenceRule>> BuildPreferenceRules()
    {
        static PreferenceRule Tokens(string group, string key, object? defaultValue, params string[] allowed)
        {
            var set = new HashSet<string>(allowed, StringComparer.Ordinal);
            return new PreferenceRule(group, key, defaultValue, element =>
                element.ValueKind == JsonValueKind.String && SafeString(element) is { } text && set.Contains(text)
                    ? text
                    : null);
        }

        static PreferenceRule Bool(string group, string key, bool defaultValue) =>
            new(group, key, defaultValue, element => element.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            });

        static PreferenceRule Volume(string group, string key, int defaultValue) =>
            new(group, key, defaultValue, element =>
                element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var number) && number is >= 0 and <= 100
                    ? (int)number
                    : null);

        return new Dictionary<string, IReadOnlyDictionary<string, PreferenceRule>>(StringComparer.Ordinal)
        {
            [StandardSettings.Appearance] = new Dictionary<string, PreferenceRule>(StringComparer.Ordinal)
            {
                ["theme"] = Tokens(StandardSettings.Appearance, "theme", "System", "System", "Light", "Dark"),
                ["tileSize"] = Tokens(StandardSettings.Appearance, "tileSize", "Medium", "VerySmall", "Small", "Medium", "Large"),
                ["viewMode"] = Tokens(StandardSettings.Appearance, "viewMode", "List", "List", "Grid"),
                ["animatedBackdrop"] = Bool(StandardSettings.Appearance, "animatedBackdrop", true),
                ["hideAdultContent"] = Bool(StandardSettings.Appearance, "hideAdultContent", false),
                ["mainWindowTopmost"] = Bool(StandardSettings.Appearance, "mainWindowTopmost", false),
                ["playerWindowTopmost"] = Bool(StandardSettings.Appearance, "playerWindowTopmost", false),
                ["keepPlayerControlsVisible"] = Bool(StandardSettings.Appearance, "keepPlayerControlsVisible", false)
            },
            [StandardSettings.Playback] = new Dictionary<string, PreferenceRule>(StringComparer.Ordinal)
            {
                ["videoVolume"] = Volume(StandardSettings.Playback, "videoVolume", 100),
                ["videoMuted"] = Bool(StandardSettings.Playback, "videoMuted", false),
                ["audioVolume"] = Volume(StandardSettings.Playback, "audioVolume", 100),
                ["audioChannelMode"] = Tokens(StandardSettings.Playback, "audioChannelMode", "Stereo",
                    "Stereo", "Left", "Right", "ReverseStereo", "DolbySurround"),
                ["keepAwakeDuringPlayback"] = Bool(StandardSettings.Playback, "keepAwakeDuringPlayback", true),
                ["systemMediaControls"] = Bool(StandardSettings.Playback, "systemMediaControls", false),
                ["videoBackend"] = Tokens(StandardSettings.Playback, "videoBackend", "LibVlc", "LibVlc", "Flyleaf"),
                ["updateStreamPreviews"] = Bool(StandardSettings.Playback, "updateStreamPreviews", true)
            },
            [StandardSettings.Interface] = new Dictionary<string, PreferenceRule>(StringComparer.Ordinal)
            {
                ["language"] = Tokens(StandardSettings.Interface, "language", null,
                    "English", "Russian", "Ukrainian", "German", "Italian", "Spanish", "French",
                    "Portuguese", "Chinese", "Hindi", "Bengali", "Arabic", "Urdu")
            }
        };
    }
}
