using System.Globalization;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0362: builds the Library page on the <c>Sza.UiKit 0.6.0</c> settings shell
/// (content filters, hidden channels, stream preferences, catalog operations with guide link,
/// playlist portability, and XMLTV TV schedule address/status/download/remove).
/// </summary>
internal static class KitSettingsLibraryPage
{
    internal static SettingsPage Build(KitSettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return new SettingsPage
        {
            Groups =
            [
                BuildFiltersGroup(session),
                BuildCatalogGroup(session),
                BuildPlaylistsGroup(session),
                BuildBackupGroup(session),
                BuildTvScheduleGroup(session)
            ]
        };
    }

    private static SettingGroup BuildFiltersGroup(KitSettingsSession session) =>
        KitSettingsSession.Group(
            "library.filters",
            LocalizationService.Get("SettingsContentFilters"),
            session.AsyncBoolRow(
                "library.hide-adult",
                LocalizationService.Get("HideAdultContent"),
                LocalizationService.Get("HideAdultContentHint"),
                () => session.State.HideAdultContent,
                value => session.MainWindow.ApplyHideAdultContentFromSettingsAsync(value),
                helpAnchor: "e-hide-adult"),
            session.AsyncBoolRow(
                "library.update-previews",
                LocalizationService.Get("UpdateStreamPreviews"),
                LocalizationService.Get("UpdateStreamPreviewsHint"),
                () => session.State.UpdateStreamPreviews,
                value => session.MainWindow.ApplyUpdatePreviewsFromSettingsAsync(value),
                helpAnchor: "e-update-previews"),
            ToolsActionRow(
                session,
                "library.hidden",
                "library.hidden.open",
                "ManageHiddenOpen",
                "ManageHiddenTip",
                "ManageHiddenTip",
                ToolsAction.ManageHidden,
                glyph: "source.hidden",
                helpAnchor: "e-hidden"),
            ToolsActionRow(
                session,
                "library.stream-preferences",
                "library.stream-preferences.open",
                "StreamPreferencesOpen",
                "StreamPreferencesTip",
                "StreamPreferencesTip",
                ToolsAction.StreamPreferences,
                glyph: "action.filter",
                helpAnchor: "e-stream-preferences"));

    private static SettingGroup BuildCatalogGroup(KitSettingsSession session) =>
        KitSettingsSession.Group(
            "library.catalog",
            LocalizationService.Get("StreamCatalogSettings"),
            [session.GuideCommand("library.catalog.guide", GuideSection.FirstRun)],
            ToolsActionRow(
                session,
                "library.import-catalog",
                "library.import-catalog.run",
                "ImportCatalogFromFile",
                "StreamCatalogSettingsHint",
                "ImportCatalogFromFileTip",
                ToolsAction.ImportCatalogFromFile,
                glyph: "action.import",
                helpAnchor: "e-import-catalog",
                keywords: [LocalizationService.Get("ImportCatalogFromFileTip")]),
            ToolsActionRow(
                session,
                "library.catalog-snapshot",
                "library.catalog-snapshot.run",
                "CatalogSnapshotSettings",
                "CatalogSnapshotSettingsHint",
                "CatalogSnapshotSettingsTip",
                ToolsAction.ApplyCatalogSnapshot,
                glyph: "action.import",
                helpAnchor: "e-builtin-list",
                keywords: [LocalizationService.Get("CatalogSnapshotSettingsTip")],
                visibleWhen: () => BundledCatalogSnapshot.Exists),
            ToolsActionRow(
                session,
                "library.delete-downloaded",
                "library.delete-downloaded.run",
                "DeleteDownloaded",
                "DeleteDownloadedHint",
                "DeleteDownloadedTip",
                ToolsAction.DeleteDownloaded,
                glyph: "action.delete",
                rank: CommandRank.Destructive,
                helpAnchor: "e-delete-downloaded",
                keywords: [LocalizationService.Get("DeleteDownloadedTip")]),
            ToolsActionRow(
                session,
                "library.delete-imported",
                "library.delete-imported.run",
                "DeleteImportedCatalog",
                "DeleteImportedCatalogTip",
                "DeleteImportedCatalogTip",
                ToolsAction.DeleteImportedCatalog,
                glyph: "action.delete",
                rank: CommandRank.Destructive,
                helpAnchor: "e-delete-imported"),
            ToolsActionRow(
                session,
                "library.clear-broadcast-database",
                "library.clear-broadcast-database.run",
                "ClearBroadcastDatabase",
                "ClearBroadcastDatabaseHint",
                "ClearBroadcastDatabaseTip",
                ToolsAction.ClearBroadcastDatabase,
                glyph: "action.delete",
                rank: CommandRank.Destructive,
                helpAnchor: "e-clear-broadcast-database",
                keywords: [LocalizationService.Get("ClearBroadcastDatabaseTip")]));

