using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0417, final audit group A: library backup, restore and the commit of a restore
/// (<c>STREAM-LIBRARY-BACKUP</c> sections 4.3 to 4.6). Each test is named for the findings it holds closed.
/// </summary>
public sealed class LibraryRestoreFindingTests
{
    private static readonly DateTimeOffset Stamp = DateTimeOffset.Parse("2026-12-17T12:00:00Z");

    [Fact]
    public void S13_1_RestoreOverALargeBankDoesNotScanItForEveryEntry()
    {
        var rows = Enumerable.Range(1, 20_000)
            .Select(number => Row(number, $"https://radio.example.org/{number}.mp3"))
            .ToList();
        var references = rows.Take(2_000).Select(row => LibraryBackupReference.ForCatalog(row.Url)).ToList();
        var file = Document(
            pins: references,
            hidden: [LibraryBackupReference.ForCatalog(rows[^1].Url)],
            pairings: references.Select(reference => new LibraryBackupSchedulePairing(reference, "guide")).ToList());

        var watch = Stopwatch.StartNew();
        var result = LibraryBackupRestorer.Apply(
            new CatalogState { Channels = rows }, [], file, LibraryBackupRestoreMode.Merge, Stamp);
        watch.Stop();

        Assert.Equal(2_000, result.State.Channels.Count(channel => channel.Pinned));
        Assert.Equal(2_000, result.Bindings.Count);
        // A scan of the bank per entry took minutes here; indexed lookups take well under a second.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"restore took {watch.Elapsed}");
    }

    [Fact]
    public void S13_2_And_S16_2_SettleRewritesALoneHiddenAddressAndALonePairing()
    {
        var state = new CatalogState
        {
            Channels = [Row(1, "https://radio.example.org/a"), Row(2, "https://radio.example.org/b/")],
            HiddenCatalogUrls = ["http://radio.example.org/a"]
        };
        TvScheduleBinding[] bindings = [new("http://radio.example.org/b", "guide.b")];

        var hidden = LibraryBackupRestorer.SettlePendingCatalogState(state);
        var settled = LibraryBackupRestorer.SettlePendingReferences(hidden, bindings);

        Assert.Equal(["https://radio.example.org/a"], hidden.HiddenCatalogUrls);
        Assert.Equal([new TvScheduleBinding("https://radio.example.org/b/", "guide.b")], settled.Bindings);
        var again = LibraryBackupRestorer.SettlePendingReferences(settled.State, settled.Bindings);
        Assert.Same(settled.State, again.State);
        Assert.Same(settled.Bindings, again.Bindings);
    }

    [Fact]
    public void S13_3_ReplaceKeepsEveryRowAnExportWouldNotCarry()
    {
        var bank = Row(1, "https://radio.example.org/talk");
        var own = Row(2, "http://radio.example.com/mine.mp3", SourceOrigin.Manual);
        var file = Row(3, "file:///C:/Users/example/song.mp3", SourceOrigin.Manual, pinned: true);
        var scheme = Row(4, "mms://radio.example.com/old", SourceOrigin.Imported);
        var listedImport = Row(5, "http://radio.example.org/jazz", SourceOrigin.LocalCatalog);
        var state = new CatalogState
        {
            Channels = [bank, own, file, scheme, listedImport],
            Collections = [new ChannelCollection { Id = Guid.NewGuid(), Name = "Mine", ChannelIds = [own.Id, file.Id] }]
        };
        TvScheduleBinding[] bindings = [new(own.Url, "own"), new(file.Url, "file")];
        string[] bundled = ["https://radio.example.org/jazz"];

        var result = LibraryBackupRestorer.Apply(
            state, bindings, Document(), LibraryBackupRestoreMode.Replace, Stamp, publishedBankUrls: bundled);

        Assert.Equal([own.Id], result.RemovedChannelIds);
        Assert.Equal(
            [bank.Id, file.Id, scheme.Id, listedImport.Id],
            result.State.Channels.Select(channel => channel.Id));
        Assert.True(result.State.Channels.Single(channel => channel.Id == file.Id).Pinned);
        Assert.Equal([file.Id], Assert.Single(result.State.Collections).ChannelIds);
        Assert.Equal([new TvScheduleBinding(file.Url, "file")], result.Bindings);
        var export = LibraryBackupWriter.PrepareExport(
            result.State, result.Bindings, false, null, Stamp, bundled).Document!;
        Assert.Empty(export.Channels);
        Assert.Empty(export.Pins);
    }

