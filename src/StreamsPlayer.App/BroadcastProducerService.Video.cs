using System.Net.Sockets;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

internal sealed partial class BroadcastProducerService
{
    internal bool IsGuestOnly => _exchange.Account.Guest
        || _exchange.Account.Token is null && _exchange.Guests.Entries.Count > 0;

    internal string SourceTitle(BroadcastSource source)
    {
        lock (_gate) return _running.TryGetValue(source, out var state) ? state.Title : TitleOf(source);
    }

    private Task<bool>? _videoAvailable;

    /// <summary>Whether Windows' H.264 encoder starts on this PC, asked once; where it does not, the screen and the camera are not offered (requirement 2).</summary>
    internal Task<bool> VideoAvailableAsync()
    {
        lock (_gate) return _videoAvailable ??= WindowsVideoBroadcast.EncoderAvailableAsync();
    }

    // Each source keeps the contract's fixed paths on its own deterministic port, with no fallback on conflict.
    private int SourcePort(BroadcastSource source)
    {
        var port = Settings.LanPort + (int)source;
        return port is >= 1 and <= 65535 ? port : 0;
    }

    private static string BindOwner(BroadcastSource source) => "broadcast-" + source.ToString().ToLowerInvariant();

    /// <summary>The binds one share's server just made: loopback always, the LAN half only while the opt-in is on.</summary>
    private void LogBinds(BroadcastSource source, string? lanAddress, int port)
    {
        ListenerBindLog.Loopback(BindOwner(source), port);
        Diagnose(source, "listener-bound", "scope=loopback | port=" + port);
        if (lanAddress is not null)
        {
            ListenerBindLog.Lan(BindOwner(source), port);
            Diagnose(source, "listener-bound", "scope=lan | port=" + port);
        }
    }

    private async Task<bool> StartVideoAsync(BroadcastSource source, string? lanAddress, CancellationToken cancel)
    {
        var settings = Settings;
        var port = SourcePort(source);
        if (port == 0) { return FailStart(source, "BroadcastPortTaken"); }
        var choices = await Task.Run(() => source == BroadcastSource.Screen
            ? (Monitors: WindowsScreenCapture.Monitors(), Cameras: (IReadOnlyList<WindowsCameraDevice>)[])
            : (Monitors: (IReadOnlyList<WindowsMonitor>)[], Cameras: WindowsCameraCapture.Devices())).ConfigureAwait(false);
        var monitor = settings.MonitorDeviceId is null ? choices.Monitors.FirstOrDefault()
            : choices.Monitors.FirstOrDefault(item => item.Id == settings.MonitorDeviceId);
        var camera = settings.CameraDeviceId is null ? choices.Cameras.FirstOrDefault()
            : choices.Cameras.FirstOrDefault(item => item.Id == settings.CameraDeviceId);
        if (monitor is null && camera is null) { return FailStart(source, "BroadcastDeviceMissing"); }
        var companion = BroadcastSources.CompanionAudio(source, settings);
        var channels = companion == BroadcastSource.SystemSound ? settings.SystemSoundChannels : settings.MicrophoneChannels;
        WindowsAacEncoder? encoder = null;
        try
        {
            if (companion is not null)
                encoder = await Task.Run(() => new WindowsAacEncoder(settings.SampleRate, channels, settings.BitrateKbps)).ConfigureAwait(false);
        }
        catch (InvalidOperationException) { return FailStart(source, "BroadcastEncoderMissing"); }
        WindowsVideoBroadcast? video = null;
        BroadcastLanServer? lan = null;
        BroadcastRunningSource? state = null;
        var registered = false;
        try
        {
            video = new WindowsVideoBroadcast(monitor, camera?.Id, companion is not null);
            var token = ExchangeProtocol.NewDeviceId();
            var title = LocalizationService.Format("BroadcastSourceDevice", TitleOf(source), monitor?.Name ?? camera!.Name);
            lan = new BroadcastLanServer(new(title, settings.BitrateKbps, settings.MaxListeners,
                [BroadcastDescriptorWriter.LanPath(source, token)], BroadcastDescriptorWriter.VideoContentType, true));
            try { lan.Start(lanAddress, port); LogBinds(source, lanAddress, port); }
            catch (SocketException)
            {
                return FailStart(source, "BroadcastPortTaken");
            }
            state = new BroadcastRunningSource
            {
                Source = source, BroadcastId = ExchangeProtocol.NewDeviceId(), Title = title, StartedAt = DateTimeOffset.Now,
                Encoder = encoder, Video = video, OpaqueToken = token, AudioSource = companion,
                Capture = companion is null ? null : new WindowsAudioCapture(companion == BroadcastSource.SystemSound,
                    companion == BroadcastSource.Microphone ? settings.MicrophoneDeviceId : null, settings.SampleRate, channels),
                Frames = new AdtsFrameStream(), SampleRate = settings.SampleRate, Channels = channels, AudioBitrate = settings.BitrateKbps,
                LanServer = lan, LanAddress = lanAddress, LocalPort = port, FormatHeader = video.Header
            };
            lock (_gate)
            {
                _running[source] = state;
                registered = true;
            }
        }
        finally
        {
            if (!registered)
            {
                try { state?.Capture?.Dispose(); }
                finally
                {
                    try { if (lan is not null) await lan.StopAsync().ConfigureAwait(false); }
                    finally
                    {
                        try { if (video is not null) await video.DisposeAsync().ConfigureAwait(false); }
                        finally { encoder?.Dispose(); }
                    }
                }
            }
        }
        state.LinkPair = NewLinkPair(out var generatedLink);
        state.LinkIsGenerated = generatedLink;
        await ApplyProtectionAsync(state).ConfigureAwait(false);
        state.Plan = PlanOf(state, null, false, false, BroadcastSealMode.None);
        state.DescriptorJson = BroadcastDescriptorWriter.Write(state.Plan);
        video.ChunkReady += chunk => OnVideoChunk(state, chunk);
        video.Failed += failure => OnCaptureFailed(state, failure);
        if (state.Capture is { } capture)
        {
            capture.PcmReady += pcm => OnPcm(state, pcm);
            capture.Failed += failure => OnCaptureFailed(state, failure);
        }
        lan.LanListenerCountChanged += count => OnLanListenerCount(state, count);
        lan.ListenerAdmitted += video.RequestKeyframe;
        Changed?.Invoke();
        if (!Settings.Allowed || IsGuestOnly)
        {
            await StopCoreAsync(source, BroadcastStopCause.StartRollback).ConfigureAwait(false);
            return FailStart(source, state.FailureKey ?? (IsGuestOnly ? "BroadcastGuestRefused" : "BroadcastNotAllowed"));
        }
        // The device is opened before anything is announced: a refused Windows permission or a device another program
        // holds then ends here, with a message, and the account's directory never lists a broadcast with no picture.
        // S17-1: the worker hands its exception to StartAsync, so the filter covers all of IsCaptureFailure (permission refusals too).
        // SP-0252: the wait ends on the person's cancel; the worker that opens the device is torn down with the source.
        try { await video.StartAsync().WaitAsync(cancel).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            await StopCoreAsync(source).ConfigureAwait(false);
            var key = CaptureFailureKey(WindowsVideoBroadcast.Failure(exception));
            Diagnose(source, "capture-unavailable", "code=" + key);
            return FailStart(source, key);
        }
        Diagnose(source, "capture-opened");
        state.AudioTime100ns = video.CurrentTime100ns;
        if (state.Capture is { } audioCapture && await audioCapture.StartAsync(cancel).ConfigureAwait(false) is { } audioFailure)
        {
            await StopCoreAsync(source, BroadcastStopCause.CaptureLoss).ConfigureAwait(false);
            return FailStart(source, CaptureFailureKey(audioFailure));
        }
        state.CaptureReady = true;
        await EstablishOnExchangeCoreAsync(state, cancel).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        if (lanAddress is null && !state.ExchangeStarted)
        {
            await StopCoreAsync(source).ConfigureAwait(false);
            return FailStart(source, state.FailureKey ?? "ExchangeUnavailable");
        }
        // R3-1: a start whose capture failed during the announce is not a choice, as in the audio path.
        if (state.CaptureFailure is null) await SaveChosenAsync(source, true).ConfigureAwait(false);
        await PublishDriveAsync().ConfigureAwait(false);
        Changed?.Invoke();
        return true;
    }

