using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using StreamsPlayer.App;
using StreamsPlayer.Core;

namespace StreamsPlayer.Exchange.Tests;

/// <summary>
/// STRWIN-0384: scripted TLS and service-level regression tests for S12-4, S16-5, S16-6, and L5.
/// </summary>
public sealed partial class ExchangeLoopRecoveryTests
{
    private sealed class UnserializableEnvelope
    {
        public string Type => throw new ArgumentException("This envelope cannot be serialized.");
    }

    [Fact]
    public async Task S12_4_FailedLocalizedCommandsReadDoesNotPoisonCacheAndRetriesNextOpen()
    {
        using var certificate = Certificate();
        using var scope = new TestDirectory();
        using var self = ExchangeE2eKeyPair.Generate();
        using var phone = ExchangeE2eKeyPair.Generate();
        var account = Account(0, certificate).WithE2eKey(self);
        var localizedAttempts = 0;

        await using var server = new ScriptedServer(certificate, async (_, tls, token) =>
        {
            using var hello = await ExchangeProtocol.ReadAsync(tls, false, token);
            await ExchangeProtocol.WriteAsync(tls, new
            {
                schemaVersion = 2,
                type = "welcome",
                account = "test-login",
                accountKind = "member",
                publicEndpoint = "localhost:44022",
                serverVersion = "test",
                features = new[] { "directory", "sealed", "command" },
                keepaliveSeconds = 30
            }, false, token);

            while (true)
            {
                using var frame = await ExchangeProtocol.ReadAsync(tls, true, token);
                var type = ExchangeProtocol.String(frame.RootElement, "type");
                if (type == "list")
                {
                    await ExchangeProtocol.WriteAsync(tls, new
                    {
                        schemaVersion = 2,
                        type = "directory",
                        revision = 1,
                        devices = new[]
                        {
                            new
                            {
                                deviceId = "phone",
                                deviceName = "Phone",
                                presence = "online",
                                capabilities = new[] { "e2e-v1", "command-v1" },
                                e2eKey = new { v = 1, kem = phone.Kem }
                            }
                        },
                        broadcasts = Array.Empty<object>()
                    }, true, token);
                }
                else if (type == ExchangeCommandFrames.RequestType)
                {
                    // Item GC: the server forwards the controller's frame unchanged and adds fromDeviceId.
                    // ReadRequest reads that second hop; what arrives here is the first, addressed by toDeviceId.
                    var forwarded = JsonNode.Parse(frame.RootElement.GetRawText())!;
                    Assert.Equal("phone", (string?)forwarded["toDeviceId"]);
                    forwarded["fromDeviceId"] = account.DeviceId;
                    var req = ExchangeCommandFrames.ReadRequest(JsonSerializer.SerializeToElement(forwarded))!;
                    var opened = ExchangeSealedBoxes.Open(
                        req.Box, ExchangeSealedContext.Command(req.RequestId), "phone", phone, self.PublicPoint);
                    var parsed = RemoteCommandRequest.TryParse(opened.Payload!, req.RequestId, out var refusal)!;
                    var lang = parsed.Args.TryGetProperty("lang", out var langEl) ? langEl.GetString() : null;
                    if (lang is not null)
                    {
                        var attempt = Interlocked.Increment(ref localizedAttempts);
                        if (attempt == 1)
                        {
                            await ExchangeProtocol.WriteAsync(tls, new
                            {
                                schemaVersion = 2,
                                type = ExchangeCommandFrames.ResultType,
                                fromDeviceId = "phone",
                                requestId = req.RequestId,
                                reason = "unavailable"
                            }, true, token);
                            continue;
                        }
                    }

                    var view = RemoteCommandArguments.RemoteView(
                        AppCommandManifest.EmbeddedBytes.Span,
                        offers: null,
                        accessForVerb: null,
                        titleForVerb: lang == "uk" ? (verb => verb == "show" ? "Показати вікно" : null) : null);
                    var answerBytes = RemoteCommandAnswer.Serialize(AppCommandResponse.Done(req.RequestId, "ok", view));
                    var replyBox = ExchangeSealedBoxes.Seal(
                        answerBytes, ExchangeSealedContext.CommandResult(req.RequestId), "phone", phone,
                        [new ExchangeSealedRecipient(account.DeviceId, self.PublicPoint)]);
                    await ExchangeProtocol.WriteAsync(tls, new
                    {
                        schemaVersion = 2,
                        type = ExchangeCommandFrames.ResultType,
                        fromDeviceId = "phone",
                        requestId = req.RequestId,
                        box = replyBox
                    }, true, token);
                }
            }
        });

        scope.Save(account with { Port = server.Port });
        var exchange = new ExchangeSourceService(scope.Path);
        var controller = new RemoteCommandController(exchange, () => AppLanguage.Ukrainian);
        using var lease = exchange.AcquireDirectory(follow: true);
        try
        {
            exchange.Start();
            await Until(() => exchange.StatusKey == "ExchangeOnline" && exchange.IsDirectoryFresh);
            var target = Assert.Single(controller.Devices());

            var first = await controller.VerbsAsync(target, CancellationToken.None);
            Assert.NotNull(first);
            Assert.Equal("en", first!.LanguageTag);
            Assert.Equal(1, Volatile.Read(ref localizedAttempts));

            var second = await controller.VerbsAsync(target, CancellationToken.None);
            Assert.NotNull(second);
            Assert.Equal("uk", second!.LanguageTag);
            Assert.Equal("Показати вікно", second.Commands.Single(c => c.Name == "show").Remote?.Title);
            Assert.Equal(2, Volatile.Read(ref localizedAttempts));

            var third = await controller.VerbsAsync(target, CancellationToken.None);
            Assert.NotNull(third);
            Assert.Equal("uk", third!.LanguageTag);
            Assert.Equal(2, Volatile.Read(ref localizedAttempts));
        }
        finally
        {
            await exchange.StopAsync().WaitAsync(TimeSpan.FromSeconds(15));
        }

        server.ThrowIfScriptFailed();
    }

