using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0341 &amp; STRWIN-0370 (<c>REMOTE-CONTROL</c> 0.20 rules 7, 14, 25): the controller's window data.
/// C1 lists devices declaring <c>command-v1</c>; C2 reads a chosen device's remote verbs via <c>commands</c>
/// (with <c>commands --lang</c> when advertised) cached per <c>(deviceId, lang)</c>; C3 records what this
/// controller sent in memory, newest first.
/// </summary>
internal sealed class RemoteCommandController
{
    private const string CommandsVerb = "commands";

    // Every verb the target runs behind its cancellable countdown (rule 22), lock and screen off included.
    private static readonly HashSet<string> PowerCountdownVerbs = new(StringComparer.Ordinal)
    {
        "device lock",
        "device screen-off",
        "device sleep",
        "device hibernate",
        "device restart",
        "device shutdown"
    };

    /// <summary>One line of C3, in the T5 line shape with the target's <c>deviceName</c> in place of the controller's.</summary>
    internal sealed record SentCommand(DateTimeOffset At, string DeviceName, string Verb, string ActionCaption, string Outcome);

    /// <summary>A device's remote verbs, with the <c>cliVersion</c> and language they were read under.</summary>
    internal sealed record DeviceVerbs(string CliVersion, string LanguageTag, IReadOnlyList<AppCommandEntry> Commands);

    private sealed record CacheKey(string DeviceId, string LanguageTag);

    private readonly ExchangeSourceService _exchange;
    private readonly Func<AppLanguage> _currentLanguage;
    private readonly object _gate = new();
    private readonly List<SentCommand> _sent = [];
    private readonly Dictionary<CacheKey, DeviceVerbs> _verbCache = [];
    private readonly Dictionary<string, int> _activePowerCountdowns = new(StringComparer.Ordinal);

    internal RemoteCommandController(ExchangeSourceService exchange, Func<AppLanguage>? currentLanguage = null)
    {
        _exchange = exchange;
        _currentLanguage = currentLanguage ?? (() => LocalizationService.CurrentLanguage);
    }

    /// <summary>Raised after a command was sent and recorded in C3; a view marshals it to its own thread.</summary>
    internal event Action? Changed;

    /// <summary>Raised when a controller-initiated power countdown starts or finishes for a target device.</summary>
    internal event Action<string>? PowerCountdownChanged;

    /// <summary>C1: the devices of the account that take commands, sorted online-first and offline-last.</summary>
    internal IReadOnlyList<ExchangeDeviceRecord> Devices() =>
        RemoteControlPanelModel.SortDevicesForPicker(_exchange.CommandTargets());

    /// <summary>Whether this controller currently has an active power command waiting on <paramref name="deviceId"/>.</summary>
    internal bool HasActivePowerCountdown(string deviceId)
    {
        lock (_gate)
        {
            return _activePowerCountdowns.TryGetValue(deviceId, out var count) && count > 0;
        }
    }

    /// <summary>Clears cached remote verbs for <paramref name="deviceId"/> (e.g., after a <c>not-permitted</c> refusal).</summary>
    internal void InvalidateVerbs(string deviceId)
    {
        lock (_gate)
        {
            foreach (var key in _verbCache.Keys.Where(k => string.Equals(k.DeviceId, deviceId, StringComparison.Ordinal)).ToArray())
            {
                _verbCache.Remove(key);
            }
        }
    }