    [Fact]
    public void S13_4_TwinRowsKeepTheirOwnPinHideAndPairing()
    {
        var plain = Row(1, "http://radio.example.org/live");
        var secure = Row(2, "https://radio.example.org/live", pinned: true);
        var bare = Row(3, "https://radio.example.org/talk");
        var slash = Row(4, "https://radio.example.org/talk/");
        var state = new CatalogState
        {
            Channels = [plain, secure, bare, slash],
            Collections = [new ChannelCollection { Id = Guid.NewGuid(), Name = "Evening", ChannelIds = [secure.Id] }],
            HiddenCatalogUrls = [slash.Url]
        };
        TvScheduleBinding[] bindings = [new(plain.Url, "plain"), new(secure.Url, "secure")];

        var merged = LibraryBackupRestorer.Apply(state, bindings, Document(), LibraryBackupRestoreMode.Merge, Stamp);

        Assert.Equal([secure.Id], merged.State.Channels.Where(channel => channel.Pinned).Select(channel => channel.Id));
        Assert.Equal([secure.Id], Assert.Single(merged.State.Collections).ChannelIds);
        Assert.Equal([slash.Url], merged.State.HiddenCatalogUrls);
        Assert.Equal(bindings, merged.Bindings);

        var plan = LibraryBackupWriter.PrepareExport(merged.State, merged.Bindings, false, null, Stamp);
        var read = LibraryBackupReader.Read(plan.Bytes!).Document!;
        Assert.Equal([LibraryBackupReference.ForCatalog(secure.Url)], read.Pins);
        Assert.Equal([LibraryBackupReference.ForCatalog(secure.Url)], Assert.Single(read.Collections).Members);
        Assert.Equal([LibraryBackupReference.ForCatalog(slash.Url)], read.Hidden);
        Assert.Equal(
            [LibraryBackupReference.ForCatalog(plain.Url), LibraryBackupReference.ForCatalog(secure.Url)],
            read.SchedulePairings.Select(pairing => pairing.Reference));
    }

    [Fact]
    public void S13_4_TwoSpellingsOfOneChannelInAFileCountOnceUnlessThisDeviceHoldsBothRows()
    {
        var plain = Row(1, "http://radio.example.org/live");
        var secure = Row(2, "https://radio.example.org/live");
        var first = LibraryBackupReference.ForCatalog(plain.Url);
        var second = LibraryBackupReference.ForCatalog(secure.Url);
        var file = Document(
            pins: [first, second],
            pairings: [new(first, "plain"), new(second, "secure")]);
        var read = new LibraryBackupReadResult(LibraryBackupVerdict.Accept, file);

        // One row, or none yet: rule 18 and the contract's reference reader - one reference, the first.
        foreach (var state in new[] { new CatalogState { Channels = [secure] }, new CatalogState() })
        {
            var preview = LibraryBackupRestorer.BuildPreview(read, state, []);
            var merged = LibraryBackupRestorer.Apply(state, [], file, LibraryBackupRestoreMode.Merge, Stamp);

            Assert.Single(preview.Document.Pins);
            Assert.Single(preview.Document.SchedulePairings);
            Assert.Equal("plain", Assert.Single(merged.Bindings).ScheduleChannelId);
            Assert.Equal(0, merged.Numbers.Kept);
        }

        // Both rows on the device: rules 5 and 22 - each reference keeps its own.
        var twins = new CatalogState { Channels = [plain, secure] };
        var both = LibraryBackupRestorer.Apply(twins, [], file, LibraryBackupRestoreMode.Merge, Stamp);

        Assert.Equal(2, LibraryBackupRestorer.BuildPreview(read, twins, []).Document.Pins.Count);
        Assert.Equal([plain.Id, secure.Id], both.State.Channels.Where(channel => channel.Pinned).Select(channel => channel.Id));
        Assert.Equal(
            [new TvScheduleBinding(plain.Url, "plain"), new TvScheduleBinding(secure.Url, "secure")],
            both.Bindings);
    }

    [Fact]
    public void S13_5_MergeAndSettleKeepAnImportedRowThePublishedBankAlsoLists()
    {
        var published = Row(1, "https://radio.example.org/jazz");
        var talk = Row(2, "https://radio.example.org/talk");
        var imported = Row(3, "http://radio.example.org/jazz", SourceOrigin.LocalCatalog, pinned: true);
        var state = new CatalogState
        {
            Channels = [published, talk, imported],
            Collections = [new ChannelCollection { Id = Guid.NewGuid(), Name = "Mine", ChannelIds = [imported.Id] }]
        };

        var merged = LibraryBackupRestorer.Apply(state, [], Document(), LibraryBackupRestoreMode.Merge, Stamp);
        var settled = LibraryBackupRestorer.SettlePendingCatalogState(state with
        {
            PinnedOrder =
            [
                LibraryBackupReference.ForChannel(imported.Id),
                LibraryBackupReference.ForCatalog(talk.Url)
            ]
        });

        Assert.Empty(merged.RemovedChannelIds);
        foreach (var result in new[] { merged.State, settled })
        {
            Assert.True(result.Channels.Single(channel => channel.Id == imported.Id).Pinned);
            Assert.False(result.Channels.Single(channel => channel.Id == published.Id).Pinned);
            Assert.Equal([imported.Id], Assert.Single(result.Collections).ChannelIds);
        }

        Assert.True(settled.Channels.Single(channel => channel.Id == talk.Id).Pinned);
    }

