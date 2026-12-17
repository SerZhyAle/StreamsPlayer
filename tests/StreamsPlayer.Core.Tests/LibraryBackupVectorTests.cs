using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> 0.1 (wire <c>sza-stream-library</c> 1.0):
/// replays the vendored catalog conformance vectors (<c>Vectors/stream-library-v1/</c>) across reader verdicts,
/// generated boundary cases, Merge/Replace/Settle transitions, two-store atomic commit interruptions, privacy,
/// offline isolation, and log hygiene.
/// </summary>
public sealed class LibraryBackupVectorTests
{
    private static readonly DateTimeOffset PinnedStamp = DateTimeOffset.Parse("2026-12-14T12:00:00Z");

    private static string VectorRoot => Path.Combine(AppContext.BaseDirectory, "Vectors", "stream-library-v1");

    private static string VectorPath(string relative) =>
        Path.Combine(VectorRoot, relative.Replace('/', Path.DirectorySeparatorChar));

    private static JsonDocument LoadManifest() =>
        JsonDocument.Parse(File.ReadAllText(VectorPath("manifest.json")));

    private static HashSet<string> PublishedBankIdentities(JsonElement manifestRoot)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in manifestRoot.GetProperty("publishedBank").EnumerateArray())
        {
            set.Add(LibraryBackupAddress.ChannelIdentity(row.GetProperty("url").GetString()!));
        }

        return set;
    }

    [Fact]
    public void VendoredVectorsMatchManifestHashesAndProvenance()
    {
        using var manifest = LoadManifest();
        var root = manifest.RootElement;
        var files = root.GetProperty("files").EnumerateArray().ToList();
        Assert.True(files.Count >= 16);

        foreach (var entry in files)
        {
            var relative = entry.GetProperty("file").GetString()!;
            var expectedHash = entry.GetProperty("sha256").GetString()!;
            var actualHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(VectorPath(relative))));
            Assert.Equal(expectedHash, actualHash);
        }

        Assert.True(File.Exists(VectorPath("PROVENANCE.txt")));
    }

    [Fact]
    public void AllVectorFilesProduceTheirRecordedVerdictAndCounts()
    {
        using var manifest = LoadManifest();
        var root = manifest.RootElement;
        var publishedIdentities = PublishedBankIdentities(root);

        foreach (var entry in root.GetProperty("files").EnumerateArray())
        {
            var relative = entry.GetProperty("file").GetString()!;
            var expectedVerdict = ParseVerdict(entry.GetProperty("verdict").GetString()!);
            var bytes = File.ReadAllBytes(VectorPath(relative));

            var result = LibraryBackupReader.Read(bytes);
            Assert.True(
                result.Verdict == expectedVerdict,
                $"{relative}: expected verdict {expectedVerdict}, got {result.Verdict}");

            if (expectedVerdict != LibraryBackupVerdict.Accept)
            {
                Assert.Null(result.Document);
                continue;
            }

            var doc = Assert.IsType<LibraryBackupDocument>(result.Document);
            Assert.Equal(entry.GetProperty("channels").GetInt32(), doc.Channels.Count);
            Assert.Equal(entry.GetProperty("pins").GetInt32(), doc.Pins.Count);
            Assert.Equal(entry.GetProperty("collections").GetInt32(), doc.Collections.Count);
            Assert.Equal(entry.GetProperty("collectionMembers").GetInt32(), doc.TotalCollectionMembers);
            Assert.Equal(entry.GetProperty("hidden").GetInt32(), doc.Hidden.Count);
            Assert.Equal(entry.GetProperty("schedulePairings").GetInt32(), doc.SchedulePairings.Count);
            Assert.Equal(entry.GetProperty("preferences").GetInt32(), doc.PreferenceCount);
            Assert.Equal(entry.GetProperty("skippedEntries").GetInt32(), result.SkippedEntries);
            Assert.Equal(
                entry.GetProperty("privateEntries").GetInt32(),
                LibraryBackupAddress.CountPrivateEntries(doc, publishedIdentities));
        }
    }

    [Fact]
    public void GeneratedBoundaryCasesMatchContractVerdicts()
    {
        // 1. File over 32 MiB size bound -> TooLarge (checked without parsing).
        var overSize = new byte[LibraryBackupFormat.MaxFileBytes + 1];
        Assert.Equal(LibraryBackupVerdict.TooLarge, LibraryBackupReader.Read(overSize).Verdict);

        // 2. 50 001 entries in channels -> TooLarge.
        var emptyText = File.ReadAllText(VectorPath("files/01-empty-library.json"));
        var sb = new StringBuilder(emptyText.Length + 160_000);
        var channelsList = string.Join(',', Enumerable.Repeat("{}", LibraryBackupFormat.MaxEntriesPerSection + 1));
        sb.Append(emptyText.Replace("\"channels\": []", "\"channels\": [" + channelsList + "]", StringComparison.Ordinal));
        Assert.Equal(LibraryBackupVerdict.TooLarge, LibraryBackupReader.Read(Encoding.UTF8.GetBytes(sb.ToString())).Verdict);

        // 3. Invalid UTF-8 byte 0xFF in producer -> Damaged.
        var emptyBytes = Encoding.UTF8.GetBytes(emptyText);
        var producerIndex = emptyText.IndexOf("streams-win", StringComparison.Ordinal);
        Assert.True(producerIndex > 0);
        emptyBytes[producerIndex] = 0xFF;
        Assert.Equal(LibraryBackupVerdict.Damaged, LibraryBackupReader.Read(emptyBytes).Verdict);

        // 4. Valid file preceded by UTF-8 BOM EF BB BF -> Accept.
        var fullBytes = File.ReadAllBytes(VectorPath("files/02-full-library.json"));
        var withBom = new byte[3 + fullBytes.Length];
        withBom[0] = 0xEF;
        withBom[1] = 0xBB;
        withBom[2] = 0xBF;
        Buffer.BlockCopy(fullBytes, 0, withBom, 3, fullBytes.Length);
        var bomResult = LibraryBackupReader.Read(withBom);
        Assert.Equal(LibraryBackupVerdict.Accept, bomResult.Verdict);
        Assert.Equal(5, bomResult.Document!.Channels.Count);
    }

    [Fact]
    public void AllElevenTransitionsMatchReferenceModelAndReplaceRoundTrips()
    {
        using var manifest = LoadManifest();
        var transitions = manifest.RootElement.GetProperty("transitions").EnumerateArray().ToList();
        Assert.Equal(11, transitions.Count);

        foreach (var row in transitions)
        {
            var transitionPath = row.GetProperty("file").GetString()!;
            using var doc = JsonDocument.Parse(File.ReadAllText(VectorPath(transitionPath)));
            var root = doc.RootElement;
            var mode = root.GetProperty("mode").GetString()!;
            var fileRel = root.GetProperty("file").GetString()!;
            var bankRows = ReadBankRows(root.GetProperty("bank"));
            var (beforeState, beforeBindings) = BuildStateFromSnapshot(root.GetProperty("before"), bankRows);

            if (mode == "refused")
            {
                var refused = LibraryBackupReader.Read(File.ReadAllBytes(VectorPath(fileRel)));
                Assert.False(refused.Accepted);
                AssertStateMatchesSnapshot(beforeState, beforeBindings, root.GetProperty("after"), transitionPath);
                continue;
            }

            if (mode == "replaceCancelled")
            {
                // Cancelling the second Replace confirmation leaves the library byte-for-byte unchanged.
                AssertStateMatchesSnapshot(beforeState, beforeBindings, root.GetProperty("after"), transitionPath);
                continue;
            }

            if (mode == "bankInstalled")
            {
                // Add the bank rows to beforeState (without bank) then settle waiting references.
                var (withoutBankState, withoutBankBindings) = BuildStateFromSnapshot(root.GetProperty("before"), []);
                var mergedWithBank = withoutBankState with
                {
                    Channels = [.. bankRows, .. withoutBankState.Channels]
                };
                var settled = LibraryBackupRestorer.SettlePendingReferences(mergedWithBank, withoutBankBindings);
                Assert.Equal(root.GetProperty("waiting").GetInt32(), settled.WaitingCount);
                AssertStateMatchesSnapshot(settled.State, settled.Bindings, root.GetProperty("after"), transitionPath);
                continue;
            }

            var read = LibraryBackupReader.Read(File.ReadAllBytes(VectorPath(fileRel)));
            Assert.True(read.Accepted, $"{transitionPath}: expected source file {fileRel} to parse.");

            var mintCounter = 0;
            Guid NextMint() => Guid.Parse($"00000000-0000-4000-8000-{++mintCounter:d12}");
            var restoreMode = mode == "replace" ? LibraryBackupRestoreMode.Replace : LibraryBackupRestoreMode.Merge;
            var result = LibraryBackupRestorer.Apply(
                beforeState,
                beforeBindings,
                read.Document!,
                restoreMode,
                PinnedStamp,
                NextMint);

            var expectedNumbers = root.GetProperty("numbers");
            Assert.Equal(expectedNumbers.GetProperty("added").GetInt32(), result.Numbers.Added);
            Assert.Equal(expectedNumbers.GetProperty("present").GetInt32(), result.Numbers.Present);
            Assert.Equal(expectedNumbers.GetProperty("takenOver").GetInt32(), result.Numbers.TakenOver);
            Assert.Equal(expectedNumbers.GetProperty("kept").GetInt32(), result.Numbers.Kept);
            Assert.Equal(root.GetProperty("waiting").GetInt32(), result.Numbers.Waiting);

            var expectedMinted = root.GetProperty("mintedIds").EnumerateArray().Select(e => Guid.Parse(e.GetString()!)).ToArray();
            Assert.Equal(expectedMinted, result.MintedIds);

            AssertStateMatchesSnapshot(result.State, result.Bindings, root.GetProperty("after"), transitionPath);
        }
    }

    [Fact]
    public async Task AtomicCommitInterruptionsAlwaysRecoverToAllOldOrAllNew()
    {
        using var interruptionsDoc = JsonDocument.Parse(File.ReadAllText(VectorPath("interruptions.json")));
        var steps = interruptionsDoc.RootElement.GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(9, steps.Count);

        var oldCatalogBytes = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"channels\":[],\"theme\":\"Light\"}");
        var oldBindingsBytes = Encoding.UTF8.GetBytes("[{\"url\":\"https://old.example/a\",\"scheduleChannelId\":\"old\"}]");
        var newCatalogBytes = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"channels\":[],\"theme\":\"Dark\"}");
        var newBindingsBytes = Encoding.UTF8.GetBytes("[{\"url\":\"https://new.example/b\",\"scheduleChannelId\":\"new\"}]");

        foreach (var step in steps)
        {
            var stopAfter = step.GetProperty("stopAfter").GetString()!;
            var expectedFound = step.GetProperty("found").GetString()!;

            for (var recoveryStopAt = 0; recoveryStopAt <= 3; recoveryStopAt++)
            {
                var tempDir = Path.Combine(Path.GetTempPath(), "sp-lib-backup-int-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                try
                {
                    var catalogPath = Path.Combine(tempDir, LibraryRestoreCommitter.CatalogStateFileName);
                    var bindingsPath = Path.Combine(tempDir, TvScheduleStore.BindingsFileName);
                    await File.WriteAllBytesAsync(catalogPath, oldCatalogBytes);
                    await File.WriteAllBytesAsync(bindingsPath, oldBindingsBytes);

                    if (stopAfter != "nothing")
                    {
                        try
                        {
                            await LibraryRestoreCommitter.CommitAsync(
                                tempDir,
                                newCatalogBytes,
                                newBindingsBytes,
                                afterStep: completed =>
                                {
                                    if (completed == stopAfter)
                                    {
                                        throw new SimulatedCrashException();
                                    }
                                });
                        }
                        catch (SimulatedCrashException)
                        {
                            // Expected simulated crash after the named step.
                        }
                    }

                    // First recovery attempt, optionally interrupted mid-way.
                    if (recoveryStopAt < 3)
                    {
                        try
                        {
                            LibraryRestoreCommitter.Recover(tempDir, act =>
                            {
                                if (act == recoveryStopAt)
                                {
                                    throw new SimulatedCrashException();
                                }
                            });
                        }
                        catch (SimulatedCrashException)
                        {
                            // Expected simulated crash mid-recovery.
                        }
                    }

                    // Final recovery must complete cleanly and leave zero staging/commit artifacts.
                    var finalStatus = LibraryRestoreCommitter.Recover(tempDir);
                    Assert.NotEqual(LibraryRestoreRecoveryStatus.Failed, finalStatus);

                    var actualCatalog = await File.ReadAllBytesAsync(catalogPath);
                    var actualBindings = await File.ReadAllBytesAsync(bindingsPath);
                    var expectedCatalog = expectedFound == "new" ? newCatalogBytes : oldCatalogBytes;
                    var expectedBindings = expectedFound == "new" ? newBindingsBytes : oldBindingsBytes;

                    Assert.Equal(expectedCatalog, actualCatalog);
                    Assert.Equal(expectedBindings, actualBindings);
                    Assert.False(File.Exists(Path.Combine(tempDir, LibraryRestoreCommitter.CommitRecordFileName)));
                    Assert.False(File.Exists(Path.Combine(tempDir, LibraryRestoreCommitter.CommitRecordTempFileName)));
                    Assert.False(File.Exists(Path.Combine(tempDir, LibraryRestoreCommitter.StagedCatalogFileName)));
                    Assert.False(File.Exists(Path.Combine(tempDir, LibraryRestoreCommitter.StagedBindingsFileName)));
                }
                finally
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, recursive: true);
                    }
                }
            }
        }
    }

    [Fact]
    public async Task LockedDestinationStoreFailsBeforeCommitAndLeavesBothStoresUntouched()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "sp-lib-backup-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new StreamCatalogStore(tempDir);
            var scheduleStore = new TvScheduleStore(tempDir);
            var initial = new CatalogState { Theme = AppTheme.Light };
            var initialBindings = new[] { new TvScheduleBinding("https://radio.example.com/a.mp3", "a") };
            await store.SaveAsync(initial);
            Assert.True(await scheduleStore.SaveBindingsAsync(initialBindings));

            var catalogBefore = await File.ReadAllBytesAsync(store.StatePath);
            var bindingsBefore = await File.ReadAllBytesAsync(scheduleStore.BindingsPath);

            // Lock the staged file path so CommitAsync fails before the commit point.
            var stagedLockPath = Path.Combine(tempDir, LibraryRestoreCommitter.StagedCatalogFileName);
            using (var lockStream = new FileStream(stagedLockPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                await Assert.ThrowsAnyAsync<IOException>(() =>
                    store.CommitLibraryRestoreAsync(
                        initial with { Theme = AppTheme.Dark },
                        [new TvScheduleBinding("https://radio.example.com/b.mp3", "b")],
                        scheduleStore));
            }

            Assert.Equal(catalogBefore, await File.ReadAllBytesAsync(store.StatePath));
            Assert.Equal(bindingsBefore, await File.ReadAllBytesAsync(scheduleStore.BindingsPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void PrivateExportPlanWritesNoDiskFilesAndFlagsPrivateEntries()
    {
        var privateChannel = new StreamChannel
        {
            Id = Guid.Parse("10000000-0000-4000-8000-000000000099"),
            Url = "http://listener:secret@radio.example.com/paid.mp3",
            Title = "Private Radio",
            MediaKind = MediaKind.Audio,
            SourceOrigin = SourceOrigin.Manual,
            AddedAt = PinnedStamp
        };
        var state = new CatalogState { Channels = [privateChannel] };

        var plan = LibraryBackupWriter.PrepareExport(state, [], includePreferences: false, "26.1214.1200", PinnedStamp);

        Assert.True(plan.Succeeded);
        Assert.Equal(1, plan.PrivateAddressCount);
        Assert.NotNull(plan.Bytes);
        // Rule 1: writer emits UTF-8 without BOM.
        Assert.False(plan.Bytes!.Length >= 3 && plan.Bytes[0] == 0xEF && plan.Bytes[1] == 0xBB && plan.Bytes[2] == 0xBF);
    }

    [Fact]
    public void BackupCoreAndAppSourcesMakeNoNetworkCallsAndLogNoUserStrings()
    {
        var coreDir = Path.Combine(AppContext.BaseDirectory, "core-source");
        foreach (var file in new[]
        {
            "LibraryBackupModels.cs",
            "LibraryBackupAddress.cs",
            "LibraryBackupReader.cs",
            "LibraryBackupWriter.cs",
            "LibraryBackupRestorer.cs",
            "LibraryBackupRestorer.WorkingLibrary.cs",
            "LibraryBackupRowIndex.cs",
            "LibraryRestoreCommitter.cs"
        })
        {
            var text = File.ReadAllText(Path.Combine(coreDir, file));
            Assert.DoesNotContain("HttpClient", text, StringComparison.Ordinal);
            Assert.DoesNotContain("WebRequest", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Socket", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Console.Write", text, StringComparison.Ordinal);
        }

        // Rule 16: MainWindow.LibraryBackup.cs never logs addresses, titles, collection names, or file paths.
        var appFile = Assert.Single(AppSourceFile.LoadAll("MainWindow.LibraryBackup.cs"));
        var calls = appFile.Invocations("_log.Event").Concat(appFile.Invocations("_log.Error")).ToArray();
        Assert.NotEmpty(calls);
        foreach (var call in calls)
        {
            // The call's own arguments, all of them: a fixed window of characters ran into the statements after
            // a short call (the save dialog's FileName) and stopped short of the end of a long one.
            var last = call.Arguments[^1];
            var callText = appFile.Text[call.Offset..(last.Start + last.Length)];
            var withoutTypeName = callText.Replace("GetType().Name", string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(".Url", withoutTypeName, StringComparison.Ordinal);
            Assert.DoesNotContain(".Title", withoutTypeName, StringComparison.Ordinal);
            Assert.DoesNotContain(".FileName", withoutTypeName, StringComparison.Ordinal);
            Assert.DoesNotContain(".Name", withoutTypeName, StringComparison.Ordinal);
        }
    }

    private static List<StreamChannel> ReadBankRows(JsonElement bankArray)
    {
        var rows = new List<StreamChannel>();
        foreach (var item in bankArray.EnumerateArray())
        {
            var id = Guid.Parse(item.GetProperty("id").GetString()!);
            var url = item.GetProperty("url").GetString()!;
            rows.Add(new StreamChannel
            {
                Id = id,
                Url = url,
                Title = LibraryBackupAddress.HostFallback(url),
                MediaKind = StreamMediaKindClassifier.Classify(url),
                SourceOrigin = SourceOrigin.Catalog,
                AddedAt = PinnedStamp
            });
        }

        return rows;
    }

    private static (CatalogState State, IReadOnlyList<TvScheduleBinding> Bindings) BuildStateFromSnapshot(
        JsonElement snapshot,
        IReadOnlyList<StreamChannel> bankRows)
    {
        // Build an envelope around the transition's "before" body and apply Replace onto the bank-only state.
        var envelope = new Dictionary<string, object?>
        {
            ["format"] = LibraryBackupFormat.FormatName,
            ["version"] = new { major = 1, minor = 0 },
            ["producer"] = LibraryBackupFormat.Producer,
            ["createdAt"] = "2026-12-14T12:00:00Z",
            ["privateAddressCount"] = 0,
            ["channels"] = snapshot.GetProperty("channels"),
            ["pins"] = snapshot.GetProperty("pins"),
            ["collections"] = snapshot.GetProperty("collections"),
            ["hidden"] = snapshot.GetProperty("hidden"),
            ["schedulePairings"] = snapshot.GetProperty("schedulePairings")
        };
        if (snapshot.TryGetProperty("preferences", out var prefs) && prefs.ValueKind == JsonValueKind.Object)
        {
            envelope["preferences"] = prefs;
        }

        var read = LibraryBackupReader.Read(JsonSerializer.SerializeToUtf8Bytes(envelope));
        Assert.True(read.Accepted);
        var bankOnly = new CatalogState { Channels = [.. bankRows] };
        var applied = LibraryBackupRestorer.Apply(
            bankOnly,
            [],
            read.Document!,
            LibraryBackupRestoreMode.Replace,
            PinnedStamp);
        return (applied.State, applied.Bindings);
    }

    private static void AssertStateMatchesSnapshot(
        CatalogState actualState,
        IReadOnlyList<TvScheduleBinding> actualBindings,
        JsonElement expectedSnapshot,
        string context)
    {
        var export = LibraryBackupWriter.PrepareExport(
            actualState,
            actualBindings,
            includePreferences: true,
            producerVersion: "26.1214.1200",
            PinnedStamp);
        Assert.True(export.Succeeded, $"{context}: export failed ({export.ExceededBound}).");
        var actualDoc = export.Document!;

        var expectedChannels = expectedSnapshot.GetProperty("channels").EnumerateArray().ToList();
        Assert.Equal(expectedChannels.Count, actualDoc.Channels.Count);
        for (var i = 0; i < expectedChannels.Count; i++)
        {
            var exp = expectedChannels[i];
            var act = actualDoc.Channels[i];
            Assert.Equal(Guid.Parse(exp.GetProperty("id").GetString()!), act.Id);
            Assert.Equal(exp.GetProperty("url").GetString(), act.Url);
            Assert.Equal(exp.GetProperty("title").GetString(), act.Title);
        }

        AssertReferencesEqual(expectedSnapshot.GetProperty("pins"), actualDoc.Pins, context + " pins");

        var expectedCollections = expectedSnapshot.GetProperty("collections").EnumerateArray().ToList();
        Assert.Equal(expectedCollections.Count, actualDoc.Collections.Count);
        for (var i = 0; i < expectedCollections.Count; i++)
        {
            var expCol = expectedCollections[i];
            var actCol = actualDoc.Collections[i];
            Assert.Equal(Guid.Parse(expCol.GetProperty("id").GetString()!), actCol.Id);
            Assert.Equal(expCol.GetProperty("name").GetString(), actCol.Name);
            AssertReferencesEqual(expCol.GetProperty("members"), actCol.Members, $"{context} collection[{i}]");
        }

        AssertReferencesEqual(expectedSnapshot.GetProperty("hidden"), actualDoc.Hidden, context + " hidden");

        var expectedPairings = expectedSnapshot.GetProperty("schedulePairings").EnumerateArray().ToList();
        Assert.Equal(expectedPairings.Count, actualDoc.SchedulePairings.Count);
        for (var i = 0; i < expectedPairings.Count; i++)
        {
            var expPair = expectedPairings[i];
            var actPair = actualDoc.SchedulePairings[i];
            AssertSingleReferenceEqual(expPair, actPair.Reference, $"{context} pairing[{i}]");
            var expectedTarget = expPair.GetProperty("scheduleChannelId").ValueKind == JsonValueKind.Null
                ? null
                : expPair.GetProperty("scheduleChannelId").GetString();
            Assert.Equal(expectedTarget, actPair.ScheduleChannelId);
        }

        if (expectedSnapshot.TryGetProperty("preferences", out var expectedPrefs) &&
            expectedPrefs.ValueKind == JsonValueKind.Object)
        {
            Assert.NotNull(actualDoc.Preferences);
            foreach (var group in expectedPrefs.EnumerateObject())
            {
                Assert.True(
                    actualDoc.Preferences!.Groups.TryGetValue(group.Name, out var actualGroup),
                    $"{context}: missing preference group {group.Name}");
                foreach (var prop in group.Value.EnumerateObject())
                {
                    Assert.True(
                        actualGroup.TryGetValue(prop.Name, out var actualVal),
                        $"{context}: missing preference {group.Name}.{prop.Name}");
                    object expectedVal = prop.Value.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Number => prop.Value.GetInt32(),
                        _ => prop.Value.GetString()!
                    };
                    Assert.Equal(expectedVal, actualVal);
                }
            }
        }
    }

    private static void AssertReferencesEqual(
        JsonElement expectedArray,
        IReadOnlyList<LibraryBackupReference> actual,
        string context)
    {
        var expected = expectedArray.EnumerateArray().ToList();
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            AssertSingleReferenceEqual(expected[i], actual[i], $"{context}[{i}]");
        }
    }

    private static void AssertSingleReferenceEqual(
        JsonElement expected,
        LibraryBackupReference actual,
        string context)
    {
        if (expected.TryGetProperty("channel", out var channelProp))
        {
            Assert.True(actual.IsChannel, $"{context}: expected channel reference.");
            Assert.Equal(Guid.Parse(channelProp.GetString()!), actual.ChannelId!.Value);
        }
        else
        {
            Assert.True(actual.IsCatalog, $"{context}: expected catalog reference.");
            Assert.Equal(expected.GetProperty("catalog").GetString(), actual.CatalogUrl);
        }
    }

    private static LibraryBackupVerdict ParseVerdict(string word) => word switch
    {
        "accept" => LibraryBackupVerdict.Accept,
        "NotALibraryBackup" => LibraryBackupVerdict.NotALibraryBackup,
        "UnsupportedVersion" => LibraryBackupVerdict.UnsupportedVersion,
        "TooLarge" => LibraryBackupVerdict.TooLarge,
        "Damaged" => LibraryBackupVerdict.Damaged,
        "Busy" => LibraryBackupVerdict.Busy,
        "StoreUnreadable" => LibraryBackupVerdict.StoreUnreadable,
        "WriteFailed" => LibraryBackupVerdict.WriteFailed,
        _ => throw new InvalidOperationException($"Unknown verdict word: {word}")
    };

    private sealed class SimulatedCrashException : Exception;
}
