using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

// A single Recently-played row. Title/PlayedAt/Track are already display-formatted by the caller.
// Playable is false when the channel id no longer resolves in the catalog, so the row is a dimmed,
// non-playable label (SP-0019): it is never reopened from a stored address.
internal sealed record HistoryRowView(Guid ChannelId, string Title, string PlayedAt, string? Track, bool Playable)
{
    // STRWIN-0417 (S06-5): the sort key of the "last played" column, higher is later. PlayedAt is display text and
    // orders 10/1 before 9/1.
    public int PlayedOrder { get; init; }
    public string TrackText => Track ?? string.Empty;
    public Visibility TrackVisibility =>
        string.IsNullOrWhiteSpace(Track) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility UnavailableVisibility => Playable ? Visibility.Collapsed : Visibility.Visible;
    public double RowOpacity => Playable ? 1.0 : 0.55;
}

// SP-0019: shows the local, bounded listening history. Play resolves the channel id against the current
// catalog (a removed channel stays a non-playable label); Clear empties the whole history after confirm.
public partial class ListeningHistoryWindow : Window
{
    private readonly Func<Guid, Task> _play;
    private readonly Func<Task> _clear;
    private readonly ObservableCollection<HistoryRowView> _rows;

    internal ListeningHistoryWindow(IReadOnlyList<HistoryRowView> rows, Func<Guid, Task> play, Func<Task> clear)
    {
        _play = play;
        _clear = clear;
        // The history arrives newest first (ListeningHistory.RecordPlay), so the position is the time order.
        _rows = new ObservableCollection<HistoryRowView>(
            rows.Select((row, index) => row with { PlayedOrder = rows.Count - index }));
    }

    public new bool? ShowDialog()
    {
        Guid? pendingPlayId = null;
        try
        {
            KitDialogHelper.ShowModalCanvas(
                Owner,
                "history",
                LocalizationService.Get("HistoryTitle"),
                defaultWidth: 620,
                defaultHeight: 480,
                minWidth: 480,
                minHeight: 360,
                createBody: session => BuildKitBody(session, id => pendingPlayId = id),
                helpSurface: "history");
        }
        finally
        {
            Close();
        }

        if (pendingPlayId is { } channelId)
        {
            HandlerBoundary.Run(nameof(ListeningHistoryWindow), () => _play(channelId));
            return true;
        }

        return false;
    }

    private FrameworkElement BuildKitBody(IPageSession session, Action<Guid> requestPlay)
    {
        var gap = KitDialogHelper.MetricGap();
        var groupGap = KitDialogHelper.MetricGroupGap();
        var grid = new Grid { Margin = KitDialogHelper.DialogPadding() };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var byId = new Dictionary<string, HistoryRowView>(StringComparer.Ordinal);
        KitList? list = null;
        KitCommandBar? bar = null;

        CommandContext BuildContext()
        {
            var keys = list?.Selection.Keys ?? [];
            var selected = new List<object>(keys.Count);
            foreach (var key in keys)
            {
                if (byId.TryGetValue(key, out var item))
                {
                    selected.Add(item);
                }
            }

            return new CommandContext(keys, selected, session);
        }

        var playCommand = new KitCommand("play", LocalizationService.Get("Play"), ctx =>
        {
            if (ctx.SelectedRows.FirstOrDefault() is HistoryRowView { Playable: true } view)
            {
                requestPlay(view.ChannelId);
                session.CloseWindow(true);
            }

            return Task.CompletedTask;
        })
        {
            Glyph = "media.play",
            Rank = CommandRank.Primary,
            NeedsSelection = true,
            SingleSelection = true,
            Place = CommandPlace.Bar | CommandPlace.RowMenu,
            CanRun = ctx => ctx.SelectedRows.FirstOrDefault() is HistoryRowView { Playable: true },
            DisabledReason = _ => LocalizationService.Get("HistoryUnavailable")
        };

        var clearCommand = new KitCommand("clear", LocalizationService.Get("HistoryClear"), async _ =>
        {
            var title = LocalizationService.Get("HistoryTitle");
            if (_rows.Count == 0)
            {
                await session.ShowAsync(new QuestionDialog(
                    "history-clear-none",
                    title,
                    LocalizationService.Get("HistoryClearNone"))
                {
                    Severity = Tone.Info,
                    Answers =
                    [
                        new DialogAnswer("close", LocalizationService.Get("Close"), AnswerRole.Cancel) { IsDefault = true }
                    ]
                });
                return;
            }

            var confirm = await session.ShowAsync(new QuestionDialog(
                "history-clear-confirm",
                title,
                LocalizationService.Get("HistoryClearConfirm"))
            {
                Severity = Tone.Warning,
                Answers =
                [
                    new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel) { IsDefault = true },
                    new DialogAnswer("clear", LocalizationService.Get("HistoryClear"), AnswerRole.Destructive)
                ]
            });
            if (!confirm.IsAffirmative)
            {
                return;
            }

            await _clear();
            _rows.Clear();
            if (list is not null)
            {
                await list.RefreshAsync();
            }

            bar?.Refresh();
        })
        {
            Glyph = "action.clear-all",
            Rank = CommandRank.Destructive,
            Place = CommandPlace.Bar
        };

