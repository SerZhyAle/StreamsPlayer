using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Flyleaf.FFmpeg;
using FlyleafLib;
using FlyleafLib.Controls.WPF;
using FlyleafLib.MediaPlayer;
using StreamsPlayer.Core;
using static Flyleaf.FFmpeg.Raw;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0026 FlyleafLib (FFmpeg/DirectX) implementation of <see cref="IVideoBackend"/> - the opt-in,
/// experimental alternative engine. Maps the seam onto FlyleafLib 3.10.x. LibVLC remains the default.
/// </summary>
/// <remarks>
/// Experimental caveats (surfaced by the Settings "experimental" label, never as a crash):
/// the FFmpeg v8 native binaries are NOT delivered by NuGet - they must be deployed (x64 only) into
/// the folder resolved by <see cref="ResolveFFmpegPath"/>. If they are absent (or on win-arm64), the
/// constructor throws during engine start and <see cref="VideoBackendFactory"/> falls back to LibVLC.
/// FlyleafLib has no LibVLC-style live-statistics surface, so <see cref="LogStats"/> reports that gap
/// once per session (SP-0040) instead of reporting numbers it cannot obtain.
/// </remarks>
internal sealed class FlyleafVideoBackend : IVideoBackend
{
    private static bool _engineStarted;
    private static readonly object EngineLock = new();

    /// <summary>
    /// SP-0128: the folder the engine was pointed at in this process, or <c>null</c> before the first
    /// start attempt. FFmpeg's libraries stay mapped until the process exits, so replacing the set in
    /// this folder has to wait for a restart. Set before <c>Engine.Start</c>: a start that throws may
    /// still have loaded some of them.
    /// </summary>
    internal static string? LoadedFFmpegPath { get; private set; }

    /// <summary>
    /// SP-0078: how often the live-edge distance is recorded when nothing about it changed. A session
    /// that never needed a correction must still prove the distance stayed in the corridor, or it cannot
    /// be told apart from a session where the rule never ran.
    /// </summary>
    private static readonly TimeSpan LiveEdgeHeartbeat = TimeSpan.FromMinutes(1);

    private readonly Player _player;
    private readonly Config _config;
    // STRWIN-0417 (S14-1): the library's own browser identity, read before any leg writes over it. A channel with no
    // User-Agent of its own opens with this one; removing the key would send FFmpeg's Lavf agent instead.
    private readonly string? _defaultUserAgent;
    private readonly FlyleafHost _host;
    private readonly CurrentLog _log;
    private string _lastUrl = string.Empty;
    private bool _reachedPlaying;
    private bool _statsGapReported;
    private readonly Stopwatch _bufferClock = new();
    private readonly Stopwatch _liveEdgeClock = new();
    private double _liveEdgeSpeed = 1d;
    private LiveEdgeCorridor _liveEdgeCorridor = LiveEdgeCorridor.Default;
    private int _selectedAudioPos = -1;
    private int _selectedSubtitlePos = -1;
    private VideoAspectMode _aspectMode = VideoAspectMode.Default;
    private VideoDeinterlaceMode _deinterlaceMode = VideoDeinterlaceMode.Auto;
    private volatile TrackSnapshot _audioTracks = TrackSnapshot.Empty;
    private volatile TrackSnapshot _subtitleTracks = TrackSnapshot.Empty;
    // SP-0121: the segment being written. Touched only under _mediaGate.
    private RecordingSegment? _segment;
    // SP-0120: the same Play/teardown protection LibVlcVideoBackend has always had. A recovery or quality re-open
    // calls Play on a worker thread, and teardown disposes the player on another; the gate orders the two, and
    // _disposed - written under it - is what a Play that lost the race finds.
    private readonly object _mediaGate = new();
    private volatile bool _disposed;
    // Set on the UI thread as the first act of StopAndDisposeAsync, so every UI-thread reading after that point
    // returns its neutral value instead of reaching a player that a pool thread is disposing.
    private volatile bool _released;

    // SP-0165: the latest title the background sampler read out of the demuxer, published for the stats tick to
    // return without touching the engine. FlyleafLib holds lockFmtCtx across opening an input and across every
    // frame read, so the read itself can wait seconds on a live source - taking it on the UI thread froze the
    // whole window, the open budget and the freeze watchdog with it. Volatile: one pool-thread writer, one
    // UI-thread reader.
    private volatile string? _publishedNowPlaying;
    // A recurring sampler fault is logged once, not every two seconds for the rest of the session.
    private int _nowPlayingFaultReported;

    /// <summary>How often the sampler re-reads the demuxer's ICY block. Matches the stats tick that consumes it.</summary>
    private static readonly TimeSpan NowPlayingSampleInterval = TimeSpan.FromSeconds(2);

