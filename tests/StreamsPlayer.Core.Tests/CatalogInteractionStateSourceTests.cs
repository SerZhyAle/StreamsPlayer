using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0386 (S07-4, S08-7, S10-1, S13-1, S13-3, S13-4, S14-3, S14-5, S14-6, S20-5):
/// static regression guards over App and Core sources for catalog interaction state fixes.
/// </summary>
public sealed class CatalogInteractionStateSourceTests
{
    private static AppSourceFile AppSource(string fileName) => Assert.Single(AppSourceFile.LoadAll(fileName));

    private static string Body(AppSourceFile file, string declarationPattern)
    {
        var match = Regex.Match(file.Masked, declarationPattern);
        Assert.True(match.Success, $"{file.Name}: no declaration matches {declarationPattern}");

        var open = file.Masked.IndexOf('{', match.Index);
        var arrow = file.Masked.IndexOf("=>", match.Index, StringComparison.Ordinal);
        if (arrow >= 0 && (open < 0 || arrow < open))
        {
            return file.Masked[arrow..file.ExpressionEnd(arrow)];
        }

        var depth = 0;
        for (var position = open; position < file.Masked.Length; position++)
        {
            depth += file.Masked[position] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return file.Masked[open..(position + 1)];
            }
        }

        throw new InvalidOperationException($"{file.Name}: unbalanced braces after {declarationPattern}");
    }

    [Fact]
    public void S07_4_StreamPreferencesWindowMergesHiddenAdultSelectionOnSave()
    {
        var file = AppSource("StreamPreferencesWindow.xaml.cs");
        var buildBody = Body(file, @"private\s+FrameworkElement\s+BuildKitBody\s*\(");
        var saveClick = Body(file, @"private\s+void\s+Save_Click\s*\(");

        Assert.Contains("StreamPreferences.MergeVisibleSelection(", buildBody, StringComparison.Ordinal);
        Assert.Contains("_initialTopics", buildBody, StringComparison.Ordinal);
        Assert.Contains("_hideAdultContent", buildBody, StringComparison.Ordinal);

        Assert.Contains("StreamPreferences.MergeVisibleSelection(", saveClick, StringComparison.Ordinal);
    }

    [Fact]
    public void S08_7_HiddenChannelsWindowKeysByChannelIdAndRemovesOnlyWhenPersistSucceeds()
    {
        var hideFile = AppSource("MainWindow.Hide.cs");
        var unhideBody = Body(hideFile, @"private\s+async\s+Task<bool>\s+UnhideAsync\s*\(");
        Assert.Contains("return false;", unhideBody, StringComparison.Ordinal);
        Assert.Contains("return true;", unhideBody, StringComparison.Ordinal);

        var shareFile = AppSource("MainWindow.ChannelShare.cs");
        Assert.Contains("!await UnhideAsync(existing.Url)", shareFile.Masked, StringComparison.Ordinal);

        var windowFile = AppSource("HiddenChannelsWindow.xaml.cs");
        Assert.Contains("Func<string, Task<bool>>", windowFile.Masked, StringComparison.Ordinal);
        Assert.Contains("row => row.Key", windowFile.Masked, StringComparison.Ordinal);
        Assert.DoesNotContain("row => row.Url", windowFile.Masked, StringComparison.Ordinal);

        var kitBody = Body(windowFile, @"private\s+FrameworkElement\s+BuildKitBody\s*\(");
        Assert.Contains("!await _unhide(view.Url)", kitBody, StringComparison.Ordinal);
        Assert.Contains("RemoveByIdentity(view.Url)", kitBody, StringComparison.Ordinal);
        Assert.Contains("StateSaveFailed", windowFile.Text, StringComparison.Ordinal);

        var removeHelper = Body(windowFile, @"private\s+void\s+RemoveByIdentity\s*\(");
        Assert.Contains("CatalogUrlIdentity.SameIdentity(", removeHelper, StringComparison.Ordinal);
    }

    [Fact]
    public void S10_1_OperationsButtonRebuildsMenuOnContextMenuOpening()
    {
        var xaml = AppSource("MainWindow.xaml");
        Assert.Contains("ContextMenuOpening=\"OperationsButton_ContextMenuOpening\"", xaml.Text, StringComparison.Ordinal);

        var operations = AppSource("MainWindow.Operations.cs");
        var opening = Body(operations, @"private\s+void\s+OperationsButton_ContextMenuOpening\s*\(");
        Assert.Contains("BuildOperationsMenu(", opening, StringComparison.Ordinal);
    }

    [Fact]
    public void S13_1_MainWindowLoadedReservesTransportWidthAfterApplyingLanguage()
    {
        var main = AppSource("MainWindow.xaml.cs");
        var loaded = Body(main, @"private\s+async\s+void\s+MainWindow_Loaded\s*\(");
        var applyAt = loaded.IndexOf("LocalizationService.Apply(language);", StringComparison.Ordinal);
        var reserveAt = loaded.IndexOf("ReserveMainButtonWidths();", Math.Max(0, applyAt), StringComparison.Ordinal);

        Assert.True(applyAt >= 0 && reserveAt > applyAt,
            "MainWindow_Loaded must call ReserveMainButtonWidths() after LocalizationService.Apply(language).");
    }

    [Fact]
    public void S13_3_And_S20_5_StreamPreferencesGuardedOnUnreadableAndSaveFailure()
    {
        var prefsUi = AppSource("MainWindow.Preferences.cs");
        var editBody = Body(prefsUi, @"private\s+async\s+Task\s+EditStreamPreferencesAsync\s*\(");
        Assert.Contains("_preferencesStore.IsUnreadable", editBody, StringComparison.Ordinal);
        Assert.Contains("_preferencesStore.LoadAsync()", editBody, StringComparison.Ordinal);
        Assert.Contains("MainLoadFailed", prefsUi.Text, StringComparison.Ordinal);

        var saveBody = Body(prefsUi, @"private\s+async\s+Task<bool>\s+SaveStreamPreferencesAsync\s*\(");
        var storeSaveAt = saveBody.IndexOf("await _preferencesStore.SaveAsync(updated);", StringComparison.Ordinal);
        var assignAt = saveBody.IndexOf("_streamPreferences = updated;", Math.Max(0, storeSaveAt), StringComparison.Ordinal);
        Assert.True(storeSaveAt >= 0 && assignAt > storeSaveAt,
            "SaveStreamPreferencesAsync must assign _streamPreferences only after SaveAsync succeeds.");
        Assert.Contains("StateSaveFailed", prefsUi.Text, StringComparison.Ordinal);

        var showBody = Body(prefsUi, @"private\s+async\s+Task\s+ShowStreamPreferencesDialogAsync\s*\(");
        Assert.Contains("!await SaveStreamPreferencesAsync(updated)", showBody, StringComparison.Ordinal);

        var corePrefsPath = Path.Combine(AppContext.BaseDirectory, "core-source", "StreamPreferences.cs");
        var corePrefs = AppSourceFile.Parse("StreamPreferences.cs", File.ReadAllText(corePrefsPath));
        var coreSave = Body(corePrefs, @"public\s+async\s+Task\s+SaveAsync\s*\(");
        Assert.Contains("DurableFile", coreSave, StringComparison.Ordinal);
        Assert.Contains("_unreadable = false;", coreSave, StringComparison.Ordinal);
    }

    [Fact]
    public void S13_4_And_S14_6_FacetPopulationAndFilteringUseMemoisedFoldCache()
    {
        var facets = AppSource("MainWindow.Facets.cs");
        var populate = Body(facets, @"private\s+void\s+PopulateFacets\s*\(");
        Assert.Contains("GetFacetFoldCache()", populate, StringComparison.Ordinal);
        Assert.DoesNotContain("CatalogFacetFolding.Canonical", populate, StringComparison.Ordinal);

        var catalogView = AppSource("MainWindow.CatalogView.cs");
        var apply = Body(catalogView, @"private\s+void\s+ApplyFilter\s*\(");
        Assert.Contains("GetFacetFoldCache()", apply, StringComparison.Ordinal);
        Assert.DoesNotContain("CatalogFacetFolding.Canonical", apply, StringComparison.Ordinal);
    }

    [Fact]
    public void S14_3_DragOverUsesExtensionCheckWithoutReadingFile()
    {
        var exchangeImport = AppSource("MainWindow.ExchangeImport.cs");
        var tryDrop = Body(exchangeImport, @"private\s+static\s+bool\s+TryGetExchangeDrop\s*\(");

        Assert.Contains("ExchangeConnectionImport.IsExchangeFileExtension(", tryDrop, StringComparison.Ordinal);
        Assert.DoesNotContain("RecognizesFile(", tryDrop, StringComparison.Ordinal);
    }

    [Fact]
    public void S14_5_CatalogPurgeAndChannelDeletePruneStoredBroadcastPasswords()
    {
        var purge = AppSource("MainWindow.CatalogPurge.cs");
        var deleteDownloaded = Body(purge, @"private\s+async\s+Task\s+DeleteDownloadedChannelsAsync\s*\(");
        var deleteImported = Body(purge, @"private\s+async\s+Task\s+DeleteImportedCatalogAsync\s*\(");
        var clearDatabase = Body(purge, @"private\s+async\s+Task\s+ClearBroadcastDatabaseAsync\s*\(");

        Assert.Contains("TryForgetBroadcastPasswords(purge.RemovedChannelIds);", deleteDownloaded, StringComparison.Ordinal);
        Assert.Contains("TryForgetBroadcastPasswords(purge.RemovedChannelIds);", deleteImported, StringComparison.Ordinal);
        Assert.Contains("TryClearBroadcastPasswords();", clearDatabase, StringComparison.Ordinal);

        var hide = AppSource("MainWindow.Hide.cs");
        var deleteUser = Body(hide, @"private\s+async\s+Task\s+DeleteUserChannelAsync\s*\(");
        Assert.Contains("TryForgetBroadcastPassword(channel.Id);", deleteUser, StringComparison.Ordinal);
    }

    [Fact]
    public void STRWIN_0443_BroadcastSecretsLeaveWithTheirChannelsAndTheLegKeepsTheLastVolume()
    {
        var purge = AppSource("MainWindow.CatalogPurge.cs");
        var clearDatabase = Body(purge, @"private\s+async\s+Task\s+ClearBroadcastDatabaseAsync\s*\(");
        Assert.Contains("TryClearBroadcastLinkKeys();", clearDatabase, StringComparison.Ordinal);

        var restore = AppSource("MainWindow.LibraryBackup.cs").Masked;
        Assert.Matches(
            @"TryForgetBroadcastPasswords\(restoreResult\.RemovedChannelIds\.Where\([\s\S]*await ReportPendingLibraryRestoreAsync\(",
            restore);

        var credentials = AppSource("MainWindow.BroadcastCredentials.cs").Masked;
        Assert.DoesNotContain("void ForgetBroadcastPassword(", credentials, StringComparison.Ordinal);

        var playback = AppSource("FastMediaSorterAudioPlayback.cs");
        var setVolume = Body(playback, @"public\s+void\s+SetVolume\s*\(");
        var start = Body(playback, @"public\s+async\s+Task<FastMediaSorterAudioOpenResult>\s+StartAsync\s*\(");
        Assert.Contains("_requestedVolume = volume;", setVolume, StringComparison.Ordinal);
        Assert.Contains("_player.Volume = requested;", start, StringComparison.Ordinal);
    }
}
