using System.Globalization;
using System.Text.Json;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0370 (<c>REMOTE-CONTROL</c> 0.20 / <c>WINDOW.md</c> section 4 C2): the fixed group order of the one-press
/// controller panel.
/// </summary>
public enum RemotePanelGroup
{
    Sound,
    Screen,
    Power,
    Find,
    Program,
    Broadcasts,
    Shares,
    Schedule,
    Terminal
}

/// <summary>The visual control shape representing a remote verb in C2.</summary>
public enum RemotePanelControlKind
{
    Button,
    FormButton,
    MediaButtons,
    VolumeSlider,
    BrightnessSlider,
    ListButton
}

/// <summary>One interactive control inside a C2 group.</summary>
public sealed record RemotePanelControl(
    AppCommandEntry Entry,
    RemotePanelGroup Group,
    RemotePanelControlKind Kind,
    bool IsFallbackSummary,
    IReadOnlyList<AppCommandArgument> PrimaryArgs,
    IReadOnlyList<AppCommandArgument> MoreArgs,
    IReadOnlyList<AppCommandEntry> RowActions);

/// <summary>One non-empty group section in C2.</summary>
public sealed record RemotePanelGroupSection(RemotePanelGroup Group, IReadOnlyList<RemotePanelControl> Controls);

/// <summary>The full C2 panel layout built from a target's remote commands.</summary>
public sealed record RemotePanelSpec(
    IReadOnlyList<RemotePanelGroupSection> Groups,
    IReadOnlyList<AppCommandEntry> NotAllowed);

/// <summary>One row returned by <c>broadcast list</c>, <c>share list</c>, or <c>schedule list</c> with its row-action selector.</summary>
public sealed record RemoteListRow(
    string Id,
    string Label,
    string? Secondary,
    string ActionArgName,
    string ActionArgValue);

/// <summary>Target state gathered automatically on C1 device selection from <c>status</c>, <c>exchange status</c>, and <c>device status</c>.</summary>
public sealed record RemoteDeviceStateInfo(
    bool? IsRunning,
    int? ActiveSessions,
    int? BatteryPercent,
    bool? ScreenOn,
    bool? Locked,
    int? VolumeLevel,
    bool? Muted,
    bool? KeepAwake,
    bool? ExchangeConnected = null,
    string? ExchangeServerHost = null,
    IReadOnlyList<string>? ExchangeFunctions = null);

public enum RemoteDeviceSelectionAction
{
    None,
    SelectOnline,
    KeepUnavailable
}

public sealed record RemoteDeviceSelectionResult(
    RemoteDeviceSelectionAction Action,
    ExchangeDeviceRecord? Device,
    bool ShouldLoad);

/// <summary>
/// STRWIN-0370: pure Core layout, sorting, and response-parsing rules for the C1-C2 controller panel
/// (<c>REMOTE-CONTROL</c> 0.20 / <c>WINDOW.md</c> section 4 C1-C2).
/// </summary>
public static class RemoteControlPanelModel
{
    private const int MaximumSummaryLength = 80;

    private static readonly RemotePanelGroup[] GroupOrder =
    [
        RemotePanelGroup.Sound,
        RemotePanelGroup.Screen,
        RemotePanelGroup.Power,
        RemotePanelGroup.Find,
        RemotePanelGroup.Program,
        RemotePanelGroup.Broadcasts,
        RemotePanelGroup.Shares,
        RemotePanelGroup.Schedule,
        RemotePanelGroup.Terminal
    ];

    private static readonly HashSet<string> HiddenMetaAndReadingVerbs = new(StringComparer.Ordinal)
    {
        "commands",
        "version",
        "status",
        "exchange status",
        "device status",
        "device volume-get"
    };

    private static readonly HashSet<string> StandardizedOnePressVerbs = new(StringComparer.Ordinal)
    {
        "device lock",
        "device screen-off",
        "device sleep",
        "device hibernate",
        "device restart",
        "device shutdown",
        "device ring",
        "device power-cancel",
        "device screenshot",
        "device dnd-set",
        "device flashlight",
        "show",
        "quit",
        "schedule history",
        "resource list"
    };

