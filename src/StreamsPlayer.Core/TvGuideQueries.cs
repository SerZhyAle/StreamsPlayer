namespace StreamsPlayer.Core;

/// <summary>STRWIN-0400: which channels the TV guide viewer displays.</summary>
public enum TvGuideScope
{
    SelectedChannel,
    PinnedChannels
}

/// <summary>STRWIN-0400: one chronological entry rendered in the 36-hour TV guide viewer.</summary>
public sealed record TvGuideEntry(StreamChannel Channel, TvProgramme Programme, bool IsOnNow);

/// <summary>
/// STRWIN-0400: pure, UI-free query over the local 36-hour <see cref="TvScheduleIndex"/> for the selected
/// channel or all pinned TV channels, filtered by programme title.
/// </summary>
public static class TvGuideQueries
{
    public static TvGuideScope DefaultScope(StreamChannel? selectedChannel) =>
        selectedChannel is not null ? TvGuideScope.SelectedChannel : TvGuideScope.PinnedChannels;

    public static IReadOnlyList<TvGuideEntry> BuildEntries(
        TvScheduleIndex schedule,
        IReadOnlyList<StreamChannel> catalog,
        TvGuideScope scope,
        StreamChannel? selectedChannel,
        string? searchText,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(catalog);

        if (!schedule.HasSchedule)
        {
            return [];
        }

        IEnumerable<StreamChannel> targetChannels = scope switch
        {
            TvGuideScope.SelectedChannel => selectedChannel is not null && TvScheduleMatcher.IsEligible(selectedChannel)
                ? [selectedChannel]
                : [],
            _ => catalog.Where(channel => channel.Pinned && TvScheduleMatcher.IsEligible(channel))
        };

        var term = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
        var windowEnd = now + TvScheduleLimits.WindowAhead;
        var entries = new List<TvGuideEntry>();

        foreach (var channel in targetChannels)
        {
            var scheduleChannel = schedule.ChannelFor(channel.Url);
            if (scheduleChannel is null)
            {
                continue;
            }

            foreach (var programme in scheduleChannel.Programmes)
            {
                if (programme.Stop <= now || programme.Start >= windowEnd)
                {
                    continue;
                }

                if (term is not null &&
                    !programme.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase))
                {
                    continue;
                }

                var isOnNow = programme.Start <= now && programme.Stop > now;
                entries.Add(new TvGuideEntry(channel, programme, isOnNow));
            }
        }

        entries.Sort(static (left, right) =>
        {
            var startOrder = left.Programme.Start.UtcTicks.CompareTo(right.Programme.Start.UtcTicks);
            if (startOrder != 0)
            {
                return startOrder;
            }

            var channelOrder = StringComparer.CurrentCultureIgnoreCase.Compare(left.Channel.Title, right.Channel.Title);
            return channelOrder != 0
                ? channelOrder
                : StringComparer.CurrentCultureIgnoreCase.Compare(left.Programme.Title, right.Programme.Title);
        });

        return entries;
    }
}
