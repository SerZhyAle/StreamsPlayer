using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0364: builds the Exchange page on the <c>Sza.UiKit 0.6.0</c> settings shell
/// (exchange server sign-in, import, camera scan, details, STANDARD settings, External control,
/// Google Drive, bounded guest accounts, <see cref="ExchangeMarkIcon"/>, and guide/portal links).
/// </summary>
internal static partial class KitSettingsExchangePage
{
    internal static SettingsPage Build(KitSettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return new SettingsPage
        {
            Subscribe = session.SubscribeExchangePage,
            Groups =
            [
                BuildServerGroup(session),
                BuildDetailsGroup(session),
                BuildRemoteGroup(session),
                BuildStandardSettingsGroup(session),
                BuildDriveGroup(session),
                BuildGuestsGroup(session)
            ]
        };
    }

    private static SettingGroup BuildServerGroup(KitSettingsSession session)
    {
        var group = KitSettingsSession.StaticGroup(
            "library.exchange",
            LocalizationService.Get("ExchangeTitle"),
            new CustomSetting("exchange.intro", string.Empty)
            {
                HelpAnchor = "e-exchange-guide",
                Create = () => CreateIntroBanner(session),
                Keywords =
                [
                    LocalizationService.Get("ExchangeHint"),
                    LocalizationService.Get("ExchangeLoginOnly"),
                    LocalizationService.Get("ExchangePortalLink"),
                    LocalizationService.Get("ExchangeAccountDeletionLink")
                ]
            },
            KitSettingsSession.ActionRow(
                "exchange.import",
                LocalizationService.Get("ExchangeImportString"),
                description: null,
                [
                    KitSettingsSession.Command(
                        "exchange.import.string",
                        LocalizationService.Get("ExchangeImportString"),
                        _ =>
                        {
                            session.OpenExchangeStringImport();
                            return Task.CompletedTask;
                        },
                        glyph: "action.import",
                        canRun: _ => !session.IsExchangeBusy,
                        helpAnchor: "e-exchange-import-string"),
                    KitSettingsSession.Command(
                        "exchange.import.file",
                        LocalizationService.Get("ExchangeImportFile"),
                        _ => session.ImportExchangeFileAsync(),
                        glyph: "action.import",
                        canRun: _ => !session.IsExchangeBusy,
                        helpAnchor: "e-exchange-import-file"),
                    KitSettingsSession.Command(
                        "exchange.import.qr-file",
                        LocalizationService.Get("ExchangeImportQrFile"),
                        _ => session.ImportExchangeQrFileAsync(),
                        glyph: "action.import",
                        canRun: _ => !session.IsExchangeBusy,
                        helpAnchor: "e-exchange-qr-file"),
                    KitSettingsSession.Command(
                        "exchange.import.qr-clipboard",
                        LocalizationService.Get("ExchangeImportQrClipboard"),
                        _ => session.ImportExchangeQrClipboardAsync(),
                        glyph: "action.import",
                        canRun: _ => !session.IsExchangeBusy,
                        helpAnchor: "e-exchange-qr-clipboard")
                ],
                helpAnchor: "e-exchange-import-string"),
            // STRWIN-0368: kit 0.6.0 rows do not read KitCommand.Visible, so a command that comes and goes has a row
            // of its own, and the row carries the condition.
            KitSettingsSession.ActionRow(
                "exchange.import.camera",
                LocalizationService.Get("ExchangeImportCamera"),
                description: null,
                [
                    KitSettingsSession.Command(
                        "exchange.import.camera.run",
                        LocalizationService.Get("ExchangeImportCamera"),
                        _ => session.ScanExchangeCameraAsync(),
                        glyph: "action.import",
                        canRun: _ => !session.IsExchangeBusy,
                        helpAnchor: "e-exchange-camera")
                ],
                helpAnchor: "e-exchange-camera",
                visibleWhen: () => session.HasExchangeCameras),
            KitSettingsSession.TextRow(
                "exchange.import-string.text",
                LocalizationService.Get("ExchangeImportString"),
                description: null,
                () => session.ExchangeStringText,
                value => session.ExchangeStringText = value,
                ltrValue: true,
                visibleWhen: () => session.ExchangeStringEntryVisible,
                enabledWhen: () => !session.IsExchangeBusy),
            KitSettingsSession.ActionRow(
                "exchange.import-string.read",
                LocalizationService.Get("ExchangeReadString"),
                description: null,
                [
                    KitSettingsSession.Command(
                        "exchange.import-string.read.run",
                        LocalizationService.Get("ExchangeReadString"),
                        _ =>
                        {
                            session.ReadExchangeString();
                            return Task.CompletedTask;
                        },
                        glyph: "action.import",
                        canRun: _ => !session.IsExchangeBusy)
                ],
                visibleWhen: () => session.ExchangeStringEntryVisible),
            KitSettingsSession.InfoRow(
                "exchange.preview",
                LocalizationService.Get("ExchangeDetails"),
                session.ExchangePreviewSummary,
                description: LocalizationService.Get("ExchangeStringReview"),
                tone: () => Tone.Info,
                visibleWhen: () => session.ImportedExchange is not null),
            KitSettingsSession.TextRow(
                "exchange.login",
                LocalizationService.Get("ExchangeLogin"),
                description: null,
                () => session.ExchangeLogin,
                value => session.ExchangeLogin = value,
                helpAnchor: "e-exchange-login",
                enabledWhen: () => !session.IsExchangeBusy),
            KitSettingsSession.ChoiceRow(
                "exchange.method",
                LocalizationService.Get("ExchangeSignInMethod"),
                description: null,
                BuildSecretMethodChoices,
                () => session.ExchangeUsePairingCode ? "code" : "password",
                value => session.ExchangeUsePairingCode = string.Equals(value, "code", StringComparison.Ordinal),
                helpAnchor: "e-exchange-method",
                keywords: [LocalizationService.Get("ExchangePairingCode")],
                enabledWhen: () => !session.IsExchangeBusy),
            new CustomSetting("exchange.secret", LocalizationService.Get("ExchangePassword"))
            {
                HelpAnchor = "e-exchange-password",
                EnabledWhen = () => !session.IsExchangeBusy,
                Create = () => CreateSecretBox(session)
            },
            session.AsyncBoolRow(
                "exchange.enabled",
                LocalizationService.Get("ExchangeEnabled"),
                description: null,
                () => session.Exchange.Account.Enabled,
                session.SetExchangeEnabledAsync,
                helpAnchor: "e-exchange-enabled",
                enabledWhen: () => !session.IsExchangeBusy && session.Exchange.Account.Token is not null,
                disabledReason: () => session.IsExchangeBusy
                    ? LocalizationService.Get("ExchangeBusy")
                    : LocalizationService.Get("ExchangeNeedsSignIn")),
            session.AsyncBoolRow(
                "exchange.auto-accept",
                LocalizationService.Get("ExchangeAutoAcceptCasts"),
                description: null,
                () => session.Exchange.Account.AutoAcceptCasts,
                session.SetExchangeAutoAcceptCastsAsync,
                helpAnchor: "e-exchange-auto-accept",
                enabledWhen: () => !session.IsExchangeBusy && session.Exchange.Account.Token is not null,
                disabledReason: () => session.IsExchangeBusy
                    ? LocalizationService.Get("ExchangeBusy")
                    : LocalizationService.Get("ExchangeNeedsSignIn")),
            KitSettingsSession.ActionRow(
                "exchange.trust",
                LocalizationService.Get("ExchangeTrust"),
                description: null,
                [
                    KitSettingsSession.Command(
                        "exchange.trust.run",
                        LocalizationService.Get("ExchangeTrust"),
                        _ => session.AcceptExchangeTrustAsync(),
                        glyph: "action.confirm",
                        canRun: _ => !session.IsExchangeBusy,
                        helpAnchor: "e-exchange-trust")
                ],
                helpAnchor: "e-exchange-trust",
                visibleWhen: () => session.CanTrustExchangeServer),
            KitSettingsSession.ActionRow(
                "exchange.cancel",
                LocalizationService.Get("Cancel"),
                description: null,
                [session.CancelExchangeCommand()],
                visibleWhen: () => session.IsExchangeConnecting),
            KitSettingsSession.ActionRow(
                "exchange.actions",
                LocalizationService.Get("ExchangeEnroll"),
                description: null,
                [
                    KitSettingsSession.Command(
                        "exchange.enroll",
                        LocalizationService.Get("ExchangeEnroll"),
                        _ => session.EnrollExchangeAsync(),
                        glyph: "action.connect-device",
                        rank: CommandRank.Primary,
                        canRun: _ => !session.IsExchangeBusy,
                        helpAnchor: "e-exchange-enroll"),
                    KitSettingsSession.Command(
                        "exchange.change-password",
                        LocalizationService.Get("ExchangeChangePassword"),
                        _ =>
                        {
                            session.ChangeExchangePassword();
                            return Task.CompletedTask;
                        },
                        glyph: "app.settings",
                        canRun: _ => !session.IsExchangeBusy && session.Exchange.Account.Token is not null,
                        helpAnchor: "e-exchange-change-password"),
                    KitSettingsSession.Command(
                        "exchange.diagnose",
                        LocalizationService.Get("ExchangeDiagnose"),
                        _ =>
                        {
                            session.ExchangeDiagnose_Click();
                            return Task.CompletedTask;
                        },
                        glyph: "app.settings",
                        helpAnchor: "e-exchange-diagnose"),

                    KitSettingsSession.Command(
                        "exchange.forget",
                        LocalizationService.Get("ExchangeForget"),
                        _ => session.ForgetExchangeAsync(),
                        glyph: "action.remove",
                        rank: CommandRank.Destructive,
                        canRun: _ => !session.IsExchangeBusy && session.Exchange.HasAccount,
                        helpAnchor: "e-exchange-forget")
                ],
                helpAnchor: "e-exchange-enroll"),
            new CustomSetting("exchange.status", string.Empty)
            {
                Create = () => CreateStatusBanner("exchange.status", session.ExchangeStatusText, session.RegisterExchangeViewUpdater)
            });

        group.HeaderCommands = [session.GuideCommand("exchange.guide", GuideSection.Exchange)];
        SetStartsGroup(group.Rows[^2], "exchange.forget");
        return group;
    }

