using System.Globalization;
using System.Text.Json;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0303: one line of the target's log (<c>REMOTE-CONTROL</c> rule 11): the time, the controller's name and id, the
/// verb, its class, the outcome and the exit code, with every argument value redacted save the one rule 27 keeps whole.
/// <see cref="Verified"/> is false for a request that did not open: its <see cref="ControllerId"/> is then the frame's
/// clear routing id, unverified.
/// </summary>
public sealed record RemoteCommandLogEntry(
    DateTimeOffset At,
    string ControllerName,
    string ControllerId,
    bool Verified,
    string Verb,
    string RiskClass,
    string Outcome,
    int Exit,
    IReadOnlyList<string> Arguments);

/// <summary>STRWIN-0303: the last entries of the target's log, kept on this device only and never sent anywhere.</summary>
public sealed class RemoteCommandLog
{
    public const int MaximumEntries = 500;
    public const int MaximumUnverifiedEntries = 50;
    public const int MaximumTotalCharacters = 512 * 1024;
    public const int MaximumOptionNameLength = 64;
    public const int MaximumArgumentsPerEntry = 32;
    public const int MaximumCommandCharacters = 8192;

    /// <summary>The outcome of a box that did not open (item DR, rule 4).</summary>
    public const string SealedFailed = "sealed-failed";

    /// <summary>The outcome of a box the ring had already answered (rule 12): answered again, never run again.</summary>
    public const string Repeated = "repeated";

    private const string Redacted = "<redacted>";
    private const int MaximumFieldLength = 256;
    private const int MaximumIdLength = 128;
    private const int MaximumArgumentCharacters = MaximumCommandCharacters + MaximumOptionNameLength + 3;
    private const string CountPrefix = "count=";

    private readonly record struct StoredEntry(RemoteCommandLogEntry Entry, long Sequence, int Characters);

    private readonly List<StoredEntry> _verified = [];
    private readonly List<StoredEntry> _unverified = [];
    private long _sequence;
    private long _verifiedCharacters;

