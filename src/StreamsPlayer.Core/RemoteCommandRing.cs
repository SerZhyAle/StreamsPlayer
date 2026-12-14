namespace StreamsPlayer.Core;

/// <summary>STRWIN-0303: the time window of <c>REMOTE-CONTROL</c> rule 12.</summary>
public static class RemoteCommandWindow
{
    /// <summary>The clock difference two devices of one person are allowed.</summary>
    public const int ClockAllowance = 300;

    public static TimeSpan Allowance { get; } = TimeSpan.FromSeconds(ClockAllowance);

    /// <summary>The moment from which the time check refuses the request anyway, and until which the ring keeps it.</summary>
    public static DateTimeOffset KeepUntil(DateTimeOffset issuedAt, int ttlSeconds)
    {
        var utcIssuedAt = issuedAt.ToUniversalTime();
        var span = TimeSpan.FromSeconds(Math.Max(0, ttlSeconds)) + Allowance;
        return utcIssuedAt >= DateTimeOffset.MaxValue - span
            ? DateTimeOffset.MaxValue
            : utcIssuedAt + span;
    }

    /// <summary>
    /// <c>expired</c>: <c>issuedAt + ttlSeconds + 300 s</c> is earlier than <paramref name="now"/>, or <c>issuedAt</c> is more
    /// than 300 s ahead of it. A request that waited behind a question is judged when its turn comes.
    /// </summary>
    public static bool IsExpired(DateTimeOffset issuedAt, int ttlSeconds, DateTimeOffset now)
    {
        var utcIssuedAt = issuedAt.ToUniversalTime();
        var utcNow = now.ToUniversalTime();
        var span = TimeSpan.FromSeconds(Math.Max(0, ttlSeconds)) + Allowance;
        var pastWindow = utcIssuedAt < DateTimeOffset.MaxValue - span && utcIssuedAt + span < utcNow;
        var tooFarAhead = utcNow < DateTimeOffset.MaxValue - Allowance && utcIssuedAt > utcNow + Allowance;
        return pastWindow || tooFarAhead;
    }
}

/// <summary>One handled request in the ring: who asked, its id, how long it is kept, and the answer bytes given.</summary>
public sealed record RemoteRingEntry(string ControllerId, string RequestId, DateTimeOffset KeepUntil, string Answer);

/// <summary>
/// STRWIN-0303: the ring of <c>REMOTE-CONTROL</c> rule 12 - every handled request per controller with the answer it got,
/// kept on disk until its own window has closed, so a repeated box is answered with the stored answer and never run
/// twice, also across a restart. An entry is never dropped before <see cref="RemoteRingEntry.KeepUntil"/>; when the
/// ring is full a new request is answered <c>busy</c> and not run, which loses nothing and repeats nothing.
/// </summary>
public sealed class RemoteCommandRing
{
    /// <summary>The bound on held entries. A ticked controller would need about three requests a second for twenty minutes.</summary>
    public const int MaximumEntries = 4096;

    /// <summary>
    /// STRWIN-0342: the bound on the held answers together, in characters. An answer that carries a command's output may
    /// be 64 KiB, and the ring is a document written on every request.
    /// </summary>
    public const long MaximumAnswerCharacters = 16 * 1024 * 1024;

    private readonly Dictionary<(string Controller, string Request), RemoteRingEntry> _entries = [];
    private long _answerCharacters;

    public RemoteCommandRing(IEnumerable<RemoteRingEntry>? entries = null)
    {
        foreach (var entry in entries ?? [])
        {
            if (entry is { ControllerId.Length: > 0, RequestId.Length: > 0, Answer: not null })
            {
                Hold(entry);
            }
        }
    }

    public int Count => _entries.Count;

    /// <summary>No further request is taken: the ring holds its count or its size.</summary>
    public bool IsFull => IsAtEntryBound || _answerCharacters >= MaximumAnswerCharacters;

    /// <summary>
    /// The count alone. <c>device power-cancel</c> is held to this one: its answer is a few bytes, and large answers of
    /// other verbs must not take away the way to stop a power action (rule 12).
    /// </summary>
    public bool IsAtEntryBound => _entries.Count >= MaximumEntries;

    public IReadOnlyList<RemoteRingEntry> Entries => _entries.Values.OrderBy(entry => entry.KeepUntil).ToArray();

    /// <summary>The answer already given to <paramref name="requestId"/> of <paramref name="controllerId"/>, if any.</summary>
    public string? AnswerOf(string controllerId, string requestId) =>
        _entries.TryGetValue((controllerId, requestId), out var entry) ? entry.Answer : null;

    public void Record(string controllerId, string requestId, DateTimeOffset keepUntil, string answer) =>
        Hold(new RemoteRingEntry(controllerId, requestId, keepUntil, answer));

    /// <summary>Drops the entries whose window has closed; true when one was dropped.</summary>
    public bool Prune(DateTimeOffset now)
    {
        var closed = _entries.Where(pair => pair.Value.KeepUntil < now).Select(pair => pair.Key).ToArray();
        foreach (var key in closed)
        {
            _answerCharacters -= _entries[key].Answer.Length;
            _entries.Remove(key);
        }

        return closed.Length > 0;
    }

    private void Hold(RemoteRingEntry entry)
    {
        var key = (entry.ControllerId, entry.RequestId);
        if (_entries.TryGetValue(key, out var held))
        {
            _answerCharacters -= held.Answer.Length;
        }

        _entries[key] = entry;
        _answerCharacters += entry.Answer.Length;
    }
}