    public FlyleafVideoBackend(int volume, bool muted, CurrentLog log)
    {
        _log = log;
        EnsureEngineStarted(log); // throws if the FFmpeg natives are unavailable -> factory falls back to LibVLC
        _config = new Config();
        _config.Demuxer.FormatOpt.TryGetValue("user_agent", out _defaultUserAgent);
        _config.Player.AutoPlay = true;
        // rtsp-over-tcp and HTTP auto-reconnect are FlyleafLib defaults; per-play tuning happens in Play.
        _player = new Player(_config);
        try
        {
            _player.Audio.Volume = Math.Clamp(volume, 0, 100);
            _player.Audio.Mute = muted;
            _player.BufferingStarted += OnBufferingStarted;
            _player.BufferingCompleted += OnBufferingCompleted;
            _player.OpenCompleted += OnOpenCompleted;
            _player.PlaybackStopped += OnPlaybackStopped;
            _player.PropertyChanged += OnPlayerPropertyChanged;
            _host = new FlyleafHost { Player = _player };
        }
        catch
        {
            // The factory falls back to LibVLC on any construction failure; without this the half-built
            // player (and its FFmpeg/DirectX resources) would be unreachable and never disposed.
            // Released is also what stops the sampler here: teardown will never run to set it.
            _released = true;
            _player.Dispose();
            throw;
        }

        _ = Task.Run(RunNowPlayingSamplerAsync); // SP-0165: the demuxer read never runs on the UI thread
    }

    public FrameworkElement View => _host;

    // FlyleafHost is a ContentControl whose Content is presented on the overlay window above the
    // DirectX video surface; assigning it keeps the control panel on top of the video through resizes.
    public void SetOverlay(FrameworkElement? overlay) => _host.Content = overlay;

    public string EngineName => "flyleaf";

    public long PositionMs => IsReleased ? -1 : _player.CurTime / TimeSpan.TicksPerMillisecond;

    public bool IsPlaying => !IsReleased && _player.IsPlaying;

    public int Volume
    {
        set
        {
            if (!IsReleased)
            {
                _player.Audio.Volume = Math.Clamp(value, 0, 100);
            }
        }
    }

    public bool Mute
    {
        set
        {
            if (!IsReleased)
            {
                _player.Audio.Mute = value;
            }
        }
    }

    public string? AudioOutputDevice { set { } }
    public AudioChannelMode AudioChannelMode { set { } }

    public VideoAspectMode AspectMode
    {
        get => _aspectMode;
        set
        {
            _aspectMode = value;
            ApplyAspectMode();
        }
    }

    // STRWIN-0401 (owner decision 2026-12-14): FlyleafLib supports live Auto/Off deinterlacing only on
    // its D3D11 video processor; the pixel-shader processor has no live toggle and is left untouched.
    public bool CanSwitchDeinterlaceLive =>
        !IsReleased && _player.Renderer is { Disposed: false, VideoProcessor: VideoProcessors.D3D11 };

    public VideoDeinterlaceMode DeinterlaceMode
    {
        get => _deinterlaceMode;
        set
        {
            _deinterlaceMode = value;
            ApplyDeinterlaceMode();
        }
    }

    private void ApplyAspectMode()
    {
        if (IsReleased)
        {
            return;
        }

        _config.Video.AspectRatio = _aspectMode switch
        {
            VideoAspectMode.Ratio16x9 => new AspectRatio(16, 9),
            VideoAspectMode.Ratio4x3 => new AspectRatio(4, 3),
            VideoAspectMode.Fill => AspectRatio.Fill,
            _ => AspectRatio.Keep
        };
    }

    private void ApplyDeinterlaceMode()
    {
        if (!CanSwitchDeinterlaceLive)
        {
            return;
        }

        _config.Video.DeInterlace = _deinterlaceMode == VideoDeinterlaceMode.Off
            ? DeInterlace.Progressive
            : DeInterlace.Auto;
    }

    public string? RecordUnavailableReason => null;

    // Both halves: the segment says a recording was asked for, the player says it is still being written. The
    // library can stop writing on its own, and the player's tick reads this to notice (SP-0121 R1).
    public bool IsRecording => !IsReleased && _segment is not null && _player.IsRecording;

    private bool IsReleased => _released || _disposed;

    public event Action<RecordingSegment>? RecordingInterrupted;

