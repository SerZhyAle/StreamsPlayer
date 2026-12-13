using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>One row of the manage-collections list; only the name is editable in place.</summary>
internal sealed class CollectionRowView : INotifyPropertyChanged
{
    private string _name;

    internal CollectionRowView(ChannelCollection collection)
    {
        Id = collection.Id;
        _name = collection.Name;
        Count = collection.ChannelIds.Count;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal Guid Id { get; }
    internal int Count { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (_name == value)
            {
                return;
            }

            _name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    public string CountText => LocalizationService.Format("CollectionCount", Count);
}

// SP-0017: create, rename and delete collections. Deleting a collection never deletes a channel, so the
// confirmation says exactly that; renaming is rejected (and reverted) when the name is blank or taken.
public partial class CollectionsWindow : Window
{
    private readonly Func<IReadOnlyList<ChannelCollection>> _read;
    private readonly Func<string, Task<bool>> _create;
    private readonly Func<Guid, string, Task<bool>> _rename;
    private readonly Func<Guid, Task> _delete;
    private readonly ObservableCollection<CollectionRowView> _rows = [];

    internal CollectionsWindow(
        Func<IReadOnlyList<ChannelCollection>> read,
        Func<string, Task<bool>> create,
        Func<Guid, string, Task<bool>> rename,
        Func<Guid, Task> delete)
    {
        InitializeComponent();
        _read = read;
        _create = create;
        _rename = rename;
        _delete = delete;
        Reload();
    }

    public new bool? ShowDialog()
    {
        try
        {
            KitDialogHelper.ShowModalCanvas(
                Owner,
                "collections",
                LocalizationService.Get("CollectionManageTitle"),
                defaultWidth: 560,
                defaultHeight: 460,
                minWidth: 460,
                minHeight: 360,
                createBody: BuildKitBody,
                helpSurface: "collections");
        }
        finally
        {
            // This window is only the carrier of the dialog and is never shown. Left open it closes with its owner, and
            // its OnClosing would then save the names it read at the start over the ones given in the dialog.
            _closingAfterRenameCommit = true;
            Close();
        }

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
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var currentRows = new Dictionary<string, CollectionRowView>(StringComparer.Ordinal);
        IReadOnlyList<CollectionRowView> ReadKitRows()
        {
            var listRows = _read().Select(collection => new CollectionRowView(collection)).ToArray();
            currentRows.Clear();
            foreach (var item in listRows)
            {
                currentRows[item.Id.ToString()] = item;
            }

            return listRows;
        }

        KitList? list = null;
        KitCommandBar? commandBar = null;

        CommandContext BuildContext()
        {
            var keys = list?.Selection.Keys ?? [];
            var selected = new List<object>(keys.Count);
            foreach (var key in keys)
            {
                if (currentRows.TryGetValue(key, out var item))
                {
                    selected.Add(item);
                }
            }

            return new CommandContext(keys, selected, session);
        }

        var renameCommand = new KitCommand("rename", LocalizationService.Get("CollectionRename"), ctx =>
        {
            if (list is not null && ctx.SelectedKeys.Count == 1)
            {
                list.BeginEdit(ctx.SelectedKeys[0], "name");
            }

            return Task.CompletedTask;
        })
        {
            Glyph = "app.settings",
            Shortcut = "F2",
            NeedsSelection = true,
            SingleSelection = true,
            Place = CommandPlace.Bar | CommandPlace.RowMenu
        };

        var deleteCommand = new KitCommand("delete", LocalizationService.Get("CollectionDelete"), async ctx =>
        {
            if (ctx.SelectedRows.FirstOrDefault() is not CollectionRowView row)
            {
                return;
            }

            await _delete(row.Id);
            if (list is not null)
            {
                await list.RefreshAsync();
            }

            commandBar?.Refresh();
        })
        {
            Glyph = "action.delete",
            Rank = CommandRank.Destructive,
            NeedsSelection = true,
            SingleSelection = true,
            Place = CommandPlace.Bar | CommandPlace.RowMenu,
            Confirm = ctx => ctx.SelectedRows.FirstOrDefault() is not CollectionRowView row
                ? null!
                : new QuestionDialog(
                    "collection-delete-confirm",
                    LocalizationService.Get("CollectionManageTitle"),
                    LocalizationService.Format("CollectionDeleteConfirm", row.Name))
                {
                    Severity = Tone.Warning,
                    Answers =
                    [
                        new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel) { IsDefault = true },
                        new DialogAnswer("delete", LocalizationService.Get("CollectionDelete"), AnswerRole.Destructive)
                    ]
                }
        };

        var spec = new ListSpec<CollectionRowView>(
            "collections-list",
            row => row.Id.ToString(),
            _ => Task.FromResult(ReadKitRows()))
        {
            Empty = () => new EmptyState(LocalizationService.Get("CollectionsEmpty")),
            DefaultCommand = "rename",
            Columns =
            [
                new ListColumn<CollectionRowView>("name", LocalizationService.Get("CollectionRename"), row => row.Name)
                {
                    Weight = 2.0,
                    Required = true,
                    Editor = new TextCellEditor<CollectionRowView>
                    {
                        Initial = row => row.Name,
                        Commit = async (row, fresh) =>
                        {
                            if (string.Equals(row.Name, fresh, StringComparison.Ordinal))
                            {
                                return null;
                            }

                            if (!await _rename(row.Id, fresh))
                            {
                                return LocalizationService.Get("CollectionNameInvalid");
                            }

                            row.Name = fresh;
                            return null;
                        }
                    }
                },
                new ListColumn<CollectionRowView>("count", LocalizationService.Get("FieldCollections"), row => row.CountText)
                {
                    MinWidth = 110,
                    Weight = 0.8
                }
            ],
            Commands = [renameCommand, deleteCommand]
        };

        list = new KitList(spec, session, null) { Margin = new Thickness(0, gap, 0, gap) };
        Grid.SetRow(list, 1);

        commandBar = new KitCommandBar([renameCommand, deleteCommand], BuildContext);
        Grid.SetRow(commandBar, 2);
        list.Selection.Changed += (_, _) => commandBar.Refresh();

        var newNameBox = new KitTextBox
        {
            Placeholder = LocalizationService.Get("CollectionNew"),
            MaxLength = ChannelCollections.MaximumNameLength,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(newNameBox, LocalizationService.Get("CollectionNew"));

        async Task CreateFromKitAsync()
        {
            if (!await _create(newNameBox.Text))
            {
                await session.ShowAsync(new QuestionDialog(
                    "collection-name-invalid",
                    LocalizationService.Get("CollectionManageTitle"),
                    LocalizationService.Get("CollectionNameInvalid"))
                {
                    Severity = Tone.Warning,
                    Answers =
                    [
                        new DialogAnswer("close", LocalizationService.Get("Close"), AnswerRole.Cancel) { IsDefault = true }
                    ]
                });
                return;
            }

            newNameBox.Clear();
            await list.RefreshAsync();
            commandBar.Refresh();
        }

        var createBar = new KitCommandBar(
            [
                new KitCommand("create", LocalizationService.Get("CollectionCreate"), _ => CreateFromKitAsync())
                {
                    Glyph = "action.add",
                    Rank = CommandRank.Primary
                }
            ],
            () => new CommandContext([], [], session))
        {
            Margin = new Thickness(gap, 0, 0, 0)
        };

        newNameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                HandlerBoundary.Run(nameof(CollectionsWindow), CreateFromKitAsync);
            }
        };

        var createRow = new Grid();
        createRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        createRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(newNameBox, 0);
        Grid.SetColumn(createBar, 1);
        createRow.Children.Add(newNameBox);
        createRow.Children.Add(createBar);
        Grid.SetRow(createRow, 0);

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
        Grid.SetRow(answerRow, 3);

        grid.Children.Add(createRow);
        grid.Children.Add(list);
        grid.Children.Add(commandBar);
        grid.Children.Add(answerRow);

        grid.Loaded += (_, _) =>
        {
            newNameBox.Focus();
            HandlerBoundary.Run(nameof(CollectionsWindow), () => list.RefreshAsync());
        };

        return grid;
    }

