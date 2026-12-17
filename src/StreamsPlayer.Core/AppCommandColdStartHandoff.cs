using System.Diagnostics;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0394: handle to a detached first instance started by <see cref="AppCommandColdStartHandoff"/>.
/// Disposing releases the handle and never terminates the resident process (<c>APP-COMMANDS</c> 0.4 item AC.3).
/// </summary>
public interface IColdStartProcess : IDisposable
{
    /// <summary><see langword="true"/> once the launched process has exited.</summary>
    bool HasExited { get; }
}

/// <summary>
/// STRWIN-0394, <c>APP-COMMANDS</c> 0.4 section 9 item AC (case C24): the waiting client hand-off for answering
/// <c>coldStart: start</c> verbs (<c>show</c>, <c>play</c>, <c>channel add</c>).
/// </summary>
/// <remarks>
/// The invoked process holds no single-instance claim. It launches a detached resident first instance, retries pipe
/// connect only until the listener accepts (never re-sending once a request line is written), enforces one overall
/// <c>timeoutMs</c> budget across launch, wait, and command execution, and exits with the answer while the resident
/// instance stays running.
/// </remarks>
public static class AppCommandColdStartHandoff
{
    /// <summary>Pause between connect attempts while waiting for the starting instance's pipe listener.</summary>
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(40);

    /// <summary>Maximum connect wait per poll iteration so early process exit is detected promptly.</summary>
    public static readonly TimeSpan DefaultConnectSlice = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// Set in the environment of the instance a cold <c>play</c> starts. That instance is started bare, so this is what
    /// tells it not to resume the recorded session beside, or over, the stream it is about to be asked for.
    /// </summary>
    public const string PlayStartVariable = "STREAMSPLAYER_STARTED_FOR_PLAY";

    /// <summary>Whether this process was started for a cold <c>play</c>; the mark is cleared, so no child inherits it.</summary>
    public static bool TakePlayStart()
    {
        var marked = Environment.GetEnvironmentVariable(PlayStartVariable) == "1";
        Environment.SetEnvironmentVariable(PlayStartVariable, null);
        return marked;
    }

    /// <summary>
    /// Probes whether any instance currently holds <paramref name="mutexName"/> without keeping the claim.
    /// </summary>
    public static SingleInstanceLockResult ProbeLock(string mutexName)
    {
        var result = SingleInstanceLock.TryAcquire(mutexName, TimeSpan.Zero, out var held);
        held?.Dispose();
        return result;
    }

    /// <summary>
    /// Runs the cold-start hand-off using the default pipe client, single-instance probe, and <see cref="Thread.Sleep(TimeSpan)"/>.
    /// </summary>
    public static AppCommandResponse Run(
        AppCommandEntry entry,
        AppCommandRequest request,
        SingleInstanceIdentity identity,
        Func<IColdStartProcess?> launchFirstInstance,
        Func<AppCommandResponse> olderFirstInstance)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(identity);

        return Run(
            request,
            identity,
            AppCommandPolicy.CompletionBound(entry),
            launchFirstInstance,
            () => ProbeLock(identity.MutexName),
            AppCommandClient.Send,
            olderFirstInstance);
    }

    /// <summary>
    /// Testable core of the waiting client hand-off (item AC paragraphs 2 to 4, case C24).
    /// </summary>
    public static AppCommandResponse Run(
        AppCommandRequest request,
        SingleInstanceIdentity identity,
        TimeSpan timeout,
        Func<IColdStartProcess?> launchFirstInstance,
        Func<SingleInstanceLockResult> probeLock,
        Func<string, AppCommandRequest, TimeSpan, TimeSpan, AppCommandExchange> send,
        Func<AppCommandResponse> olderFirstInstance,
        Action<TimeSpan>? waitStep = null,
        TimeSpan? pollInterval = null,
        TimeSpan? connectSlice = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(launchFirstInstance);
        ArgumentNullException.ThrowIfNull(probeLock);
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(olderFirstInstance);

        if (request.Serialize().Length - 1 > AppCommandLimits.MaximumRequestBytes)
        {
            return AppCommandResponse.Refused(request.RequestId, AppCommandReason.TooLarge, AppCommandExit.Usage, AppCommandMessages.TooLarge);
        }

        var sleep = waitStep ?? Thread.Sleep;
        var interval = pollInterval ?? DefaultPollInterval;
        var slice = connectSlice ?? DefaultConnectSlice;
        var clock = Stopwatch.StartNew();

        using var started = Launch(launchFirstInstance, request.Command == AppPlaybackCommands.PlayVerb);
        if (started is null)
        {
            return AppCommandResponse.Failed(request.RequestId, AppCommandReason.Error, AppCommandExit.Failed, AppCommandMessages.StartFailed);
        }

        while (true)
        {
            var remaining = timeout - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return AppCommandResponse.Failed(request.RequestId, AppCommandReason.Timeout, AppCommandExit.NotProven, AppCommandMessages.NotResponding);
            }

            var connectTimeout = remaining < slice ? remaining : slice;
            var exchange = send(identity.PipeName, request, connectTimeout, remaining);
            if (exchange.Delivery != AppCommandDelivery.NotConnected)
            {
                // The connection was accepted and the request line was written (or started writing): never send again (AC.3, K.3, rule 19).
                return AppCommandCaller.Interpret(exchange, probeLock(), request.RequestId, olderFirstInstance);
            }

            remaining = timeout - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return AppCommandResponse.Failed(request.RequestId, AppCommandReason.Timeout, AppCommandExit.NotProven, AppCommandMessages.NotResponding);
            }

            if (started.HasExited)
            {
                // AC.3 & AC.4: fail only when no instance holds the single-instance claim; if another copy won the race, keep waiting for its pipe.
                var lockState = probeLock();
                if (lockState == SingleInstanceLockResult.Acquired)
                {
                    return AppCommandResponse.Failed(request.RequestId, AppCommandReason.Error, AppCommandExit.Failed, AppCommandMessages.StartFailed);
                }

                if (lockState == SingleInstanceLockResult.Inaccessible)
                {
                    return AppCommandResponse.Refused(request.RequestId, AppCommandReason.Elevation, AppCommandExit.Permission, AppCommandMessages.Elevated);
                }
            }

            var delay = remaining < interval ? remaining : interval;
            if (delay > TimeSpan.Zero)
            {
                sleep(delay);
            }
        }
    }

    // The child inherits this process's environment, so the mark stands only while it is being started.
    private static IColdStartProcess? Launch(Func<IColdStartProcess?> launch, bool forPlay)
    {
        Environment.SetEnvironmentVariable(PlayStartVariable, forPlay ? "1" : null);
        try
        {
            return launch();
        }
        finally
        {
            Environment.SetEnvironmentVariable(PlayStartVariable, null);
        }
    }
}