    public RemoteCommandLog(IEnumerable<RemoteCommandLogEntry>? entries = null)
    {
        foreach (var entry in entries ?? [])
        {
            if (entry is { Verb: not null, ControllerId: not null })
            {
                Record(entry);
            }
        }
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<RemoteCommandLogEntry> Entries => OrderedEntries();

    /// <summary>The newest <paramref name="count"/> entries, newest first - what the target shows beside the switch.</summary>
    public IReadOnlyList<RemoteCommandLogEntry> Latest(int count) =>
        count <= 0 ? [] : OrderedEntries().AsEnumerable().Reverse().Take(count).ToArray();

    public void Add(RemoteCommandLogEntry entry) => _ = Record(entry);

    /// <summary>
    /// Records <paramref name="entry"/> while keeping unverified <c>sealed-failed</c> frames isolated and coalesced per
    /// routing id so they cannot evict opened-request history. Returns <see langword="true"/> when a new row was added.
    /// </summary>
    public bool Record(RemoteCommandLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var sanitized = Sanitize(entry);

        if (!sanitized.Verified && string.Equals(sanitized.Outcome, SealedFailed, StringComparison.Ordinal))
        {
            var incomingCount = ParseCount(sanitized.Arguments);
            var existingIndex = _unverified.FindIndex(item =>
                string.Equals(item.Entry.ControllerId, sanitized.ControllerId, StringComparison.Ordinal));
            if (existingIndex >= 0)
            {
                var existing = _unverified[existingIndex].Entry;
                _unverified.RemoveAt(existingIndex);
                var existingCount = ParseCount(existing.Arguments);
                var totalCount = (long)existingCount + incomingCount;
                var clampedCount = totalCount > int.MaxValue ? int.MaxValue : (int)totalCount;
                var at = sanitized.At >= existing.At ? sanitized.At : existing.At;
                var merged = sanitized with
                {
                    At = at,
                    Arguments = clampedCount > 1 ? [$"{CountPrefix}{clampedCount}"] : []
                };
                _unverified.Add(new StoredEntry(merged, ++_sequence, EntryCharacters(merged)));
                return false;
            }

            var created = sanitized with
            {
                Arguments = incomingCount > 1 ? [$"{CountPrefix}{incomingCount}"] : []
            };
            _unverified.Add(new StoredEntry(created, ++_sequence, EntryCharacters(created)));
            while (_unverified.Count > MaximumUnverifiedEntries)
            {
                _unverified.RemoveAt(0);
            }

            return true;
        }

        var characters = EntryCharacters(sanitized);
        _verified.Add(new StoredEntry(sanitized, ++_sequence, characters));
        _verifiedCharacters += characters;
        while (_verified.Count > MaximumEntries || (_verified.Count > 1 && _verifiedCharacters > MaximumTotalCharacters))
        {
            _verifiedCharacters -= _verified[0].Characters;
            _verified.RemoveAt(0);
        }

        return true;
    }

    /// <summary>
    /// The arguments as the log keeps them (<c>CLI-EVENT-STREAM</c> rule 13 through <c>APP-COMMANDS</c> rule 16): the
    /// option names a request carried, each value replaced, so neither an address nor a credential is ever written.
    /// </summary>
    public static IReadOnlyList<string> RedactedArguments(IEnumerable<string> optionNames) =>
        optionNames.Take(MaximumArgumentsPerEntry)
            .Select(name => $"--{Truncate(name, MaximumOptionNameLength)}={Redacted}")
            .ToArray();

    /// <summary>
    /// The log line's arguments of one request: every value replaced, except the command text of the terminal verb, which
    /// <c>REMOTE-CONTROL</c> rule 27 keeps whole - it is the trail a person reads to know what ran on their machine.
    /// </summary>
    public static IReadOnlyList<string> LoggedArguments(string verb, JsonElement args) =>
        LoggedArguments(verb, args, keepCommandValue: true);

    public static IReadOnlyList<string> LoggedArguments(string verb, JsonElement args, bool keepCommandValue) =>
        args.ValueKind != JsonValueKind.Object
            ? []
            : args.EnumerateObject()
                .Take(MaximumArgumentsPerEntry)
                .Select(member =>
                {
                    var name = Truncate(member.Name, MaximumOptionNameLength);
                    var value = keepCommandValue && KeptWhole(verb, member.Name)
                        ? Truncate(Text(member.Value), MaximumCommandCharacters)
                        : Redacted;
                    return $"--{name}={value}";
                })
                .ToArray();

    private static bool KeptWhole(string verb, string option)
    {
#if !STORE_BUILD
        return string.Equals(verb, RemoteExec.Verb, StringComparison.OrdinalIgnoreCase)
            && string.Equals(option, RemoteExec.CommandOption, StringComparison.OrdinalIgnoreCase);
#else
        return false;
#endif
    }

    private static string Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    private static RemoteCommandLogEntry Sanitize(RemoteCommandLogEntry entry)
    {
        var args = (entry.Arguments ?? [])
            .Take(MaximumArgumentsPerEntry)
            .Select(arg => Truncate(arg ?? string.Empty, MaximumArgumentCharacters))
            .ToArray();
        return entry with
        {
            ControllerName = Truncate(entry.ControllerName ?? string.Empty, MaximumFieldLength),
            ControllerId = Truncate(entry.ControllerId, MaximumIdLength),
            Verb = Truncate(entry.Verb, MaximumFieldLength),
            RiskClass = Truncate(entry.RiskClass ?? string.Empty, MaximumFieldLength),
            Outcome = Truncate(entry.Outcome ?? string.Empty, MaximumFieldLength),
            Arguments = args
        };
    }

    private static int ParseCount(IReadOnlyList<string> arguments)
    {
        foreach (var argument in arguments)
        {
            if (argument.StartsWith(CountPrefix, StringComparison.Ordinal)
                && int.TryParse(argument.AsSpan(CountPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                && parsed > 0)
            {
                return parsed;
            }
        }

        return 1;
    }

    private static int EntryCharacters(RemoteCommandLogEntry entry)
    {
        var total = entry.ControllerName.Length
            + entry.ControllerId.Length
            + entry.Verb.Length
            + entry.RiskClass.Length
            + entry.Outcome.Length;
        foreach (var argument in entry.Arguments)
        {
            total += argument.Length;
        }

        return total;
    }

    private static string Truncate(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        var length = maxLength;
        if (length > 0 && char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return text[..length];
    }

    private List<RemoteCommandLogEntry> OrderedEntries()
    {
        if (_unverified.Count == 0)
        {
            return _verified.Select(item => item.Entry).ToList();
        }

        if (_verified.Count == 0)
        {
            return _unverified.Select(item => item.Entry).ToList();
        }

        return _verified
            .Concat(_unverified)
            .OrderBy(item => item.Entry.At)
            .ThenBy(item => item.Sequence)
            .Select(item => item.Entry)
            .ToList();
    }
}
