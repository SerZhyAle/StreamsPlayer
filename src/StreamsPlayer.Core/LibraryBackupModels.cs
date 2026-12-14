using System.Text.Json.Serialization;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> 0.1 (wire <c>sza-stream-library</c> 1.0): wire constants and bounds.
/// </summary>
public static class LibraryBackupFormat
{
    public const string FormatName = "sza-stream-library";
    public const int SupportedMajorVersion = 1;
    public const int CurrentMinorVersion = 0;
    public const string Producer = "streams-win";
    public const string SuggestedExtension = ".sza-library.json";

    public const int MaxFileBytes = 33_554_432;
    public const int MaxJsonDepth = 8;
    public const int MaxEntriesPerSection = 50_000;
    public const int MaxCollections = 1_000;
    public const int MaxCollectionMembersTotal = 200_000;

    public const int MaxAddressLength = 8_192;
    public const int MaxTextLength = 1_024;
    public const int MaxReferrerLength = 2_048;
    public const int MaxCollectionNameLength = 40;
    public const int MaxAlternateUrls = 16;
}

/// <summary>
/// <c>STREAM-LIBRARY-BACKUP</c> rule 19 verdict vocabulary for reading and restoring a library backup.
/// </summary>
public enum LibraryBackupVerdict
{
    Accept,
    NotALibraryBackup,
    UnsupportedVersion,
    TooLarge,
    Damaged,
    Busy,
    StoreUnreadable,
    WriteFailed
}

public enum LibraryBackupRestoreMode
{
    Merge,
    Replace
}

/// <summary>
/// <c>STREAM-LIBRARY-BACKUP</c> section 2.3: a reference to either a carried channel id or a published-bank address.
/// Also stored inside <see cref="CatalogState.PinnedOrder"/> and <see cref="ChannelCollection.PendingMemberOrder"/>
/// while waiting catalog references await a bank install or refresh (rule 23).
/// </summary>
public sealed record LibraryBackupReference
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ChannelId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CatalogUrl { get; init; }

    [JsonIgnore]
    public bool IsChannel => ChannelId.HasValue;

    [JsonIgnore]
    public bool IsCatalog => CatalogUrl is not null;

    public static LibraryBackupReference ForChannel(Guid id) => new() { ChannelId = id };

    public static LibraryBackupReference ForCatalog(string url) => new() { CatalogUrl = url };
}

public sealed record LibraryBackupBroadcast(
    string Mode,
    string? SourceId = null,
    long? TargetLatencyMs = null);

public sealed record LibraryBackupResource(
    string Path,
    IReadOnlyList<string>? AlternateUrls = null,
    string? ExpiresAt = null,
    bool? Playlist = null,
    string? AccessNote = null);

public sealed record LibraryBackupChannel
{
    public required Guid Id { get; init; }
    public required string Url { get; init; }
    public required string Title { get; init; }
    public required SourceOrigin Origin { get; init; }
    public MediaKind? MediaKind { get; init; }
    public string? Category { get; init; }
    public string? Topic { get; init; }
    public string? Language { get; init; }
    public string? Country { get; init; }
    public string? Homepage { get; init; }
    public string? TvgId { get; init; }
    public string? HttpUserAgent { get; init; }
    public string? HttpReferrer { get; init; }
    public string? Protocol { get; init; }
    public string? Format { get; init; }
    public string? Bitrate { get; init; }
    public bool? IsLive { get; init; }
    public ChannelAccess? Access { get; init; }
    public string? AddedAt { get; init; }
    public LibraryBackupBroadcast? Broadcast { get; init; }
    public LibraryBackupResource? Resource { get; init; }
}

public sealed record LibraryBackupCollection(
    Guid Id,
    string Name,
    IReadOnlyList<LibraryBackupReference> Members);

public sealed record LibraryBackupSchedulePairing(
    LibraryBackupReference Reference,
    string? ScheduleChannelId);

/// <summary>
/// <c>STREAM-LIBRARY-BACKUP</c> section 2.5: up to three groups (<c>appearance</c>, <c>playback</c>, <c>interface</c>)
/// holding validated portable preference values (<c>string</c>, <c>bool</c>, or <c>int</c>).
/// </summary>
public sealed record LibraryBackupPreferences(
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, object>> Groups)
{
    public int KeyCount => Groups.Values.Sum(group => group.Count);
}

public sealed record LibraryBackupDocument(
    int MajorVersion,
    int MinorVersion,
    string Producer,
    string? ProducerVersion,
    string CreatedAt,
    int PrivateAddressCount,
    IReadOnlyList<LibraryBackupChannel> Channels,
    IReadOnlyList<LibraryBackupReference> Pins,
    IReadOnlyList<LibraryBackupCollection> Collections,
    IReadOnlyList<LibraryBackupReference> Hidden,
    IReadOnlyList<LibraryBackupSchedulePairing> SchedulePairings,
    LibraryBackupPreferences? Preferences)
{
    public bool IsNewerMinorVersion => MinorVersion > LibraryBackupFormat.CurrentMinorVersion;
    public int TotalCollectionMembers => Collections.Sum(collection => collection.Members.Count);
    public int PreferenceCount => Preferences?.KeyCount ?? 0;
}

public sealed record LibraryBackupReadResult(
    LibraryBackupVerdict Verdict,
    LibraryBackupDocument? Document = null,
    int SkippedEntries = 0)
{
    public bool Accepted => Verdict == LibraryBackupVerdict.Accept && Document is not null;
}

public sealed record LibraryBackupExportPlan(
    bool Succeeded,
    byte[]? Bytes,
    LibraryBackupDocument? Document,
    int PrivateAddressCount,
    int ExcludedLocalPathCount,
    int ExcludedUnsupportedSchemeCount,
    string? ExceededBound = null);

public sealed record LibraryBackupLibrarySummary(
    int Channels,
    int Pins,
    int Collections,
    int CollectionMembers,
    int Hidden,
    int SchedulePairings,
    int WaitingReferences)
{
    public bool IsEmpty =>
        Channels == 0 && Pins == 0 && Collections == 0 && Hidden == 0 && SchedulePairings == 0 && WaitingReferences == 0;
}

public sealed record LibraryBackupPreview(
    LibraryBackupDocument Document,
    int SkippedEntries,
    int WaitingReferences,
    int PrivateEntries,
    LibraryBackupLibrarySummary CurrentLibrary);

public sealed record LibraryBackupRestoreNumbers(
    int Added,
    int Present,
    int TakenOver,
    int Kept,
    int Skipped,
    int Waiting);

public sealed record LibraryBackupRestoreResult(
    CatalogState State,
    IReadOnlyList<TvScheduleBinding> Bindings,
    IReadOnlyList<Guid> RemovedChannelIds,
    LibraryBackupRestoreNumbers Numbers,
    IReadOnlyList<Guid> MintedIds);

public sealed record LibraryBackupSettleResult(
    CatalogState State,
    IReadOnlyList<TvScheduleBinding> Bindings,
    int SettledCount,
    int WaitingCount);
