namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0400: merges parsed channel lists from multiple XMLTV sources within <see cref="TvScheduleLimits"/>.
/// Earlier sources win: a later source's programme that overlaps one an earlier source gave the same channel id
/// is dropped, and a name two sources publish under different channel ids stays with the earlier one. Display
/// names merge in order without duplicates, and if combined programmes exceed
/// <see cref="TvScheduleLimits.MaximumProgrammes"/> the earliest programmes across the 36-hour window survive.
/// </summary>
public static class TvScheduleMerger
{
    public static IReadOnlyList<TvScheduleChannel> Merge(
        IReadOnlyList<IReadOnlyList<TvScheduleChannel>> sourceChannelLists,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(sourceChannelLists);

        var windowEnd = now + TvScheduleLimits.WindowAhead;
        var namesByChannel = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var nameClaims = new Dictionary<string, List<(int SourceIndex, string ChannelId)>>(StringComparer.Ordinal);
        var channelOrder = new List<string>();
        var seenSlots = new HashSet<(string ChannelId, long StartUtcTicks, long StopUtcTicks)>();
        // STRWIN-0417 (S20-3): per channel, the time earlier sources already fill - disjoint and ordered.
        var covered = new Dictionary<string, List<(long Start, long Stop)>>(StringComparer.Ordinal);
        var held = new PriorityQueue<(string ChannelId, TvProgramme Programme), (long NegStartUtcTicks, long NegSourceOrder, long NegSequence)>();
        long sequence = 0;

        for (var sourceIndex = 0; sourceIndex < sourceChannelLists.Count; sourceIndex++)
        {
            var sourceChannels = sourceChannelLists[sourceIndex];
            var fromThisSource = new List<(string ChannelId, long Start, long Stop)>();
            foreach (var channel in sourceChannels)
            {
                if (string.IsNullOrWhiteSpace(channel.Id))
                {
                    continue;
                }

                if (!namesByChannel.TryGetValue(channel.Id, out var nameList))
                {
                    if (namesByChannel.Count >= TvScheduleLimits.MaximumChannels)
                    {
                        continue;
                    }

                    nameList = [];
                    namesByChannel[channel.Id] = nameList;
                    channelOrder.Add(channel.Id);
                }

                foreach (var name in channel.Names)
                {
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    if (!nameList.Contains(name, StringComparer.Ordinal))
                    {
                        if (nameList.Count >= TvScheduleLimits.MaximumNamesPerChannel)
                        {
                            continue;
                        }

                        nameList.Add(name);
                    }

                    if (TvScheduleMatcher.NormalizeName(name) is { } key)
                    {
                        if (!nameClaims.TryGetValue(key, out var claims))
                        {
                            claims = [];
                            nameClaims[key] = claims;
                        }

                        claims.Add((sourceIndex, channel.Id));
                    }
                }

                covered.TryGetValue(channel.Id, out var earlier);
                foreach (var programme in channel.Programmes)
                {
                    if (programme.Stop <= now || programme.Start >= windowEnd || programme.Stop <= programme.Start)
                    {
                        continue;
                    }

                    if (earlier is not null && Overlaps(earlier, programme.Start.UtcTicks, programme.Stop.UtcTicks))
                    {
                        continue;
                    }

                    var slotKey = (channel.Id, programme.Start.UtcTicks, programme.Stop.UtcTicks);
                    if (!seenSlots.Add(slotKey))
                    {
                        continue;
                    }

                    fromThisSource.Add(slotKey);
                    var priority = (-programme.Start.UtcTicks, -(long)sourceIndex, -sequence++);
                    if (held.Count < TvScheduleLimits.MaximumProgrammes)
                    {
                        held.Enqueue((channel.Id, programme), priority);
                    }
                    else if (held.TryPeek(out _, out var latest) && priority.CompareTo(latest) > 0)
                    {
                        held.EnqueueDequeue((channel.Id, programme), priority);
                    }
                }
            }

            foreach (var added in fromThisSource.GroupBy(slot => slot.ChannelId, StringComparer.Ordinal))
            {
                Cover(covered, added.Key, added.Select(slot => (slot.Start, slot.Stop)));
            }
        }

        var programmesByChannel = new Dictionary<string, List<TvProgramme>>(StringComparer.Ordinal);
        while (held.TryDequeue(out var entry, out _))
        {
            if (!programmesByChannel.TryGetValue(entry.ChannelId, out var list))
            {
                list = [];
                programmesByChannel[entry.ChannelId] = list;
            }

            list.Add(entry.Programme);
        }

        ReleaseSharedNames(nameClaims, namesByChannel, programmesByChannel);

        var result = new List<TvScheduleChannel>(channelOrder.Count);
        foreach (var id in channelOrder)
        {
            if (result.Count >= TvScheduleLimits.MaximumChannels)
            {
                break;
            }

            var names = namesByChannel[id];
            if (programmesByChannel.TryGetValue(id, out var programmes))
            {
                programmes.Sort(static (a, b) => a.Start.UtcTicks.CompareTo(b.Start.UtcTicks));
            }
            else
            {
                programmes = [];
            }

            if (names.Count == 0 && programmes.Count == 0)
            {
                continue;
            }

            result.Add(new TvScheduleChannel(id, names, programmes));
        }

        return result;
    }

