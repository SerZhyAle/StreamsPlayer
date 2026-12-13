using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;

namespace StreamsPlayer.App;

public partial class ExternalControlWindow : Window
{
    // STRWIN-0342: the verbs this running copy offers, so a class row and a T4 line appear only for what it answers.
    private static readonly AppCommandEntry[] RemoteCommands =
        AppRemoteSurface.Manifest.Commands.Where(command => command.Remote is not null).ToArray();

    private static readonly string[] DisplayedClasses = RemoteRiskClass.All
        .Where(risk => RemoteCommands.Any(command => command.Risk == risk)).ToArray();

    private readonly MainWindow? _host;
    private readonly RemoteCommandTarget? _target;
    private RemoteCommandTarget Target => _target ?? throw new InvalidOperationException("The help capture has no live command target.");
    private readonly DispatcherTimer _consentTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private RemoteConsentQuestion? _question;
    private RemoteConnectionState _connectionState;
    private KitLogView? _kitFullLog;
    private int _activeView;
    private bool _closed;

    private ExternalControlWindow() => InitializeComponent();

    internal ExternalControlWindow(
        MainWindow host,
        RemoteCommandTarget target,
        SettingsWindowRectangle? placement,
        int initialView = 0,
        string? rememberedDeviceId = null) : this()
    {
        Owner = _host = host;
        _target = target;
        _selectedDeviceId = rememberedDeviceId;
        KitDialogHelper.ApplyKitDialogSurface(this);
        ApplyKitControls();
        SetActiveView(initialView == 1 ? 1 : 0);
        if (placement is { IsUsable: true })
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            var wanted = new ScreenRect(placement.Left, placement.Top, placement.Width, placement.Height);
            ApplyPlacement(ScreenPlacement.Fit(wanted, MonitorWorkArea.Around(wanted, host), MinWidth, MinHeight));
        }