    private void OnVideoChunk(BroadcastRunningSource state, BroadcastMediaChunk chunk)
    {
        // Both paths receive the very same MPEG-TS bytes and the same IDR decision.
        state.LanServer?.Enqueue(chunk.Payload, chunk.Joinable);
        PostUploadChunk(state, chunk);
    }

    private async Task ReconfigureLanAsync()
    {
        var address = Settings.LanListening ? ChooseLanAddress() : null;
        List<BroadcastRunningSource> states;
        lock (_gate) states = [.. _running.Values];
        foreach (var state in states)
        {
            try
            {
                var oldAddress = state.LanAddress;
                state.LanServer?.SetLanAddress(address);
                if (oldAddress is not null && oldAddress != address)
                    Diagnose(state.Source, "listener-unbound", "scope=lan | port=" + state.LocalPort);
                if (address is not null && oldAddress != address)
                    Diagnose(state.Source, "listener-bound", "scope=lan | port=" + state.LocalPort);
                state.LanAddress = address;
                if (state.LanServer is not null && address is not null)
                    ListenerBindLog.Lan(BindOwner(state.Source), SourcePort(state.Source));
            }
            catch (SocketException)
            {
                if (state.LanAddress is not null) Diagnose(state.Source, "listener-unbound", "scope=lan | port=" + state.LocalPort);
                state.LanAddress = null;
                Diagnose(state.Source, "listener-bind-refused", "code=BroadcastPortTaken");
                ReportState(state, "BroadcastPortTaken");
            }
            if (state.LanAddress is null && !state.ExchangeStarted)
            {
                await StopCoreAsync(state.Source).ConfigureAwait(false);
                continue;
            }
            RebuildPlan(state);
            UpdateRouteVerdict(state);
            if (state.ExchangeStarted)
            {
                using var timeout = new CancellationTokenSource(EndWriteTimeout);
                await PostRecordAsync(state, "broadcast-update", timeout.Token).ConfigureAwait(false);
            }
        }
        await PublishDriveAsync().ConfigureAwait(false);
    }
}