    public Task<bool> StartRecordingAsync(RecordingTarget target)
    {
        if (IsReleased)
        {
            return Task.FromResult(false);
        }

        return Task.Run(() =>
        {
            lock (_mediaGate)
            {
                if (IsReleased || _player.IsDisposed || !_player.IsPlaying)
                {
                    return false;
                }

                if (_segment is not null)
                {
                    return true;
                }

                try
                {
                    // This engine writes the file itself, straight into the recordings folder - no staging to leave
                    // anything in - so the segment carries the file's name rather than a directory to search.
                    Directory.CreateDirectory(target.Folder);
                    var startedAt = DateTimeOffset.Now;
                    // SP-0179: the file grows in place in the folder chosen at the start (CAPTURE-OUTPUT 0.2 allows it).
                    var path = CaptureFolders.ReserveUniquePath(
                        target.Folder,
                        CaptureFileName.For(CaptureKind.StreamVideo, startedAt, target.ChannelTitle, CaptureFileName.DefaultVideoExtension));
                    _player.StartRecording(ref path, false);
                    var started = _player.IsRecording;
                    _log.Event("RECORD START", "engine=flyleaf", $"ok={started}", $"path={path}");
                    if (started)
                    {
                        _segment = new RecordingSegment
                        {
                            Engine = "flyleaf",
                            Target = target,
                            StartedAt = startedAt,
                            KnownFile = path
                        };
                    }

                    return started;
                }
                catch (Exception exception)
                {
                    _log.Event("RECORD START", "engine=flyleaf", "ok=false", $"err={exception.Message}");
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
                return _disposed ? null : EndSegmentUnderGate("user");
            }
        });
    }

    /// <summary>Ends the segment being written, if any. Call under <see cref="_mediaGate"/>.</summary>
    private RecordingSegment? EndSegmentUnderGate(string reason)
    {
        if (_segment is not { } segment)
        {
            return null;
        }

        _segment = null;
        try
        {
            if (_player.IsRecording)
            {
                _player.StopRecording();
            }
        }
        catch (Exception exception)
        {
            _log.Event("RECORD SEGMENT END", "engine=flyleaf", "ok=false", $"err={exception.Message}");
        }

        segment.EndedAt = DateTimeOffset.Now;
        _log.Event("RECORD SEGMENT END", "engine=flyleaf", $"reason={reason}", $"length_s={(int)segment.Length.TotalSeconds}");
        return segment;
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
            _log.Event("RECORD SEGMENT END", "engine=flyleaf", "handed_over=false", $"err={exception.Message}");
        }
    }

