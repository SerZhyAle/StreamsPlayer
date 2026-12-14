using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using Sza.UiKit.Model;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

// SP-0016: the actions the Tools window delegates to the owning window, which is the one that holds the
// catalog state (SP-0030 added DeleteDownloaded, SP-0040 SendLogsToAuthor). SP-0109 moved them out of the
// Settings window, whose Cancel could not undo any of them, and renamed the set after the window that runs
// it now. The owning window is passed in so every file picker, prompt, preview, and message box is owned by
// whichever window triggered the action.
public enum ToolsAction
{
    ImportFromFile,
    ImportFromUrl,
    ExportAll,
    ExportPinned,
    ManageHidden,
    StreamPreferences,
    ApplyCatalogSnapshot,
    DeleteDownloaded,
    ImportCatalogFromFile,
    DeleteImportedCatalog,
    ClearBroadcastDatabase,
    SendLogsToAuthor,
    InstallVideoComponents,
    RemoveVideoComponents,
    DownloadTvSchedule,
    RemoveTvSchedule,
    ExportLibraryBackup,
    RestoreLibraryBackup,
    ClearWaitingCatalogReferences
}

// SP-0016: M3U import/export portability. Import is additive and atomic - it only ever inserts Imported rows
// and never overwrites or prunes existing rows (so CatalogMerger, which stamps Catalog and prunes, is not
// reused). Export is limited to user-owned (Manual/Imported/LocalCatalog) rows, optionally the pinned subset.
public partial class MainWindow
{
    internal async Task RunToolsActionAsync(ToolsAction action, Window owner)
    {
        if (_toolsActionActive || _busy)
        {
            return;
        }

        _toolsActionActive = true;
        try
        {
            switch (action)
            {
                case ToolsAction.ImportFromFile:
                    await ImportFromFileAsync(owner);
                    break;
                case ToolsAction.ImportFromUrl:
                    await ImportFromUrlAsync(owner);
                    break;
                case ToolsAction.ExportAll:
                    await ExportAsync(pinnedOnly: false, owner);
                    break;
                case ToolsAction.ExportPinned:
                    await ExportAsync(pinnedOnly: true, owner);
                    break;
                case ToolsAction.ManageHidden:
                    await ShowHiddenChannelsAsync(owner);
                    break;
                case ToolsAction.StreamPreferences:
                    await EditStreamPreferencesAsync(owner);
                    break;
                case ToolsAction.ApplyCatalogSnapshot:
                    await ApplyBundledSnapshotAsync(owner);
                    break;
                case ToolsAction.DeleteDownloaded:
                    await DeleteDownloadedChannelsAsync(owner);
                    break;
                case ToolsAction.ImportCatalogFromFile:
                    await ImportCatalogFromFileAsync(owner);
                    break;
                case ToolsAction.DeleteImportedCatalog:
                    await DeleteImportedCatalogAsync(owner);
                    break;
                case ToolsAction.ClearBroadcastDatabase:
                    await ClearBroadcastDatabaseAsync(owner);
                    break;
                case ToolsAction.SendLogsToAuthor:
                    await SendLogsToAuthorAsync(owner);
                    break;
                case ToolsAction.InstallVideoComponents:
                    await InstallVideoComponentsAsync(owner);
                    break;
                case ToolsAction.RemoveVideoComponents:
                    await RemoveVideoComponentsAsync(owner);
                    break;
                case ToolsAction.DownloadTvSchedule:
                    await DownloadTvScheduleAsync(owner);
                    break;
                case ToolsAction.RemoveTvSchedule:
                    await RemoveTvScheduleAsync(owner);
                    break;
                case ToolsAction.ExportLibraryBackup:
                    await ExportLibraryBackupAsync(owner);
                    break;
                case ToolsAction.RestoreLibraryBackup:
                    await RestoreLibraryBackupAsync(owner);
                    break;
                case ToolsAction.ClearWaitingCatalogReferences:
                    await ClearWaitingCatalogReferencesAsync(owner);
                    break;
            }
        }
        finally
        {
            _toolsActionActive = false;
        }
    }

