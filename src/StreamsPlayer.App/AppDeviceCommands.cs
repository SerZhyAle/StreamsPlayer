using System.Globalization;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0341: the Windows <c>device *</c> verbs of <c>REMOTE-CONTROL</c> rule 19 - one OS action per verb, through
/// the platform's own API, never a shell, a script, a path to an executable or controller-written code (rule 6).
/// The verbs the platform cannot run are omitted from the manifest altogether (rule 20): <c>flashlight</c> and
/// <c>dnd-set</c> on Windows. The power verbs wait behind <see cref="RemotePowerCoordinator"/> (rule 22). The two verbs
/// of rules 26 and 27 (STRWIN-0342) live apart: the screen capture needs the person's folder choice
/// (<see cref="AppScreenCapture"/>), and the terminal runner is absent from the Store build.
/// </summary>
internal static class AppDeviceCommands
{
    public const string StatusVerb = "device status";
    public const string VolumeGetVerb = "device volume-get";
    public const string VolumeSetVerb = "device volume-set";
    public const string MediaControlVerb = "device media-control";
    public const string LockVerb = "device lock";
    public const string ScreenOffVerb = "device screen-off";
    public const string KeepAwakeVerb = "device keep-awake";
    public const string BrightnessVerb = "device brightness-set";
    public const string NotifyVerb = "device notify";
    public const string RingVerb = "device ring";
    public const string SleepVerb = "device sleep";
    public const string HibernateVerb = "device hibernate";
    public const string PowerCancelVerb = "device power-cancel";
    public const string RestartVerb = "device restart";
    public const string ShutdownVerb = "device shutdown";
    public const string ScreenshotVerb = "device screenshot";

    private static System.Windows.Threading.DispatcherTimer? _keepAwakeTimer;
    private static System.Threading.CancellationTokenSource? _ring;

    /// <summary>How long <c>device ring</c> chimes without <c>--seconds</c> - the default its manifest entry states.</summary>
    internal const int DefaultRingSeconds = 5;

    /// <summary>Whether the verb waits out a cancellable power countdown before it acts (rule 22).</summary>
    internal static bool IsPowerVerb(string verb) =>
        verb.ToLowerInvariant() is LockVerb or ScreenOffVerb or SleepVerb or HibernateVerb or RestartVerb or ShutdownVerb;

    /// <summary>The English action words of a power verb, for the countdown, the log and the answers' messages.</summary>
    internal static string ActionOf(string verb) => verb switch
    {
        LockVerb => "lock the screen",
        ScreenOffVerb => "turn the screen off",
        SleepVerb => "sleep",
        HibernateVerb => "hibernate",
        RestartVerb => "restart",
        ShutdownVerb => "shut down",
        _ => verb
    };

    /// <summary>
    /// Runs one <c>device *</c> verb. Everything a verb needs is local to this machine; a value outside its bound is
    /// <c>bad-argument</c> and nothing runs (an unknown member of a request is never ignored, section 3).
    /// </summary>
    internal static async Task<AppCommandResponse> RunAsync(string verb, string requestId, AppCommandParse parse,
        AppCommandRequest request, RemotePowerCoordinator? power, CancellationToken cancellationToken)
    {
        switch (verb)
        {
            case StatusVerb:
                return Status(requestId);
            case VolumeGetVerb:
                return VolumeGet(requestId);
            case VolumeSetVerb:
                return VolumeSet(requestId, parse);
            case MediaControlVerb:
                return MediaControl(requestId, parse);
            case LockVerb:
            case ScreenOffVerb:
            case SleepVerb:
            case HibernateVerb:
            case RestartVerb:
            case ShutdownVerb:
                return await Power(requestId, verb, parse, request, power, cancellationToken).ConfigureAwait(false);
            case KeepAwakeVerb:
                return KeepAwake(requestId, parse);
            case BrightnessVerb:
                return await BrightnessAsync(requestId, parse, cancellationToken).ConfigureAwait(false);
            case NotifyVerb:
                return Notify(requestId, parse);
            case RingVerb:
                return Ring(requestId, parse);
            case PowerCancelVerb:
                return PowerCancel(requestId, power);
            default:
                return AppCommandResponse.Refused(requestId, AppCommandReason.UnknownVerb, AppCommandExit.Usage,
                    AppCommandMessages.UnknownVerb(verb));
        }
    }

