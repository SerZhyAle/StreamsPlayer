using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0026 LibVLC implementation of <see cref="IVideoBackend"/> - the proven default engine.
/// This is a behaviour-preserving extraction of the LibVLC surface that previously lived directly
/// in <see cref="PlayerWindow"/>: the exact option set, per-media caching, snapshot pipeline, track
/// enumeration, live statistics, and the Play/teardown race protection (<see cref="_mediaGate"/>).
/// </summary>
internal sealed class LibVlcVideoBackend : IVideoBackend
{
    // SP-0054: the width of the window inside which LibVLC may compensate input-clock jitter.
    // `--clock-jitter` is a compensation *budget*, not a leniency switch: VLC's own help calls it "the
    // maximal input jitter that is considered valid and can be compensated", and jitter beyond it is
    // left uncompensated - the clock reference is dropped, the audio output fills with silence and the
    // video output discards pictures as "too early". The shipped 0 therefore compensated nothing, which
    // is the opposite of what its comment claimed. In the 2026-08-07 tester log that cost 156 lost clock
    // references, 63 silence fills and 46 early-skipped pictures, and only 20-50 % of decoded frames
    // reached the screen while `lost_pics` stayed at 0. 1000 ms covers every steady-state jitter sample
    // in that log (100-335 ms) while still capping the latency growth VLC's 5000 ms default permits.
    private const int ClockJitterMilliseconds = 1000;
    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _mediaPlayer;
    private readonly LibVLCSharp.WPF.VideoView _videoView;
    private readonly CurrentLog _log;
    // Serializes native Play against Stop/Dispose so a background reconnect can never race teardown.
    private readonly object _mediaGate = new();
    private Media? _media;
    private string _lastUrl = string.Empty;

