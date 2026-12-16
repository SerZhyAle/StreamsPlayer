using System.IO;
using System.Windows;
using Microsoft.Win32;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> 0.1 (wire 1.0):
/// portable local user-library backup export, previewed Merge/Replace restore, waiting-reference clearing,
/// and post-bank-arrival TV schedule binding settlement.
/// </summary>
public partial class MainWindow
{
    internal int WaitingCatalogReferenceCount =>
        LibraryBackupRestorer.CountWaitingReferences(_state, _tvSchedule.Bindings.Values.ToList());

    private async Task ExportLibraryBackupAsync(Window owner)
    {
        if (_busy)
        {
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorBusy"), Tone.Warning);
            return;
        }

        // Rule 11: a store that cannot be read stops the export.
        if (_catalogStateUnreadable || _store.IsUnreadable || _tvScheduleStore.IsBindingsUnreadable)
        {
            _log.Event("LIBRARY BACKUP EXPORT REFUSE", "verdict=StoreUnreadable");
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorStoreUnreadable"), Tone.Warning);
            return;
        }

        var (bindings, bindingsUnreadable) = await _tvScheduleStore.TryReadBindingsStrictAsync();
        if (bindingsUnreadable)
        {
            _log.Event("LIBRARY BACKUP EXPORT REFUSE", "verdict=StoreUnreadable");
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorStoreUnreadable"), Tone.Warning);
            return;
        }

        var optionsDialog = new QuestionDialog(
            "library-backup-export-options",
            LocalizationService.Get("LibraryBackupExport"),
            LocalizationService.Get("LibraryBackupExportPrompt"))
        {
            HelpSurface = "settings",
            HelpAnchor = "e-export-backup",
            Severity = Tone.Info,
            Option = new DialogOption(LocalizationService.Get("LibraryBackupIncludePreferences"))
            {
                InitialChecked = true
            },
            Answers =
            [
                new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel),
                new DialogAnswer("continue", LocalizationService.Get("Save"), AnswerRole.Affirmative) { IsDefault = true }
            ]
        };
        var optionsOutcome = KitDialogHelper.ShowDialog(owner, optionsDialog);
        if (!optionsOutcome.IsAffirmative)
        {
            return;
        }

        var includePreferences = optionsOutcome.OptionChecked;
        var saveDialog = new SaveFileDialog
        {
            Filter = LocalizationService.Get("LibraryBackupFileFilter"),
            DefaultExt = LibraryBackupFormat.SuggestedExtension,
            FileName = "streamsplayer" + LibraryBackupFormat.SuggestedExtension,
            AddExtension = true
        };
        if (saveDialog.ShowDialog(owner) != true)
        {
            return;
        }

        var stateSnapshot = _stateCommitter?.Current ?? _state;
        var producerVersion = BuildVersion.Of(typeof(MainWindow).Assembly);
        var plan = await Task.Run(() =>
        {
            var publishedCopyUrls = ReadBundledSnapshotUrlsOffline();
            return LibraryBackupWriter.PrepareExport(
                stateSnapshot,
                bindings,
                includePreferences,
                producerVersion,
                DateTimeOffset.UtcNow,
                publishedCopyUrls);
        });

        if (!plan.Succeeded || plan.Bytes is null || plan.Document is null)
        {
            _log.Event("LIBRARY BACKUP EXPORT REFUSE", "verdict=TooLarge", $"bound={plan.ExceededBound ?? "unknown"}");
            ShowLibraryBackupMessage(
                owner,
                LocalizationService.Format("LibraryBackupExportBoundExceeded", plan.ExceededBound ?? "file"),
                Tone.Warning);
            return;
        }

