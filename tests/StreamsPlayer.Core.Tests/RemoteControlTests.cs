using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0303: the target side of REMOTE-CONTROL 0.4 that Core holds - cases R1 to R7 and R12 by unit test. The App's
// one-at-a-time worker and the 60-second prompt are the owner's two-device rung (D8); here the decision it runs on.
public sealed class RemoteControlTests
{
    private const string RequestId = "11111111-2222-4333-8444-555555555555";
    private const string Controller = "controller-device";
    private const string Stranger = "stranger-device";

    private static readonly AppCommandManifest Manifest = AppCommandManifest.Embedded;

    // STRWIN-0341: the 0.11 device verbs joined the remote slice at cliVersion 1.4 (rule 19; flashlight and
    // dnd-set are omitted on Windows, rule 20).
    private static readonly string[] DeviceVerbs =
        ["device status", "device volume-get", "device volume-set", "device media-control", "device lock", "device screen-off", "device keep-awake", "device brightness-set", "device notify", "device ring", "device sleep", "device hibernate", "device power-cancel", "device restart", "device shutdown"];

    // STRWIN-0342: the player's own normal verbs and the two of rules 26 and 27, at cliVersion 1.5.
    private static readonly string[] Verbs015 =
        ["open file", "playback toggle", "playback next", "playback previous", "window set", "window full-screen", "device screenshot", "device exec"];

    // STRWIN-0359: REMOTE-CONTROL 0.15 exchange status and broadcast list verbs, at cliVersion 1.6.
    private static readonly string[] Verbs016 =
        ["exchange status", "broadcast list"];

    private static readonly string[] RemoteSlice =
        ["commands", "version", "status", "show", "quit", "play", "playback stop", "playback pause", "playback resume", "volume set", "broadcast start", "broadcast stop", .. DeviceVerbs, .. Verbs015, .. Verbs016];

    private static RemoteControlSettings Listening(RemoteControllerGrant? grant = null) =>
        new(true, [grant ?? RemoteControllerGrant.Ticked(Controller, "Phone")]);

    private static RemoteDecision Decide(RemoteControlSettings settings, string verb, string controller = Controller) =>
        RemoteControlPolicy.Decide(RequestId, settings, controller, verb, Manifest);

