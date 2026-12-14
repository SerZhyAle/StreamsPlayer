using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0365: Broadcast settings state, validation, live-broadcast confirmations, and
/// LAN-port / link-password bindings for the <c>Sza.UiKit 0.6.0</c> settings shell.
/// </summary>
internal sealed partial class KitSettingsSession
{
    private static readonly string[] BroadcastBitrates = ["96", "128", "160", "192"];

    private string? _broadcastLinkNoticeKey;
    private string _broadcastCapText = string.Empty;
    private int _lastBroadcastCapValue;
    private TextBox? _broadcastLanPortBox;
    private PasswordBox? _broadcastLinkPasswordBox;
    private Action? _broadcastPageRefresh;

    internal BroadcastProducerService Broadcast => ((App)Application.Current).Broadcast;

    internal bool ShowBroadcastControls => Broadcast.Settings.Allowed && !Broadcast.IsGuestOnly;

    internal bool IsBroadcastLinkCustom =>
        ShowBroadcastControls && Broadcast.Settings.Choice == BroadcastLinkChoice.Custom;

    internal bool IsBroadcastLinkGenerated =>
        ShowBroadcastControls && Broadcast.Settings.Choice == BroadcastLinkChoice.Generated;

    internal bool IsBroadcastLinkNone =>
        ShowBroadcastControls && Broadcast.Settings.Choice == BroadcastLinkChoice.None;

    internal string BroadcastCapText => _broadcastCapText;

    private void InitializeBroadcast()
    {
        _lastBroadcastCapValue = Broadcast.Settings.MaxListeners;
        _broadcastCapText = _lastBroadcastCapValue.ToString(CultureInfo.InvariantCulture);
        RegisterClosingHook(CommitBroadcastLanPort);
        RegisterClosedHook(OnBroadcastWindowClosed);
    }

    private void AttachBroadcastWindow(KitWindow window)
    {
        _ = window;
        Broadcast.Changed += OnBroadcastServiceChanged;
    }

    private void OnBroadcastWindowClosed()
    {
        Broadcast.Changed -= OnBroadcastServiceChanged;
        _broadcastLinkPasswordBox?.Clear();
        _broadcastLinkPasswordBox = null;
        _broadcastLanPortBox = null;
        _broadcastPageRefresh = null;
    }

    internal IDisposable SubscribeBroadcastPage(Action refresh)
    {
        _broadcastPageRefresh = refresh;
        return new BroadcastSubscription(() =>
        {
            if (!ReferenceEquals(_broadcastPageRefresh, refresh))
            {
                return;
            }

            _broadcastPageRefresh = null;
            _broadcastLinkPasswordBox?.Clear();
            _broadcastLinkPasswordBox = null;
            _broadcastLanPortBox = null;
        });
    }