        // Rule 13: warn before writing the first byte when any private address or header is present; Cancel is default.
        if (plan.PrivateAddressCount > 0)
        {
            var privacyDialog = new QuestionDialog(
                "library-backup-export-privacy",
                LocalizationService.Get("LibraryBackupExport"),
                LocalizationService.Format("LibraryBackupPrivateWarning", plan.PrivateAddressCount))
            {
                HelpSurface = "settings",
                HelpAnchor = "e-export-backup",
                Severity = Tone.Warning,
                Answers =
                [
                    new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel) { IsDefault = true },
                    new DialogAnswer("write", LocalizationService.Get("LibraryBackupWriteAnyway"), AnswerRole.Affirmative)
                ]
            };
            if (!KitDialogHelper.ShowDialog(owner, privacyDialog).IsAffirmative)
            {
                _log.Event("LIBRARY BACKUP EXPORT CANCEL", $"private={plan.PrivateAddressCount}");
                return;
            }
        }

        try
        {
            await LibraryBackupWriter.WriteAtomicAsync(saveDialog.FileName, plan.Bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Rule 16: never log user paths, addresses, titles, or names.
            _log.Event("LIBRARY BACKUP EXPORT FAIL", "verdict=WriteFailed", $"error={exception.GetType().Name}");
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupExportFailed"), Tone.Warning);
            return;
        }

        var doc = plan.Document;
        _log.Event(
            "LIBRARY BACKUP EXPORT",
            $"channels={doc.Channels.Count}",
            $"collections={doc.Collections.Count}",
            $"pins={doc.Pins.Count}",
            $"hidden={doc.Hidden.Count}",
            $"pairings={doc.SchedulePairings.Count}",
            $"preferences={doc.PreferenceCount}",
            $"private={plan.PrivateAddressCount}",
            $"excluded_local={plan.ExcludedLocalPathCount}",
            $"excluded_scheme={plan.ExcludedUnsupportedSchemeCount}");

        SetStatus("LibraryBackupExportDone", doc.Channels.Count, doc.Collections.Count, doc.Pins.Count);
        if (plan.ExcludedLocalPathCount > 0 || plan.ExcludedUnsupportedSchemeCount > 0)
        {
            ShowLibraryBackupMessage(
                owner,
                LocalizationService.Format(
                    "LibraryBackupExportExcludedNote",
                    plan.ExcludedLocalPathCount,
                    plan.ExcludedUnsupportedSchemeCount),
                Tone.Info);
        }
    }

    private async Task RestoreLibraryBackupAsync(Window owner)
    {
        if (_busy)
        {
            _log.Event("LIBRARY BACKUP RESTORE REFUSE", "verdict=Busy");
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorBusy"), Tone.Warning);
            return;
        }

        if (_catalogStateUnreadable || _store.IsUnreadable || _tvScheduleStore.IsBindingsUnreadable)
        {
            _log.Event("LIBRARY BACKUP RESTORE REFUSE", "verdict=StoreUnreadable");
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorStoreUnreadable"), Tone.Warning);
            return;
        }

        var (bindingsAtOpen, bindingsUnreadable) = await _tvScheduleStore.TryReadBindingsStrictAsync();
        if (bindingsUnreadable)
        {
            _log.Event("LIBRARY BACKUP RESTORE REFUSE", "verdict=StoreUnreadable");
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorStoreUnreadable"), Tone.Warning);
            return;
        }

        var openDialog = new OpenFileDialog
        {
            Filter = LocalizationService.Get("LibraryBackupFileFilter"),
            CheckFileExists = true
        };
        if (openDialog.ShowDialog(owner) != true)
        {
            return;
        }

        LibraryBackupReadResult readResult;
        try
        {
            var path = openDialog.FileName;
            readResult = await Task.Run(() => LibraryBackupReader.ReadFile(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Event("LIBRARY BACKUP RESTORE REFUSE", "verdict=Damaged", $"error={exception.GetType().Name}");
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorDamaged"), Tone.Warning);
            return;
        }

        if (!readResult.Accepted || readResult.Document is null)
        {
            _log.Event("LIBRARY BACKUP RESTORE REFUSE", $"verdict={readResult.Verdict}");
            ShowLibraryBackupMessage(owner, DescribeLibraryBackupVerdict(readResult.Verdict), Tone.Warning);
            return;
        }

        var stateAtPreview = _stateCommitter?.Current ?? _state;
        var preview = await Task.Run(() =>
            LibraryBackupRestorer.BuildPreview(readResult, stateAtPreview, bindingsAtOpen, ReadBundledSnapshotUrlsOffline()));

        var mode = ShowRestorePreviewDialog(owner, preview);
        if (mode is null)
        {
            return;
        }

        if (mode == LibraryBackupRestoreMode.Replace &&
            !ConfirmReplaceRestore(owner, preview.CurrentLibrary, libraryChanged: false))
        {
            return;
        }

        // Rule 21: compute against the live state at commit time; if Replace sees a changed library, confirm again.
        var (liveBindings, liveBindingsUnreadable) = await _tvScheduleStore.TryReadBindingsStrictAsync();
        if (liveBindingsUnreadable)
        {
            _log.Event("LIBRARY BACKUP RESTORE REFUSE", "verdict=StoreUnreadable");
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorStoreUnreadable"), Tone.Warning);
            return;
        }

        var liveState = _stateCommitter?.Current ?? _state;
        if (mode == LibraryBackupRestoreMode.Replace &&
            (!ReferenceEquals(liveState, stateAtPreview) || !liveBindings.SequenceEqual(bindingsAtOpen)))
        {
            var refreshedSummary = await Task.Run(() =>
                LibraryBackupRestorer.SummarizeCurrentLibrary(liveState, liveBindings, ReadBundledSnapshotUrlsOffline()));
            if (!ConfirmReplaceRestore(owner, refreshedSummary, libraryChanged: true))
            {
                return;
            }
        }

        var stateBeforeCommit = liveState;
        var fileDocument = readResult.Document;
        var chosenMode = mode.Value;
        var bindingsSnapshot = liveBindings;
        var store = _store;
        var scheduleStore = _tvScheduleStore;
        LibraryBackupRestoreResult? restoreResult = null;

        SetBusy(true);
        try
        {
            var commit = await CommitStateAsync(
                current =>
                {
                    restoreResult = LibraryBackupRestorer.Apply(
                        current,
                        bindingsSnapshot,
                        fileDocument,
                        chosenMode,
                        DateTimeOffset.UtcNow);
                    return restoreResult.State;
                },
                (restoredState, cancellationToken) => store.CommitLibraryRestoreAsync(
                    restoredState,
                    restoreResult?.Bindings ?? bindingsSnapshot,
                    scheduleStore,
                    cancellationToken));

            if (!commit.Saved || restoreResult is null)
            {
                _log.Event("LIBRARY BACKUP RESTORE FAIL", "verdict=WriteFailed",
                    $"error={commit.Failure?.GetType().Name ?? "none"}");
                ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorWriteFailed"), Tone.Warning);
                return;
            }

            foreach (var removedId in restoreResult.RemovedChannelIds)
            {
                ForgetRow(removedId);
            }

            ApplyTvSchedule(_tvSchedule.Document, restoreResult.Bindings);
            await ApplyLivePreferencesAfterStateChangeAsync(stateBeforeCommit, _state, applyWindowModeWithoutPersisting: true);
            PopulateCollectionFilter();
            PopulateFacets();
            ApplyFilter();

            var numbers = restoreResult.Numbers with { Skipped = readResult.SkippedEntries };
            _log.Event(
                "LIBRARY BACKUP RESTORE",
                $"mode={chosenMode}",
                $"added={numbers.Added}",
                $"present={numbers.Present}",
                $"taken_over={numbers.TakenOver}",
                $"kept={numbers.Kept}",
                $"skipped={numbers.Skipped}",
                $"waiting={numbers.Waiting}");

            SetStatus("LibraryBackupRestoreDone", numbers.Added, numbers.Kept, numbers.Skipped, numbers.Waiting);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ClearWaitingCatalogReferencesAsync(Window owner)
    {
        if (_busy || _catalogStateUnreadable || _store.IsUnreadable || _tvScheduleStore.IsBindingsUnreadable)
        {
            return;
        }

        var (bindings, bindingsUnreadable) = await _tvScheduleStore.TryReadBindingsStrictAsync();
        if (bindingsUnreadable)
        {
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorStoreUnreadable"), Tone.Warning);
            return;
        }

        var waiting = LibraryBackupRestorer.CountWaitingReferences(_state, bindings);
        if (waiting == 0)
        {
            return;
        }

        var confirm = new QuestionDialog(
            "library-backup-clear-waiting",
            LocalizationService.Get("LibraryBackupClearWaiting"),
            LocalizationService.Format("LibraryBackupClearWaitingConfirm", waiting))
        {
            HelpSurface = "settings",
            HelpAnchor = "e-waiting-references",
            Severity = Tone.Warning,
            Answers =
            [
                new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel) { IsDefault = true },
                new DialogAnswer("clear", LocalizationService.Get("LibraryBackupClearWaiting"), AnswerRole.Destructive)
            ]
        };
        if (KitDialogHelper.ShowDialog(owner, confirm).AnswerId != "clear")
        {
            return;
        }

        var store = _store;
        var scheduleStore = _tvScheduleStore;
        IReadOnlyList<TvScheduleBinding> nextBindings = bindings;
        var commit = await CommitStateAsync(
            current =>
            {
                var dropped = LibraryBackupRestorer.DropWaitingReferences(current, bindings);
                nextBindings = dropped.Bindings;
                return dropped.State;
            },
            (state, cancellationToken) => store.CommitLibraryRestoreAsync(state, nextBindings, scheduleStore, cancellationToken));

        if (!commit.Saved)
        {
            ShowLibraryBackupMessage(owner, LocalizationService.Get("LibraryBackupErrorWriteFailed"), Tone.Warning);
            return;
        }

        ApplyTvSchedule(_tvSchedule.Document, nextBindings);
        _log.Event("LIBRARY BACKUP CLEAR WAITING", $"cleared={waiting}");
        SetStatus("LibraryBackupClearWaitingDone");
    }

    /// <summary>
    /// Rule 23: after a catalog download, snapshot apply, or local bank import lands, align any waiting TV schedule
    /// binding URLs whose scheme differed (<c>http</c> vs <c>https</c>) with the newly arrived bank rows.
    /// </summary>
    private async Task SettleTvScheduleBindingsAfterBankAsync()
    {
        if (_tvScheduleStore.IsBindingsUnreadable)
        {
            return;
        }

        var currentBindings = _tvSchedule.Bindings.Values.ToList();
        if (currentBindings.Count == 0)
        {
            return;
        }

        var settled = LibraryBackupRestorer.SettlePendingReferences(_state, currentBindings);
        if (settled.Bindings.SequenceEqual(currentBindings))
        {
            return;
        }

        if (await _tvScheduleStore.SaveBindingsAsync(settled.Bindings))
        {
            ApplyTvSchedule(_tvSchedule.Document, settled.Bindings);
            _log.Event("LIBRARY BACKUP SETTLE BINDINGS", $"waiting={settled.WaitingCount}");
        }
    }

    private static LibraryBackupRestoreMode? ShowRestorePreviewDialog(Window owner, LibraryBackupPreview preview)
    {
        var doc = preview.Document;
        var fileLines = new List<ReportLine>
        {
            new(LocalizationService.Get("LibraryBackupCountChannels"), doc.Channels.Count.ToString()),
            new(LocalizationService.Get("LibraryBackupCountCollections"), doc.Collections.Count.ToString()),
            new(LocalizationService.Get("LibraryBackupCountPins"), doc.Pins.Count.ToString()),
            new(LocalizationService.Get("LibraryBackupCountHidden"), doc.Hidden.Count.ToString()),
            new(LocalizationService.Get("LibraryBackupCountPairings"), doc.SchedulePairings.Count.ToString()),
            new(
                LocalizationService.Get("LibraryBackupCountPreferences"),
                doc.Preferences is null
                    ? LocalizationService.Get("LibraryBackupPreferencesOmitted")
                    : doc.PreferenceCount.ToString())
        };

        if (preview.WaitingReferences > 0)
        {
            fileLines.Add(new ReportLine(
                LocalizationService.Get("LibraryBackupCountWaiting"),
                preview.WaitingReferences.ToString())
            {
                Tone = Tone.Info
            });
        }

        if (preview.SkippedEntries > 0)
        {
            fileLines.Add(new ReportLine(
                LocalizationService.Get("LibraryBackupCountSkipped"),
                preview.SkippedEntries.ToString())
            {
                Tone = Tone.Warning
            });
        }

        if (doc.IsNewerMinorVersion)
        {
            fileLines.Add(new ReportLine(string.Empty, LocalizationService.Get("LibraryBackupNewerMinorNotice"))
            {
                Tone = Tone.Warning
            });
        }

        if (preview.PrivateEntries > 0)
        {
            fileLines.Add(new ReportLine(
                string.Empty,
                LocalizationService.Format("LibraryBackupPrivateInFileNotice", preview.PrivateEntries))
            {
                Tone = Tone.Info
            });
        }

        var current = preview.CurrentLibrary;
        var currentLines = new ReportLine[]
        {
            new(LocalizationService.Get("LibraryBackupCountChannels"), current.Channels.ToString()),
            new(LocalizationService.Get("LibraryBackupCountCollections"), current.Collections.ToString()),
            new(LocalizationService.Get("LibraryBackupCountPins"), current.Pins.ToString()),
            new(LocalizationService.Get("LibraryBackupCountHidden"), current.Hidden.ToString()),
            new(LocalizationService.Get("LibraryBackupCountPairings"), current.SchedulePairings.ToString())
        };

        var dialog = new ReportDialog(
            "library-backup-restore-preview",
            LocalizationService.Get("LibraryBackupRestore"),
            LocalizationService.Get("LibraryBackupPreviewSummary"))
        {
            HelpSurface = "settings",
            HelpAnchor = "e-restore-backup",
            Width = DialogWidth.Medium,
            Sections =
            [
                new ReportSection(LocalizationService.Get("LibraryBackupPreviewFileSection"), [.. fileLines]),
                new ReportSection(LocalizationService.Get("LibraryBackupPreviewCurrentSection"), currentLines)
            ],
            Answers =
            [
                new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel),
                new DialogAnswer("replace", LocalizationService.Get("LibraryBackupRestoreReplace"), AnswerRole.Destructive),
                new DialogAnswer("merge", LocalizationService.Get("LibraryBackupRestoreMerge"), AnswerRole.Affirmative)
                {
                    IsDefault = true
                }
            ]
        };

        var outcome = KitDialogHelper.ShowDialog(owner, dialog);
        return outcome.AnswerId switch
        {
            "merge" => LibraryBackupRestoreMode.Merge,
            "replace" => LibraryBackupRestoreMode.Replace,
            _ => null
        };
    }

    private static bool ConfirmReplaceRestore(Window owner, LibraryBackupLibrarySummary current, bool libraryChanged)
    {
        var dialog = new QuestionDialog(
            "library-backup-replace-confirm",
            LocalizationService.Get("LibraryBackupRestoreReplace"),
            LocalizationService.Format(
                "LibraryBackupReplaceConfirm",
                current.Channels,
                current.Collections,
                current.Pins,
                current.Hidden,
                current.SchedulePairings))
        {
            HelpSurface = "settings",
            HelpAnchor = "e-restore-backup",
            Severity = Tone.Warning,
            Detail = libraryChanged ? LocalizationService.Get("LibraryBackupReplaceChangedNotice") : null,
            Answers =
            [
                new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel) { IsDefault = true },
                new DialogAnswer("replace", LocalizationService.Get("LibraryBackupRestoreReplace"), AnswerRole.Destructive)
            ]
        };

        return KitDialogHelper.ShowDialog(owner, dialog).AnswerId == "replace";
    }

    private static string DescribeLibraryBackupVerdict(LibraryBackupVerdict verdict) => verdict switch
    {
        LibraryBackupVerdict.NotALibraryBackup => LocalizationService.Get("LibraryBackupErrorNotABackup"),
        LibraryBackupVerdict.UnsupportedVersion => LocalizationService.Get("LibraryBackupErrorUnsupportedVersion"),
        LibraryBackupVerdict.TooLarge => LocalizationService.Get("LibraryBackupErrorTooLarge"),
        LibraryBackupVerdict.Busy => LocalizationService.Get("LibraryBackupErrorBusy"),
        LibraryBackupVerdict.StoreUnreadable => LocalizationService.Get("LibraryBackupErrorStoreUnreadable"),
        LibraryBackupVerdict.WriteFailed => LocalizationService.Get("LibraryBackupErrorWriteFailed"),
        _ => LocalizationService.Get("LibraryBackupErrorDamaged")
    };

    private static void ShowLibraryBackupMessage(Window owner, string message, Tone severity)
    {
        KitDialogHelper.ShowQuestion(
            owner,
            "library-backup-notice",
            LocalizationService.Get("LibraryBackupTitle"),
            message,
            severity,
            [new DialogAnswer("ok", KitApp.Host?.Strings.Ok ?? "OK", AnswerRole.Cancel) { IsDefault = true }]);
    }

    private static IReadOnlyCollection<string>? ReadBundledSnapshotUrlsOffline()
    {
        if (!BundledCatalogSnapshot.Exists)
        {
            return null;
        }

        try
        {
            return BundledCatalogSnapshot.Read().Bank.Entries.Select(entry => entry.Url).ToArray();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            return null;
        }
    }
}
