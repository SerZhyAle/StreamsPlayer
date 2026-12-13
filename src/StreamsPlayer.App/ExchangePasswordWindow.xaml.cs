using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0221 requirement 5: the account's password changed from a signed-in device (DEVICE-EXCHANGE item AT). The
/// old password and the new one twice, the policy stated above the fields, one request at a time (item AW) - the
/// buttons stay disabled until the answer, and a slow answer is shown as waiting and never sent again. The typed
/// values live in the boxes and in character arrays that are cleared the moment the request has been written;
/// they are never kept in a string, a field or a log.
/// </summary>
public partial class ExchangePasswordWindow : Window
{
    private void ExchangeHelp_Click(object sender, RoutedEventArgs e)
        => ExchangeHelp.Open(this, ExchangePortalPage.Account);

    private readonly ExchangeSourceService _exchange;
    private CancellationTokenSource? _waiting;
    private bool _busy;

    internal ExchangePasswordWindow(ExchangeSourceService exchange)
    {
        _exchange = exchange;
        InitializeComponent();
        Loaded += (_, _) => OldBox.Focus();
        // APP-BEHAVIOUR rule 1: the close box is Cancel. Closing mid-request stops the wait exactly as Cancel does -
        // the request, if it left, is not sent again (SP-0247).
        Closing += (_, _) => _waiting?.Cancel();
        Closed += (_, _) =>
        {
            OldBox.Clear();
            NewBox.Clear();
            AgainBox.Clear();
        };
    }

    public new bool? ShowDialog()
    {
        Action? onClosed = null;
        KitDialogHelper.ShowModalCanvas(
            Owner,
            "exchange-password",
            LocalizationService.Get("ExchangePasswordTitle"),
            defaultWidth: 540,
            defaultHeight: 380,
            minWidth: 480,
            minHeight: 340,
            createBody: session => BuildKitBody(session, out onClosed),
            helpSurface: "exchange-password",
            onClosed: () => onClosed?.Invoke());
        return false;
    }