    private static readonly HashSet<string> PrimaryOptionalFormVerbs = new(StringComparer.Ordinal)
    {
        "device notify",
        "device keep-awake",
        "play",
        "share add",
        "schedule add"
    };

    private static readonly Dictionary<string, (RemotePanelGroup Group, int Order)> StandardizedPlacement =
        new(StringComparer.Ordinal)
        {
            ["device media-control"] = (RemotePanelGroup.Sound, 0),
            ["device volume-set"] = (RemotePanelGroup.Sound, 1),
            ["device brightness-set"] = (RemotePanelGroup.Screen, 0),
            ["device screen-off"] = (RemotePanelGroup.Screen, 1),
            ["device keep-awake"] = (RemotePanelGroup.Screen, 2),
            ["device flashlight"] = (RemotePanelGroup.Screen, 3),
            ["device power-cancel"] = (RemotePanelGroup.Power, 0),
            ["device lock"] = (RemotePanelGroup.Power, 1),
            ["device sleep"] = (RemotePanelGroup.Power, 2),
            ["device hibernate"] = (RemotePanelGroup.Power, 3),
            ["device restart"] = (RemotePanelGroup.Power, 4),
            ["device shutdown"] = (RemotePanelGroup.Power, 5),
            ["device ring"] = (RemotePanelGroup.Find, 0),
            ["device notify"] = (RemotePanelGroup.Find, 1),
            ["device screenshot"] = (RemotePanelGroup.Find, 2),
            ["device dnd-set"] = (RemotePanelGroup.Find, 3),
            ["show"] = (RemotePanelGroup.Program, 0),
            ["quit"] = (RemotePanelGroup.Program, 1),
            ["resource list"] = (RemotePanelGroup.Program, 2),
            ["broadcast list"] = (RemotePanelGroup.Broadcasts, 0),
            ["broadcast stop"] = (RemotePanelGroup.Broadcasts, 1),
            ["share list"] = (RemotePanelGroup.Shares, 0),
            ["share add"] = (RemotePanelGroup.Shares, 1),
            ["share remove"] = (RemotePanelGroup.Shares, 2),
            ["schedule list"] = (RemotePanelGroup.Schedule, 0),
            ["schedule history"] = (RemotePanelGroup.Schedule, 1),
            ["schedule add"] = (RemotePanelGroup.Schedule, 2),
            ["schedule run"] = (RemotePanelGroup.Schedule, 3),
            ["schedule remove"] = (RemotePanelGroup.Schedule, 4),
#if !STORE_BUILD
            [RemoteExec.Verb] = (RemotePanelGroup.Terminal, 0)
#endif
        };

    private static readonly Dictionary<string, string> RowActionParentList = new(StringComparer.Ordinal)
    {
        ["broadcast stop"] = "broadcast list",
        ["share remove"] = "share list",
        ["schedule run"] = "schedule list",
        ["schedule remove"] = "schedule list"
    };

    /// <summary>Builds the C2 panel specification from a target's remote commands.</summary>
    public static RemotePanelSpec Build(IReadOnlyList<AppCommandEntry> commands, bool powerCountdownActive)
    {
        ArgumentNullException.ThrowIfNull(commands);

        var usable = new Dictionary<string, AppCommandEntry>(StringComparer.Ordinal);
        var notAllowed = new List<AppCommandEntry>();
        var orderedUsable = new List<AppCommandEntry>();

        foreach (var entry in commands)
        {
            if (entry.Remote is null || HiddenMetaAndReadingVerbs.Contains(entry.Name))
            {
                continue;
            }

            if (string.Equals(entry.Remote.Access, AppCommandRemote.AccessNoAccess, StringComparison.Ordinal))
            {
                notAllowed.Add(entry);
                continue;
            }

            if (entry.Name == "device power-cancel" && !powerCountdownActive)
            {
                continue;
            }

            usable[entry.Name] = entry;
            orderedUsable.Add(entry);
        }

        var rowActionsByList = new Dictionary<string, List<AppCommandEntry>>(StringComparer.Ordinal);
        var attachedRowActions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in orderedUsable)
        {
            if (RowActionParentList.TryGetValue(entry.Name, out var listVerb) && usable.ContainsKey(listVerb))
            {
                if (!rowActionsByList.TryGetValue(listVerb, out var actions))
                {
                    actions = [];
                    rowActionsByList[listVerb] = actions;
                }

                actions.Add(entry);
                attachedRowActions.Add(entry.Name);
            }
        }

