using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// SP-0271: APP-COMMANDS rule 10 and cases C2, C8, C10 - what happens with nothing running, and the rule-13 gate.
public sealed class AppCommandColdStartTests
{
    private static AppCommandEntry Entry(string name) => AppCommandManifest.Embedded.Find(name)!;

    [Theory]
    [InlineData("show", AppCommandColdStart.Start)]
    [InlineData("commands", AppCommandColdStart.Oneshot)]
    [InlineData("version", AppCommandColdStart.Oneshot)]
    [InlineData("quit", AppCommandColdStart.Oneshot)]
    [InlineData("status", AppCommandColdStart.Refuse)]
    public void EveryBaseCommandHasItsDeclaredColdStart(string verb, AppCommandColdStart expected)
    {
        Assert.Equal(expected, AppCommandPolicy.ColdStartOf(Entry(verb)));
    }

    [Fact]
    public void StatusWithNothingRunningIsNotRunningExit11()
    {
        var response = AppCommandPolicy.NotRunning("id");

        Assert.Equal(AppCommandExit.NotReady, response.ExitCode);
        Assert.Equal(AppCommandReason.NotRunning, response.Reason);
        Assert.Equal(AppCommandStatus.Refused, response.Status);
    }

    [Fact]
    public void ASafeVerbIsAcceptedWhileTheSettingIsOff()
    {
        Assert.All(AppCommandManifest.Embedded.Commands.Where(command => command.Risk == "safe"),
            command => Assert.Null(AppCommandPolicy.CheckRisk("id", command, restrictedAllowed: false, "The setting")));
    }

    // SP-0272: play stays safe so a shortcut or a double-clicked .spres works with the setting off; only the status
    // listing, which puts a channel's title in a response, is above safe.
    [Fact]
    public void PlayIsAcceptedAndPlaybackStatusIsSwitchOffExit12WhileTheSettingIsOff()
    {
        Assert.Null(AppCommandPolicy.CheckRisk("id", Entry("play"), restrictedAllowed: false, "The setting"));

        var refusal = AppCommandPolicy.CheckRisk("id", Entry("playback status"), restrictedAllowed: false, "The setting");

        Assert.NotNull(refusal);
        Assert.Equal(AppCommandExit.Permission, refusal.ExitCode);
        Assert.Equal(AppCommandReason.SwitchOff, refusal.Reason);
        Assert.Contains("The setting", refusal.Message, StringComparison.Ordinal);
        Assert.Null(AppCommandPolicy.CheckRisk("id", Entry("playback status"), restrictedAllowed: true, "The setting"));
    }

    [Theory]
    [InlineData("play", AppCommandColdStart.Start)]
    [InlineData("playback stop", AppCommandColdStart.Oneshot)]
    [InlineData("playback pause", AppCommandColdStart.Refuse)]
    [InlineData("playback resume", AppCommandColdStart.Refuse)]
    [InlineData("playback status", AppCommandColdStart.Refuse)]
    [InlineData("volume set", AppCommandColdStart.Refuse)]
    public void EveryPlaybackCommandHasItsDeclaredColdStart(string verb, AppCommandColdStart expected)
    {
        Assert.Equal(expected, AppCommandPolicy.ColdStartOf(Entry(verb)));
    }

    // SP-0273: a recording needs a session, and it writes the user's files - so no cold start and no recording while the
    // setting of rule 13 is off.
    [Theory]
    [InlineData("record start")]
    [InlineData("record stop")]
    public void ARecordVerbHasNoColdStartAndIsSwitchOffExit12WhileTheSettingIsOff(string verb)
    {
        Assert.Equal(AppCommandColdStart.Refuse, AppCommandPolicy.ColdStartOf(Entry(verb)));

        var refusal = AppCommandPolicy.CheckRisk("id", Entry(verb), restrictedAllowed: false, "The setting");

        Assert.NotNull(refusal);
        Assert.Equal(AppCommandExit.Permission, refusal.ExitCode);
        Assert.Equal(AppCommandReason.SwitchOff, refusal.Reason);
        Assert.Contains("The setting", refusal.Message, StringComparison.Ordinal);
        Assert.Null(AppCommandPolicy.CheckRisk("id", Entry(verb), restrictedAllowed: true, "The setting"));
    }

