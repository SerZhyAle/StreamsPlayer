using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0226 / `DEVICE-EXCHANGE` section 27, the producer's side: a broadcast through the exchange server is sealed to the
/// account's own devices this program lists (item DG), its relay upload carries records (item DL), and its tunnel
/// runs TLS inside (item DM). The layer knows the media type only as a string, so a video source joins it the day
/// SP-0223 builds one. A server that cannot carry sealed content is sent nothing (item DP); the LAN share is unchanged.
/// </summary>
internal sealed partial class BroadcastProducerService
{
    /// <summary>How long a starting broadcast waits for the account's device list before it seals to whom it has (item DG).</summary>
    private static readonly TimeSpan DirectoryWait = TimeSpan.FromSeconds(5);

    /// <summary>How long a replacement upload may take to be accepted before the old one is retired anyway.</summary>
    private static readonly TimeSpan ReplacementWait = TimeSpan.FromSeconds(8);

    private static string MediaTypeOf(BroadcastSource source) =>
        BroadcastSources.IsAudioOnly(source) ? BroadcastDescriptorWriter.AudioContentType : BroadcastDescriptorWriter.VideoContentType;

    private BroadcastWirePlan PlanOf(BroadcastRunningSource state, string? publicEndpoint, bool relay, bool tunnel,
        BroadcastSealMode mode, string? linkGroupKey = null, string? tunnelPin = null) => new(
        state.BroadcastId, _exchange.Account.DeviceId, state.Title, state.Source,
        state.LanAddress, state.LocalPort, state.OpaqueToken, publicEndpoint, relay, tunnel,
        // SP-0200's owner policy pins every leaf, so the descriptor always carries the pin a receiver needs.
        _exchange.Account.Pin,
        state.SampleRate, state.Channels, state.AudioBitrate,
        Seal: mode, LinkGroupKey: linkGroupKey, TunnelPin: tunnelPin,
        HasAudio: state.AudioSource is not null,
        AuthUser: state.Protected ? BroadcastLinkPassword.LinkUser : null);

    /// <summary>
    /// Makes the keys of a broadcast and takes the lease that keeps the device list current while it runs. The list is
    /// fetched because a person started a broadcast (SP-0222 holds): the lease is the producer's own follow of it.
    /// </summary>
    private async Task<BroadcastSealing?> PrepareSealingAsync(BroadcastRunningSource state, CancellationToken cancel)
    {
        var sealing = state.Sealing ??= new BroadcastSealing(state.BroadcastId, MediaTypeOf(state.Source));
        sealing.DirectoryLease ??= _exchange.AcquireDirectory(follow: true);
        Diagnose(state.Source, "directory-awaited");
        if (!await _exchange.WaitForDirectoryAsync(DirectoryWait, cancel).ConfigureAwait(false))
        {
            Diagnose(state.Source, "directory-timed-out");
            ReportState(state, "ExchangeUnavailable");
            return null;
        }
        return sealing;
    }