    private FrameworkElement BuildKitBody(IPageSession session, out Action onClosed)
    {
        var gap = KitDialogHelper.MetricGap();
        var groupGap = KitDialogHelper.MetricGroupGap();
        var grid = new Grid { Margin = KitDialogHelper.DialogPadding() };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.0, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headerDock = new DockPanel { Margin = new Thickness(0, 0, 0, groupGap) };
        if (HeaderMark.Parent is Panel oldParent)
        {
            oldParent.Children.Remove(HeaderMark);
        }

        DockPanel.SetDock(HeaderMark, Dock.Left);
        headerDock.Children.Add(HeaderMark);
        var ruleText = new TextBlock
        {
            Text = LocalizationService.Get("ExchangePasswordRule"),
            TextWrapping = TextWrapping.Wrap
        };
        ruleText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        headerDock.Children.Add(ruleText);
        Grid.SetRow(headerDock, 0);
        Grid.SetColumnSpan(headerDock, 2);
        grid.Children.Add(headerDock);

        PasswordBox AddSecretRow(int rowIndex, string labelKey)
        {
            var caption = LocalizationService.Get(labelKey);
            var label = new TextBlock
            {
                Text = caption,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, gap, gap)
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
            Grid.SetRow(label, rowIndex);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var box = new PasswordBox { Margin = new Thickness(0, 0, 0, gap) };
            box.SetResourceReference(FrameworkElement.StyleProperty, "Dialog.SecretBox");
            AutomationProperties.SetName(box, caption);
            Grid.SetRow(box, rowIndex);
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            return box;
        }

        var oldBox = AddSecretRow(1, "ExchangePasswordOld");
        var newBox = AddSecretRow(2, "ExchangePasswordNew");
        var againBox = AddSecretRow(3, "ExchangePasswordNewAgain");

        var waitingBar = new ProgressBar
        {
            IsIndeterminate = true,
            Height = 4,
            Margin = new Thickness(0, gap / 2.0, 0, gap),
            Visibility = Visibility.Collapsed
        };
        waitingBar.SetResourceReference(FrameworkElement.StyleProperty, "Dialog.ProgressTrack");
        AutomationProperties.SetName(waitingBar, LocalizationService.Get("ExchangePasswordWaiting"));
        Grid.SetRow(waitingBar, 4);
        Grid.SetColumnSpan(waitingBar, 2);
        grid.Children.Add(waitingBar);

        var statusText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        statusText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        Grid.SetRow(statusText, 5);
        Grid.SetColumnSpan(statusText, 2);
        grid.Children.Add(statusText);

        var busy = false;
        var changed = false;
        CancellationTokenSource? waiting = null;
        KitAnswerRow? answerRow = null;

        void SetRequestBusy(bool isBusy)
        {
            busy = isBusy;
            oldBox.IsEnabled = newBox.IsEnabled = againBox.IsEnabled = !isBusy;
            waitingBar.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
            answerRow?.Refresh();
        }

        async Task RunChangeAsync()
        {
            if (busy || changed)
            {
                return;
            }

            using var old = oldBox.SecurePassword;
            using var fresh = newBox.SecurePassword;
            using var again = againBox.SecurePassword;
            if (old.Length == 0 || fresh.Length == 0)
            {
                statusText.Text = LocalizationService.Get("ExchangePasswordEmpty");
                return;
            }

            var oldCharacters = Read(old);
            var newCharacters = Read(fresh);
            var againCharacters = Read(again);
            try
            {
                if (!newCharacters.AsSpan().SequenceEqual(againCharacters))
                {
                    statusText.Text = LocalizationService.Get("ExchangePasswordMismatch");
                    Array.Clear(oldCharacters);
                    Array.Clear(newCharacters);
                    return;
                }
            }
            finally
            {
                Array.Clear(againCharacters);
            }

            statusText.Text = LocalizationService.Get("ExchangePasswordWaiting");
            SetRequestBusy(true);
            waiting = new CancellationTokenSource();
            ExchangePasswordChangeResult result;
            try
            {
                result = await _exchange.ChangePasswordAsync(oldCharacters, newCharacters, waiting.Token);
            }
            finally
            {
                Array.Clear(oldCharacters);
                Array.Clear(newCharacters);
                waiting.Dispose();
                waiting = null;
                SetRequestBusy(false);
            }

            statusText.Text = LocalizationService.Get(result.Key);
            if (result.Key == ExchangeFailureRows.Unanswered.MessageKey)
            {
                statusText.Text += Environment.NewLine + LocalizationService.Get("ExchangePasswordNotResent");
            }

            if (result.Changed)
            {
                oldBox.Clear();
                newBox.Clear();
                againBox.Clear();
                changed = true;
                answerRow?.Refresh();
            }
            else
            {
                oldBox.Clear();
                oldBox.Focus();
            }
        }

        var exchangeLink = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get("MediaExchange"),
            LocalizationService.Get("MediaExchangeTip"),
            () => ExchangeHelp.Open(Owner, ExchangePortalPage.Account));

        answerRow = new KitAnswerRow(
            [
                new KitCommand("cancel", LocalizationService.Get("Cancel"), _ =>
                {
                    waiting?.Cancel();
                    if (!busy)
                    {
                        session.CloseWindow(false);
                    }

                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.cancel",
                    LiveCaption = () => changed ? LocalizationService.Get("Close") : LocalizationService.Get("Cancel")
                },
                new KitCommand("save", LocalizationService.Get("Save"), _ => RunChangeAsync())
                {
                    Glyph = "action.save",
                    Rank = CommandRank.Primary,
                    Visible = () => !changed,
                    CanRun = _ => !busy
                }
            ],
            () => new CommandContext([], [], session),
            exchangeLink)
        {
            Margin = new Thickness(0, groupGap, 0, 0)
        };
        Grid.SetRow(answerRow, 6);
        Grid.SetColumnSpan(answerRow, 2);
        grid.Children.Add(answerRow);

        grid.PreviewKeyDown += (_, e) =>
        {
            // Enter saves from a password field only; on Cancel or the link it stays that control's own key.
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && !busy && !changed
                && Keyboard.FocusedElement is PasswordBox)
            {
                e.Handled = true;
                HandlerBoundary.Run(nameof(ExchangePasswordWindow), RunChangeAsync);
            }
        };
        grid.Loaded += (_, _) => oldBox.Focus();