        var byGroup = new Dictionary<RemotePanelGroup, List<(int Order, int Index, RemotePanelControl Control)>>();
        for (var index = 0; index < orderedUsable.Count; index++)
        {
            var entry = orderedUsable[index];
            if (attachedRowActions.Contains(entry.Name))
            {
                continue;
            }

            var isStandardized = StandardizedPlacement.TryGetValue(entry.Name, out var placement);
            var group = isStandardized ? placement.Group : RemotePanelGroup.Program;
            var hasTitle = !string.IsNullOrWhiteSpace(entry.Remote?.Title);
            var isFallback = !isStandardized && !hasTitle;
            var order = isStandardized ? placement.Order : (hasTitle ? 100 : 200);

            var rowActions = rowActionsByList.TryGetValue(entry.Name, out var listActions)
                ? (IReadOnlyList<AppCommandEntry>)listActions
                : [];
            var control = BuildControl(entry, group, isFallback, rowActions);

            if (!byGroup.TryGetValue(group, out var list))
            {
                list = [];
                byGroup[group] = list;
            }

            list.Add((order, index, control));
        }

        var groups = new List<RemotePanelGroupSection>();
        foreach (var group in GroupOrder)
        {
            if (!byGroup.TryGetValue(group, out var items) || items.Count == 0)
            {
                continue;
            }

            var controls = items
                .OrderBy(item => item.Order)
                .ThenBy(item => item.Index)
                .Select(item => item.Control)
                .ToArray();
            groups.Add(new RemotePanelGroupSection(group, controls));
        }

