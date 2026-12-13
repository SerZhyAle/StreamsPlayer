using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using StreamsPlayer.App;
using StreamsPlayer.Core;

namespace StreamsPlayer.Exchange.Tests;

/// <summary>
/// STRWIN-0239 / DEVICE-EXCHANGE 1.6 items DS to DU:
/// automatic own-account outgoing slot, guest exclusion, immediate announcement on enrollment while live,
/// transient refusal retry on the control stream's keepalive schedule, and live server/state facts.
/// </summary>
public sealed partial class ExchangeLoopRecoveryTests
{
    [Fact]
    public async Task DsDt_MemberEnrolledWhileBroadcastIsLive_AnnouncesImmediatelyOnNewControlStream()
    {
        using var scope = new TestDirectory();
        using var certificate = Certificate();
        using var phone = ExchangeE2eKeyPair.Generate();
        var seen = new ConcurrentQueue<string>();
        await using var server = new ScriptedServer(certificate, async (_, tls, token) =>
        {
            using var enroll = await ExchangeProtocol.ReadAsync(tls, false, token);
            Assert.Equal("enroll", ExchangeProtocol.String(enroll.RootElement, "type"));
            await ExchangeProtocol.WriteAsync(tls, new
            {
                schemaVersion = 2, type = "enrolled", account = "test-login", deviceToken = new string('t', 43),
                accountKind = "member", publicEndpoint = "localhost:44022", serverVersion = "test",
                features = new[] { "directory", "sealed", "tunnel" }, keepaliveSeconds = 30
            }, false, token);

            while (true)
            {
                using var frame = await ExchangeProtocol.ReadAsync(tls, true, token);
                var type = ExchangeProtocol.String(frame.RootElement, "type")!;
                seen.Enqueue(type);
                if (type == "list")
                {
                    await ExchangeProtocol.WriteAsync(tls, KeyDirectory(1, phone.Kem), true, token);
                }
                else if (type == "broadcast-start")
                {
                    var id = ExchangeProtocol.String(frame.RootElement.GetProperty("broadcast"), "broadcastId")!;
                    await ExchangeProtocol.WriteAsync(tls, new { schemaVersion = 2, type = "broadcast-started", broadcastId = id }, true, token);
                }
            }
        });

        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.Screen, BroadcastId = "ds-enroll-live", Title = "screen",
            StartedAt = DateTimeOffset.UtcNow, Frames = new AdtsFrameStream(), LocalPort = 8771,
            LanAddress = "192.168.1.2", OpaqueToken = "0123456789abcdef0123456789abcdef",
            LinkPair = new("listener", "synthetic-link-password")
        };
        var running = (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;
        running.Add(state.Source, state);

        try
        {
            Assert.False(producer.LiveFacts(state.Source)!.HasMemberAccount);
            await exchange.EnrollAsync("localhost", server.Port, "owner-login", pairingCode: false,
                "secret-pass".ToCharArray(), ExchangeProtocol.Fingerprint(certificate.RawData));

            await Until(() => state.ExchangeStarted);

            var facts = producer.LiveFacts(state.Source)!;
            Assert.True(facts.HasMemberAccount);
            Assert.Equal("localhost:" + server.Port, facts.Server);
            Assert.False(facts.Announcing);
            Assert.False(facts.Relaying);
            Assert.Contains("broadcast-start", seen);
        }
        finally
        {
            await producer.StopAllAsync();
            await exchange.StopAsync();
        }

        server.ThrowIfScriptFailed();
    }