        StartController();
        _consentTimer.Tick += (_, _) => ShowCountdown();
        _target.PresentationChanged += PresentationChanged;
        _target.ConsentChanged += ConsentChanged;
        _target.LogChanged += LogChanged;
        RefreshState();
        RefreshConsent();
        RefreshCommands();
        RefreshLog();
    }

    internal int ActiveViewIndex => _activeView;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (WindowStartupLocation == WindowStartupLocation.Manual)
        {
            var wanted = new ScreenRect(Left, Top, Width, Height);
            ApplyPlacement(ScreenPlacement.Fit(wanted, MonitorWorkArea.Around(wanted, this), MinWidth, MinHeight));
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _consentTimer.Stop();
        StopController();
        if (_target is { } target)
        {
            target.PresentationChanged -= PresentationChanged;
            target.ConsentChanged -= ConsentChanged;
            target.LogChanged -= LogChanged;
        }
        base.OnClosed(e);
    }

    private void ApplyPlacement(ScreenRect placement)
    {
        Left = placement.Left;
        Top = placement.Top;
        Width = placement.Width;
        Height = placement.Height;
    }

    internal SettingsWindowRectangle? CurrentPlacement()
    {
        var bounds = WindowState == WindowState.Normal
            ? new Rect(Left, Top, ActualWidth, ActualHeight)
            : RestoreBounds;
        return bounds.Width >= MinWidth && bounds.Height >= MinHeight
            ? new SettingsWindowRectangle(bounds.Left, bounds.Top, bounds.Width, bounds.Height)
            : null;
    }

    internal void BringForward(bool showControllers)
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        if (showControllers)
        {
            SetActiveView(1);
            ControllersSection.IsExpanded = true;
            ControllersSection.BringIntoView();
            ControllersSection.Focus();
        }
    }

    private void ViewControl_Click(object sender, RoutedEventArgs e) => SetActiveView(0);

    private void ViewThis_Click(object sender, RoutedEventArgs e) => SetActiveView(1);

    private void SetActiveView(int viewIndex)
    {
        _activeView = viewIndex == 1 ? 1 : 0;
        var controlActive = _activeView == 0;
        ControlViewPanel.Visibility = controlActive ? Visibility.Visible : Visibility.Collapsed;
        ThisDeviceViewPanel.Visibility = controlActive ? Visibility.Collapsed : Visibility.Visible;
        StyleViewTab(ViewControlButton, controlActive);
        StyleViewTab(ViewThisButton, !controlActive);
    }

    private static void StyleViewTab(Button tab, bool selected)
    {
        tab.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        tab.SetResourceReference(Control.ForegroundProperty, selected ? "TextBrush" : "MutedBrush");
        if (selected)
        {
            tab.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
        }
        else
        {
            tab.BorderBrush = System.Windows.Media.Brushes.Transparent;
        }
    }

    private void PresentationChanged() => OnUi(RefreshState);
    private void ConsentChanged() => OnUi(RefreshConsent);
    private void LogChanged() => OnUi(RefreshLog);

    private void OnUi(Action refresh)
    {
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_closed)
                {
                    refresh();
                }
            });
        }
    }

    private void RefreshState()
    {
        var settings = Target.Settings;
        _connectionState = Target.ConnectionState;
        RemoteListeningOption.IsChecked = settings.Listening;
        StateText.SetResourceReference(TextBlock.TextProperty, _connectionState switch
        {
            RemoteConnectionState.Off => "RemoteStateOff",
            RemoteConnectionState.NoServer => "RemoteStateNoServer",
            RemoteConnectionState.SignInAgain => "RemoteStateSignIn",
            RemoteConnectionState.Offline => "RemoteStateOffline",
            _ => "RemoteStateReady"
        });
        ExchangeAction.Visibility = _connectionState is RemoteConnectionState.NoServer or RemoteConnectionState.SignInAgain
            ? Visibility.Visible : Visibility.Collapsed;
        ExchangeAction.SetResourceReference(ContentControl.ContentProperty,
            _connectionState == RemoteConnectionState.SignInAgain ? "RemoteSignInAgain" : "RemoteOpenExchange");
        RefusalOptInButton.Visibility = !settings.Listening && !settings.RefusalOfferAsked && Target.HasRefusedWhileOff
            ? Visibility.Visible : Visibility.Collapsed;
        RefreshControllers(settings);
    }

    private void Listening_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(Listening_Click), SetListeningAsync);

    private async Task SetListeningAsync()
    {
        var listening = RemoteListeningOption.IsChecked;
        RemoteListeningOption.IsEnabled = false;
        var saved = await Target.UpdateSettingsAsync(settings => settings with { Listening = listening }, "external-control");
        if (!_closed)
        {
            RemoteListeningOption.IsEnabled = true;
            ListeningError.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
            RefreshState();
        }
    }

    private void ExchangeAction_Click(object sender, RoutedEventArgs e) =>
        _host?.OpenSettings(KitSettingsShell.ExchangePageIndex, focusExchangeSignIn: _connectionState == RemoteConnectionState.SignInAgain);

    private void RefreshConsent()
    {
        _question = Target.PendingConsent;
        ConsentSection.Visibility = _question is null ? Visibility.Collapsed : Visibility.Visible;
        if (_question is not { } question)
        {
            _consentTimer.Stop();
            return;
        }

        PopulateConsent(question);
        ShowCountdown();
        _consentTimer.Start();
    }

    private void PopulateConsent(RemoteConsentQuestion question)
    {
        ConsentSection.IsExpanded = true;
        ConsentTitle.Text = RemoteControlText.Title(question);
        ConsentCommand.Text = RemoteControlText.Command(question);
        var terminal = RemoteControlText.TerminalText(question);
        ConsentTerminalBox.Text = terminal ?? string.Empty;
        ConsentTerminalBox.Visibility = terminal is null ? Visibility.Collapsed : Visibility.Visible;
        ConsentKind.Text = RemoteControlText.Kind(question);
    }

    private void ShowCountdown()
    {
        if (_question is { } question)
        {
            ConsentCountdown.Text = RemoteControlText.Countdown(question);
        }
    }

    private void Allow_Click(object sender, RoutedEventArgs e) => _question?.Finish(true);
    private void Decline_Click(object sender, RoutedEventArgs e) => _question?.Finish(false);

    private void RefreshCommands()
    {
        CommandsList.ItemsSource = RemoteCommands.Select(command =>
        {
            var words = $"{RemoteControlText.Summary(command)} - {RemoteControlText.ClassName(command.Risk)}";
            return command.Remote!.ConfirmsOnDevice ? $"{words} - {LocalizationService.Get("RemoteAsksHere")}" : words;
        }).ToArray();
    }

    private void RefreshLog()
    {
        const int recentCount = 20;
        var entries = Target.LatestLog(recentCount);
        RecentRequests.ItemsSource = entries.Select(FormatLogLine).ToArray();
        LogEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (FullLog.Visibility == Visibility.Visible || _kitFullLog?.Visibility == Visibility.Visible)
        {
            UpdateFullLog();
        }
    }

    private void ApplyKitControls()
    {
        ConsentTerminalBox.SetResourceReference(FrameworkElement.StyleProperty, "Kit.ReadOnlyText");
        FullLog.SetResourceReference(FrameworkElement.StyleProperty, "Kit.ReadOnlyText");
        DevicePicker.SetResourceReference(FrameworkElement.StyleProperty, "Kit.ComboBox");
        DeviceStateLine.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        ChosenLoading.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        ControllersState.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        LogEmpty.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        DevicesEmpty.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        SentEmpty.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");

        if (FullLog.Parent is Panel logParent)
        {
            _kitFullLog = new KitLogView(LocalizationService.Get("RemoteOpenLog"))
            {
                MaxHeight = 240,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 4, 0, 0)
            };
            var index = logParent.Children.IndexOf(FullLog);
            logParent.Children.Insert(index + 1, _kitFullLog);
        }
    }

    private static string FormatLogLine(RemoteCommandLogEntry entry)
    {
        var device = entry.Verified
            ? (string.IsNullOrWhiteSpace(entry.ControllerName) ? entry.ControllerId : entry.ControllerName)
            : LocalizationService.Format("RemoteUnverifiedDevice", entry.ControllerId);
        var verb = RemoteCommands.FirstOrDefault(command => command.Name == entry.Verb);
        var summary = verb is not null ? RemoteControlText.Summary(verb) : entry.Verb.Length == 0 ? "-" : entry.Verb;
        return $"{RemoteControlText.Time(entry.At)} {device} - {summary}: {RemoteControlText.Outcome(entry.Outcome)}";
    }

    private void RefusalOptIn_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(RefusalOptIn_Click), OfferRefusalOptInAsync);

    private async Task OfferRefusalOptInAsync()
    {
        if (_host is null)
        {
            return;
        }

        await _host.OfferRefusalRemoteOptInAsync(this);
        if (!_closed)
        {
            RefreshState();
        }
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (_kitFullLog is { } kitLog)
        {
            FullLog.Visibility = Visibility.Collapsed;
            kitLog.Visibility = Visibility.Visible;
            UpdateFullLog();
            kitLog.Focus();
            kitLog.BringIntoView();
            return;
        }

        FullLog.Visibility = Visibility.Visible;
        UpdateFullLog();
        FullLog.Focus();
        FullLog.BringIntoView();
    }

    private void UpdateFullLog()
    {
        var entries = Target.LatestLog(RemoteCommandLog.MaximumEntries);
        if (_kitFullLog is { } kitLog)
        {
            kitLog.Clear();
            kitLog.AppendLines(entries.Count == 0
                ? [LocalizationService.Get("RemoteLogEmpty")]
                : entries.Select(FormatFullLogLine));
            return;
        }

        FullLog.Text = entries.Count == 0 ? LocalizationService.Get("RemoteLogEmpty") :
            string.Join(Environment.NewLine, entries.Select(FormatFullLogLine));
    }

    private static string FormatFullLogLine(RemoteCommandLogEntry entry)
    {
        // A kept command text is another device's: it is shown with every hidden character written out.
        var arguments = string.Join(" ", (entry.Arguments ?? []).Select(VisibleText.Escape));
        return $"{FormatLogLine(entry)} [{entry.ControllerId}; {entry.RiskClass}; {entry.Exit}] {arguments}".TrimEnd();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Guide_Click(object sender, RoutedEventArgs e) => GuideHelp.Open(this, GuideSection.CommandLine);
}