    [Fact]
    public async Task S16_5_CancelledCommandPostThrowsInsteadOfReportingUnavailable()
    {
        using var certificate = Certificate();
        using var scope = new TestDirectory();
        using var self = ExchangeE2eKeyPair.Generate();
        using var phone = ExchangeE2eKeyPair.Generate();
        var account = Account(0, certificate).WithE2eKey(self);

        await using var server = new ScriptedServer(certificate, async (_, tls, token) =>
        {
            using var hello = await ExchangeProtocol.ReadAsync(tls, false, token);
            await ExchangeProtocol.WriteAsync(tls, new
            {
                schemaVersion = 2,
                type = "welcome",
                account = "test-login",
                accountKind = "member",
                publicEndpoint = "localhost:44022",
                serverVersion = "test",
                features = new[] { "directory", "sealed", "command" },
                keepaliveSeconds = 30
            }, false, token);

            while (true)
            {
                using var frame = await ExchangeProtocol.ReadAsync(tls, true, token);
                if (ExchangeProtocol.String(frame.RootElement, "type") == "list")
                {
                    await ExchangeProtocol.WriteAsync(tls, new
                    {
                        schemaVersion = 2,
                        type = "directory",
                        revision = 1,
                        devices = new[]
                        {
                            new
                            {
                                deviceId = "phone",
                                deviceName = "Phone",
                                presence = "online",
                                capabilities = new[] { "e2e-v1", "command-v1" },
                                e2eKey = new { v = 1, kem = phone.Kem }
                            }
                        },
                        broadcasts = Array.Empty<object>()
                    }, true, token);
                }
            }
        });

        scope.Save(account with { Port = server.Port });
        var exchange = new ExchangeSourceService(scope.Path);
        using var lease = exchange.AcquireDirectory(follow: true);
        try
        {
            exchange.Start();
            await Until(() => exchange.StatusKey == "ExchangeOnline" && exchange.IsDirectoryFresh);

            // Replace _producerOutgoing with an unread bounded queue so the write stays pending while cancelled.
            var stalledQueue = Channel.CreateBounded<(object Envelope, TaskCompletionSource<bool> Written)>(1);
            typeof(ExchangeSourceService).GetField("_producerOutgoing", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(exchange, stalledQueue);

            var statusEntry = AppCommandManifest.Embedded.Find("status")!;
            using var cts = new CancellationTokenSource();
            var sendTask = exchange.SendCommandAsync("phone", statusEntry, new JsonObject(), 60, 0, cts.Token);
            _ = await stalledQueue.Reader.ReadAsync();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sendTask);

            typeof(ExchangeSourceService).GetField("_producerOutgoing", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(exchange, null);
            var unavailable = await exchange.SendCommandAsync("phone", statusEntry, new JsonObject(), 60, 0, CancellationToken.None);
            Assert.Equal("unavailable", unavailable.Reason);
            Assert.Null(unavailable.Answer);
        }
        finally
        {
            await exchange.StopAsync().WaitAsync(TimeSpan.FromSeconds(15));
        }

        server.ThrowIfScriptFailed();
    }

    [Fact]
    public async Task S16_6_UnexpectedLoopExceptionCompletesQueuedPostAndRecovers()
    {
        using var certificate = Certificate();
        using var scope = new TestDirectory();
        var diagnostics = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var server = new ScriptedServer(certificate, async (index, tls, token) =>
        {
            await Handshake(tls, token);
            await HoldOpen(tls, token);
        });

        scope.Save(Account(server.Port, certificate));
        var service = new ExchangeSourceService(scope.Path, line => diagnostics.Enqueue(line));
        service.Start();
        try
        {
            await Until(() => server.Connections == 1 && service.StatusKey == "ExchangeOnline");

            // Two posts in the loop's queue: a password change the server never answers, and behind it an envelope
            // whose serialization throws on the loop's own write. Bad text cannot inject this fault - the JSON
            // writer puts U+FFFD for a lone surrogate and throws nothing.
            var change = service.ChangePasswordAsync("old-pass".ToCharArray(), "new-pass".ToCharArray(),
                CancellationToken.None);
            var posted = await service.PostControlEnvelopeAsync(new UnserializableEnvelope(), CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(15));
            var result = await change.WaitAsync(TimeSpan.FromSeconds(15));

            Assert.False(posted);
            Assert.False(result.Changed);
            // The posts are answered from inside the session, before the loop's own catch has logged the fault.
            await Until(() => diagnostics.Any(line =>
                line.Contains("EXCHANGE LOOP FAULT type=ArgumentException", StringComparison.Ordinal)));
            await Until(() => server.Connections >= 2 && service.StatusKey == "ExchangeOnline");
        }
        finally
        {
            await service.StopAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }

        server.ThrowIfScriptFailed();
    }

    [Fact]
    public async Task L5_SessionOnlineEstablishIsTrackedAndDrainedOnApplicationExit()
    {
        using var scope = new TestDirectory();
        using var certificate = Certificate();
        using var self = ExchangeE2eKeyPair.Generate();
        using var phone = ExchangeE2eKeyPair.Generate();
        var startReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = new ScriptedServer(certificate, async (_, tls, token) =>
        {
            using var hello = await ExchangeProtocol.ReadAsync(tls, false, token);
            await ExchangeProtocol.WriteAsync(tls, new
            {
                schemaVersion = 2,
                type = "welcome",
                account = "test-login",
                accountKind = "member",
                publicEndpoint = "localhost:44022",
                serverVersion = "test",
                features = new[] { "directory", "sealed", "tunnel" },
                keepaliveSeconds = 30
            }, false, token);

            while (true)
            {
                using var frame = await ExchangeProtocol.ReadAsync(tls, true, token);
                var type = ExchangeProtocol.String(frame.RootElement, "type");
                if (type == "list")
                {
                    await ExchangeProtocol.WriteAsync(tls, KeyDirectory(1, phone.Kem), true, token);
                }
                else if (type == "broadcast-start")
                {
                    startReceived.TrySetResult();
                    var id = ExchangeProtocol.String(frame.RootElement.GetProperty("broadcast"), "broadcastId")!;
                    await ExchangeProtocol.WriteAsync(tls, new
                    {
                        schemaVersion = 2,
                        type = "broadcast-started",
                        broadcastId = id
                    }, true, token);
                }
            }
        });

        scope.Save(Account(server.Port, certificate).WithE2eKey(self));
        var exchange = new ExchangeSourceService(scope.Path);
        using var producer = new BroadcastProducerService(scope.Path, exchange);
        var state = new BroadcastRunningSource
        {
            Source = BroadcastSource.SystemSound,
            BroadcastId = "l5-tracked-source",
            Title = "sys",
            StartedAt = DateTimeOffset.UtcNow,
            Frames = new AdtsFrameStream(),
            LocalPort = FreePort(),
            LanAddress = "192.168.1.2"
        };
        var running = (Dictionary<BroadcastSource, BroadcastRunningSource>)typeof(BroadcastProducerService)
            .GetField("_running", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(producer)!;
        running.Add(state.Source, state);

        try
        {
            exchange.Start();
            await startReceived.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await producer.DrainBackgroundWorkAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True(state.ExchangeStarted);
        }
        finally
        {
            await producer.StopAllAsync(BroadcastStopCause.ApplicationExit).WaitAsync(TimeSpan.FromSeconds(15));
            await exchange.StopAsync().WaitAsync(TimeSpan.FromSeconds(15));
        }

        server.ThrowIfScriptFailed();
    }
}
