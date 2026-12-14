using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

internal enum TvScheduleBindingChoice
{
    Automatic,
    None,
    Channel
}

/// <summary>
/// SP-0075: the user's own answer to "which schedule channel is this?" - the fix for a missed or wrong
/// name match. Only collects the answer; the owner stores it.
/// </summary>
public partial class TvScheduleBindingWindow : Window
{
    private const int MaximumListed = 500;

    private readonly IReadOnlyList<Option> _options = [];
    private readonly IReadOnlyList<TvScheduleChannel> _channels;
    private readonly string _channelTitle;
    private readonly string? _currentId;

    internal TvScheduleBindingWindow(string channelTitle, IReadOnlyList<TvScheduleChannel> channels, string? currentId)
    {
        _channelTitle = channelTitle;
        _channels = channels;
        _currentId = currentId;
    }

    public new bool? ShowDialog()
    {
        Choice = TvScheduleBindingChoice.Automatic;
        SelectedChannelId = null;
        try
        {
            var result = KitDialogHelper.ShowModalCanvas(
                Owner,
                "tv-schedule-binding",
                LocalizationService.Get("TvScheduleBindingTitle"),
                defaultWidth: 560,
                defaultHeight: 500,
                minWidth: 480,
                minHeight: 380,
                createBody: BuildKitBody,
                helpSurface: "tv-schedule-binding");
            return result is true;
        }
        finally
        {
            Close();
        }
    }

    private FrameworkElement BuildKitBody(IPageSession session)
    {
        var gap = KitDialogHelper.MetricGap();
        var groupGap = KitDialogHelper.MetricGroupGap();
        var grid = new Grid { Margin = KitDialogHelper.DialogPadding() };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var hintBlock = new TextBlock
        {
            Text = LocalizationService.Format("TvScheduleBindingHint", _channelTitle),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, gap)
        };
        hintBlock.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        Grid.SetRow(hintBlock, 0);
        grid.Children.Add(hintBlock);

        var searchPrompt = LocalizationService.Get("TvScheduleBindingSearch");
        var searchBox = new KitTextBox
        {
            Placeholder = searchPrompt,
            ToolTip = searchPrompt
        };
        AutomationProperties.SetName(searchBox, searchPrompt);
        Grid.SetRow(searchBox, 1);
        grid.Children.Add(searchBox);

        var listBox = new ListBox
        {
            Margin = new Thickness(0, gap, 0, 0)
        };
        listBox.SetResourceReference(FrameworkElement.StyleProperty, "Dialog.QuestionDetailsList");
        AutomationProperties.SetName(listBox, LocalizationService.Get("TvScheduleBindingTitle"));
        Grid.SetRow(listBox, 2);
        grid.Children.Add(listBox);

        var options = _channels
            .Select(channel => new Option(channel.Id, channel.Names.Count > 0
                ? $"{channel.Names[0]}  ·  {channel.Id}"
                : channel.Id))
            .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        List<Option> FilterOptions(string text)
        {
            var term = text.Trim();
            return (term.Length == 0
                    ? options
                    : options.Where(option => option.Label.Contains(term, StringComparison.CurrentCultureIgnoreCase)))
                .Take(MaximumListed)
                .ToList();
        }

        var initialList = FilterOptions(string.Empty);
        if (_currentId is not null && options.FirstOrDefault(option => option.Id == _currentId) is { } current)
        {
            listBox.ItemsSource = initialList.Any(option => option.Id == current.Id)
                ? initialList
                : new List<Option>(MaximumListed) { current }
                    .Concat(initialList.Take(MaximumListed - 1))
                    .ToList();
            listBox.SelectedItem = current;
            listBox.ScrollIntoView(current);
        }
        else
        {
            listBox.ItemsSource = initialList;
        }

