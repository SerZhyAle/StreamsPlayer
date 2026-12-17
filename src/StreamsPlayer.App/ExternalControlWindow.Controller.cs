using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0341 &amp; STRWIN-0370 (<c>REMOTE-CONTROL</c> 0.20 / <c>WINDOW.md</c> section 4 C1-C3):
/// C1 device picker with auto-filled state line; C2 one-press grouped command panel; C3 collapsed sent log.
/// </summary>
public partial class ExternalControlWindow
{
    // STRWIN-0444 (S19-6): one controller per app, so a reopened window still holds the sent list and a running power
    // countdown, and its cancel stays offered.
    private static RemoteCommandController? s_controller;
    private bool _controllerStarted;
    private IDisposable? _directoryLease;
    private bool _syncingPicker;
    private string? _selectedDeviceId;
    private ExchangeDeviceRecord? _currentDevice;
    private IReadOnlyList<AppCommandEntry> _currentVerbs = [];
    private CancellationTokenSource? _deviceLoadCts;
    private bool _verbsReadFailed;
    private bool _refreshingAccess;
    private string? _pendingRefusalNotice;

    private static RemoteCommandController Controller =>
        s_controller ??=new RemoteCommandController(((App)Application.Current).Exchange);

    internal string? SelectedControllerDeviceId => _selectedDeviceId;

    private void StartController()
    {
        if (_controllerStarted)
        {
            return;
        }

        _controllerStarted = true;
        Controller.Changed += OnControllerChanged;
        Controller.PowerCountdownChanged += OnPowerCountdownChanged;
        ((App)Application.Current).Exchange.DirectoryChanged += OnControllerDirectoryChanged;
        LocalizationService.LanguageChanged += OnControllerLanguageChanged;
        Activated += OnControllerActivated;
        // SP-0222: the account's devices are listed only while somebody holds the directory, and this window shows them.
        _directoryLease = ((App)Application.Current).Exchange.AcquireDirectory(follow: true);
        RefreshDevices();
        RefreshSent();
    }

    private void OnControllerChanged() => OnUi(RefreshSent);

    private void OnPowerCountdownChanged(string deviceId) => OnUi(() =>
    {
        if (_currentDevice is { } active && string.Equals(active.DeviceId, deviceId, StringComparison.Ordinal))
        {
            // The command that started the countdown still waits for its answer in one of these groups.
            RenderPanel(keepAnswers: true);
        }
    });

    private void OnControllerDirectoryChanged() => OnUi(RefreshDevices);

    // STRWIN-0444 (S19-7): every list this window built from localized text is rebuilt, not only the chosen device's panel.
    private void OnControllerLanguageChanged() => OnUi(() =>
    {
        RefreshDevices();
        RefreshSent();
        RefreshCommands();
        RefreshLog();
        if (_currentDevice is { } active && active.IsOnline)
        {
            HandlerBoundary.Run(nameof(LoadSelectedDeviceAsync), () => LoadSelectedDeviceAsync(active, forceRefresh: false));
        }
    });

    private void StopController()
    {
        // A window built only for the help pictures closes without ever starting its controller half.
        if (!_controllerStarted)
        {
            return;
        }

        _controllerStarted = false;
        _deviceLoadCts?.Cancel();
        _deviceLoadCts?.Dispose();
        _deviceLoadCts = null;
        if (s_controller is { } controller)
        {
            controller.Changed -= OnControllerChanged;
            controller.PowerCountdownChanged -= OnPowerCountdownChanged;
        }

        if (Application.Current is App app)
        {
            app.Exchange.DirectoryChanged -= OnControllerDirectoryChanged;
        }

        LocalizationService.LanguageChanged -= OnControllerLanguageChanged;
        Activated -= OnControllerActivated;
        _directoryLease?.Dispose();
        _directoryLease = null;
    }

    // REMOTE-CONTROL rule 14: remote.access is live. Coming back to the window - after allowing this PC there - asks again.
    private void OnControllerActivated(object? sender, EventArgs e)
    {
        if (_currentDevice is not { IsOnline: true } device || ChosenLoading.Visibility == Visibility.Visible)
        {
            return;
        }

        if (_verbsReadFailed)
        {
            HandlerBoundary.Run(nameof(LoadSelectedDeviceAsync), () => LoadSelectedDeviceAsync(device, forceRefresh: true));
        }
        else if (NotAllowedList.Children.Count > 0)
        {
            HandlerBoundary.Run(nameof(RefreshAccessAsync), () => RefreshAccessAsync(device));
        }
    }

