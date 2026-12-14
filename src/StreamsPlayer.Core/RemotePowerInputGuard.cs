namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0382 (S05-18): distinguishes genuine user input reported by Windows <c>GetLastInputInfo</c> from
/// synthetic media-key injections sent by <c>device media-control</c> during a <c>REMOTE-CONTROL</c> rule 22
/// power countdown. Tracks raw 32-bit OS input ticks directly (avoiding double-clock jitter) and replays
/// recorded synthetic transitions in order so genuine input before, between, or after media keys still cancels.
/// </summary>
public sealed class RemotePowerInputGuard
{
    /// <summary>Default tick tolerance (about two Windows 15.6 ms timer ticks) for an injected key-up to settle.</summary>
    public const uint DefaultSettleToleranceMs = 32;

    private const int Capacity = 64;

    private readonly object _gate = new();
    private readonly List<SyntheticTransition> _transitions = new(Capacity);
    private readonly uint _settleToleranceMs;
    private long _sequence;

    public RemotePowerInputGuard(uint settleToleranceMs = DefaultSettleToleranceMs)
    {
        _settleToleranceMs = settleToleranceMs;
    }

    /// <summary>
    /// Records one command-generated input injection: the OS last-input tick immediately before and after the
    /// injection, together with the 32-bit system tick bounds bracketing the Win32 call.
    /// </summary>
    public void RecordSynthetic(uint? beforeInput, uint? afterInput, uint beforeTick, uint afterTick)
    {
        lock (_gate)
        {
            _sequence++;
            if (_transitions.Count == Capacity)
            {
                _transitions.RemoveAt(0);
            }

            _transitions.Add(new SyntheticTransition(_sequence, beforeInput, afterInput, beforeTick, afterTick));
        }
    }

    /// <summary>Starts tracking genuine input for one power countdown from <paramref name="baselineInput"/>.</summary>
    public RemotePowerInputSession StartSession(uint? baselineInput)
    {
        lock (_gate)
        {
            return new RemotePowerInputSession(this, baselineInput, _sequence, _settleToleranceMs);
        }
    }

    internal bool TryReadTransitionsAfter(long sequence, out SyntheticTransition[] snapshot)
    {
        lock (_gate)
        {
            if (_sequence == sequence)
            {
                snapshot = [];
                return true;
            }

            if (_transitions.Count == 0 || _transitions[0].Sequence > sequence + 1)
            {
                // More than Capacity synthetic events occurred between polls; fail safe rather than missing input.
                snapshot = [];
                return false;
            }

            var list = new List<SyntheticTransition>();
            foreach (var item in _transitions)
            {
                if (item.Sequence > sequence)
                {
                    list.Add(item);
                }
            }

            snapshot = list.ToArray();
            return true;
        }
    }

    internal readonly record struct SyntheticTransition(
        long Sequence,
        uint? BeforeInput,
        uint? AfterInput,
        uint BeforeTick,
        uint AfterTick);
}

/// <summary>Per-countdown input watcher produced by <see cref="RemotePowerInputGuard.StartSession"/>.</summary>
public sealed class RemotePowerInputSession
{
    private readonly RemotePowerInputGuard _guard;
    private readonly uint _settleToleranceMs;
    private uint? _expectedInput;
    private long _consumedSequence;
    private bool _pendingSettle;
    private uint _pendingStart;
    private uint _pendingSpan;

    internal RemotePowerInputSession(
        RemotePowerInputGuard guard,
        uint? baselineInput,
        long initialSequence,
        uint settleToleranceMs)
    {
        _guard = guard;
        _expectedInput = baselineInput;
        _consumedSequence = initialSequence;
        _settleToleranceMs = settleToleranceMs;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="currentInput"/> (or an intermediate reading captured
    /// before a synthetic media key) shows genuine user input since the session began.
    /// </summary>
    public bool HasGenuineInput(uint? currentInput)
    {
        if (currentInput is not { } current)
        {
            return false;
        }

        if (_expectedInput is null)
        {
            if (!_guard.TryReadTransitionsAfter(_consumedSequence, out var initial))
            {
                return true;
            }

            if (initial.Length > 0)
            {
                _consumedSequence = initial[^1].Sequence;
            }

            _expectedInput = current;
            _pendingSettle = false;
            return false;
        }

        if (!_guard.TryReadTransitionsAfter(_consumedSequence, out var transitions))
        {
            return true;
        }

        foreach (var transition in transitions)
        {
            _consumedSequence = transition.Sequence;
            if (transition.BeforeInput is { } before && before != _expectedInput.Value)
            {
                if (_pendingSettle && IsWithinWindow(before, _pendingStart, _pendingSpan))
                {
                    _expectedInput = before;
                    _pendingSettle = false;
                }
                else
                {
                    return true;
                }
            }

            var span = unchecked(transition.AfterTick - transition.BeforeTick) + _settleToleranceMs;
            if (transition.AfterInput is { } after && transition.BeforeInput is { } b && after != b)
            {
                _expectedInput = after;
                _pendingSettle = true;
                _pendingStart = transition.BeforeTick;
                _pendingSpan = span;
            }
            else
            {
                _pendingSettle = true;
                _pendingStart = transition.BeforeTick;
                _pendingSpan = span;
            }
        }

        if (current == _expectedInput.Value)
        {
            return false;
        }

        if (_pendingSettle && IsWithinWindow(current, _pendingStart, _pendingSpan))
        {
            _expectedInput = current;
            _pendingSettle = false;
            return false;
        }

        return true;
    }

    private static bool IsWithinWindow(uint tick, uint start, uint span) => unchecked(tick - start) <= span;
}
