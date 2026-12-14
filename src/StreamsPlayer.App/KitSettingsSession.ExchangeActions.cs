using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0364: Exchange server actions (enrollment, trust replacement, password change,
/// diagnostics, sign-out, guest sign-out, and status/display formatters) for the kit shell.
/// </summary>
internal sealed partial class KitSettingsSession
{
    internal async Task RunExchangeActionAsync(Func<Task> action)
    {
        if (IsExchangeBusy)
        {
            return;
        }

        _exchangeBusy = IsActionRunning = true;
        NotifyExchangeChanged();
        try
        {
            await action();
        }
        catch (ExchangeCertificateException exception)
        {
            KitDialogHelper.ShowQuestion(
                ActiveWindow ?? (Window)MainWindow,
                "exchange-string-mismatch",
                LocalizationService.Get("ExchangeTitle"),
                ExchangeFailurePresentation.Text(exception.FailureRow ?? ExchangeFailureRows.CertificateNotNamed),
                Tone.Warning,
                [new DialogAnswer("close", LocalizationService.Get("Close"), AnswerRole.Cancel) { IsDefault = true }],
                details: () =>
                [
                    LocalizationService.Format("ExchangeTrustExpectedCode", exception.Previous ?? "-"),
                    LocalizationService.Format("ExchangeTrustReceivedCode", exception.Presented)
                ]);
        }
        catch (Exception exception)
        {
            // Account details and server exception text never enter the diagnostic log - the type alone does (SP-0247).
            HandlerBoundary.Record("EXCHANGE ACTION FAULT | type=" + exception.GetType().Name);
            ShowExchangeInfoDialog(
                "exchange.storage-failed",
                LocalizationService.Get("ExchangeTitle"),
                LocalizationService.Get("ExchangeStorageFailed"),
                Tone.Warning);
        }
        finally
        {
            _exchangeBusy = IsActionRunning = false;
            NotifyExchangeChanged();
        }
    }

    internal async Task EnrollExchangeAsync()
    {
        if (IsExchangeBusy)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        var joined = false;
        _exchangeCancellation = cancellation;
        try
        {
            await RunExchangeActionAsync(async () =>
            {
                if (!int.TryParse(_exchangePort, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
                    || port is < 1 or > 65535
                    || string.IsNullOrWhiteSpace(_exchangeAddress)
                    || string.IsNullOrWhiteSpace(_exchangeLogin)
                    || !HasExchangeProof())
                {
                    if (string.IsNullOrWhiteSpace(_exchangeAddress)
                        || !int.TryParse(_exchangePort, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                    {
                        ActiveWindow?.Navigate(KitSettingsShell.ExchangePageId, "exchange.address");
                    }

                    ShowExchangeInfoDialog(
                        "exchange.invalid-entry",
                        LocalizationService.Get("ExchangeTitle"),
                        LocalizationService.Get("ExchangeInvalidEntry"),
                        Tone.Warning);
                    return;
                }

                var host = _exchangeAddress.Trim();
                var login = _exchangeLogin.Trim();
                if (Exchange.IsEntryBoundReached(host, port, login))
                {
                    Exchange.ReportEntryBoundReached();
                    return;
                }

                ExchangeAccount? accountToLeave = null;
                if (Exchange.RequiresLeave(host, port, login))
                {
                    accountToLeave = Exchange.Account;
                    if (!ConfirmExchangeYesNo(
                            "exchange.replace",
                            LocalizationService.Get("ExchangeTitle"),
                            LocalizationService.Format("ExchangeReplacePrompt", AccountDisplay(accountToLeave)),
                            Tone.Warning))
                    {
                        return;
                    }
                }

                var requiredPin = _importedExchange?.Fingerprint;
                var probe = await Exchange.ProbeCertificateAsync(host, port, requiredPin, cancellation.Token);
                if (probe is null)
                {
                    return;
                }

                var pin = probe.Fingerprint;
                var needsConfirmation = requiredPin is null
                    ? pin != Exchange.Account.Pin
                        || !ExchangeAccountIdentity.SameEndpoint(host, port, Exchange.Account.Host, Exchange.Account.Port)
                    : probe.ReplacesHeldPin;
                if (needsConfirmation && !ConfirmExchangePin(pin))
                {
                    return;
                }

                var characters = ExtractExchangeProofChars();
                try
                {
                    _exchangeSecretBox?.Clear();
                    await Exchange.EnrollAsync(
                        host,
                        port,
                        login,
                        _exchangeUsePairingCode,
                        characters,
                        pin,
                        accountToLeave,
                        cancellation.Token,
                        requireImportedPin: requiredPin is not null,
                        pinReplacementConfirmed: needsConfirmation);
                    joined = Exchange.EnrollmentOutcomeKey is null && Exchange.Account.Token is not null;
                    if (Exchange.GuestOutcomeKey == "ExchangeGuestSignedIn"
                        && Exchange.EnrollmentOutcomeKey is null
                        && Exchange.Account.Token is null)
                    {
                        _importedExchange = null;
                        _fillingExchange = true;
                        _exchangeAddress = string.Empty;
                        _exchangePort = string.Empty;
                        _exchangeLogin = string.Empty;
                        _fillingExchange = false;
                    }

                    if (accountToLeave is not null && Exchange.LeaveOutcomeKey == "ExchangeForgottenOffline")
                    {
                        ShowExchangeInfoDialog(
                            "exchange.forgotten-offline",
                            LocalizationService.Get("ExchangeTitle"),
                            LocalizationService.Get("ExchangeForgottenOffline"));
                    }
                }
                finally
                {
                    Array.Clear(characters);
                }
            });
        }
        finally
        {
            _exchangeCancellation = null;
            _exchangeSecretBox?.Clear();
            NotifyExchangeChanged();
        }

        if (joined)
        {
            await MainWindow.OfferFirstSignInRemoteOptInAsync(ActiveWindow ?? (Window)MainWindow);
            MainWindow.OpenExchangeBroadcasts(ActiveWindow ?? (Window)MainWindow);
        }
    }

    private bool HasExchangeProof()
    {
        if (_exchangeSecretBox is null)
        {
            return false;
        }

        using var proof = _exchangeSecretBox.SecurePassword;
        return proof.Length > 0;
    }

    private char[] ExtractExchangeProofChars()
    {
        if (_exchangeSecretBox is null)
        {
            return [];
        }

        using var password = _exchangeSecretBox.SecurePassword;
        var pointer = Marshal.SecureStringToBSTR(password);
        var characters = new char[password.Length];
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

    internal async Task AcceptExchangeTrustAsync()
    {
        if (IsExchangeBusy)
        {
            return;
        }

        if (Exchange.PresentedFingerprint is { } pin && ConfirmExchangePin(pin))
        {
            await RunExchangeActionAsync(() => Exchange.AcceptReplacementPinAsync(pin));
        }
    }

    internal Task SetExchangeEnabledAsync(bool enabled) =>
        RunExchangeActionAsync(() => Exchange.SetEnabledAsync(enabled));

    internal Task SetExchangeAutoAcceptCastsAsync(bool autoAccept) =>
        RunExchangeActionAsync(() => Exchange.SetAutoAcceptCastsAsync(autoAccept));

    internal async Task ForgetExchangeAsync()
    {
        if (IsExchangeBusy || !Exchange.HasAccount)
        {
            return;
        }

        if (!ConfirmExchangeYesNo(
                "exchange.leave",
                LocalizationService.Get("ExchangeTitle"),
                LocalizationService.Format("ExchangeLeavePrompt", AccountDisplay(Exchange.Account))))
        {
            return;
        }

        await RunExchangeActionAsync(Exchange.ForgetAsync);
        if (Exchange.Account.Host.Length == 0)
        {
            _fillingExchange = true;
            _exchangeAddress = string.Empty;
            _exchangePort = string.Empty;
            _exchangeLogin = string.Empty;
            _fillingExchange = false;
        }

        _exchangeSecretBox?.Clear();
        NotifyExchangeChanged();
    }

    internal async Task SignOutGuestAsync(ExchangeAccount entry)
    {
        if (IsExchangeBusy)
        {
            return;
        }

        if (!ConfirmExchangeYesNo(
                "exchange.guest-sign-out",
                LocalizationService.Get("ExchangeTitle"),
                LocalizationService.Format("ExchangeGuestSignOutPrompt", AccountDisplay(entry))))
        {
            return;
        }

        await RunExchangeActionAsync(() => Exchange.SignOutGuestAsync(entry));
    }

    internal void ChangeExchangePassword()
    {
        if (IsExchangeBusy || Exchange.Account.Token is null)
        {
            return;
        }

        var dialog = new ExchangePasswordWindow(Exchange) { Owner = ActiveWindow ?? (Window)MainWindow };
        dialog.ShowDialog();
        NotifyExchangeChanged();
    }

    internal void ExchangeDiagnose_Click()
    {
        var typed = _exchangeAddress.Trim();
        var hasTyped = typed.Length > 0
            && int.TryParse(_exchangePort, NumberStyles.Integer, CultureInfo.InvariantCulture, out var typedPort)
            && typedPort is >= 1 and <= 65535;
        var host = hasTyped ? ExchangeAccountIdentity.NormalizeHost(typed) : Exchange.Account.Host;
        var port = hasTyped ? int.Parse(_exchangePort, CultureInfo.InvariantCulture) : Exchange.Account.Port;
        var sameAsAccount = Exchange.HasAccount
            && ExchangeAccountIdentity.SameEndpoint(host, port, Exchange.Account.Host, Exchange.Account.Port);
        var attempted = Exchange.LastAttemptEndpoint is { } last
            && ExchangeAccountIdentity.SameEndpoint(host, port, last.Host, last.Port);
        var request = ExchangeDiagnosisRequest.ForStatus(
            Exchange.EnrollmentOutcomeKey,
            sameAsAccount ? Exchange.StatusKey : string.Empty,
            host,
            port,
            sameAsAccount || attempted);
        new ExchangeDiagnosisWindow(request) { Owner = ActiveWindow ?? (Window)MainWindow }.ShowDialog();
    }

    internal string ExchangeStatusText()
    {
        var status = LocalizationService.Get(Exchange.StatusKey);
        var text = Exchange.EnrollmentOutcomeKey is { } outcome && outcome != Exchange.StatusKey
            ? LocalizationService.Get(outcome) + Environment.NewLine + status
            : status;
        if (Exchange.Account is { SignedOut: true, Token: null })
        {
            text = ExchangeFailurePresentation.Text(ExchangeFailureRows.SignedOut);
        }

        if (Exchange.OwnKeyMissing)
        {
            text += Environment.NewLine + LocalizationService.Get("ExchangeE2eOwnKeyMissing");
        }

        return text;
    }

    internal string ExchangeFingerprintDetailsText() =>
        Exchange.PresentedFingerprint is { } presented
            ? LocalizationService.Format("ExchangeTrustPreviousCode", Exchange.PreviousFingerprint ?? "-")
                + Environment.NewLine
                + LocalizationService.Format("ExchangeTrustNewCode", presented)
            : string.Empty;

    internal string ExchangeFailureCodeText()
    {
        var failure = ExchangeFailureRows.ByMessageKey(Exchange.EnrollmentOutcomeKey)
            ?? ExchangeFailureRows.ByMessageKey(Exchange.StatusKey);
        return failure is null ? string.Empty : LocalizationService.Format("ExchangeDiagnosisCodeLine", failure.Code);
    }

    internal string ExchangeGuestStatusText() =>
        Exchange.GuestOutcomeKey is { } key ? LocalizationService.Get(key) : string.Empty;

    internal static string AccountDisplay(ExchangeAccount account)
    {
        var host = account.Host.Contains(':') ? "[" + account.Host.Trim('[', ']') + "]" : account.Host;
        return host + ":" + account.Port.ToString(CultureInfo.InvariantCulture) + " (" + account.Login + ")";
    }

    internal static string GuestLabel(ExchangeAccount entry)
    {
        var isAddress = IPAddress.TryParse(entry.Host.Trim('[', ']'), out _);
        var shown = isAddress ? entry.Login : entry.Login + " @ " + entry.Host;
        return LocalizationService.Format("ExchangeGuestLabel", shown);
    }
}
