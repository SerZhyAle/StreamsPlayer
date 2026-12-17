namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0341, <c>REMOTE-CONTROL</c> rules 12 and 22: the state of the one power wait. It can be cancelled until its
/// countdown ends, is committed from then on, and - once a restart or shutdown is asked of Windows - waits for the
/// session to end. Every member is safe to call from any thread.
/// </summary>
public sealed class RemotePowerWait(bool fromAnotherDevice)
{
    private readonly object _gate = new();
    private bool _cancelled;
    private bool _committed;
    private TaskCompletionSource<bool>? _sessionEnd;

    /// <summary>Whether the request came from another device of the account, so an answer is owed over the relay.</summary>
    public bool FromAnotherDevice { get; } = fromAnotherDevice;

    public bool Cancelled
    {
        get
        {
            lock (_gate)
            {
                return _cancelled;
            }
        }
    }

    /// <summary>True once the countdown ended and the action goes ahead: nothing stops it any more.</summary>
    public bool Committed
    {
        get
        {
            lock (_gate)
            {
                return _committed;
            }
        }
    }

    /// <summary>Stops the action. False when it is committed: a cancel that stops nothing is never reported as one.</summary>
    public bool TryCancel()
    {
        lock (_gate)
        {
            if (_committed)
            {
                return false;
            }

            _cancelled = true;
            return true;
        }
    }

    /// <summary>Ends the countdown. False when a cancel came first and the action must not run.</summary>
    public bool TryCommit()
    {
        lock (_gate)
        {
            if (_cancelled)
            {
                return false;
            }

            _committed = true;
            return true;
        }
    }

    /// <summary>
    /// The task that completes when Windows says whether the session ends. Taken before the shutdown is asked for, so
    /// the message cannot arrive unheard.
    /// </summary>
    public Task<bool> SessionEnd()
    {
        lock (_gate)
        {
            _sessionEnd ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _sessionEnd.Task;
        }
    }

    /// <summary>
    /// Settles <see cref="SessionEnd"/>. True when this call settled it: false with no shutdown asked for yet, or when
    /// it is settled already.
    /// </summary>
    public bool NoteSessionEnd(bool ended)
    {
        lock (_gate)
        {
            return _sessionEnd?.TrySetResult(ended) == true;
        }
    }
}
