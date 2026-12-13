using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0341: the controller half of REMOTE-CONTROL 0.11 that Core holds - the outgoing payload of rule 5, the
// wait budgets of rules 13 and 22 as 0.13 settles them, the result frame of item GC in both its shapes, and the
// ring idempotency of a replayed out-of-band cancel (rule 12). Not run between releases (RELEASE item).
public sealed class RemoteControlControllerTests
{
    private const string RequestId = "11111111-2222-4333-8444-555555555555";
    private const string Target = "target-device";

    private static byte[] Payload(string json) => Encoding.UTF8.GetBytes(json);

    [Fact]
    public void TheOutgoingRequestRoundTripsThroughTheTargetReader()
    {
        var payload = RemoteCommandOutgoing.Build("device volume-set",
            new JsonObject { ["level"] = 40, ["mute"] = false }, 300);

        var request = RemoteCommandRequest.TryParse(payload, RequestId, out var refusal);

        Assert.Null(refusal);
        Assert.Equal("device volume-set", request!.Verb);
        Assert.Equal(300, request.TtlSeconds);
        Assert.Equal(["level", "mute"], request.Args.EnumerateObject().Select(member => member.Name));
        var words = RemoteCommandArguments.ToWords(
            AppCommandManifest.Embedded.Find("device volume-set")!, request.Args, RequestId, out var badArgument);
        Assert.Null(badArgument);
        Assert.Equal(["--level", "40", "--mute", "false"], words);
    }

    [Fact]
    public void AnOutgoingRequestAboveTheBoundIsRefusedNotSent()
    {
        var huge = new JsonObject { ["text"] = new string('a', RemoteCommandAnswer.MaximumPayloadBytes) };

        Assert.Throws<ArgumentException>(() => RemoteCommandOutgoing.Build("device notify", huge, 120));
    }

    [Fact]
    public void AnAnswerOfAnotherDeviceIsReadAndNeverCarriesItsMessageToAView()
    {
        var answer = RemoteCommandAnswer.Serialize(AppCommandResponse.Done(RequestId, "done",
            new JsonObject { ["cancelled"] = true }));

        Assert.True(RemoteCommandReply.TryParse(answer, out var reply, out var malformed));
        Assert.False(malformed);
        Assert.Equal(AppCommandStatus.Done, reply!.Status);
        Assert.Equal(AppCommandExit.Done, reply.Exit);
        Assert.Null(reply.Reason);
        Assert.True(reply.Data.GetProperty("cancelled").GetBoolean());

        Assert.False(RemoteCommandReply.TryParse(Payload("""{"v":2,"status":"done","exit":0,"message":"x"}"""), out _, out var badVersion));
        Assert.True(badVersion);
    }

    [Fact]
    public void WaitBudgetsFollowRules13And22As013SettlesThem()
    {
        // Rule 22: effectiveWait = max(15, delaySeconds), 15 to 600 - the countdown floor is inclusive.
        Assert.Equal(15, RemoteCommandWaits.EffectiveWait(0));
        Assert.Equal(15, RemoteCommandWaits.EffectiveWait(-5));
        Assert.Equal(15, RemoteCommandWaits.EffectiveWait(14));
        Assert.Equal(120, RemoteCommandWaits.EffectiveWait(120));
        Assert.Equal(600, RemoteCommandWaits.EffectiveWait(600));
        Assert.Equal(600, RemoteCommandWaits.EffectiveWait(700));

        // Rule 13: an ordinary verb waits timeoutMs plus the 60-second consent margin.
        Assert.Equal(TimeSpan.FromSeconds(90), RemoteCommandWaits.ControllerWait(30_000, 0, devicePower: false));
        // A device-power verb waits effectiveWait plus 60 plus 30 seconds, 690 at most.
        Assert.Equal(TimeSpan.FromSeconds(105), RemoteCommandWaits.ControllerWait(600_000, 0, devicePower: true));
        Assert.Equal(TimeSpan.FromSeconds(690), RemoteCommandWaits.ControllerWait(600_000, 600, devicePower: true));
        // The power margin never widens an ordinary verb's wait.
        Assert.Equal(TimeSpan.FromSeconds(90), RemoteCommandWaits.ControllerWait(30_000, 600, devicePower: false));
    }

    [Fact]
    public void ReadResultReadsBothShapesOfItemGCAndRefusesANeither()
    {
        var box = JsonDocument.Parse(
            $$$"""{"fromDeviceId":"{{{Target}}}","requestId":"{{{RequestId}}}","box":{"v":1,"from":"{{{Target}}}","fromKey":"AA","n":"AA","ct":"AA","keys":[]}}""").RootElement.Clone();
        var sealedResult = ExchangeCommandFrames.ReadResult(box);

        Assert.NotNull(sealedResult);
        Assert.Equal(Target, sealedResult!.FromDeviceId);
        Assert.Equal(RequestId, sealedResult.RequestId);
        Assert.True(sealedResult.Sealed);
        Assert.Null(sealedResult.Reason);

        var reason = JsonDocument.Parse(
            $$"""{"fromDeviceId":"{{Target}}","requestId":"{{RequestId}}","reason":"unavailable"}""").RootElement.Clone();
        var clearResult = ExchangeCommandFrames.ReadResult(reason);

        Assert.NotNull(clearResult);
        Assert.Equal("unavailable", clearResult!.Reason);
        Assert.False(clearResult.Sealed);

        var neither = JsonDocument.Parse(
            $$"""{"fromDeviceId":"{{Target}}","requestId":"{{RequestId}}"}""").RootElement.Clone();
        Assert.Null(ExchangeCommandFrames.ReadResult(neither));

        var stranger = JsonDocument.Parse(
            """{"fromDeviceId":"target-device","requestId":"bad id","reason":"unavailable"}""").RootElement.Clone();
        Assert.Null(ExchangeCommandFrames.ReadResult(stranger));
    }

    [Fact]
    public void ThePowerCancelAnswerIsPowerCancelledRefusedWithExit16()
    {
        var cancelled = RemoteCommandAnswer.PowerCancelled(RequestId);

        Assert.Equal(AppCommandStatus.Refused, cancelled.Status);
        Assert.Equal(AppCommandExit.Stopped, cancelled.ExitCode);
        Assert.Equal(RemoteCommandReason.PowerCancelled, cancelled.Reason);
        var serialized = JsonNode.Parse(RemoteCommandAnswer.Serialize(cancelled))!.AsObject();
        Assert.Equal("power-cancelled", (string)serialized["reason"]!);
    }

    [Fact]
    public void AReplayedCancelAnswersFromTheRingWithoutCancellingAgain()
    {
        // Rule 12: the stored answer of a handled (controllerId, requestId) is what a replay receives.
        var ring = new RemoteCommandRing();
        var stored = Encoding.UTF8.GetString(RemoteCommandAnswer.Serialize(
            AppCommandResponse.Done(RequestId, "The pending power action was stopped.",
                new JsonObject { ["cancelled"] = true })));
        ring.Record("controller-device", RequestId, RemoteCommandWindow.KeepUntil(DateTimeOffset.UtcNow, 120), stored);

        Assert.Equal(stored, ring.AnswerOf("controller-device", RequestId));
        Assert.Null(ring.AnswerOf("another-controller", RequestId));
    }
}