    private static SettingGroup BuildPlaylistsGroup(KitSettingsSession session)
    {
        var group = KitSettingsSession.Group(
            "library.playlists",
            LocalizationService.Get("PlaylistPortability"),
            KitSettingsSession.ActionRow(
                "library.import-list",
                LocalizationService.Get("ImportListPlain"),
                LocalizationService.Get("ImportListTip"),
                [
                    session.ToolsActionCommand(
                        "library.import-file.run",
                        LocalizationService.Get("ImportFromFile"),
                        ToolsAction.ImportFromFile,
                        glyph: "action.import",
                        hint: LocalizationService.Get("ImportListTip"),
                        helpAnchor: "e-import-file"),
                    session.ToolsActionCommand(
                        "library.import-url.run",
                        LocalizationService.Get("ImportFromUrl"),
                        ToolsAction.ImportFromUrl,
                        glyph: "action.import",
                        hint: LocalizationService.Get("ImportListTip"),
                        helpAnchor: "e-import-url")
                ],
                helpAnchor: "e-import-file",
                keywords: [LocalizationService.Get("ImportFromFile"), LocalizationService.Get("ImportFromUrl")]),
            KitSettingsSession.ActionRow(
                "library.export-list",
                LocalizationService.Get("ExportListPlain"),
                LocalizationService.Get("ExportListTip"),
                [
                    session.ToolsActionCommand(
                        "library.export-all.run",
                        LocalizationService.Get("ExportAll"),
                        ToolsAction.ExportAll,
                        glyph: "action.export",
                        hint: LocalizationService.Get("ExportListTip"),
                        helpAnchor: "e-export-all"),
                    session.ToolsActionCommand(
                        "library.export-pinned.run",
                        LocalizationService.Get("ExportPinned"),
                        ToolsAction.ExportPinned,
                        glyph: "action.export",
                        hint: LocalizationService.Get("ExportListTip"),
                        helpAnchor: "e-export-pinned")
                ],
                helpAnchor: "e-export-all",
                keywords: [LocalizationService.Get("ExportAll"), LocalizationService.Get("ExportPinned")]));
        group.Description = LocalizationService.Get("PlaylistPortabilityHint");
        return group;
    }

    private static SettingGroup BuildBackupGroup(KitSettingsSession session)
    {
        var group = KitSettingsSession.Group(
            "library.backup",
            LocalizationService.Get("LibraryBackupTitle"),
            ToolsActionRow(
                session,
                "library.backup-export",
                "library.backup-export.run",
                "LibraryBackupExport",
                "LibraryBackupExportTip",
                "LibraryBackupExportTip",
                ToolsAction.ExportLibraryBackup,
                glyph: "action.export",
                helpAnchor: "e-export-backup",
                keywords: [LocalizationService.Get("LibraryBackupTitle"), LocalizationService.Get("LibraryBackupExportTip")]),
            ToolsActionRow(
                session,
                "library.backup-restore",
                "library.backup-restore.run",
                "LibraryBackupRestore",
                "LibraryBackupRestoreTip",
                "LibraryBackupRestoreTip",
                ToolsAction.RestoreLibraryBackup,
                glyph: "action.import",
                helpAnchor: "e-restore-backup",
                keywords: [LocalizationService.Get("LibraryBackupTitle"), LocalizationService.Get("LibraryBackupRestoreTip")]),
            KitSettingsSession.InfoRow(
                "library.backup-waiting",
                LocalizationService.Get("LibraryBackupWaitingTitle"),
                () => LocalizationService.Format("LibraryBackupWaitingStatus", session.MainWindow.WaitingCatalogReferenceCount),
                tone: () => Tone.Info,
                visibleWhen: () => session.MainWindow.WaitingCatalogReferenceCount > 0),
            ToolsActionRow(
                session,
                "library.backup-clear-waiting",
                "library.backup-clear-waiting.run",
                "LibraryBackupClearWaiting",
                "LibraryBackupClearWaitingTip",
                "LibraryBackupClearWaitingTip",
                ToolsAction.ClearWaitingCatalogReferences,
                glyph: "action.delete",
                rank: CommandRank.Destructive,
                helpAnchor: "e-waiting-references",
                visibleWhen: () => session.MainWindow.WaitingCatalogReferenceCount > 0));
        group.Description = LocalizationService.Get("LibraryBackupHint");
        return group;
    }

