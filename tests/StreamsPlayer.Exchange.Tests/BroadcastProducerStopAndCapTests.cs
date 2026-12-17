using System.Reflection;
using StreamsPlayer.App;
using StreamsPlayer.Core;

namespace StreamsPlayer.Exchange.Tests;

/// <summary>
/// STRWIN-0417: the restart choice a stop leaves behind (S04-1) and the listener cap the server is told while LAN
/// listeners are served (S04-2, S04-3).
/// </summary>
public sealed partial class ExchangeLoopRecoveryTests
{
    private static Dictionary<BroadcastSource, BroadcastRunningSource> RunningOf(BroadcastProducerService producer) =>
        (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;

    [Theory]
    [InlineData((int)BroadcastStopCause.Person, false)]
    [InlineData((int)BroadcastStopCause.ApplicationExit, true)]
    [InlineData((int)BroadcastStopCause.CaptureLoss, true)]
    [InlineData((int)BroadcastStopCause.StartRollback, true)]
    public async Task ProducerStop_OnlyThePersonsStopUnmakesTheRestartChoice(int cause, bool kept)
    {
        using var scope = new TestDirectory();
        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        var name = BroadcastSources.WireName(BroadcastSource.Screen);
        await producer.UpdateSettingsAsync(settings => settings with { Allowed = true, RestartSources = [name] });
        RunningOf(producer).Add(BroadcastSource.Screen, new()
        {
            Source = BroadcastSource.Screen, BroadcastId = "choice-test", Title = "screen",
            StartedAt = DateTimeOffset.UtcNow, Frames = new AdtsFrameStream()
        });

        await producer.StopAsync(BroadcastSource.Screen, (BroadcastStopCause)cause);

        Assert.Empty(producer.Running);
        Assert.Equal(kept, producer.Settings.RestartSources.Contains(name));
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2, 2, 1)]
    [InlineData(4, 1, 3)]
    public async Task ProducerListenerCap_IsLoweredByLanListenersAndNeverBecomesNoCap(int cap, int lan, int announced)
    {
        using var scope = new TestDirectory();
        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        await producer.UpdateSettingsAsync(settings => settings with { MaxListeners = cap });
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.Screen, BroadcastId = "cap-test", Title = "screen",
            StartedAt = DateTimeOffset.UtcNow, Frames = new AdtsFrameStream(), ExchangeStarted = true, DescriptorJson = "{}"
        };
        RunningOf(producer).Add(state.Source, state);

        typeof(BroadcastProducerService).GetMethod("OnLanListenerCount", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(producer, [state, lan]);

        Assert.Equal(announced, state.AnnouncedMaxListeners);
        RunningOf(producer).Clear();
    }

    [Fact]
    public async Task ProducerListenerCap_ABroadcastStartCountsTheLanListenersAlreadyServed()
    {
        using var scope = new TestDirectory();
        using var certificate = Certificate();
        using var self = ExchangeE2eKeyPair.Generate();
        var announced = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new ScriptedServer(certificate, async (_, tls, token) =>
        {
            using var hello = await ExchangeProtocol.ReadAsync(tls, false, token);
            await ExchangeProtocol.WriteAsync(tls, new
            {
                schemaVersion = 2, type = "welcome", account = "test-login", accountKind = "member",
                publicEndpoint = "localhost:44022", serverVersion = "test",
                features = new[] { "directory", "sealed", "tunnel" }, keepaliveSeconds = 30
            }, false, token);
            while (true)
            {
                using var frame = await ExchangeProtocol.ReadAsync(tls, true, token);
                var type = ExchangeProtocol.String(frame.RootElement, "type");
                if (type == "list")
                {
                    await ExchangeProtocol.WriteAsync(tls, new
                    {
                        schemaVersion = 2, type = "directory", revision = 1,
                        devices = Array.Empty<object>(), broadcasts = Array.Empty<object>()
                    }, true, token);
                }
                if (type == "broadcast-start")
                {
                    announced.TrySetResult(frame.RootElement.GetProperty("maxListeners").GetInt32());
                    var id = frame.RootElement.GetProperty("broadcast").GetProperty("broadcastId").GetString();
                    await ExchangeProtocol.WriteAsync(tls,
                        new { schemaVersion = 2, type = "broadcast-started", broadcastId = id }, true, token);
                }
            }
        });
        scope.Save(Account(server.Port, certificate).WithE2eKey(self));
        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        await producer.UpdateSettingsAsync(settings => settings with { MaxListeners = 4 });
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.Screen, BroadcastId = "cap-start", Title = "screen",
            StartedAt = DateTimeOffset.UtcNow, Frames = new AdtsFrameStream(), LocalPort = 8769,
            LanAddress = "192.168.1.2", OpaqueToken = "0123456789abcdef0123456789abcdef",
            LinkPair = new("listener", "synthetic-link-password"), LastLanListeners = 1
        };
        try
        {
            exchange.Start();
            await Until(() => exchange.StatusKey == "ExchangeOnline");
            RunningOf(producer).Add(state.Source, state);
            await ((Task)typeof(BroadcastProducerService).GetMethod("EstablishOnExchangeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(producer, [state])!).WaitAsync(TimeSpan.FromSeconds(20));

            Assert.Equal(3, await announced.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            await producer.StopAllAsync();
            await exchange.StopAsync();
        }
        server.ThrowIfScriptFailed();
    }
}
