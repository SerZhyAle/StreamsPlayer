using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0303: the target side of <c>REMOTE-CONTROL</c> 0.4. Requests are handled one at a time, in the order they
/// arrived (rule 12): the ring answers a repeat, the time window refuses a late one, the policy of rules 8 to 10 decides,
/// the person is asked when the grant says so, the verb runs through the same dispatcher a local caller reaches, the
/// ring is written before the answer leaves, and every request that opened gets one log line (rule 11).
/// </summary>
internal sealed partial class RemoteCommandTarget
{
    /// <summary>Rule 10: the person has 60 seconds to accept; silence is <c>declined</c>.</summary>
    internal static readonly TimeSpan ConsentWindow = TimeSpan.FromSeconds(60);

    private readonly RemoteControlStore _store;
    private readonly ExchangeSourceService _exchange;
    private readonly Func<AppCommandRequest, CancellationToken, Task<AppCommandResponse>> _execute;
    private readonly RemotePowerCoordinator? _power;
    private readonly CurrentLog? _log;
    private readonly Channel<RemoteCommandInbound> _queue = Channel.CreateUnbounded<RemoteCommandInbound>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly SemaphoreSlim _settingsGate = new(1, 1);
    private readonly SemaphoreSlim _ringGate = new(1, 1);
    private readonly SemaphoreSlim _logWriteGate = new(1, 1);
    private static readonly TimeSpan UnverifiedLogSaveInterval = TimeSpan.FromSeconds(5);
    private const int UnverifiedImmediateBurstLimit = 5;
    private RemoteCommandRing _ring = new();
    private readonly object _logGate = new();
    private RemoteCommandLog _commandLog = new();
    private DateTimeOffset _lastUnverifiedSave = DateTimeOffset.MinValue;
    private int _unverifiedSavesInWindow;
    private CancellationToken _stoppingToken = CancellationToken.None;

    internal RemoteCommandTarget(string dataDirectory, ExchangeSourceService exchange,
        Func<AppCommandRequest, CancellationToken, Task<AppCommandResponse>> execute, RemotePowerCoordinator? power,
        CurrentLog? log)
    {
        _store = new RemoteControlStore(dataDirectory);
        _exchange = exchange;
        _execute = execute;
        _power = power;
        _log = log;
    }

    /// <summary>The person's switch and grants as last loaded or saved. Off until the document says otherwise.</summary>
    private volatile RemoteControlSettings _settings = RemoteControlSettings.Off;
    internal RemoteControlSettings Settings => _settings;

    /// <summary>
    /// Displays the shared question on this device. A missing presentation hook declines it (rule 10).
    /// </summary>
    internal Action<RemoteConsentQuestion>? ShowConsent { get; set; }

    /// <summary>STRWIN-0359 / rule 8: one-time prompt when a new device joins while listening is on.</summary>
    internal Action<ExchangeDeviceRecord>? ShowNewDeviceOffer { get; set; }

    /// <summary>True when a request was refused with <c>not-permitted</c> while listening is off and the refusal opt-in has not been asked yet.</summary>
    internal bool HasRefusedWhileOff { get; private set; }

    /// <summary>Raised after a log line is added, on the worker; a view marshals it to its own thread.</summary>
    internal event Action? LogChanged;

    internal IReadOnlyList<RemoteCommandLogEntry> LatestLog(int count)
    {
        lock (_logGate)
        {
            return _commandLog.Latest(count);
        }
    }

    /// <summary>Loads the three documents, then starts taking requests. Requests that arrive before that wait in the queue.</summary>
    internal async Task StartAsync(CancellationToken cancellationToken)
    {
        _stoppingToken = cancellationToken;
        _exchange.CommandRequested += OnCommandRequested;
        await _settingsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var (loaded, migrated) = await _store
                .LoadSettingsWithMigrationAsync(AppCommandManifest.Embedded, cancellationToken)
                .ConfigureAwait(false);
            if (migrated)
            {
                await _store.SaveSettingsAsync(loaded, cancellationToken).ConfigureAwait(false);
            }

            _settings = loaded;
            _ring = await _store.LoadRingAsync(cancellationToken).ConfigureAwait(false);
            var log = await _store.LoadLogAsync(cancellationToken).ConfigureAwait(false);
            lock (_logGate)
            {
                _commandLog = log;
            }

            HasRefusedWhileOff = !_settings.Listening
                && !_settings.RefusalOfferAsked
                && log.Latest(20).Any(entry => string.Equals(entry.Outcome, RemoteCommandReason.NotPermitted, StringComparison.Ordinal));
        }
        finally
        {
            _settingsGate.Release();
        }

