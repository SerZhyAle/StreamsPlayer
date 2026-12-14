using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0400: non-modal 36-hour TV guide viewer built purely from the downloaded local schedule.
/// Supports viewing the selected channel or switching to all pinned channels, filtering by programme
/// title, and launching playback in one click.
/// </summary>
public partial class TvGuideWindow : Window
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

    private readonly Func<TvScheduleIndex> _getSchedule;
    private readonly Func<IReadOnlyList<StreamChannel>> _getCatalog;
    private readonly Func<StreamChannel, Task> _watchChannel;
    private readonly Action _openSettings;
    private readonly Func<StreamChannel, Task> _editBinding;
    private readonly DispatcherTimer _timer;

    private StreamChannel? _selectedChannel;
    private TvGuideScope _scope;

    internal TvGuideWindow(
        Func<TvScheduleIndex> getSchedule,
        Func<IReadOnlyList<StreamChannel>> getCatalog,
        Func<StreamChannel, Task> watchChannel,
        Action openSettings,
        Func<StreamChannel, Task> editBinding,
        StreamChannel? initialChannel)
    {
        InitializeComponent();
        KitDialogHelper.ApplyKitDialogSurface(this);
        _getSchedule = getSchedule;
        _getCatalog = getCatalog;
        _watchChannel = watchChannel;
        _openSettings = openSettings;
        _editBinding = editBinding;
        _selectedChannel = ResolveChannel(initialChannel);
        _scope = TvGuideQueries.DefaultScope(_selectedChannel);
        _timer = new DispatcherTimer { Interval = RefreshInterval };
        _timer.Tick += (_, _) => RefreshView();
        Closed += (_, _) => _timer.Stop();
        _timer.Start();
        RefreshView();
    }

    internal void FocusChannel(StreamChannel? channel)
    {
        _selectedChannel = ResolveChannel(channel);
        _scope = TvGuideQueries.DefaultScope(_selectedChannel);
        RefreshView();
    }

    internal void RefreshView()
    {
        var schedule = _getSchedule();
        var catalog = _getCatalog();
        _selectedChannel = ResolveChannel(_selectedChannel);
        var now = DateTimeOffset.Now;

        UpdateSearchWatermark();
        UpdateHeaderSummary(schedule, now);

        if (!schedule.HasSchedule)
        {
            ControlsBar.Visibility = Visibility.Collapsed;
            ProgrammeList.Visibility = Visibility.Collapsed;
            EmptyFilteredPanel.Visibility = Visibility.Collapsed;
            EmptyNoSchedulePanel.Visibility = Visibility.Visible;
            SettingsLinkButton.Visibility = Visibility.Collapsed;
            CountText.Text = string.Empty;
            ProgrammeList.ItemsSource = null;
            UpdateWatchButton();
            return;
        }

        EmptyNoSchedulePanel.Visibility = Visibility.Collapsed;
        ControlsBar.Visibility = Visibility.Visible;
        SettingsLinkButton.Visibility = Visibility.Visible;

        if (_selectedChannel is null && _scope == TvGuideScope.SelectedChannel)
        {
            _scope = TvGuideScope.PinnedChannels;
        }

        SelectedChannelButton.IsEnabled = _selectedChannel is not null;
        SelectedChannelButton.Content = _selectedChannel is not null
            ? StreamTitleFormatter.Display(_selectedChannel.Title)
            : LocalizationService.Get("TvGuideSelectedChannel");
        PinnedChannelsButton.Content = LocalizationService.Get("TvGuidePinnedChannels");
        StyleViewTab(SelectedChannelButton, _scope == TvGuideScope.SelectedChannel);
        StyleViewTab(PinnedChannelsButton, _scope == TvGuideScope.PinnedChannels);

        var entries = TvGuideQueries.BuildEntries(
            schedule,
            catalog,
            _scope,
            _selectedChannel,
            SearchBox.Text,
            now);

        var showChannelName = _scope == TvGuideScope.PinnedChannels;
        var rows = entries
            .Select(entry => new TvGuideRowView(entry, showChannelName))
            .ToList();
        ProgrammeList.ItemsSource = rows;
        CountText.Text = LocalizationService.Format("TvGuideProgrammeCount", rows.Count);

        if (rows.Count > 0)
        {
            ProgrammeList.Visibility = Visibility.Visible;
            EmptyFilteredPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            ProgrammeList.Visibility = Visibility.Collapsed;
            ShowFilteredEmptyState(schedule, catalog, now);
        }

        UpdateWatchButton();
    }

    private void ShowFilteredEmptyState(
        TvScheduleIndex schedule,
        IReadOnlyList<StreamChannel> catalog,
        DateTimeOffset now)
    {
        EmptyFilteredPanel.Visibility = Visibility.Visible;
        BindChannelButton.Visibility = Visibility.Collapsed;
        ExpiredSettingsButton.Visibility = Visibility.Collapsed;

        var hasSearch = !string.IsNullOrWhiteSpace(SearchBox.Text);
        if (hasSearch)
        {
            EmptyFilteredText.Text = LocalizationService.Get("TvGuideNoSearchMatches");
            return;
        }

        if (schedule.CoverageEnd is not { } end || end <= now)
        {
            EmptyFilteredText.Text = LocalizationService.Get("TvScheduleStatusEnded");
            ExpiredSettingsButton.Visibility = Visibility.Visible;
            return;
        }

        if (_scope == TvGuideScope.SelectedChannel && _selectedChannel is { } channel)
        {
            if (schedule.ChannelFor(channel.Url) is null)
            {
                EmptyFilteredText.Text = LocalizationService.Get("TvGuideChannelUnmatched");
                BindChannelButton.Visibility = Visibility.Visible;
            }
            else
            {
                EmptyFilteredText.Text = LocalizationService.Get("TvScheduleEmpty");
            }

            return;
        }

        var hasEligiblePinned = catalog.Any(channel => channel.Pinned && TvScheduleMatcher.IsEligible(channel));
        EmptyFilteredText.Text = LocalizationService.Get(
            hasEligiblePinned ? "TvScheduleEmpty" : "TvGuideNoPinnedChannels");
    }

    private void UpdateHeaderSummary(TvScheduleIndex schedule, DateTimeOffset now)
    {
        if (!schedule.HasSchedule)
        {
            SummaryText.Text = LocalizationService.Get("TvScheduleStatusNone");
            return;
        }

        if (schedule.CoverageEnd is not { } end || end <= now)
        {
            SummaryText.Text = LocalizationService.Get("TvScheduleStatusEnded");
            return;
        }

        SummaryText.Text = LocalizationService.Format(
            "TvGuideCoverageSummary",
            end.ToLocalTime().ToString("g", CultureInfo.CurrentUICulture));
    }

    private StreamChannel? ResolveChannel(StreamChannel? candidate)
    {
        if (candidate is null || !TvScheduleMatcher.IsEligible(candidate))
        {
            return null;
        }

        return _getCatalog().FirstOrDefault(channel => channel.Id == candidate.Id) ?? candidate;
    }

    private StreamChannel? WatchTarget() =>
        (ProgrammeList.SelectedItem as TvGuideRowView)?.Entry.Channel
        ?? (_scope == TvGuideScope.SelectedChannel ? _selectedChannel : null);

    private void UpdateWatchButton() => WatchButton.IsEnabled = WatchTarget() is not null;

    private void UpdateSearchWatermark()
    {
        var empty = string.IsNullOrEmpty(SearchBox.Text);
        SearchWatermark.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearSearchButton.IsEnabled = !empty;
    }

    private static void StyleViewTab(Button tab, bool selected)
    {
        tab.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        tab.SetResourceReference(ForegroundProperty, selected ? "TextBrush" : "MutedBrush");
        if (selected)
        {
            tab.SetResourceReference(BorderBrushProperty, "AccentBrush");
        }
        else
        {
            tab.BorderBrush = Brushes.Transparent;
        }
    }

    private void SelectedChannelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedChannel is null)
        {
            return;
        }

        _scope = TvGuideScope.SelectedChannel;
        RefreshView();
    }

    private void PinnedChannelsButton_Click(object sender, RoutedEventArgs e)
    {
        _scope = TvGuideScope.PinnedChannels;
        RefreshView();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshView();

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void ProgrammeList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateWatchButton();

    private void ProgrammeList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!VisualAncestry.IsInsideItem(e.OriginalSource as DependencyObject, ProgrammeList))
        {
            return;
        }

        if (ProgrammeList.SelectedItem is TvGuideRowView row)
        {
            HandlerBoundary.Run("TvGuideWindow.DoubleClickWatch", () => _watchChannel(row.Entry.Channel));
        }
    }

    private void Watch_Click(object sender, RoutedEventArgs e)
    {
        if (WatchTarget() is { } channel)
        {
            HandlerBoundary.Run("TvGuideWindow.Watch", () => _watchChannel(channel));
        }
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => _openSettings();

    private void BindChannel_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedChannel is { } channel)
        {
            HandlerBoundary.Run("TvGuideWindow.BindChannel", async () =>
            {
                await _editBinding(channel);
                RefreshView();
            });
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && SearchBox.IsKeyboardFocusWithin && !string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.Clear();
            e.Handled = true;
        }
    }

    public sealed class TvGuideRowView
    {
        internal TvGuideRowView(TvGuideEntry entry, bool showChannelName)
        {
            Entry = entry;
            TimeRange = FormatTimeRange(entry.Programme);
            ProgrammeTitle = entry.Programme.Title;
            ChannelTitle = showChannelName ? StreamTitleFormatter.Display(entry.Channel.Title) : string.Empty;
            ChannelVisibility = showChannelName ? Visibility.Visible : Visibility.Collapsed;
            NowVisibility = entry.IsOnNow ? Visibility.Visible : Visibility.Collapsed;
            TimeWeight = entry.IsOnNow ? FontWeights.SemiBold : FontWeights.Normal;
            TitleWeight = entry.IsOnNow ? FontWeights.SemiBold : FontWeights.Normal;
        }

        internal TvGuideEntry Entry { get; }
        public string TimeRange { get; }
        public string ProgrammeTitle { get; }
        public string ChannelTitle { get; }
        public Visibility ChannelVisibility { get; }
        public Visibility NowVisibility { get; }
        public FontWeight TimeWeight { get; }
        public FontWeight TitleWeight { get; }

        private static string FormatTimeRange(TvProgramme programme)
        {
            var localStart = programme.Start.ToLocalTime();
            var localStop = programme.Stop.ToLocalTime();
            var culture = CultureInfo.CurrentUICulture;
            var today = DateTimeOffset.Now.ToLocalTime().Date;
            var dayPrefix = localStart.Date == today
                ? string.Empty
                : localStart.ToString("ddd ", culture);
            return $"{dayPrefix}{localStart.ToString("t", culture)} - {localStop.ToString("t", culture)}";
        }
    }
}
