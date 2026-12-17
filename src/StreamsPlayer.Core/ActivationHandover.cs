using System.Diagnostics;

namespace StreamsPlayer.Core;

/// <summary>How a later copy's hand-over to the copy that holds the single-instance lock ended.</summary>
public enum ActivationHandoverOutcome
{
    /// <summary>The running copy took the launch.</summary>
    Delivered,

    /// <summary>The running copy let the lock go and this copy holds it now.</summary>
    BecameFirst,

    /// <summary>The launch is beyond what a receiver accepts.</summary>
    TooLarge,

    /// <summary>The lock cannot be opened by this copy (an elevated copy holds it), and the launch was not taken.</summary>
    LockInaccessible,

    /// <summary>Neither the launch was taken nor the lock came free within the bound.</summary>
    NoAnswer
}

/// <summary>
/// SP-0170, <c>APP-ACTIVATION</c> rule 2: a later copy's hand-over. A running copy opens its pipe only once it has
/// started, so the send is repeated between short waits for the lock: whichever of the two comes first ends the wait.
/// </summary>
public static class ActivationHandover
{
    /// <summary>How long the hand-over goes on: it covers the running copy's start-up, and its close work (bounded at 4 s).</summary>
    public static readonly TimeSpan StartupBound = TimeSpan.FromSeconds(30);

    /// <summary>The wait for the lock between two sends.</summary>
    public static readonly TimeSpan LockSlice = TimeSpan.FromMilliseconds(500);

    /// <param name="send">One attempt to deliver the launch over the pipe.</param>
    /// <param name="tryTakeLock">Waits for the lock up to the given time and says whether it was taken; null when it
    /// cannot be opened at all.</param>
    public static ActivationHandoverOutcome Run(
        Func<ActivationSendResult> send, Func<TimeSpan, bool>? tryTakeLock, TimeSpan bound)
    {
        ArgumentNullException.ThrowIfNull(send);

        var clock = Stopwatch.StartNew();
        while (true)
        {
            switch (send())
            {
                case ActivationSendResult.Delivered:
                    return ActivationHandoverOutcome.Delivered;
                case ActivationSendResult.TooLarge:
                    return ActivationHandoverOutcome.TooLarge;
            }

            if (tryTakeLock is null)
            {
                return ActivationHandoverOutcome.LockInaccessible;
            }

            if (tryTakeLock(LockSlice))
            {
                return ActivationHandoverOutcome.BecameFirst;
            }

            if (clock.Elapsed >= bound)
            {
                return ActivationHandoverOutcome.NoAnswer;
            }
        }
    }
}
