using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

internal enum PlaybackFailureChoice
{
    None,
    Retry,
    Remove
}

// SP-0020: actionable replacement for the dead-end failure MessageBox. Offers Retry, an origin-aware
// Remove (Hide for catalog rows, Delete for user rows), Copy report, and Keep. Removal is confirmed for
// the irreversible user-row delete; hide is reversible via the manage-hidden view, so it needs no re-confirm.
public partial class PlaybackFailureDialog : Window
{
    private readonly string _report;
    private readonly SourceOrigin _origin;
    private readonly string _message;
    private readonly bool _canRetry;
    private readonly PlaybackReachability _reachability;
    private readonly ChannelAccess _access;

    internal PlaybackFailureChoice Choice { get; private set; } = PlaybackFailureChoice.None;

    /// <param name="message">
    /// SP-0099: a source that knows why it ended says so instead of the generic "could not be played".
    /// </param>
    /// <param name="canRetry">
    /// SP-0124: false when a retry cannot change the answer - an address that is never launched stays so.
    /// </param>
    /// <param name="reachability">
    /// SP-0041: what the connectivity gate found before the verdict. The default is the dialog as it was.
    /// </param>
    internal PlaybackFailureDialog(
        string channelTitle,
        SourceOrigin origin,
        string report,
        ChannelAccess access,
        string? message = null,
        bool canRetry = true,
        PlaybackReachability reachability = PlaybackReachability.NotProbed)
    {
        InitializeComponent();
        _report = report;
        _origin = origin;
        _canRetry = canRetry;
        _reachability = reachability;
        _access = access;
        _message = message ?? LocalizationService.Format("FailureDialogMessage", StreamTitleFormatter.Display(channelTitle));
        MessageText.Text = _message;
        if (!canRetry)
        {
            RetryButton.IsDefault = false;
            RetryButton.Visibility = Visibility.Collapsed;
            KeepButton.IsDefault = true; // never the destructive Remove
        }

        var bankSourced = ChannelOwnership.IsBankSourced(origin);
        RemoveButton.SetResourceReference(ContentControl.ContentProperty, bankSourced ? "FailureHide" : "FailureDelete");
        // SP-0218: the style follows the caption. Hide is reversible from the manage-hidden view and is
        // an ordinary command with its own meaning's glyph; Delete is the irreversible act of this
        // window and the only button that takes the danger face (WINDOWS-UI 0.4 section 11 items 4 and 7).
        RemoveButton.SetResourceReference(StyleProperty, bankSourced ? "HiddenGlyphButton" : "DeleteAnswerGlyphButton");
        // SP-0041 Decision 4: a channel that was never reached has not been proven broken, and for a
        // MANUAL/IMPORTED row the delete is irreversible - so the offer is withheld, and the line says why.
        // The Core rule decides; this dialog does not re-derive it. Retry stays the default and Keep the
        // cancel, so the keyboard path does not depend on the hidden button.
        RemoveButton.Visibility = PlaybackReachabilityRules.AllowsChannelRemoval(reachability)
            ? Visibility.Visible
            : Visibility.Collapsed;
        NoNetworkText.Visibility = reachability == PlaybackReachability.NetworkUnreachable
            ? Visibility.Visible
            : Visibility.Collapsed;
        // SP-0033: the tag explains a failure, so it is only ever shown on this path - a region-locked
        // channel that plays says nothing.
        RegionRestrictedText.Visibility = access == ChannelAccess.GeoRestricted
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public new bool? ShowDialog()
    {
        Choice = PlaybackFailureChoice.None;
        KitDialogHelper.ShowModalCanvas(
            Owner,
            "playback-failure",
            LocalizationService.Get("StreamUnavailableTitle"),
            defaultWidth: 560,
            defaultHeight: 260,
            minWidth: 460,
            minHeight: 200,
            createBody: BuildKitBody);
        return Choice != PlaybackFailureChoice.None;
    }

    private FrameworkElement BuildKitBody(IPageSession session)
    {
        var gap = KitDialogHelper.MetricGap();
        var groupGap = KitDialogHelper.MetricGroupGap();
        var grid = new Grid { Margin = KitDialogHelper.DialogPadding() };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var messageBlock = new TextBlock
        {
            Text = _message,
            TextWrapping = TextWrapping.Wrap
        };
        messageBlock.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        Grid.SetRow(messageBlock, 0);
        grid.Children.Add(messageBlock);

        if (_reachability == PlaybackReachability.NetworkUnreachable)
        {
            var noNet = new TextBlock
            {
                Text = LocalizationService.Get("FailureNoNetwork"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, gap, 0, 0)
            };
            noNet.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
            Grid.SetRow(noNet, 1);
            grid.Children.Add(noNet);
        }

        if (_access == ChannelAccess.GeoRestricted)
        {
            var geo = new TextBlock
            {
                Text = LocalizationService.Get("FailureRegionRestricted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, gap, 0, 0)
            };
            geo.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
            Grid.SetRow(geo, 2);
            grid.Children.Add(geo);
        }

        var commands = new List<KitCommand>
        {
            new("copy", LocalizationService.Get("FailureCopyReport"), _ =>
            {
                try
                {
                    Clipboard.SetText(_report);
                    session.Notify(LocalizationService.Get("FailureReportCopied"), Tone.Ok);
                }
                catch (ExternalException)
                {
                }

                return Task.CompletedTask;
            })
            {
                Glyph = "action.copy"
            },
            new("keep", LocalizationService.Get("FailureKeep"), _ =>
            {
                Choice = PlaybackFailureChoice.None;
                session.CloseWindow(false);
                return Task.CompletedTask;
            })
            {
                Glyph = "action.cancel",
                Rank = _canRetry ? CommandRank.Normal : CommandRank.Primary
            }
        };

        if (_canRetry)
        {
            commands.Add(new KitCommand("retry", LocalizationService.Get("FailureRetry"), _ =>
            {
                Choice = PlaybackFailureChoice.Retry;
                session.CloseWindow(true);
                return Task.CompletedTask;
            })
            {
                Glyph = "action.reconnect",
                Rank = CommandRank.Primary
            });
        }

        if (PlaybackReachabilityRules.AllowsChannelRemoval(_reachability))
        {
            var bankSourced = ChannelOwnership.IsBankSourced(_origin);
            commands.Add(new KitCommand("remove", LocalizationService.Get(bankSourced ? "FailureHide" : "FailureDelete"), _ =>
            {
                if (!bankSourced && !ConfirmQuestionDialog.Show(
                        Window.GetWindow(grid) ?? Owner,
                        LocalizationService.Get("FailureConfirmDelete"),
                        LocalizationService.Get("StreamUnavailableTitle")))
                {
                    return Task.CompletedTask;
                }

                Choice = PlaybackFailureChoice.Remove;
                session.CloseWindow(true);
                return Task.CompletedTask;
            })
            {
                Glyph = bankSourced ? "source.hidden" : "action.delete",
                Rank = bankSourced ? CommandRank.Normal : CommandRank.Destructive,
                StartsGroup = true
            });
        }

        var guideLink = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get("Documentation"),
            LocalizationService.Get("DocumentationTip"),
            () => GuideHelp.Open(Owner, GuideSection.Play));

        var answerRow = new KitAnswerRow(
            [.. commands],
            () => new CommandContext([], [], session),
            guideLink)
        {
            Margin = new Thickness(0, groupGap, 0, 0)
        };
        Grid.SetRow(answerRow, 4);
        grid.Children.Add(answerRow);

        return grid;
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        Choice = PlaybackFailureChoice.Retry;
        DialogResult = true;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        // SP-0177: every delete is confirmed - by the same rule that labels the button, so no origin can
        // reach "Delete" without the question.
        if (!ChannelOwnership.IsBankSourced(_origin))
        {
            var confirm = MessageBox.Show(
                this,
                LocalizationService.Get("FailureConfirmDelete"),
                LocalizationService.Get("StreamUnavailableTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }
        }

        Choice = PlaybackFailureChoice.Remove;
        DialogResult = true;
    }

    private void CopyReport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_report);
            CopiedText.Visibility = Visibility.Visible;
        }
        catch (ExternalException)
        {
            // Clipboard was briefly locked by another process; copying is best-effort and never transmits.
        }
    }

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        Choice = PlaybackFailureChoice.None;
        DialogResult = false;
    }

    private void Guide_Click(object sender, RoutedEventArgs e) => GuideHelp.Open(this, GuideSection.Play);
}
