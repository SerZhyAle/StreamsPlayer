using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0364: connection import, QR/camera discovery, Exchange STANDARD settings sync,
/// External control listening/launcher, Google Drive sign-in, and dialog helpers for the kit Exchange page.
/// </summary>
internal sealed partial class KitSettingsSession
{
    internal void FillExchangeConnection(ExchangeConnectionString data, bool reveal = true)
    {
        _fillingExchange = true;
        try
        {
            _exchangeSecretBox?.Clear();
            _exchangeAddress = data.Host;
            _exchangePort = data.Port.ToString(CultureInfo.InvariantCulture);
            _exchangeLogin = data.Login ?? string.Empty;
            _importedExchange = data;
            _exchangeStringEntryVisible = false;
            _exchangeStringText = string.Empty;
        }
        finally
        {
            _fillingExchange = false;
        }

        if (reveal)
        {
            NotifyExchangeChanged();
            ActiveWindow?.Navigate(KitSettingsShell.ExchangePageId, "exchange.preview");
        }
    }

    internal void OnExchangeEndpointChanged()
    {
        if (_fillingExchange || _importedExchange is null)
        {
            return;
        }

        _importedExchange = null;
        _exchangeSecretBox?.Clear();
        NotifyExchangeChanged();
    }

    internal void OpenExchangeStringImport()
    {
        _exchangeStringEntryVisible = true;
        try
        {
            _exchangeStringText = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        }
        catch (Exception exception) when (exception is COMException or ThreadStateException)
        {
            ShowExchangeInfoDialog(
                "exchange.paste-failed",
                LocalizationService.Get("ExchangeTitle"),
                LocalizationService.Get("PasteClipboardFailed"),
                Tone.Warning);
        }

        NotifyExchangeChanged();
        ActiveWindow?.Navigate(KitSettingsShell.ExchangePageId, "exchange.import-string.text");
    }

    internal void ReadExchangeString() =>
        ApplyExchangeImport(ExchangeConnectionImport.ReadText(_exchangeStringText));

    internal Task ImportExchangeFileAsync() =>
        RunExchangeActionAsync(async () =>
        {
            var dialog = new OpenFileDialog
            {
                Filter = LocalizationService.Get("ExchangeStringFileFilter"),
                Title = LocalizationService.Get("ExchangeImportFile")
            };
            if (dialog.ShowDialog(ActiveWindow ?? (Window)MainWindow) != true)
            {
                return;
            }

            ApplyExchangeImport(await ExchangeConnectionImport.ReadFileAsync(dialog.FileName));
        });

    internal Task ImportExchangeQrFileAsync() =>
        RunExchangeActionAsync(async () =>
        {
            var dialog = new OpenFileDialog
            {
                Filter = LocalizationService.Get("ExchangeQrFileFilter"),
                Title = LocalizationService.Get("ExchangeImportQrFile")
            };
            if (dialog.ShowDialog(ActiveWindow ?? (Window)MainWindow) != true)
            {
                return;
            }

            ApplyExchangeImport(ExchangeConnectionImport.ReadQr(await ExchangeQrReader.ReadFileAsync(dialog.FileName)));
        });

    internal Task ImportExchangeQrClipboardAsync() =>
        RunExchangeActionAsync(async () =>
        {
            ExchangePixels? pixels;
            try
            {
                if (!Clipboard.ContainsImage() || Clipboard.GetImage() is not { } image)
                {
                    ShowExchangeInfoDialog(
                        "exchange.qr-clipboard-empty",
                        LocalizationService.Get("ExchangeTitle"),
                        LocalizationService.Get("ExchangeQrClipboardEmpty"));
                    return;
                }

                pixels = ExchangeQrReader.ToPixels(image);
            }
            catch (Exception exception) when (exception is COMException or ThreadStateException)
            {
                ShowExchangeInfoDialog(
                    "exchange.paste-failed",
                    LocalizationService.Get("ExchangeTitle"),
                    LocalizationService.Get("PasteClipboardFailed"),
                    Tone.Warning);
                return;
            }

            var outcome = pixels is null
                ? new ExchangeQrOutcome(ExchangeQrOutcomeKind.Unreadable)
                : await ExchangeQrReader.ReadAsync(pixels);
            ApplyExchangeImport(ExchangeConnectionImport.ReadQr(outcome));
        });

    private async Task ProbeExchangeCamerasAsync()
    {
        if (_probingCameras || IsClosed)
        {
            return;
        }

        _probingCameras = true;
        try
        {
            var found = await ExchangeCameraCatalog.FindAsync();
            if (IsClosed)
            {
                return;
            }

            if (found.Count != _exchangeCameras.Count)
            {
                _exchangeCameras = found;
                NotifyExchangeChanged();
            }
            else
            {
                _exchangeCameras = found;
            }
        }
        finally
        {
            _probingCameras = false;
        }
    }

