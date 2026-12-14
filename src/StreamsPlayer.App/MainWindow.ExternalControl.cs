using System.ComponentModel;
using System.IO;
using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

public partial class MainWindow
{
    private readonly SettingsUiStateStore _externalControlState = new(Path.Combine(AppPaths.DataDirectory, "external-control"));
    private ExternalControlWindow? _externalControlWindow;
    private Task _externalControlWrite = Task.CompletedTask;
    private bool _openingExternalControl;
    private bool _showExternalControllers;
    private bool? _externalControlAfterSettings;

    internal Task ExternalControlPlacementWrite => _externalControlWrite;

    /// <summary>
    /// STRWIN-0371 (<c>REMOTE-CONTROL</c> 0.21 / <c>WINDOW.md</c> section 2 item 9): opens or brings forward
    /// the External control window for local <c>show --page external-control</c>, changing no setting.
    /// </summary>
    internal Task OpenExternalControlForCommandAsync() => OpenExternalControlAsync(showControllers: false);

    internal void RequestExternalControlAfterSettings(Window settings, bool showControllers)
    {
        _externalControlAfterSettings = showControllers;
        settings.Close();
        if (settings.IsVisible)
        {
            _externalControlAfterSettings = null;
        }
    }

    private async Task OpenExternalControlAsync(bool showControllers)
    {
        if (_externalControlWindow is { } existing)
        {
            existing.BringForward(showControllers);
            return;
        }

        _showExternalControllers |= showControllers;
        if (_openingExternalControl || ((App)Application.Current).RemoteTarget is not { } target)
        {
            return;
        }

        _openingExternalControl = true;
        try
        {
            await _externalControlWrite;
            var state = await _externalControlState.LoadAsync();
            if (_shuttingDown || Dispatcher.HasShutdownStarted)
            {
                return;
            }

            var initialView = _showExternalControllers ? 1 : state.LastPageIndex;
            var rememberedDevice = state.Viewports.TryGetValue("c1-device", out var viewport) ? viewport.GroupId : null;
            var window = new ExternalControlWindow(
                this, target, state.Window, initialView, rememberedDevice,
                owner: IsVisible ? this : null,
                placementReference: DialogOwner);
            _externalControlWindow = window;
            void SavePlacement(object? sender, CancelEventArgs e)
            {
                if (e.Cancel)
                {
                    return;
                }

                var updated = state with { LastPageIndex = window.ActiveViewIndex };
                if (window.CurrentPlacement() is { } placement)
                {
                    updated = updated with { Window = placement };
                }

                if (!string.IsNullOrWhiteSpace(window.SelectedControllerDeviceId))
                {
                    var viewports = new Dictionary<string, SettingsViewportAnchor>(updated.Viewports, StringComparer.Ordinal)
                    {
                        ["c1-device"] = new SettingsViewportAnchor(window.SelectedControllerDeviceId, 0)
                    };
                    updated = updated with { Viewports = viewports };
                }

                _externalControlWrite = SaveExternalControlPlacementAsync(_externalControlWrite, updated);
            }

            Closing += SavePlacement;
            window.Closing += SavePlacement;
            window.Closed += (_, _) =>
            {
                Closing -= SavePlacement;
                _externalControlWindow = null;
            };
            window.Show();
            window.BringForward(_showExternalControllers);
        }
        finally
        {
            _openingExternalControl = _showExternalControllers = false;
        }
    }

    private async Task SaveExternalControlPlacementAsync(Task precedingWrite, SettingsUiState state)
    {
        await precedingWrite.ConfigureAwait(false);
        await _externalControlState.SaveAsync(state).ConfigureAwait(false);
    }

    private readonly Queue<ExchangeDeviceRecord> _pendingNewDeviceOffers = new();
    private bool _optInPromptOpen;

    /// <summary>
    /// STRWIN-0359 / REMOTE-CONTROL 0.15 rule 8: plain-language opt-in question after the first successful sign-in.
    /// </summary>
    internal Task OfferFirstSignInRemoteOptInAsync(Window? owner) =>
        OfferRemoteOptInCoreAsync(owner, isRefusalOffer: false);

    /// <summary>
    /// STRWIN-0359 / rule 8: one-time offer from External control after a request was refused while listening was off.
    /// </summary>
    internal Task OfferRefusalRemoteOptInAsync(Window? owner) =>
        OfferRemoteOptInCoreAsync(owner, isRefusalOffer: true);