    private async Task ImportFromFileAsync(Window owner)
    {
        var dialog = new OpenFileDialog
        {
            Filter = LocalizationService.Get("ImportSourceFileFilter"),
            CheckFileExists = true
        };
        if (dialog.ShowDialog(owner) != true)
        {
            return;
        }

        if (Path.GetExtension(dialog.FileName).Equals(".fmsbcast", StringComparison.OrdinalIgnoreCase))
        {
            await ImportFastMediaSorterBroadcastFileAsync(dialog.FileName, owner);
            return;
        }

        // 196 section 6.2: the import dialog learns the extension and dispatches by content - the M3U
        // path below stays untouched.
        if (Path.GetExtension(dialog.FileName).Equals(".spres", StringComparison.OrdinalIgnoreCase))
        {
            await ImportBroadcastResourceFileAsync(dialog.FileName, owner);
            return;
        }

        string text;
        try
        {
            // SP-0177: the picker offers "All files", so the read carries the URL path's ceiling and runs off
            // the UI thread; an oversized file reads as one that could not be imported.
            var path = dialog.FileName;
            text = await Task.Run(() => M3uPlaylistFile.ReadAsync(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException
            or InvalidDataException)
        {
            _log.Event("IMPORT FAIL", "source=file", $"reason={exception.GetType().Name}");
            var key = exception is DecoderFallbackException ? "ImportInvalidEncoding" : "ImportFileReadFailed";
            MessageBox.Show(owner, LocalizationService.Get(key), LocalizationService.Get("ImportListPlain"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await ShowPreviewAndApplyAsync(Path.GetFileName(dialog.FileName), text, owner, dialog.FileName);
    }

    private async Task ImportFromUrlAsync(Window owner)
    {
        if (_busy)
        {
            return;
        }

        var prompt = new ImportUrlWindow { Owner = owner };
        if (prompt.ShowDialog() != true)
        {
            return;
        }

        if (!NetworkInterface.GetIsNetworkAvailable())
        {
            _log.Event("REFUSE", "op=import_url", "reason=offline");
            MessageBox.Show(owner, LocalizationService.Get("OfflineCatalog"), LocalizationService.Get("ImportListPlain"));
            return;
        }

        // SP-0161 / SP-0188: the transfer runs on this window's bar, where its Cancel button lives - a modal Settings
        // window would sit over that button for the whole download (the TV-schedule download made the
        // same move in SP-0128). The Settings window closes itself through CloseForRunningAction, so every
        // dialog below is owned by this window, never by the one the action closed.
        KitSettingsSession.ForWindow(owner)?.CloseForRunningAction();
        await RunImportUrlDownloadAsync(prompt.PlaylistUrl);
    }

    private async Task RunImportUrlDownloadAsync(string playlistUrl)
    {
        // SP-0212 (L19): the failure dialog is raised after the finally below clears the busy state, so
        // the catch records which failure to show instead of showing it while the window is still busy.
        // The initializer is that restructure's price: the failure path returns before the preview reads it.
        string text = string.Empty;
        string? importFailureKey = null;
        _cancellableOperation = new CancellationTokenSource();
        SetStatus("ImportDownloading");
        SetBusy(true, cancellable: true);
        try
        {
            var service = new M3uImportService(_httpClient);
            text = await service.FetchAsync(playlistUrl, _cancellableOperation.Token);
        }
        // SP-0161: abandoning is not failing, so this precedes the general catch. A live link served
        // with a generic type is exactly what the cancel exists for (SP-0129 R2).
        catch (OperationCanceledException) when (_cancellableOperation?.IsCancellationRequested == true)
        {
            _log.Event("CANCEL", "op=import_url");
            SetStatus("ImportUrlCancelled");
            return;
        }
        // SP-0129: TimeoutException (no head, or a silent body) and InvalidDataException (media rather
        // than a playlist, or over the ceiling) are the service's bounded failures. SP-0161 adds
        // IOException - HttpIOException is what a body cut short or reset raises - so the import speaks
        // for itself instead of landing in the handler guard. Both read as "could not import".
        catch (Exception exception) when (exception is HttpRequestException or IOException or TaskCanceledException
            or DecoderFallbackException or InvalidOperationException or TimeoutException or InvalidDataException)
        {
            _log.Event("IMPORT FAIL", "source=url", $"reason={exception.GetType().Name}");
            importFailureKey = exception is DecoderFallbackException ? "ImportInvalidEncoding" : "ImportUrlFailed";
            SetStatus("ImportFailedStatus");
        }
        finally
        {
            SetBusy(false);
            _cancellableOperation?.Dispose();
            _cancellableOperation = null;
        }

        // SP-0212 (L19): raised only now, with the busy state cleared - a modal over a busy window reads
        // as work that cannot be interrupted. SP-0184 A11-2 keeps it waiting for the expand as well.
        if (importFailureKey is { } failureKey)
        {
            await WhenCatalogShownAsync(() =>
            {
                MessageBox.Show(this, LocalizationService.Get(failureKey), LocalizationService.Get("ImportListPlain"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return Task.CompletedTask;
            });
            return;
        }

        // SP-0184 A11-2: the preview and the "nothing to import" notice are raised after the download's await too.
        await WhenCatalogShownAsync(() => ShowPreviewAndApplyAsync(CatalogUrlIdentity.Redact(playlistUrl), text, this));
    }

    private async Task ShowPreviewAndApplyAsync(string sourceLabel, string text, Window owner, string? fileName = null)
    {
        var existing = new HashSet<string>(_state.Channels.Select(channel => channel.Url), StringComparer.Ordinal);
        var preview = await Task.Run(() => M3uPlaylistParser.Analyze(text, existing, fileName));

        if (preview.Status != M3uImportStatus.Ok)
        {
            var key = preview.Status switch
            {
                M3uImportStatus.HlsManifest => "ImportHlsManifest",
                M3uImportStatus.JsonCarrierUnread => "ImportJsonCarrierUnread",
                _ => "ImportEmpty"
            };
            _log.Event("IMPORT SKIP", $"status={preview.Status}");
            MessageBox.Show(owner, LocalizationService.Get(key), LocalizationService.Get("ImportListPlain"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var window = new ImportPreviewWindow(sourceLabel, preview) { Owner = owner };
        if (window.ShowDialog() != true)
        {
            return;
        }

        await ApplyImportAsync(preview, window.CreateGroupCollections);
    }

    private async Task ApplyImportAsync(M3uImportPreview preview, bool createGroupCollections)
    {
        var now = DateTimeOffset.UtcNow;
        var nextOrder = _state.Channels.Count == 0 ? 0 : _state.Channels.Max(channel => channel.SortIndex) + 1;
        var additions = preview.NewEntries.Select((entry, offset) => new StreamChannel
        {
            Id = Guid.NewGuid(),
            Url = entry.Url,
            Title = entry.Title,
            MediaKind = entry.MediaKind,
            SourceOrigin = SourceOrigin.Imported,
            SortIndex = nextOrder + offset,
            AddedAt = now,
            Category = entry.Category,
            TvgId = entry.TvgId,
            HttpHeaders = entry.HttpHeaders
        }).ToList();

        // SP-0184 A11-3: an unsaved import is not reported as one - the failed-save status stays on the line.
        if (!await TryPersistAsync(state => state with
        {
            Channels = [.. state.Channels, .. additions],
            Collections = createGroupCollections
                ? ChannelCollections.AddPlaylistGroups(state.Collections, additions)
                : state.Collections
        }))
        {
            return;
        }

        _log.Event("IMPORT APPLY", $"count={additions.Count}");
        if (createGroupCollections)
        {
            PopulateCollectionFilter();
        }
        PopulateFacets();
        ApplyFilter();
        SetStatus("ImportResult", additions.Count);
    }

    private async Task ImportCatalogFromFileAsync(Window owner)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Filter = LocalizationService.Get("ImportCatalogFileFilter"),
            CheckFileExists = true
        };
        if (dialog.ShowDialog(owner) != true)
        {
            return;
        }

        SetBusy(true);
        SetStatus("CatalogApplying");
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);

        try
        {
            // SP-0184 S11-2: a catalog archive is tens of megabytes of file read and CSV parse - off the UI thread.
            var path = dialog.FileName;
            var bank = await Task.Run(() => ReadCatalogBankFile(path));

            if (bank.Entries.Count == 0)
            {
                _log.Event("CATALOG IMPORT REFUSE", "reason=no_channels");
                // SP-0212 (L18): the status line keeps the work's name only while the work runs - a
                // refusal the user has just read a dialog about is not "Applying the catalog".
                SetStatus("ImportFailedStatus");
                MessageBox.Show(owner, LocalizationService.Get("ImportCatalogNoChannels"),
                    LocalizationService.Get("ImportCatalogTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var bankCarriedAtlas = bank.FaviconAtlas is { Length: > 0 };
            var entries = bankCarriedAtlas
                ? bank.Entries
                : [.. bank.Entries.Select(entry => entry with { FaviconIndex = null })];

            _log.Event("CATALOG ATLAS", "op=catalog_file_import",
                $"bank_atlas={(bankCarriedAtlas ? "present" : "absent")}",
                $"installed={(bankCarriedAtlas ? "replaced" : "kept")}");

            var store = _store;
            MergeResult? merge = null;
            var commit = await CommitStateAsync(
                state =>
                {
                    merge = CatalogMerger.Merge(
                        state.Channels,
                        entries,
                        DateTimeOffset.UtcNow,
                        new CatalogMergeOptions(
                            RemoveMissing: false,
                            FaviconSource: FaviconSource.Imported,
                            TargetOrigin: SourceOrigin.LocalCatalog,
                            ReplacesAtlas: bankCarriedAtlas),
                        channelsWithUserData: UserAuthoredChannels.Identify(state));
                    var nextState = FaviconAtlasReferences.ReleaseUnreferenced(
                        state with { Channels = merge.Channels.ToList() }, AtlasSlot.Imported);
                    return LibraryBackupRestorer.SettlePendingCatalogState(nextState);
                },
                (state, cancellationToken) => store.SaveAsync(
                    state,
                    bank.FaviconAtlas,
                    bankCarriedAtlas,
                    AtlasSlot.Imported,
                    cancellationToken));
            if (merge is null || !commit.Saved)
            {
                // SP-0212 (L17): a refused or failed save is its own verdict. This used to throw the
                // failure as an IOException, which the catch below answered with "Windows could not
                // read the selected file" - a read message for a save that never happened.
                _log.Event("CATALOG IMPORT FAIL", "reason=save_refused",
                    $"failure={commit.Failure?.GetType().Name ?? "none"}");
                SetStatus("ImportFailedStatus");
                MessageBox.Show(owner, LocalizationService.Get("ImportCatalogSaveFailed"),
                    LocalizationService.Get("ImportCatalogTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _log.Event("CATALOG IMPORT APPLY",
                $"added={merge.Added}",
                $"updated={merge.Updated}",
                $"removed={merge.Removed}",
                $"retired={merge.Retired}");

            await PruneCollectionsAsync();
            await SettleTvScheduleBindingsAfterBankAsync();
            PopulateFacets();
            ApplyFilter();
            SetStatus("ImportCatalogResult", merge.Added, merge.Updated, merge.Removed);
            if (IsGridMode && _previewCoordinator is not null)
            {
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
                await QueueVisibleSafelyAsync(force: true);
            }
        }
        catch (InvalidDataException exception)
        {
            _log.Event("CATALOG IMPORT FAIL", "reason=invalid_data", $"kind={exception.GetType().Name}",
                $"inner={exception.InnerException?.GetType().Name}");
            // SP-0184 S11-1: chosen by what was thrown, never by the wording of the message.
            var key = exception switch
            {
                { InnerException: StreamBankLimitException } => "ImportCatalogExceededLimit",
                { InnerException: DecoderFallbackException or FormatException } => "ImportCatalogInvalidCsv",
                _ => "ImportCatalogInvalidArchive"
            };
            SetStatus("ImportFailedStatus");
            MessageBox.Show(owner, LocalizationService.Get(key), LocalizationService.Get("ImportCatalogTitle"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Event("CATALOG IMPORT FAIL", "reason=io", $"message={exception.Message}");
            SetStatus("ImportFailedStatus");
            MessageBox.Show(owner, LocalizationService.Get("ImportFileReadFailed"), LocalizationService.Get("ImportCatalogTitle"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Reads one catalog archive from disk; throws an <see cref="InvalidDataException"/> carrying <see cref="StreamBankLimitException"/> past the archive ceiling.</summary>
    private static StreamBank ReadCatalogBankFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > StreamCatalogService.MaximumArchiveBytes)
        {
            throw StreamBankLimitException.Wrap(
                $"The catalog archive exceeds the maximum limit of {StreamCatalogService.MaximumArchiveBytes} bytes.");
        }

        return StreamBankReader.Read(stream);
    }

    private async Task ExportAsync(bool pinnedOnly, Window owner)
    {
        var rows = _state.Channels
            .Where(channel => channel.SourceOrigin is SourceOrigin.Manual or SourceOrigin.Imported or SourceOrigin.LocalCatalog)
            .Where(channel => !pinnedOnly || channel.Pinned)
            .OrderBy(channel => channel.SortIndex)
            .ToList();

        if (rows.Count == 0)
        {
            MessageBox.Show(owner, LocalizationService.Get(pinnedOnly ? "ExportNoPinned" : "ExportNoUserRows"),
                LocalizationService.Get("ExportListPlain"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // SP-0201 requirement 5: an exchange endpoint address carries the right to listen; the file the
        // user saves can be given to anyone, so it is told before it is written. SP-0212 (L28): the keys
        // and their order come from the one owner - the export's credential wording stays the file's
        // own, the capability confirmation is the key every hand-out asks.
        foreach (var key in ChannelHandOutWarnings.ExportKeysForRows(rows))
        {
            if (MessageBox.Show(owner, LocalizationService.Get(key),
                    LocalizationService.Get("ExportListPlain"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }
        }

        var includeHttpHeaders = false;
        if (rows.Any(channel => StreamHttpHeaders.ForChannel(channel) is not null))
        {
            var options = new QuestionDialog("playlist-export-options", LocalizationService.Get("ExportListPlain"),
                LocalizationService.Get("PlaylistExportHeaderWarning"))
            {
                HelpSurface = "settings",
                HelpAnchor = pinnedOnly ? "e-export-pinned" : "e-export-all",
                Severity = Tone.Warning,
                Option = new DialogOption(LocalizationService.Get("PlaylistIncludeHeaders")),
                Answers =
                [
                    new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel),
                    new DialogAnswer("continue", LocalizationService.Get("Save"), AnswerRole.Affirmative) { IsDefault = true }
                ]
            };
            var outcome = KitDialogHelper.ShowDialog(owner, options);
            if (!outcome.IsAffirmative)
            {
                return;
            }

            includeHttpHeaders = outcome.OptionChecked;
        }

        var dialog = new SaveFileDialog
        {
            Filter = LocalizationService.Get("ImportFileFilter"),
            FileName = "streamsplayer.m3u",
            DefaultExt = ".m3u",
            AddExtension = true
        };
        if (dialog.ShowDialog(owner) != true)
        {
            return;
        }

        try
        {
            // SP-0177: written beside the target and moved into place, so a failure keeps the previous export.
            await M3uPlaylistFile.WriteAsync(dialog.FileName, rows, includeHttpHeaders: includeHttpHeaders);
            _log.Event("EXPORT", $"count={rows.Count}", $"pinnedOnly={pinnedOnly}");
            SetStatus("ExportResult", rows.Count);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Event("EXPORT FAIL", exception.GetType().Name);
            MessageBox.Show(owner, LocalizationService.Get("ExportFailed"), LocalizationService.Get("ExportListPlain"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
