using System.IO;
using System.Windows;
using Microsoft.Win32;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0363: builds the Files page on the <c>Sza.UiKit 0.6.0</c> settings shell
/// (read-only capture and log-archive folder paths with browse, reset-to-default,
/// and open-in-Explorer commands).
/// </summary>
internal static class KitSettingsFilesPage
{
    internal static SettingsPage Build(KitSettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return new SettingsPage
        {
            Groups =
            [
                BuildFolderGroup(
                    session,
                    CaptureKind.VideoFrame,
                    "files.frames",
                    "files.frames.path",
                    LocalizationService.Get("FrameFolderLabel"),
                    LocalizationService.Get("FrameFolderHint"),
                    "e-frames-folder"),
                BuildFolderGroup(
                    session,
                    CaptureKind.StreamVideo,
                    "files.video",
                    "files.video.path",
                    LocalizationService.Get("VideoRecordingFolderLabel"),
                    LocalizationService.Get("VideoRecordingFolderHint"),
                    "e-video-folder"),
                BuildFolderGroup(
                    session,
                    CaptureKind.StreamAudio,
                    "files.audio",
                    "files.audio.path",
                    LocalizationService.Get("AudioRecordingFolderLabel"),
                    LocalizationService.Get("AudioRecordingFolderHint"),
                    "e-audio-folder"),
                BuildFolderGroup(
                    session,
                    CaptureKind.Screenshot,
                    "files.screenshots",
                    "files.screenshots.path",
                    LocalizationService.Get("ScreenshotFolderLabel"),
                    LocalizationService.Get("ScreenshotFolderHint"),
                    "e-screenshot-folder")
            ]
        };
    }

    private static SettingGroup BuildFolderGroup(
        KitSettingsSession session,
        CaptureKind kind,
        string groupId,
        string rowId,
        string label,
        string hint,
        string helpAnchor)
    {
        var browseLabel = LocalizationService.Get("FrameFolderBrowse");
        var resetLabel = LocalizationService.Get("FrameFolderReset");
        var openLabel = LocalizationService.Get("FrameFolderOpen");
        var openTip = LocalizationService.Get("LogArchiveOpenFolder");

        var group = KitSettingsSession.Group(
            groupId,
            label,
            KitSettingsSession.InfoRow(
                rowId,
                label,
                () => ResolvedFolder(session.State, kind),
                description: hint,
                isData: true,
                ltrValue: true,
                helpAnchor: helpAnchor,
                keywords: [browseLabel, resetLabel, openLabel]));

        group.Commands =
        [
            KitSettingsSession.Command(
                groupId + ".browse",
                browseLabel,
                _ => BrowseFolderAsync(session, kind, label),
                glyph: "action.choose-folder",
                canRun: _ => !session.IsActionRunning,
                helpAnchor: helpAnchor),
            KitSettingsSession.Command(
                groupId + ".reset",
                resetLabel,
                _ => ResetFolderAsync(session, kind),
                glyph: "action.reset",
                canRun: _ => !session.IsActionRunning,
                helpAnchor: helpAnchor),
            KitSettingsSession.Command(
                groupId + ".open",
                openLabel,
                _ =>
                {
                    OpenFolder(session, kind);
                    return Task.CompletedTask;
                },
                glyph: "nav.open-external",
                canRun: _ => !session.IsActionRunning,
                hint: openTip,
                helpAnchor: helpAnchor)
        ];

        return group;
    }

    private static string ResolvedFolder(CatalogState state, CaptureKind kind)
    {
        var configured = kind switch
        {
            CaptureKind.StreamVideo => state.VideoRecordingFolder,
            CaptureKind.StreamAudio => state.AudioRecordingFolder,
            CaptureKind.Screenshot => state.ScreenshotFolder,
            _ => state.FrameFolder
        };
        return string.IsNullOrWhiteSpace(configured) ? CaptureFolders.Default(kind) : configured;
    }

    private static async Task BrowseFolderAsync(KitSettingsSession session, CaptureKind kind, string title)
    {
        try
        {
            var owner = session.ActiveWindow ?? (Window)session.MainWindow;
            var current = ResolvedFolder(session.State, kind);
            var dialog = new OpenFolderDialog
            {
                Title = title,
                InitialDirectory = Directory.Exists(current) ? current : Path.GetDirectoryName(current) ?? current,
                Multiselect = false
            };
            if (dialog.ShowDialog(owner) != true)
            {
                return;
            }

            await session.MainWindow.ApplyCaptureFolderFromSettingsAsync(kind, dialog.FolderName);
            await session.RefreshActivePageAsync();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report("KitSettingsFilesPage.Browse", exception);
        }
    }

    private static async Task ResetFolderAsync(KitSettingsSession session, CaptureKind kind)
    {
        try
        {
            await session.MainWindow.ApplyCaptureFolderFromSettingsAsync(kind, null);
            await session.RefreshActivePageAsync();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report("KitSettingsFilesPage.Reset", exception);
        }
    }

    private static void OpenFolder(KitSettingsSession session, CaptureKind kind)
    {
        var folder = ResolvedFolder(session.State, kind);
        if (!TryEnsureDirectory(folder) || !LogReportMailer.OpenFolder(folder))
        {
            KitDialogHelper.ShowQuestion(
                session.ActiveWindow ?? (Window)session.MainWindow,
                "files.open-folder-failed",
                LocalizationService.Get("SettingsWindowTitle"),
                LocalizationService.Format("LogArchiveOpenFolderFailed", folder),
                Tone.Warning,
                [new DialogAnswer("ok", KitApp.Host?.Strings.Ok ?? "OK", AnswerRole.Cancel) { IsDefault = true }]);
        }
    }

    private static bool TryEnsureDirectory(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }

        if (Directory.Exists(folder))
        {
            return true;
        }

        try
        {
            Directory.CreateDirectory(folder);
            return true;
        }
        catch (Exception exception) when (CaptureFolders.IsFolderRefusal(exception))
        {
            return false;
        }
    }
}