    [Theory]
    [InlineData("reads-user-data")]
    [InlineData("writes-user-data")]
    [InlineData("leaves-machine")]
    public void AVerbAboveSafeIsSwitchOffExit12NamingTheSetting(string risk)
    {
        var entry = Entry("status") with { Name = "probe", Risk = risk };

        var refused = AppCommandPolicy.CheckRisk("id", entry, restrictedAllowed: false, "Let other programs ask");

        Assert.NotNull(refused);
        Assert.Equal(AppCommandExit.Permission, refused.ExitCode);
        Assert.Equal(AppCommandReason.SwitchOff, refused.Reason);
        Assert.Contains("Let other programs ask", refused.Message, StringComparison.Ordinal);
        Assert.Null(AppCommandPolicy.CheckRisk("id", entry, restrictedAllowed: true, "Let other programs ask"));
    }

    [Fact]
    public void TheSettingIsOffByDefaultAndNeverExchanged()
    {
        Assert.False(new CatalogState().AcceptsRestrictedCommands);
        Assert.Contains("acceptsRestrictedCommands", StandardSettings.LocalOnlyKeys);
        Assert.DoesNotContain(StandardSettings.Declarations,
            declaration => string.Equals(declaration.Key, "acceptsRestrictedCommands", StringComparison.OrdinalIgnoreCase));
    }

    // STRWIN-0394, APP-COMMANDS 0.4 items AA and AC (case C24): cold start verbs and bare show alias.
    [Fact]
    public void BareShowAliasRemainsLegacyAndAnswerlessWhileStartVerbsDeclareStart()
    {
        var show = Entry("show");
        var bare = Assert.Single(show.AliasDetails, alias => alias.Spelling == string.Empty);
        Assert.True(bare.Legacy);
        Assert.False(bare.Answers);
        Assert.Equal(AppCommandColdStart.Start, AppCommandPolicy.ColdStartOf(show));
        Assert.Equal(AppCommandColdStart.Start, AppCommandPolicy.ColdStartOf(Entry("play")));
        Assert.Equal(AppCommandColdStart.Start, AppCommandPolicy.ColdStartOf(Entry("channel add")));
    }

    // STRWIN-0394, case C24: real pipe listener starts after launch; waiting client connects, forwards once, and returns answer.
    [Theory]
    [InlineData("show")]
    [InlineData("play")]
    [InlineData("channel add")]
    public async Task ColdStartHandoffForwardsCanonicalRequestOnceOverPipeAndReturnsAnswer(string verb)
    {
        var identity = new SingleInstanceIdentity(
            @"Local\sp-test-c24-lock-" + Guid.NewGuid().ToString("N"),
            "sp-test-c24-pipe-" + Guid.NewGuid().ToString("N"));
        var requestId = AppCommandCaller.NewRequestId();
        var request = new AppCommandRequest(verb, [], requestId) { WorkingDir = Environment.CurrentDirectory };
        var received = 0;

        await using var listener = new ActivationPipeListener(
            identity.PipeName,
            _ => { },
            (_, _) => { },
            (incoming, _) =>
            {
                Interlocked.Increment(ref received);
                return Task.FromResult(AppCommandResponse.Done(incoming.RequestId, "handled " + incoming.Command));
            });

        var resident = new FakeColdStartProcess();
        var response = await Task.Run(() => AppCommandColdStartHandoff.Run(
            request,
            identity,
            TimeSpan.FromSeconds(5),
            () =>
            {
                _ = Task.Delay(80).ContinueWith(_ => listener.Start(), TaskScheduler.Default);
                return resident;
            },
            () => SingleInstanceLockResult.HeldByAnotherCopy,
            AppCommandClient.Send,
            () => AppCommandCaller.OlderInstance(requestId)));

        Assert.Equal(AppCommandStatus.Done, response.Status);
        Assert.Equal(AppCommandExit.Done, response.ExitCode);
        Assert.Equal(requestId, response.RequestId);
        Assert.Equal(1, Volatile.Read(ref received));
        Assert.True(resident.Disposed);
        Assert.False(resident.HasExited);
    }

    // STRWIN-0394, item AC.3 (case C24): timeoutMs bounds launch + wait without killing the started instance.
    [Fact]
    public void ColdStartHandoffTimesOutWithExit2AndDoesNotKillResident()
    {
        var identity = new SingleInstanceIdentity("m", "p");
        var request = new AppCommandRequest("show", [], "c24-timeout");
        var resident = new FakeColdStartProcess();

        var response = AppCommandColdStartHandoff.Run(
            request,
            identity,
            TimeSpan.FromMilliseconds(80),
            () => resident,
            () => SingleInstanceLockResult.HeldByAnotherCopy,
            (_, _, _, _) => new AppCommandExchange(AppCommandDelivery.NotConnected),
            () => AppCommandCaller.OlderInstance(request.RequestId),
            pollInterval: TimeSpan.FromMilliseconds(10),
            connectSlice: TimeSpan.FromMilliseconds(20));

        Assert.Equal(AppCommandStatus.Failed, response.Status);
        Assert.Equal(AppCommandExit.NotProven, response.ExitCode);
        Assert.Equal(AppCommandReason.Timeout, response.Reason);
        // Nothing was sent, so the answer must not say the running copy may still be working on it.
        Assert.Equal(AppCommandMessages.NotResponding, response.Message);
        Assert.True(resident.Disposed);
        Assert.False(resident.HasExited);
    }