    // SP-0263 (S3-2): the loopback route of a relay or digest leg is http://127.0.0.1:<port>/<32 hex>, and that path is the
    // leg's own token. The sink's URL redaction only knows userinfo, secret query names and capability paths, so the
    // address that reaches every STATE and THUMB line is masked here, before it is kept.
    private static readonly Regex LoopbackRouteToken = new(
        @"^(?<head>[A-Za-z][A-Za-z0-9+.\-]*://(?:127\.0\.0\.1|\[::1\]|localhost)(?::\d+)?/)[0-9A-Fa-f]{32}(?=[/?#]|$)",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static string LogForm(Uri url) =>
        LoopbackRouteToken.Replace(url.ToString(), "${head}" + CatalogUrlIdentity.RedactedMarker);

    // The output device last sent to the player; empty is the system default a new player starts on. UI thread only.
    private string _outputDevice = string.Empty;
    // Baselines for the per-second rates published by LogStats, reset per open so a reconnect does not report
    // the previous leg's counters as a spike. UI-thread state only: Play runs on a worker for every re-open, so
    // it merely counts the leg (_openedLegs) and LogStats, on the stats tick, notices the new count and resets
    // them itself (SP-0120). Resetting them from Play raced the tick that reads them.
    private long _rateBytes;
    private long _rateDisplayed;
    private long _rateTicks;
    private double _rateSeconds;
    private int _openedLegs;
    private int _statsLeg;
    private double? _lastInKbps;
    private double? _lastDispFps;
    private VideoAspectMode _aspectMode = VideoAspectMode.Default;
    private readonly PlaybackStatsFilter _statsFilter = new();
    // Engine log records arrive on engine threads; the filter is single-threaded, so it gets its own gate.
    // Deliberately not reset per leg: the repetition worth collapsing spans reconnects.
    private readonly EngineLogNoiseFilter _logNoise = new();
    private readonly object _logNoiseGate = new();
    // Written under _mediaGate on the teardown thread, read without it by the audio setters below.
    private volatile bool _disposed;
    // SP-0120: set on the UI thread as the first act of StopAndDisposeAsync. _disposed alone left a window: a
    // UI-thread reading that tested it just before the pool thread took the gate went on to call into a player
    // being freed. Every UI-thread caller runs on the thread that sets this, so once teardown has begun none of
    // them can reach native code - and the worker callers take _mediaGate, where _disposed covers them.
    private volatile bool _released;
    // SP-0121: the recording state and its native calls. Touched only under _mediaGate.
    private readonly LibVlcRecording _recording;
    private readonly string? _recordUnavailableReason;

    public LibVlcVideoBackend(int volume, bool muted, CurrentLog log)
    {
        _log = log;
        LibVLCSharp.Shared.Core.Initialize();
        // avcodec-hw=none is set here, instance-wide, so it pins software decode for every stream this
        // backend ever plays and overrides the per-stream softwareDecode argument of Play. That is
        // deliberate for now - it avoids the GPU surface starvation that caused the original freezes -
        // but it means only FlyleafVideoBackend actually honours that argument. Making the LibVLC path
        // honour it too is a decode-path change and must be measured on its own, not folded into a
        // clock fix (SP-0054).
        // Late frames are still dropped, and that is correct here: the pictures lost in SP-0054's
        // evidence were discarded as *early*, not late, so --no-drop-late-frames cannot address them.
        // The freeze watchdog reconnects if the pipeline fully deadlocks. (--no-ts-trust-pcr was tried
        // and reverted: it removes the clock reference entirely and deadlocks the vout at 0 fps.)
        _recording = new LibVlcRecording(log);
        try
        {
            _libVlc = new LibVLC(
                "--no-video-title-show",
                "--no-osd",
                "--no-snapshot-preview",
                "--rtsp-tcp",
                $"--clock-jitter={ClockJitterMilliseconds}",
                "--avcodec-hw=none",
                $"--input-record-path={_recording.InstanceDirectory}");
            _libVlc.Log += LibVlc_Log;
            _mediaPlayer = new MediaPlayer(_libVlc);
            _mediaPlayer.Volume = Math.Clamp(volume, 0, 100);
            _mediaPlayer.Mute = muted;
            _mediaPlayer.Buffering += MediaPlayer_Buffering;
            _mediaPlayer.EncounteredError += MediaPlayer_EncounteredError;
            _mediaPlayer.Opening += MediaPlayer_Opening;
            _mediaPlayer.Playing += MediaPlayer_Playing;
            _mediaPlayer.Paused += MediaPlayer_Paused;
            _mediaPlayer.Stopped += MediaPlayer_Stopped;
            _mediaPlayer.EndReached += MediaPlayer_EndReached;
            _mediaPlayer.ESAdded += MediaPlayer_TracksChanged;
            _mediaPlayer.ESSelected += MediaPlayer_TracksChanged;
            _mediaPlayer.SnapshotTaken += MediaPlayer_SnapshotTaken;
            _videoView = new LibVLCSharp.WPF.VideoView { MediaPlayer = _mediaPlayer };
            _videoView.SizeChanged += VideoView_SizeChanged;
            // SP-0121: decided before Record is ever offered, from the engine that was actually loaded.
            var probeFailure = LibVlcRecording.Probe(_libVlc.Version);
            _recordUnavailableReason = probeFailure is null ? null : "RecordUnavailableEngine";
            _log.Event("RECORD PROBE", "engine=libvlc", $"ok={probeFailure is null}", $"version={_libVlc.Version}", $"detail={probeFailure ?? "none"}");
        }
        catch (Exception exception)
        {
            // S4-3: no owner exists yet to call StopAndDisposeAsync, so a throw part-way would strand the native
            // engine, its player and the view. What was built is released here, newest first; the original
            // exception is what the caller sees.
            _log.Event("ENGINE CTOR FAILED", [.. FaultLogFields.Of(exception)]);
            ReleaseAfterFailedConstruction();
            throw;
        }
    }

    // Fields not yet assigned when the constructor threw are null at run time, whatever their declared type says.
    private void ReleaseAfterFailedConstruction()
    {
        TryRelease(() => _videoView?.Dispose());
        TryRelease(() => _mediaPlayer?.Dispose());
        TryRelease(() => _libVlc?.Dispose());

        void TryRelease(Action release)
        {
            try
            {
                release();
            }
            catch (Exception exception)
            {
                // A fault in cleanup must not replace the construction failure it is cleaning up after.
                _log.Event("ENGINE CTOR CLEANUP FAULT", [.. FaultLogFields.Of(exception)]);
            }
        }
    }

    public FrameworkElement View => _videoView;

    // VideoView is a ContentControl backed by a foreground overlay window painted above the native
    // VLC surface; its Content is the only WPF layer that stays on top of the video through resizes.
    public void SetOverlay(FrameworkElement? overlay)
    {
        // VideoView moves Content to a private foreground window and resets its own Content to null.
        // Assigning null again does not fire OnContentChanged, so use an empty element to release the
        // previous overlay from that window before another per-leg VideoView adopts it.
        _videoView.Content = overlay ?? new Grid();
    }

    public string EngineName => "libvlc";

    public long PositionMs => IsReleased ? -1 : _mediaPlayer.Time;

    public bool IsPlaying => !IsReleased && _mediaPlayer.State == VLCState.Playing;

    private bool IsReleased => _released || _disposed;

    public int Volume { set => ApplyAudio(player => player.Volume = Math.Clamp(value, 0, 100), "volume"); }

    public bool Mute { set => ApplyAudio(player => player.Mute = value, "mute"); }

    public string? AudioOutputDevice
    {
        set => ApplyAudio(player =>
        {
            // A4-1: the empty id is the system default and must reach an open player too, so a choice back to it
            // is not skipped. Only a change is sent - a fresh backend starts on the default, and re-sending it on
            // every open would touch the output for nothing. A refusal propagates to ApplyAudio's log line and
            // leaves the recorded device unchanged.
            var device = value ?? string.Empty;
            if (device != _outputDevice)
            {
                player.SetOutputDevice(device);
                _outputDevice = device;
            }
        }, "audio-device");
    }

    public AudioChannelMode AudioChannelMode
    {
        set => ApplyAudio(player => player.SetChannel(value.ToLibVlc()), "audio-channel");
    }

    public VideoAspectMode AspectMode
    {
        get => _aspectMode;
        set
        {
            _aspectMode = value;
            ApplyAspectMode();
        }
    }

    // STRWIN-0401 (owner decision 2026-12-14): pinned LibVLC 3.0.23 has no live path back to
    // content-detected Auto without reopening the stream, so deinterlace switching is unavailable
    // here and the engine keeps its existing behavior untouched.
    public bool CanSwitchDeinterlaceLive => false;

    public VideoDeinterlaceMode DeinterlaceMode
    {
        get => VideoDeinterlaceMode.Auto;
        set { }
    }

    private void VideoView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_aspectMode == VideoAspectMode.Fill && !IsReleased)
        {
            ApplyAspectMode();
        }
    }

    private void ApplyAspectMode()
    {
        if (IsReleased)
        {
            return;
        }

        string? ratio = _aspectMode switch
        {
            VideoAspectMode.Ratio16x9 => "16:9",
            VideoAspectMode.Ratio4x3 => "4:3",
            VideoAspectMode.Fill => ViewportAspectRatio(),
            _ => null
        };

        try
        {
            _mediaPlayer.CropGeometry = string.Empty;
            _mediaPlayer.Scale = 0f;
            _mediaPlayer.AspectRatio = ratio;
        }
        catch (Exception ex) when (ex is VLCException or ObjectDisposedException)
        {
            _log.Event("PICTURE SET", "ok=false", $"aspect={_aspectMode}", $"err={ex.Message}", $"url={_lastUrl}");
        }
    }

    private string? ViewportAspectRatio()
    {
        var width = (int)Math.Round(_videoView.ActualWidth);
        var height = (int)Math.Round(_videoView.ActualHeight);
        return width > 0 && height > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{width}:{height}")
            : null;
    }

    // Both setters are driven from the UI thread while teardown may already be running on a worker
    // thread, and a native call on a stopped or disposed MediaPlayer ends the process without a managed
    // exception for the log to carry. An unwritten audio setting is worth far less than the session.
    private void ApplyAudio(Action<MediaPlayer> change, string what)
    {
        if (IsReleased)
        {
            return;
        }

        try
        {
            change(_mediaPlayer);
        }
        catch (VLCException ex)
        {
            _log.Event("AUDIO SET", "ok=false", $"what={what}", $"err={ex.Message}", $"url={_lastUrl}");
        }
        catch (ObjectDisposedException)
        {
            // Raced the teardown that runs off the UI thread; the player is gone and so is the setting.
        }
    }

    // SP-0284: set by the engine's log callback (an engine thread) when its TLS module refuses a certificate, cleared
    // by each Play; read on the thread that raises EncounteredError, which the engine does after logging the refusal.
    private volatile bool _certificateRefused;

    public bool RejectedCertificate => _certificateRefused;

    public event Action<float>? BufferingChanged;
    public event Action? EndReached;
    public event Action? EncounteredError;
    public event Action? TracksChanged;
    public event Action<Guid, BitmapSource>? SnapshotReady;

    public bool Play(Uri url, uint cacheMilliseconds, bool rtspOverTcp, bool softwareDecode, StreamQualityRung? qualityCeiling,
        bool liveBroadcast = false, StreamHttpHeaders? httpHeaders = null)
    {
        lock (_mediaGate)
        {
            if (IsReleased)
            {
                return false; // backend is tearing down; do not touch the (soon) disposed player
            }

            // SP-0121: the open closes the input the recording was writing, so the segment ends here - and is handed
            // to the player rather than dropped with its path (C-03). The player starts the next one once live.
            var endedSegment = _recording.End(null, "reopen");

            _lastUrl = LogForm(url);
            _certificateRefused = false; // the new open's own answer, not the last one's
            var leg = Interlocked.Increment(ref _openedLegs);
            _mediaPlayer.NetworkCaching = cacheMilliseconds;
            // SP-0069: the field takes ownership only once Play has returned. Assigning it first and
            // disposing the previous wrapper afterwards - which is what this did - strands one Media per
            // throwing Play, and on the recovery leg that throw lands inside a Task.Run nobody observes.
            // The previous wrapper is still disposed after Play rather than before it, because the player
            // may be reading from it until the new one takes effect.
            var previous = _media;
            Media? next = null;
            try
            {
                // SP-0246 S4-1: Media created inside try so RaiseInterrupted(endedSegment) runs even if constructor throws.
                next = new Media(_libVlc, url);
                VlcHttpMediaOptions.Apply(next, httpHeaders);
                next.AddOption($":network-caching={cacheMilliseconds}");
                next.AddOption($":live-caching={cacheMilliseconds}");
                _recording.PrepareLeg(next, leg);
                if (rtspOverTcp)
                {
                    next.AddOption(":rtsp-tcp");
                }

                if (softwareDecode)
                {
                    next.AddOption(":avcodec-hw=none");
                }

                // SP-0071: libvlc's adaptive demuxer excludes a rendition whose width *or* height exceeds
                // the limit, so both are set - a source may declare only one of them usefully. Verified
                // against the shipped plugin rather than assumed: adaptive-maxwidth ("Maximum device
                // width") and adaptive-maxheight ("Maximum device height") are both present in
                // VideoLAN.LibVLC.Windows 3.0.23.1's libadaptive_plugin.dll.
                // The representation selector has nothing to fall back to when *every* rendition exceeds
                // the limit, so a ceiling must never be invented from something the stream did not offer -
                // a screen size, for instance. SP-0076's remembered ceiling was a rung of this stream's
                // own ladder when it was recorded, which can go stale; the player, not this method, is
                // where that risk is bounded.
                if (qualityCeiling is { } ceiling)
                {
                    next.AddOption($":adaptive-maxwidth={ceiling.Width}");
                    next.AddOption($":adaptive-maxheight={ceiling.Height}");
                }

                var started = _mediaPlayer.Play(next);
                _media = next;
                previous?.Dispose();
                return started;
            }
            finally
            {
                // Handed over only now: the open above is what closed the file, so the finisher never waits on a
                // file the engine has not yet let go of.
                RaiseInterrupted(endedSegment);
                // Reached with the field still naming `previous` only when Play threw past the assignment.
                if (next is not null && !ReferenceEquals(_media, next))
                {
                    next.Dispose();
                }
            }
        }
    }

    public async Task StopAndDisposeAsync()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        _videoView.SizeChanged -= VideoView_SizeChanged;
        _videoView.MediaPlayer = null; // detach from the WPF VideoView on the UI thread (fast, non-blocking)
        _mediaPlayer.Buffering -= MediaPlayer_Buffering;
        _mediaPlayer.EncounteredError -= MediaPlayer_EncounteredError;
        _mediaPlayer.Opening -= MediaPlayer_Opening;
        _mediaPlayer.Playing -= MediaPlayer_Playing;
        _mediaPlayer.Paused -= MediaPlayer_Paused;
        _mediaPlayer.Stopped -= MediaPlayer_Stopped;
        _mediaPlayer.EndReached -= MediaPlayer_EndReached;
        _mediaPlayer.ESAdded -= MediaPlayer_TracksChanged;
        _mediaPlayer.ESSelected -= MediaPlayer_TracksChanged;
        _mediaPlayer.SnapshotTaken -= MediaPlayer_SnapshotTaken;
        _libVlc.Log -= LibVlc_Log;
        // SP-0134: the engine's log is detached, so no record can follow - whatever count is still owed
        // is written now or never. The burst that preceded a close is usually the one worth reading.
        IReadOnlyList<EngineLogRepeatSummary> owed;
        lock (_logNoiseGate)
        {
            owed = _logNoise.FlushAll();
        }

        WriteRepeatCounts(owed);

        // Stop()/Dispose() block until the native VLC worker threads settle; on a flapping stream that
        // can take seconds and would freeze the shared WPF UI thread. Tear down off the UI thread.
        // _mediaGate serializes this against any in-flight reconnect Play so they never race natively.
        var mediaPlayer = _mediaPlayer;
        var libVlc = _libVlc;
        // SP-0069: staged, because these five releases used to share one unprotected block. The comment
        // above says Stop() can take seconds on a flapping stream - the very case where it is most
        // likely to fault - and a throw there skipped the Media, the MediaPlayer, the LibVLC instance
        // and the VideoView below, leaking a whole native engine with its worker threads and its child
        // HWND. The caller cannot await this task, so the fault was invisible until some later GC.
        await Task.Run(() =>
        {
            lock (_mediaGate)
            {
                _disposed = true;
                // SP-0121: the stop below closes the recording's file; the segment is handed over once it has.
                var endedSegment = _recording.End(null, "teardown");
                ReleaseStage("stop", mediaPlayer.Stop);
                RaiseInterrupted(endedSegment);
                ReleaseStage("media", () =>
                {
                    _media?.Dispose();
                    _media = null;
                });
                ReleaseStage("player", mediaPlayer.Dispose);
                ReleaseStage("engine", libVlc.Dispose);
            }
        });

        // Back on the UI thread (the caller is the UI thread and this await is not configured away).
        // Detaching the player does not release what the view owns: VideoView.Dispose is the only path in
        // LibVLCSharp that destroys the per-view child HWND (VideoHwndHost) and closes the ForegroundWindow
        // overlay. Runs after the native stop so no vout is still rendering into that HWND; Dispose is
        // idempotent and Window.Close on an already-closed overlay is a no-op.
        ReleaseStage("view", _videoView.Dispose);
    }

    public Task StopPlaybackAsync()
    {
        if (IsReleased)
        {
            return Task.CompletedTask;
        }

        // Same reason as teardown: Stop() blocks until the native worker threads settle, which on a source that
        // has stopped answering is exactly the case this is called for. _mediaGate orders it against a Retry's
        // Play and against teardown, so neither can meet a half-stopped player.
        var mediaPlayer = _mediaPlayer;
        return Task.Run(() =>
        {
            lock (_mediaGate)
            {
                if (!_disposed)
                {
                    var endedSegment = _recording.End(null, "stop");
                    ReleaseStage("stop_keep_engine", mediaPlayer.Stop);
                    RaiseInterrupted(endedSegment);
                }
            }
        });
    }

    /// <summary>Run one native release so a fault in it cannot skip the releases that follow.</summary>
    /// <remarks>
    /// SP-0069: the filter is narrow on purpose - a native stop or dispose reports through
    /// <see cref="VLCException"/>, and a doubly-torn-down wrapper through
    /// <see cref="ObjectDisposedException"/>. Anything else is not a teardown failure and must keep
    /// propagating. A failed stage is logged rather than swallowed: the whole point of the staging is
    /// that the next stage still runs, so the record of what did not close is the only trace left.
    /// </remarks>
    private void ReleaseStage(string stage, Action release)
    {
        try
        {
            release();
        }
        catch (Exception ex) when (ex is VLCException or ObjectDisposedException)
        {
            _log.Event("PLAYBACK TEARDOWN", $"stage={stage}", "ok=false", $"err={ex.Message}", $"url={_lastUrl}");
        }
    }

    public bool RequestSnapshot(Guid requestId, int width)
    {
        if (IsReleased)
        {
            return false;
        }

        try
        {
            var path = Path.Combine(Path.GetTempPath(), $"streamsplayer_thumb_{requestId:N}.png");
            var ok = _mediaPlayer.TakeSnapshot(0, path, (uint)width, 0); // aspect preserved; result arrives via SnapshotTaken
            _log.Event("THUMB SNAPSHOT", $"ok={ok}", $"url={_lastUrl}");
            return ok;
        }
        catch (VLCException ex)
        {
            _log.Event("THUMB SNAPSHOT", $"ok=exception", $"err={ex.Message}", $"url={_lastUrl}");
            return false;
        }
    }

    public IReadOnlyList<VideoTrack> AudioTracks => IsReleased ? [] : Describe(_mediaPlayer.AudioTrackDescription);

    public IReadOnlyList<VideoTrack> SubtitleTracks => IsReleased ? [] : Describe(_mediaPlayer.SpuDescription);

    public int SelectedAudioTrackId => IsReleased ? -1 : _mediaPlayer.AudioTrack;

    public int SelectedSubtitleTrackId => IsReleased ? -1 : _mediaPlayer.Spu;

    public void SelectAudioTrack(int id)
    {
        if (!IsReleased)
        {
            _mediaPlayer.SetAudioTrack(id);
        }
    }

    public void SelectSubtitleTrack(int id)
    {
        if (!IsReleased)
        {
            _mediaPlayer.SetSpu(id);
        }
    }

    // The two derived rates carry the diagnosis: in_kbps separates real network starvation from a stream
    // that is arriving fine, and disp_fps says whether the screen is actually getting frames. The totals
    // beside them are kept because they still mean something outside HLS, and because lost_pics/corrupted/
    // discont are what SP-0045's health stripe differences - but see Rate for why they mislead on their own.
    public void LogStats(string tag)
    {
        if (IsReleased)
        {
            return;
        }

        // SP-0134: the stats tick is the clock that notices an engine burst has ended - the filter itself
        // only runs when the engine speaks, and a burst ends precisely when it stops speaking.
        IReadOnlyList<EngineLogRepeatSummary> due;
        lock (_logNoiseGate)
        {
            due = _logNoise.Flush(Stopwatch.GetTimestamp(), Stopwatch.Frequency);
        }

        WriteRepeatCounts(due);

        var leg = Volatile.Read(ref _openedLegs);
        if (leg != _statsLeg)
        {
            _statsLeg = leg;
            _rateBytes = 0;
            _rateDisplayed = 0;
            _rateTicks = 0;
            _rateSeconds = 0;
            _lastInKbps = null;
            _lastDispFps = null;
            _statsFilter.Reset();
        }

        // The Media getter retains the native media on every call and LibVLCSharp has no finalizer, so the
        // wrapper must be disposed here: the stats timer ticks every 2 s and an undisposed wrapper would
        // leave each played media unfreeable for the life of the process.
        using var media = _mediaPlayer.Media;
        if (media is null)
        {
            return;
        }

        var s = media.Statistics;
        OpenRateInterval();
        var inKbps = Rate(ref _rateBytes, (long)s.DemuxReadBytes, 8d / 1000d);
        var dispFps = Rate(ref _rateDisplayed, (long)s.DisplayedPictures, 1d);
        _lastInKbps = inKbps;
        _lastDispFps = dispFps;

        if (!_statsFilter.ShouldLog(
            tag,
            s.LostPictures,
            s.DemuxCorrupted,
            s.DemuxDiscontinuity,
            inKbps,
            dispFps,
            Stopwatch.GetTimestamp(),
            Stopwatch.Frequency))
        {
            return;
        }

        // SP-0134: every decimal here in the invariant format, so a STATS line reads and greps the same
        // on a machine with a comma decimal separator as on the author's.
        _log.Event(tag,
            $"read_bytes={s.ReadBytes}",
            string.Create(CultureInfo.InvariantCulture, $"in_bitrate={s.InputBitrate:F4}"),
            $"demux_bytes={s.DemuxReadBytes}",
            string.Create(CultureInfo.InvariantCulture, $"demux_bitrate={s.DemuxBitrate:F4}"),
            $"in_kbps={PlaybackStatsFilter.FormatRate(inKbps)}",
            $"decoded_v={s.DecodedVideo}",
            $"displayed={s.DisplayedPictures}",
            $"disp_fps={PlaybackStatsFilter.FormatRate(dispFps)}",
            $"lost_pics={s.LostPictures}",
            $"corrupted={s.DemuxCorrupted}",
            $"discont={s.DemuxDiscontinuity}",
            $"url={_lastUrl}");
    }

    /// <summary>
    /// Differences a monotonic counter against the previous sample and scales it to a per-second rate.
    /// <para>Two counters are published this way, and both exist because the totals beside them mislead.
    /// <c>in_kbps</c>: libvlc fills <c>ReadBytes</c>/<c>InputBitrate</c> from the access module alone,
    /// but the HLS and DASH demuxers fetch segments through their own downloader below that layer, so on
    /// every <c>.m3u8</c> both stay frozen - a 2026-08-07 log held <c>read_bytes=364</c> and
    /// <c>in_bitrate=0</c> across a whole 124 s session, and a local run measured 1.9 Mbps arriving while
    /// <c>in_bitrate</c> still read 0. <c>disp_fps</c>: the rate frames actually reach the screen, which
    /// is the one number a "the stream is jerky" report can be checked against. Do not try to derive that
    /// from <c>decoded_v - displayed</c>: <c>decoded_v</c> ran at almost exactly twice <c>displayed</c>
    /// on a stream measured to be playing smoothly at its full frame rate, so the difference between
    /// those two counters is a counting-semantics artifact, not loss.</para>
    /// <para><paramref name="previous"/> carries the last sample and is updated in place; the shared
    /// timestamp is <see cref="_rateTicks"/>, so every counter published in one <see cref="LogStats"/>
    /// call is differenced over the same interval.</para>
    /// </summary>
    private double? Rate(ref long previous, long current, double scale)
    {
        var previousValue = previous;
        previous = current;
        if (_rateSeconds <= 0 || current < previousValue)
        {
            // No prior sample for this leg, or the counter went backwards because the demux restarted
            // underneath us. Report no rate rather than a fabricated or negative one.
            return null;
        }

        return (current - previousValue) * scale / _rateSeconds;
    }

    /// <summary>
    /// Advances the shared rate interval to now and returns the seconds elapsed since the previous
    /// <see cref="LogStats"/> call, or 0 for the first call of a leg. Called once per sample, before any
    /// <see cref="Rate"/> call, so the counters cannot disagree about the interval they span.
    /// </summary>
    private void OpenRateInterval()
    {
        var ticks = Stopwatch.GetTimestamp();
        _rateSeconds = _rateTicks == 0 ? 0 : (ticks - _rateTicks) / (double)Stopwatch.Frequency;
        _rateTicks = ticks;
    }

    // SP-0045: the same three counters LogStats prints, as numbers the health rule can difference.
    // Same Media-wrapper discipline as LogStats - the getter retains the native media on every call,
    // and this runs on the same 2 s tick, so an undisposed wrapper would leak a media per sample.
    public DecoderLossCounters? ReadLossCounters()
    {
        if (IsReleased)
        {
            return null;
        }

        using var media = _mediaPlayer.Media;
        if (media is null)
        {
            return null;
        }

        var s = media.Statistics;
        return new DecoderLossCounters(s.LostPictures, s.DemuxCorrupted, s.DemuxDiscontinuity);
    }

    // SP-0070: the two counters the freeze rule differences, from the same statistics LogStats prints and
    // under the same Media-wrapper discipline - the getter retains the native media on every call, and
    // this runs on the watchdog's 3 s tick, so an undisposed wrapper would leak a media per sample.
    // DemuxReadBytes, not ReadBytes: as documented on Rate above, libvlc fills the access-side counter
    // only, and the HLS/DASH demuxers fetch their segments below it - so ReadBytes sits frozen for a
    // whole healthy .m3u8 session and would read as "no data arriving" on every adaptive stream.
    public PlaybackProgressCounters? ReadProgressCounters()
    {
        if (IsReleased)
        {
            return null;
        }

        using var media = _mediaPlayer.Media;
        if (media is null)
        {
            return null;
        }

        var s = media.Statistics;
        return new PlaybackProgressCounters(s.DisplayedPictures, (long)s.DemuxReadBytes);
    }

    // SP-0096: both byte counters summed, under the same Media-wrapper discipline as everything above.
    // ReadBytes is included here precisely because it is excluded from ReadProgressCounters: it is the
    // only counter that moves while an HLS stream is still fetching its playlists, which is the window
    // the open budget judges. Summing them is safe for that question - the budget only ever tests the
    // total against zero, never differences it - and no other caller may read it as a rate.
    public long? ReadReceivedBytes()
    {
        if (IsReleased)
        {
            return null;
        }

        using var media = _mediaPlayer.Media;
        if (media is null)
        {
            return null;
        }

        var s = media.Statistics;
        return (long)s.ReadBytes + (long)s.DemuxReadBytes;
    }

    // Same Media-wrapper discipline as LogStats: the getter retains the native media on every call.
    public StreamTransmission? DescribeTransmission()
    {
        if (IsReleased)
        {
            return null;
        }

        using var media = _mediaPlayer.Media;
        return media is null ? null : StreamTransmissionProbe.Read(media);
    }

    // SP-0073: the same Media-wrapper discipline as LogStats - the getter retains the native media on
    // every call, and this runs on the two-second stats tick, so an undisposed wrapper would leak one
    // media per sample.
    //
    // NowPlaying only, deliberately. libvlc also carries MetadataType.Title, but on an HTTP source that
    // is routinely the URL or its last path segment, so consulting it as a fallback would put a link
    // under the channel name and read as a defect. NowPlaying is the field that means "what is on air":
    // libvlc fills it from ICY StreamTitle on a radio stream and from the current programme on a source
    // that announces one, which is exactly the two cases the ticket names.
    public string? ReadNowPlaying()
    {
        if (IsReleased)
        {
            return null;
        }

        using var media = _mediaPlayer.Media;
        return media?.Meta(MetadataType.NowPlaying);
    }

    /// <summary>SP-0077: the rendition on screen - the newest video ES this media has opened.</summary>
    /// <remarks>
    /// <para>Indirect on purpose. The two APIs that look like the answer were measured and both lie on an
    /// adaptive stream: <c>MediaPlayer.VideoTrack</c> stays at -1 for the whole session, and
    /// <c>MediaPlayer.Size</c> keeps returning the resolution the vout was first built with while the
    /// engine plays something else entirely - and returns <c>true</c> while doing it. The media's own ES
    /// list is a <em>history</em> with ascending ids, so its highest-numbered video track is the one most
    /// recently started, which is the one being shown; never the first entry and never the widest, as
    /// both name a rendition that may have stopped playing minutes ago. Evidence and the one case where
    /// this rule would be wrong (two video ES opened together, only one played): `docs/PLAYBACK_RESILIENCE.md`
    /// §5 and `temp/SP-0077/OBSERVATION.md`.</para>
    /// <para>Same Media-wrapper discipline as <see cref="LogStats"/>: the getter retains the native media
    /// on every call, and this runs on the two-second stats tick, so an undisposed wrapper would leak one
    /// media per sample.</para>
    /// </remarks>
    public VideoRendition? ReadRendition()
    {
        if (IsReleased)
        {
            return null;
        }

        using var media = _mediaPlayer.Media;
        return media is null ? null : ReadRendition(media);
    }

    private static VideoRendition? ReadRendition(Media media)
    {
        var newest = -1;
        VideoRendition? playing = null;
        foreach (var track in media.Tracks)
        {
            if (track.TrackType != TrackType.Video || track.Id <= newest)
            {
                continue;
            }

            newest = track.Id;
            playing = new VideoRendition((int)track.Data.Video.Width, (int)track.Data.Video.Height);
        }

        return playing;
    }

    // Same Media-wrapper discipline as LogStats: retains native media per call, disposed via using.
    public LiveStreamStatsSnapshot? ReadLiveStats()
    {
        if (IsReleased)
        {
            return null;
        }

        using var media = _mediaPlayer.Media;
        if (media is null)
        {
            return null;
        }

        var transmission = StreamTransmissionProbe.Read(media);
        var rendition = ReadRendition(media);
        var width = rendition is { Width: > 0 } ? rendition.Width : transmission.Width;
        var height = rendition is { Height: > 0 } ? rendition.Height : transmission.Height;
        double? fps = _lastDispFps is > 0
            ? _lastDispFps
            : transmission.FrameRate is > 0
                ? transmission.FrameRate
                : _mediaPlayer.Fps > 0 ? _mediaPlayer.Fps : null;
        double? bitrate = _lastInKbps is > 0 ? _lastInKbps : transmission.ObservedKilobitsPerSecond;
        var statistics = media.Statistics;
        return new LiveStreamStatsSnapshot(width, height, fps, transmission.VideoCodec, bitrate, statistics.LostPictures);
    }

    public string? RecordUnavailableReason => _recordUnavailableReason;

    // Read without the gate by the UI thread: a reference read and a staging listing, and a stale answer is
    // corrected on the next tick. SP-0164: the engine's own truth, not the accepted request - a recording
    // LibVLC refuses after accepting keeps no file, and the probe says so (S43-02).
    public bool IsRecording => !IsReleased && _recording.IsWriting(DateTimeOffset.Now);

    public event Action<RecordingSegment>? RecordingInterrupted;

    public Task<bool> StartRecordingAsync(RecordingTarget target)
    {
        if (IsReleased || _recordUnavailableReason is not null)
        {
            return Task.FromResult(false);
        }

        // SP-0121: off the UI thread - the gate may be held by a re-open that takes seconds on a flapping stream.
        return Task.Run(() =>
        {
            lock (_mediaGate)
            {
                if (IsReleased || !_mediaPlayer.IsPlaying)
                {
                    return false;
                }

                try
                {
                    return _recording.Start(_mediaPlayer, target);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _log.Event("RECORD START", "engine=libvlc", "ok=false", $"err={exception.Message}");
                    return false;
                }
            }
        });
    }

    public Task<RecordingSegment?> StopRecordingAsync()
    {
        if (IsReleased)
        {
            return Task.FromResult<RecordingSegment?>(null);
        }

        return Task.Run(() =>
        {
            lock (_mediaGate)
            {
                return _disposed ? null : _recording.End(_mediaPlayer, "user");
            }
        });
    }

    /// <summary>Hands an engine-ended segment to the player; a handler fault must not break the open or teardown it rode on.</summary>
    private void RaiseInterrupted(RecordingSegment? segment)
    {
        if (segment is null)
        {
            return;
        }

        try
        {
            RecordingInterrupted?.Invoke(segment);
        }
        catch (Exception exception)
        {
            _log.Event("RECORD SEGMENT END", "engine=libvlc", "handed_over=false", $"err={exception.Message}");
        }
    }

    private static VideoTrack[] Describe(TrackDescription[]? tracks) =>
        tracks?.Where(track => track.Id >= 0).Select(track => new VideoTrack(track.Id, track.Name)).ToArray() ?? [];

    /// <summary>
    /// Runs on LibVLC's native event thread, which nothing guards: an exception leaving here reaches the
    /// process-ending handlers (SP-0166). A thumbnail is decorative, so any fault costs this one frame, is
    /// logged, and is contained.
    /// </summary>
    private void MediaPlayer_SnapshotTaken(object? sender, MediaPlayerSnapshotTakenEventArgs e)
    {
        try
        {
            var name = Path.GetFileNameWithoutExtension(e.Filename);
            var idText = name.StartsWith("streamsplayer_thumb_", StringComparison.Ordinal)
                ? name["streamsplayer_thumb_".Length..] : string.Empty;
            BitmapSource? frame;
            try
            {
                frame = LoadFrozenImage(e.Filename);
            }
            finally
            {
                TryDeleteFile(e.Filename);
            }

            _log.Event("THUMB TAKEN", $"loaded={frame is not null}", $"url={_lastUrl}");
            if (frame is not null && Guid.TryParseExact(idText, "N", out var requestId))
            {
                SnapshotReady?.Invoke(requestId, frame);
            }
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report("LibVlcVideoBackend.SnapshotTaken", exception, notifyUser: false);
        }
    }

    private static BitmapSource? LoadFrozenImage(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes, writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var bgr = new FormatConvertedBitmap(decoder.Frames[0], System.Windows.Media.PixelFormats.Bgr32, null, 0);
            // Copy into an independent raw-pixel BitmapSource so it is safe to JPEG-encode on a worker thread.
            var width = bgr.PixelWidth;
            var height = bgr.PixelHeight;
            var stride = width * 4;
            var pixels = new byte[stride * height];
            bgr.CopyPixels(pixels, stride, 0);
            var frame = BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, pixels, stride);
            frame.Freeze();
            return frame;
        }
        catch (IOException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // A leftover temp snapshot is harmless; the OS reclaims the temp folder.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: a locked temp file is not worth surfacing.
        }
    }

    // Log-only handlers run on VLC threads; CurrentLog is thread-safe, so no dispatcher hop is needed.
    private void MediaPlayer_Opening(object? sender, EventArgs e) => _log.Event("STATE OPENING", $"url={_lastUrl}");

    private void MediaPlayer_Playing(object? sender, EventArgs e)
    {
        _log.Event("STATE PLAYING", $"url={_lastUrl}");
        if (_aspectMode != VideoAspectMode.Default && !IsReleased && !_videoView.Dispatcher.HasShutdownStarted)
        {
            // VLC resets video-output aspect ratio on a new vout; re-apply the user's mode on the UI thread.
            _videoView.Dispatcher.BeginInvoke(ApplyAspectMode);
        }
    }

    private void MediaPlayer_Paused(object? sender, EventArgs e) => _log.Event("STATE PAUSED", $"url={_lastUrl}");

    private void MediaPlayer_Stopped(object? sender, EventArgs e) => _log.Event("STATE STOPPED", $"url={_lastUrl}");

    private void MediaPlayer_EndReached(object? sender, EventArgs e)
    {
        _log.Event("STATE END_REACHED", $"url={_lastUrl}");
        EndReached?.Invoke();
    }

    private void MediaPlayer_EncounteredError(object? sender, EventArgs e) => EncounteredError?.Invoke();

    private void MediaPlayer_TracksChanged(object? sender, EventArgs e) => TracksChanged?.Invoke();

    private void MediaPlayer_Buffering(object? sender, MediaPlayerBufferingEventArgs e) => BufferingChanged?.Invoke(e.Cache);

    private void LibVlc_Log(object? sender, LogEventArgs e)
    {
        if (e.Level is not (LogLevel.Warning or LogLevel.Error))
        {
            return;
        }

        // SP-0284: taken before the noise filter below, which only decides what is written - a repeated refusal is
        // still a refusal.
        if (e.Level == LogLevel.Error && EngineFailureTrail.IsCertificateRefusal(e.Module, e.Message))
        {
            _certificateRefused = true;
        }

        // SP-0097: direct3d11 taskbar preview clip adjustment is known harmless noise; suppress it
        // so hundreds of false Error lines do not pollute the session log or mask real engine failures.
        // Kept as a named case beneath the general filter below, because this one is worth nothing even
        // once, while every other repeated shape is worth exactly once.
        if (string.Equals(e.Module, "direct3d11", StringComparison.OrdinalIgnoreCase) &&
            e.Message?.Contains("SetThumbNailClip", StringComparison.OrdinalIgnoreCase) == true)
        {
            return;
        }

        // The general rule the named case above could never be: one line per distinct message shape per
        // window, then a line carrying how many of its kind were swallowed. Engine threads raise this
        // callback, and EngineLogNoiseFilter is deliberately not thread-safe, so the gate is ours.
        EngineLogSample sample;
        lock (_logNoiseGate)
        {
            sample = _logNoise.Observe(e.Module ?? string.Empty, e.Message, Stopwatch.GetTimestamp(), Stopwatch.Frequency,
                e.Level.ToString());
        }

        if (!sample.ShouldLog)
        {
            return;
        }

        if (sample.SuppressedRepeats > 0)
        {
            _log.Event("VLC", $"level={e.Level}", $"module={e.Module}", $"msg={e.Message}",
                $"repeats={sample.SuppressedRepeats}");
            return;
        }

        _log.Event("VLC", $"level={e.Level}", $"module={e.Module}", $"msg={e.Message}");
    }

    // A count without a record to carry it: the same VLC line shape as a written record with repeats=, plus
    // why it was written on its own.
    private void WriteRepeatCounts(IReadOnlyList<EngineLogRepeatSummary> counts)
    {
        foreach (var count in counts)
        {
            _log.Event("VLC", $"level={count.Level}", $"module={count.Module}", $"msg={count.Message}",
                $"repeats={count.Repeats}", $"flushed={count.Reason}");
        }
    }
}