    private static JsonElement Args(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static byte[] Payload(string json) => Encoding.UTF8.GetBytes(json);

    private static string Now(int offsetSeconds = 0) =>
        DateTimeOffset.UtcNow.AddSeconds(offsetSeconds).ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    // ----- the manifest member of rule 7 (A1) -------------------------------------------------------------------

    // Rule 12 across a restart: these verbs never run on the strength of a ring that is only in memory.
    [Theory]
    [InlineData("quit", RemoteRiskClass.Safe, true)]
    [InlineData("device restart", RemoteRiskClass.DevicePower, true)]
    [InlineData("device shutdown", RemoteRiskClass.DevicePower, true)]
    [InlineData("device sleep", RemoteRiskClass.DevicePower, true)]
    [InlineData("device hibernate", RemoteRiskClass.DevicePower, true)]
    [InlineData("device lock", RemoteRiskClass.DevicePower, true)]
    [InlineData("device screen-off", RemoteRiskClass.DevicePower, true)]
    [InlineData("device exec", RemoteRiskClass.RunsCode, true)]
    [InlineData("status", RemoteRiskClass.Safe, false)]
    [InlineData("device volume-set", RemoteRiskClass.WritesUserData, false)]
    public void AVerbThatActsOnTheMachineNeedsItsRequestOnDisk(string verb, string riskClass, bool expected) =>
        Assert.Equal(expected, RemoteRiskClass.NeedsRingOnDisk(riskClass, verb));

    [Fact]
    public void ExactlyTheRemoteSliceIsRemoteAndEachConfirmsByGrant()
    {
        var remote = Manifest.Commands.Where(command => command.Remote is not null).Select(command => command.Name).ToArray();

        Assert.Equal(RemoteSlice, remote);
        Assert.All(Manifest.Commands.Where(command => command.Remote is not null), command =>
        {
            Assert.Equal(AppCommandRemote.ConfirmGrant, command.Remote!.Confirm);
            if (command.Name == AppBroadcastCommands.StartVerb)
            {
                Assert.Equal(RemoteRiskClass.LeavesMachine, command.Risk);
                Assert.Equal("1.3", command.Remote.Since);
            }
            else if (command.Name == AppBroadcastCommands.StopVerb)
            {
                Assert.Equal(RemoteRiskClass.Safe, command.Risk);
                Assert.Equal("1.3", command.Remote.Since);
            }
            else if (DeviceVerbs.Contains(command.Name))
            {
                // Rule 19's table: the power and screen verbs are of the fifth class (rule 21), the rest safe.
                Assert.Equal(DeviceVerbs.IndexOf(command.Name) is 4 or 5 or 10 or 11 or 13 or 14
                    ? RemoteRiskClass.DevicePower : RemoteRiskClass.Safe, command.Risk);
                Assert.Equal("1.4", command.Remote.Since);
            }
            else if (Verbs015.Contains(command.Name))
            {
                Assert.Equal(command.Name switch
                {
                    "open file" or "device screenshot" => RemoteRiskClass.ReadsUserData,
                    "device exec" => RemoteRiskClass.RunsCode,
                    _ => RemoteRiskClass.Safe
                }, command.Risk);
                Assert.Equal("1.5", command.Remote.Since);
            }
            else if (Verbs016.Contains(command.Name))
            {
                Assert.Equal(RemoteRiskClass.Safe, command.Risk);
                Assert.Equal("1.6", command.Remote.Since);
            }
            else
            {
                Assert.Equal(RemoteRiskClass.Safe, command.Risk);
                Assert.Equal("1.1", command.Remote.Since);
            }
        });
        Assert.Equal("1.7", Manifest.CliVersion);
    }

    [Fact]
    public void TheRemoteViewListsOnlyRemoteEntriesWithoutLocalPathOrJsonOptions()
    {
        var view = RemoteCommandArguments.RemoteView(AppCommandManifest.EmbeddedBytes.Span);
        var commands = view["commands"]!.AsArray().OfType<JsonObject>().ToArray();

        Assert.Equal(RemoteSlice, commands.Select(command => command["name"]!.GetValue<string>()));
        var options = commands.SelectMany(command => command["args"]!.AsArray().OfType<JsonObject>()).ToArray();
        // STRWIN-0342: the one path another device may pass is the file `open file` reads as data.
        var path = Assert.Single(options, option => option["kind"]!.GetValue<string>() == RemoteCommandArguments.PathKind);
        Assert.True(path["remoteData"]!.GetValue<bool>());
        Assert.DoesNotContain(options, option => option["name"]!.GetValue<string>() == RemoteCommandArguments.JsonOption);
        Assert.Contains(options, option => option["name"]!.GetValue<string>() == "url");
        Assert.Contains(options, option => option["name"]!.GetValue<string>() == "source");
    }

    [Fact]
    public void BroadcastStopRunsWithSafeGrantWhileBroadcastStartRequiresLeavesMachineGrant()
    {
        var ticked = RemoteControllerGrant.Ticked(Controller, "Phone");

        var stopDecision = Decide(Listening(ticked), AppBroadcastCommands.StopVerb);
        var missingGrant = Decide(Listening(ticked), AppBroadcastCommands.StartVerb);

        Assert.Equal(RemoteDecisionKind.Run, stopDecision.Kind);
        Assert.Equal(RemoteDecisionKind.Refuse, missingGrant.Kind);
        Assert.Equal(RemoteCommandReason.NotPermitted, missingGrant.Refusal!.Reason);
        Assert.Equal(AppCommandExit.Permission, missingGrant.Refusal.ExitCode);

        var askGrant = ticked.With(RemoteRiskClass.LeavesMachine, RemoteConsent.DefaultFor(RemoteRiskClass.LeavesMachine));
        Assert.Equal(RemoteConsent.Ask, RemoteConsent.DefaultFor(RemoteRiskClass.LeavesMachine));
        Assert.Equal(RemoteDecisionKind.Ask, Decide(Listening(askGrant), AppBroadcastCommands.StartVerb).Kind);

        var alwaysGrant = ticked.With(RemoteRiskClass.LeavesMachine, RemoteConsent.Always);
        Assert.Equal(RemoteDecisionKind.Run, Decide(Listening(alwaysGrant), AppBroadcastCommands.StartVerb).Kind);
    }

    [Fact]
    public void RemoteBroadcastArgumentsTranslateToLocalWordsAndRefuseConsoleOptions()
    {
        var startEntry = Manifest.Find(AppBroadcastCommands.StartVerb)!;
        var stopEntry = Manifest.Find(AppBroadcastCommands.StopVerb)!;

        var startWords = RemoteCommandArguments.ToWords(startEntry, Args("""{"source":"mic"}"""), RequestId, out var startRefusal);
        var startParse = AppCommandLine.Parse(["broadcast", "start", .. startWords!], Manifest);
        Assert.Null(startRefusal);
        Assert.Equal(["--source", "mic"], startWords);
        Assert.Equal(AppCommandParseKind.Verb, startParse.Kind);

        var stopWords = RemoteCommandArguments.ToWords(stopEntry, Args("""{"all":true}"""), RequestId, out var stopRefusal);
        var stopParse = AppCommandLine.Parse(["broadcast", "stop", .. stopWords!], Manifest);
        Assert.Null(stopRefusal);
        Assert.Equal(["--all", "true"], stopWords);
        Assert.Equal(AppCommandParseKind.Verb, stopParse.Kind);

        Assert.Null(RemoteCommandArguments.ToWords(startEntry, Args("""{"source":"mic","json":true}"""), RequestId, out var jsonRefusal));
        Assert.Equal(AppCommandReason.BadArgument, jsonRefusal!.Reason);

        Assert.Null(RemoteCommandArguments.ToWords(startEntry, Args("""{"source":"mic","result":"C:\\out.json"}"""), RequestId, out var pathRefusal));
        Assert.Equal(AppCommandReason.BadArgument, pathRefusal!.Reason);
    }

    // ----- R1 to R3: the switch, the controller, the class --------------------------------------------------------

    [Fact]
    public void R1_SwitchOffIsNotPermittedEvenForATickedController()
    {
        var settings = Listening() with { Listening = false };

        var decision = Decide(settings, "show");

        Assert.Equal(RemoteDecisionKind.Refuse, decision.Kind);
        Assert.Equal(RemoteCommandReason.NotPermitted, decision.Refusal!.Reason);
        Assert.Equal(AppCommandExit.Permission, decision.Refusal.ExitCode);
    }

    [Fact]
    public void AbsentSettingsAreOffWithNoGrants()
    {
        Assert.False(RemoteControlSettings.Off.Listening);
        Assert.Empty(RemoteControlSettings.Off.Grants);
        Assert.Equal(RemoteCommandReason.NotPermitted, Decide(RemoteControlSettings.Off, "status").Refusal!.Reason);
    }

    [Fact]
    public void R2_AControllerThatIsNotTickedIsNotPermittedAndLearnsNoVerb()
    {
        var known = Decide(Listening(), "show", Stranger);
        var unknown = Decide(Listening(), "no-such-verb", Stranger);

        Assert.Equal(RemoteCommandReason.NotPermitted, known.Refusal!.Reason);
        Assert.Equal(RemoteCommandReason.NotPermitted, unknown.Refusal!.Reason);
    }

    [Fact]
    public void R3_AClassThatIsNotGrantedIsNotPermitted()
    {
        var grant = RemoteControllerGrant.Ticked(Controller, "Phone").With(RemoteRiskClass.Safe, null);

        var decision = Decide(Listening(grant), "playback pause");

        Assert.Equal(RemoteDecisionKind.Refuse, decision.Kind);
        Assert.Equal(RemoteCommandReason.NotPermitted, decision.Refusal!.Reason);
    }

    [Fact]
    public void ATickedControllerGetsSafeAlwaysAndNothingElse()
    {
        var grant = RemoteControllerGrant.Ticked(Controller, "Phone");

        Assert.Equal([RemoteRiskClass.Safe], grant.Classes.Keys);
        Assert.Equal(RemoteConsent.Always, grant.ConsentFor(RemoteRiskClass.Safe));
        Assert.Equal(RemoteConsent.Ask, RemoteConsent.DefaultFor(RemoteRiskClass.ReadsUserData));
        Assert.Equal(RemoteDecisionKind.Run, Decide(Listening(grant), "volume set").Kind);
    }

    // ----- R4: consent ------------------------------------------------------------------------------------------

    [Fact]
    public void R4_AskConsentAsksAndTheDeclinedAnswerIsRefusedWithExit16()
    {
        var grant = RemoteControllerGrant.Ticked(Controller, "Phone").With(RemoteRiskClass.Safe, RemoteConsent.Ask);

        var decision = Decide(Listening(grant), "quit");
        var declined = RemoteCommandAnswer.Declined(RequestId);

        Assert.Equal(RemoteDecisionKind.Ask, decision.Kind);
        Assert.Equal("quit", decision.Entry!.Name);
        Assert.Equal(RemoteCommandReason.Declined, declined.Reason);
        Assert.Equal(AppCommandExit.Stopped, declined.ExitCode);
    }

    // ----- R5: verbs and arguments ------------------------------------------------------------------------------

    [Theory]
    [InlineData("record start")]
    [InlineData("playback status")]
    [InlineData("channel add")]
    [InlineData("no-such-verb")]
    public void R5_AVerbOutsideTheRemoteSetOrTheManifestIsUnknown(string verb)
    {
        var decision = Decide(Listening(), verb);

        Assert.Equal(RemoteDecisionKind.Refuse, decision.Kind);
        Assert.Equal(AppCommandReason.UnknownVerb, decision.Refusal!.Reason);
        Assert.Equal(AppCommandExit.Usage, decision.Refusal.ExitCode);
    }

    [Theory]
    [InlineData("volume set", """{"loud":true}""")]
    [InlineData("play", """{"file":"C:\\Users\\a.mp3"}""")]
    [InlineData("play", """{"result":"C:\\out.json"}""")]
    [InlineData("play", """{"json":true}""")]
    [InlineData("volume set", """{"level":"high"}""")]
    public void R5_AnUnknownPathOutputOrMistypedMemberIsABadArgument(string verb, string args)
    {
        var entry = Manifest.Find(verb)!;

        var words = RemoteCommandArguments.ToWords(entry, Args(args), RequestId, out var refusal);

        Assert.Null(words);
        Assert.Equal(AppCommandReason.BadArgument, refusal!.Reason);
    }

    [Fact]
    public void R5_RemoteArgumentsBecomeTheWordsTheLocalParserReads()
    {
        var entry = Manifest.Find("volume set")!;

        var words = RemoteCommandArguments.ToWords(entry, Args("""{"level":40,"target":"video","muted":false}"""), RequestId, out var refusal);
        var parse = AppCommandLine.Parse(["volume", "set", .. words!], Manifest);

        Assert.Null(refusal);
        Assert.Equal(["--level", "40", "--target", "video", "--muted", "false"], words);
        Assert.Equal(AppCommandParseKind.Verb, parse.Kind);
    }

    // ----- R6: the payload --------------------------------------------------------------------------------------

    [Fact]
    public void R6_AVersionAboveOneIsASchemaRefusal()
    {
        var request = RemoteCommandRequest.TryParse(Payload($$"""{"v":2,"verb":"show","issuedAt":"{{Now()}}"}"""), RequestId, out var refusal);

        Assert.Null(request);
        Assert.Equal(AppCommandReason.Schema, refusal!.Reason);
    }

    [Theory]
    [InlineData("""{"v":1,"verb":"show","issuedAt":"2026-11-20T10:00:00Z","extra":1}""")]
    [InlineData("""{"v":1,"verb":"show"}""")]
    [InlineData("""{"v":1,"verb":"show","issuedAt":"2026-11-20T10:00:00Z","ttlSeconds":5}""")]
    [InlineData("""{"v":1,"verb":"show","issuedAt":"2026-11-20T10:00:00Z","args":[]}""")]
    [InlineData("""[1]""")]
    public void R6_AMalformedRequestIsABadArgument(string json)
    {
        var request = RemoteCommandRequest.TryParse(Payload(json), RequestId, out var refusal);

        Assert.Null(request);
        Assert.Equal(AppCommandReason.BadArgument, refusal!.Reason);
    }

    [Fact]
    public void R6_AWellFormedRequestIsReadWithTheDefaultTimeToLive()
    {
        var request = RemoteCommandRequest.TryParse(
            Payload($$"""{"v":1,"verb":"playback pause","issuedAt":"{{Now()}}"}"""), RequestId, out var refusal);

        Assert.Null(refusal);
        Assert.Equal("playback pause", request!.Verb);
        Assert.Equal(RemoteCommandRequest.DefaultTtlSeconds, request.TtlSeconds);
    }

    [Fact]
    public void AnAnswerAboveTheCapDropsDataAndSaysItWasTruncated()
    {
        var data = new JsonObject { ["small"] = "x", ["large"] = new string('a', RemoteCommandAnswer.MaximumPayloadBytes) };

        var bytes = RemoteCommandAnswer.Serialize(AppCommandResponse.Done(RequestId, "done", data));
        var answer = JsonNode.Parse(bytes)!.AsObject();

        Assert.True(bytes.Length <= RemoteCommandAnswer.MaximumPayloadBytes);
        Assert.True(answer["truncated"]!.GetValue<bool>());
        Assert.Equal("x", answer["data"]!["small"]!.GetValue<string>());
        Assert.Null(answer["data"]!["large"]);
    }

    // ----- R7: the time window ----------------------------------------------------------------------------------

    [Fact]
    public void R7_ARequestOutsideItsWindowIsExpired()
    {
        var now = DateTimeOffset.UtcNow;

        Assert.True(RemoteCommandWindow.IsExpired(now.AddSeconds(-(120 + RemoteCommandWindow.ClockAllowance + 1)), 120, now));
        Assert.True(RemoteCommandWindow.IsExpired(now.AddSeconds(RemoteCommandWindow.ClockAllowance + 1), 120, now));
        Assert.False(RemoteCommandWindow.IsExpired(now.AddSeconds(-60), 120, now));
        Assert.False(RemoteCommandWindow.IsExpired(now.AddSeconds(RemoteCommandWindow.ClockAllowance - 1), 120, now));
        Assert.Equal(RemoteCommandReason.Expired, RemoteCommandAnswer.Expired(RequestId).Reason);
    }

    [Fact]
    public void R7_ExtremeTimestampsAreExpiredWithoutThrowing()
    {
        var now = DateTimeOffset.UtcNow;
        var parsed = RemoteCommandRequest.TryParse(
            Payload("""{"v":1,"verb":"status","issuedAt":"9999-12-31T23:59:59Z","ttlSeconds":600}"""),
            RequestId, out var refusal);

        Assert.Null(refusal);
        Assert.NotNull(parsed);
        Assert.True(RemoteCommandWindow.IsExpired(parsed!.IssuedAt, parsed.TtlSeconds, now));
        Assert.Equal(DateTimeOffset.MaxValue, RemoteCommandWindow.KeepUntil(parsed.IssuedAt, parsed.TtlSeconds));
        Assert.True(RemoteCommandWindow.IsExpired(DateTimeOffset.MaxValue, 600, now));
        Assert.Equal(DateTimeOffset.MaxValue, RemoteCommandWindow.KeepUntil(DateTimeOffset.MaxValue, 600));
        Assert.True(RemoteCommandWindow.IsExpired(DateTimeOffset.MinValue, 600, now));
    }

    // ----- R12: the ring, also across a restart -----------------------------------------------------------------

    [Fact]
    public async Task R12_TheSameRequestIdIsAnsweredFromTheRingAlsoAfterItIsReloadedFromDisk()
    {
        var directory = Path.Combine(Path.GetTempPath(), "strwin0303-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RemoteControlStore(directory);
            var ring = new RemoteCommandRing();
            var keepUntil = RemoteCommandWindow.KeepUntil(DateTimeOffset.UtcNow, 120);
            ring.Record(Controller, RequestId, keepUntil, """{"v":1,"status":"done"}""");
            Assert.True(await store.SaveRingAsync(ring));

            var reloaded = await new RemoteControlStore(directory).LoadRingAsync();

            Assert.Equal("""{"v":1,"status":"done"}""", reloaded.AnswerOf(Controller, RequestId));
            Assert.Null(reloaded.AnswerOf(Stranger, RequestId));
            Assert.False(reloaded.Prune(DateTimeOffset.UtcNow));
            Assert.True(reloaded.Prune(keepUntil.AddSeconds(1)));
            Assert.Null(reloaded.AnswerOf(Controller, RequestId));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AnUnreadableSettingsDocumentReadsAsOffAndIsNotSavedOver()
    {
        var directory = Path.Combine(Path.GetTempPath(), "strwin0303-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, RemoteControlStore.SettingsFileName);
            await File.WriteAllTextAsync(path, "{ not json");
            var store = new RemoteControlStore(directory);

            var settings = await store.LoadSettingsAsync();
            var saved = await store.SaveSettingsAsync(Listening());

            Assert.False(settings.Listening);
            Assert.False(saved);
            Assert.Equal("{ not json", await File.ReadAllTextAsync(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AnUnreadableRingDocumentReadsEmptyAndIsNotSavedOver()
    {
        var directory = Path.Combine(Path.GetTempPath(), "strwin0383-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, RemoteControlStore.RingFileName);
            await File.WriteAllTextAsync(path, "{ not json");
            var store = new RemoteControlStore(directory);

            var ring = await store.LoadRingAsync();
            ring.Record(Controller, RequestId, RemoteCommandWindow.KeepUntil(DateTimeOffset.UtcNow, 120), """{"v":1}""");
            var saved = await store.SaveRingAsync(ring);

            Assert.Equal(1, ring.Count);
            Assert.False(saved);
            Assert.Equal("{ not json", await File.ReadAllTextAsync(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SettingsRoundTripAndAnUnknownClassOrConsentIsDropped()
    {
        var directory = Path.Combine(Path.GetTempPath(), "strwin0303-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RemoteControlStore(directory);
            var grant = new RemoteControllerGrant(Controller, "Phone", new Dictionary<string, string>
            {
                [RemoteRiskClass.Safe] = RemoteConsent.Ask,
                ["root"] = RemoteConsent.Always,
                [RemoteRiskClass.ReadsUserData] = "sometimes"
            });
            Assert.True(await store.SaveSettingsAsync(new RemoteControlSettings(true, [grant, grant])));

            var loaded = await new RemoteControlStore(directory).LoadSettingsAsync();

            Assert.True(loaded.Listening);
            var only = Assert.Single(loaded.Grants);
            Assert.Equal([RemoteRiskClass.Safe], only.Classes.Keys);
            Assert.Equal(RemoteConsent.Ask, only.ConsentFor(RemoteRiskClass.Safe));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void ARevokedControllerDropsOutWithItsGrants()
    {
        var settings = new RemoteControlSettings(true,
            [RemoteControllerGrant.Ticked(Controller, "Phone"), RemoteControllerGrant.Ticked(Stranger, "Old tablet")]);

        var kept = settings.Retaining(new HashSet<string>(StringComparer.Ordinal) { Controller });

        Assert.Equal([Controller], kept.Grants.Select(grant => grant.DeviceId));
    }

    // ----- rule 11: the log -------------------------------------------------------------------------------------

    [Fact]
    public void TheLogKeepsTheLastEntriesAndRedactsEveryValue()
    {
        var log = new RemoteCommandLog();
        for (var index = 0; index < RemoteCommandLog.MaximumEntries + 3; index++)
        {
            log.Add(new RemoteCommandLogEntry(DateTimeOffset.UtcNow, "Phone", Controller, true, "show", RemoteRiskClass.Safe,
                AppCommandStatus.Done, index, RemoteCommandLog.RedactedArguments(["url"])));
        }

        Assert.Equal(RemoteCommandLog.MaximumEntries, log.Entries.Count);
        Assert.Equal(RemoteCommandLog.MaximumEntries + 2, log.Latest(1)[0].Exit);
        Assert.Equal(["--url=<redacted>"], log.Entries[0].Arguments);
    }

    [Fact]
    public async Task SealedFailedFloodCoalescesAndNeverEvictsVerifiedEntries()
    {
        var directory = Path.Combine(Path.GetTempPath(), "strwin0383-" + Guid.NewGuid().ToString("N"));
        try
        {
            var log = new RemoteCommandLog();
            var start = DateTimeOffset.UtcNow.AddMinutes(-10);
            log.Add(new RemoteCommandLogEntry(start, "Phone", Controller, true, "status", RemoteRiskClass.Safe,
                AppCommandStatus.Done, AppCommandExit.Done, []));

            for (var index = 0; index < RemoteCommandLog.MaximumUnverifiedEntries + 50; index++)
            {
                log.Record(new RemoteCommandLogEntry(start.AddSeconds(index + 1),
                    string.Empty, "other-hostile-" + index, false, string.Empty, string.Empty,
                    RemoteCommandLog.SealedFailed, 0, []));
            }

            for (var index = 0; index < RemoteCommandLog.MaximumEntries; index++)
            {
                Assert.Equal(index == 0, log.Record(new RemoteCommandLogEntry(start.AddSeconds(1000 + index),
                    string.Empty, "hostile-device", false, string.Empty, string.Empty,
                    RemoteCommandLog.SealedFailed, 0, [])));
            }

            var verified = Assert.Single(log.Entries, entry => entry.Verified);
            Assert.Equal(Controller, verified.ControllerId);
            var coalesced = Assert.Single(log.Entries, entry => !entry.Verified && entry.ControllerId == "hostile-device");
            Assert.Equal([$"count={RemoteCommandLog.MaximumEntries}"], coalesced.Arguments);
            Assert.Equal(RemoteCommandLog.MaximumUnverifiedEntries, log.Entries.Count(entry => !entry.Verified));

            var store = new RemoteControlStore(directory);
            Assert.True(await store.SaveLogAsync(log));
            var reloaded = await store.LoadLogAsync();
            var reloadedCoalesced = Assert.Single(reloaded.Entries, entry => !entry.Verified && entry.ControllerId == "hostile-device");
            Assert.Equal([$"count={RemoteCommandLog.MaximumEntries}"], reloadedCoalesced.Arguments);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void TheLogBoundsArgumentNamesCountAndTotalSize()
    {
        var log = new RemoteCommandLog();
        var manyOptions = Enumerable.Range(0, RemoteCommandLog.MaximumArgumentsPerEntry + 8)
            .Select(index => $"option_{index}_{new string('x', RemoteCommandLog.MaximumOptionNameLength)}");
        var redacted = RemoteCommandLog.RedactedArguments(manyOptions);

        Assert.Equal(RemoteCommandLog.MaximumArgumentsPerEntry, redacted.Count);
        Assert.All(redacted, item => Assert.True(item.Length <= RemoteCommandLog.MaximumOptionNameLength + "--=<redacted>".Length));

        var hugeText = new string('a', RemoteCommandLog.MaximumCommandCharacters);
        for (var index = 0; index < 100; index++)
        {
            log.Add(new RemoteCommandLogEntry(DateTimeOffset.UtcNow.AddSeconds(index), "Phone", Controller, true,
                RemoteExec.Verb, RemoteRiskClass.RunsCode, AppCommandStatus.Done, AppCommandExit.Done,
                [$"--command={hugeText}"]));
        }

        Assert.True(log.Entries.Count < 100);
        var totalChars = log.Entries.Sum(entry => entry.ControllerName.Length + entry.ControllerId.Length
            + entry.Verb.Length + entry.RiskClass.Length + entry.Outcome.Length
            + entry.Arguments.Sum(arg => arg.Length));
        Assert.True(totalChars <= RemoteCommandLog.MaximumTotalCharacters);
    }
}