    // STRWIN-0394, item AC.3: once the connection is accepted and the request line is written, never retry.
    [Theory]
    [InlineData(AppCommandDelivery.NoAnswer, AppCommandExit.NotProven)]
    [InlineData(AppCommandDelivery.Closed, AppCommandExit.NotProven)]
    [InlineData(AppCommandDelivery.LegacyReply, AppCommandExit.NotProven)]
    [InlineData(AppCommandDelivery.Unreadable, AppCommandExit.NotProven)]
    public void ColdStartHandoffNeverRetriesAfterConnectionIsAccepted(AppCommandDelivery delivery, int expectedExit)
    {
        var identity = new SingleInstanceIdentity("m", "p");
        var request = new AppCommandRequest("show", [], "c24-once");
        var sendCalls = 0;

        var response = AppCommandColdStartHandoff.Run(
            request,
            identity,
            TimeSpan.FromSeconds(5),
            () => new FakeColdStartProcess(),
            () => SingleInstanceLockResult.HeldByAnotherCopy,
            (_, _, _, _) =>
            {
                sendCalls++;
                return new AppCommandExchange(delivery);
            },
            () => AppCommandCaller.OlderInstance(request.RequestId),
            waitStep: _ => { });

        Assert.Equal(1, sendCalls);
        Assert.Equal(expectedExit, response.ExitCode);
    }

    // STRWIN-0394, item AC.3: launched process exits and no instance holds the single-instance claim -> exit 1, reason error.
    [Fact]
    public void ColdStartHandoffFailsWithExit1WhenLaunchExitsWithNoLockHeld()
    {
        var identity = new SingleInstanceIdentity("m", "p");
        var request = new AppCommandRequest("show", [], "c24-exited");
        var resident = new FakeColdStartProcess { HasExited = true };

        var response = AppCommandColdStartHandoff.Run(
            request,
            identity,
            TimeSpan.FromSeconds(5),
            () => resident,
            () => SingleInstanceLockResult.Acquired,
            (_, _, _, _) => new AppCommandExchange(AppCommandDelivery.NotConnected),
            () => AppCommandCaller.OlderInstance(request.RequestId),
            waitStep: _ => { });

        Assert.Equal(AppCommandStatus.Failed, response.Status);
        Assert.Equal(AppCommandExit.Failed, response.ExitCode);
        Assert.Equal(AppCommandReason.Error, response.Reason);
        Assert.Equal(AppCommandMessages.StartFailed, response.Message);
    }

    // STRWIN-0394, item AC.4 (case C24): two cold calls race; this client's spawned copy loses the lock and exits,
    // while the winning resident holds the claim and opens its pipe -> client keeps waiting and succeeds once.
    [Fact]
    public void ColdStartHandoffKeepsWaitingWhenSpawnedCopyLosesRaceToAnotherResident()
    {
        var identity = new SingleInstanceIdentity("m", "p");
        var request = new AppCommandRequest("show", [], "c24-race");
        var spawned = new FakeColdStartProcess { HasExited = true };
        var attempts = 0;

        var response = AppCommandColdStartHandoff.Run(
            request,
            identity,
            TimeSpan.FromSeconds(5),
            () => spawned,
            () => SingleInstanceLockResult.HeldByAnotherCopy,
            (_, req, _, _) => ++attempts < 3
                ? new AppCommandExchange(AppCommandDelivery.NotConnected)
                : new AppCommandExchange(AppCommandDelivery.Answered, AppCommandResponse.Done(req.RequestId, AppCommandMessages.Shown)),
            () => AppCommandCaller.OlderInstance(request.RequestId),
            waitStep: _ => { });

        Assert.Equal(3, attempts);
        Assert.Equal(AppCommandStatus.Done, response.Status);
        Assert.Equal(AppCommandExit.Done, response.ExitCode);
    }