    internal Task ScanExchangeCameraAsync() =>
        RunExchangeActionAsync(() =>
        {
            var window = new ExchangeCameraScanWindow(_exchangeCameras) { Owner = ActiveWindow ?? (Window)MainWindow };
            if (window.ShowDialog() == true && window.Result is { } result)
            {
                ApplyExchangeImport(result);
            }

            return Task.CompletedTask;
        });

    private void ApplyExchangeImport(ExchangeImportResult result)
    {
        if (result.Data is { } data)
        {
            FillExchangeConnection(data);
            return;
        }

        _exchangeSecretBox?.Clear();
        ShowExchangeInfoDialog(
            "exchange.import-failed",
            LocalizationService.Get("ExchangeTitle"),
            LocalizationService.Get(result.MessageKey!),
            Tone.Warning);
    }

    internal string ExchangePreviewSummary()
    {
        if (_importedExchange is not { } data)
        {
            return string.Empty;
        }

        var nameLine = data.Name is { } name
            ? LocalizationService.Format("ExchangeServerNamed", name)
            : LocalizationService.Get("ExchangeServerUnnamed");
        var known = Exchange.HasAccount
            && ExchangeAccountIdentity.SameEndpoint(data.Host, data.Port, Exchange.Account.Host, Exchange.Account.Port)
            && Exchange.Account.Pin is not null;
        var trustLine = LocalizationService.Get(data.Fingerprint is not null
            ? "ExchangeTrustPinned"
            : known ? "ExchangeTrustKnown" : "ExchangeTrustAsk");
        return data.HasInvitation
            ? nameLine + Environment.NewLine + trustLine + Environment.NewLine + LocalizationService.Get("ExchangeInvitationNote")
            : nameLine + Environment.NewLine + trustLine;
    }

    internal async Task ExchangeSettingsActAsync(bool save)
    {
        if (_exchangeSettingsBusy || !Exchange.CanExchangeSettings)
        {
            return;
        }

        var groups = ChosenSettingsGroups();
        if (groups.Count == 0)
        {
            ShowExchangeSettingsOutcome("ExchangeSettingsChooseGroup", null);
            return;
        }

        var names = string.Join(", ", groups.Select(SettingsGroupName));
        var prompt = save
            ? LocalizationService.Format("ExchangeSettingsSaveConfirm", names)
            : LocalizationService.Format("ExchangeSettingsReadConfirm", names);
        if (!ConfirmExchangeYesNo(
                save ? "exchange.settings.save" : "exchange.settings.read",
                LocalizationService.Get("ExchangeSettingsTitle"),
                prompt,
                save ? Tone.Info : Tone.Warning))
        {
            return;
        }

        _exchangeSettingsBusy = true;
        NotifyExchangeChanged();
        try
        {
            if (save)
            {
                var payload = StandardSettings.Serialize(State, groups);
                var saved = await Exchange.SaveStandardSettingsAsync(payload, CancellationToken.None);
                ShowExchangeSettingsOutcome(saved.MessageKey, saved.UpdatedAt ?? DateTimeOffset.Now);
                return;
            }

            var read = await Exchange.ReadStandardSettingsAsync(CancellationToken.None);
            if (IsClosed)
            {
                // Item ER: the person who asked is gone with the window; nothing is applied behind their back.
                return;
            }

            if (!read.Succeeded || read.Document is not { } document)
            {
                ShowExchangeSettingsOutcome(read.MessageKey, null);
                return;
            }

            await MainWindow.ApplyStandardSettingsAsync(document, groups);
            _exchangeSettingsKey = read.MessageKey;
            _exchangeSettingsMoment = read.UpdatedAt ?? DateTimeOffset.Now;
            WindowScale = UiProfileService.Metrics.Scale;
        }
        finally
        {
            _exchangeSettingsBusy = false;
            if (!IsClosed)
            {
                NotifyExchangeChanged();
            }
        }
    }

    private void ShowExchangeSettingsOutcome(string key, DateTimeOffset? moment)
    {
        if (IsClosed)
        {
            return;
        }

        _exchangeSettingsKey = key;
        _exchangeSettingsMoment = moment;
        NotifyExchangeChanged();
    }

    private List<string> ChosenSettingsGroups()
    {
        var groups = new List<string>();
        if (_exchangeSettingsAppearance)
        {
            groups.Add(StandardSettings.Appearance);
        }

        if (_exchangeSettingsPlayback)
        {
            groups.Add(StandardSettings.Playback);
        }

        if (_exchangeSettingsInterface)
        {
            groups.Add(StandardSettings.Interface);
        }

        return groups;
    }

    private static string SettingsGroupName(string group) => group switch
    {
        StandardSettings.Appearance => LocalizationService.Get("ExchangeSettingsGroupAppearance"),
        StandardSettings.Playback => LocalizationService.Get("ExchangeSettingsGroupPlayback"),
        _ => LocalizationService.Get("ExchangeSettingsGroupInterface")
    };

