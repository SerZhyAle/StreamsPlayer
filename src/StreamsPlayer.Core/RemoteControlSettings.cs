namespace StreamsPlayer.Core;

/// <summary>STRWIN-0303: the risk classes <c>REMOTE-CONTROL</c> rule 9 grants. STRWIN-0341 adds rule 21's fifth class.</summary>
public static class RemoteRiskClass
{
    public const string Safe = "safe";
    public const string ReadsUserData = "reads-user-data";
    public const string WritesUserData = "writes-user-data";
    public const string LeavesMachine = "leaves-machine";

    /// <summary>STRWIN-0341 / rule 21: the power and screen verbs of the rule-19 table, after <c>leaves-machine</c>.</summary>
    public const string DevicePower = "device-power";

#if !STORE_BUILD
    /// <summary>
    /// STRWIN-0342 / rule 27: the sixth class, the one verb that runs another device's text, after <c>device-power</c>.
    /// The Microsoft Store build has neither the class nor the verb (rule 28).
    /// </summary>
    public const string RunsCode = "runs-code";

    public static IReadOnlyList<string> All { get; } = [Safe, ReadsUserData, WritesUserData, LeavesMachine, DevicePower, RunsCode];
#else
    public static IReadOnlyList<string> All { get; } = [Safe, ReadsUserData, WritesUserData, LeavesMachine, DevicePower];
#endif

    /// <summary>
    /// Rule 12, "never run twice, also across a restart": a verb that can end this process or acts on the machine itself
    /// runs only when the ring on disk already holds its request. Any other verb still runs when the ring cannot be saved.
    /// </summary>
    public static bool NeedsRingOnDisk(string riskClass, string verb) =>
        string.Equals(verb, "quit", StringComparison.Ordinal)
        || string.Equals(riskClass, DevicePower, StringComparison.Ordinal)
#if !STORE_BUILD
        || string.Equals(riskClass, RunsCode, StringComparison.Ordinal)
#endif
        ;
}

/// <summary>STRWIN-0303 / STRWIN-0369: the consent levels of <c>REMOTE-CONTROL</c> rules 9 and 10.</summary>
public static class RemoteConsent
{
    public const string NoAccess = "no-access";
    public const string Ask = "ask";
    public const string Always = "always";

    /// <summary>Rule 10 (0.3): <c>always</c> for <c>safe</c>, <c>ask</c> for every other class.</summary>
    public static string DefaultFor(string riskClass) =>
        string.Equals(riskClass, RemoteRiskClass.Safe, StringComparison.Ordinal) ? Always : Ask;

    public static bool IsLevel(string? value) => value is NoAccess or Ask or Always;

    public static int Rank(string? level) => level switch
    {
        Always => 2,
        Ask => 1,
        _ => 0
    };

    public static string Cap(string level, bool confirmsOnDevice) =>
        confirmsOnDevice && string.Equals(level, Always, StringComparison.Ordinal) ? Ask : level;

    public static string FromColumnId(string? columnId) => columnId switch
    {
        "ask" => Ask,
        "always" => Always,
        _ => NoAccess
    };

    public static string ToColumnId(string? level) => level switch
    {
        Ask => "ask",
        Always => "always",
        _ => "none"
    };
}

/// <summary>
/// STRWIN-0369 (<c>REMOTE-CONTROL</c> 0.19 rule 9): the four base verbs share one level and one T3 row (<c>row-basics</c>).
/// </summary>
public static class RemoteBaseVerbs
{
    public const string RowId = "row-basics";

    public static IReadOnlyList<string> All { get; } =
    [
        "commands",
        "version",
        "status",
        "exchange status"
    ];

    public static bool Contains(string verb) => All.Contains(verb, StringComparer.Ordinal);
}

/// <summary>
/// STRWIN-0303 / STRWIN-0369: one controller the person allowed (rule 9) - the device, the name the person saw for it,
/// its per-command grant map (<see cref="Verbs"/>), and the lowest-level-per-class mirror (<see cref="Classes"/>) kept
/// readable for older builds. A class absent from <see cref="Classes"/> has at least one command at <c>no-access</c>.
/// </summary>
public sealed record RemoteControllerGrant(string DeviceId, string DeviceName, IReadOnlyDictionary<string, string> Classes)
{
    /// <summary>Per-command grant levels (<c>no-access</c>, <c>ask</c>, <c>always</c>). Null on legacy class-only JSON before migration.</summary>
    public IReadOnlyDictionary<string, string>? Verbs { get; init; }

