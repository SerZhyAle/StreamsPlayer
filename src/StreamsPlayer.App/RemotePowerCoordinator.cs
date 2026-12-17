using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0341: the power guard of <c>REMOTE-CONTROL</c> rule 22 as 0.13 settles it. A power verb that passed the
/// grants and the consent runs only after a cancellable wait of <c>effectiveWait = max(15, delaySeconds)</c> seconds
/// (15 to 600), shown as WINDOW.md section 5b says. Every cancel path - the toast's <c>power-cancel</c> action,
/// out-of-band <c>device power-cancel</c> from any authenticated controller permitted <c>safe</c> (rule 12), or any
/// input of a person present at the device - holds throughout the wait and stops the action:
/// <c>refused</c>, exit 16, <c>power-cancelled</c>, nothing ran. No cancel within the window: rules 8 and 9 are
/// re-checked and the action runs, strictly non-forced (canon invariant 9).
/// </summary>
internal sealed class RemotePowerCoordinator
{
    private const int WmEndSession = 0x0016;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    /// <summary>The flush window between the accepted answer and the suspend call (rule 22: flush first).</summary>
    private static readonly TimeSpan SuspendFlushDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>Rule 22: the post-submission veto observation of <c>restart</c> and <c>shutdown</c>.</summary>
    private static readonly TimeSpan VetoObservation = TimeSpan.FromSeconds(15);

    private readonly Func<Window?> _mainWindow;
    private readonly CurrentLog? _log;
    private readonly object _gate = new();
    private RemotePowerWait? _pending;

    internal RemotePowerCoordinator(Func<Window?> mainWindow, CurrentLog? log)
    {
        _mainWindow = mainWindow;
        _log = log;
    }

    /// <summary>Rule 12: whether a power delay or countdown stands now - the one state out-of-band
    /// <c>device power-cancel</c> is admitted against. A countdown that has ended stands no more.</summary>
    internal bool PowerWaitStands
    {
        get
        {
            lock (_gate)
            {
                return _pending is { Committed: false };
            }
        }
    }

    /// <summary>
    /// Cancels the pending power wait. True when one stood and the pending action stops (the request it belongs to
    /// answers <c>refused</c>, exit 16, <c>power-cancelled</c>); false when nothing stands, a countdown that has ended
    /// included.
    /// </summary>
    internal bool CancelPending()
    {
        lock (_gate)
        {
            return _pending?.TryCancel() == true;
        }
    }

    /// <summary>
    /// Rule 22: the Windows session is ending. A restart or shutdown already asked of Windows is answered
    /// <c>accepted</c> at once, because the exit follows. True when that answer is owed to another device, so the
    /// caller lets it leave before it closes anything.
    /// </summary>
    internal bool NoteSessionEnding()
    {
        lock (_gate)
        {
            return _pending is { } wait && wait.NoteSessionEnd(ended: true) && wait.FromAnotherDevice;
        }
    }