    [Fact]
    public async Task Ds_GuestEnrollment_NeverTakesOwnSlotAndNeverAnnouncesBroadcasts()
    {
        using var scope = new TestDirectory();
        using var certificate = Certificate();
        var seen = new ConcurrentQueue<string>();
        await using var server = new ScriptedServer(certificate, async (_, tls, token) =>
        {
            using var enroll = await ExchangeProtocol.ReadAsync(tls, false, token);
            seen.Enqueue(ExchangeProtocol.String(enroll.RootElement, "type")!);
            await ExchangeProtocol.WriteAsync(tls, new
            {
                schemaVersion = 2, type = "enrolled", account = "guest-login", deviceToken = new string('g', 43),
                accountKind = "guest", publicEndpoint = "localhost:44022", serverVersion = "test",
                features = new[] { "directory", "sealed", "tunnel" }, keepaliveSeconds = 30
            }, false, token);

            using var bye = await ExchangeProtocol.ReadAsync(tls, true, token);
            seen.Enqueue(ExchangeProtocol.String(bye.RootElement, "type")!);
        });

        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.Screen, BroadcastId = "ds-guest", Title = "screen",
            StartedAt = DateTimeOffset.UtcNow, Frames = new AdtsFrameStream(), LocalPort = 8772,
            LanAddress = "192.168.1.2", OpaqueToken = "0123456789abcdef0123456789abcdef"
        };
        var running = (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;
        running.Add(state.Source, state);

        try
        {
            await exchange.EnrollAsync("localhost", server.Port, "guest-login", pairingCode: false,
                "secret-pass".ToCharArray(), ExchangeProtocol.Fingerprint(certificate.RawData));

            Assert.False(exchange.HasAccount);
            Assert.True(producer.IsGuestOnly);
            Assert.False(state.ExchangeStarted);
            var facts = producer.LiveFacts(state.Source)!;
            Assert.False(facts.HasMemberAccount);
            Assert.Null(facts.Server);
            Assert.DoesNotContain("broadcast-start", seen);
        }
        finally
        {
            await producer.StopAllAsync();
            await exchange.StopAsync();
        }

        server.ThrowIfScriptFailed();
    }

    [Fact]
    public async Task Ds_PersistedMemberAccount_AutomaticallyAnnouncesOnSessionStart()
    {
        using var scope = new TestDirectory();
        using var certificate = Certificate();
        using var self = ExchangeE2eKeyPair.Generate();
        using var phone = ExchangeE2eKeyPair.Generate();
        var starts = 0;
        await using var server = new ScriptedServer(certificate, async (_, tls, token) =>
        {
            using var hello = await ExchangeProtocol.ReadAsync(tls, false, token);
            Assert.Equal("hello", ExchangeProtocol.String(hello.RootElement, "type"));
            await ExchangeProtocol.WriteAsync(tls, new
            {
                schemaVersion = 2, type = "welcome", account = "test-login", accountKind = "member",
                publicEndpoint = "localhost:44022", serverVersion = "test",
                features = new[] { "directory", "sealed", "tunnel" }, keepaliveSeconds = 30
            }, false, token);
            while (true)
            {
                using var frame = await ExchangeProtocol.ReadAsync(tls, true, token);
                var type = ExchangeProtocol.String(frame.RootElement, "type")!;
                if (type == "list")
                {
                    await ExchangeProtocol.WriteAsync(tls, KeyDirectory(1, phone.Kem), true, token);
                }
                else if (type == "broadcast-start")
                {
                    Interlocked.Increment(ref starts);
                    var id = ExchangeProtocol.String(frame.RootElement.GetProperty("broadcast"), "broadcastId")!;
                    await ExchangeProtocol.WriteAsync(tls, new { schemaVersion = 2, type = "broadcast-started", broadcastId = id }, true, token);
                }
            }
        });

        scope.Save(Account(server.Port, certificate).WithE2eKey(self));
        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.Screen, BroadcastId = "ds-upgrade", Title = "screen",
            StartedAt = DateTimeOffset.UtcNow, Frames = new AdtsFrameStream(), LocalPort = 8773,
            LanAddress = "192.168.1.2", OpaqueToken = "0123456789abcdef0123456789abcdef"
        };
        var running = (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;
        running.Add(state.Source, state);

        try
        {
            exchange.Start();
            await Until(() => state.ExchangeStarted);
            Assert.Equal(1, Volatile.Read(ref starts));
            Assert.True(producer.LiveFacts(state.Source)!.HasMemberAccount);
            Assert.Equal("localhost:" + server.Port, producer.LiveFacts(state.Source)!.Server);
        }
        finally
        {
            await producer.StopAllAsync();
            await exchange.StopAsync();
        }

        server.ThrowIfScriptFailed();
    }