        onClosed = () =>
        {
            waiting?.Cancel();
            oldBox.Clear();
            newBox.Clear();
            againBox.Clear();
        };

        return grid;
    }

    private async void Confirm_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_busy)
            {
                return;
            }

            await ChangeAsync();
        }
        catch (Exception exception)
        {
            // The service reports its own refusals as answers; this is a fault in the dialog's own handler.
            HandlerBoundary.Report(nameof(Confirm_Click), exception);
            SetBusy(false);
        }
    }

    private async Task ChangeAsync()
    {
        using var old = OldBox.SecurePassword;
        using var fresh = NewBox.SecurePassword;
        using var again = AgainBox.SecurePassword;
        if (old.Length == 0 || fresh.Length == 0)
        {
            StatusText.Text = LocalizationService.Get("ExchangePasswordEmpty");
            return;
        }

        var oldCharacters = Read(old);
        var newCharacters = Read(fresh);
        var againCharacters = Read(again);
        try
        {
            if (!newCharacters.AsSpan().SequenceEqual(againCharacters))
            {
                StatusText.Text = LocalizationService.Get("ExchangePasswordMismatch");
                Array.Clear(oldCharacters);
                Array.Clear(newCharacters);
                return;
            }
        }
        finally
        {
            Array.Clear(againCharacters);
        }

        StatusText.Text = LocalizationService.Get("ExchangePasswordWaiting");
        SetBusy(true);
        _waiting = new CancellationTokenSource();
        ExchangePasswordChangeResult result;
        try
        {
            // The service clears both arrays once the request is written; whatever happens next, they are cleared.
            result = await _exchange.ChangePasswordAsync(oldCharacters, newCharacters, _waiting.Token);
        }
        finally
        {
            Array.Clear(oldCharacters);
            Array.Clear(newCharacters);
            _waiting.Dispose();
            _waiting = null;
        }

        SetBusy(false);
        StatusText.Text = LocalizationService.Get(result.Key);
        if (result.Key == ExchangeFailureRows.Unanswered.MessageKey)
        {
            // The row is shown as the table words it (item DA: never joined with other text); that nothing was
            // sent again is this window's own note, on its own line.
            StatusText.Text += Environment.NewLine + LocalizationService.Get("ExchangePasswordNotResent");
        }

        if (result.Changed)
        {
            OldBox.Clear();
            NewBox.Clear();
            AgainBox.Clear();
            // The success sentence stays on screen and the dialog turns into its own acknowledgement.
            ConfirmButton.Visibility = Visibility.Collapsed;
            CancelButton.Content = LocalizationService.Get("Close");
            CancelButton.Focus();
        }
        else
        {
            // A refusal left everything as it was: the person may correct and send one more request.
            OldBox.Clear();
            OldBox.Focus();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        // Stops waiting; the request, if it left, is not sent again and its answer is still read by the service.
        _waiting?.Cancel();
        if (!_busy)
        {
            Close();
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        OldBox.IsEnabled = NewBox.IsEnabled = AgainBox.IsEnabled = !busy;
        ConfirmButton.IsEnabled = !busy;
        WaitingBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private static char[] Read(SecureString secure)
    {
        var characters = new char[secure.Length];
        var pointer = Marshal.SecureStringToBSTR(secure);
        try
        {
            Marshal.Copy(pointer, characters, 0, characters.Length);
            return characters;
        }
        catch
        {
            Array.Clear(characters);
            throw;
        }
        finally
        {
            Marshal.ZeroFreeBSTR(pointer);
        }
    }
}
