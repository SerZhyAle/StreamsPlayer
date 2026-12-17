using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0364: Exchange server state, properties, lifecycle hooks, and status-line support
/// for the <c>Sza.UiKit 0.6.0</c> settings shell.
/// </summary>
internal sealed partial class KitSettingsSession
{
    private readonly Dictionary<string, Action> _exchangeViewUpdaters = new(StringComparer.Ordinal);
    private bool _exchangeBusy;
    private CancellationTokenSource? _exchangeCancellation;
    private ExchangeConnectionString? _importedExchange;
    private bool _fillingExchange;
    private string _exchangeAddress = string.Empty;
    private string _exchangePort = string.Empty;
    private string _exchangeLogin = string.Empty;
    private bool _exchangeUsePairingCode;
    private string _exchangeStringText = string.Empty;
    private bool _exchangeStringEntryVisible;
    private PasswordBox? _exchangeSecretBox;
    private IReadOnlyList<ExchangeCameraInfo> _exchangeCameras = [];
    private bool _probingCameras;
    private CancellationTokenSource? _driveSignIn;
    private bool _driveSignOutBusy;
    private bool _exchangeSettingsBusy;
    private string? _exchangeSettingsKey;
    private DateTimeOffset? _exchangeSettingsMoment;
    private bool _exchangeSettingsAppearance = true;
    private bool _exchangeSettingsPlayback = true;
    private bool _exchangeSettingsInterface = true;
    private bool _remoteBusy;
    private Action? _exchangePageRefresh;
    private bool _initialConnectionDialogShown;
    private bool _initialSecretFocusApplied;

    internal ExchangeSourceService Exchange => ((App)Application.Current).Exchange;
    internal DriveSourceService Drive => ((App)Application.Current).Drive;
    internal static RemoteCommandTarget? RemoteTarget => ((App)Application.Current).RemoteTarget;

    internal bool IsExchangeBusy => _exchangeBusy || IsActionRunning;
    internal bool IsExchangeConnecting => _exchangeCancellation is not null;
    internal bool CanCancelExchangeEnroll => _exchangeCancellation is { IsCancellationRequested: false };
    internal bool CanTrustExchangeServer => _importedExchange?.Fingerprint is null && Exchange.Account.Token is not null && Exchange.PresentedFingerprint is not null;
    internal ExchangeConnectionString? ImportedExchange => _importedExchange;
    internal bool HasExchangeCameras => _exchangeCameras.Count > 0;