        var spec = new ListSpec<HistoryRowView>(
            "history-list",
            row => row.ChannelId.ToString(),
            _ =>
            {
                var snapshot = _rows.ToArray();
                byId.Clear();
                foreach (var item in snapshot)
                {
                    byId[item.ChannelId.ToString()] = item;
                }

                return Task.FromResult<IReadOnlyList<HistoryRowView>>(snapshot);
            })
        {
            Empty = () => new EmptyState(LocalizationService.Get("HistoryEmpty")),
            DefaultCommand = "play",
            RowTone = row => row.Playable ? Tone.Neutral : Tone.Warning,
            Columns =
            [
                new ListColumn<HistoryRowView>("title", LocalizationService.Get("FieldTitle"), row => row.Title)
                {
                    Weight = 2.0,
                    Required = true,
                    Secondary = row => !row.Playable ? LocalizationService.Get("HistoryUnavailable") : row.Track
                },
                new ListColumn<HistoryRowView>("played", LocalizationService.Get("FieldLastPlayed"), row => row.PlayedAt)
                {
                    MinWidth = 140,
                    Weight = 1.0,
                    SortKey = row => row.PlayedOrder
                }
            ],
            Commands = [playCommand, clearCommand]
        };

        bar = new KitCommandBar([playCommand, clearCommand], BuildContext);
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

        grid.Loaded += (_, _) => HandlerBoundary.Run(nameof(ListeningHistoryWindow), () => list.RefreshAsync());
        return grid;
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is not HistoryRowView view)
            {
                return;
            }

            // Close first so playback (inline audio, or a new video window owned by the main window) is visible.
            var channelId = view.ChannelId;
            Close();
            await _play(channelId);
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(Play_Click), exception);
        }
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // APP-BEHAVIOUR rule 5 (SP-0114): nothing to clear is a message, never a silent no-op and never a
            // confirmation of nothing - the same answer the catalog purge gives (MainWindow.CatalogPurge.cs).
            if (_rows.Count == 0)
            {
                MessageBox.Show(
                    this,
                    LocalizationService.Get("HistoryClearNone"),
                    LocalizationService.Get("HistoryTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var confirmed = MessageBox.Show(
                this,
                LocalizationService.Get("HistoryClearConfirm"),
                LocalizationService.Get("HistoryTitle"),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);
            if (confirmed != MessageBoxResult.OK)
            {
                return;
            }

            await _clear();
            _rows.Clear();
            UpdateEmptyState();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(Clear_Click), exception);
        }
    }

    private void UpdateEmptyState()
    {
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryList.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
