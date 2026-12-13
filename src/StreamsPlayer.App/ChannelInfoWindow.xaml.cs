using System.Runtime.InteropServices;
using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0053: everything the app knows about one channel, plus what its stream was measured to send.
/// </summary>
/// <remarks>
/// Read-only by contract: it writes no state, records no outcome, and changes nothing about the
/// channel. The measurement is the only thing here that touches the network, it runs once, and closing
/// the window cancels it.
/// </remarks>
public partial class ChannelInfoWindow : Window
{
    private readonly StreamChannel _channel;
    private readonly IReadOnlyList<string> _collectionNames;
    private readonly Func<StreamTransmission?>? _liveTransmission;
    // SP-0165: where the probe's hung-stop abandonments and refusals are told.
    private readonly Action<string, string[]>? _diagnostics;
    private CancellationTokenSource? _measurement;
    private IReadOnlyList<ChannelFact> _storedFacts = [];
    private IReadOnlyList<ChannelFact> _streamFacts = [];

    /// <param name="liveTransmission">
    /// Supplied when this channel is already playing: the engine on screen answers the question, so
    /// nothing is opened. Null means the window measures the stream itself.
    /// </param>
    /// <param name="diagnostics">Receives the probe's abandonment log lines; null keeps the probe silent.</param>
    public ChannelInfoWindow(
        StreamChannel channel,
        IReadOnlyList<string> collectionNames,
        Func<StreamTransmission?>? liveTransmission,
        Action<string, string[]>? diagnostics = null)
    {
        InitializeComponent();
        _channel = channel;
        _collectionNames = collectionNames;
        _liveTransmission = liveTransmission;
        _diagnostics = diagnostics;
        Title = LocalizationService.Format("WindowTitleWithSubject", LocalizationService.Get("AboutChannelTitle"), channel.Title);
        Loaded += ChannelInfoWindow_Loaded;
        Closed += ChannelInfoWindow_Closed;
    }

    public new bool? ShowDialog()
    {
        _storedFacts = ChannelFactSheet.Describe(
            _channel, _collectionNames, countryLanguage: LocalizationService.CurrentLanguage);
        _streamFacts = [ChannelFactSheet.Status("AboutMeasuring")];

        var spec = new ReportDialog("channel-info", Title, StreamTitleFormatter.Display(_channel.Title))
        {
            HelpSurface = "channel-info",
            Width = DialogWidth.Wide,
            Sections =
            [
                BuildReportSection("AboutGroupChannel", _storedFacts.Where(f => f.Group == ChannelFactGroup.Channel)),
                BuildReportSection("AboutGroupCatalog", _storedFacts.Where(f => f.Group == ChannelFactGroup.Catalog))
            ],
            LoadingText = LocalizationService.Get("AboutMeasuring"),
            Source = LoadStreamSectionAsync,
            Commands =
            [
                new KitCommand("guide", LocalizationService.Get("Documentation"), _ =>
                {
                    GuideHelp.Open(Owner, GuideSection.Shortcuts);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "nav.open-external"
                },
                new KitCommand("copy-all", LocalizationService.Get("AboutCopyAll"), ctx =>
                {
                    CopyAllForSession(ctx.Session);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.copy",
                    Shortcut = "Ctrl+C"
                }
            ],
            Answers =
            [
                new DialogAnswer("close", LocalizationService.Get("Close"), AnswerRole.Cancel) { IsDefault = true }
            ]
        };

        KitDialogHelper.ShowDialog(Owner, spec);
        return false;
    }

    private async Task LoadStreamSectionAsync(ISectionSink sink, CancellationToken token)
    {
        var live = _liveTransmission?.Invoke();
        if (live is not null)
        {
            _streamFacts = ChannelFactSheet.DescribeTransmission(live, measured: true);
            sink.Add(BuildReportSection("AboutGroupStream", _streamFacts));
            return;
        }

        if (FastMediaSorterBroadcastImport.IsFastMediaSorterBroadcast(_channel))
        {
            _streamFacts = ChannelFactSheet.DescribeTransmission(null, measured: false);
            sink.Add(BuildReportSection("AboutGroupStream", _streamFacts));
            return;
        }

        var measured = await StreamTransmissionProbe.MeasureAsync(_channel.Url, token, _diagnostics);
        if (token.IsCancellationRequested)
        {
            return;
        }

        _streamFacts = ChannelFactSheet.DescribeTransmission(measured, measured is not null);
        sink.Add(BuildReportSection("AboutGroupStream", _streamFacts));
    }

    private void CopyAllForSession(IPageSession? session)
    {
        if (!ConfirmAddressHandOut())
        {
            return;
        }

        try
        {
            Clipboard.SetText(ChannelFactSheet.Render([.. _storedFacts, .. _streamFacts], LocalizationService.Get));
            session?.Notify(LocalizationService.Get("AboutCopied"), Tone.Ok);
        }
        catch (COMException)
        {
            session?.Notify(LocalizationService.Get("AboutCopyFailed"), Tone.Danger);
        }
    }

    private static ReportSection BuildReportSection(string captionKey, IEnumerable<ChannelFact> facts) =>
        new(
            LocalizationService.Get(captionKey),
            facts.Select(fact => new ReportLine(
                LocalizationService.Get(fact.LabelKey),
                ChannelFactSheet.ResolveValue(fact, LocalizationService.Get))).ToArray());

    private async void ChannelInfoWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _measurement ??= new CancellationTokenSource();
            _storedFacts = ChannelFactSheet.Describe(
                _channel, _collectionNames, countryLanguage: LocalizationService.CurrentLanguage);
            ChannelFacts.ItemsSource = Rows(ChannelFactGroup.Channel);
            CatalogFacts.ItemsSource = Rows(ChannelFactGroup.Catalog);
            ShowTransmission([ChannelFactSheet.Status("AboutMeasuring")]);

            var live = _liveTransmission?.Invoke();
            if (live is not null)
            {
                ShowTransmission(ChannelFactSheet.DescribeTransmission(live, measured: true));
                return;
            }

            // SP-0099: a FastMediaSorter watch serves four listeners, and a measurement is one of them - it
            // can take the slot the person is about to listen with. Such a source is never opened from here.
            if (FastMediaSorterBroadcastImport.IsFastMediaSorterBroadcast(_channel))
            {
                ShowTransmission(ChannelFactSheet.DescribeTransmission(null, measured: false));
                return;
            }

            var measured = await StreamTransmissionProbe.MeasureAsync(_channel.Url, _measurement.Token, _diagnostics);
            if (_measurement.IsCancellationRequested)
            {
                return; // the window is gone; there is nothing left to tell
            }

            ShowTransmission(ChannelFactSheet.DescribeTransmission(measured, measured is not null));
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report(nameof(ChannelInfoWindow_Loaded), exception);
        }
    }