        return new RemotePanelSpec(groups, notAllowed);
    }

    private static RemotePanelControl BuildControl(
        AppCommandEntry entry,
        RemotePanelGroup group,
        bool isFallback,
        IReadOnlyList<AppCommandEntry> rowActions)
    {
        var remoteArgs = entry.Args.Where(RemoteCommandArguments.IsRemote).ToArray();
        var kind = DetermineKind(entry.Name, remoteArgs);
        if (kind != RemotePanelControlKind.FormButton)
        {
            return new RemotePanelControl(entry, group, kind, isFallback, [], [], rowActions);
        }

        var (primary, more) = PartitionArgs(entry.Name, remoteArgs);
        return new RemotePanelControl(entry, group, kind, isFallback, primary, more, rowActions);
    }

    private static RemotePanelControlKind DetermineKind(string verb, AppCommandArgument[] remoteArgs)
    {
        switch (verb)
        {
            case "device media-control":
                return RemotePanelControlKind.MediaButtons;
            case "device volume-set":
                return RemotePanelControlKind.VolumeSlider;
            case "device brightness-set":
                return RemotePanelControlKind.BrightnessSlider;
            case "broadcast list":
            case "share list":
            case "schedule list":
                return RemotePanelControlKind.ListButton;
        }

        if (remoteArgs.Length == 0 || StandardizedOnePressVerbs.Contains(verb))
        {
            return RemotePanelControlKind.Button;
        }

        if (remoteArgs.Any(arg => arg.Required) || PrimaryOptionalFormVerbs.Contains(verb))
        {
            return RemotePanelControlKind.FormButton;
        }

        return RemotePanelControlKind.Button;
    }

    private static (IReadOnlyList<AppCommandArgument> Primary, IReadOnlyList<AppCommandArgument> More) PartitionArgs(
        string verb, AppCommandArgument[] remoteArgs)
    {
        var required = remoteArgs.Where(arg => arg.Required).ToArray();
        if (required.Length > 0)
        {
            var optional = remoteArgs.Where(arg => !arg.Required).ToArray();
            return (required, optional);
        }

        string[] primaryNames = verb switch
        {
            "device notify" => ["title", "text"],
            "device keep-awake" => ["minutes"],
            "play" => ["url"],
            "share add" => ["folder"],
            _ => remoteArgs.Take(2).Select(arg => arg.Name).ToArray()
        };

        var primarySet = primaryNames.ToHashSet(StringComparer.Ordinal);
        var primary = remoteArgs.Where(arg => primarySet.Contains(arg.Name)).ToArray();
        if (primary.Length == 0)
        {
            primary = remoteArgs.Take(1).ToArray();
            primarySet = primary.Select(arg => arg.Name).ToHashSet(StringComparer.Ordinal);
        }

        var more = remoteArgs.Where(arg => !primarySet.Contains(arg.Name)).ToArray();
        return (primary, more);
    }

    /// <summary>Single-line first sentence fallback for an older target verb with no section 6 words or <c>remote.title</c>.</summary>
    public static string FirstSentence(string summary)
    {
        if (string.IsNullOrWhiteSpace(summary))
        {
            return string.Empty;
        }

        var singleLine = string.Join(' ', summary.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var end = singleLine.IndexOfAny(['.', '!', '?']);
        if (end >= 0)
        {
            singleLine = singleLine[..end].Trim();
        }

        if (singleLine.Length > MaximumSummaryLength)
        {
            singleLine = singleLine[..(MaximumSummaryLength - 2)].TrimEnd() + "..";
        }

        return singleLine;
    }

    /// <summary>C1: reachable online devices first, unreachable offline devices last (keeping relative order).</summary>
    public static IReadOnlyList<ExchangeDeviceRecord> SortDevicesForPicker(IReadOnlyList<ExchangeDeviceRecord> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        if (devices.Count <= 1)
        {
            return devices;
        }

        var online = new List<ExchangeDeviceRecord>(devices.Count);
        var offline = new List<ExchangeDeviceRecord>();
        foreach (var device in devices)
        {
            if (device.IsOnline)
            {
                online.Add(device);
            }
            else
            {
                offline.Add(device);
            }
        }

        online.AddRange(offline);
        return online;
    }

    /// <summary>Extracts interactive list rows from <c>broadcast list</c>, <c>share list</c>, or <c>schedule list</c> answers.</summary>
    public static IReadOnlyList<RemoteListRow> ExtractListRows(string listVerb, JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return listVerb switch
        {
            "broadcast list" => ExtractBroadcastRows(data),
            "share list" => ExtractShareRows(data),
            "schedule list" => ExtractScheduleRows(data),
            _ => []
        };
    }

    private static IReadOnlyList<RemoteListRow> ExtractBroadcastRows(JsonElement data)
    {
        if (!data.TryGetProperty("broadcasts", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var rows = new List<RemoteListRow>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = ReadString(item, "id") ?? string.Empty;
            var source = ReadString(item, "source") ?? string.Empty;
            var title = ReadString(item, "title");
            var label = !string.IsNullOrWhiteSpace(title) ? title : (!string.IsNullOrWhiteSpace(source) ? source : id);
            var state = ReadString(item, "state");
            var argName = !string.IsNullOrWhiteSpace(id) ? "id" : "source";
            var argValue = !string.IsNullOrWhiteSpace(id) ? id : source;
            if (argValue.Length == 0)
            {
                continue;
            }

            rows.Add(new RemoteListRow(id, label, state, argName, argValue));
        }

        return rows;
    }

    private static IReadOnlyList<RemoteListRow> ExtractShareRows(JsonElement data)
    {
        var array = FirstArray(data, "shares", "folders", "items");
        if (array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var rows = new List<RemoteListRow>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = ReadString(item, "name");
            var id = ReadString(item, "id");
            var folder = ReadString(item, "folder") ?? ReadString(item, "path");
            var selector = name ?? id ?? folder;
            if (string.IsNullOrWhiteSpace(selector))
            {
                continue;
            }

            var label = name ?? folder ?? selector;
            rows.Add(new RemoteListRow(id ?? selector, label, folder != label ? folder : null,
                name is not null ? "name" : (id is not null ? "id" : "folder"), selector));
        }

        return rows;
    }

    private static IReadOnlyList<RemoteListRow> ExtractScheduleRows(JsonElement data)
    {
        var array = FirstArray(data, "schedules", "tasks", "items");
        if (array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var rows = new List<RemoteListRow>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = ReadString(item, "id");
            var name = ReadString(item, "name") ?? ReadString(item, "title");
            var selector = id ?? name;
            if (string.IsNullOrWhiteSpace(selector))
            {
                continue;
            }

            var label = name ?? selector;
            var secondary = ReadString(item, "when") ?? ReadString(item, "schedule") ?? ReadString(item, "state");
            rows.Add(new RemoteListRow(selector, label, secondary, id is not null ? "id" : "name", selector));
        }

        return rows;
    }

    private static readonly HashSet<string> KnownExchangeFunctions = new(StringComparer.Ordinal)
    {
        "commands", "share", "broadcast", "receive", "cast", "clipboard", "notes", "schedules", "settings-standard"
    };

    /// <summary>
    /// STRWIN-0403 (<c>REMOTE-CONTROL</c> 0.23 rule 29 / <c>WINDOW.md</c> section 4 C1): extracts the server host
    /// without the port and without IPv6 square brackets.
    /// </summary>
    public static string? ExtractExchangeServerHost(string? server)
    {
        if (string.IsNullOrWhiteSpace(server))
        {
            return null;
        }

        var trimmed = server.Trim();
        if (trimmed.StartsWith('['))
        {
            var closeBracket = trimmed.IndexOf(']');
            if (closeBracket <= 1)
            {
                return null;
            }

            var bracketHost = trimmed[1..closeBracket].Trim();
            return bracketHost.Length > 0 ? bracketHost : null;
        }

        var firstColon = trimmed.IndexOf(':');
        var lastColon = trimmed.LastIndexOf(':');
        if (firstColon == 0 && firstColon == lastColon)
        {
            return null;
        }

        if (firstColon > 0 && firstColon == lastColon)
        {
            var portPart = trimmed[(lastColon + 1)..];
            if (portPart.Length == 0 || portPart.All(char.IsAsciiDigit))
            {
                var host = trimmed[..lastColon].Trim();
                return host.Length > 0 ? host : null;
            }
        }

        return trimmed;
    }

    /// <summary>
    /// STRWIN-0403 (<c>REMOTE-CONTROL</c> 0.23 rule 29): reads <c>functions</c> as a comma-separated string or as a
    /// JSON array of strings from an earlier target, normalizes legacy spellings, and skips unknown tokens.
    /// </summary>
    public static IReadOnlyList<string> ParseExchangeFunctions(JsonElement exchangeData)
    {
        if (exchangeData.ValueKind != JsonValueKind.Object
            || !exchangeData.TryGetProperty("functions", out var prop))
        {
            return [];
        }

        var rawTokens = new List<string>();
        switch (prop.ValueKind)
        {
            case JsonValueKind.String:
                var text = prop.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    {
                        rawTokens.Add(part);
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in prop.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var token = item.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(token))
                        {
                            rawTokens.Add(token);
                        }
                    }
                }

                break;
            default:
                return [];
        }

        var result = new List<string>(rawTokens.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in rawTokens)
        {
            var normalized = raw switch
            {
                "remote-control" => "commands",
                "notes-sync" => "notes",
                _ => raw
            };

            if (KnownExchangeFunctions.Contains(normalized) && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    /// <summary>Parses the C1 state line probe answers from <c>status</c>, <c>exchange status</c>, and <c>device status</c>.</summary>
    public static RemoteDeviceStateInfo ParseStateProbe(
        JsonElement? statusData, JsonElement? exchangeData, JsonElement? deviceData)
    {
        bool? isRunning = statusData is { ValueKind: JsonValueKind.Object } ? true : null;
        int? activeSessions = statusData is { ValueKind: JsonValueKind.Object } status && status.TryGetProperty("activeSessions", out var sessions)
            && sessions.ValueKind == JsonValueKind.Number && sessions.TryGetInt32(out var count)
            ? count
            : null;
        bool? exchangeConnected = null;
        string? exchangeServerHost = null;
        IReadOnlyList<string>? exchangeFunctions = null;
        if (exchangeData is { ValueKind: JsonValueKind.Object } ex)
        {
            if (ex.TryGetProperty("connected", out var conn)
                && conn.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                exchangeConnected = conn.GetBoolean();
                isRunning ??= true;
            }

            if (exchangeConnected == true
                && ex.TryGetProperty("server", out var srv)
                && srv.ValueKind == JsonValueKind.String)
            {
                exchangeServerHost = ExtractExchangeServerHost(srv.GetString());
            }

            exchangeFunctions = ParseExchangeFunctions(ex);
        }

        int? battery = null;
        bool? screenOn = null;
        bool? locked = null;
        int? volume = null;
        bool? muted = null;
        bool? keepAwake = null;
        if (deviceData is { ValueKind: JsonValueKind.Object } dev)
        {
            isRunning ??= true;
            if (dev.TryGetProperty("batteryPercent", out var bat) && bat.ValueKind == JsonValueKind.Number && bat.TryGetInt32(out var b))
            {
                battery = b;
            }

            if (dev.TryGetProperty("screenOn", out var scr) && scr.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                screenOn = scr.GetBoolean();
            }

            if (dev.TryGetProperty("locked", out var lck) && lck.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                locked = lck.GetBoolean();
            }

            if (dev.TryGetProperty("volume", out var vol) && vol.ValueKind == JsonValueKind.Number && vol.TryGetInt32(out var v))
            {
                volume = v;
            }

            if (dev.TryGetProperty("muted", out var mut) && mut.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                muted = mut.GetBoolean();
            }

            if (dev.TryGetProperty("keepAwake", out var ka) && ka.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                keepAwake = ka.GetBoolean();
            }
        }

        return new RemoteDeviceStateInfo(
            isRunning, activeSessions, battery, screenOn, locked, volume, muted, keepAwake,
            exchangeConnected, exchangeServerHost, exchangeFunctions);
    }

    /// <summary>
    /// STRWIN-0403 (<c>REMOTE-CONTROL</c> 0.23 / <c>WINDOW.md</c> section 4 C1): formats the C1 state line,
    /// including <c>connected-to</c> only when <c>connected</c> is <c>true</c> and a host is known.
    /// </summary>
    public static string FormatDeviceState(
        RemoteDeviceStateInfo info,
        Func<string, string> get,
        Func<string, object[], string> format,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(get);
        ArgumentNullException.ThrowIfNull(format);

        var parts = new List<string>();
        if (info.IsRunning == true)
        {
            parts.Add(get("RemoteStateRunning"));
        }

        if (info.ExchangeConnected == true && !string.IsNullOrWhiteSpace(info.ExchangeServerHost))
        {
            var connectedText = format("RemoteStateConnectedTo", [info.ExchangeServerHost]);
            if (parts.Count == 0
                && connectedText.Length > 0
                && !connectedText.StartsWith(info.ExchangeServerHost, StringComparison.Ordinal))
            {
                var targetCulture = culture ?? CultureInfo.CurrentCulture;
                var first = connectedText[..1];
                var upper = targetCulture.TextInfo.ToUpper(first);
                if (!string.Equals(first, upper, StringComparison.Ordinal))
                {
                    connectedText = string.Concat(upper, connectedText.AsSpan(1));
                }
            }

            parts.Add(connectedText);
        }

        if (info.BatteryPercent is { } battery)
        {
            parts.Add(format("RemoteStateBattery", [battery]));
        }

        if (info.Locked == true)
        {
            parts.Add(get("RemoteStateLocked"));
        }
        else if (info.ScreenOn is { } screenOn)
        {
            parts.Add(get(screenOn ? "RemoteStateScreenOn" : "RemoteStateScreenOff"));
        }

        if (info.Muted == true)
        {
            parts.Add(get("RemoteStateMuted"));
        }
        else if (info.VolumeLevel is { } volume)
        {
            parts.Add(format("RemoteStateVolume", [volume]));
        }

        return string.Join(" · ", parts);
    }

    private static JsonElement FirstArray(JsonElement data, params string[] names)
    {
        foreach (var name in names)
        {
            if (data.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Array)
            {
                return prop;
            }
        }

        return default;
    }

    /// <summary>
    /// REMOTE-CONTROL 0.22 / WINDOW.md section 4 T3, case W19: an offline device that does not declare
    /// <c>command-v1</c> shows <c>last-seen</c> in T3; a device declaring it keeps <c>offline-since</c> in T3 and C1.
    /// </summary>
    public static bool ShowsLastSeenWhenOffline(ExchangeDeviceRecord device) => !device.TakesCommands;

    /// <summary>
    /// STRWIN-0384 (S08-3): resolves device selection on directory refresh without switching a chosen device
    /// to another online device when the chosen device goes offline or vanishes mid-session.
    /// </summary>
    public static RemoteDeviceSelectionResult ResolveDeviceSelection(
        IReadOnlyList<ExchangeDeviceRecord> devices,
        string? selectedDeviceId,
        ExchangeDeviceRecord? currentDevice)
    {
        ArgumentNullException.ThrowIfNull(devices);
        if (devices.Count == 0)
        {
            return new RemoteDeviceSelectionResult(RemoteDeviceSelectionAction.None, null, ShouldLoad: false);
        }

        ExchangeDeviceRecord? matched = null;
        if (!string.IsNullOrWhiteSpace(selectedDeviceId))
        {
            for (var index = 0; index < devices.Count; index++)
            {
                if (string.Equals(devices[index].DeviceId, selectedDeviceId, StringComparison.Ordinal))
                {
                    matched = devices[index];
                    break;
                }
            }
        }

        if (matched is not null)
        {
            if (matched.IsOnline)
            {
                var shouldLoad = currentDevice is null
                    || !string.Equals(currentDevice.DeviceId, matched.DeviceId, StringComparison.Ordinal)
                    || !currentDevice.IsOnline;
                return new RemoteDeviceSelectionResult(RemoteDeviceSelectionAction.SelectOnline, matched, shouldLoad);
            }

            return new RemoteDeviceSelectionResult(RemoteDeviceSelectionAction.KeepUnavailable, matched, ShouldLoad: false);
        }

        if (!string.IsNullOrWhiteSpace(selectedDeviceId)
            && currentDevice is not null
            && string.Equals(currentDevice.DeviceId, selectedDeviceId, StringComparison.Ordinal))
        {
            // Active device vanished mid-session: preserve _selectedDeviceId and show unavailable rather than switching.
            return new RemoteDeviceSelectionResult(RemoteDeviceSelectionAction.KeepUnavailable, null, ShouldLoad: false);
        }

        ExchangeDeviceRecord? firstOnline = null;
        for (var index = 0; index < devices.Count; index++)
        {
            if (devices[index].IsOnline)
            {
                firstOnline = devices[index];
                break;
            }
        }

        if (firstOnline is not null)
        {
            var shouldLoad = currentDevice is null
                || !string.Equals(currentDevice.DeviceId, firstOnline.DeviceId, StringComparison.Ordinal)
                || !currentDevice.IsOnline;
            return new RemoteDeviceSelectionResult(RemoteDeviceSelectionAction.SelectOnline, firstOnline, shouldLoad);
        }

        return new RemoteDeviceSelectionResult(RemoteDeviceSelectionAction.None, null, ShouldLoad: false);
    }

    /// <summary>
    /// STRWIN-0417 (S21-2): the record the window keeps for the chosen device while the directory does not list it, marked
    /// offline. Without it the next refresh no longer sees a chosen device and moves the panel to another computer.
    /// </summary>
    public static ExchangeDeviceRecord? RetainChosenDevice(ExchangeDeviceRecord? currentDevice, string? selectedDeviceId) =>
        currentDevice is not null && string.Equals(currentDevice.DeviceId, selectedDeviceId, StringComparison.Ordinal)
            ? currentDevice with { IsOnline = false }
            : null;

    /// <summary><c>REMOTE-CONTROL</c> rule 14: whether a new <c>commands</c> answer offers other verbs or other access levels.</summary>
    public static bool AccessChanged(IReadOnlyList<AppCommandEntry> shown, IReadOnlyList<AppCommandEntry> read)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(read);
        return !shown.Select(entry => (entry.Name, entry.Remote?.Access))
            .SequenceEqual(read.Select(entry => (entry.Name, entry.Remote?.Access)));
    }

    /// <summary>
    /// The reason the panel words when a <c>commands</c> read failed: one of the display reasons of item GE as the sent list
    /// recorded it, else <c>unavailable</c>.
    /// </summary>
    public static string ReadRefusalReason(string? recordedOutcome) =>
        recordedOutcome is "unsupported" or "not-permitted" or "declined" or "expired" or "timeout"
            ? recordedOutcome
            : "unavailable";

    private static string? ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
}
