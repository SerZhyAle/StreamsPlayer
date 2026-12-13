using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0225: the "won't connect" check. It runs only because a person pressed a button that opens it, walks the
/// ladder of <c>DEVICE-EXCHANGE</c> item CY for the failure the screen showed, stops at the first step that does not
/// pass and says it in two parts (item DA): what happened, then what to try. The address, the code and the steps
/// with their states sit behind the details control. The result goes to the session log as one redacted line.
/// </summary>
public partial class ExchangeDiagnosisWindow : Window
{
    private readonly ExchangeDiagnosisRequest _request;
    private readonly Func<IExchangeDiagnosisProbes> _probes;
    private CancellationTokenSource? _run;
    private ExchangeDiagnosisResult? _result;
    private ExchangeDiagnosisStep? _shown;

    internal ExchangeDiagnosisWindow(ExchangeDiagnosisRequest request, Func<IExchangeDiagnosisProbes>? probes = null)
    {
        _request = request;
        _probes = probes ?? (() => new ExchangeDiagnosisProbes());
        InitializeComponent();
        HappenedText.Text = HappenedLine(request);
        Loaded += (_, _) => HandlerBoundary.Run(nameof(ExchangeDiagnosisWindow) + ".Run", RunAsync);
        Closed += (_, _) =>
        {
            _run?.Cancel();
            _run?.Dispose();
        };
    }

    public new bool? ShowDialog()
    {
        Action? onClosed = null;
        KitDialogHelper.ShowModalCanvas(
            Owner,
            "exchange-diagnosis",
            LocalizationService.Get("ExchangeDiagnosisTitle"),
            defaultWidth: 580,
            defaultHeight: 460,
            minWidth: 480,
            minHeight: 340,
            createBody: session => BuildKitBody(session, out onClosed),
            helpSurface: "exchange-diagnosis",
            onClosed: () => onClosed?.Invoke());
        return false;
    }

    private FrameworkElement BuildKitBody(IPageSession session, out Action onClosed)
    {
        var gap = KitDialogHelper.MetricGap();
        var groupGap = KitDialogHelper.MetricGroupGap();
        var grid = new Grid { Margin = KitDialogHelper.DialogPadding() };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var contentStack = new StackPanel();

        var happenedHeading = new TextBlock
        {
            Text = LocalizationService.Get("ExchangeDiagnosisHappened"),
            FontWeight = FontWeights.SemiBold
        };
        happenedHeading.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        contentStack.Children.Add(happenedHeading);

        var happenedText = new TextBlock
        {
            Text = HappenedLine(_request),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, groupGap)
        };
        happenedText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        contentStack.Children.Add(happenedText);

