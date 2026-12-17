using System.Security.Cryptography;
using System.Text.Json;

namespace StreamsPlayer.Core;

public enum LibraryRestoreRecoveryStatus
{
    None,
    CleanedIncompleteStaging,
    CompletedCommittedRestore,
    Failed
}

/// <summary>
/// A library restore is past its commit point and not finished. It is neither done nor failed: the next start's recovery
/// completes it (rule 28), so until then no store of the library is written and nobody is told the library is unchanged.
/// </summary>
public sealed class LibraryRestorePendingException(Exception? innerException = null)
    : IOException("A committed library restore is not finished; the next start completes it.", innerException);

/// <summary>
/// STRWIN-0402 / <c>STREAM-LIBRARY-BACKUP</c> section 4.6 (rules 27-29):
/// commits <c>catalog-state.json</c> and <c>tv-schedule-bindings.json</c> as one all-or-nothing transaction
/// inside the application's private data directory using staged files, read-back verification, and a SHA-256 commit record.
/// </summary>
public sealed class LibraryRestoreCommitter
{
    public const string CatalogStateFileName = "catalog-state.json";
    public const string StagedCatalogFileName = "library-restore-catalog.staged";
    public const string StagedBindingsFileName = "library-restore-bindings.staged";
    public const string CommitRecordTempFileName = "library-restore-commit.tmp";
    public const string CommitRecordFileName = "library-restore-commit.json";

    private static readonly JsonSerializerOptions RecordJsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    private sealed record CommitEntry(string StagedFile, string TargetFile, string Sha256);
    private sealed record CommitRecord(int Version, IReadOnlyList<CommitEntry> Entries);

    /// <summary>Whether a commit record is in place: a restore is decided and its renames are not all done.</summary>
    public static bool IsPending(string directory) => File.Exists(Path.Combine(directory, CommitRecordFileName));

    /// <summary>
    /// Runs steps 1-4 of rule 28. Before <c>commit-record-renamed</c>, any failure cleans up staged files and leaves
    /// both stores untouched; at or after <c>commit-record-renamed</c>, <see cref="Recover"/> finishes moving
    /// every staged file into place. An earlier pending commit is finished first, and nothing is staged while it cannot
    /// be: <see cref="LibraryRestorePendingException"/>.
    /// </summary>
    public static async Task CommitAsync(
        string directory,
        byte[] catalogBytes,
        byte[] bindingsBytes,
        Action<string>? afterStep = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(catalogBytes);
        ArgumentNullException.ThrowIfNull(bindingsBytes);

        Directory.CreateDirectory(directory);
        var stagedCatalogPath = Path.Combine(directory, StagedCatalogFileName);
        var stagedBindingsPath = Path.Combine(directory, StagedBindingsFileName);
        var commitTempPath = Path.Combine(directory, CommitRecordTempFileName);
        var commitPath = Path.Combine(directory, CommitRecordFileName);
        var targetCatalogPath = Path.Combine(directory, CatalogStateFileName);
        var targetBindingsPath = Path.Combine(directory, TvScheduleStore.BindingsFileName);

        // A record still in place names the staged files the writes below would overwrite; recovery would then fail its
        // hash check at every start.
        Recover(directory);
        if (IsPending(directory))
        {
            throw new LibraryRestorePendingException();
        }

        var committed = false;
        try
        {
            await WriteDurableFileAsync(stagedCatalogPath, catalogBytes, cancellationToken).ConfigureAwait(false);
            afterStep?.Invoke("library-staged");

            await WriteDurableFileAsync(stagedBindingsPath, bindingsBytes, cancellationToken).ConfigureAwait(false);
            afterStep?.Invoke("schedule-staged");

            var catalogHash = await VerifyStagedFileAsync(stagedCatalogPath, catalogBytes, cancellationToken).ConfigureAwait(false);
            var bindingsHash = await VerifyStagedFileAsync(stagedBindingsPath, bindingsBytes, cancellationToken).ConfigureAwait(false);
            afterStep?.Invoke("staged-files-verified");

            var record = new CommitRecord(
                Version: 1,
                Entries:
                [
                    new CommitEntry(StagedCatalogFileName, CatalogStateFileName, catalogHash),
                    new CommitEntry(StagedBindingsFileName, TvScheduleStore.BindingsFileName, bindingsHash)
                ]);
            var recordBytes = JsonSerializer.SerializeToUtf8Bytes(record, RecordJsonOptions);
            await WriteDurableFileAsync(commitTempPath, recordBytes, cancellationToken).ConfigureAwait(false);
            afterStep?.Invoke("commit-record-written-beside");

            // Rule 28 step 2: renaming the commit record into place is the atomic commit point.
            File.Move(commitTempPath, commitPath, overwrite: true);
            committed = true;
            afterStep?.Invoke("commit-record-renamed");

            File.Move(stagedCatalogPath, targetCatalogPath, overwrite: true);
            afterStep?.Invoke("library-renamed");

            File.Move(stagedBindingsPath, targetBindingsPath, overwrite: true);
            afterStep?.Invoke("schedule-renamed");

            File.Delete(commitPath);
            afterStep?.Invoke("commit-record-deleted");
        }
        catch
        {
            if (!committed)
            {
                TryDelete(commitTempPath);
                TryDelete(stagedCatalogPath);
                TryDelete(stagedBindingsPath);
            }

            throw;
        }
    }