    private void Reload()
    {
        _rows.Clear();
        foreach (var collection in _read())
        {
            _rows.Add(new CollectionRowView(collection));
        }

        CollectionList.ItemsSource = _rows;
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CollectionList.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await _create(NewNameBox.Text))
            {
                MessageBox.Show(this, LocalizationService.Get("CollectionNameInvalid"), Title,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            NewNameBox.Clear();
            Reload();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(Create_Click), exception);
        }
    }

    private async void Rename_KeyDown(object sender, KeyEventArgs e)
    {
        try
        {
            if (e.Key == Key.Enter && sender is TextBox box)
            {
                e.Handled = true;
                await ApplyRenameAsync(box);
            }
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(Rename_KeyDown), exception);
        }
    }

    private async void Rename_LostFocus(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is TextBox box)
            {
                await ApplyRenameAsync(box);
            }
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(Rename_LostFocus), exception);
        }
    }

    private async Task ApplyRenameAsync(TextBox box)
    {
        if (box.Tag is CollectionRowView row)
        {
            await ApplyRenameAsync(row, box.Text);
        }
    }

    private async Task ApplyRenameAsync(CollectionRowView row, string name)
    {
        var current = _read().FirstOrDefault(collection => collection.Id == row.Id);
        if (current is null || string.Equals(current.Name, name, StringComparison.Ordinal))
        {
            return;
        }

        if (!await _rename(row.Id, name))
        {
            // Blank or duplicate: put the stored name back so the list never shows an unsaved edit.
            row.Name = current.Name;
            MessageBox.Show(this, LocalizationService.Get("CollectionNameInvalid"), Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool _closingAfterRenameCommit;

    /// <summary>
    /// SP-0161 (APP-BEHAVIOUR rule 1): the exits are one path. The Close button commits a pending rename
    /// because it takes focus, so Escape and the close box commit it too - the close is held while the
    /// commit runs, then taken. A refused name reverts with its warning, the same answer Enter gives.
    /// </summary>
    protected override async void OnClosing(CancelEventArgs e)
    {
        try
        {
            if (_closingAfterRenameCommit)
            {
                base.OnClosing(e);
                return;
            }

            var pending = PendingRenames().ToList();
            if (pending.Count == 0)
            {
                base.OnClosing(e);
                return;
            }

            e.Cancel = true;
            foreach (var row in pending)
            {
                await ApplyRenameAsync(row, row.Name);
            }

            _closingAfterRenameCommit = true;
            Close();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(OnClosing), exception);
        }
    }

    private IEnumerable<CollectionRowView> PendingRenames()
    {
        var stored = _read().ToDictionary(collection => collection.Id, collection => collection.Name);
        return _rows.Where(row => stored.TryGetValue(row.Id, out var name)
            && !string.Equals(name, row.Name, StringComparison.Ordinal));
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is not CollectionRowView row)
            {
                return;
            }

            if (MessageBox.Show(this, LocalizationService.Format("CollectionDeleteConfirm", row.Name), Title,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }

            await _delete(row.Id);
            Reload();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(Delete_Click), exception);
        }
    }
}