        var tryHeading = new TextBlock
        {
            Text = LocalizationService.Get("ExchangeDiagnosisTry"),
            FontWeight = FontWeights.SemiBold
        };
        tryHeading.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        var tryText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, groupGap)
        };
        tryText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        var tryPanel = new StackPanel { Visibility = Visibility.Collapsed };
        tryPanel.Children.Add(tryHeading);
        tryPanel.Children.Add(tryText);
        contentStack.Children.Add(tryPanel);

        var runningBar = new ProgressBar
        {
            IsIndeterminate = true,
            Height = 4,
            Margin = new Thickness(0, 0, 0, gap)
        };
        runningBar.SetResourceReference(FrameworkElement.StyleProperty, "Dialog.ProgressTrack");
        AutomationProperties.SetName(runningBar, LocalizationService.Get("ExchangeDiagnosisRunning"));
        contentStack.Children.Add(runningBar);

        var runningText = new TextBlock
        {
            Text = LocalizationService.Get("ExchangeDiagnosisRunning"),
            Margin = new Thickness(0, 0, 0, gap)
        };
        runningText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        contentStack.Children.Add(runningText);

        var serverBox = new TextBox
        {
            IsReadOnly = true,
            FlowDirection = FlowDirection.LeftToRight,
            TextWrapping = TextWrapping.Wrap
        };
        serverBox.SetResourceReference(FrameworkElement.StyleProperty, "Kit.ReadOnlyText");

        var codeBox = new TextBox
        {
            IsReadOnly = true,
            FlowDirection = FlowDirection.LeftToRight,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, gap)
        };
        codeBox.SetResourceReference(FrameworkElement.StyleProperty, "Kit.ReadOnlyText");

        var stepsHeading = new TextBlock
        {
            Text = LocalizationService.Get("ExchangeDiagnosisSteps"),
            FontWeight = FontWeights.SemiBold
        };
        stepsHeading.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");

        var stepsLog = new KitLogView(LocalizationService.Get("ExchangeDiagnosisSteps"))
        {
            MaxHeight = 180,
            Margin = new Thickness(0, 4, 0, 0)
        };

        var detailsBody = new StackPanel { Margin = new Thickness(0, gap, 0, 0) };
        detailsBody.Children.Add(serverBox);
        detailsBody.Children.Add(codeBox);
        detailsBody.Children.Add(stepsHeading);
        detailsBody.Children.Add(stepsLog);

        var detailsHeader = new TextBlock
        {
            Text = LocalizationService.Get("ExchangeDiagnosisDetails"),
            TextWrapping = TextWrapping.Wrap
        };
        var detailsExpander = new Expander
        {
            Header = detailsHeader,
            Content = detailsBody,
            Margin = new Thickness(0, gap / 2.0, 0, 0)
        };
        detailsExpander.SetResourceReference(FrameworkElement.StyleProperty, "SettingsGroup");
        AutomationProperties.SetName(detailsExpander, LocalizationService.Get("ExchangeDiagnosisDetails"));
        contentStack.Children.Add(detailsExpander);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = contentStack
        };
        Grid.SetRow(scroll, 0);
        grid.Children.Add(scroll);

        CancellationTokenSource? kitRun = null;
        ExchangeDiagnosisResult? kitResult = null;
        ExchangeDiagnosisStep? kitShown = null;
        var kitRunning = false;
        KitAnswerRow? answerRow = null;

        void ShowKitStep(ExchangeDiagnosisStep? step)
        {
            kitShown = step;
            tryPanel.Visibility = step is null ? Visibility.Collapsed : Visibility.Visible;
            if (step is { } shown)
            {
                tryText.Text = LocalizationService.Get(ExchangeDiagnosisSteps.MessageKey(shown));
            }

            answerRow?.Refresh();
        }

        void SetKitRunning(bool active)
        {
            kitRunning = active;
            runningBar.Visibility = runningText.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (active)
            {
                tryPanel.Visibility = Visibility.Collapsed;
                session.SetStatus(LocalizationService.Get("ExchangeDiagnosisRunning"), Tone.Info);
            }
            else
            {
                session.SetStatus(null, Tone.Neutral);
            }

            answerRow?.Refresh();
        }

        async Task RunKitAsync()
        {
            kitRun?.Cancel();
            kitRun?.Dispose();
            var run = kitRun = new CancellationTokenSource();
            kitResult = null;
            kitShown = null;
            SetKitRunning(true);
            try
            {
                if (_request.Connected || _request.Host.Length == 0 || _request.Port is < 1 or > 65535)
                {
                    happenedText.Text = _request.Connected
                        ? HappenedLine(_request)
                        : LocalizationService.Get("ExchangeDiagnosisNoServer");
                    tryPanel.Visibility = Visibility.Collapsed;
                    detailsExpander.Visibility = Visibility.Collapsed;
                    return;
                }

                var result = await ExchangeDiagnosisEngine.RunAsync(
                    _request.Row, _request.Host, _request.Port, _probes(), run.Token);
                if (run.IsCancellationRequested)
                {
                    return;
                }

                kitResult = result;
                HandlerBoundary.Record(result.ToRedactedLine());
                happenedText.Text = HappenedLine(_request);
                serverBox.Text = LocalizationService.Format("ExchangeDiagnosisServerLine", _request.Endpoint);
                codeBox.Text = LocalizationService.Format("ExchangeDiagnosisCodeLine", result.Row.Code);
                stepsLog.Clear();
                stepsLog.AppendLines(result.Steps
                    .Where(item => item.State != ExchangeDiagnosisState.NotApplicable)
                    .Select(item => LocalizationService.Get(StateKey(item.State)) + " - " +
                                    LocalizationService.Get(ExchangeDiagnosisSteps.MessageKey(item.Step))));
                detailsExpander.Visibility = Visibility.Visible;
                ShowKitStep(result.AdviceStep);
            }
            catch (OperationCanceledException) when (run.IsCancellationRequested)
            {
            }
            finally
            {
                if (ReferenceEquals(kitRun, run))
                {
                    SetKitRunning(false);
                }
            }
        }

        var exchangeLink = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get("MediaExchange"),
            LocalizationService.Get("MediaExchangeTip"),
            () => ExchangeHelp.Open(Owner, ExchangePortalPage.Home));

        answerRow = new KitAnswerRow(
            [
                new KitCommand("next", LocalizationService.Get("ExchangeDiagnosisNext"), _ =>
                {
                    if (kitShown is { } current && kitResult?.NextAfter(current) is { } next)
                    {
                        ShowKitStep(next);
                    }

                    return Task.CompletedTask;
                })
                {
                    Glyph = "app.settings",
                    Visible = () => kitShown is { } current && kitResult?.NextAfter(current) is not null
                },
                new KitCommand("again", LocalizationService.Get("ExchangeDiagnosisAgain"), _ => RunKitAsync())
                {
                    Glyph = "action.refresh",
                    CanRun = _ => !kitRunning
                },
                new KitCommand("close", LocalizationService.Get("Close"), _ =>
                {
                    kitRun?.Cancel();
                    session.CloseWindow(false);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.cancel"
                }
            ],
            () => new CommandContext([], [], session),
            exchangeLink)
        {
            Margin = new Thickness(0, groupGap, 0, 0)
        };
        Grid.SetRow(answerRow, 1);
        grid.Children.Add(answerRow);

        grid.Loaded += (_, _) => HandlerBoundary.Run(nameof(ExchangeDiagnosisWindow) + ".Run", RunKitAsync);
        onClosed = () =>
        {
            kitRun?.Cancel();
            kitRun?.Dispose();
            kitRun = null;
        };

        return grid;
    }

    // The line of "what happened" as the screen showed it: a failed broadcast's line names the broadcast.
    private static string HappenedLine(ExchangeDiagnosisRequest request) => request.Subject is null
        ? LocalizationService.Get(request.HappenedKey) : LocalizationService.Format(request.HappenedKey, request.Subject);

    private async Task RunAsync()
    {
        _run?.Cancel();
        _run?.Dispose();
        var run = _run = new CancellationTokenSource();
        _result = null;
        _shown = null;
        SetRunning(true);
        try
        {
            if (_request.Connected || _request.Host.Length == 0 || _request.Port is < 1 or > 65535)
            {
                // Nothing to walk: the server is connected, or no server is known yet.
                ShowWithoutWalk();
                return;
            }

            var result = await ExchangeDiagnosisEngine.RunAsync(_request.Row, _request.Host, _request.Port, _probes(),
                run.Token);
            if (run.IsCancellationRequested)
            {
                return;
            }

            _result = result;
            HandlerBoundary.Record(result.ToRedactedLine());
            Show(result);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            // The window closed or the check restarted; a newer run owns the face.
        }
        finally
        {
            if (ReferenceEquals(_run, run))
            {
                SetRunning(false);
            }
        }
    }

    private void ShowWithoutWalk()
    {
        HappenedText.Text = _request.Connected ? HappenedLine(_request) : LocalizationService.Get("ExchangeDiagnosisNoServer");
        TryPanel.Visibility = Visibility.Collapsed;
        NextButton.Visibility = Visibility.Collapsed;
        DetailsExpander.Visibility = Visibility.Collapsed;
    }

    private void Show(ExchangeDiagnosisResult result)
    {
        HappenedText.Text = HappenedLine(_request);
        ServerText.Text = LocalizationService.Format("ExchangeDiagnosisServerLine", _request.Endpoint);
        CodeText.Text = LocalizationService.Format("ExchangeDiagnosisCodeLine", result.Row.Code);
        StepList.Items.Clear();
        foreach (var item in result.Steps.Where(item => item.State != ExchangeDiagnosisState.NotApplicable))
        {
            StepList.Items.Add(new TextBlock
            {
                Text = LocalizationService.Get(StateKey(item.State)) + " - " +
                    LocalizationService.Get(ExchangeDiagnosisSteps.MessageKey(item.Step)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 3)
            });
        }

        DetailsExpander.Visibility = Visibility.Visible;
        ShowStep(result.AdviceStep);
    }

    private void ShowStep(ExchangeDiagnosisStep? step)
    {
        _shown = step;
        TryPanel.Visibility = step is null ? Visibility.Collapsed : Visibility.Visible;
        if (step is { } shown)
        {
            TryText.Text = LocalizationService.Get(ExchangeDiagnosisSteps.MessageKey(shown));
        }

        NextButton.Visibility = step is { } current && _result?.NextAfter(current) is not null
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetRunning(bool running)
    {
        RunningBar.Visibility = RunningText.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        AgainButton.IsEnabled = !running;
        if (running)
        {
            TryPanel.Visibility = Visibility.Collapsed;
            NextButton.Visibility = Visibility.Collapsed;
        }
    }

    private static string StateKey(ExchangeDiagnosisState state) => state switch
    {
        ExchangeDiagnosisState.Passed => "ExchangeDiagnosisStatePassed",
        ExchangeDiagnosisState.Failed => "ExchangeDiagnosisStateFailed",
        ExchangeDiagnosisState.CouldNotCheck => "ExchangeDiagnosisStateOffered",
        _ => "ExchangeDiagnosisStateNotReached"
    };

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is { } current && _result?.NextAfter(current) is { } next)
        {
            ShowStep(next);
        }
    }

    private void Again_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(ExchangeDiagnosisWindow) + ".Again", RunAsync);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ExchangeHelp_Click(object sender, RoutedEventArgs e) => ExchangeHelp.Open(this, ExchangePortalPage.Home);
}