    /// <summary>
    /// STRWIN-0417 (S20-1): <see cref="TvScheduleMatcher.BuildNameIndex"/> binds nothing to a name that two schedule
    /// channels carry, so one station under a different identifier in each guide would leave a catalog channel
    /// without the schedule either guide alone gave it. The earliest guide with programmes for exactly one channel
    /// of that name keeps it; the other identifiers give the name up and stay bindable by identifier.
    /// </summary>
    private static void ReleaseSharedNames(
        Dictionary<string, List<(int SourceIndex, string ChannelId)>> nameClaims,
        Dictionary<string, List<string>> namesByChannel,
        Dictionary<string, List<TvProgramme>> programmesByChannel)
    {
        foreach (var (key, claims) in nameClaims)
        {
            if (claims.All(claim => claim.SourceIndex == claims[0].SourceIndex))
            {
                continue; // one guide's own ambiguity is not the merger's to settle
            }

            // Claims were added source by source, so the groups come in priority order.
            var keeper = claims
                .GroupBy(claim => claim.SourceIndex)
                .Select(source => source
                    .Select(claim => claim.ChannelId)
                    .Where(programmesByChannel.ContainsKey)
                    .Distinct(StringComparer.Ordinal)
                    .ToList())
                .FirstOrDefault(ids => ids.Count == 1); // STRWIN-0448 (R1-3): skip a guide that is itself ambiguous
            if (keeper is not { Count: 1 })
            {
                continue;
            }

            foreach (var (_, channelId) in claims)
            {
                if (!string.Equals(channelId, keeper[0], StringComparison.Ordinal))
                {
                    namesByChannel[channelId].RemoveAll(name => TvScheduleMatcher.NormalizeName(name) == key);
                }
            }
        }
    }

    private static void Cover(
        Dictionary<string, List<(long Start, long Stop)>> covered,
        string channelId,
        IEnumerable<(long Start, long Stop)> added)
    {
        var intervals = covered.TryGetValue(channelId, out var existing) ? existing.Concat(added) : added;
        var union = new List<(long Start, long Stop)>();
        foreach (var (start, stop) in intervals.OrderBy(interval => interval.Start))
        {
            if (union.Count > 0 && start <= union[^1].Stop)
            {
                union[^1] = (union[^1].Start, Math.Max(union[^1].Stop, stop));
            }
            else
            {
                union.Add((start, stop));
            }
        }

        covered[channelId] = union;
    }

    // Disjoint and ordered, so the stops are ordered too: the first interval ending after the start is the only
    // one that can overlap. Touching ends do not overlap.
    private static bool Overlaps(List<(long Start, long Stop)> union, long start, long stop)
    {
        var low = 0;
        var high = union.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (union[middle].Stop <= start)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low < union.Count && union[low].Start < stop;
    }
}