    /// <summary>
    /// C2: reads the chosen device's remote verbs, requesting <c>commands --lang &lt;tag&gt;</c> when the target's
    /// <c>commands</c> entry advertises <c>lang</c> and the UI language is not English. Cached per <c>(deviceId, lang)</c>.
    /// </summary>
    internal async Task<DeviceVerbs?> VerbsAsync(
        ExchangeDeviceRecord device, CancellationToken cancellationToken, bool forceRefresh = false)
    {
        var uiLang = InterfaceLanguages.For(_currentLanguage()).DictionaryCode;
        var cacheKey = new CacheKey(device.DeviceId, uiLang);
        if (!forceRefresh)
        {
            lock (_gate)
            {
                if (_verbCache.TryGetValue(cacheKey, out var cached))
                {
                    return cached;
                }
            }
        }

        var commands = AppCommandManifest.Embedded.Find(CommandsVerb);
        if (commands is null)
        {
            return null;
        }

        var outcome = await _exchange.SendCommandAsync(device.DeviceId, commands, new JsonObject(),
            RemoteCommandRequest.DefaultTtlSeconds, 0, cancellationToken).ConfigureAwait(false);
        if (outcome.Answer is not { Status: AppCommandStatus.Done } answer || answer.Data.ValueKind != JsonValueKind.Object)
        {
            // The target's own refusal is a sealed answer, so its reason is in the answer, as SendAsync reads it.
            var reason = outcome.Reason ?? outcome.Answer?.Reason ?? outcome.Answer?.Status ?? "failed";
            if (string.Equals(reason, RemoteCommandReason.NotPermitted, StringComparison.Ordinal))
            {
                InvalidateVerbs(device.DeviceId);
            }

            // A failed read is retried on every window activation: one line per device and reason, not one per retry.
            Record(device.DeviceName, commands.Name, commands.Summary, reason, replaceSame: true);
            return null;
        }

        AppCommandManifest manifest;
        try
        {
            // STRWIN-0342: a verb of a risk class this build does not know is left out, never offered unjudged.
            manifest = AppCommandManifest.ParseRemoteView(JsonSerializer.SerializeToUtf8Bytes(answer.Data));
        }
        catch (FormatException)
        {
            Record(device.DeviceName, commands.Name, commands.Summary, "schema");
            return null;
        }

        var localizedReadSucceeded = true;
        var effectiveLang = "en";
        var supportsLang = manifest.Find(CommandsVerb)?.FindArgument("lang") is not null;
        if (supportsLang && !string.Equals(uiLang, "en", StringComparison.OrdinalIgnoreCase))
        {
            localizedReadSucceeded = false;
            var localizedOutcome = await _exchange.SendCommandAsync(device.DeviceId, commands,
                new JsonObject { ["lang"] = uiLang }, RemoteCommandRequest.DefaultTtlSeconds, 0, cancellationToken)
                .ConfigureAwait(false);
            if (localizedOutcome.Answer is { Status: AppCommandStatus.Done } locAnswer && locAnswer.Data.ValueKind == JsonValueKind.Object)
            {
                try
                {
                    manifest = AppCommandManifest.ParseRemoteView(JsonSerializer.SerializeToUtf8Bytes(locAnswer.Data));
                    localizedReadSucceeded = true;
                    effectiveLang = uiLang;
                }
                catch (FormatException)
                {
                    // Keep the unlocalized manifest already read above, without caching it under uiLang.
                }
            }
        }

        var result = new DeviceVerbs(manifest.CliVersion, effectiveLang, manifest.Commands);
        lock (_gate)
        {
            if (localizedReadSucceeded)
            {
                _verbCache[cacheKey] = result;
            }
            else
            {
                _verbCache.Remove(cacheKey);
                _verbCache[new CacheKey(device.DeviceId, "en")] = result;
            }
        }

        return result;
    }

    /// <summary>
    /// C1: automatically probes <c>status</c>, <c>exchange status</c>, and <c>device status</c> when a device is picked,
    /// skipping any verb absent or marked <c>no-access</c> and never appending to C3.
    /// </summary>
    internal async Task<RemoteDeviceStateInfo> ProbeStateAsync(
        ExchangeDeviceRecord device, IReadOnlyList<AppCommandEntry> verbs, CancellationToken cancellationToken)
    {
        var byName = verbs.ToDictionary(entry => entry.Name, StringComparer.Ordinal);
        Task<JsonElement?> ProbeAsync(string verb)
        {
            if (!byName.TryGetValue(verb, out var entry)
                || string.Equals(entry.Remote?.Access, AppCommandRemote.AccessNoAccess, StringComparison.Ordinal))
            {
                return Task.FromResult<JsonElement?>(null);
            }

            return SendSilentProbeAsync(device.DeviceId, entry, cancellationToken);
        }

        var statusTask = ProbeAsync("status");
        var exchangeTask = ProbeAsync("exchange status");
        var deviceTask = ProbeAsync("device status");
        await Task.WhenAll(statusTask, exchangeTask, deviceTask).ConfigureAwait(false);
        return RemoteControlPanelModel.ParseStateProbe(statusTask.Result, exchangeTask.Result, deviceTask.Result);
    }

    private async Task<JsonElement?> SendSilentProbeAsync(
        string deviceId, AppCommandEntry entry, CancellationToken cancellationToken)
    {
        var outcome = await _exchange.SendCommandAsync(deviceId, entry, new JsonObject(),
            RemoteCommandRequest.DefaultTtlSeconds, 0, cancellationToken).ConfigureAwait(false);
        return outcome.Answer is { Status: AppCommandStatus.Done } answer
            && answer.Data.ValueKind == JsonValueKind.Object
            ? answer.Data
            : null;
    }

