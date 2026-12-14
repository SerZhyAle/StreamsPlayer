namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0400: merges parsed channel lists from multiple XMLTV sources within <see cref="TvScheduleLimits"/>.
/// Earlier sources win on duplicate programme time slots for the same channel id, display names merge in
/// order without duplicates, and if combined programmes exceed <see cref="TvScheduleLimits.MaximumProgrammes"/>
/// the earliest programmes across the 36-hour window survive.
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
        var channelOrder = new List<string>();
        var seenSlots = new HashSet<(string ChannelId, long StartUtcTicks, long StopUtcTicks)>();
        var held = new PriorityQueue<(string ChannelId, TvProgramme Programme), (long NegStartUtcTicks, long NegSourceOrder, long NegSequence)>();
        long sequence = 0;

        for (var sourceIndex = 0; sourceIndex < sourceChannelLists.Count; sourceIndex++)
        {
            var sourceChannels = sourceChannelLists[sourceIndex];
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
                    if (!string.IsNullOrWhiteSpace(name) &&
                        nameList.Count < TvScheduleLimits.MaximumNamesPerChannel &&
                        !nameList.Contains(name, StringComparer.Ordinal))
                    {
                        nameList.Add(name);
                    }
                }

                foreach (var programme in channel.Programmes)
                {
                    if (programme.Stop <= now || programme.Start >= windowEnd || programme.Stop <= programme.Start)
                    {
                        continue;
                    }

                    var slotKey = (channel.Id, programme.Start.UtcTicks, programme.Stop.UtcTicks);
                    if (!seenSlots.Add(slotKey))
                    {
                        continue;
                    }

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
}