    // SP-0284: FFmpeg's TLS trail was not measured, so this engine reports no certificate finding and keeps the
    // ordinary recovery for a refused certificate.
    public bool RejectedCertificate => false;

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
                return false; // tearing down; the player is being disposed on another thread
            }

            _liveEdgeCorridor = liveBroadcast ? LiveEdgeCorridor.ForBroadcast(cacheMilliseconds) : LiveEdgeCorridor.Default;
            return PlayUnderGate(url, cacheMilliseconds, rtspOverTcp, softwareDecode, qualityCeiling, httpHeaders);
        }
    }

    private bool PlayUnderGate(Uri url, uint cacheMilliseconds, bool rtspOverTcp, bool softwareDecode,
        StreamQualityRung? qualityCeiling, StreamHttpHeaders? httpHeaders)
    {
        // SP-0121: a re-open ends the segment - the library would stop writing it anyway - and the player gets it
        // rather than losing its path (C-03). The next segment starts once the new leg is live.
        RaiseInterrupted(EndSegmentUnderGate("reopen"));

        _reachedPlaying = false;
        _selectedAudioPos = -1;
        _selectedSubtitlePos = -1;
        // SP-0078: every leg decides for itself whether it has a live edge, so the previous leg's answer
        // is cleared here rather than at teardown. Clearing it returns the speed to normal and restores
        // the decoder's own delay handling, which is free to do while nothing is playing and wrong to
        // leave standing for a source that turns out not to be live.
        _config.Player.MaxLatency = 0;
        _liveEdgeSpeed = 1d;
        _liveEdgeClock.Reset();
        _config.Video.VideoAcceleration = !softwareDecode; // force software decode when requested
        _config.Demuxer.BufferDuration = (long)cacheMilliseconds * TimeSpan.TicksPerMillisecond;
        // SP-0071: FlyleafLib picks the video stream when the media is opened, and FFmpeg exposes each
        // HLS rendition as a stream of its own - so this is the same open-time ceiling LibVLC gets from
        // :adaptive-maxheight, under the library's own name. 0 is its "no custom limit".
        _config.Video.MaxVerticalResolutionCustom = qualityCeiling?.Height ?? 0;
        // STRWIN-0387 (S08-8): set both transport states explicitly per leg so false is not masked by
        // FlyleafLib's TCP default or a previous leg's setting on this backend.
        _config.Demuxer.FormatOpt["rtsp_transport"] = rtspOverTcp ? "tcp" : "udp";
        ApplyHttpOption("user_agent", httpHeaders?.UserAgent ?? _defaultUserAgent);
        ApplyHttpOption("referer", httpHeaders?.Referrer);

        // STRWIN-0417 (S14-4): the engine hands this string to FFmpeg unchanged, and ToString() un-escapes it -
        // an encoded space or non-ASCII character would be requested as a different address.
        _lastUrl = url.AbsoluteUri;
        _audioTracks = TrackSnapshot.Empty; // the previous source's tracks are not this one's
        _subtitleTracks = TrackSnapshot.Empty;
        _publishedNowPlaying = null; // and the previous source's title is not this one's either
        _player.OpenAsync(_lastUrl); // rejection/failure surfaces via OpenCompleted / PlaybackStopped -> EncounteredError
        return true;
    }

    private void ApplyHttpOption(string name, string? value)
    {
        if (value is null)
        {
            _config.Demuxer.FormatOpt.Remove(name);
        }
        else
        {
            _config.Demuxer.FormatOpt[name] = value;
        }
    }

    public async Task StopAndDisposeAsync()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        _player.BufferingStarted -= OnBufferingStarted;
        _player.BufferingCompleted -= OnBufferingCompleted;
        _player.OpenCompleted -= OnOpenCompleted;
        _player.PlaybackStopped -= OnPlaybackStopped;
        _player.PropertyChanged -= OnPlayerPropertyChanged;
        _host.Player = null; // UI-thread work: detaching the host releases its swap chain
        // SP-0120: the seam promises the blocking native teardown off the UI thread, and this engine used to do it
        // on the UI thread. Player.Dispose stops the demuxer and decoder threads and waits for them; the gate
        // keeps a re-open that is already inside Play from racing it. Detaching the host above is what keeps
        // Player.Dispose from calling back into the host (FlyleafLib 3.10: DisposeInternal -> Host?.Player_Disposed).
        var player = _player;
        try
        {
            await Task.Run(() =>
            {
                lock (_mediaGate)
                {
                    _disposed = true;
                    RaiseInterrupted(EndSegmentUnderGate("teardown")); // SP-0121: the trailer is written before the player goes
                    player.Dispose();
                }
            });
        }
        finally
        {
            // Back on the UI thread. Player = null only disposes the swap chain; FlyleafHost.Dispose is what
            // closes the Surface and Overlay windows it owns and unhooks the DpiChanged/SizeChanged handlers it
            // put on the parent window - window work, so it stays here, and runs even if the engine's did not.
            _host.Dispose();
        }
    }

    public Task StopPlaybackAsync()
    {
        if (IsReleased)
        {
            return Task.CompletedTask;
        }

        var player = _player;
        return Task.Run(() =>
        {
            lock (_mediaGate)
            {
                if (!_disposed)
                {
                    RaiseInterrupted(EndSegmentUnderGate("stop"));
                    player.Stop();
                }
            }
        });
    }

    public bool RequestSnapshot(Guid requestId, int width)
    {
        if (IsReleased)
        {
            return false;
        }

        try
        {
            var frame = _player.TakeSnapshotToBitmapSource((uint)width);
            _log.Event("THUMB SNAPSHOT", $"ok={frame is not null}", $"url={_lastUrl}");
            if (frame is null)
            {
                return false;
            }

            SnapshotReady?.Invoke(requestId, frame);
            return true;
        }
        catch (Exception ex)
        {
            // Best-effort thumbnail only (no frame available / renderer not ready); never crash the UI over it.
            _log.Event("THUMB SNAPSHOT", "ok=exception", $"err={ex.Message}", $"url={_lastUrl}");
            return false;
        }
    }

    // SP-0166: the UI reads these from a snapshot this class publishes when an open completes, never from the
    // engine's live stream lists. The engine clears and refills those under its own lock on a re-open, and an
    // enumeration that lands in that window throws on the UI thread - out of a menu click, which ends the app.
    public IReadOnlyList<VideoTrack> AudioTracks => IsReleased ? [] : _audioTracks.Tracks;

    public IReadOnlyList<VideoTrack> SubtitleTracks => IsReleased ? [] : _subtitleTracks.Tracks;

    public int SelectedAudioTrackId => IsReleased ? -1 : _selectedAudioPos;

    public int SelectedSubtitleTrackId => IsReleased ? -1 : _selectedSubtitlePos;

    public void SelectAudioTrack(int id)
    {
        var openers = _audioTracks.Openers;
        if (!IsReleased && id >= 0 && id < openers.Length)
        {
            _selectedAudioPos = id;
            openers[id]();
        }
    }

    public void SelectSubtitleTrack(int id)
    {
        var openers = _subtitleTracks.Openers;
        if (!IsReleased && id >= 0 && id < openers.Length)
        {
            _selectedSubtitlePos = id;
            openers[id]();
        }
    }

    /// <summary>
    /// Publishes the engine's current audio and subtitle streams. Called from the engine's own open-completed
    /// callback, after it finished filling the lists, so the copy is taken on the side that owns them. A copy that
    /// still fails keeps the previous snapshot: a menu that is one open behind beats one that ends the app.
    /// </summary>
    private void PublishTrackSnapshots()
    {
        try
        {
            _audioTracks = Capture(_player.Audio.Streams, stream => _player.OpenAsync(stream));
            _subtitleTracks = Capture(_player.Subtitles.Streams, stream => _player.OpenAsync(stream));
        }
        catch (Exception exception)
        {
            _log.Event("FLYLEAF TRACKS", "snapshot=failed", $"type={exception.GetType().Name}", $"err={exception.Message}");
        }
    }

    private static TrackSnapshot Capture<T>(IEnumerable<T> streams, Action<T> open)
    {
        var copy = streams.ToArray();
        return new TrackSnapshot(Map(copy), [.. copy.Select(stream => (Action)(() => open(stream)))]);
    }

    /// <summary>One published copy of a track list, with the action that opens each entry.</summary>
    private sealed record TrackSnapshot(VideoTrack[] Tracks, Action[] Openers)
    {
        public static readonly TrackSnapshot Empty = new([], []);
    }

    // FlyleafLib exposes no LibVLC-style input/demux counter surface; documented experimental gap.
    // SP-0040: say so once per session instead of staying silent - in an archived log, "this engine
    // reports no statistics" and "this session had no trouble" are otherwise indistinguishable.
    public void LogStats(string tag)
    {
        if (IsReleased)
        {
            return;
        }

        LogLiveEdge(); // SP-0078 rides this existing tick rather than adding one of its own
        if (_statsGapReported)
        {
            return;
        }

        _statsGapReported = true;
        _log.Event("FLYLEAF STATS", "stats=unavailable", $"url={_lastUrl}");
    }

    // SP-0045: the same documented gap as LogStats - there are no LibVLC-style loss counters to read.
    // Null, not zeroes: zeroes would be a claim that nothing is being lost, which this engine cannot make.
    // The health rule treats null as no evidence of trouble, so this backend's stripe stays green rather
    // than stuck yellow (SP-0045 acceptance 8).
    public DecoderLossCounters? ReadLossCounters() => null;

    // SP-0070: the same documented gap again - this engine exposes no displayed-picture or demux-byte
    // totals. Null, not zeroes: zeroes would be a claim that nothing is arriving, which is exactly the
    // freeze this backend would then report on every healthy stream. With null the freeze rule keeps
    // judging this engine by media time, which is the watchdog it had before SP-0070.
    public PlaybackProgressCounters? ReadProgressCounters() => null;

    // SP-0096: no byte counter here either, so the open budget loses its dead-source branch on this
    // engine and keeps its deadline. That is the correct degradation, not a gap: an engine that reports
    // nothing must never be read as reporting zero.
    public long? ReadReceivedBytes() => null;

    // SP-0053: the same documented gap as LogStats. This backend's stream description is not exposed in
    // the shape the About window needs, and a partly-filled reading would be indistinguishable from a
    // stream that carries no audio - so this engine reports nothing rather than something wrong.
    public StreamTransmission? DescribeTransmission() => null;

    // SP-0077: unlike the three readings above, this one this engine can answer. Player.Video carries the
    // dimensions of the video stream currently open, checked against FlyleafLib 3.10.4 by reflection
    // rather than assumed - the package XML documents neither Width nor Height.
    //
    // Expect one answer per leg here and no mid-air switch: FFmpeg exposes each HLS rendition as a
    // separate stream and FlyleafLib picks one when the media is opened, which is the same reason its
    // ceiling (MaxVerticalResolutionCustom) is an open-time setting. A constant reading on this engine is
    // therefore a fact about it, not a gap in it.
    public VideoRendition? ReadRendition() =>
        !IsReleased && _player.Video is { IsOpened: true, Width: > 0, Height: > 0 } video
            ? new VideoRendition(video.Width, video.Height)
            : null;

    // STRWIN-0401: exposes what FlyleafLib populates without UIRefresh; dropped frames stay null so the
    // stats overlay renders a dash rather than claiming zero drops.
    public LiveStreamStatsSnapshot? ReadLiveStats()
    {
        if (IsReleased)
        {
            return null;
        }

        var video = _player.Video;
        var opened = video is { IsOpened: true };
        var width = opened && video!.Width > 0 ? video.Width : 0;
        var height = opened && video!.Height > 0 ? video.Height : 0;
        double? fps = opened
            ? (video!.FPSCurrent > 0 ? video.FPSCurrent : (video.FPS > 0 ? video.FPS : null))
            : null;
        var codec = opened && !string.IsNullOrWhiteSpace(video!.Codec) ? video.Codec : null;
        double? bitrate = opened && video!.BitRate > 0
            ? video.BitRate
            : (_player.BitRate > 0 ? _player.BitRate : null);
        var bufferedTicks = _player.MainDemuxer?.BufferedDuration;
        double? bufferSeconds = bufferedTicks is > 0
            ? bufferedTicks.Value / (double)TimeSpan.TicksPerSecond
            : null;
        return new LiveStreamStatsSnapshot(width, height, fps, codec, bitrate, DroppedFrames: null, BufferSeconds: bufferSeconds);
    }

    /// <summary>
    /// SP-0165: what the stream says is on air - the title the background sampler last published.
    /// </summary>
    /// <remarks>
    /// The stats tick calls this every two seconds on the UI thread, so it only ever reads a value the
    /// engine side has already published; the lock the demuxer read needs is taken off this thread, in
    /// <see cref="RunNowPlayingSamplerAsync"/>. Worst-case staleness is one sampler period plus one tick,
    /// which the tracker's own ten-second minimum hold makes invisible. Every failure path returns null
    /// rather than throwing at a caller that is repainting a panel.
    /// </remarks>
    public string? ReadNowPlaying() => IsReleased ? null : _publishedNowPlaying;

    /// <summary>
    /// SP-0165: reads the demuxer's ICY block every two seconds on the pool and publishes the title.
    /// </summary>
    /// <remarks>
    /// Everything touching the context happens under FlyleafLib's own <c>lockFmtCtx</c>, which is the lock
    /// the library holds across opening an input and across every frame read (open timeout up to 300 s, live
    /// read timeout 20 s) and takes again when it disposes that context. Two consequences shape this loop.
    /// The read can block for seconds on a re-open or a waiting read, so it lives here, on the pool, inside
    /// <see cref="_mediaGate"/> - the same gate teardown holds while disposing the player, so a demuxer read
    /// and a disposal cannot overlap. And the published title belongs to the leg it was read on: the loop
    /// captures <see cref="_lastUrl"/> around the engine call and drops the answer when it changed, so a
    /// station switch never paints the previous station's title under the new one.
    /// <para>The demuxer source of the title is SP-0073's measured choice: FlyleafLib fills
    /// <c>Demuxer.Metadata</c> once at open and never refreshes it, so what is read is FFmpeg's live
    /// <c>icy_metadata_packet</c> option on the AVIOContext - the <c>StreamTitle='..';</c> block
    /// <see cref="IcyMetadataParser"/> already parses - with <c>fmtCtx-&gt;metadata</c> as the fallback for a
    /// source that routes the title through the format dictionary.</para>
    /// </remarks>
    private async Task RunNowPlayingSamplerAsync()
    {
        while (!IsReleased)
        {
            var urlAtRead = _lastUrl;
            string? title = null;
            // S4-2: false when the context lock stayed busy for the whole bounded wait; the previous title then
            // stands, since "could not look" says nothing about what is on air.
            var sampled = true;
            try
            {
                lock (_mediaGate)
                {
                    if (!IsReleased && !_disposed)
                    {
                        title = ReadNowPlayingUnderLock(out sampled);
                    }
                }
            }
            catch (Exception exception)
            {
                if (Interlocked.Exchange(ref _nowPlayingFaultReported, 1) == 0)
                {
                    _log.Event("FLYLEAF NOW PLAYING", "ok=false", $"err={exception.Message}");
                }
            }

            // A leg switch during the read means the answer describes a station that is already gone.
            if (sampled && ReferenceEquals(urlAtRead, _lastUrl))
            {
                _publishedNowPlaying = title;
            }

            await Task.Delay(NowPlayingSampleInterval);
        }
    }

    /// <summary>
    /// How long the sampler waits for FlyleafLib's context lock while holding <see cref="_mediaGate"/>. The library
    /// holds that lock for as long as an open or a read takes, and an unbounded wait here kept a Play or a teardown
    /// queued on the gate behind it for the same time (S4-2). Lock order is unchanged: gate, then context lock.
    /// </summary>
    private static readonly TimeSpan ContextLockWait = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// One demuxer read under FlyleafLib's own context lock. Runs on the sampler's pool thread only.
    /// <paramref name="read"/> is false when the lock could not be taken within <see cref="ContextLockWait"/>
    /// (the result is then meaningless and the next period tries again).
    /// </summary>
    private unsafe string? ReadNowPlayingUnderLock(out bool read)
    {
        read = true;
        var demuxer = _player.MainDemuxer;
        if (demuxer is null)
        {
            return null;
        }

        var contextLock = demuxer.lockFmtCtx;
        if (!Monitor.TryEnter(contextLock, ContextLockWait))
        {
            read = false;
            return null;
        }

        try
        {
            var context = demuxer.FormatContext;
            if (context is null)
            {
                return null;
            }

            var block = ReadOption(context->pb, "icy_metadata_packet");
            var title = block is null ? null : IcyMetadataParser.ExtractStreamTitle(block);
            return title ?? ReadDictionary(context->metadata, "StreamTitle");
        }
        finally
        {
            Monitor.Exit(contextLock);
        }
    }

    /// <summary>Reads a string AVOption, or null when it is absent, empty or unreadable.</summary>
    /// <remarks>
    /// <c>av_opt_get</c> allocates the buffer it returns and the caller owns it, so the
    /// <c>av_free</c> is not optional: this runs every two seconds for the whole session.
    /// </remarks>
    private static unsafe string? ReadOption(void* target, string name)
    {
        if (target is null)
        {
            return null;
        }

        byte* value = null;
        if (av_opt_get(target, name, OptSearchFlags.Children, &value) < 0 || value is null)
        {
            return null;
        }

        try
        {
            var text = Marshal.PtrToStringUTF8((nint)value);
            return string.IsNullOrEmpty(text) ? null : text;
        }
        finally
        {
            av_free(value);
        }
    }

    /// <summary>Reads one key of an FFmpeg dictionary, or null when it is absent or empty.</summary>
    private static unsafe string? ReadDictionary(AVDictionary* dictionary, string key)
    {
        if (dictionary is null)
        {
            return null;
        }

        var entry = av_dict_get(dictionary, key, null, DictReadFlags.None);
        if (entry is null)
        {
            return null;
        }

        var text = Marshal.PtrToStringUTF8((nint)entry->value);
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static VideoTrack[] Map<T>(IEnumerable<T> streams) =>
        streams.Select((stream, index) => new VideoTrack(index, stream?.ToString())).ToArray();

    private void OnBufferingStarted(object? sender, EventArgs e)
    {
        _bufferClock.Restart();
        _log.Event("FLYLEAF BUFFER", "state=started", $"url={_lastUrl}");
        BufferingChanged?.Invoke(0f);
    }

    private void OnBufferingCompleted(object? sender, BufferingCompletedArgs e)
    {
        // SP-0040: on this backend a stall has no statistics behind it, so the fill time and the success
        // flag are the only evidence of how badly the stream is behaving. Record them.
        _log.Event("FLYLEAF BUFFER", "state=completed", $"ok={e.Success}", $"fill_ms={_bufferClock.ElapsedMilliseconds}", $"url={_lastUrl}");
        if (e.Success)
        {
            ApplyDeinterlaceAtFirstPicture();
            BufferingChanged?.Invoke(100f);
        }
        else
        {
            _log.Event("FLYLEAF ERROR", "source=buffering", $"url={_lastUrl}");
            EncounteredError?.Invoke();
        }
    }

    // STRWIN-0417 (S18-2): the video processor is chosen with the first decoded frame, after the open completes, so a
    // remembered Deinterlace Off can only be applied here. Raised on the playback thread, hence the guard (SP-0166).
    private void ApplyDeinterlaceAtFirstPicture()
    {
        try
        {
            ApplyDeinterlaceMode();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report("FlyleafVideoBackend.BufferingCompleted", exception, notifyUser: false);
        }
    }

    private void OnOpenCompleted(object? sender, OpenCompletedArgs e)
    {
        // SP-0166: raised on the engine's thread, which nothing guards; a fault costs this notification only.
        try
        {
            if (e.Success)
            {
                PublishTrackSnapshots(); // before TracksChanged: the UI reads the snapshot when it is told
                ApplyDeinterlaceMode(); // STRWIN-0401: apply remembered Off/Auto only if D3D11VP is active
                TracksChanged?.Invoke(); // embedded streams are populated after a successful open
                ApplyLiveEdgeCorridor(); // SP-0078: only now is it known whether this source has a live edge
            }
            else
            {
                _log.Event("FLYLEAF ERROR", "source=open", $"url={_lastUrl}");
                EncounteredError?.Invoke();
            }
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report("FlyleafVideoBackend.OpenCompleted", exception, notifyUser: false);
        }
    }

    /// <summary>
    /// SP-0078: hands the engine the distance it should hold from the live edge, on a live source only.
    /// </summary>
    /// <remarks>
    /// The engine's own latency controller is the entire implementation, and deliberately so. Its public
    /// speed property re-buffers on every accepted assignment, so a rate loop written here would produce
    /// exactly the stutter this rule exists to prevent; setting the two durations is the only route into
    /// the path that changes speed without re-buffering. What that path then does is not ours to shape:
    /// it never nudges by less than 1.1x, which is why the corridor's job is to make the nudge rare and
    /// short rather than small.
    /// <para>The demuxer is read directly rather than through <c>Player.IsLive</c>, whose getter
    /// dereferences a demuxer that is null before the first open and after teardown.</para>
    /// <para>Setting the target also raises the engine's read-ahead buffer past the one <see cref="Play"/>
    /// asked for, so the line reports the buffer the engine ended up with next to the one the corridor
    /// claims. A disagreement between them is then evidence rather than silence.</para>
    /// </remarks>
    private void ApplyLiveEdgeCorridor()
    {
        if (_player.MainDemuxer?.IsLive != true)
        {
            // Acceptance 3, and the general rule behind it: "the rule did not apply" and "the rule never
            // ran" must not look the same in an archived log.
            _log.Event("FLYLEAF LIVE EDGE", "applied=no", "reason=not_live", $"url={_lastUrl}");
            return;
        }

        var corridor = _liveEdgeCorridor;
        _config.Player.MinLatency = corridor.Floor.Ticks;
        _config.Player.MaxLatency = corridor.Target.Ticks;
        _liveEdgeClock.Restart();
        _log.Event(
            "FLYLEAF LIVE EDGE",
            "applied=yes",
            corridor.Describe(),
            $"engine_buffer_ms={_config.Demuxer.BufferDuration / TimeSpan.TicksPerMillisecond}",
            $"url={_lastUrl}");
    }

    /// <summary>
    /// SP-0078: what the live-edge rule actually did, recorded on the tick the player already runs.
    /// </summary>
    /// <remarks>
    /// A line whenever the engine changed speed, and otherwise one a minute. Both are needed: the speed
    /// changes are the correction and its cost, while the heartbeat is what stops a session that needed
    /// no correction from reading like a session where the rule never ran. Silent while the rule is off,
    /// so a non-live source and a leg that never opened add nothing.
    /// <para>The distance is the demuxer's packet span. The controller compares against that plus the
    /// decoded frames still queued - a few frames more - so this reading runs marginally short of the
    /// number it acted on, and is the public one that will outlive a library update. A negative value
    /// means there was no demuxer to ask, never that the picture is at the edge.</para>
    /// </remarks>
    private void LogLiveEdge()
    {
        if (_config.Player.MaxLatency == 0)
        {
            return;
        }

        var speed = _player.Speed;
        var changed = Math.Abs(speed - _liveEdgeSpeed) > 0.001;
        if (!changed && _liveEdgeClock.Elapsed < LiveEdgeHeartbeat)
        {
            return;
        }

        _liveEdgeSpeed = speed;
        _liveEdgeClock.Restart();
        var distanceTicks = _player.MainDemuxer?.BufferedDuration;
        _log.Event(
            "FLYLEAF LIVE EDGE",
            string.Create(CultureInfo.InvariantCulture, $"speed={speed:0.0#}"),
            $"distance_ms={(distanceTicks / TimeSpan.TicksPerMillisecond) ?? -1}",
            changed ? "cause=speed_changed" : "cause=heartbeat",
            $"url={_lastUrl}");
    }

    private void OnPlaybackStopped(object? sender, PlaybackStoppedArgs e)
    {
        if (e.Success)
        {
            EndReached?.Invoke(); // reached end of a live stream -> bounded recovery re-anchors to the live edge
        }
        else
        {
            _log.Event("FLYLEAF ERROR", "source=playback_stopped", $"url={_lastUrl}");
            EncounteredError?.Invoke();
        }
    }

    private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // First transition into Playing is the "reached live" signal (drives outcome + thumbnail in the window).
        if (e.PropertyName == nameof(Player.Status) && _player.Status == Status.Playing && !_reachedPlaying)
        {
            _reachedPlaying = true;
            BufferingChanged?.Invoke(100f);
        }
    }

    private static void EnsureEngineStarted(CurrentLog log)
    {
        if (_engineStarted)
        {
            return;
        }

        lock (EngineLock)
        {
            if (_engineStarted)
            {
                return;
            }

            var ffmpegPath = ResolveFFmpegPath(out var source);
            log.Event("FLYLEAF ENGINE", "action=start", $"ffmpeg_path={ffmpegPath}", $"source={source}");
            LoadedFFmpegPath = ffmpegPath;
            Engine.Start(new EngineConfig
            {
                FFmpegPath = ffmpegPath,
                UIRefresh = false
            });
            _engineStarted = true;
        }
    }

    /// <summary>
    /// Where the FFmpeg natives are looked for. A complete set beside the executable wins, which keeps
    /// a hand-deployed folder working and lets it override the managed one; otherwise the per-user
    /// folder the Settings installer writes to. Missing natives make <c>Engine.Start</c> throw, and
    /// <see cref="VideoBackendFactory"/> falls back to LibVLC.
    /// </summary>
    /// <remarks>
    /// The per-user folder is the one that works on every channel: an MSIX install lives under the
    /// protected <c>WindowsApps</c> tree, where nothing can be placed beside the executable at all.
    /// </remarks>
    internal static string ResolveFFmpegPath(out string source)
    {
        var besideExecutable = FFmpegComponents.ResolveFolder(AppContext.BaseDirectory);
        if (FFmpegComponents.IsInstalled(besideExecutable))
        {
            source = "app";
            return besideExecutable;
        }

        source = "user";
        return FFmpegComponents.ResolveFolder(AppPaths.DataDirectory);
    }
}