    internal string ExchangeAddress
    {
        get => _exchangeAddress;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_exchangeAddress, next, StringComparison.Ordinal))
            {
                return;
            }

            _exchangeAddress = next;
            if (!_fillingExchange && _importedExchange is not null)
            {
                OnExchangeEndpointChanged();
            }
        }
    }

    internal string ExchangePort
    {
        get => _exchangePort;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_exchangePort, next, StringComparison.Ordinal))
            {
                return;
            }

            _exchangePort = next;
            if (!_fillingExchange && _importedExchange is not null)
            {
                OnExchangeEndpointChanged();
            }
        }
    }

    internal string ExchangeLogin
    {
        get => _exchangeLogin;
        set => _exchangeLogin = value ?? string.Empty;
    }

    internal bool ExchangeUsePairingCode
    {
        get => _exchangeUsePairingCode;
        set => _exchangeUsePairingCode = value;
    }

    internal string ExchangeStringText
    {
        get => _exchangeStringText;
        set => _exchangeStringText = value ?? string.Empty;
    }

    internal bool ExchangeStringEntryVisible => _exchangeStringEntryVisible;

    internal bool ExchangeSettingsAppearance
    {
        get => _exchangeSettingsAppearance;
        set => _exchangeSettingsAppearance = value;
    }

    internal bool ExchangeSettingsPlayback
    {
        get => _exchangeSettingsPlayback;
        set => _exchangeSettingsPlayback = value;
    }

    internal bool ExchangeSettingsInterface
    {
        get => _exchangeSettingsInterface;
        set => _exchangeSettingsInterface = value;
    }

    internal bool IsExchangeSettingsBusy => _exchangeSettingsBusy;
    internal bool IsDriveSigningIn => _driveSignIn is not null;
    internal bool IsDriveBusy => _driveSignIn is not null || _driveSignOutBusy;
    internal bool IsRemoteBusy => _remoteBusy;
    internal bool IsRemoteListening => RemoteTarget?.Settings.Listening == true;
    internal bool CanToggleRemoteListening => RemoteTarget is not null && !_remoteBusy;

    private void InitializeExchange()
    {
        _exchangeAddress = Exchange.Account.Host;
        _exchangePort = Exchange.Account.Port == 0 ? string.Empty : Exchange.Account.Port.ToString(CultureInfo.InvariantCulture);
        _exchangeLogin = Exchange.Account.Login;
        RegisterCancelHook(TryCancelExchangeOnClose);
        if (InitialExchangeConnection is { } initial)
        {
            FillExchangeConnection(initial, reveal: false);
        }
    }

    private void AttachExchangeWindow(KitWindow window)
    {
        Exchange.Changed += OnExchangeServiceChanged;
        Exchange.SessionOffline += OnExchangeServiceChanged;
        Drive.Changed += OnExchangeServiceChanged;
        if (RemoteTarget is { } target)
        {
            target.PresentationChanged += OnExchangeServiceChanged;
        }

        window.Loaded += OnExchangeWindowLoaded;
        window.Activated += OnExchangeWindowActivated;
    }

    private void OnExchangeWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is KitWindow window)
        {
            window.Loaded -= OnExchangeWindowLoaded;
        }

        HandlerBoundary.Run(nameof(ProbeExchangeCamerasAsync), ProbeExchangeCamerasAsync);
        if (!_initialConnectionDialogShown && InitialExchangeConnection is not null)
        {
            _initialConnectionDialogShown = true;
            ShowExchangeInfoDialog(
                "exchange.string-opened",
                LocalizationService.Get("ExchangeTitle"),
                LocalizationService.Get("ExchangeStringOpened"));
        }

        TryFocusExchangeSecret();
    }

    private void OnExchangeWindowActivated(object? sender, EventArgs e) =>
        HandlerBoundary.Run(nameof(ProbeExchangeCamerasAsync), ProbeExchangeCamerasAsync);

    private void OnExchangeWindowClosed(KitWindow window)
    {
        window.Loaded -= OnExchangeWindowLoaded;
        window.Activated -= OnExchangeWindowActivated;
        Exchange.Changed -= OnExchangeServiceChanged;
        Exchange.SessionOffline -= OnExchangeServiceChanged;
        Drive.Changed -= OnExchangeServiceChanged;
        if (RemoteTarget is { } target)
        {
            target.PresentationChanged -= OnExchangeServiceChanged;
        }

        _driveSignIn?.Cancel();
        _exchangeCancellation?.Cancel();
        _exchangeSecretBox?.Clear();
        _exchangeSecretBox = null;
        _exchangeViewUpdaters.Clear();
        _exchangePageRefresh = null;
    }

    internal IDisposable SubscribeExchangePage(Action refresh)
    {
        _exchangePageRefresh = refresh;
        return new ExchangeSubscription(() =>
        {
            if (!ReferenceEquals(_exchangePageRefresh, refresh))
            {
                return;
            }

            _exchangePageRefresh = null;
            _exchangeViewUpdaters.Clear();
            _exchangeSecretBox = null;
        });
    }

    internal void RegisterExchangeViewUpdater(string key, Action update)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(update);
        _exchangeViewUpdaters[key] = update;
        update();
    }

    /// <summary>
    /// STRWIN-0417 (S08-1, S08-2): the id of one guest entry's row and of its updater. The kit keeps the element it built
    /// for a row id, so the id is the account's identity, never its place in the list; and because <c>Create</c> runs once
    /// per id, an updater is never dropped on a page rebuild - only with the page.
    /// </summary>
    internal static string GuestRowId(ExchangeAccount entry) =>
        string.Create(CultureInfo.InvariantCulture,
            $"exchange.guests.entry.{entry.Host.Trim('[', ']').ToLowerInvariant()}|{entry.Port}|{entry.Login.ToLowerInvariant()}");

    internal void BindExchangeSecretBox(PasswordBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        _exchangeSecretBox = box;
        RegisterExchangeViewUpdater("exchange.secret", () => box.IsEnabled = !IsExchangeBusy);
        if (FocusExchangeSignIn || (Exchange.Account is { Token: null } && Exchange.HasAccount))
        {
            box.Loaded += (_, _) => TryFocusExchangeSecret();
        }
    }

    private void TryFocusExchangeSecret()
    {
        if (_initialSecretFocusApplied || IsClosed || _exchangeSecretBox is not { IsLoaded: true } box)
        {
            return;
        }

        if (!FocusExchangeSignIn && !(Exchange.Account is { Token: null } && Exchange.HasAccount))
        {
            return;
        }

        if (ActiveWindow?.CurrentPageId != KitSettingsShell.ExchangePageId)
        {
            return;
        }

        _initialSecretFocusApplied = true;
        box.Focus();
        box.BringIntoView();
    }

    private void OnExchangeServiceChanged() => NotifyExchangeChanged();

    internal void RefreshExchangeViewUpdaters()
    {
        var window = ActiveWindow;
        if (IsClosed || window is null || window.Dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (!window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.BeginInvoke(RefreshExchangeViewUpdaters);
            return;
        }

        if (IsClosed)
        {
            return;
        }

        foreach (var update in _exchangeViewUpdaters.Values.ToArray())
        {
            update();
        }
    }

    internal void NotifyExchangeChanged()
    {
        var window = ActiveWindow;
        if (IsClosed || window is null || window.Dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (!window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.BeginInvoke(NotifyExchangeChanged);
            return;
        }

        if (IsClosed)
        {
            return;
        }

        foreach (var update in _exchangeViewUpdaters.Values.ToArray())
        {
            update();
        }

        RefreshStatusBand();
        if (_exchangePageRefresh is { } refresh)
        {
            refresh();
        }
        else
        {
            HandlerBoundary.Run(nameof(NotifyExchangeChanged), RefreshActivePageAsync);
        }
    }

    private bool TryCancelExchangeOnClose()
    {
        if (_exchangeCancellation is not { } cancellation)
        {
            return false;
        }

        cancellation.Cancel();
        return true;
    }

    internal StatusLine? CurrentExchangeStatusLine()
    {
        if (_exchangeCancellation is null)
        {
            return null;
        }

        return new StatusLine
        {
            Text = LocalizationService.Get("ExchangeConnecting"),
            Tone = Tone.Info,
            Fraction = null,
            Command = CancelExchangeCommand()
        };
    }

    internal KitCommand CancelExchangeCommand() =>
        Command(
            "exchange.cancel.run",
            LocalizationService.Get("Cancel"),
            _ =>
            {
                CancelExchangeEnroll();
                return Task.CompletedTask;
            },
            glyph: "action.cancel",
            canRun: _ => CanCancelExchangeEnroll,
            visible: () => IsExchangeConnecting);

    internal void CancelExchangeEnroll() => _exchangeCancellation?.Cancel();

    private sealed class ExchangeSubscription(Action onDispose) : IDisposable
    {
        private Action? _onDispose = onDispose;

        public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }
}