        var answerRow = new KitAnswerRow(
            [
                new KitCommand("automatic", LocalizationService.Get("TvScheduleBindingAutomatic"), _ =>
                {
                    Choice = TvScheduleBindingChoice.Automatic;
                    SelectedChannelId = null;
                    session.CloseWindow(true);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.reset",
                    Hint = LocalizationService.Get("TvScheduleBindingAutomaticTip")
                },
                new KitCommand("none", LocalizationService.Get("TvScheduleBindingNone"), _ =>
                {
                    Choice = TvScheduleBindingChoice.None;
                    SelectedChannelId = null;
                    session.CloseWindow(true);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "system.none",
                    Hint = LocalizationService.Get("TvScheduleBindingNoneTip")
                },
                new KitCommand("cancel", LocalizationService.Get("Cancel"), _ =>
                {
                    session.CloseWindow(false);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.cancel"
                },
                new KitCommand("bind", LocalizationService.Get("TvScheduleBindingApply"), _ =>
                {
                    if (listBox.SelectedItem is Option option)
                    {
                        Choice = TvScheduleBindingChoice.Channel;
                        SelectedChannelId = option.Id;
                        session.CloseWindow(true);
                    }

                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.confirm",
                    Rank = CommandRank.Primary,
                    CanRun = _ => listBox.SelectedItem is Option
                }
            ],
            () => new CommandContext([], [], session))
        {
            Margin = new Thickness(0, groupGap, 0, 0)
        };
        Grid.SetRow(answerRow, 3);
        grid.Children.Add(answerRow);

        searchBox.TextChanged += (_, _) => listBox.ItemsSource = FilterOptions(searchBox.Text);
        listBox.SelectionChanged += (_, _) => answerRow.Refresh();
        listBox.MouseDoubleClick += (_, e) =>
        {
            if (!VisualAncestry.IsInsideItem(e.OriginalSource as DependencyObject, listBox))
            {
                return;
            }

            if (listBox.SelectedItem is Option option)
            {
                Choice = TvScheduleBindingChoice.Channel;
                SelectedChannelId = option.Id;
                session.CloseWindow(true);
            }
        };
        grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                searchBox.Focus();
                searchBox.SelectAll();
                e.Handled = true;
            }
        };
        grid.Loaded += (_, _) => searchBox.Focus();

        return grid;
    }

    internal TvScheduleBindingChoice Choice { get; private set; } = TvScheduleBindingChoice.Automatic;

    /// <summary>The chosen schedule channel; null for Automatic and for No schedule.</summary>
    internal string? SelectedChannelId { get; private set; }

    private void Filter(string text)
    {
        var term = text.Trim();
        // Capped: a national guide lists thousands of channels, and a list that long is searched, not scrolled.
        ChannelList.ItemsSource = (term.Length == 0
                ? _options
                : _options.Where(option => option.Label.Contains(term, StringComparison.CurrentCultureIgnoreCase)))
            .Take(MaximumListed)
            .ToList();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Filter(SearchBox.Text);

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void ChannelList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        BindButton.IsEnabled = ChannelList.SelectedItem is Option;

    private void ChannelList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // SP-0161: the scrollbar and the empty area are not items, so they must not bind; only a
        // double-click on a row does (the catalog cards got the same guard in SP-0132 R2).
        if (!VisualAncestry.IsInsideItem(e.OriginalSource as DependencyObject, (DependencyObject)sender))
        {
            return;
        }

        if (ChannelList.SelectedItem is Option)
        {
            Bind_Click(sender, e);
        }
    }

    private void Automatic_Click(object sender, RoutedEventArgs e) => Commit(TvScheduleBindingChoice.Automatic, null);

    private void None_Click(object sender, RoutedEventArgs e) => Commit(TvScheduleBindingChoice.None, null);

    private void Bind_Click(object sender, RoutedEventArgs e)
    {
        if (ChannelList.SelectedItem is Option option)
        {
            Commit(TvScheduleBindingChoice.Channel, option.Id);
        }
    }

    private void Commit(TvScheduleBindingChoice choice, string? id)
    {
        Choice = choice;
        SelectedChannelId = id;
        DialogResult = true;
    }

    // Public: WPF binds DisplayMemberPath by reflection and cannot read a non-public type.
    // ToString: the kit's Dialog.QuestionDetailsList template draws the item's own text and wins over that path.
    public sealed record Option(string Id, string Label)
    {
        public override string ToString() => Label;
    }
}