    private async Task OfferRemoteOptInCoreAsync(Window? owner, bool isRefusalOffer)
    {
        if (_shuttingDown || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (((App)Application.Current).RemoteTarget is not { } target
            || !Exchange.IsActive
            || Exchange.Account.Guest
            || target.Settings.Listening
            || (isRefusalOffer ? target.Settings.RefusalOfferAsked : target.Settings.FirstSignInAsked))
        {
            return;
        }

        _optInPromptOpen = true;
        try
        {
            using var directoryLease = Exchange.AcquireDirectory(follow: false);
            var host = owner is { IsVisible: true } ? owner : DialogOwner;
            var outcome = KitDialogHelper.ShowQuestion(
                host,
                isRefusalOffer ? "remote-opt-in-refusal" : "remote-opt-in-first-signin",
                LocalizationService.Get("RemoteOptInTitle"),
                LocalizationService.Get("RemoteOptInBody"),
                Tone.Info,
                [
                    new DialogAnswer("yes", LocalizationService.Get("AboutValueYes"), AnswerRole.Other),
                    new DialogAnswer("not-now", LocalizationService.Get("RemoteOptInNotNow"), AnswerRole.Cancel)
                ]);

            if (string.Equals(outcome.AnswerId, "yes", StringComparison.Ordinal))
            {
                if (!Exchange.IsDirectoryFresh)
                {
                    await Exchange.WaitForDirectoryAsync(TimeSpan.FromSeconds(2));
                }

                var eligible = target.ReadEligibleControllersNow();
                await target.UpdateSettingsAsync(
                    settings => isRefusalOffer ? settings.AcceptRefusalOffer(eligible) : settings.AcceptFirstSignIn(eligible),
                    isRefusalOffer ? "refusal-opt-in" : "first-sign-in-opt-in");
            }
            else
            {
                await target.UpdateSettingsAsync(
                    settings => isRefusalOffer ? settings.DeclineRefusalOffer() : settings.DeclineFirstSignIn(),
                    isRefusalOffer ? "refusal-opt-in-declined" : "first-sign-in-declined");
            }
        }
        finally
        {
            _optInPromptOpen = false;
            DrainPendingNewDeviceOffers();
        }
    }

    /// <summary>
    /// STRWIN-0359 / rule 8: one-time offer when a new <c>e2e-v1</c> device joins the account while listening is on.
    /// </summary>
    internal async Task OfferNewDeviceRemoteOptInAsync(ExchangeDeviceRecord device)
    {
        if (_shuttingDown || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (IsCompact)
        {
            await WhenCatalogShownAsync(() => OfferNewDeviceRemoteOptInAsync(device));
            return;
        }

        if (!IsVisible)
        {
            ((App)Application.Current).RemoteTarget?.ReleaseNewDeviceOffer(device.DeviceId);
            return;
        }

        if (_optInPromptOpen)
        {
            _pendingNewDeviceOffers.Enqueue(device);
            return;
        }

        _optInPromptOpen = true;
        try
        {
            await ShowSingleNewDeviceOfferAsync(device);
            while (_pendingNewDeviceOffers.Count > 0 && !_shuttingDown && !IsCompact && IsVisible && !Dispatcher.HasShutdownStarted)
            {
                await ShowSingleNewDeviceOfferAsync(_pendingNewDeviceOffers.Dequeue());
            }
        }
        finally
        {
            _optInPromptOpen = false;
            DrainPendingNewDeviceOffers();
        }
    }

    private async Task ShowSingleNewDeviceOfferAsync(ExchangeDeviceRecord device)
    {
        if (((App)Application.Current).RemoteTarget is not { } target
            || !target.Settings.Listening
            || !target.Settings.KnownDevicesSeeded
            || target.Settings.GrantFor(device.DeviceId) is not null
            || target.Settings.KnownDeviceIds.Contains(device.DeviceId)
            || !target.IsController(device.DeviceId))
        {
            return;
        }

        var name = string.IsNullOrWhiteSpace(device.DeviceName)
            ? LocalizationService.Get("RemoteUnknownDevice")
            : device.DeviceName;
        var outcome = KitDialogHelper.ShowQuestion(
            DialogOwner,
            "remote-opt-in-new-device",
            LocalizationService.Get("RemoteNewDeviceOptInTitle"),
            LocalizationService.Format("RemoteNewDeviceOptInBody", name),
            Tone.Info,
            [
                new DialogAnswer("yes", LocalizationService.Get("AboutValueYes"), AnswerRole.Other),
                new DialogAnswer("not-now", LocalizationService.Get("RemoteOptInNotNow"), AnswerRole.Cancel)
            ]);

        if (string.Equals(outcome.AnswerId, "yes", StringComparison.Ordinal))
        {
            await target.UpdateSettingsAsync(
                settings => settings.AcceptNewDevice(device.DeviceId, device.DeviceName),
                "new-device-opt-in");
        }
        else
        {
            await target.UpdateSettingsAsync(
                settings => settings.DeclineNewDevice(device.DeviceId),
                "new-device-declined");
        }
    }

    private void DrainPendingNewDeviceOffers()
    {
        if (_pendingNewDeviceOffers.Count == 0 || _shuttingDown || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (IsCompact)
        {
            _ = WhenCatalogShownAsync(() =>
            {
                DrainPendingNewDeviceOffers();
                return Task.CompletedTask;
            });
            return;
        }

        if (!IsVisible)
        {
            return;
        }

        var next = _pendingNewDeviceOffers.Dequeue();
        HandlerBoundary.Run(nameof(OfferNewDeviceRemoteOptInAsync), () => OfferNewDeviceRemoteOptInAsync(next));
    }
}
