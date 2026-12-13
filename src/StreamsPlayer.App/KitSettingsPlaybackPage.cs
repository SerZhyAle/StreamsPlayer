using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0363: builds the Playback page on the <c>Sza.UiKit 0.6.0</c> settings shell
/// (keep-awake, system media controls, startup resume, playback guide link, video backend
/// selection with missing-components confirmation, and cancellable FFmpeg components install/remove).
/// </summary>
internal static class KitSettingsPlaybackPage
{
    internal static SettingsPage Build(KitSettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return new SettingsPage
        {
            Groups =
            [
                BuildPlaybackGroup(session),
                BuildVideoBackendGroup(session)
            ]
        };
    }

    private static SettingGroup BuildPlaybackGroup(KitSettingsSession session) =>
        KitSettingsSession.Group(
            "playback.general",
            LocalizationService.Get("SettingsPlayback"),
            [session.GuideCommand("playback.general.guide", GuideSection.Play)],
            session.AsyncBoolRow(
                "playback.keep-awake",
                LocalizationService.Get("KeepAwakeDuringPlayback"),
                LocalizationService.Get("KeepAwakeHint"),
                () => session.State.KeepAwakeDuringPlayback,
                value => session.MainWindow.ApplyKeepAwakeFromSettingsAsync(value),
                helpAnchor: "e-keep-awake",
                enabledWhen: () => !session.IsVideoComponentsInstalling),
            session.AsyncBoolRow(
                "playback.media-controls",
                LocalizationService.Get("SystemMediaControls"),
                LocalizationService.Get("SmtcHint"),
                () => session.State.SystemMediaControls,
                value => session.MainWindow.ApplySystemMediaControlsFromSettingsAsync(value),
                helpAnchor: "e-media-controls",
                enabledWhen: () => !session.IsVideoComponentsInstalling),
            session.AsyncBoolRow(
                "playback.resume",
                LocalizationService.Get("ResumePlaybackOnStartup"),
                LocalizationService.Get("ResumePlaybackHint"),
                () => session.State.ResumePlaybackOnStartup,
                value => session.MainWindow.ApplyResumePlaybackFromSettingsAsync(value),
                helpAnchor: "e-resume",
                enabledWhen: () => !session.IsVideoComponentsInstalling));

    private static SettingGroup BuildVideoBackendGroup(KitSettingsSession session)
    {
        var installCaption = LocalizationService.Get("VideoComponentsInstall");
        var removeCaption = LocalizationService.Get("VideoComponentsRemove");
        var cancelCaption = LocalizationService.Get("VideoComponentsCancel");

        return KitSettingsSession.Group(
            "playback.video",
            LocalizationService.Get("VideoBackendLabel"),
            session.AsyncChoiceRow(
                "playback.video-engine",
                LocalizationService.Get("VideoBackendLabel"),
                LocalizationService.Get("VideoBackendHint"),
                BuildVideoBackendChoices,
                () => session.State.VideoBackend.ToString(),
                value => ApplyVideoBackendAsync(session, value),
                helpAnchor: "e-video-engine",
                enabledWhen: () => !session.IsVideoComponentsInstalling),
            KitSettingsSession.InfoRow(
                "playback.video-components.status",
                LocalizationService.Get("VideoComponentsTitle"),
                session.VideoComponentsStatusText,
                tone: session.VideoComponentsStatusTone),
            KitSettingsSession.ActionRow(
                "playback.video-components.install",
                installCaption,
                description: null,
                [
                    session.ToolsActionCommand(
                        "playback.video-components.install.run",
                        installCaption,
                        ToolsAction.InstallVideoComponents,
                        glyph: "action.download",
                        canRun: _ => !session.IsVideoComponentsInstalling && !KitSettingsSession.IsVideoComponentsInstalled(),
                        helpAnchor: "e-components-download",
                        lockWindow: false)
                ],
                helpAnchor: "e-components-download"),
            KitSettingsSession.ActionRow(
                "playback.video-components.remove",
                removeCaption,
                description: null,
                [
                    session.ToolsActionCommand(
                        "playback.video-components.remove.run",
                        removeCaption,
                        ToolsAction.RemoveVideoComponents,
                        glyph: "action.delete",
                        rank: CommandRank.Destructive,
                        canRun: _ => !session.IsVideoComponentsInstalling && KitSettingsSession.IsVideoComponentsInstalled(),
                        helpAnchor: "e-components-delete")
                ],
                helpAnchor: "e-components-delete"),
            KitSettingsSession.ActionRow(
                "playback.video-components.cancel",
                cancelCaption,
                description: null,
                [session.CancelVideoComponentsCommand()],
                visibleWhen: () => session.IsVideoComponentsInstalling));
    }

    private static ChoiceItem[] BuildVideoBackendChoices() =>
    [
        new(nameof(MediaBackend.LibVlc), LocalizationService.Get("VideoBackendLibVlc")),
        new(nameof(MediaBackend.Flyleaf), LocalizationService.Get("VideoBackendFlyleaf"))
    ];

    private static async Task ApplyVideoBackendAsync(KitSettingsSession session, string value)
    {
        if (!Enum.TryParse<MediaBackend>(value, out var backend) || !Enum.IsDefined(backend))
        {
            return;
        }

        if (backend == MediaBackend.Flyleaf && !KitSettingsSession.IsVideoComponentsInstalled())
        {
            var outcome = KitDialogHelper.ShowQuestion(
                session.ActiveWindow ?? (Window)session.MainWindow,
                "playback.video-components-required",
                LocalizationService.Get("VideoComponentsRequiredTitle"),
                LocalizationService.Get("VideoComponentsRequiredBody"),
                Tone.Warning,
                [
                    new DialogAnswer("cancel", KitApp.Host?.Strings.Cancel ?? "Cancel", AnswerRole.Cancel) { IsDefault = true },
                    new DialogAnswer("ok", KitApp.Host?.Strings.Ok ?? "OK", AnswerRole.Affirmative)
                ]);
            if (!outcome.IsAffirmative)
            {
                return;
            }
        }

        await session.MainWindow.ApplyVideoBackendFromSettingsAsync(backend);
    }
}
