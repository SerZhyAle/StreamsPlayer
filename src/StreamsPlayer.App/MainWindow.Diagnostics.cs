using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0040: the user-initiated log report, and the audio side of the playback-quality trace.
/// </summary>
/// <remarks>
/// The video path reports its own session summary from <see cref="PlayerWindow"/>. Audio plays inside
/// this window, so its accounting lives here: one summary per station session, in the same field shape,
/// minus the stall fields - the audio stall watchdog (SP-0169) recovers a stream that stopped delivering, but
/// it reads no buffer level and counts no stalls in the summary, so "it stuttered for four seconds" is not
/// knowable for audio and must not be implied.
/// </remarks>
public partial class MainWindow
{
    /// <summary>
    /// DIAGNOSTIC-REPORT 0.16 send-logs flow: stages a redacted archive, shows pre-send review before any
    /// mail client opens, tries Simple MAPI with attachment modal to the host window first, discards the
    /// temporary archive on review or composer cancel, and falls back to clipboard file copy + Explorer
    /// reveal + handler-checked <c>mailto:</c> (skipping blind <c>mailto:</c> when no handler exists).
    /// </summary>
    private async Task SendLogsToAuthorAsync(Window owner)
    {
        if (DiagnosticLogFiles.ExistingLogs(_dataDirectory).Count == 0)
        {
            // Only reachable when local storage denied the log itself; without this the user would get an
            // archive holding nothing but the summary and no hint that the interesting half is missing.
            MessageBox.Show(owner, LocalizationService.Get("SendLogsNoLogs"), LocalizationService.Get("SendLogs"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var utcNow = DateTimeOffset.UtcNow;
        var environment = DiagnosticEnvironmentSummary.From(
            _state,
            ProductInfo.Version,
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString(),
            utcNow);
        var audioDevice = string.IsNullOrWhiteSpace(_state.AudioOutputDevice) ? "default" : "custom";
        var audioChannelMode = _state.AudioChannelMode.ToString();

        var stagingFolder = Path.Combine(Path.GetTempPath(), "StreamsPlayer", "log-reports");
        DiagnosticArchivePackage package;
        try
        {
            package = await Task.Run(() =>
            {
                var summary = DiagnosticEnvironmentSummary.Render(
                    environment with { Extras = HostFacts(audioDevice, audioChannelMode, utcNow) });
                return DiagnosticArchiveBuilder.BuildForReview(_dataDirectory, stagingFolder, summary, utcNow);
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _log.Event("LOG REPORT", "ok=false", $"err={exception.GetType().Name}", $"msg={exception.Message}");
            MessageBox.Show(owner, LocalizationService.Format("SendLogsFailed", stagingFolder, LocalizationService.Get("FailureCauseStorage")),
                LocalizationService.Get("SendLogs"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var keepStagedArchive = false;
        try
        {
            var review = new LogArchiveReviewWindow(package) { Owner = owner };
            if (review.ShowDialog() != true)
            {
                DiagnosticArchiveBuilder.TryDiscardTemporaryArchive(package.ArchivePath);
                _log.Event("LOG REPORT", "outcome=review_cancelled", $"file={package.FileName}");
                return;
            }

            var subject = LocalizationService.Format("SendLogsSubject", ProductInfo.Version);
            var mapiBody = LocalizationService.Get("SendLogsMapiBody");
            var ownerHandle = new WindowInteropHelper(owner).Handle;
            var wasTopmost = owner.Topmost;
            NativeMailOutcome nativeOutcome;
            if (wasTopmost)
            {
                owner.Topmost = false;
            }

            // The composer is modal to this window alone; the players and the catalog go on working behind it.
            owner.IsEnabled = false;
            try
            {
                nativeOutcome = await LogReportMailer.SendViaSimpleMapiAsync(
                    ProductInfo.AuthorEmail,
                    package.ArchivePath,
                    subject,
                    mapiBody,
                    ownerHandle);
            }
            finally
            {
                owner.IsEnabled = true;
                if (wasTopmost)
                {
                    owner.Topmost = true;
                }
            }

            var hasMailHandler = nativeOutcome == NativeMailOutcome.Unavailable && LogReportMailer.HasMailHandler();
            var action = DiagnosticMailHandoff.DecideAfterReview(confirmed: true, nativeOutcome, hasMailHandler);

            switch (action)
            {
                case DiagnosticHandoffAction.Completed:
                    // Keep the staged file for any async MAPI client to finish reading; BuildForReview sweeps
                    // archives older than StaleStagingRetention on the next run.
                    keepStagedArchive = true;
                    _log.Event("LOG REPORT", "ok=true", "channel=mapi", $"bytes={package.ByteSize}", $"file={package.FileName}");
                    return;

                case DiagnosticHandoffAction.DiscardedOnCancel:
                    DiagnosticArchiveBuilder.TryDiscardTemporaryArchive(package.ArchivePath);
                    _log.Event("LOG REPORT", "outcome=composer_cancelled", $"file={package.FileName}");
                    return;

                case DiagnosticHandoffAction.FallbackWithMailto:
                case DiagnosticHandoffAction.FallbackPathOnly:
                    var outputFolder = string.IsNullOrWhiteSpace(_state.FrameFolder)
                        ? CaptureFolders.Downloads()
                        : _state.FrameFolder.Trim();
                    string finalPath;
                    try
                    {
                        finalPath = DiagnosticArchiveBuilder.PromoteToOutputFolder(package.ArchivePath, outputFolder, DateTimeOffset.UtcNow);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
                    {
                        // Keep the reviewed staged copy rather than losing it if the preferred save folder is unavailable.
                        _log.Event("LOG REPORT", "promote=false", $"err={exception.GetType().Name}", $"msg={exception.Message}");
                        finalPath = package.ArchivePath;
                        keepStagedArchive = true;
                    }

                    var copied = LogReportMailer.CopyFileToClipboard(finalPath);
                    var revealed = LogReportMailer.RevealFile(finalPath);

                    var composed = false;
                    if (action == DiagnosticHandoffAction.FallbackWithMailto)
                    {
                        var mailPath = DiagnosticArchiveBuilder.DescribePathForMail(
                            finalPath, DiagnosticPathRedactor.ForCurrentUser(_dataDirectory));
                        composed = LogReportMailer.Compose(
                            ProductInfo.AuthorEmail,
                            subject,
                            LocalizationService.Format("SendLogsBody", mailPath));
                    }

                    _log.Event(
                        "LOG REPORT",
                        "ok=true",
                        $"channel={(composed ? "mailto_fallback" : "path_only")}",
                        $"copied={copied}",
                        $"revealed={revealed}",
                        $"bytes={package.ByteSize}",
                        $"file={Path.GetFileName(finalPath)}");
                    new LogArchiveReadyWindow(finalPath, mailClientOpened: composed) { Owner = owner }.ShowDialog();
                    return;
            }
        }
        finally
        {
            if (!keepStagedArchive)
            {
                DiagnosticArchiveBuilder.TryDiscardTemporaryArchive(package.ArchivePath);
            }
        }
    }

    /// <summary>
    /// What the log reader otherwise has to ask: which media engine build played, whether the output device was
    /// the user's own choice, and whether traffic goes through a proxy. Shape only - never a device name or a
    /// proxy address, because the summary is mailed to a person (SP-0040 criterion 3).
    /// </summary>
    private static List<KeyValuePair<string, string>> HostFacts(
        string audioDevice,
        string audioChannelMode,
        DateTimeOffset utcNow) =>
    [
        new("runtime", RuntimeInformation.FrameworkDescription),
        new("libvlc_version", Probe(() => StandardAudioPlayback.SharedLibVlcInstance.Version)),
        new("audio_device", audioDevice),
        new("audio_channel_mode", audioChannelMode),
        new("system_proxy", Probe(() =>
        {
            if (!LaunchableAddress.TryParse("http://example.invalid/", out var probe))
            {
                return "none";
            }

            return System.Net.Http.HttpClient.DefaultProxy.GetProxy(probe) is { } via && via != probe ? "configured" : "none";
        })),
        new("utc_offset", TimeZoneInfo.Local.GetUtcOffset(utcNow).ToString())
    ];

    // A fact that cannot be read is stated as unreadable; it must never cost the user the whole report.
    private static string Probe(Func<string?> read)
    {
        try
        {
            return read() ?? "unknown";
        }
        catch (Exception exception)
        {
            return $"unreadable_{exception.GetType().Name}";
        }
    }

    /// <summary>
    /// SP-0067: opens a measurement of one catalog-list operation. Pair it with
    /// <see cref="CatalogPerf"/>, which stamps the elapsed milliseconds and writes the record.
    /// </summary>
    /// <remarks>
    /// A start/stop pair rather than the <c>IDisposable</c> the tactical plan sketched. Two of the four
    /// measured paths only know their interesting field at the end - <c>shown=</c> for the filter,
    /// <c>reused=</c> for the re-chunk - and a <c>using var</c> local is read-only, so calling a mutating
    /// method on a struct measurement would silently record the field into a defensive copy. A class
    /// would fix that by allocating on a path that runs per scroll event, which is what this measures.
    /// <see cref="Stopwatch.GetTimestamp"/> keeps the open side free of allocation either way.
    /// </remarks>
    private static long BeginCatalogPerf() => Stopwatch.GetTimestamp();

    /// <summary>
    /// Closes a measurement opened by <see cref="BeginCatalogPerf"/>. Every caller must reach this on
    /// each exit path; an early <c>return</c> that skips it drops the sample rather than reporting zero.
    /// </summary>
    private void CatalogPerf(string operation, long startedAt, params string[] fields) =>
        _log.Event("CATALOG PERF",
            [$"op={operation}", .. fields, $"ms={Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds:F1}"]);

    private readonly Stopwatch _audioSessionClock = new();
    private string? _audioSessionUrl;
    private int _audioLegCount;
    private int _audioReconnectCount;
    private long _audioFirstLiveMs = -1;
    private string _audioSessionOutcome = "closed";
    private string _audioLastReason = "none";
    private string _audioLastHttp = "n/a";
    private string _audioLastReach = "n/a";

    private void BeginAudioSession(StreamChannel channel)
    {
        _audioSessionUrl = channel.Url;
        _audioLegCount = 1;
        _audioReconnectCount = 0;
        _audioFirstLiveMs = -1;
        _audioSessionOutcome = "closed";
        _audioLastReason = "none";
        _audioLastHttp = "n/a";
        _audioLastReach = "n/a";
        _audioSessionClock.Restart();
    }

    private void NoteAudioReconnectLeg()
    {
        _audioLegCount++;
        _audioReconnectCount++;
    }

    private void NoteAudioLive()
    {
        if (_audioFirstLiveMs < 0)
        {
            _audioFirstLiveMs = _audioSessionClock.ElapsedMilliseconds;
        }

        _audioSessionOutcome = "live";
    }

    /// <summary>
    /// The last interruption's own words, kept so the one-line session summary says why a session ended without
    /// the reader having to join it to the AUDIO FAIL, AUDIO REACH and AUDIO RECOVER lines around it.
    /// </summary>
    private void NoteAudioFault(string reason, int? httpStatus, PlaybackReachability reachability)
    {
        _audioLastReason = reason;
        _audioLastHttp = httpStatus?.ToString() ?? "n/a";
        _audioLastReach = reachability.ToString();
    }

    private void NoteAudioTerminalFailure() => _audioSessionOutcome = "failed";

    private void EndAudioSession()
    {
        if (_audioSessionUrl is not { } url)
        {
            return; // no station session is open - a stop on an idle player records nothing
        }

        _audioSessionClock.Stop();
        _log.Event("AUDIO SESSION",
            $"session_ms={_audioSessionClock.ElapsedMilliseconds}",
            $"outcome={(_audioSessionOutcome == "closed" && _audioFirstLiveMs < 0 ? "never_live" : _audioSessionOutcome)}",
            $"ttff_ms={_audioFirstLiveMs}",
            $"legs={_audioLegCount}",
            $"reconnects={_audioReconnectCount}",
            $"last_reason={_audioLastReason}",
            $"last_http={_audioLastHttp}",
            $"last_reach={_audioLastReach}",
            $"url={url}");
        _audioSessionUrl = null;
    }
}