    /// <summary>
    /// Re-reads the chosen device's verbs while the panel holds a not-allowed entry. Only a changed answer redraws, and the
    /// redraw keeps the open form and the answers: the window is also activated when a confirmation dialog closes.
    /// </summary>
    private async Task RefreshAccessAsync(ExchangeDeviceRecord device)
    {
        if (_refreshingAccess || _deviceLoadCts is not { } load)
        {
            return;
        }

        var token = load.Token;
        _refreshingAccess = true;
        try
        {
            var verbs = await Controller.VerbsAsync(device, token, forceRefresh: true);
            if (verbs is null || _closed || token.IsCancellationRequested
                || !RemoteControlPanelModel.AccessChanged(_currentVerbs, verbs.Commands))
            {
                return;
            }

            _currentVerbs = verbs.Commands;
            RenderPanel(keepAnswers: true);
        }
        finally
        {
            _refreshingAccess = false;
        }
    }

    private void RefreshDevices()
    {
        var devices = Controller.Devices();
        var hasDevices = devices.Count > 0;
        DevicesEmpty.Visibility = hasDevices ? Visibility.Collapsed : Visibility.Visible;
        DevicePicker.Visibility = hasDevices ? Visibility.Visible : Visibility.Collapsed;

        _syncingPicker = true;
        try
        {
            DevicePicker.Items.Clear();
            var itemById = new Dictionary<string, ComboBoxItem>(StringComparer.Ordinal);
            for (var index = 0; index < devices.Count; index++)
            {
                var device = devices[index];
                var presence = device.IsOnline
                    ? LocalizationService.Get("RemoteOnline")
                    : device.LastSeen is { } seen
                        ? LocalizationService.Format("RemoteOfflineSince", RemoteControlText.Time(seen))
                        : LocalizationService.Get("RemoteOffline");
                var text = $"{device.DeviceName} · {RemoteControlText.Program(device.Product)} · {presence} · "
                    + LocalizationService.Get("RemoteTransportServer");
                var item = new ComboBoxItem
                {
                    Content = text,
                    Tag = device,
                    IsEnabled = device.IsOnline
                };
                AutomationProperties.SetName(item, text);
                AutomationProperties.SetAutomationId(item, $"device.{index + 1}");
                DevicePicker.Items.Add(item);
                itemById[device.DeviceId] = item;
            }

            var resolution = RemoteControlPanelModel.ResolveDeviceSelection(devices, _selectedDeviceId, _currentDevice);
            DevicePicker.SelectedItem = resolution.Device is { } target && itemById.TryGetValue(target.DeviceId, out var matchedItem)
                ? matchedItem
                : null;
            switch (resolution.Action)
            {
                case RemoteDeviceSelectionAction.SelectOnline:
                    var picked = resolution.Device!;
                    _selectedDeviceId = picked.DeviceId;
                    if (resolution.ShouldLoad)
                    {
                        HandlerBoundary.Run(nameof(LoadSelectedDeviceAsync), () => LoadSelectedDeviceAsync(picked, forceRefresh: true));
                    }
                    else
                    {
                        _currentDevice = picked;
                    }

                    break;
                case RemoteDeviceSelectionAction.KeepUnavailable:
                    ShowSelectedDeviceUnavailable(resolution.Device);
                    break;
                default:
                    ClearSelectedDevicePanel();
                    break;
            }
        }
        finally
        {
            _syncingPicker = false;
        }
    }

    private void ClearSelectedDevicePanel()
    {
        _deviceLoadCts?.Cancel();
        _deviceLoadCts?.Dispose();
        _deviceLoadCts = null;
        _currentDevice = RemoteControlPanelModel.RetainChosenDevice(_currentDevice, _selectedDeviceId);
        _currentVerbs = [];
        _activeInlineForm = null;
        _activeInlineVerb = null;
        _groupViews.Clear();
        _volumeSlider = null;
        _volumeLabel = null;
        _muteButton = null;
        _volumeMuted = false;
        DeviceStateLine.Text = string.Empty;
        DeviceStateLine.Visibility = Visibility.Collapsed;
        ChosenLoading.Visibility = Visibility.Collapsed;
        ChosenError.Visibility = Visibility.Collapsed;
        PanelGroupsHost.Children.Clear();
        NotAllowedSection.Visibility = Visibility.Collapsed;
        NotAllowedList.Children.Clear();
        ChosenSection.Visibility = Visibility.Collapsed;
    }