    private static AppCommandResponse Status(string requestId)
    {
        var volume = AppDeviceVolume.Master();
        var power = AppDeviceInterop.ReadPowerStatus();
        var data = new JsonObject
        {
            ["batteryPercent"] = power.BatteryPercent,
            ["onExternalPower"] = power.OnExternalPower,
            ["uptimeSeconds"] = AppDeviceInterop.UptimeSeconds(),
            ["idleSeconds"] = (long)(AppDeviceInterop.IdleMilliseconds() / 1000),
            ["locked"] = AppDeviceInterop.IsWorkstationLocked(),
            ["screenOn"] = !AppDeviceInterop.ScreensaverRunning(),
            ["volume"] = volume?.Level,
            ["muted"] = volume?.Muted,
            ["keepAwake"] = WakeGuard.CommandHold
        };
        return AppCommandResponse.Done(requestId, "The device state.", data);
    }

    private static AppCommandResponse VolumeGet(string requestId)
    {
        return AppDeviceVolume.Master() is { } master
            ? AppCommandResponse.Done(requestId, "The master volume.", new JsonObject
            {
                ["level"] = master.Level,
                ["muted"] = master.Muted
            })
            : AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed,
                "The device audio endpoint answered nothing.");
    }

    private static AppCommandResponse VolumeSet(string requestId, AppCommandParse parse)
    {
        if (!TryInt(requestId, parse, "level", 0, 100, out var level, out var hasLevel, out var levelError))
        {
            return levelError!;
        }

        if (!TryInt(requestId, parse, "delta", -100, 100, out var delta, out var hasDelta, out var deltaError))
        {
            return deltaError!;
        }

        if (!TryFlag(requestId, parse, "mute", out var muted, out var muteError))
        {
            return muteError!;
        }

        if (!hasLevel && !hasDelta && muted is null)
        {
            return AppCommandResponse.Refused(requestId, AppCommandReason.BadArgument, AppCommandExit.Usage,
                AppCommandMessages.MissingOption("level", VolumeSetVerb));
        }

        return AppDeviceVolume.SetMaster(hasLevel ? level : null, hasDelta ? delta : null, muted) is { } set
            ? AppCommandResponse.Done(requestId, "The master volume now in force.", new JsonObject
            {
                ["level"] = set.Level,
                ["muted"] = set.Muted
            })
            : AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed,
                "The device audio endpoint answered nothing.");
    }

    private static AppCommandResponse MediaControl(string requestId, AppCommandParse parse)
    {
        var action = parse.Value("action") ?? "play-pause";
        if (!Enum.TryParse(action.Replace("-", ""), ignoreCase: true, out MediaKeyKind kind))
        {
            return AppCommandResponse.Refused(requestId, AppCommandReason.BadArgument, AppCommandExit.Usage,
                "The option --action takes play-pause, next, previous or stop.");
        }

        AppDeviceInterop.SendMediaKey(kind switch
        {
            MediaKeyKind.Next => AppDeviceInterop.MediaNext,
            MediaKeyKind.Previous => AppDeviceInterop.MediaPrevious,
            MediaKeyKind.Stop => AppDeviceInterop.MediaStop,
            _ => AppDeviceInterop.MediaPlayPause
        });
        return AppCommandResponse.Done(requestId, "The transport key was sent.");
    }

    private enum MediaKeyKind
    {
        PlayPause,
        Next,
        Previous,
        Stop
    }

    private static async Task<AppCommandResponse> Power(string requestId, string verb, AppCommandParse parse,
        AppCommandRequest request, RemotePowerCoordinator? power, CancellationToken cancellationToken)
    {
        if (power is null)
        {
            return AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed,
                "The power guard of this device is not ready.");
        }

        if (!TryInt(requestId, parse, "delay-seconds", 0, 600, out var delay, out _, out var delayError))
        {
            return delayError!;
        }

        return await power.RunAsync(requestId, verb, ActionOf(verb), request.RemoteController, delay,
            request.RemoteStillPermitted ?? (static () => true), cancellationToken).ConfigureAwait(false);
    }

    private static AppCommandResponse KeepAwake(string requestId, AppCommandParse parse)
    {
        if (!TryFlag(requestId, parse, "enabled", out var enabled, out var enabledError))
        {
            return enabledError!;
        }

        if (!TryInt(requestId, parse, "minutes", 1, 24 * 60, out var minutes, out _, out var minutesError))
        {
            return minutesError!;
        }

        // Rule 19: the Windows request belongs to the thread that set it, so the hold is taken here, on the UI thread,
        // through the guard playback uses, and the timer lifts it on the same thread.
        WakeGuard.CommandHold = enabled ?? true;
        _keepAwakeTimer?.Stop();
        _keepAwakeTimer = null;
        if (WakeGuard.CommandHold && minutes > 0)
        {
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                WakeGuard.CommandHold = false;
            };
            _keepAwakeTimer = timer;
            timer.Start();
        }

        return AppCommandResponse.Done(requestId, WakeGuard.CommandHold
            ? "The device will stay awake while this program runs." : "The keep-awake hold was lifted.",
            new JsonObject { ["keepAwake"] = WakeGuard.CommandHold });
    }

    private static readonly SemaphoreSlim BrightnessGate = new(1, 1);

    private static async Task<AppCommandResponse> BrightnessAsync(string requestId, AppCommandParse parse,
        CancellationToken cancellationToken)
    {
        if (!TryInt(requestId, parse, "level", 0, 100, out var level, out var hasLevel, out var levelError))
        {
            return levelError!;
        }

        if (!hasLevel)
        {
            return AppCommandResponse.Refused(requestId, AppCommandReason.BadArgument, AppCommandExit.Usage,
                AppCommandMessages.MissingOption("level", BrightnessVerb));
        }

        await BrightnessGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await Task.Run(() => AppDeviceInterop.SetBrightness(level), cancellationToken)
                .ConfigureAwait(false);
            return result.All
                ? AppCommandResponse.Done(requestId, "The screen brightness was set.", new JsonObject { ["level"] = level })
                : AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed, result.Any
                    ? "Brightness was set on some monitors. At least one monitor could not be changed."
                    : "Brightness could not be set on any monitor.");
        }
        finally
        {
            BrightnessGate.Release();
        }
    }

    private static AppCommandResponse Notify(string requestId, AppCommandParse parse)
    {
        if (!TryFlag(requestId, parse, "sound", out var sound, out var soundError))
        {
            return soundError!;
        }

        var title = parse.Value("title") ?? AppCommandMessages.Product;
        var text = parse.Value("text") ?? string.Empty;
        return AppToast.ShowText(title, text, sound ?? true)
            ? AppCommandResponse.Done(requestId, "A notification was shown on the device.")
            : AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed,
                "The device shows no notification for this program.");
    }

    private static AppCommandResponse Ring(string requestId, AppCommandParse parse)
    {
        if (parse.Value("stop") is { } stop && bool.TryParse(stop, out var stopIt) && stopIt)
        {
            var ringing = _ring is { IsCancellationRequested: false };
            _ring?.Cancel();
            _ring = null;
            return AppCommandResponse.Done(requestId, "The chime was stopped.",
                new JsonObject { ["stopped"] = ringing });
        }

        if (!TryInt(requestId, parse, "seconds", 5, 60, out var seconds, out var hasSeconds, out var secondsError))
        {
            return secondsError!;
        }

        if (!hasSeconds)
        {
            seconds = DefaultRingSeconds;
        }

        // The source cancels itself when the chime is over, so a later --stop answers that nothing was sounding.
        _ring?.Cancel();
        _ring = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var token = _ring.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                System.Media.SystemSounds.Asterisk.Play();
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(800), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // The chime is over or was stopped; it ends here.
                }
            }
        }, CancellationToken.None);
        return AppCommandResponse.Done(requestId, "The device is chiming.", new JsonObject { ["seconds"] = seconds });
    }

    private static AppCommandResponse PowerCancel(string requestId, RemotePowerCoordinator? power)
    {
        var cancelled = power?.CancelPending() == true;
        return AppCommandResponse.Done(requestId, cancelled
                ? "The pending power action was stopped." : "No power action was waiting.",
            new JsonObject { ["cancelled"] = cancelled });
    }

    /// <summary>
    /// One optional integer option inside its bound. False with <paramref name="error"/> when it is present but not
    /// a number of the bound; true with <paramref name="present"/> saying whether it was there at all.
    /// </summary>
    private static bool TryInt(string requestId, AppCommandParse parse, string name, int minimum, int maximum,
        out int value, out bool present, out AppCommandResponse? error)
    {
        value = 0;
        error = null;
        var text = parse.Value(name);
        present = text is not null;
        if (text is null)
        {
            return true;
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value >= minimum && value <= maximum)
        {
            return true;
        }

        error = AppCommandResponse.Refused(requestId, AppCommandReason.BadArgument, AppCommandExit.Usage,
            $"The option --{name} takes {minimum} to {maximum}.");
        return false;
    }

    private static bool TryFlag(string requestId, AppCommandParse parse, string name, out bool? value,
        out AppCommandResponse? error)
    {
        value = null;
        error = null;
        var text = parse.Value(name);
        if (text is null)
        {
            return true;
        }

        if (bool.TryParse(text, out var flag))
        {
            value = flag;
            return true;
        }

        error = AppCommandResponse.Refused(requestId, AppCommandReason.BadArgument, AppCommandExit.Usage,
            $"The option --{name} takes true or false.");
        return false;
    }
}