    /// <summary>Rule 9: a newly allowed controller gets every <c>safe</c> command at <c>always</c> and every other command at <c>no-access</c>.</summary>
    public static RemoteControllerGrant Ticked(string deviceId, string deviceName) =>
        Ticked(deviceId, deviceName, AppCommandManifest.Embedded);

    public static RemoteControllerGrant Ticked(string deviceId, string deviceName, AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var verbs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in manifest.Commands)
        {
            if (entry.Remote is null)
            {
                continue;
            }

            verbs[entry.Name] = string.Equals(entry.Risk, RemoteRiskClass.Safe, StringComparison.Ordinal)
                ? RemoteConsent.Cap(RemoteConsent.Always, entry.Remote.ConfirmsOnDevice)
                : RemoteConsent.NoAccess;
        }

        return new RemoteControllerGrant(deviceId, deviceName, ComputeClassesMirror(verbs, manifest))
        {
            Verbs = verbs
        };
    }

    public string? ConsentFor(string riskClass) => Classes.TryGetValue(riskClass, out var consent) ? consent : null;

    /// <summary>
    /// Rule 9: the effective level (<c>no-access</c>, <c>ask</c>, <c>always</c>) for <paramref name="entry"/>,
    /// migrating legacy class-only grants, keeping the four base verbs aligned, capping <c>confirm: device</c> to
    /// <c>ask</c>, and keeping commands added by a newer version at <c>no-access</c> unless every other <c>safe</c>
    /// command stands at <c>always</c>.
    /// </summary>
    public string EffectiveLevelFor(AppCommandEntry entry, AppCommandManifest? manifest = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        manifest ??= AppCommandManifest.Embedded;
        var confirmsOnDevice = entry.Remote?.ConfirmsOnDevice == true;

        if (Verbs is null)
        {
            return Classes is not null
                && Classes.TryGetValue(entry.Risk, out var legacy)
                && legacy is RemoteConsent.Ask or RemoteConsent.Always
                ? RemoteConsent.Cap(legacy, confirmsOnDevice)
                : RemoteConsent.NoAccess;
        }

        if (RemoteBaseVerbs.Contains(entry.Name))
        {
            string? lowest = null;
            foreach (var baseVerb in RemoteBaseVerbs.All)
            {
                if (Verbs.TryGetValue(baseVerb, out var storedBase) && RemoteConsent.IsLevel(storedBase))
                {
                    if (lowest is null || RemoteConsent.Rank(storedBase) < RemoteConsent.Rank(lowest))
                    {
                        lowest = storedBase;
                    }
                }
            }

            if (lowest is not null)
            {
                return RemoteConsent.Cap(lowest, confirmsOnDevice);
            }
        }
        else if (Verbs.TryGetValue(entry.Name, out var stored) && RemoteConsent.IsLevel(stored))
        {
            return RemoteConsent.Cap(stored, confirmsOnDevice);
        }

        if (!string.Equals(entry.Risk, RemoteRiskClass.Safe, StringComparison.Ordinal))
        {
            return RemoteConsent.NoAccess;
        }

        var sawSafeVerb = false;
        foreach (var candidate in manifest.Commands)
        {
            if (candidate.Remote is null
                || !string.Equals(candidate.Risk, RemoteRiskClass.Safe, StringComparison.Ordinal)
                || string.Equals(candidate.Name, entry.Name, StringComparison.Ordinal))
            {
                continue;
            }

            if (!Verbs.TryGetValue(candidate.Name, out var existing) || !RemoteConsent.IsLevel(existing))
            {
                continue;
            }

            sawSafeVerb = true;
            var expectedMax = RemoteConsent.Cap(RemoteConsent.Always, candidate.Remote.ConfirmsOnDevice);
            if (!string.Equals(RemoteConsent.Cap(existing, candidate.Remote.ConfirmsOnDevice), expectedMax, StringComparison.Ordinal))
            {
                return RemoteConsent.NoAccess;
            }
        }

        return sawSafeVerb ? RemoteConsent.Cap(RemoteConsent.Always, confirmsOnDevice) : RemoteConsent.NoAccess;
    }

    public bool HasAnyAccess(AppCommandManifest? manifest = null)
    {
        manifest ??= AppCommandManifest.Embedded;
        return manifest.Commands.Any(entry =>
            entry.Remote is not null && !string.Equals(EffectiveLevelFor(entry, manifest), RemoteConsent.NoAccess, StringComparison.Ordinal));
    }

    /// <summary>The grant with all commands of <paramref name="riskClass"/> set to <paramref name="consent"/>, or <c>no-access</c> when null.</summary>
    public RemoteControllerGrant With(string riskClass, string? consent) =>
        With(riskClass, consent, AppCommandManifest.Embedded);

    public RemoteControllerGrant With(string riskClass, string? consent, AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var normalized = consent is null ? RemoteConsent.NoAccess
            : RemoteConsent.IsLevel(consent) ? consent : RemoteConsent.NoAccess;
        var verbs = MaterializeVerbs(manifest);
        foreach (var entry in manifest.Commands)
        {
            if (entry.Remote is not null && string.Equals(entry.Risk, riskClass, StringComparison.Ordinal))
            {
                verbs[entry.Name] = RemoteConsent.Cap(normalized, entry.Remote.ConfirmsOnDevice);
            }
        }

        return this with
        {
            Classes = ComputeClassesMirror(verbs, manifest),
            Verbs = verbs
        };
    }

    public RemoteControllerGrant WithVerb(string verbOrRowId, string level, AppCommandManifest? manifest = null) =>
        WithVerbs(new Dictionary<string, string>(StringComparer.Ordinal) { [verbOrRowId] = level }, manifest);

    public RemoteControllerGrant WithVerbs(IReadOnlyDictionary<string, string> updates, AppCommandManifest? manifest = null)
    {
        ArgumentNullException.ThrowIfNull(updates);
        manifest ??= AppCommandManifest.Embedded;
        var verbs = MaterializeVerbs(manifest);

        foreach (var (key, rawLevel) in updates)
        {
            var level = RemoteConsent.IsLevel(rawLevel) ? rawLevel : RemoteConsent.NoAccess;
            if (string.Equals(key, RemoteBaseVerbs.RowId, StringComparison.Ordinal) || RemoteBaseVerbs.Contains(key))
            {
                foreach (var baseVerb in RemoteBaseVerbs.All)
                {
                    var entry = manifest.Find(baseVerb);
                    if (entry?.Remote is not null)
                    {
                        verbs[entry.Name] = RemoteConsent.Cap(level, entry.Remote.ConfirmsOnDevice);
                    }
                }
            }
            else if (manifest.Find(key) is { Remote: not null } entry)
            {
                verbs[entry.Name] = RemoteConsent.Cap(level, entry.Remote.ConfirmsOnDevice);
            }
        }

        return this with
        {
            Classes = ComputeClassesMirror(verbs, manifest),
            Verbs = verbs
        };
    }

    internal RemoteControllerGrant Migrated(AppCommandManifest manifest, out bool changed)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var verbs = MaterializeVerbs(manifest);
        var classes = ComputeClassesMirror(verbs, manifest);
        changed = Verbs is null || !MapsEqual(Verbs, verbs) || !MapsEqual(Classes, classes);
        return changed
            ? this with { Classes = classes, Verbs = verbs }
            : this;
    }

    private Dictionary<string, string> MaterializeVerbs(AppCommandManifest manifest)
    {
        var verbs = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Verbs is not null)
        {
            foreach (var (verb, level) in Verbs)
            {
                if (!string.IsNullOrWhiteSpace(verb) && RemoteConsent.IsLevel(level))
                {
                    verbs[verb] = level;
                }
            }
        }

        foreach (var entry in manifest.Commands)
        {
            if (entry.Remote is null)
            {
                continue;
            }

            verbs[entry.Name] = EffectiveLevelFor(entry, manifest);
        }

        return verbs;
    }

    private static Dictionary<string, string> ComputeClassesMirror(IReadOnlyDictionary<string, string> verbs, AppCommandManifest manifest)
    {
        var classes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var riskClass in RemoteRiskClass.All)
        {
            string? lowest = null;
            var hasCommand = false;
            foreach (var entry in manifest.Commands)
            {
                if (entry.Remote is null || !string.Equals(entry.Risk, riskClass, StringComparison.Ordinal))
                {
                    continue;
                }

                hasCommand = true;
                var level = verbs.TryGetValue(entry.Name, out var stored) && RemoteConsent.IsLevel(stored)
                    ? RemoteConsent.Cap(stored, entry.Remote.ConfirmsOnDevice)
                    : RemoteConsent.NoAccess;
                if (lowest is null || RemoteConsent.Rank(level) < RemoteConsent.Rank(lowest))
                {
                    lowest = level;
                }
            }

            if (hasCommand && lowest is RemoteConsent.Ask or RemoteConsent.Always)
            {
                classes[riskClass] = lowest;
            }
        }

        return classes;
    }

    private static bool MapsEqual(IReadOnlyDictionary<string, string>? left, IReadOnlyDictionary<string, string> right)
    {
        if (left is null || left.Count != right.Count)
        {
            return false;
        }

        foreach (var (key, value) in right)
        {
            if (!left.TryGetValue(key, out var existing) || !string.Equals(existing, value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// STRWIN-0303: what the person decided on this device (<c>REMOTE-CONTROL</c> rules 8 to 10). It is kept in a document
/// of its own, never in the catalog state, the standard settings exchanged with the server or an imported file, so
/// nothing but the person's own act in this program changes it (rule 8). Absent or unreadable is <see cref="Off"/>.
/// </summary>
public sealed record RemoteControlSettings(bool Listening, IReadOnlyList<RemoteControllerGrant> Grants)
{
    public static RemoteControlSettings Off { get; } = new(false, []);

    /// <summary>STRWIN-0359 / REMOTE-CONTROL 0.15 rule 8: whether the first-sign-in opt-in prompt has been shown.</summary>
    public bool FirstSignInAsked { get; init; }

    /// <summary>STRWIN-0359 / rule 8: whether the one-time opt-in offer from a refusal has been shown.</summary>
    public bool RefusalOfferAsked { get; init; }

    /// <summary>STRWIN-0359 / rule 8: whether pre-existing devices were recorded before offering new-device opt-ins.</summary>
    public bool KnownDevicesSeeded { get; init; }

    /// <summary>Device ids already seen on the account for the one-time new-device opt-in offer.</summary>
    public IReadOnlyList<string> KnownDeviceIds { get; init; } = [];

    public RemoteControllerGrant? GrantFor(string deviceId) =>
        Grants.FirstOrDefault(grant => string.Equals(grant.DeviceId, deviceId, StringComparison.Ordinal));

    /// <summary>Replaces or adds <paramref name="grant"/>, keeping the others in their order.</summary>
    public RemoteControlSettings WithGrant(RemoteControllerGrant grant) => this with
    {
        Grants = GrantFor(grant.DeviceId) is null
            ? [.. Grants, grant]
            : Grants.Select(existing => string.Equals(existing.DeviceId, grant.DeviceId, StringComparison.Ordinal) ? grant : existing).ToArray()
    };

    public RemoteControlSettings WithoutGrant(string deviceId) => this with
    {
        Grants = Grants.Where(grant => !string.Equals(grant.DeviceId, deviceId, StringComparison.Ordinal)).ToArray()
    };

    /// <summary>
    /// Rule 9: a controller revoked from the account or whose key changed drops out at once, with its grants.
    /// <paramref name="usableControllers"/> are the devices the account lists now with a key this device still trusts.
    /// </summary>
    public RemoteControlSettings Retaining(IReadOnlySet<string> usableControllers) => this with
    {
        Grants = Grants.Where(grant => usableControllers.Contains(grant.DeviceId)).ToArray()
    };

    /// <summary>
    /// A document read from disk with every unusable piece dropped (unknown classes and consents, blank ids, repeats)
    /// and legacy class grants migrated losslessly to per-command grants (<c>REMOTE-CONTROL</c> 0.19 rule 9).
    /// </summary>
    public RemoteControlSettings Sanitized() => Sanitized(AppCommandManifest.Embedded, out _);

    public RemoteControlSettings Sanitized(AppCommandManifest manifest, out bool migrated)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        migrated = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var grants = new List<RemoteControllerGrant>();
        foreach (var grant in Grants ?? [])
        {
            if (grant is null || string.IsNullOrWhiteSpace(grant.DeviceId) || !seen.Add(grant.DeviceId))
            {
                migrated = true;
                continue;
            }

            var classes = (grant.Classes ?? new Dictionary<string, string>())
                .Where(pair => RemoteRiskClass.All.Contains(pair.Key) && pair.Value is RemoteConsent.Ask or RemoteConsent.Always)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            Dictionary<string, string>? rawVerbs = null;
            if (grant.Verbs is not null)
            {
                rawVerbs = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var pair in grant.Verbs)
                {
                    if (!string.IsNullOrWhiteSpace(pair.Key) && RemoteConsent.IsLevel(pair.Value))
                    {
                        rawVerbs[pair.Key] = pair.Value;
                    }
                    else
                    {
                        migrated = true;
                    }
                }
            }

            var cleaned = new RemoteControllerGrant(grant.DeviceId, grant.DeviceName ?? string.Empty, classes)
            {
                Verbs = rawVerbs
            };
            var migratedGrant = cleaned.Migrated(manifest, out var grantChanged);
            if (grantChanged)
            {
                migrated = true;
            }

            if (!migratedGrant.HasAnyAccess(manifest))
            {
                migrated = true;
                continue;
            }

            grants.Add(migratedGrant);
        }

        var knownDevices = (KnownDeviceIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new RemoteControlSettings(Listening, grants)
        {
            FirstSignInAsked = FirstSignInAsked,
            RefusalOfferAsked = RefusalOfferAsked,
            KnownDevicesSeeded = KnownDevicesSeeded,
            KnownDeviceIds = knownDevices
        };
    }

    public RemoteControlSettings AcceptFirstSignIn(IReadOnlyList<(string DeviceId, string DeviceName)> eligibleDevices)
    {
        ArgumentNullException.ThrowIfNull(eligibleDevices);
        var updated = this with
        {
            Listening = true,
            FirstSignInAsked = true,
            KnownDevicesSeeded = true,
            KnownDeviceIds = MergeKnown(KnownDeviceIds, eligibleDevices.Select(device => device.DeviceId))
        };
        foreach (var (deviceId, deviceName) in eligibleDevices)
        {
            if (string.IsNullOrWhiteSpace(deviceId) || updated.GrantFor(deviceId) is not null)
            {
                continue;
            }

            updated = updated.WithGrant(RemoteControllerGrant.Ticked(deviceId, deviceName));
        }

        return updated;
    }

    public RemoteControlSettings DeclineFirstSignIn() => this with { FirstSignInAsked = true };

    public RemoteControlSettings AcceptRefusalOffer(IReadOnlyList<(string DeviceId, string DeviceName)> eligibleDevices) =>
        AcceptFirstSignIn(eligibleDevices) with { RefusalOfferAsked = true };

    public RemoteControlSettings DeclineRefusalOffer() => this with { RefusalOfferAsked = true };

    public RemoteControlSettings SeedKnownDevices(IEnumerable<string> deviceIds)
    {
        ArgumentNullException.ThrowIfNull(deviceIds);
        return this with
        {
            KnownDevicesSeeded = true,
            KnownDeviceIds = MergeKnown(KnownDeviceIds, deviceIds)
        };
    }

    public RemoteControlSettings AcceptNewDevice(string deviceId, string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return this;
        }

        var updated = this with
        {
            KnownDevicesSeeded = true,
            KnownDeviceIds = MergeKnown(KnownDeviceIds, [deviceId])
        };
        return updated.GrantFor(deviceId) is null
            ? updated.WithGrant(RemoteControllerGrant.Ticked(deviceId, deviceName))
            : updated;
    }

    public RemoteControlSettings DeclineNewDevice(string deviceId) =>
        string.IsNullOrWhiteSpace(deviceId)
            ? this
            : this with
            {
                KnownDevicesSeeded = true,
                KnownDeviceIds = MergeKnown(KnownDeviceIds, [deviceId])
            };

    public IReadOnlyList<(string DeviceId, string DeviceName)> UnofferedNewDevices(
        IReadOnlyList<(string DeviceId, string DeviceName)> eligibleDevices)
    {
        ArgumentNullException.ThrowIfNull(eligibleDevices);
        if (!Listening || !KnownDevicesSeeded)
        {
            return [];
        }

        var known = KnownDeviceIds.ToHashSet(StringComparer.Ordinal);
        return eligibleDevices
            .Where(device => !string.IsNullOrWhiteSpace(device.DeviceId)
                && !known.Contains(device.DeviceId)
                && (GrantFor(device.DeviceId) is not { } existing || !existing.HasAnyAccess()))
            .ToArray();
    }

    private static IReadOnlyList<string> MergeKnown(IReadOnlyList<string> existing, IEnumerable<string> added) =>
        existing.Concat(added)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
}

/// <summary>What the target does with one opened request once the time and the ring have let it through.</summary>
public enum RemoteDecisionKind
{
    /// <summary>Run the verb now.</summary>
    Run,

    /// <summary>Ask the person on this device first (rule 10), then run or answer <c>declined</c>.</summary>
    Ask,

    /// <summary>Answer <see cref="RemoteDecision.Refusal"/> and run nothing.</summary>
    Refuse
}

public sealed record RemoteDecision(RemoteDecisionKind Kind, AppCommandEntry? Entry, AppCommandResponse? Refusal);

/// <summary>
/// STRWIN-0303 / STRWIN-0369: rules 6 to 10 of <c>REMOTE-CONTROL</c> in the order that tells a controller nothing it may
/// not know: the switch, then an allowed controller, then the verb, then that verb's level and consent. A controller
/// with no granted verb therefore cannot learn which verbs exist, and a verb that is not <c>remote</c> reads as one
/// that does not exist (<c>unknown-verb</c>, rule 13). The local setting of <c>APP-COMMANDS</c> rule 13 is never read here.
/// </summary>
public static class RemoteControlPolicy
{
    public static RemoteDecision Decide(
        string requestId, RemoteControlSettings settings, string controllerId, string verb, AppCommandManifest manifest)
    {
        if (!settings.Listening
            || settings.GrantFor(controllerId) is not { } grant
            || !grant.HasAnyAccess(manifest))
        {
            return new(RemoteDecisionKind.Refuse, null, RemoteCommandAnswer.NotPermitted(requestId));
        }

        var entry = manifest.Commands.FirstOrDefault(command => string.Equals(command.Name, verb, StringComparison.Ordinal));
        if (entry?.Remote is null)
        {
            return new(RemoteDecisionKind.Refuse, null, AppCommandResponse.Refused(requestId, AppCommandReason.UnknownVerb,
                AppCommandExit.Usage, AppCommandMessages.UnknownVerb(verb)));
        }

        var level = grant.EffectiveLevelFor(entry, manifest);
        if (string.Equals(level, RemoteConsent.NoAccess, StringComparison.Ordinal))
        {
            return new(RemoteDecisionKind.Refuse, entry, RemoteCommandAnswer.NotPermitted(requestId));
        }

        // A confirm-device verb asks whatever the person chose for it (rule 10).
        var ask = entry.Remote.ConfirmsOnDevice || string.Equals(level, RemoteConsent.Ask, StringComparison.Ordinal);
        return new(ask ? RemoteDecisionKind.Ask : RemoteDecisionKind.Run, entry, null);
    }

    /// <summary>
    /// STRWIN-0370 / STRWIN-0369 (<c>REMOTE-CONTROL</c> 0.19/0.20 rule 7 &amp; rule 9): the live <c>remote.access</c>
    /// level (<c>no-access</c>, <c>ask</c>, <c>always</c>) for <paramref name="controllerId"/> on <paramref name="entry"/>.
    /// </summary>
    public static string AccessFor(RemoteControlSettings settings, string? controllerId, AppCommandEntry entry) =>
        AccessFor(settings, controllerId, entry, AppCommandManifest.Embedded);

    public static string AccessFor(
        RemoteControlSettings settings, string? controllerId, AppCommandEntry entry, AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(manifest);
        if (!settings.Listening
            || string.IsNullOrWhiteSpace(controllerId)
            || entry.Remote is null
            || settings.GrantFor(controllerId) is not { } grant
            || !grant.HasAnyAccess(manifest))
        {
            return AppCommandRemote.AccessNoAccess;
        }

        var level = grant.EffectiveLevelFor(entry, manifest);
        if (string.Equals(level, RemoteConsent.NoAccess, StringComparison.Ordinal))
        {
            return AppCommandRemote.AccessNoAccess;
        }

        if (entry.Remote.ConfirmsOnDevice || string.Equals(level, RemoteConsent.Ask, StringComparison.Ordinal))
        {
            return AppCommandRemote.AccessAsk;
        }

        return AppCommandRemote.AccessAlways;
    }
}