    /// <summary>
    /// Seals the broadcast's keys - the relay group key of the own devices and the pin of its tunnel leaf - to the devices
    /// the program itself lists, with the capability and a trusted key (items DG and DK). The box goes in the record.
    /// </summary>
    private ExchangeSealedBox? SealRecordBox(BroadcastRunningSource state, BroadcastSealing sealing)
    {
        using var self = _exchange.OwnE2eKey();
        // The own pair joins every box (item DK); a re-seal that left it out would lock the account's own devices out.
        var box = self is null ? null
            : sealing.Sealer.Refresh(_exchange.Account.DeviceId, self, _exchange.SealRecipients(), state.OwnPair).Box;
        if (box is not null) Diagnose(state.Source, "record-sealed", "recipients=" + RecipientNames(box).Length);
        return box;
    }
    /// <summary>The record of `broadcast-start` or `broadcast-update`, with the box it currently carries (item DK).</summary>
    private async Task<bool> PostRecordAsync(BroadcastRunningSource state, string type, CancellationToken cancellationToken)
    {
        if (state.Plan is not { } plan || state.DescriptorJson is not { } descriptor)
        {
            return false;
        }

        var recordBox = state.Sealing?.Sealer.Box;
        var recipientNames = recordBox is null ? Array.Empty<string>() : RecipientNames(recordBox);
        var envelope = new Dictionary<string, object?>
        {
            ["schemaVersion"] = 2,
            ["type"] = type,
            ["broadcast"] = BroadcastDescriptorWriter.BroadcastRecord(plan, descriptor, state.StartedAt, recordBox),
            ["maxListeners"] = state.AnnouncedMaxListeners,
            // Item DV: on every start and update, an empty list included - it is how the relay learns that nobody is asked for a pair.
            ["verifiers"] = BroadcastVerifier.ToEnvelopeMember(state.Verifiers)
        };
        if (type == "broadcast-start" && state.Video is not null)
        {
            // LIVE-BROADCAST 1.11 item AC / DEVICE-EXCHANGE 1.34 item HR: video producer asks for relay listener attach hints.
            envelope["keyframeHint"] = true;
        }
        var posted = type == "broadcast-update"
            ? await _exchange.PostBroadcastUpdateAsync(envelope, cancellationToken).ConfigureAwait(false)
            : await _exchange.PostControlEnvelopeAsync(envelope, cancellationToken).ConfigureAwait(false);
        Diagnose(state.Source, type, "sent=" + posted);
        if (posted && type == "broadcast-update" && recordBox is not null)
        {
            state.RecipientNames = recipientNames;
            UpdateRouteVerdict(state);
        }
        return posted;
    }

    // --- recipients change ----------------------------------------------------------

    /// <summary>
    /// S13: whether the broadcast is still the one in the running table. Stop and StopAll take a state out of the table before
    /// they zero its sealer, so a state that is gone is being torn down and its sealing work has nothing left to do.
    /// </summary>
    private bool IsRunning(BroadcastRunningSource state)
    {
        lock (_gate)
        {
            return _running.TryGetValue(state.Source, out var current) && ReferenceEquals(current, state);
        }
    }

    private void OnDirectoryChanged()
    {
        List<BroadcastRunningSource> states;
        lock (_gate)
        {
            states = [.. _running.Values.Where(state => state.Sealing is not null && state.ExchangeStarted)];
        }

        foreach (var state in states)
        {
            // S13: a refresh that loses the race to teardown ends inside RefreshSealingAsync, so this task never faults unobserved.
            _ = RefreshSealingAsync(state);
        }
    }

