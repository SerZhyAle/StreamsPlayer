using System.Globalization;
using System.Text;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0336: verifies DIAGNOSTIC-REPORT 0.16 invariants 1, 3, and 4 in Core - pre-send archive manifest
/// (filename, byte size, included/truncated/omitted/unreadable inventory, redacted preview), temporary archive
/// cancellation discard vs persistent promotion, MAPI classification, and mail-handler-checked fallback ladder.
/// </summary>
public sealed class DiagnosticHandoffTests
{
    private static readonly DateTimeOffset Stamp = new(2026, 12, 4, 2, 15, 0, TimeSpan.Zero);

    [Fact]
    public void BuildForReview_ReportsIncludedTruncatedOmittedAndUnreadableEntries()
    {
        RunInTempDirectory(directory =>
        {
            var stateDir = Path.Combine(directory, "state");
            var stagingDir = Path.Combine(directory, "staging");
            Directory.CreateDirectory(stateDir);

            // Included log with a secret that must be redacted before preview
            File.WriteAllText(
                Path.Combine(stateDir, DiagnosticLogFiles.CurrentLogName),
                "2026-12-04T02:00:00Z [Diag] PLAYER OPEN | url=rtsp://user:secret@host/live\r\n");

            // Truncated/compacted log
            File.WriteAllText(
                Path.Combine(stateDir, "Session-20261204-0100.log"),
                "head\r\n2026-12-04T01:00:00Z [Diag] LOG COMPACTED | dropped_middle_bytes=120 | kept_head_bytes=4 | kept_tail_bytes=4\r\ntail\r\n");

            // Oversized untrusted log -> omitted
            var oversizedPath = Path.Combine(stateDir, "Session-20261203-2300.log");
            using (var stream = new FileStream(oversizedPath, FileMode.Create, FileAccess.Write))
            {
                stream.SetLength(DiagnosticArchiveBuilder.MaxLogBytes + 1024);
            }

            // Locked log -> unreadable
            var lockedPath = Path.Combine(stateDir, "Session-20261203-2200.log");
            File.WriteAllText(lockedPath, "locked log");
            using var exclusiveLock = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var package = DiagnosticArchiveBuilder.BuildForReview(stateDir, stagingDir, "app_version=26.1204.0000\r\n", Stamp);

            Assert.True(File.Exists(package.ArchivePath));
            Assert.Equal("StreamsPlayer-logs-20261204-021500.zip", package.FileName);
            Assert.Equal(new FileInfo(package.ArchivePath).Length, package.ByteSize);
            Assert.True(package.ByteSize > 0);

            var byName = package.Entries.ToDictionary(entry => entry.Name, StringComparer.Ordinal);
            Assert.Equal(DiagnosticArchiveEntryStatus.Included, byName[DiagnosticLogFiles.CurrentLogName].Status);
            Assert.Equal(DiagnosticArchiveEntryStatus.Truncated, byName["Session-20261204-0100.log"].Status);
            Assert.Equal(DiagnosticArchiveEntryStatus.Omitted, byName["Session-20261203-2300.log"].Status);
            Assert.Equal("oversized_untrusted", byName["Session-20261203-2300.log"].Reason);
            Assert.Equal(DiagnosticArchiveEntryStatus.Unreadable, byName["Session-20261203-2200.log"].Status);
            Assert.Equal(DiagnosticArchiveEntryStatus.Included, byName[DiagnosticArchiveBuilder.SummaryEntryName].Status);

            var preview = DiagnosticArchiveInspector.ReadEntryPreview(package.ArchivePath, DiagnosticLogFiles.CurrentLogName);
            Assert.False(preview.Truncated);
            Assert.DoesNotContain("user:secret", preview.Text, StringComparison.Ordinal);
            Assert.Contains("rtsp://host/live", preview.Text, StringComparison.Ordinal);

            var omittedPreview = DiagnosticArchiveInspector.ReadEntryPreview(package.ArchivePath, "Session-20261203-2300.log");
            Assert.StartsWith("[Diag] LOG OMITTED | reason=oversized_untrusted | source_bytes=", omittedPreview.Text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void ReadEntryPreview_CapsLargeEntriesAndMarksTruncated()
    {
        RunInTempDirectory(directory =>
        {
            var stateDir = Path.Combine(directory, "state");
            var stagingDir = Path.Combine(directory, "staging");
            Directory.CreateDirectory(stateDir);
            File.WriteAllText(Path.Combine(stateDir, DiagnosticLogFiles.CurrentLogName), new string('a', 500));

            var package = DiagnosticArchiveBuilder.BuildForReview(stateDir, stagingDir, "summary\r\n", Stamp);
            var preview = DiagnosticArchiveInspector.ReadEntryPreview(package.ArchivePath, DiagnosticLogFiles.CurrentLogName, maxCharacters: 120);

            Assert.True(preview.Truncated);
            Assert.Equal(120, preview.ShownCharacters);
            Assert.Equal(120, preview.Text.Length);
        });
    }

    [Fact]
    public void TryDiscardTemporaryArchive_DeletesStagedCopyWithoutTouchingSavedFiles()
    {
        RunInTempDirectory(directory =>
        {
            var stateDir = Path.Combine(directory, "state");
            var stagingDir = Path.Combine(directory, "staging");
            var outputDir = Path.Combine(directory, "saved");
            Directory.CreateDirectory(stateDir);
            Directory.CreateDirectory(outputDir);

            File.WriteAllText(Path.Combine(stateDir, DiagnosticLogFiles.CurrentLogName), "session");
            var existingSaved = Path.Combine(outputDir, "StreamsPlayer-logs-20261204-021500.zip");
            File.WriteAllText(existingSaved, "keep-existing");

            var package = DiagnosticArchiveBuilder.BuildForReview(stateDir, stagingDir, "summary\r\n", Stamp);
            Assert.True(File.Exists(package.ArchivePath));

            Assert.True(DiagnosticArchiveBuilder.TryDiscardTemporaryArchive(package.ArchivePath));
            Assert.False(File.Exists(package.ArchivePath));
            Assert.Equal("keep-existing", File.ReadAllText(existingSaved));
            Assert.True(DiagnosticArchiveBuilder.TryDiscardTemporaryArchive(package.ArchivePath));
        });
    }

    [Fact]
    public void PromoteToOutputFolder_CreatesUniqueArchiveAndPreservesExistingSavedFiles()
    {
        RunInTempDirectory(directory =>
        {
            var stateDir = Path.Combine(directory, "state");
            var stagingDir = Path.Combine(directory, "staging");
            var outputDir = Path.Combine(directory, "saved");
            Directory.CreateDirectory(stateDir);
            Directory.CreateDirectory(outputDir);

            File.WriteAllText(Path.Combine(stateDir, DiagnosticLogFiles.CurrentLogName), "session");
            var existingSaved = Path.Combine(outputDir, "StreamsPlayer-logs-20261204-021500.zip");
            File.WriteAllText(existingSaved, "keep-existing");

            var package = DiagnosticArchiveBuilder.BuildForReview(stateDir, stagingDir, "summary\r\n", Stamp);
            var promoted = DiagnosticArchiveBuilder.PromoteToOutputFolder(package.ArchivePath, outputDir, Stamp);

            Assert.False(File.Exists(package.ArchivePath));
            Assert.True(File.Exists(promoted));
            Assert.NotEqual(existingSaved, promoted);
            Assert.EndsWith("StreamsPlayer-logs-20261204-021500-2.zip", promoted, StringComparison.Ordinal);
            Assert.Equal("keep-existing", File.ReadAllText(existingSaved));
        });
    }

    [Fact]
    public void BuildForReview_PrunesStaleStagedArchivesAndTempFilesOnly()
    {
        RunInTempDirectory(directory =>
        {
            var stateDir = Path.Combine(directory, "state");
            var stagingDir = Path.Combine(directory, "staging");
            Directory.CreateDirectory(stateDir);
            Directory.CreateDirectory(stagingDir);
            File.WriteAllText(Path.Combine(stateDir, DiagnosticLogFiles.CurrentLogName), "session");

            var staleUtc = Stamp.UtcDateTime - DiagnosticArchiveBuilder.StaleStagingRetention - TimeSpan.FromMinutes(1);
            var recentUtc = Stamp.UtcDateTime - TimeSpan.FromHours(1);

            var staleArchive = Path.Combine(stagingDir, $"{DiagnosticArchiveBuilder.ArchivePrefix}20261201-000000.zip");
            var staleTemp = Path.Combine(stagingDir, $".{DiagnosticArchiveBuilder.ArchivePrefix}old.tmp");
            var lockedStaleArchive = Path.Combine(stagingDir, $"{DiagnosticArchiveBuilder.ArchivePrefix}20261201-000001.zip");
            var recentArchive = Path.Combine(stagingDir, $"{DiagnosticArchiveBuilder.ArchivePrefix}20261204-011500.zip");
            var unrelatedOld = Path.Combine(stagingDir, "keep-me.txt");

            File.WriteAllText(staleArchive, "stale zip");
            File.WriteAllText(staleTemp, "stale tmp");
            File.WriteAllText(lockedStaleArchive, "locked stale zip");
            File.WriteAllText(recentArchive, "recent zip");
            File.WriteAllText(unrelatedOld, "unrelated");

            File.SetLastWriteTimeUtc(staleArchive, staleUtc);
            File.SetLastWriteTimeUtc(staleTemp, staleUtc);
            File.SetLastWriteTimeUtc(lockedStaleArchive, staleUtc);
            File.SetLastWriteTimeUtc(recentArchive, recentUtc);
            File.SetLastWriteTimeUtc(unrelatedOld, staleUtc);

            using var lockedHandle = new FileStream(lockedStaleArchive, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var package = DiagnosticArchiveBuilder.BuildForReview(stateDir, stagingDir, "summary\r\n", Stamp);

            Assert.True(File.Exists(package.ArchivePath));
            Assert.False(File.Exists(staleArchive));
            Assert.False(File.Exists(staleTemp));
            Assert.True(File.Exists(lockedStaleArchive));
            Assert.True(File.Exists(recentArchive));
            Assert.True(File.Exists(unrelatedOld));
        });
    }

    [Theory]
    [InlineData(0, NativeMailOutcome.Sent)]
    [InlineData(1, NativeMailOutcome.Cancelled)]
    [InlineData(2, NativeMailOutcome.Unavailable)]
    [InlineData(26, NativeMailOutcome.Unavailable)]
    public void ClassifyMapiResult_DistinguishesSentCancelledAndUnavailable(int returnCode, NativeMailOutcome expected) =>
        Assert.Equal(expected, DiagnosticMailHandoff.ClassifyMapiResult(returnCode));

    [Theory]
    [InlineData(false, NativeMailOutcome.Sent, true, DiagnosticHandoffAction.DiscardedOnCancel)]
    [InlineData(false, NativeMailOutcome.Unavailable, false, DiagnosticHandoffAction.DiscardedOnCancel)]
    [InlineData(true, NativeMailOutcome.Sent, false, DiagnosticHandoffAction.Completed)]
    [InlineData(true, NativeMailOutcome.Cancelled, true, DiagnosticHandoffAction.DiscardedOnCancel)]
    [InlineData(true, NativeMailOutcome.Unavailable, true, DiagnosticHandoffAction.FallbackWithMailto)]
    [InlineData(true, NativeMailOutcome.Unavailable, false, DiagnosticHandoffAction.FallbackPathOnly)]
    public void DecideAfterReview_FollowsDiagnosticReport016Ladder(
        bool confirmed,
        NativeMailOutcome nativeOutcome,
        bool mailHandlerRegistered,
        DiagnosticHandoffAction expected) =>
        Assert.Equal(expected, DiagnosticMailHandoff.DecideAfterReview(confirmed, nativeOutcome, mailHandlerRegistered));

    [Fact]
    public void IsMailHandlerRegistered_RecognizesAnyValidSourceAndRejectsStaleCommands()
    {
        Assert.True(DiagnosticMailHandoff.IsMailHandlerRegistered("AppXMailHandler", null, null, null, _ => false));
        Assert.True(DiagnosticMailHandoff.IsMailHandlerRegistered(null, @"C:\Mail\client.exe", null, null, path => path == @"C:\Mail\client.exe"));
        Assert.True(DiagnosticMailHandoff.IsMailHandlerRegistered(null, null, "\"C:\\Mail\\client.exe\" -compose %1", null, path => path == @"C:\Mail\client.exe"));
        Assert.True(DiagnosticMailHandoff.IsMailHandlerRegistered(null, null, null, ["Mozilla Thunderbird"], _ => false));

        // Stale registration pointing at a removed executable must not authorize a blind mailto launch.
        Assert.False(DiagnosticMailHandoff.IsMailHandlerRegistered(null, @"C:\Removed\mail.exe", "\"C:\\Removed\\mail.exe\" %1", [], _ => false));
        Assert.False(DiagnosticMailHandoff.IsMailHandlerRegistered("   ", " ", null, [""], _ => false));
    }

    [Fact]
    public void FormatByteSize_AlwaysIncludesExactBytes()
    {
        var culture = CultureInfo.InvariantCulture;
        Assert.Equal("512 B", DiagnosticArchiveInspector.FormatByteSize(512, culture));
        Assert.Equal("1.5 KB (1,536 B)", DiagnosticArchiveInspector.FormatByteSize(1536, culture));
        Assert.Equal("2.00 MB (2,097,152 B)", DiagnosticArchiveInspector.FormatByteSize(2 * 1024 * 1024, culture));
    }

    private static void RunInTempDirectory(Action<string> test)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"StreamsPlayer.DiagHandoff.{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            test(directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