        _exchange.DirectoryChanged += OnDirectoryChanged;
        _exchange.Changed += OnExchangeChanged;
        cancellationToken.Register(StopFollowing);
        OnExchangeChanged();
        LogChanged?.Invoke();
        _ = Task.Run(() => DrainAsync(cancellationToken), CancellationToken.None);
    }

    /// <summary>
    /// The person's own act in this program (rule 8) - the only path that turns the switch on or adds a grant - and the
    /// drop of rule 9. <paramref name="change"/> is applied to the settings held at the moment of the save, under one
    /// gate, so two changes never overwrite each other. False when the document could not be written: nothing changed.
    /// </summary>
    internal async Task<bool> UpdateSettingsAsync(Func<RemoteControlSettings, RemoteControlSettings> change, string cause)
    {
        await _settingsGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var settings = change(Settings);
            if (ReferenceEquals(settings, Settings))
            {
                return true;
            }

            if (!await _store.SaveSettingsAsync(settings).ConfigureAwait(false))
            {
                return false;
            }

            _settings = settings;
            if (settings.Listening || settings.RefusalOfferAsked)
            {
                HasRefusedWhileOff = false;
            }

            OnExchangeChanged();
            _log?.Event("REMOTE LISTENING", $"on={settings.Listening}", $"controllers={settings.Grants.Count}", $"cause={cause}");
            return true;
        }
        finally
        {
            _settingsGate.Release();
        }
    }

    private async Task DrainAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var inbound in _queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await HandleAsync(inbound, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // One request's failure never stops the queue; the controller's wait ends it (timeout).
                    _log?.Error("Remote command failed", exception);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The application is closing.
        }
    }

    /// <summary>
    /// STRWIN-0341 / rule 12: the one narrow exception to the queue. While a power wait stands, an opened
    /// <c>device power-cancel</c> is admitted out of band instead of waiting behind the pending power request;
    /// every other request - and a cancel with no wait standing - takes its turn in arrival order.
    /// </summary>
    private void OnCommandRequested(RemoteCommandInbound inbound)
    {
        if (inbound.Opened && _power is { } power && power.PowerWaitStands
            && RemoteCommandRequest.TryParse(inbound.Payload, inbound.RequestId, out _) is { Verb: AppDeviceCommands.PowerCancelVerb })
        {
            _ = Task.Run(() => HandleOutOfBandCancelAsync(inbound, _stoppingToken), CancellationToken.None);
            return;
        }

        _queue.Writer.TryWrite(inbound);
    }

    /// <summary>
    /// STRWIN-0341 / rule 12: an out-of-band <c>device power-cancel</c>. Every rule of the queue path is checked
    /// here too - box opening, the ring, the time window, the switch, the ticked controller with <c>safe</c>,
    /// consent - and a replay answers with its stored ring answer. The verb itself never reaches the UI-thread
    /// dispatcher: it only cancels, and a modal that would answer another verb <c>busy</c> cannot block a cancel
    /// (rule 22's cancel paths hold throughout the wait).
    /// </summary>
    private async Task HandleOutOfBandCancelAsync(RemoteCommandInbound inbound, CancellationToken cancellationToken)
    {
        try
        {
            await HandleCancelInBandAsync(inbound, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The controller's wait ends it (timeout); one request's failure never stops the queue.
            _log?.Error("Remote power cancel failed", exception);
        }
    }

    private async Task HandleCancelInBandAsync(RemoteCommandInbound inbound, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        await PruneRingAsync(now, cancellationToken).ConfigureAwait(false);

        var controllerName = Settings.GrantFor(inbound.ControllerId)?.DeviceName ?? string.Empty;
        if (RemoteCommandRequest.TryParse(inbound.Payload!, inbound.RequestId, out var malformed) is not { } request)
        {
            await FinishAsync(inbound, controllerName, null, string.Empty, malformed!, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        var arguments = RemoteCommandLog.LoggedArguments(request.Verb, request.Args, keepCommandValue: false);

        var stored = await RingAnswerAsync(inbound.ControllerId, inbound.RequestId).ConfigureAwait(false);
        if (stored is not null)
        {
            // Rule 12: a replayed cancel returns its stored ring answer and cancels nothing.
            await inbound.ReplyAsync(Encoding.UTF8.GetBytes(stored)).ConfigureAwait(false);
            await AddLogAsync(new RemoteCommandLogEntry(now, controllerName, inbound.ControllerId, true, request.Verb,
                string.Empty, RemoteCommandLog.Repeated, 0, arguments), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (RemoteCommandWindow.IsExpired(request.IssuedAt, request.TtlSeconds, now))
        {
            await FinishAsync(inbound, controllerName, request, string.Empty, RemoteCommandAnswer.Expired(inbound.RequestId),
                arguments, cancellationToken, recordInRing: false).ConfigureAwait(false);
            return;
        }

        if (_ring.IsAtEntryBound)
        {
            await inbound.ReplyAsync(RemoteCommandAnswer.Serialize(AppCommandResponse.Busy(inbound.RequestId,
                RemoteCommandMessages.RingFull))).ConfigureAwait(false);
            await AddLogAsync(new RemoteCommandLogEntry(now, controllerName, inbound.ControllerId, true, request.Verb,
                string.Empty, AppCommandStatus.Busy, AppCommandExit.Resources, arguments),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (Settings.Listening && !IsController(inbound.ControllerId))
        {
            await FinishAsync(inbound, controllerName, request, string.Empty, RemoteCommandAnswer.NotPermitted(inbound.RequestId),
                arguments, cancellationToken).ConfigureAwait(false);
            return;
        }

        var decision = RemoteControlPolicy.Decide(inbound.RequestId, Settings, inbound.ControllerId, request.Verb,
            AppRemoteSurface.Manifest);
        if (decision.Kind == RemoteDecisionKind.Refuse)
        {
            await FinishAsync(inbound, controllerName, request, decision.Entry?.Risk ?? string.Empty, decision.Refusal!,
                arguments, cancellationToken).ConfigureAwait(false);
            return;
        }

        var (words, unfit) = ReadWords(decision.Entry!, request.Args, inbound.RequestId);
        if (words is null)
        {
            await FinishAsync(inbound, controllerName, request, decision.Entry!.Risk, unfit!, arguments, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (decision.Kind == RemoteDecisionKind.Ask)
        {
            var question = new RemoteConsentQuestion(controllerName, decision.Entry!, words, DateTimeOffset.UtcNow + ConsentWindow);
            if (!await AskAsync(question, cancellationToken).ConfigureAwait(false))
            {
                await FinishAsync(inbound, controllerName, request, decision.Entry!.Risk, RemoteCommandAnswer.Declined(inbound.RequestId),
                    arguments, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!IsController(inbound.ControllerId)
                || RemoteControlPolicy.Decide(inbound.RequestId, Settings, inbound.ControllerId, request.Verb,
                    AppRemoteSurface.Manifest).Kind == RemoteDecisionKind.Refuse)
            {
                await FinishAsync(inbound, controllerName, request, decision.Entry!.Risk, RemoteCommandAnswer.NotPermitted(inbound.RequestId),
                    arguments, cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        // The cancel itself: a wait that ended between the admission and this line answers `false` honestly.
        var cancelled = _power?.CancelPending() == true;
        var response = AppCommandResponse.Done(inbound.RequestId, cancelled
            ? "The pending power action was stopped." : "No power action was waiting.",
            new System.Text.Json.Nodes.JsonObject { ["cancelled"] = cancelled });
        await FinishAsync(inbound, controllerName, request, decision.Entry!.Risk, response, arguments, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Rule 12's ring, pruned under the gate the out-of-band cancel and the queue share.</summary>
    private async Task PruneRingAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await _ringGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_ring.Prune(now))
            {
                await _store.SaveRingAsync(_ring, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ringGate.Release();
        }
    }

    /// <summary>The stored answer of a replayed request, read under the ring gate; null when this one was never handled.</summary>
    private async Task<string?> RingAnswerAsync(string controllerId, string requestId)
    {
        await _ringGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            return _ring.AnswerOf(controllerId, requestId);
        }
        finally
        {
            _ringGate.Release();
        }
    }

    /// <summary>
    /// The words of a request the policy let through, or the <c>bad-argument</c> answer - a member the entry does not take,
    /// a value outside the verb's own bound or a path another device may not name. Judged before anybody is asked.
    /// </summary>
    private static (IReadOnlyList<string>? Words, AppCommandResponse? Refusal) ReadWords(
        AppCommandEntry entry, JsonElement args, string requestId)
    {
        var words = RemoteCommandArguments.ToWords(entry, args, requestId, out var badArgument);
        if (words is null)
        {
            return (null, badArgument);
        }

        var unfit = RemoteCommandArguments.Refusal(requestId, entry, words, AppRemoteSurface.Manifest);
        return unfit is null ? (words, null) : (null, unfit);
    }

    /// <summary>
    /// STRWIN-0341 / rule 22, STRWIN-0342, STRWIN-0369: the gate re-checked immediately before a power verb invokes the
    /// OS, and before and while a terminal command runs - the switch, the eligible controller and the granted command
    /// level as they stand at that moment.
    /// </summary>
    private Func<bool>? StillPermittedFor(string controllerId, AppCommandEntry entry) =>
        IsRechecked(entry.Risk)
            ? () => Settings.Listening
                && IsController(controllerId)
                && !string.Equals(RemoteControlPolicy.AccessFor(Settings, controllerId, entry, AppRemoteSurface.Manifest),
                    AppCommandRemote.AccessNoAccess, StringComparison.Ordinal)
            : null;

    private static bool IsRechecked(string riskClass) =>
#if !STORE_BUILD
        riskClass == RemoteRiskClass.RunsCode ||
#endif
        riskClass == RemoteRiskClass.DevicePower;

    private async Task HandleAsync(RemoteCommandInbound inbound, CancellationToken cancellationToken)
    {
        if (!inbound.Opened)
        {
            // Rule 4: no answer, and the routing id is logged as unverified.
            await AddLogAsync(new RemoteCommandLogEntry(DateTimeOffset.UtcNow, string.Empty, inbound.ControllerId, false,
                string.Empty, string.Empty, RemoteCommandLog.SealedFailed, 0, []), cancellationToken).ConfigureAwait(false);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        await PruneRingAsync(now, cancellationToken).ConfigureAwait(false);

        var controllerName = Settings.GrantFor(inbound.ControllerId)?.DeviceName ?? string.Empty;
        var request = RemoteCommandRequest.TryParse(inbound.Payload, inbound.RequestId, out var malformed);
        if (request is null)
        {
            await FinishAsync(inbound, controllerName, null, string.Empty, malformed!, null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var redactedArguments = RemoteCommandLog.LoggedArguments(request.Verb, request.Args, keepCommandValue: false);
        if (await RingAnswerAsync(inbound.ControllerId, inbound.RequestId).ConfigureAwait(false) is { } stored)
        {
            // Rule 12: answered again with the stored answer, never run again.
            await inbound.ReplyAsync(Encoding.UTF8.GetBytes(stored)).ConfigureAwait(false);
            await AddLogAsync(new RemoteCommandLogEntry(now, controllerName, inbound.ControllerId, true, request.Verb,
                string.Empty, RemoteCommandLog.Repeated, 0, redactedArguments), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (RemoteCommandWindow.IsExpired(request.IssuedAt, request.TtlSeconds, now))
        {
            await FinishAsync(inbound, controllerName, request, string.Empty, RemoteCommandAnswer.Expired(inbound.RequestId),
                redactedArguments, cancellationToken, recordInRing: false).ConfigureAwait(false);
            return;
        }

        if (_ring.IsFull)
        {
            // Not recorded: dropping an entry early could let a repeat run twice; refusing loses nothing.
            await inbound.ReplyAsync(RemoteCommandAnswer.Serialize(AppCommandResponse.Busy(inbound.RequestId,
                RemoteCommandMessages.RingFull))).ConfigureAwait(false);
            await AddLogAsync(new RemoteCommandLogEntry(now, controllerName, inbound.ControllerId, true, request.Verb,
                string.Empty, AppCommandStatus.Busy, AppCommandExit.Resources, redactedArguments),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (Settings.Listening && !IsController(inbound.ControllerId))
        {
            await FinishAsync(inbound, controllerName, request, string.Empty, RemoteCommandAnswer.NotPermitted(inbound.RequestId),
                redactedArguments, cancellationToken).ConfigureAwait(false);
            return;
        }

        var decision = RemoteControlPolicy.Decide(inbound.RequestId, Settings, inbound.ControllerId, request.Verb,
            AppRemoteSurface.Manifest);
        var riskClass = decision.Entry?.Risk ?? string.Empty;
        if (decision.Kind == RemoteDecisionKind.Refuse)
        {
            await FinishAsync(inbound, controllerName, request, riskClass, decision.Refusal!, redactedArguments, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var entry = decision.Entry!;
        var (words, unfit) = ReadWords(entry, request.Args, inbound.RequestId);
        if (words is null)
        {
            await FinishAsync(inbound, controllerName, request, riskClass, unfit!, redactedArguments, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var arguments = RemoteCommandLog.LoggedArguments(request.Verb, request.Args, keepCommandValue: true);
        if (decision.Kind == RemoteDecisionKind.Ask)
        {
            var question = new RemoteConsentQuestion(controllerName, entry, words, DateTimeOffset.UtcNow + ConsentWindow);
            if (!await AskAsync(question, cancellationToken).ConfigureAwait(false))
            {
                await FinishAsync(inbound, controllerName, request, riskClass, RemoteCommandAnswer.Declined(inbound.RequestId),
                    arguments, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!IsController(inbound.ControllerId) ||
                RemoteControlPolicy.Decide(inbound.RequestId, Settings, inbound.ControllerId, request.Verb,
                    AppRemoteSurface.Manifest).Kind == RemoteDecisionKind.Refuse)
            {
                await FinishAsync(inbound, controllerName, request, riskClass, RemoteCommandAnswer.NotPermitted(inbound.RequestId),
                    redactedArguments, cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        // Rule 12 across a restart: the ring holds the request before it runs, so a verb that ends this process
        // (quit) is never run a second time by a repeated box.
        var keepUntil = RemoteCommandWindow.KeepUntil(request.IssuedAt, request.TtlSeconds);
        var acceptedPlaceholder = Encoding.UTF8.GetString(RemoteCommandAnswer.Serialize(
            new AppCommandResponse(inbound.RequestId, AppCommandStatus.Accepted, AppCommandExit.Done,
                "The command was accepted; its outcome was not recorded.")));
        bool onDisk;
        await _ringGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _ring.Record(inbound.ControllerId, inbound.RequestId, keepUntil, acceptedPlaceholder);
            onDisk = await _store.SaveRingAsync(_ring, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ringGate.Release();
        }

        if (!onDisk)
        {
            _log?.Event("REMOTE RING", "saved=False", $"verb={entry.Name.Replace(' ', '-')}");
            if (RemoteRiskClass.NeedsRingOnDisk(entry.Risk, entry.Name))
            {
                await FinishAsync(inbound, controllerName, request, riskClass,
                    AppCommandResponse.Failed(inbound.RequestId, AppCommandReason.IoError, AppCommandExit.Io,
                        "The command was not run: its record could not be written to disk."),
                    redactedArguments, cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        var command = new AppCommandRequest(entry.Name, words, inbound.RequestId)
        {
            Origin = RemoteOrigin,
            RemoteController = controllerName,
            RemoteControllerId = inbound.ControllerId,
            RemoteStillPermitted = StillPermittedFor(inbound.ControllerId, entry)
        };
        AppCommandResponse response;
        try
        {
            response = await _execute(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _log?.Error("Remote command failed", exception);
            response = AppCommandResponse.Failed(inbound.RequestId, AppCommandReason.Error, AppCommandExit.Failed,
                AppCommandMessages.Failed);
        }

        await FinishAsync(inbound, controllerName, request, riskClass, response, arguments, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The <c>origin</c> of a request that came from another device; the local log line names it.</summary>
    internal const string RemoteOrigin = "remote";

    /// <summary>Records the answer in the ring (when the request was read), replies, and writes the log line.</summary>
    private async Task FinishAsync(RemoteCommandInbound inbound, string controllerName, RemoteCommandRequest? request,
        string riskClass, AppCommandResponse response, IReadOnlyList<string>? arguments, CancellationToken cancellationToken,
        bool recordInRing = true)
    {
        var answer = RemoteCommandAnswer.Serialize(response with { RequestId = inbound.RequestId });
        if (request is not null && recordInRing)
        {
            await _ringGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                _ring.Record(inbound.ControllerId, inbound.RequestId, RemoteCommandWindow.KeepUntil(request.IssuedAt, request.TtlSeconds),
                    Encoding.UTF8.GetString(answer));
                await _store.SaveRingAsync(_ring, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _ringGate.Release();
            }
        }

        await inbound.ReplyAsync(answer).ConfigureAwait(false);
        await AddLogAsync(new RemoteCommandLogEntry(DateTimeOffset.UtcNow, controllerName, inbound.ControllerId, true,
            request?.Verb ?? string.Empty, riskClass, response.Reason ?? response.Status, response.ExitCode,
            arguments ?? []), cancellationToken).ConfigureAwait(false);
        if (!Settings.Listening
            && !Settings.RefusalOfferAsked
            && string.Equals(response.Reason, RemoteCommandReason.NotPermitted, StringComparison.Ordinal))
        {
            HasRefusedWhileOff = true;
            PresentationChanged?.Invoke();
        }
    }

    private async Task AddLogAsync(RemoteCommandLogEntry entry, CancellationToken cancellationToken)
    {
        // The queue's writer and the out-of-band cancel are two tasks: one line is added and saved at a time.
        await _logWriteGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        bool shouldPersist;
        try
        {
            bool addedNew;
            lock (_logGate)
            {
                addedNew = _commandLog.Record(entry);
            }

            var now = DateTimeOffset.UtcNow;
            if (entry.Verified)
            {
                shouldPersist = true;
            }
            else
            {
                if (now - _lastUnverifiedSave >= UnverifiedLogSaveInterval)
                {
                    _unverifiedSavesInWindow = 0;
                }

                shouldPersist = (addedNew && _unverifiedSavesInWindow < UnverifiedImmediateBurstLimit)
                    || now - _lastUnverifiedSave >= UnverifiedLogSaveInterval;
                if (shouldPersist)
                {
                    _lastUnverifiedSave = now;
                    _unverifiedSavesInWindow++;
                }
            }

            if (shouldPersist)
            {
                _log?.Event("REMOTE COMMAND",
                    $"verb={(entry.Verb.Length > 0 ? entry.Verb.Replace(' ', '-') : "none")}",
                    $"class={(entry.RiskClass.Length > 0 ? entry.RiskClass : "none")}",
                    $"outcome={entry.Outcome}",
                    $"exit={entry.Exit}",
                    $"verified={entry.Verified}",
                    $"args={entry.Arguments.Count}");
                await _store.SaveLogAsync(_commandLog, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _logWriteGate.Release();
        }

        if (shouldPersist)
        {
            LogChanged?.Invoke();
        }
    }
}