    private void ChannelInfoWindow_Closed(object? sender, EventArgs e)
    {
        if (_measurement is null)
        {
            return;
        }

        _measurement.Cancel();
        _measurement.Dispose();
    }

    private void CopyAll_Click(object sender, RoutedEventArgs e)
    {
        // The sheet carries the raw address (FieldAddress): userinfo credentials, or a relay or tunnel
        // address that is itself the capability to listen. It ends up pasted into bug reports, so it is
        // told as what it is first, with the confirmations the share path asks - a refusal copies nothing.
        if (!ConfirmAddressHandOut())
        {
            return;
        }

        try
        {
            Clipboard.SetText(ChannelFactSheet.Render([.. _storedFacts, .. _streamFacts], LocalizationService.Get));
            MessageBox.Show(this, LocalizationService.Get("AboutCopied"), Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (COMException)
        {
            // Another process owns the clipboard; the same failure SettingsWindow reports for its own copy.
            MessageBox.Show(this, LocalizationService.Get("AboutCopyFailed"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool ConfirmAddressHandOut()
    {
        // SP-0212 (L24, L29): the sheet owns the rule. The gate asks what this copy is about to hand
        // out - every field, the homepage included, whatever fact carries an address - so the wording
        // is the hand-out's own and a new fact cannot slip past a gate that judged the address alone.
        foreach (var key in ChannelFactSheet.HandOutWarningKeys([.. _storedFacts, .. _streamFacts]))
        {
            if (MessageBox.Show(this, LocalizationService.Get(key), Title, MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return false;
            }
        }

        return true;
    }

    private void ShowTransmission(IReadOnlyList<ChannelFact> facts)
    {
        _streamFacts = facts;
        StreamFacts.ItemsSource = facts.Select(ToRow).ToArray();
    }

    private FactRow[] Rows(ChannelFactGroup group) =>
        _storedFacts.Where(fact => fact.Group == group).Select(ToRow).ToArray();

    private static FactRow ToRow(ChannelFact fact) => new(
        LocalizationService.Get(fact.LabelKey),
        ChannelFactSheet.ResolveValue(fact, LocalizationService.Get));

    private sealed record FactRow(string Label, string Value);

    private void Guide_Click(object sender, RoutedEventArgs e) => GuideHelp.Open(this, GuideSection.Shortcuts);
}