    [Fact]
    public async Task S13_6_DeletingAChannelTakesItsPairingWithIt()
    {
        await WithDirectoryAsync(async directory =>
        {
            var store = new StreamCatalogStore(directory);
            var scheduleStore = new TvScheduleStore(directory);
            var bank = Row(1, "https://radio.example.org/talk");
            var own = Row(2, "http://user:secret@radio.example.com/paid.mp3", SourceOrigin.Manual);
            var state = new CatalogState { Channels = [bank, own] };
            TvScheduleBinding[] bindings =
            [
                new(own.Url, "own"), new(bank.Url, "bank"), new("https://gone.example.org/later", "waiting")
            ];
            await store.SaveAsync(state);
            Assert.True(await scheduleStore.SaveBindingsAsync(bindings));

            await store.SaveAsync(state with { Channels = [bank] });

            Assert.Equal(bindings[1..], (await scheduleStore.TryReadBindingsStrictAsync()).Bindings);
            Assert.Equal(bindings[1..], store.WithoutRemovedChannelBindings(bindings));

            await store.SaveAsync(state);
            Assert.Equal(bindings, store.WithoutRemovedChannelBindings(bindings));
        });
    }

    [Fact]
    public async Task R5_1_ChangingOnlyTheLoginOfAChannelKeepsItsPairing()
    {
        await WithDirectoryAsync(async directory =>
        {
            var store = new StreamCatalogStore(directory);
            var scheduleStore = new TvScheduleStore(directory);
            var own = Row(2, "http://user:secret@radio.example.com/paid.mp3", SourceOrigin.Manual);
            var changed = own with { Url = "http://user:changed@radio.example.com/paid.mp3" };
            TvScheduleBinding[] bindings = [new(own.Url, "own")];
            await store.SaveAsync(new CatalogState { Channels = [own] });
            Assert.True(await scheduleStore.SaveBindingsAsync(bindings));

            await store.SaveAsync(new CatalogState { Channels = [changed] });

            TvScheduleBinding[] expected = [new(changed.Url, "own")];
            Assert.Equal(expected, (await scheduleStore.TryReadBindingsStrictAsync()).Bindings);
            Assert.Equal(expected, store.WithoutRemovedChannelBindings(bindings));

            await store.SaveAsync(new CatalogState { Channels = [] });

            Assert.Empty((await scheduleStore.TryReadBindingsStrictAsync()).Bindings);
            Assert.Empty(store.WithoutRemovedChannelBindings(bindings));
        });
    }

    [Fact]
    public async Task S16_1_AFailurePastTheCommitPointThatCanBeFinishedIsARestore()
    {
        await WithDirectoryAsync(async directory =>
        {
            var store = new StreamCatalogStore(directory);
            var scheduleStore = new TvScheduleStore(directory);
            await store.SaveAsync(new CatalogState { Theme = AppTheme.Light });
            TvScheduleBinding[] restored = [new("https://radio.example.com/b.mp3", "b")];

            var saved = await store.CommitLibraryRestoreAsync(
                new CatalogState { Theme = AppTheme.Dark },
                restored,
                scheduleStore,
                afterStep: step =>
                {
                    if (step == "commit-record-renamed")
                    {
                        throw new IOException("simulated");
                    }
                });

            Assert.Equal(AppTheme.Dark, saved.Theme);
            Assert.False(store.IsUnreadable);
            Assert.False(LibraryRestoreCommitter.IsPending(directory));
            Assert.Equal(AppTheme.Dark, (await store.LoadAsync()).Theme);
            Assert.Equal(restored, (await scheduleStore.TryReadBindingsStrictAsync()).Bindings);
        });
    }

