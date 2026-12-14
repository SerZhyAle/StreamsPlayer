using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Channels;
using StreamsPlayer.App;
using StreamsPlayer.Core;

namespace StreamsPlayer.Exchange.Tests;

public sealed partial class ExchangeLoopRecoveryTests
{
    [Fact]
    public async Task EncoderAvailableAsync_CatchesUnexpectedExceptionsAndNeverFaults()
    {
        Assert.False(await WindowsVideoBroadcast.EncoderAvailableAsync(() => throw new InvalidCastException("qi failed")));
        Assert.False(await WindowsVideoBroadcast.EncoderAvailableAsync(() => throw new EntryPointNotFoundException("MFStartup")));
    }

    [Fact]
    public async Task PostUploadChunk_OnCompletedChannelAfterOffline_DoesNotReportQueueFullOrRelayLost()
    {
        using var scope = new TestDirectory();
        var exchange = new ExchangeSourceService(scope.Path);
        var lines = new ConcurrentQueue<string>();
        using var producer = new BroadcastProducerService(scope.Path, exchange, diagnostic: lines.Enqueue);
        var chunks = Channel.CreateBounded<BroadcastMediaChunk>(4);
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.Microphone,
            BroadcastId = "offline-race",
            Title = "mic",
            StartedAt = DateTimeOffset.UtcNow,
            Frames = new AdtsFrameStream(),
            UploadChunks = chunks,
            UploadAccepted = true,
            ExchangeStarted = true
        };
        var running = (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;
        running.Add(state.Source, state);
        var post = typeof(BroadcastProducerService).GetMethod(
            "PostUploadChunk",
            BindingFlags.Instance | BindingFlags.NonPublic,
            [typeof(BroadcastRunningSource), typeof(byte[])])!;
        var offline = typeof(BroadcastProducerService).GetMethod("OnSessionOffline", BindingFlags.Instance | BindingFlags.NonPublic)!;

        try
        {
            var writer = Task.Run(() =>
            {
                for (var index = 0; index < 100; index++)
                {
                    post.Invoke(producer, [state, new byte[] { 1, 2, 3 }]);
                }
            });
            offline.Invoke(producer, null);
            await writer;
            post.Invoke(producer, [state, new byte[] { 4, 5, 6 }]);

            Assert.DoesNotContain(lines, line => line.Contains("code=queue-full", StringComparison.Ordinal));
            Assert.Null(state.FailureKey);
        }
        finally
        {
            running.Clear();
        }
    }

    [Fact]
    public async Task CastAndWithdrawLink_DoNotThrowWhenTeardownClearsSealing()
    {
        using var scope = new TestDirectory();
        using var phone = ExchangeE2eKeyPair.Generate();
        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        var sealing = new BroadcastSealing("teardown-cast", "audio/aac");
        var plan = new BroadcastWirePlan("teardown-cast", exchange.Account.DeviceId, "t", BroadcastSource.Microphone,
            "192.168.1.2", 8768, null, "localhost:44022", false, true, null, 44100, 1, 128, Seal: BroadcastSealMode.Record);
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.Microphone,
            BroadcastId = "teardown-cast",
            Title = "t",
            StartedAt = DateTimeOffset.UtcNow,
            Frames = new AdtsFrameStream(),
            Plan = plan,
            DescriptorJson = BroadcastDescriptorWriter.Write(plan),
            ExchangeStarted = true,
            Sealing = sealing
        };
        var running = (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;
        running[BroadcastSource.Microphone] = state;

        var onTunnel = typeof(BroadcastProducerService).GetMethod("OnTunnelRequested", BindingFlags.Instance | BindingFlags.NonPublic)!;
        state.Sealing = null;
        sealing.Dispose();
        onTunnel.Invoke(producer, [new ExchangeTunnelOpen("tunnel-1", "teardown-cast", "https"), CancellationToken.None]);

        running.Clear();
        await producer.WithdrawLinkAsync(BroadcastSource.Microphone);

        var receiver = new ExchangeDeviceRecord("phone", "Phone", true,
            [new ExchangePlayPair("AUDIO_ONLY", "TUNNEL")], phone.PublicPoint, true);
        Assert.False(await producer.CastAsync(BroadcastSource.Microphone, receiver));
    }

    [Fact]
    public async Task StopAllCoreAsync_TearsDownRemainingSourcesEvenIfOneUploadFaults()
    {
        using var scope = new TestDirectory();
        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);

        static int FreePort()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        var port1 = FreePort();
        var server1 = new BroadcastLanServer(new BroadcastLanServerOptions("mic", 128, 0, ["/live-audio"], "audio/aac", IsVideo: false));
        server1.Start(null, port1);

        var port2 = FreePort();
        var server2 = new BroadcastLanServer(new BroadcastLanServerOptions("sys", 128, 0, ["/live-audio"], "audio/aac", IsVideo: false));
        server2.Start(null, port2);

        var first = new BroadcastRunningSource
        {
            Source = BroadcastSource.Microphone,
            BroadcastId = "fault-first",
            Title = "mic",
            StartedAt = DateTimeOffset.UtcNow,
            Frames = new AdtsFrameStream(),
            LanServer = server1,
            LocalPort = port1,
            UploadTask = Task.FromException(new InvalidProgramException("unexpected upload fault"))
        };
        var second = new BroadcastRunningSource
        {
            Source = BroadcastSource.SystemSound,
            BroadcastId = "clean-second",
            Title = "sys",
            StartedAt = DateTimeOffset.UtcNow,
            Frames = new AdtsFrameStream(),
            LanServer = server2,
            LocalPort = port2
        };

        var running = (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;
        running[BroadcastSource.Microphone] = first;
        running[BroadcastSource.SystemSound] = second;

        await producer.StopAllAsync();

        Assert.Empty(producer.Running);
        using var client1 = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client1.ConnectAsync(IPAddress.Loopback, port1));
        using var client2 = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client2.ConnectAsync(IPAddress.Loopback, port2));
    }
}