    private static SettingGroup BuildDetailsGroup(KitSettingsSession session) =>
        new("library.exchange.details", LocalizationService.Get("ExchangeDetails"))
        {
            Collapsible = true,
            InitiallyOpen = false,
            Rows =
            [
                KitSettingsSession.TextRow(
                    "exchange.address",
                    LocalizationService.Get("ExchangeAddress"),
                    description: null,
                    () => session.ExchangeAddress,
                    value => session.ExchangeAddress = value,
                    ltrValue: true,
                    helpAnchor: "e-exchange-address",
                    keywords: [LocalizationService.Get("ExchangeDetails")],
                    enabledWhen: () => !session.IsExchangeBusy),
                KitSettingsSession.TextRow(
                    "exchange.port",
                    LocalizationService.Get("ExchangePort"),
                    description: null,
                    () => session.ExchangePort,
                    value => session.ExchangePort = value,
                    ltrValue: true,
                    helpAnchor: "e-exchange-port",
                    enabledWhen: () => !session.IsExchangeBusy),
                KitSettingsSession.InfoRow(
                    "exchange.imported-pin",
                    LocalizationService.Get("ExchangeDetails"),
                    () => session.ImportedExchange?.Fingerprint ?? string.Empty,
                    isData: true,
                    ltrValue: true,
                    monospace: true,
                    helpAnchor: "e-exchange-details",
                    visibleWhen: () => !string.IsNullOrEmpty(session.ImportedExchange?.Fingerprint)),
                KitSettingsSession.InfoRow(
                    "exchange.fingerprint",
                    LocalizationService.Get("ExchangeTrust"),
                    session.ExchangeFingerprintDetailsText,
                    isData: true,
                    ltrValue: true,
                    monospace: true,
                    tone: () => Tone.Warning,
                    helpAnchor: "e-exchange-details",
                    visibleWhen: () => session.Exchange.PresentedFingerprint is not null),
                KitSettingsSession.InfoRow(
                    "exchange.failure-code",
                    LocalizationService.Get("ExchangeDiagnosisDetails"),
                    session.ExchangeFailureCodeText,
                    isData: true,
                    tone: () => Tone.Warning,
                    helpAnchor: "e-exchange-details",
                    visibleWhen: () => !string.IsNullOrEmpty(session.ExchangeFailureCodeText()))
            ]
        };

    private static ChoiceItem[] BuildSecretMethodChoices() =>
    [
        new("password", LocalizationService.Get("ExchangePassword")),
        new("code", LocalizationService.Get("ExchangePairingCode"))
    ];

    private static void SetStartsGroup(SettingBase row, string commandId)
    {
        if (row is not ActionSetting action)
        {
            return;
        }

        foreach (var command in action.Commands)
        {
            if (string.Equals(command.Id, commandId, StringComparison.Ordinal))
            {
                command.StartsGroup = true;
            }
        }
    }
}