    [Fact]
    public async Task DtDu_TransientStartRefusal_KeepsStreamOpenAndRetriesOnKeepaliveSchedule()
    {
        using var scope = new TestDirectory();
        using var certificate = Certificate();
        using var self = ExchangeE2eKeyPair.Generate();
        using var phone = ExchangeE2eKeyPair.Generate();
        var starts = 0;
        var seen = new ConcurrentQueue<string>();
        await using var server = new ScriptedServer(certificate, async (_, tls, token) =>
        {
            using var hello = await ExchangeProtocol.ReadAsync(tls, false, token);
            await ExchangeProtocol.WriteAsync(tls, new
            {
                schemaVersion = 2, type = "welcome", account = "test-login", accountKind = "member",
                publicEndpoint = "localhost:44022", serverVersion = "test",
                features = new[] { "directory", "sealed", "tunnel" }, keepaliveSeconds = 10
            }, false, token);

            while (true)
            {
                using var frame = await ExchangeProtocol.ReadAsync(tls, true, token);
                var type = ExchangeProtocol.String(frame.RootElement, "type")!;
                seen.Enqueue(type);
                if (type == "list")
                {
                    await ExchangeProtocol.WriteAsync(tls, KeyDirectory(1, phone.Kem), true, token);
                }
                else if (type == "broadcast-start")
                {
                    var attempt = Interlocked.Increment(ref starts);
                    var id = ExchangeProtocol.String(frame.RootElement.GetProperty("broadcast"), "broadcastId")!;
                    if (attempt == 1)
                    {
                        await ExchangeProtocol.WriteAsync(tls, new { schemaVersion = 2, type = "refused", reason = "capacity" }, true, token);
                    }
                    else
                    {
                        await ExchangeProtocol.WriteAsync(tls, new { schemaVersion = 2, type = "broadcast-started", broadcastId = id }, true, token);
                    }
                }
            }
        });

        scope.Save(Account(server.Port, certificate).WithE2eKey(self));
        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.Screen, BroadcastId = "dt-retry", Title = "screen",
            StartedAt = DateTimeOffset.UtcNow, Frames = new AdtsFrameStream(), LocalPort = 8774,
            LanAddress = "192.168.1.2", OpaqueToken = "0123456789abcdef0123456789abcdef"
        };
        var running = (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;
        running.Add(state.Source, state);

        try
        {
            exchange.Start();
            await Until(() => Volatile.Read(ref starts) == 1 && state.RetryOnSchedule);
            Assert.False(state.ExchangeStarted);
            Assert.Equal("ExchangeCapacity", state.FailureKey);
            Assert.Equal(1, server.Connections);

            // Next keepalive tick on the same open control stream retries broadcast-start and succeeds.
            await Until(() => state.ExchangeStarted);
            Assert.Equal(2, Volatile.Read(ref starts));
            Assert.Equal(1, server.Connections);
            Assert.Null(state.FailureKey);
            Assert.False(state.RetryOnSchedule);
            Assert.Equal("localhost:" + server.Port, producer.LiveFacts(state.Source)!.Server);
        }
        finally
        {
            await producer.StopAllAsync();
            await exchange.StopAsync();
        }

        server.ThrowIfScriptFailed();
    }

    [Fact]
    public void Du_LiveFacts_DistinguishLocalOnlyAnnouncingAndRelayingStatesWithoutLeakingSecrets()
    {
        using var scope = new TestDirectory();
        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.Screen, BroadcastId = "du-facts", Title = "screen",
            StartedAt = DateTimeOffset.UtcNow, Frames = new AdtsFrameStream(), LocalPort = 8775,
            LanAddress = "192.168.1.2", OpaqueToken = "0123456789abcdef0123456789abcdef",
            LinkPair = new("listener", "super-secret-link-password")
        };
        var running = (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;
        running.Add(state.Source, state);

        var localOnly = producer.LiveFacts(state.Source)!;
        Assert.False(localOnly.HasMemberAccount);
        Assert.False(localOnly.Announcing);
        Assert.Null(localOnly.Server);
        Assert.False(localOnly.Relaying);

        state.Announcing = true;
        state.PendingServer = "exchange.example.test:44022";
        var announcing = producer.LiveFacts(state.Source)!;
        Assert.True(announcing.Announcing);
        Assert.Equal("exchange.example.test:44022", announcing.PendingServer);
        Assert.Null(announcing.Server);

        state.Announcing = false;
        state.ExchangeStarted = true;
        state.AnnouncedServer = "exchange.example.test:44022";
        state.UploadAccepted = true;
        var relaying = producer.LiveFacts(state.Source)!;
        Assert.Equal("exchange.example.test:44022", relaying.Server);
        Assert.True(relaying.Relaying);
        Assert.DoesNotContain("super-secret-link-password", relaying.ToString());
        Assert.DoesNotContain(state.OpaqueToken, relaying.ToString());
    }
}