    /// <summary>
    /// Rule 28 startup recovery. Runs before any store is read for use or written. Idempotent and safe to repeat even
    /// when interrupted mid-recovery.
    /// </summary>
    public static LibraryRestoreRecoveryStatus Recover(string directory, Action<int>? afterRecoveryAct = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Directory.Exists(directory))
        {
            return LibraryRestoreRecoveryStatus.None;
        }

        var stagedCatalogPath = Path.Combine(directory, StagedCatalogFileName);
        var stagedBindingsPath = Path.Combine(directory, StagedBindingsFileName);
        var commitTempPath = Path.Combine(directory, CommitRecordTempFileName);
        var commitPath = Path.Combine(directory, CommitRecordFileName);

        try
        {
            if (!File.Exists(commitPath))
            {
                var cleaned = false;
                var actIndex = 0;
                foreach (var leftover in new[] { commitTempPath, stagedCatalogPath, stagedBindingsPath })
                {
                    if (File.Exists(leftover))
                    {
                        File.Delete(leftover);
                        cleaned = true;
                    }

                    actIndex++;
                    afterRecoveryAct?.Invoke(actIndex);
                }

                return cleaned
                    ? LibraryRestoreRecoveryStatus.CleanedIncompleteStaging
                    : LibraryRestoreRecoveryStatus.None;
            }

            var recordBytes = File.ReadAllBytes(commitPath);
            var record = JsonSerializer.Deserialize<CommitRecord>(recordBytes, RecordJsonOptions);
            if (record is not { Version: 1, Entries.Count: > 0 })
            {
                return LibraryRestoreRecoveryStatus.Failed;
            }

            var step = 0;
            foreach (var entry in record.Entries)
            {
                if (!IsSafePrivateFileName(entry.StagedFile) || !IsSafePrivateFileName(entry.TargetFile))
                {
                    return LibraryRestoreRecoveryStatus.Failed;
                }

                var stagedPath = Path.Combine(directory, entry.StagedFile);
                var targetPath = Path.Combine(directory, entry.TargetFile);
                if (File.Exists(stagedPath))
                {
                    var actualHash = ComputeSha256Hex(File.ReadAllBytes(stagedPath));
                    if (!string.Equals(actualHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        return LibraryRestoreRecoveryStatus.Failed;
                    }

                    File.Move(stagedPath, targetPath, overwrite: true);
                }
                else if (!File.Exists(targetPath))
                {
                    return LibraryRestoreRecoveryStatus.Failed;
                }

                step++;
                afterRecoveryAct?.Invoke(step);
            }

            File.Delete(commitPath);
            TryDelete(commitTempPath);
            step++;
            afterRecoveryAct?.Invoke(step);
            return LibraryRestoreRecoveryStatus.CompletedCommittedRestore;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return LibraryRestoreRecoveryStatus.Failed;
        }
    }

    private static async Task WriteDurableFileAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.WriteThrough | FileOptions.Asynchronous);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static async Task<string> VerifyStagedFileAsync(
        string stagedPath,
        byte[] expectedBytes,
        CancellationToken cancellationToken)
    {
        var readBack = await File.ReadAllBytesAsync(stagedPath, cancellationToken).ConfigureAwait(false);
        if (!readBack.AsSpan().SequenceEqual(expectedBytes))
        {
            throw new IOException("Staged library restore file failed read-back verification.");
        }

        return ComputeSha256Hex(readBack);
    }

    private static string ComputeSha256Hex(byte[] bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static bool IsSafePrivateFileName(string? fileName) =>
        !string.IsNullOrWhiteSpace(fileName) &&
        string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal) &&
        !fileName.Contains("..", StringComparison.Ordinal);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of incomplete staging.
        }
    }
}