    /// <summary>
    /// A device joined, gained the capability, was removed or changed its key (items DG and DK): the box is sealed anew
    /// and sent with `broadcast-update`. When a device is gone the sealer made the own group key anew and began a new
    /// epoch, so what the device held opens nothing from here on; the new ring then goes out by a replacement upload (item DL).
    /// </summary>
    internal async Task<bool> RefreshSealingAsync(BroadcastRunningSource state, bool ensureWritten = false)
    {
        if (state.Sealing is not { } sealing)
        {
            return false;
        }

        await sealing.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // S13: a teardown that took the gate first has zeroed the sealer; a state that left the table seals nothing and posts nothing.
            if (!state.ExchangeStarted || state.Plan is null || !IsRunning(state))
            {
                return false;
            }

            using var self = _exchange.OwnE2eKey();
            if (self is null)
            {
                return false;
            }

            var refresh = sealing.Sealer.Refresh(_exchange.Account.DeviceId, self, _exchange.SealRecipients(), state.OwnPair);
            if (!refresh.Changed)
            {
                if (!ensureWritten)
                {
                    return true;
                }

                // A prior write may have failed; a cast still needs the current box written first.
                using var unchangedTimeout = new CancellationTokenSource(EndWriteTimeout);
                return await PostRecordAsync(state, "broadcast-update", unchangedTimeout.Token).ConfigureAwait(false);
            }

            Diagnose(state.Source, "record-sealed", "recipients=" + (refresh.Box is null ? 0 : RecipientNames(refresh.Box).Length));
            using var timeout = new CancellationTokenSource(EndWriteTimeout);
            var posted = await PostRecordAsync(state, "broadcast-update", timeout.Token).ConfigureAwait(false);
            if (refresh.NewEpoch)
            {
                await ReplaceUploadAsync(state, rotateEpoch: false).ConfigureAwait(false);
            }

            return posted;
        }
        catch (InvalidOperationException) when (!IsRunning(state))
        {
            // S13: teardown zeroed the sealer under this refresh. The sealer now refuses to seal (ObjectDisposedException, or
            // InvalidOperationException once its keys are gone) rather than sealing under a zeroed key; nothing was written
            // unsealed. The broadcast is over, so this is a normal end - not retried, and never an unobserved task fault.
            return false;
        }
        finally
        {
            sealing.Gate.Release();
        }
    }
    /// <summary>
    /// Item N: a second upload from the same device replaces the first; listeners stay connected and continue after the new
    /// header chunk. The new upload is accepted and has written its header chunk before the old one is retired - and the
    /// old one is closed without the zero-length end, which would end the broadcast.
    /// </summary>
    private async Task ReplaceUploadAsync(BroadcastRunningSource state, bool rotateEpoch = true)
    {
        if (!IsRunning(state))
        {
            return;
        }

        Channel<BroadcastMediaChunk>? oldChunks;
        CancellationTokenSource? oldRetire;
        lock (state.UploadGate)
        {
            oldChunks = state.UploadChunks;
            oldRetire = state.UploadRetire;
            // S13: a broadcast that is being torn down gets no replacement upload; it would read a sealer that is zeroed or already gone.
            if (oldChunks is null)
            {
                return;
            }

            state.UploadChunks = null;
        }

        if (rotateEpoch)
        {
            state.Sealing?.Sealer.Relay.NewEpoch();
        }
        StartUpload(state);
        try
        {
            await state.UploadReady.Task.WaitAsync(ReplacementWait).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The new stream did not come up in time; the old one is retired all the same, and the next session repairs it.
        }

        oldChunks.Writer.TryComplete();
        oldRetire?.Cancel();
    }

    // --- the description a person hands out -------------------------------------------

    /// <summary>
    /// The description of a running broadcast for a link, a file or a barcode: the one the record carries, with the keys
    /// of the link's own group key and the tunnel's pin in its sealed endpoints (`LIVE-BROADCAST` item Q). It is a secret
    /// that opens the broadcast - handed by the person, never through the server, never logged.
    /// </summary>
    private string? OutwardDescriptor(BroadcastRunningSource state)
    {
        if (state.Sealing is not { } sealing || state.Plan is not { } plan)
        {
            return state.DescriptorJson;
        }

        var linkKey = sealing.Sealer.LinkKey();
        try
        {
            return BroadcastDescriptorWriter.Write(plan with
            {
                Seal = BroadcastSealMode.Outward,
                LinkGroupKey = linkKey is null ? null : ExchangeBase64Url.Encode(linkKey),
                TunnelPin = sealing.Sealer.Tunnel.Pin
            });
        }
        finally
        {
            if (linkKey is not null)
            {
                CryptographicOperations.ZeroMemory(linkKey);
            }
        }
    }

    /// <summary>
    /// Withdraws the outward link: its group key is dropped, a new one is made for the next link, and a new epoch begins, so
    /// the link already handed out opens nothing from here on (item DL). The new ring goes out by a replacement upload.
    /// </summary>
    internal async Task WithdrawLinkAsync(BroadcastSource source)
    {
        BroadcastRunningSource? state;
        BroadcastSealing? sealing;
        lock (_gate)
        {
            if (!_running.TryGetValue(source, out state) || (sealing = state.Sealing) is null)
            {
                return;
            }
        }

        await sealing.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsRunning(state))
            {
                return;
            }

            sealing.Sealer.WithdrawLink();
            await ReplaceUploadAsync(state, rotateEpoch: false).ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (!IsRunning(state))
        {
            // Teardown removed the source and disposed the sealer concurrently; nothing left to withdraw.
        }
        finally
        {
            sealing.Gate.Release();
        }
    }

}
