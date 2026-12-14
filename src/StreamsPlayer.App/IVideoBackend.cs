using System.Windows;
using System.Windows.Media.Imaging;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0026 video/RTSP playback seam. Isolates the concrete media engine (LibVLC by default,
/// FlyleafLib as an opt-in fallback) from <see cref="PlayerWindow"/>, which keeps the
/// engine-agnostic orchestration: recovery policy, stall watchdog, fullscreen, controls,
/// failure dialog, and thumbnail hand-off. Units are engine-neutral (milliseconds, cache %).
/// <para>SP-0120: from the moment <see cref="StopAndDisposeAsync"/> is called, every other member is safe to call
/// and does nothing native: a reading returns its neutral value (a negative position, not playing, no tracks, a
/// <c>-1</c> selection, false, null) and a command is ignored. The player's UI thread still has queued work for a
/// closing window when teardown starts, and a native call on a released engine ends the process without a
/// managed exception.</para>
/// </summary>
internal interface IVideoBackend
{
    /// <summary>The WPF element hosting the video surface; inserted into the player's video host.</summary>
    FrameworkElement View { get; }

    /// <summary>
    /// Hosts the player's control overlay <em>inside</em> the native video surface so it floats above
    /// the video and survives window resizes. Both engines render the video on a native (airspace)
    /// surface that paints over sibling WPF elements; routing the overlay through the surface's own
    /// content is the only way to keep the panel visible on top.
    /// </summary>
    void SetOverlay(FrameworkElement? overlay);

    /// <summary>
    /// Which engine this is, for the log. SP-0071 made it necessary: the quality ceiling is expressed
    /// through a different mechanism in each engine and is only verified in one of them, so a line
    /// reporting a ceiling has to say who received it. The factory falls back to LibVLC silently on a
    /// successful fallback path, so the selected setting is not the answer - the object is.
    /// </summary>
    string EngineName { get; }

    /// <summary>Current playback position in milliseconds, or a negative value when unknown.</summary>
    long PositionMs { get; }

    /// <summary>True while the engine reports an active playing state (watchdog input).</summary>
    bool IsPlaying { get; }

    int Volume { set; }
    bool Mute { set; }
    string? AudioOutputDevice { set; }
    AudioChannelMode AudioChannelMode { set; }

    /// <summary>STRWIN-0401: live aspect ratio and fill mode applied without restarting playback.</summary>
    VideoAspectMode AspectMode { get; set; }

    /// <summary>
    /// STRWIN-0401: true only when the active renderer supports switching deinterlacing between
    /// Off and Auto live without interrupting playback (owner decision 2026-12-14).
    /// </summary>
    bool CanSwitchDeinterlaceLive { get; }

    /// <summary>
    /// STRWIN-0401: live deinterlacing mode. Ignored without touching the engine whenever
    /// <see cref="CanSwitchDeinterlaceLive"/> is false.
    /// </summary>
    VideoDeinterlaceMode DeinterlaceMode { get; set; }

    /// <summary>
    /// Opens and plays a live URL. <paramref name="cacheMilliseconds"/> sizes the live buffer
    /// (initial vs reconnect is decided by the caller). Returns false if the engine rejects the play.
    /// </summary>
    /// <param name="qualityCeiling">
    /// SP-0071: the highest rendition of an adaptive stream this open may select, or null for "whatever
    /// the engine would have chosen". Applied at open time because both engines fix adaptive selection
    /// there - which is also why a ceiling change costs a re-open rather than a setting.
    /// <para>Usually a rung of the stream's own ladder, so at least one rendition satisfies it. SP-0076
    /// added the one exception: on the first open the value may come from what an earlier session
    /// recorded, before any ladder has been read, and a source that has re-encoded upward since can leave
    /// every rendition above it. The player owns that risk - it drops the remembered ceiling on the first
    /// re-open of a session that never reached live - so an engine still just applies what it is given.</para>
    /// <para>An engine that cannot express the limit must leave its behaviour alone and let the player
    /// record that it did, rather than claim a cap that does not cap.</para>
    /// </param>
    bool Play(Uri url, uint cacheMilliseconds, bool rtspOverTcp, bool softwareDecode, StreamQualityRung? qualityCeiling,
        bool liveBroadcast = false, StreamHttpHeaders? httpHeaders = null);

    /// <summary>
    /// Stops and disposes the engine, doing the blocking native teardown off the UI thread; the view-side
    /// release that follows it is UI-thread work, so call this from the UI thread. Safe to call once during teardown.
    /// </summary>
    Task StopAndDisposeAsync();

    /// <summary>
    /// SP-0120: stops the media currently open without releasing the engine, so a later <see cref="Play"/> can
    /// start again - what a player that has failed for good does instead of leaving a dead stream running. The
    /// blocking native stop runs off the UI thread and is serialized against <see cref="Play"/> and teardown;
    /// a stop the engine reports as failed is logged, not thrown. Call from the UI thread.
    /// </summary>
    Task StopPlaybackAsync();

    /// <summary>Requests a snapshot of the current frame; the result arrives via <see cref="SnapshotReady"/>.</summary>
    bool RequestSnapshot(Guid requestId, int width);

    IReadOnlyList<VideoTrack> AudioTracks { get; }
    IReadOnlyList<VideoTrack> SubtitleTracks { get; }
    int SelectedAudioTrackId { get; }
    int SelectedSubtitleTrackId { get; }
    void SelectAudioTrack(int id);
    void SelectSubtitleTrack(int id);

    /// <summary>Logs engine-specific playback statistics under the given tag (no-op where unsupported).</summary>
    void LogStats(string tag);

    /// <summary>
    /// SP-0045: the decoder/demux loss counters for the signal-health stripe, as monotonic totals for
    /// the media currently open. Read at the player's existing stats cadence; it must not open, wait
    /// for, or poll anything of its own.
    /// <para>Null means this engine reports no counters, which the health rule reads as "no evidence
    /// of trouble" - never as trouble, so the less-instrumented engine cannot sit permanently yellow.</para>
    /// </summary>
    DecoderLossCounters? ReadLossCounters();

    /// <summary>
    /// SP-0070: how far the media currently open has got, as monotonic totals for the freeze rule to
    /// difference. Read on the watchdog's existing tick; like <see cref="ReadLossCounters"/> it must not
    /// open, wait for, or poll anything of its own.
    /// <para>Null means this engine reports no counters. The rule reads that as "no evidence", never as
    /// trouble - and never as a reason to stop watching: an engine without counters keeps the media-time
    /// watchdog it always had.</para>
    /// </summary>
    PlaybackProgressCounters? ReadProgressCounters();

    /// <summary>
    /// SP-0096: total bytes this leg has taken off the network - the access layer's and the demuxer's
    /// counts summed - for the open budget to test against zero. Read on the player's existing stats
    /// tick; like <see cref="ReadLossCounters"/> it must not open, wait for, or poll anything of its own.
    /// <para>The sum, and not either counter alone, because the two swap roles at the moment this rule
    /// cares about. While an HLS stream is opening only the access-side count moves - the playlists come
    /// through it and the demuxer has nothing yet - and a logged healthy open sat at
    /// <c>read_bytes=3046 | demux_bytes=0</c> for four seconds, including one tick after it went live.
    /// Once it plays the access counter freezes for the whole session instead (see
    /// <see cref="ReadProgressCounters"/>). The open budget asks only "has anything at all arrived",
    /// and only the sum answers that across both phases. <see cref="PlaybackProgressCounters"/> keeps
    /// its SP-0070 meaning untouched.</para>
    /// <para>Null means this engine reports no bytes. The rule reads that as "no evidence" and drops its
    /// dead-source branch - never as "nothing arrived", which would condemn every stream on an engine
    /// that simply does not count.</para>
    /// </summary>
    long? ReadReceivedBytes();

    /// <summary>
    /// SP-0053: what this engine already knows about the stream it is playing, for the About window.
    /// Reads state that exists; never opens, re-opens, or waits for anything. Null where the engine
    /// does not describe its stream, or before it has one.
    /// </summary>
    StreamTransmission? DescribeTransmission();

    /// <summary>
    /// SP-0073: what the open stream says is on air right now - the track on a music station, the
    /// programme where the source announces one. Read on the player's existing stats tick; like
    /// <see cref="ReadLossCounters"/> it must not open, wait for, or poll anything of its own, and it
    /// must never open a second connection for metadata.
    /// <para>Null means the stream has said nothing yet. The rule reads that as "leave the line as it
    /// is", never as "the broadcast ended" - a re-opened media reports nothing until its first metadata
    /// block arrives, and erasing on that would blink the line through every reconnect.</para>
    /// <para>The value is untrusted broadcaster text. Bounding and sanitizing it is
    /// <see cref="NowPlayingTracker"/>'s job, not the backend's; an implementation returns what the
    /// engine gave it.</para>
    /// </summary>
    string? ReadNowPlaying();

    /// <summary>
    /// SP-0077: which rendition of an adaptive stream is on screen right now, as the engine already
    /// knows it. Read on the player's existing stats tick; like <see cref="ReadLossCounters"/> it must
    /// not open, wait for, or poll anything of its own.
    /// <para>This is the answer to the request <see cref="Play"/> carries. The ceiling is a limit, not a
    /// choice: inside it the engine picks a rendition itself and may change that pick mid-air, without a
    /// re-open and without telling the player - so a log holding only the ceiling cannot say what was
    /// actually shown, and cannot attribute a freeze to the rung it happened on.</para>
    /// <para>Null means the engine has nothing to report - it has no picture yet, or it does not
    /// describe one at all. The rule reads null as "unknown", never as "the ceiling was respected":
    /// silence from a less-instrumented engine must not be able to look like good news.</para>
    /// </summary>
    VideoRendition? ReadRendition();

    /// <summary>
    /// STRWIN-0401: live metrics for the non-blocking Stream stats overlay. Read on the existing
    /// stats tick without opening or polling anything extra; unavailable fields stay null.
    /// </summary>
    LiveStreamStatsSnapshot? ReadLiveStats();

    /// <summary>
    /// SP-0121: null when this engine can record; otherwise the localization key of the reason it cannot, which the
    /// player shows instead of offering Record. Decided once per engine, before Record is ever offered.
    /// </summary>
    string? RecordUnavailableReason { get; }

    /// <summary>SP-0101: true while the engine is actually writing a recording segment.</summary>
    bool IsRecording { get; }

    /// <summary>
    /// SP-0121: starts a recording segment of the media currently playing. The native work runs off the UI thread
    /// and is serialized against <see cref="Play"/> and teardown. False when the engine could not start one.
    /// </summary>
    Task<bool> StartRecordingAsync(RecordingTarget target);

    /// <summary>
    /// SP-0121: ends the segment being written and returns it for finishing, or null when none was being written.
    /// It does not wait for the file or move it - that is <see cref="RecordingFinisher"/>'s job - and it never
    /// blocks the UI thread.
    /// </summary>
    Task<RecordingSegment?> StopRecordingAsync();

    /// <summary>
    /// SP-0121: raised when something other than <see cref="StopRecordingAsync"/> ended a segment - a re-open, a
    /// stop, teardown. Raised on the thread that ended it, inside the engine's gate, so a handler must only take
    /// the segment and return; it is never raised twice for one segment and never lost to a silent stop (C-03).
    /// </summary>
    event Action<RecordingSegment> RecordingInterrupted;

    /// <summary>
    /// SP-0284 (STREAM-BANK 2.10): whether the engine's own log, since the last <see cref="Play"/>, said it refused
    /// the stream's security certificate. Read where <see cref="EncounteredError"/> is raised - the engine logs the
    /// refusal first - and never afterwards, because the next open starts the question again. An engine whose
    /// certificate refusals are not measured answers false and keeps the ordinary recovery.
    /// </summary>
    bool RejectedCertificate { get; }

    /// <summary>Buffer fill percentage 0..100.</summary>
    event Action<float> BufferingChanged;
    event Action EndReached;
    event Action EncounteredError;
    event Action TracksChanged;
    event Action<Guid, BitmapSource> SnapshotReady;
}

/// <summary>An engine-neutral audio or subtitle track descriptor for the player's track menus.</summary>
internal readonly record struct VideoTrack(int Id, string? Name);