    private static SettingGroup BuildTvScheduleGroup(KitSettingsSession session)
    {
        var group = KitSettingsSession.Group(
            "library.tv",
            LocalizationService.Get("TvScheduleTitle"),
            KitSettingsSession.TextRow(
                "library.tv-address",
                LocalizationService.Get("TvScheduleAddressName"),
                description: LocalizationService.Get("TvScheduleAddressesHint"),
                () => session.TvScheduleAddress,
                value => session.TvScheduleAddress = value,
                ltrValue: true,
                helpAnchor: "e-tv-address",
                keywords: [LocalizationService.Get("TvScheduleHint")],
                lines: TvScheduleLimits.MaximumSources),
            KitSettingsSession.InfoRow(
                "library.tv-status",
                LocalizationService.Get("TvScheduleTitle"),
                () => FormatTvScheduleStatus(session.TvSchedule()),
                tone: () => TvScheduleTone(session.TvSchedule())),
            ToolsActionRow(
                session,
                "library.tv-download",
                "library.tv-download.run",
                "TvScheduleDownload",
                "TvScheduleDownloadTip",
                "TvScheduleDownloadTip",
                ToolsAction.DownloadTvSchedule,
                glyph: "action.download",
                helpAnchor: "e-tv-download"),
            ToolsActionRow(
                session,
                "library.tv-remove",
                "library.tv-remove.run",
                "TvScheduleRemove",
                "TvScheduleRemoveTip",
                "TvScheduleRemoveTip",
                ToolsAction.RemoveTvSchedule,
                glyph: "action.delete",
                rank: CommandRank.Destructive,
                canRun: _ => HasRemovableTvSchedule(session.TvSchedule()),
                helpAnchor: "e-tv-remove"));
        group.Description = LocalizationService.Get("TvScheduleHint");
        return group;
    }

    private static ActionSetting ToolsActionRow(
        KitSettingsSession session,
        string rowId,
        string commandId,
        string captionKey,
        string descriptionKey,
        string hintKey,
        ToolsAction action,
        string glyph,
        CommandRank rank = CommandRank.Normal,
        Func<CommandContext, bool>? canRun = null,
        string? helpAnchor = null,
        string[]? keywords = null,
        Func<bool>? visibleWhen = null)
    {
        var caption = LocalizationService.Get(captionKey);
        return KitSettingsSession.ActionRow(
            rowId,
            caption,
            LocalizationService.Get(descriptionKey),
            [
                session.ToolsActionCommand(
                    commandId,
                    caption,
                    action,
                    glyph: glyph,
                    rank: rank,
                    canRun: canRun,
                    hint: LocalizationService.Get(hintKey),
                    helpAnchor: helpAnchor)
            ],
            helpAnchor: helpAnchor,
            keywords: keywords,
            visibleWhen: visibleWhen);
    }

    private static string FormatTvScheduleStatus(TvScheduleIndex schedule)
    {
        if (!schedule.HasSchedule)
        {
            return LocalizationService.Get("TvScheduleStatusNone");
        }

        if (schedule.CoverageEnd is not { } end || end <= DateTimeOffset.Now)
        {
            return LocalizationService.Get("TvScheduleStatusEnded");
        }

        return LocalizationService.Format(
            "TvScheduleStatusLoaded",
            schedule.MatchedCount,
            schedule.EligibleCount,
            end.ToLocalTime().ToString("g", CultureInfo.CurrentUICulture));
    }

    private static Tone TvScheduleTone(TvScheduleIndex schedule)
    {
        if (!schedule.HasSchedule)
        {
            return Tone.Neutral;
        }

        return schedule.CoverageEnd is not { } end || end <= DateTimeOffset.Now
            ? Tone.Warning
            : Tone.Ok;
    }

    private static bool HasRemovableTvSchedule(TvScheduleIndex schedule) =>
        schedule.HasSchedule || schedule.Bindings.Count > 0;
}