    internal void BindBroadcastLanPortBox(TextBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        _broadcastLanPortBox = box;
        box.Text = Broadcast.Settings.LanPort.ToString(CultureInfo.InvariantCulture);
        box.LostFocus += (_, _) => CommitBroadcastLanPort();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitBroadcastLanPort();
            }
        };
    }

    internal void BindBroadcastLinkPasswordBox(PasswordBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        _broadcastLinkPasswordBox = box;
    }

    private void OnBroadcastServiceChanged() => NotifyBroadcastChanged();

    internal void NotifyBroadcastChanged()
    {
        var window = ActiveWindow;
        if (IsClosed || window is null || window.Dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (!window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.BeginInvoke(NotifyBroadcastChanged);
            return;
        }

        if (IsClosed)
        {
            return;
        }

        if (Broadcast.Settings.MaxListeners != _lastBroadcastCapValue)
        {
            _lastBroadcastCapValue = Broadcast.Settings.MaxListeners;
            _broadcastCapText = _lastBroadcastCapValue.ToString(CultureInfo.InvariantCulture);
        }

        SyncBroadcastLanPortBox(discardPortEdit: false);
        if (_broadcastPageRefresh is { } refresh)
        {
            refresh();
        }
        else
        {
            HandlerBoundary.Run(nameof(NotifyBroadcastChanged), RefreshActivePageAsync);
        }
    }

    private void SyncBroadcastLanPortBox(bool discardPortEdit)
    {
        if (_broadcastLanPortBox is { } box && (discardPortEdit || !box.IsKeyboardFocused))
        {
            box.Text = Broadcast.Settings.LanPort.ToString(CultureInfo.InvariantCulture);
        }
    }

    private bool ConfirmLiveBroadcastChange(string promptKey) =>
        Broadcast.Running.Count == 0
        || ConfirmQuestionDialog.Show(
            ActiveWindow ?? (Window)MainWindow,
            LocalizationService.Get(promptKey),
            LocalizationService.Get("BroadcastTitle"));

    internal void SetBroadcastAllowed(bool allowed)
    {
        if (!allowed && !ConfirmLiveBroadcastChange("BroadcastConfirmStopAll"))
        {
            NotifyBroadcastChanged();
            return;
        }

        HandlerBoundary.Run("KitSettingsBroadcast.Allowed", async () =>
        {
            await Broadcast.SetAllowedAsync(allowed);
            NotifyBroadcastChanged();
        });
    }

    internal void SetBroadcastStartWithApp(bool startWithApplication)
    {
        HandlerBoundary.Run("KitSettingsBroadcast.StartWithApp", async () =>
        {
            await Broadcast.UpdateSettingsAsync(settings => settings with
            {
                StartWithApplication = startWithApplication
            });
            NotifyBroadcastChanged();
        });
    }

    internal void SetBroadcastLanListening(bool lanListening)
    {
        if (!lanListening && !ConfirmLiveBroadcastChange("BroadcastConfirmLanOff"))
        {
            NotifyBroadcastChanged();
            return;
        }

        HandlerBoundary.Run("KitSettingsBroadcast.Lan", async () =>
        {
            await Broadcast.UpdateSettingsAsync(settings => settings with
            {
                LanListening = lanListening
            });
            NotifyBroadcastChanged();
        });
    }

    internal void CommitBroadcastLanPort()
    {
        if (_broadcastLanPortBox is not { } box)
        {
            return;
        }

        if (!int.TryParse(box.Text, out var port)
            || port is < 1 or > 65535
            || port == Broadcast.Settings.LanPort)
        {
            // Nothing is saved, so the box must not go on showing the typed text as if it were in force.
            SyncBroadcastLanPortBox(discardPortEdit: true);
            return;
        }

        if (!ConfirmLiveBroadcastChange("BroadcastConfirmStopAll"))
        {
            SyncBroadcastLanPortBox(discardPortEdit: true);
            return;
        }

        HandlerBoundary.Run(nameof(CommitBroadcastLanPort), async () =>
        {
            await Broadcast.UpdateSettingsAsync(settings => settings with { LanPort = port });
            NotifyBroadcastChanged();
        });
    }

    internal void SetBroadcastCapText(string value)
    {
        if (!int.TryParse(value, out var cap)
            || cap is < 0 or > 64
            || cap == Broadcast.Settings.MaxListeners)
        {
            // Nothing is saved, so the field goes back to the cap in force.
            _broadcastCapText = Broadcast.Settings.MaxListeners.ToString(CultureInfo.InvariantCulture);
            NotifyBroadcastChanged();
            return;
        }

        _broadcastCapText = cap.ToString(CultureInfo.InvariantCulture);
        _lastBroadcastCapValue = cap;
        HandlerBoundary.Run("KitSettingsBroadcast.Cap",
            () => Broadcast.UpdateSettingsAsync(settings => settings with { MaxListeners = cap }));
    }

    internal void SetBroadcastSampleRate(string value)
    {
        var sampleRate = string.Equals(value, "48000", StringComparison.Ordinal) ? 48000 : 44100;
        HandlerBoundary.Run("KitSettingsBroadcast.SampleRate",
            () => Broadcast.UpdateSettingsAsync(settings => settings with { SampleRate = sampleRate }));
    }

    internal void SetBroadcastMicChannels(string value)
    {
        var channels = string.Equals(value, "2", StringComparison.Ordinal) ? 2 : 1;
        HandlerBoundary.Run("KitSettingsBroadcast.MicChannels",
            () => Broadcast.UpdateSettingsAsync(settings => settings with { MicrophoneChannels = channels }));
    }

    internal void SetBroadcastSoundChannels(string value)
    {
        var channels = string.Equals(value, "2", StringComparison.Ordinal) ? 2 : 1;
        HandlerBoundary.Run("KitSettingsBroadcast.SoundChannels",
            () => Broadcast.UpdateSettingsAsync(settings => settings with { SystemSoundChannels = channels }));
    }

    internal string ReadBroadcastBitrate()
    {
        var text = Broadcast.Settings.BitrateKbps.ToString(CultureInfo.InvariantCulture);
        return Array.IndexOf(BroadcastBitrates, text) >= 0 ? text : "128";
    }

    internal void SetBroadcastBitrate(string value)
    {
        var bitrate = int.TryParse(value, out var parsed) && parsed is >= 32 and <= 320 ? parsed : 128;
        HandlerBoundary.Run("KitSettingsBroadcast.Bitrate",
            () => Broadcast.UpdateSettingsAsync(settings => settings with { BitrateKbps = bitrate }));
    }

    internal void SetBroadcastLinkChoice(string value)
    {
        _broadcastLinkNoticeKey = null;
        if (!Enum.TryParse<BroadcastLinkChoice>(value, out var choice)
            || !Enum.IsDefined(choice)
            || choice == Broadcast.Settings.Choice)
        {
            return;
        }

        if (!ConfirmLiveBroadcastChange("BroadcastConfirmRevokeLink"))
        {
            NotifyBroadcastChanged();
            return;
        }

        HandlerBoundary.Run("KitSettingsBroadcast.LinkChoice", async () =>
        {
            await Broadcast.SetLinkChoiceAsync(choice, customPassword: null);
            NotifyBroadcastChanged();
        });
    }

    internal void SaveBroadcastLinkPassword()
    {
        var typed = _broadcastLinkPasswordBox?.Password ?? string.Empty;
        if (!BroadcastLinkPassword.IsAcceptable(typed))
        {
            _broadcastLinkNoticeKey = "BroadcastLinkPasswordInvalid";
            NotifyBroadcastChanged();
            return;
        }

        if (!ConfirmLiveBroadcastChange("BroadcastConfirmRevokeLink"))
        {
            return;
        }

        _broadcastLinkNoticeKey = null;
        HandlerBoundary.Run("KitSettingsBroadcast.LinkSave", async () =>
        {
            await Broadcast.SetLinkChoiceAsync(BroadcastLinkChoice.Custom, typed);
            _broadcastLinkPasswordBox?.Clear();
            NotifyBroadcastChanged();
        });
    }

    internal void RenewBroadcastLinkPassword()
    {
        if (ConfirmLiveBroadcastChange("BroadcastConfirmRevokeLink"))
        {
            HandlerBoundary.Run("KitSettingsBroadcast.LinkRenew", () => Broadcast.RenewLinkPasswordAsync());
        }
    }

    internal string BroadcastLinkStatusText()
    {
        var notice = _broadcastLinkNoticeKey
            ?? (Broadcast.OutcomeKey == "BroadcastLinkChanged" ? Broadcast.OutcomeKey : null);
        return notice is null ? string.Empty : LocalizationService.Get(notice);
    }

    internal Tone BroadcastLinkStatusTone() =>
        string.Equals(_broadcastLinkNoticeKey, "BroadcastLinkPasswordInvalid", StringComparison.Ordinal)
            ? Tone.Warning
            : Tone.Ok;

    internal void OpenBroadcastWindow()
    {
        if (ActiveWindow is { } window)
        {
            MainWindow.RequestBroadcastWindowAfterSettings(window);
        }
    }

    private sealed class BroadcastSubscription(Action onDispose) : IDisposable
    {
        private Action? _onDispose = onDispose;

        public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }
}