    /// <summary>
    /// Runs one power verb through the wait and the OS action. <paramref name="stillPermitted"/> re-checks rules 8
    /// and 9 (the switch, the ticked controller, the <c>device-power</c> grant) immediately before the OS is
    /// invoked: a revocation mid-wait aborts the action <c>not-permitted</c> (refused, exit 12) and nothing runs.
    /// </summary>
    internal async Task<AppCommandResponse> RunAsync(
        string requestId, string verb, string action, string? controllerName, int delaySeconds,
        Func<bool> stillPermitted, CancellationToken cancellationToken)
    {
        var wait = new RemotePowerWait(fromAnotherDevice: controllerName is not null);
        lock (_gate)
        {
            if (_pending is not null)
            {
                // Rule 12: at most one power countdown stands at a time; a second request waits in its queue.
                return AppCommandResponse.Busy(requestId, AppCommandMessages.BusyPower);
            }

            _pending = wait;
        }

        try
        {
            var effectiveWait = RemoteCommandWaits.EffectiveWait(delaySeconds);
            var controller = string.IsNullOrWhiteSpace(controllerName)
                ? LocalizationService.Get("ProductName") : controllerName;
            if (!ShowCountdown(wait, effectiveWait, controller, action))
            {
                // A wait nobody can see is a wait nobody can stop (section 5b), and nobody cancelled this one.
                return AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed,
                    AppCommandMessages.PowerNotShown(action));
            }

            if (!await CountdownAsync(wait, effectiveWait, controller, action, cancellationToken).ConfigureAwait(false)
                || !wait.TryCommit())
            {
                return RemoteCommandAnswer.PowerCancelled(requestId);
            }

            // Rule 12: from here nothing stops the action, so the toast and its Cancel button go.
            AppToast.HidePower();

            if (!stillPermitted())
            {
                // A revocation mid-wait: nothing ran and the refusal says why (rule 12, R10b's power twin).
                return RemoteCommandAnswer.NotPermitted(requestId);
            }

            return verb switch
            {
                AppDeviceCommands.LockVerb => AppDeviceInterop.Lock()
                    ? AppCommandResponse.Done(requestId, AppCommandMessages.PowerDone(action))
                    : PowerFailed(requestId, action),
                AppDeviceCommands.ScreenOffVerb => AppDeviceInterop.SetMonitorPower(on: false)
                    ? AppCommandResponse.Done(requestId, AppCommandMessages.PowerDone(action))
                    : PowerFailed(requestId, action),
                AppDeviceCommands.SleepVerb or AppDeviceCommands.HibernateVerb => await SuspendAsync(
                    requestId, verb == AppDeviceCommands.HibernateVerb, action, cancellationToken).ConfigureAwait(false),
                _ => await ShutdownAsync(wait, requestId, verb == AppDeviceCommands.RestartVerb, action,
                    cancellationToken).ConfigureAwait(false)
            };
        }
        finally
        {
            lock (_gate)
            {
                _pending = null;
            }

            AppToast.HidePower();
        }
    }

    private static bool ShowCountdown(RemotePowerWait wait, int remaining, string controller, string action) =>
        AppToast.ShowPowerCountdown(
            LocalizationService.Format("RemotePowerTitle", controller, action),
            LocalizationService.Format("RemotePowerCountdown", remaining),
            () => wait.TryCancel());

    /// <summary>
    /// The wait itself, its first countdown already on the screen. False when it was cancelled (the toast button, an
    /// out-of-band cancel, or a person present at the device); true when the full <paramref name="effectiveWait"/>
    /// passed with no cancel.
    /// </summary>
    private async Task<bool> CountdownAsync(RemotePowerWait wait, int effectiveWait, string controller, string action,
        CancellationToken cancellationToken)
    {
        var inputSession = AppDeviceInterop.StartPowerInputSession();
        for (var remaining = effectiveWait; remaining > 0 && !wait.Cancelled; remaining--)
        {
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            if (wait.Cancelled)
            {
                return false;
            }

            // Any genuine input of a person present at the device stops the action (rule 22); synthetic media keys
            // sent by device media-control are excluded via PowerInputGuard (STRWIN-0382 S05-18).
            if (AppDeviceInterop.HasGenuinePowerInput(inputSession))
            {
                return false;
            }

            if (remaining > 1)
            {
                ShowCountdown(wait, remaining - 1, controller, action);
            }
        }

        return !wait.Cancelled;
    }

    /// <summary>Rule 22: verify capability first, flush <c>accepted</c>, then suspend - never forced.</summary>
    private async Task<AppCommandResponse> SuspendAsync(string requestId, bool hibernate, string action,
        CancellationToken cancellationToken)
    {
        if (!AppDeviceInterop.CanSuspend(hibernate))
        {
            return PowerFailed(requestId, action);
        }

        var accepted = AppCommandResponse.Done(requestId, AppCommandMessages.PowerAccepted(action))
            with { Status = AppCommandStatus.Accepted };
        // The accepted answer is flushed to the controller before the machine suspends; the OS call rides its own
        // task behind that flush, so the sealed answer leaves while the process still can.
        _ = Task.Run(async () =>
        {
            await Task.Delay(SuspendFlushDelay, CancellationToken.None).ConfigureAwait(false);
            if (!AppDeviceInterop.Suspend(hibernate))
            {
                _log?.Event("POWER", $"suspend={hibernate}", "outcome=refused");
            }
        }, CancellationToken.None);
        return accepted;
    }

    /// <summary>
    /// Rule 22: submit non-forced, then observe up to 15 seconds - the session ending (<see cref="NoteSessionEnding"/>,
    /// which is what this program is told first, or <c>WM_ENDSESSION</c> with <c>wParam = TRUE</c>) flushes a
    /// best-effort <c>accepted</c> before exit (never <c>done</c>); a veto (<c>FALSE</c>) or silence while this process
    /// is still alive answers <c>failed</c> and leaves every application running.
    /// </summary>
    private async Task<AppCommandResponse> ShutdownAsync(RemotePowerWait wait, string requestId, bool restart,
        string action, CancellationToken cancellationToken)
    {
        // Listening starts before the request, so neither Windows' message nor the session-ending call goes unheard.
        var sessionEnd = wait.SessionEnd();
        HwndSource? source = null;
        HwndSourceHook? hook = null;
        var window = _mainWindow();
        try
        {
            if (window is not null)
            {
                // The window, its handle and its hook belong to the UI thread; the countdown left this on the pool. The
                // hook stands before the request, so the answer of Windows cannot come before somebody listens.
                await window.Dispatcher.InvokeAsync(() =>
                {
                    var handle = new WindowInteropHelper(window).Handle;
                    source = HwndSource.FromHwnd(handle);
                    if (source is not null)
                    {
                        hook = (IntPtr hwnd, int message, IntPtr word, IntPtr number, ref bool handled) =>
                        {
                            if (message == WmEndSession && hwnd == handle)
                            {
                                wait.NoteSessionEnd(word != IntPtr.Zero);
                                handled = false;
                            }

                            return IntPtr.Zero;
                        };
                        source.AddHook(hook);
                    }
                }).Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!AppDeviceInterop.RequestShutdown(restart))
            {
                return PowerFailed(requestId, action);
            }

            var observed = await sessionEnd.WaitAsync(VetoObservation, cancellationToken).ConfigureAwait(false);
            // A vetoed shutdown (a later application said no): nothing ended, and the honest answer is failed.
            return observed
                ? AppCommandResponse.Done(requestId, AppCommandMessages.PowerAccepted(action))
                    with { Status = AppCommandStatus.Accepted }
                : PowerFailed(requestId, action);
        }
        catch (TimeoutException)
        {
            // 15 seconds alive with no WM_ENDSESSION: an earlier application vetoed before Windows reached this one.
            return PowerFailed(requestId, action);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        finally
        {
            if (window is not null && source is not null && hook is not null)
            {
                // Not awaited: the session may be ending, and the answer must leave before the window thread is free.
                _ = window.Dispatcher.BeginInvoke(() => source.RemoveHook(hook));
            }
        }
    }

    private static AppCommandResponse PowerFailed(string requestId, string action) =>
        AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed,
            AppCommandMessages.PowerFailed(action));
}