    /// <summary>
    /// W8: a verb of class <c>writes-user-data</c>, <c>leaves-machine</c>, <c>device-power</c> or
    /// <c>runs-code</c> asks the person on the controller before the request leaves.
    /// </summary>
    internal static bool RequiresConfirm(AppCommandEntry entry) =>
#if !STORE_BUILD
        entry.Risk == RemoteRiskClass.RunsCode || entry.Name == RemoteExec.Verb ||
#endif
        entry.Risk is RemoteRiskClass.WritesUserData or RemoteRiskClass.LeavesMachine or RemoteRiskClass.DevicePower;

    /// <summary>
    /// Sends one verb, updates active power-countdown state, invalidates cached verbs on <c>not-permitted</c>,
    /// and records the C3 sent entry using the controller's localized <paramref name="actionCaption"/>.
    /// </summary>
    internal async Task<ExchangeSourceService.ExchangeCommandOutcome> SendAsync(
        ExchangeDeviceRecord device, AppCommandEntry entry, string actionCaption, JsonObject args, int delaySeconds,
        CancellationToken cancellationToken)
    {
        var tracksPower = PowerCountdownVerbs.Contains(entry.Name);
        if (tracksPower)
        {
            AdjustPowerCountdown(device.DeviceId, +1);
        }

        try
        {
            var outcome = await _exchange.SendCommandAsync(device.DeviceId, entry, args,
                RemoteCommandRequest.DefaultTtlSeconds, delaySeconds, cancellationToken).ConfigureAwait(false);
            var answer = outcome.Answer;
            var outcomeToken = outcome.Reason ?? answer?.Reason ?? answer?.Status ?? "failed";
            if (string.Equals(outcomeToken, RemoteCommandReason.NotPermitted, StringComparison.Ordinal))
            {
                InvalidateVerbs(device.DeviceId);
            }

            if (string.Equals(entry.Name, "device power-cancel", StringComparison.Ordinal)
                && answer?.Data.ValueKind == JsonValueKind.Object
                && answer.Data.TryGetProperty("cancelled", out var cancelledProp)
                && cancelledProp.ValueKind == JsonValueKind.True)
            {
                ClearPowerCountdown(device.DeviceId);
            }

            Record(device.DeviceName, entry.Name, actionCaption, outcomeToken);
            return outcome;
        }
        finally
        {
            if (tracksPower)
            {
                AdjustPowerCountdown(device.DeviceId, -1);
            }
        }
    }

    /// <summary>C3: what was sent, newest first.</summary>
    internal IReadOnlyList<SentCommand> Sent
    {
        get
        {
            lock (_gate)
            {
                return _sent.ToArray();
            }
        }
    }

    private void AdjustPowerCountdown(string deviceId, int delta)
    {
        bool changed;
        lock (_gate)
        {
            _activePowerCountdowns.TryGetValue(deviceId, out var before);
            var after = Math.Max(0, before + delta);
            if (after == 0)
            {
                _activePowerCountdowns.Remove(deviceId);
            }
            else
            {
                _activePowerCountdowns[deviceId] = after;
            }

            changed = (before > 0) != (after > 0);
        }

        if (changed)
        {
            PowerCountdownChanged?.Invoke(deviceId);
        }
    }

    private void ClearPowerCountdown(string deviceId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _activePowerCountdowns.Remove(deviceId);
        }

        if (removed)
        {
            PowerCountdownChanged?.Invoke(deviceId);
        }
    }

    private void Record(string deviceName, string verb, string actionCaption, string outcome, bool replaceSame = false)
    {
        lock (_gate)
        {
            if (replaceSame)
            {
                _sent.RemoveAll(line => string.Equals(line.DeviceName, deviceName, StringComparison.Ordinal)
                    && string.Equals(line.Verb, verb, StringComparison.Ordinal)
                    && string.Equals(line.Outcome, outcome, StringComparison.Ordinal));
            }

            _sent.Insert(0, new SentCommand(DateTimeOffset.UtcNow, deviceName, verb, actionCaption, outcome));
            if (_sent.Count > 20)
            {
                _sent.RemoveAt(_sent.Count - 1);
            }
        }

        Changed?.Invoke();
    }
}