    internal string ExchangeSettingsStatusText()
    {
        if (_exchangeSettingsKey is { } key)
        {
            var when = (_exchangeSettingsMoment ?? DateTimeOffset.Now).ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            return key switch
            {
                "ExchangeSettingsSavedAt" => LocalizationService.Format("ExchangeSettingsSavedAt", when),
                "ExchangeSettingsReadAt" => LocalizationService.Format("ExchangeSettingsReadAt", when),
                _ => LocalizationService.Get(key)
            };
        }

        return Exchange.CanExchangeSettings ? string.Empty : LocalizationService.Get("ExchangeSettingsUnavailable");
    }

    internal Tone ExchangeSettingsStatusTone() => _exchangeSettingsKey switch
    {
        "ExchangeSettingsSavedAt" or "ExchangeSettingsReadAt" => Tone.Ok,
        null => Tone.Neutral,
        _ => Tone.Warning
    };

    internal async Task SetRemoteListeningAsync(bool listening)
    {
        if (RemoteTarget is not { } target || _remoteBusy)
        {
            return;
        }

        _remoteBusy = true;
        NotifyExchangeChanged();
        bool saved;
        try
        {
            saved = await target.UpdateSettingsAsync(settings => settings with { Listening = listening }, "settings");
        }
        finally
        {
            _remoteBusy = false;
        }

        NotifyExchangeChanged();
        if (IsClosed || ActiveWindow is not { IsVisible: true } window)
        {
            return;
        }

        if (!saved)
        {
            ShowExchangeInfoDialog(
                "exchange.remote.save-failed",
                LocalizationService.Get("RemoteControlTitle"),
                LocalizationService.Get("RemoteSaveFailed"),
                Tone.Warning);
        }
        else if (listening)
        {
            MainWindow.RequestExternalControlAfterSettings(window, showControllers: true);
        }
    }

    internal void OpenExternalControl()
    {
        if (ActiveWindow is { } window)
        {
            MainWindow.RequestExternalControlAfterSettings(window, showControllers: false);
        }
    }

    internal async Task DriveSignInAsync()
    {
        if (_driveSignIn is not null)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _driveSignIn = cancellation;
        NotifyExchangeChanged();
        try
        {
            await Drive.SignInAsync(cancellation.Token);
        }
        finally
        {
            _driveSignIn = null;
            NotifyExchangeChanged();
        }
    }

    internal async Task DriveSignOutAsync()
    {
        if (_driveSignOutBusy)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        _driveSignOutBusy = true;
        NotifyExchangeChanged();
        try
        {
            await Drive.SignOutAsync(cancellation.Token);
        }
        finally
        {
            _driveSignOutBusy = false;
            NotifyExchangeChanged();
        }
    }

    internal void CancelDriveSignIn() => _driveSignIn?.Cancel();

    internal string DriveStatusText() => LocalizationService.Get(Drive.StatusKey);

    internal Tone DriveStatusTone() => Drive.StatusKey switch
    {
        "DriveConnected" => Tone.Ok,
        "DriveSigningIn" => Tone.Info,
        "DriveSignedOut" => Tone.Neutral,
        _ => Tone.Warning
    };

    internal void ShowExchangeInfoDialog(string id, string title, string message, Tone tone = Tone.Info) =>
        KitDialogHelper.ShowQuestion(
            ActiveWindow ?? (Window)MainWindow,
            id,
            title,
            message,
            tone,
            [new DialogAnswer("ok", KitApp.Host?.Strings.Ok ?? "OK", AnswerRole.Cancel) { IsDefault = true }]);

    internal bool ConfirmExchangeYesNo(string id, string title, string message, Tone tone = Tone.Warning) =>
        KitDialogHelper.ShowQuestion(
            ActiveWindow ?? (Window)MainWindow,
            id,
            title,
            message,
            tone,
            [
                new DialogAnswer("no", LocalizationService.Get("AboutValueNo"), AnswerRole.Cancel) { IsDefault = true },
                new DialogAnswer("yes", LocalizationService.Get("AboutValueYes"), AnswerRole.Affirmative)
            ]).IsAffirmative;

    private bool ConfirmExchangePin(string pin) =>
        KitDialogHelper.ShowQuestion(
            ActiveWindow ?? (Window)MainWindow,
            "exchange-trust-confirm",
            LocalizationService.Get("ExchangeTitle"),
            LocalizationService.Get("ExchangeCertificatePrompt"),
            Tone.Warning,
            [
                new DialogAnswer("no", LocalizationService.Get("AboutValueNo"), AnswerRole.Cancel) { IsDefault = true },
                new DialogAnswer("yes", LocalizationService.Get("AboutValueYes"), AnswerRole.Affirmative)
            ],
            details: () =>
            [
                LocalizationService.Format("ExchangeTrustPreviousCode", Exchange.Account.Pin ?? "-"),
                LocalizationService.Format("ExchangeTrustNewCode", pin)
            ]).IsAffirmative;
}