    // STRWIN-0394, item AC.3: a busy answer from the starting instance (e.g. first-run wizard) is the client's answer.
    [Fact]
    public void ColdStartHandoffReturnsBusyAnswerDirectlyWithoutRetrying()
    {
        var identity = new SingleInstanceIdentity("m", "p");
        var request = new AppCommandRequest("show", [], "c24-busy");
        var attempts = 0;

        var response = AppCommandColdStartHandoff.Run(
            request,
            identity,
            TimeSpan.FromSeconds(5),
            () => new FakeColdStartProcess(),
            () => SingleInstanceLockResult.HeldByAnotherCopy,
            (_, req, _, _) =>
            {
                attempts++;
                return new AppCommandExchange(AppCommandDelivery.Answered, AppCommandResponse.Busy(req.RequestId, AppCommandMessages.Busy));
            },
            () => AppCommandCaller.OlderInstance(request.RequestId),
            waitStep: _ => { });

        Assert.Equal(1, attempts);
        Assert.Equal(AppCommandStatus.Busy, response.Status);
        Assert.Equal(AppCommandExit.NotReady, response.ExitCode);
        Assert.Equal(AppCommandReason.Busy, response.Reason);
    }

    // STRWIN-0394: elevated instance holding the claim returns exit 12 (elevation); oversized request refuses without launch.
    [Fact]
    public void ColdStartHandoffReturnsElevationAndRefusesOversizedWithoutLaunch()
    {
        var identity = new SingleInstanceIdentity("m", "p");
        var request = new AppCommandRequest("show", [], "c24-elevated");
        var elevated = AppCommandColdStartHandoff.Run(
            request,
            identity,
            TimeSpan.FromSeconds(5),
            () => new FakeColdStartProcess { HasExited = true },
            () => SingleInstanceLockResult.Inaccessible,
            (_, _, _, _) => new AppCommandExchange(AppCommandDelivery.NotConnected),
            () => AppCommandCaller.OlderInstance(request.RequestId),
            waitStep: _ => { });

        Assert.Equal(AppCommandExit.Permission, elevated.ExitCode);
        Assert.Equal(AppCommandReason.Elevation, elevated.Reason);

        var launched = false;
        var oversized = new AppCommandRequest("play", ["--url", new string('a', AppCommandLimits.MaximumRequestBytes)], "c24-big");
        var refused = AppCommandColdStartHandoff.Run(
            oversized,
            identity,
            TimeSpan.FromSeconds(5),
            () => { launched = true; return new FakeColdStartProcess(); },
            () => SingleInstanceLockResult.Acquired,
            (_, _, _, _) => throw new InvalidOperationException("must not send"),
            () => AppCommandCaller.OlderInstance(oversized.RequestId),
            waitStep: _ => { });

        Assert.False(launched);
        Assert.Equal(AppCommandExit.Usage, refused.ExitCode);
        Assert.Equal(AppCommandReason.TooLarge, refused.Reason);
    }

    [Fact]
    public void ColdStartHandoffReturnsErrorExit1WhenLaunchFails()
    {
        var identity = new SingleInstanceIdentity("m", "p");
        var request = new AppCommandRequest("show", [], "c24-nolaunch");

        var response = AppCommandColdStartHandoff.Run(
            request,
            identity,
            TimeSpan.FromSeconds(5),
            () => null,
            () => SingleInstanceLockResult.Acquired,
            (_, _, _, _) => throw new InvalidOperationException("must not send"),
            () => AppCommandCaller.OlderInstance(request.RequestId),
            waitStep: _ => { });

        Assert.Equal(AppCommandStatus.Failed, response.Status);
        Assert.Equal(AppCommandExit.Failed, response.ExitCode);
        Assert.Equal(AppCommandReason.Error, response.Reason);
    }

    // STRWIN-0417: only the instance started for a cold play is told not to resume the recorded session.
    [Theory]
    [InlineData("play", true)]
    [InlineData("show", false)]
    [InlineData("channel add", false)]
    public void OnlyTheInstanceAColdPlayStartsIsMarkedForPlay(string verb, bool expected)
    {
        var identity = new SingleInstanceIdentity("m", "p");
        var request = new AppCommandRequest(verb, [], "c24-mark");
        var marked = false;

        AppCommandColdStartHandoff.Run(
            request,
            identity,
            TimeSpan.FromSeconds(5),
            () =>
            {
                // What the child would read, taken the way the child takes it - once.
                marked = AppCommandColdStartHandoff.TakePlayStart();
                Assert.False(AppCommandColdStartHandoff.TakePlayStart());
                return null;
            },
            () => SingleInstanceLockResult.Acquired,
            (_, _, _, _) => throw new InvalidOperationException("must not send"),
            () => AppCommandCaller.OlderInstance(request.RequestId),
            waitStep: _ => { });

        Assert.Equal(expected, marked);
        Assert.Null(Environment.GetEnvironmentVariable(AppCommandColdStartHandoff.PlayStartVariable));
    }

    private sealed class FakeColdStartProcess : IColdStartProcess
    {
        public bool HasExited { get; set; }

        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}