    [Fact]
    public async Task S16_1_S21_1_S20_2_ARestoreThatCannotBeFinishedNowClosesTheStoresUntilTheNextStart()
    {
        await WithDirectoryAsync(async directory =>
        {
            var store = new StreamCatalogStore(directory);
            var scheduleStore = new TvScheduleStore(directory);
            var initial = new CatalogState { Theme = AppTheme.Light };
            await store.SaveAsync(initial);
            Assert.True(await scheduleStore.SaveBindingsAsync([new("https://radio.example.com/a.mp3", "a")]));
            TvScheduleBinding[] restored = [new("https://radio.example.com/b.mp3", "b")];

            // The second rename of the commit fails: the file it replaces is held open.
            using (new FileStream(scheduleStore.BindingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await Assert.ThrowsAsync<LibraryRestorePendingException>(() => store.CommitLibraryRestoreAsync(
                    initial with { Theme = AppTheme.Dark }, restored, scheduleStore));
            }

            // The file is free again, and still nothing may be written over the restore that is waiting.
            Assert.True(store.IsUnreadable);
            Assert.True(scheduleStore.IsBindingsUnreadable);
            await store.LoadAsync();
            Assert.True(store.IsUnreadable);
            await Assert.ThrowsAsync<LibraryRestorePendingException>(() => store.SaveAsync(initial));
            await Assert.ThrowsAsync<LibraryRestorePendingException>(
                () => new StreamCatalogStore(directory).SaveAsync(initial));
            Assert.False(await scheduleStore.SaveBindingsAsync([]));

            // What the next start does.
            Assert.Equal(
                LibraryRestoreRecoveryStatus.CompletedCommittedRestore, LibraryRestoreCommitter.Recover(directory));
            var next = new StreamCatalogStore(directory);
            Assert.Equal(AppTheme.Dark, (await next.LoadAsync()).Theme);
            Assert.Equal(restored, (await new TvScheduleStore(directory).TryReadBindingsStrictAsync()).Bindings);
        });
    }

    [Fact]
    public async Task S21_1_NothingIsStagedOverAPendingCommit()
    {
        await WithDirectoryAsync(async directory =>
        {
            var catalogPath = Path.Combine(directory, LibraryRestoreCommitter.CatalogStateFileName);
            var first = Encoding.UTF8.GetBytes("{\"theme\":\"Dark\"}");
            await File.WriteAllTextAsync(catalogPath, "{}");
            await Assert.ThrowsAsync<IOException>(() => LibraryRestoreCommitter.CommitAsync(
                directory,
                first,
                Encoding.UTF8.GetBytes("[]"),
                step =>
                {
                    if (step == "commit-record-renamed")
                    {
                        throw new IOException("simulated");
                    }
                }));

            using (new FileStream(catalogPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await Assert.ThrowsAsync<LibraryRestorePendingException>(() => LibraryRestoreCommitter.CommitAsync(
                    directory, Encoding.UTF8.GetBytes("{\"theme\":\"Light\"}"), Encoding.UTF8.GetBytes("[]")));
            }

            Assert.Equal(
                LibraryRestoreRecoveryStatus.CompletedCommittedRestore, LibraryRestoreCommitter.Recover(directory));
            Assert.Equal(first, await File.ReadAllBytesAsync(catalogPath));
        });
    }

    [Fact]
    public void S16_1_APendingRestoreIsNotReportedAsAnUnchangedLibrary()
    {
        var source = Assert.Single(AppSourceFile.LoadAll("MainWindow.LibraryBackup.cs")).Masked;

        Assert.Equal(2, Regex.Matches(source, @"commit\.Failure is LibraryRestorePendingException pending").Count);
        Assert.Matches(@"Task ReportPendingLibraryRestoreAsync\([^)]*\)\s*\{\s*_catalogStateUnreadable = true;", source);
        Assert.Matches(@"Task\.Run\(\s*\(\) =>\s*\{\s*restoreResult = LibraryBackupRestorer\.Apply\(", source);
    }

    [Fact]
    public void S16_3_ARestoredRadioVolumeStaysUnderTheTrayMute()
    {
        var source = Assert.Single(AppSourceFile.LoadAll("MainWindow.StandardSettings.cs")).Masked;

        Assert.Contains(
            "_standardAudioPlayback.SetVolume(EffectiveAudioVolume(after.AudioVolume));", source, StringComparison.Ordinal);
        Assert.Contains(
            "_fastMediaSorterAudioPlayback?.SetVolume(EffectiveAudioVolume(after.AudioVolume));",
            source,
            StringComparison.Ordinal);
    }

    private static StreamChannel Row(
        int number,
        string url,
        SourceOrigin origin = SourceOrigin.Catalog,
        bool pinned = false) => new()
    {
        Id = Guid.Parse($"30000000-0000-4000-8000-{number:d12}"),
        Url = url,
        Title = $"Channel {number}",
        MediaKind = MediaKind.Audio,
        SourceOrigin = origin,
        AddedAt = Stamp,
        Pinned = pinned
    };

    private static LibraryBackupDocument Document(
        IReadOnlyList<LibraryBackupReference>? pins = null,
        IReadOnlyList<LibraryBackupReference>? hidden = null,
        IReadOnlyList<LibraryBackupSchedulePairing>? pairings = null) =>
        new(1, 0, LibraryBackupFormat.Producer, null, "2026-12-17T12:00:00Z", 0,
            [], pins ?? [], [], hidden ?? [], pairings ?? [], null);

    private static async Task WithDirectoryAsync(Func<string, Task> test)
    {
        var directory = Path.Combine(Path.GetTempPath(), "sp-lib-findings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await test(directory);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