    private void ShowSelectedDeviceUnavailable(ExchangeDeviceRecord? device)
    {
        _deviceLoadCts?.Cancel();
        _deviceLoadCts?.Dispose();
        _deviceLoadCts = null;
        _currentDevice = device ?? RemoteControlPanelModel.RetainChosenDevice(_currentDevice, _selectedDeviceId);
        _currentVerbs = [];
        _activeInlineForm = null;
        _activeInlineVerb = null;
        _groupViews.Clear();
        _volumeSlider = null;
        _volumeLabel = null;
        _muteButton = null;
        _volumeMuted = false;
        DeviceStateLine.Text = string.Empty;
        DeviceStateLine.Visibility = Visibility.Collapsed;
        ChosenSection.Visibility = Visibility.Visible;
        ChosenSection.IsExpanded = true;
        ChosenLoading.Visibility = Visibility.Collapsed;
        PanelGroupsHost.Children.Clear();
        NotAllowedSection.Visibility = Visibility.Collapsed;
        NotAllowedList.Children.Clear();
        ChosenError.SetResourceReference(TextBlock.TextProperty, "RemoteRefusalUnavailable");
        ChosenError.Visibility = Visibility.Visible;
    }

    private void DevicePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingPicker || DevicePicker.SelectedItem is not ComboBoxItem { Tag: ExchangeDeviceRecord device } || !device.IsOnline)
        {
            return;
        }

        _selectedDeviceId = device.DeviceId;
        HandlerBoundary.Run(nameof(LoadSelectedDeviceAsync), () => LoadSelectedDeviceAsync(device, forceRefresh: true));
    }

    private async Task LoadSelectedDeviceAsync(ExchangeDeviceRecord device, bool forceRefresh)
    {
        _deviceLoadCts?.Cancel();
        _deviceLoadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _deviceLoadCts = cts;
        var token = cts.Token;

        _currentDevice = device;
        _currentVerbs = [];
        _activeInlineForm = null;
        _activeInlineVerb = null;
        _groupViews.Clear();
        _volumeSlider = null;
        _volumeLabel = null;
        _muteButton = null;
        _volumeMuted = false;
        _verbsReadFailed = false;
        var notice = _pendingRefusalNotice;
        _pendingRefusalNotice = null;

        DeviceStateLine.Text = string.Empty;
        DeviceStateLine.Visibility = Visibility.Collapsed;
        ChosenSection.Visibility = Visibility.Visible;
        ChosenSection.IsExpanded = true;
        ChosenLoading.Visibility = Visibility.Visible;
        ChosenError.Visibility = Visibility.Collapsed;
        PanelGroupsHost.Children.Clear();
        NotAllowedSection.Visibility = Visibility.Collapsed;
        NotAllowedList.Children.Clear();

        var asked = DateTimeOffset.UtcNow;
        var verbs = await Controller.VerbsAsync(device, token, forceRefresh);
        if (_closed || token.IsCancellationRequested || !string.Equals(_currentDevice?.DeviceId, device.DeviceId, StringComparison.Ordinal))
        {
            return;
        }

        ChosenLoading.Visibility = Visibility.Collapsed;
        if (verbs is null)
        {
            _verbsReadFailed = true;
            // The failed read is in the sent list; its reason names the next step (DEVICE-EXCHANGE item GE).
            var recorded = Controller.Sent.FirstOrDefault(line => line.At >= asked
                && string.Equals(line.Verb, "commands", StringComparison.Ordinal)
                && string.Equals(line.DeviceName, device.DeviceName, StringComparison.Ordinal));
            ChosenError.Text = RemoteControlText.Refusal(RemoteControlPanelModel.ReadRefusalReason(recorded?.Outcome));
            ChosenError.Visibility = Visibility.Visible;
            return;
        }

        _currentVerbs = verbs.Commands;
        RenderPanel();
        if (notice is not null)
        {
            // STRWIN-0444 (S19-5): the reload redrew the groups that held the refusal; it stays readable here.
            ChosenError.Text = notice;
            ChosenError.Visibility = Visibility.Visible;
        }

        var state = await Controller.ProbeStateAsync(device, verbs.Commands, token);
        if (_closed || token.IsCancellationRequested || !string.Equals(_currentDevice?.DeviceId, device.DeviceId, StringComparison.Ordinal))
        {
            return;
        }

        var line = RemoteControlText.FormatDeviceState(state);
        DeviceStateLine.Text = line;
        DeviceStateLine.Visibility = line.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyProbedVolume(state);
    }

    private async Task<ExchangeSourceService.ExchangeCommandOutcome?> SendPanelCommandAsync(
        ExchangeDeviceRecord device,
        AppCommandEntry entry,
        string actionCaption,
        JsonObject args,
        int delaySeconds,
        GroupView groupView,
        string? listVerbForRows = null)
    {
        if (RemoteCommandController.RequiresConfirm(entry) && !ConfirmSend(device, entry, actionCaption, args))
        {
            return null;
        }

        groupView.PrintedBox.Visibility = Visibility.Collapsed;
        groupView.StatusText.Visibility = Visibility.Visible;
        groupView.StatusText.Text = LocalizationService.Get("RemoteAnswerWaiting");
        AutomationProperties.SetAutomationId(groupView.StatusText, $"answer.{entry.Name.Replace(' ', '-')}");
        AnnounceStatus(groupView.StatusText);

        var outcome = await Controller.SendAsync(device, entry, actionCaption, args, delaySeconds, CancellationToken.None);
        if (_closed)
        {
            return null;
        }

        if (outcome.Answer is { } answer)
        {
            ShowPanelAnswer(device, entry, answer, groupView, listVerbForRows);
            return outcome;
        }

        groupView.StatusText.Text = RemoteControlText.Refusal(outcome.Reason);
        AnnounceStatus(groupView.StatusText);
        if (string.Equals(outcome.Reason, RemoteCommandReason.NotPermitted, StringComparison.Ordinal))
        {
            _pendingRefusalNotice = groupView.StatusText.Text;
            await ReloadIfStillChosenAsync(device.DeviceId);
        }

        return outcome;
    }

    // STRWIN-0417 (S19-3): a late `not-permitted` of another device must not bring its panel back under the current pick,
    // where the next press would go to it. The controller has already dropped that device's cached verbs.
    private Task ReloadIfStillChosenAsync(string deviceId) =>
        _currentDevice is { IsOnline: true } current && string.Equals(current.DeviceId, deviceId, StringComparison.Ordinal)
            ? LoadSelectedDeviceAsync(current, forceRefresh: true)
            : Task.CompletedTask;

    private void ShowPanelAnswer(
        ExchangeDeviceRecord device,
        AppCommandEntry entry,
        RemoteCommandReply answer,
        GroupView groupView,
        string? listVerbForRows)
    {
        var refusalToken = answer.Reason ?? answer.Status;
        if (string.Equals(refusalToken, RemoteCommandReason.NotPermitted, StringComparison.Ordinal))
        {
            groupView.StatusText.Text = RemoteControlText.Refusal(refusalToken);
            AnnounceStatus(groupView.StatusText);
            _pendingRefusalNotice = groupView.StatusText.Text;
            HandlerBoundary.Run(nameof(LoadSelectedDeviceAsync), () => ReloadIfStillChosenAsync(device.DeviceId));
            return;
        }

        if (string.Equals(answer.Status, AppCommandStatus.Done, StringComparison.Ordinal)
            && listVerbForRows is not null
            && answer.Data.ValueKind == JsonValueKind.Object)
        {
            groupView.StatusText.Visibility = Visibility.Collapsed;
            RenderListRows(device, listVerbForRows, answer.Data, groupView);
            return;
        }

        if (answer.Data.ValueKind != JsonValueKind.Object)
        {
            groupView.StatusText.Text = refusalToken is "unavailable" or "unsupported" or "not-permitted" or "declined" or "expired" or "timeout"
                ? RemoteControlText.Refusal(refusalToken)
                : RemoteControlText.Outcome(refusalToken);
            AnnounceStatus(groupView.StatusText);
            return;
        }

        if (answer.Data.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.String)
        {
            var ended = answer.Data.TryGetProperty("exit", out var exit) && exit.ValueKind == JsonValueKind.Number
                ? LocalizationService.Format("RemoteExitCode", exit.GetRawText())
                : RemoteControlText.Outcome(refusalToken);
            groupView.StatusText.Text = answer.Truncated ? $"{ended} {LocalizationService.Get("RemoteOutputTruncated")}" : ended;
            groupView.PrintedBox.Text = output.GetString();
            groupView.PrintedBox.Visibility = Visibility.Visible;
            AnnounceStatus(groupView.StatusText);
            return;
        }

        groupView.StatusText.Text = FormatAnswerSummary(answer);
        AnnounceStatus(groupView.StatusText);
    }

    private static string FormatAnswerSummary(RemoteCommandReply answer)
    {
        if (string.Equals(answer.Status, AppCommandStatus.Done, StringComparison.Ordinal))
        {
            if (answer.Data.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String)
            {
                return $"{RemoteControlText.Outcome(answer.Status)}: {path.GetString()}";
            }

            return answer.Data.ValueKind == JsonValueKind.Object && answer.Data.EnumerateObject().Any()
                ? $"{RemoteControlText.Outcome(answer.Status)} · {JsonSerializer.Serialize(answer.Data)}"
                : RemoteControlText.Outcome(answer.Status);
        }

        return RemoteControlText.Outcome(answer.Reason ?? answer.Status);
    }

    private static void AnnounceStatus(TextBlock status)
    {
        if (UIElementAutomationPeer.FromElement(status) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private void RefreshSent()
    {
        var sent = Controller.Sent;
        SentEmpty.Visibility = sent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SentList.ItemsSource = sent.Select(line =>
        {
            var caption = string.IsNullOrWhiteSpace(line.ActionCaption)
                ? RemoteControlText.Summary(line.Verb, line.Verb)
                : line.ActionCaption;
            return $"{RemoteControlText.Time(line.At)} {line.DeviceName} - {caption}: {RemoteControlText.Outcome(line.Outcome)}";
        }).ToArray();
    }

    /// <summary>
    /// W8 (0.17/0.20): high-risk confirmation with <c>send-title-named</c>, controller-side class wording,
    /// and <c>send-restart-after-sign-in</c> when <c>device restart</c> reports <c>after-sign-in</c>.
    /// </summary>
    private bool ConfirmSend(ExchangeDeviceRecord device, AppCommandEntry entry, string actionCaption, JsonObject args)
    {
        var terminalLines = new List<string>();
        foreach (var (name, value) in args)
        {
            if (RemoteControlText.IsTerminalText(entry, name) && value is not null)
            {
                terminalLines.Add(VisibleText.Escape(value.ToString()));
            }
        }

        var body = RemoteControlText.ControllerClassName(entry.Risk);
        if (string.Equals(entry.Name, "device restart", StringComparison.Ordinal)
            && string.Equals(entry.Remote?.Returns, AppCommandRemote.ReturnsAfterSignIn, StringComparison.Ordinal))
        {
            body = $"{body}{Environment.NewLine}{LocalizationService.Get("RemoteSendRestartAfterSignIn")}";
        }

        return KitDialogHelper.ShowQuestion(
            this,
            "remote-confirm-send",
            LocalizationService.Format("RemoteSendTitleNamed", actionCaption, device.DeviceName),
            body,
            Tone.Warning,
            [
                new DialogAnswer("cancel", LocalizationService.Get("RemoteCancel"), AnswerRole.Cancel) { IsDefault = true },
                new DialogAnswer("send", LocalizationService.Get("RemoteSend"), AnswerRole.Affirmative)
            ],
            details: terminalLines.Count > 0 ? () => terminalLines : null).IsAffirmative;
    }

    /// <summary>A hidden box for text another device reads or writes - always left to right.</summary>
    private static TextBox ReadOnlyText(string nameKey)
    {
        var box = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FlowDirection = System.Windows.FlowDirection.LeftToRight,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 6, 0, 0)
        };
        if (KitApp.Host is not null)
        {
            box.SetResourceReference(FrameworkElement.StyleProperty, "Kit.ReadOnlyText");
        }

        box.SetResourceReference(AutomationProperties.NameProperty, nameKey);
        return box;
    }
}
