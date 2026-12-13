using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

internal sealed record HiddenChannelView(string Title, string RedactedUrl, string Url);

// SP-0020: lists the user's hidden catalog channels and lets them unhide one at a time. Unhide only ever
// removes a URL from the hidden set; the channel record (pin/order/collection/play-mark) is untouched.
public partial class HiddenChannelsWindow : Window
{
    private readonly Func<string, Task> _unhide;
    private readonly ObservableCollection<HiddenChannelView> _rows;

    internal HiddenChannelsWindow(IReadOnlyList<HiddenChannelView> rows, Func<string, Task> unhide)
    {
        InitializeComponent();
        _unhide = unhide;
        _rows = new ObservableCollection<HiddenChannelView>(rows);
        HiddenList.ItemsSource = _rows;
        UpdateEmptyState();
    }

    public new bool? ShowDialog()
    {
        KitDialogHelper.ShowModalCanvas(
            Owner,
            "hidden-channels",
            LocalizationService.Get("ManageHiddenTitle"),
            defaultWidth: 600,
            defaultHeight: 440,
            minWidth: 460,
            minHeight: 340,
            createBody: BuildKitBody,
            helpSurface: "hidden-channels");
        return false;
    }

    private FrameworkElement BuildKitBody(IPageSession session)
    {
        var gap = KitDialogHelper.MetricGap();
        var groupGap = KitDialogHelper.MetricGroupGap();
        var grid = new Grid { Margin = KitDialogHelper.DialogPadding() };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var byUrl = new Dictionary<string, HiddenChannelView>(StringComparer.Ordinal);
        KitList? list = null;
        KitCommandBar? bar = null;

        CommandContext BuildContext()
        {
            var keys = list?.Selection.Keys ?? [];
            var selected = new List<object>(keys.Count);
            foreach (var key in keys)
            {
                if (byUrl.TryGetValue(key, out var item))
                {
                    selected.Add(item);
                }
            }

            return new CommandContext(keys, selected, session);
        }

        var unhideCommand = new KitCommand("unhide", LocalizationService.Get("Unhide"), async ctx =>
        {
            if (ctx.SelectedRows.FirstOrDefault() is not HiddenChannelView view)
            {
                return;
            }

            await _unhide(view.Url);
            _rows.Remove(view);
            if (list is not null)
            {
                await list.RefreshAsync();
            }

            bar?.Refresh();
        })
        {
            Glyph = "action.unhide",
            Rank = CommandRank.Primary,
            NeedsSelection = true,
            SingleSelection = true,
            Place = CommandPlace.Bar | CommandPlace.RowMenu
        };

        var spec = new ListSpec<HiddenChannelView>(
            "hidden-channels-list",
            row => row.Url,
            _ =>
            {
                var snapshot = _rows.ToArray();
                byUrl.Clear();
                foreach (var item in snapshot)
                {
                    byUrl[item.Url] = item;
                }

                return Task.FromResult<IReadOnlyList<HiddenChannelView>>(snapshot);
            })
        {
            Empty = () => new EmptyState(LocalizationService.Get("HiddenChannelsEmpty")),
            DefaultCommand = "unhide",
            Columns =
            [
                new ListColumn<HiddenChannelView>("title", LocalizationService.Get("FieldTitle"), row => row.Title)
                {
                    Weight = 1.5,
                    Required = true
                },
                new ListColumn<HiddenChannelView>("address", LocalizationService.Get("FieldAddress"), row => row.RedactedUrl)
                {
                    Weight = 2.0,
                    LtrValue = true,
                    Trim = ColumnTrim.Middle
                }
            ],
            Commands = [unhideCommand]
        };

        bar = new KitCommandBar([unhideCommand], BuildContext);
        Grid.SetRow(bar, 0);

        list = new KitList(spec, session, null) { Margin = new Thickness(0, gap, 0, 0) };
        Grid.SetRow(list, 1);
        list.Selection.Changed += (_, _) => bar.Refresh();

        var answerRow = new KitAnswerRow(
            [
                new KitCommand("close", LocalizationService.Get("Close"), _ =>
                {
                    session.CloseWindow(false);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.cancel"
                }
            ],
            () => new CommandContext([], [], session))
        {
            Margin = new Thickness(0, groupGap, 0, 0)
        };
        Grid.SetRow(answerRow, 2);

        grid.Children.Add(bar);
        grid.Children.Add(list);
        grid.Children.Add(answerRow);

        grid.Loaded += (_, _) => HandlerBoundary.Run(nameof(HiddenChannelsWindow), () => list.RefreshAsync());
        return grid;
    }

    private async void Unhide_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is not HiddenChannelView view)
            {
                return;
            }

            await _unhide(view.Url);
            _rows.Remove(view);
            UpdateEmptyState();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(Unhide_Click), exception);
        }
    }

    private void UpdateEmptyState()
    {
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HiddenList.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
