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

/// <summary>STRWIN-0303: the consent of <c>REMOTE-CONTROL</c> rule 10 for one granted class.</summary>
public static class RemoteConsent
{
    public const string Ask = "ask";
    public const string Always = "always";

    /// <summary>Rule 10 (0.3): <c>always</c> for <c>safe</c>, <c>ask</c> for every other class.</summary>
    public static string DefaultFor(string riskClass) =>
        string.Equals(riskClass, RemoteRiskClass.Safe, StringComparison.Ordinal) ? Always : Ask;
}

/// <summary>
/// STRWIN-0303: one controller the person ticked (rule 9) - the device, the name the person saw for it, and for each
/// granted class its consent (rule 10). A class that is not a key is not granted.
/// </summary>
public sealed record RemoteControllerGrant(string DeviceId, string DeviceName, IReadOnlyDictionary<string, string> Classes)
{
    /// <summary>Rule 9: a newly ticked controller gets <c>safe</c> and nothing else, with its default consent.</summary>
    public static RemoteControllerGrant Ticked(string deviceId, string deviceName) =>
        new(deviceId, deviceName, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [RemoteRiskClass.Safe] = RemoteConsent.DefaultFor(RemoteRiskClass.Safe)
        });

    public string? ConsentFor(string riskClass) => Classes.TryGetValue(riskClass, out var consent) ? consent : null;

    /// <summary>The grant with <paramref name="riskClass"/> granted under <paramref name="consent"/>, or withdrawn when it is null.</summary>
    public RemoteControllerGrant With(string riskClass, string? consent)
    {
        var classes = new Dictionary<string, string>(Classes, StringComparer.Ordinal);
        if (consent is null)
        {
            classes.Remove(riskClass);
        }
        else
        {
            classes[riskClass] = consent;
        }

        return this with { Classes = classes };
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

    /// <summary>A document read from disk with every unusable piece dropped: unknown classes and consents, blank ids, repeats.</summary>
    public RemoteControlSettings Sanitized()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var grants = new List<RemoteControllerGrant>();
        foreach (var grant in Grants ?? [])
        {
            if (grant is null || string.IsNullOrWhiteSpace(grant.DeviceId) || !seen.Add(grant.DeviceId))
            {
                continue;
            }

            var classes = (grant.Classes ?? new Dictionary<string, string>())
                .Where(pair => RemoteRiskClass.All.Contains(pair.Key) && pair.Value is RemoteConsent.Ask or RemoteConsent.Always)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            grants.Add(new RemoteControllerGrant(grant.DeviceId, grant.DeviceName ?? string.Empty, classes));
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
                && GrantFor(device.DeviceId) is null)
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
/// STRWIN-0303: rules 6 to 10 of <c>REMOTE-CONTROL</c> in the order that tells a controller nothing it may not know:
/// the switch, then the controller, then the verb, then its class, then consent. A controller that is not ticked
/// therefore cannot learn which verbs exist, and a verb that is not <c>remote</c> reads as one that does not exist
/// (<c>unknown-verb</c>, rule 13). The local setting of <c>APP-COMMANDS</c> rule 13 is never read here.
/// </summary>
public static class RemoteControlPolicy
{
    public static RemoteDecision Decide(
        string requestId, RemoteControlSettings settings, string controllerId, string verb, AppCommandManifest manifest)
    {
        if (!settings.Listening || settings.GrantFor(controllerId) is not { } grant)
        {
            return new(RemoteDecisionKind.Refuse, null, RemoteCommandAnswer.NotPermitted(requestId));
        }

        var entry = manifest.Commands.FirstOrDefault(command => string.Equals(command.Name, verb, StringComparison.Ordinal));
        if (entry?.Remote is null)
        {
            return new(RemoteDecisionKind.Refuse, null, AppCommandResponse.Refused(requestId, AppCommandReason.UnknownVerb,
                AppCommandExit.Usage, AppCommandMessages.UnknownVerb(verb)));
        }

        if (grant.ConsentFor(entry.Risk) is not { } consent)
        {
            return new(RemoteDecisionKind.Refuse, entry, RemoteCommandAnswer.NotPermitted(requestId));
        }

        // A confirm-device verb asks whatever the person chose for its class (rule 10).
        var ask = entry.Remote.ConfirmsOnDevice || string.Equals(consent, RemoteConsent.Ask, StringComparison.Ordinal);
        return new(ask ? RemoteDecisionKind.Ask : RemoteDecisionKind.Run, entry, null);
    }

    /// <summary>
    /// STRWIN-0370 (<c>REMOTE-CONTROL</c> 0.20 rule 7): the live <c>remote.access</c> level (<c>no-access</c>,
    /// <c>ask</c>, <c>always</c>) for <paramref name="controllerId"/> on <paramref name="entry"/>.
    /// </summary>
    public static string AccessFor(RemoteControlSettings settings, string? controllerId, AppCommandEntry entry)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(entry);
        if (!settings.Listening || string.IsNullOrWhiteSpace(controllerId) || entry.Remote is null)
        {
            return AppCommandRemote.AccessNoAccess;
        }

        if (settings.GrantFor(controllerId)?.ConsentFor(entry.Risk) is not { } consent)
        {
            return AppCommandRemote.AccessNoAccess;
        }

        if (entry.Remote.ConfirmsOnDevice || string.Equals(consent, RemoteConsent.Ask, StringComparison.Ordinal))
        {
            return AppCommandRemote.AccessAsk;
        }

        return AppCommandRemote.AccessAlways;
    }
}
