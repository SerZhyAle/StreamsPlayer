using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.App;
using StreamsPlayer.Core;

namespace StreamsPlayer.Exchange.Tests;

/// <summary>STRWIN-0417 (S19-1): a <c>commands</c> read the target refuses keeps the target's reason.</summary>
public sealed partial class ExchangeLoopRecoveryTests
{
    [Fact]
    public async Task S19_1_ARefusedCommandsReadRecordsTheTargetsReason()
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
                schemaVersion = 2, type = "welcome", account = "test-login", accountKind = "member",
                publicEndpoint = "localhost:44022", serverVersion = "test",
                features = new[] { "directory", "sealed", "command" }, keepaliveSeconds = 30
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
                    var forwarded = JsonNode.Parse(frame.RootElement.GetRawText())!;
                    forwarded["fromDeviceId"] = account.DeviceId;
                    var request = ExchangeCommandFrames.ReadRequest(JsonSerializer.SerializeToElement(forwarded))!;
                    var box = ExchangeSealedBoxes.Seal(
                        RemoteCommandAnswer.Serialize(RemoteCommandAnswer.NotPermitted(request.RequestId)),
                        ExchangeSealedContext.CommandResult(request.RequestId), "phone", phone,
                        [new ExchangeSealedRecipient(account.DeviceId, self.PublicPoint)]);
                    await ExchangeProtocol.WriteAsync(tls, new
                    {
                        schemaVersion = 2, type = ExchangeCommandFrames.ResultType, fromDeviceId = "phone",
                        requestId = request.RequestId, box
                    }, true, token);
                }
            }
        });

        scope.Save(account with { Port = server.Port });
        var exchange = new ExchangeSourceService(scope.Path);
        var controller = new RemoteCommandController(exchange, () => AppLanguage.English);
        using var lease = exchange.AcquireDirectory(follow: true);
        try
        {
            exchange.Start();
            await Until(() => exchange.StatusKey == "ExchangeOnline" && exchange.IsDirectoryFresh);

            Assert.Null(await controller.VerbsAsync(Assert.Single(controller.Devices()), CancellationToken.None));
            Assert.Equal("not-permitted", Assert.Single(controller.Sent).Outcome);
        }
        finally
        {
            await exchange.StopAsync().WaitAsync(TimeSpan.FromSeconds(15));
        }

        server.ThrowIfScriptFailed();
    }
}
