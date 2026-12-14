using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0342: what Core holds of REMOTE-CONTROL 0.12 - the screenshot and terminal verbs (rules 26 and 27, cases R17
// and R18), the manifest of the Microsoft Store build (rule 28, case R19) and the player's normal verbs. The shell, the
// screen read and the window moves are the App's and are the on-target rungs. Not run between releases (RELEASE item).
public sealed class RemoteControl012Tests
{
    private const string RequestId = "11111111-2222-4333-8444-555555555555";
    private const string Controller = "controller-device";

    private static readonly AppCommandManifest Manifest = AppCommandManifest.Embedded;

    private static AppCommandEntry Entry(string verb) => Manifest.Find(verb)!;

    private static RemoteDecision Decide(RemoteControllerGrant grant, string verb) =>
        RemoteControlPolicy.Decide(RequestId, new RemoteControlSettings(true, [grant]), Controller, verb, Manifest);

    private static AppCommandResponse? Refusal(string verb, params string[] words) =>
        RemoteCommandArguments.Refusal(RequestId, Entry(verb), words, Manifest);

    // ----- rule 9: the sixth class ------------------------------------------------------------------------------

    [Fact]
    public void R18_ANewlyTickedControllerHasNoTerminalAccessAndTheClassAsksByDefault()
    {
        var ticked = RemoteControllerGrant.Ticked(Controller, "Phone");

        var refused = Decide(ticked, RemoteExec.Verb);

        Assert.Equal(RemoteCommandReason.NotPermitted, refused.Refusal!.Reason);
        Assert.Equal(RemoteConsent.Ask, RemoteConsent.DefaultFor(RemoteRiskClass.RunsCode));
        Assert.Equal(RemoteDecisionKind.Ask, Decide(ticked.With(RemoteRiskClass.RunsCode, RemoteConsent.Ask), RemoteExec.Verb).Kind);
        Assert.Equal(RemoteDecisionKind.Run, Decide(ticked.With(RemoteRiskClass.RunsCode, RemoteConsent.Always), RemoteExec.Verb).Kind);
        Assert.Equal(RemoteRiskClass.RunsCode, RemoteRiskClass.All[^1]);
        Assert.False(Entry(RemoteExec.Verb).Remote!.ConfirmsOnDevice);
    }

    [Fact]
    public void R17_TheScreenshotReadsUserDataAndAnswersAPath()
    {
        var entry = Entry("device screenshot");

        Assert.Equal(RemoteRiskClass.ReadsUserData, entry.Risk);
        Assert.Equal(AppCommandRemote.ConfirmGrant, entry.Remote!.Confirm);
        Assert.Equal(RemoteCommandReason.NotPermitted,
            Decide(RemoteControllerGrant.Ticked(Controller, "Phone"), "device screenshot").Refusal!.Reason);
    }

    // ----- rule 27: the bounds, the output and the log ----------------------------------------------------------

    [Theory]
    [InlineData(RemoteExec.MaximumCommandBytes + 1)]
    [InlineData(40_000)]
    public void R18_ACommandAboveTheBoundIsBadArgumentBeforeAnybodyIsAsked(int length)
    {
        var refusal = Refusal(RemoteExec.Verb, "--command", new string('a', length));

        Assert.Equal(AppCommandReason.BadArgument, refusal!.Reason);
        Assert.Equal(RemoteExec.CommandTooLong, refusal.Message);
    }

    [Fact]
    public void TheBoundIsInBytesAndOneCommandHoldsNoLineBreak()
    {
        Assert.Null(Refusal(RemoteExec.Verb, "--command", new string('a', RemoteExec.MaximumCommandBytes)));
        Assert.Null(Refusal(RemoteExec.Verb, "--command", "echo ok", "--timeout", "600"));
        Assert.NotNull(Refusal(RemoteExec.Verb, "--command", new string('й', RemoteExec.MaximumCommandBytes / 2 + 1)));
        Assert.NotNull(Refusal(RemoteExec.Verb, "--command", "echo a\necho b"));
        Assert.NotNull(Refusal(RemoteExec.Verb, "--command", "echo a\0b"));
        Assert.NotNull(Refusal(RemoteExec.Verb, "--command", "   "));
        Assert.NotNull(Refusal(RemoteExec.Verb, "--command", "echo ok", "--timeout", "9"));
        Assert.NotNull(Refusal(RemoteExec.Verb, "--command", "echo ok", "--timeout", "601"));
        Assert.Equal("/d /s /c \"echo \"a b\"\"", RemoteExec.ShellArguments("echo \"a b\""));
    }

    [Fact]
    public void R18_OutputAboveThePayloadBoundIsCutAndSaidToBe()
    {
        var output = string.Concat(Enumerable.Repeat("вывод 😀\r\n", 20_000));

        var bytes = RemoteCommandAnswer.Serialize(RemoteExec.Ran(RequestId, 3, output, truncated: false));

        Assert.True(bytes.Length <= RemoteCommandAnswer.MaximumPayloadBytes);
        Assert.True(bytes.Length > RemoteCommandAnswer.MaximumPayloadBytes - 16);
        Assert.True(RemoteCommandReply.TryParse(bytes, out var reply, out _));
        Assert.True(reply!.Truncated);
        Assert.Equal(3, reply.Data.GetProperty(RemoteExec.ExitMember).GetInt32());
        Assert.StartsWith(reply.Data.GetProperty(RemoteExec.OutputMember).GetString()!, output, StringComparison.Ordinal);
    }

    [Fact]
    public void OutputCutWhileItWasReadIsSaidToBeEvenWhenItFits()
    {
        var bytes = RemoteCommandAnswer.Serialize(RemoteExec.Ran(RequestId, 0, "ok", truncated: true));

        Assert.True(JsonNode.Parse(bytes)!["truncated"]!.GetValue<bool>());
    }

    [Fact]
    public void R18_TheLogKeepsTheCommandWholeAndRedactsEveryOtherValue()
    {
        using var args = JsonDocument.Parse("""{"command":"net user & echo done","timeout":30}""");

        var kept = RemoteCommandLog.LoggedArguments(RemoteExec.Verb, args.RootElement);
        var other = RemoteCommandLog.LoggedArguments("device notify", args.RootElement);

        Assert.Equal(["--command=net user & echo done", "--timeout=<redacted>"], kept);
        Assert.Equal(["--command=<redacted>", "--timeout=<redacted>"], other);
    }

    [Fact]
    public void R18_LoggedArgumentsCanRedactExecAndBoundOversizedCommands()
    {
        var oversized = new string('z', RemoteCommandLog.MaximumCommandCharacters + 500);
        using var args = JsonDocument.Parse($$"""{"command":"{{oversized}}","extra":"secret"}""");

        var redacted = RemoteCommandLog.LoggedArguments(RemoteExec.Verb, args.RootElement, keepCommandValue: false);
        var kept = RemoteCommandLog.LoggedArguments(RemoteExec.Verb, args.RootElement, keepCommandValue: true);

        Assert.Equal(["--command=<redacted>", "--extra=<redacted>"], redacted);
        Assert.Equal($"--command={new string('z', RemoteCommandLog.MaximumCommandCharacters)}", kept[0]);
        Assert.Equal("--extra=<redacted>", kept[1]);
    }

    [Fact]
    public void HiddenCharactersAreWrittenOutForTheEye()
    {
        Assert.Equal("a<U+202E>b<U+0007>\tc", VisibleText.Escape("a\u202Eb\a\tc"));
        Assert.Equal("dir C:\\", VisibleText.Escape("dir C:\\"));
    }

    [Fact]
    public void HiddenFillersFormatPrivateUseAndSupplementaryTagsAreEscaped()
    {
        var tag = char.ConvertFromUtf32(0xE0001) + char.ConvertFromUtf32(0xE0020) + char.ConvertFromUtf32(0xE0100);
        var input = "a\u00AD\u034F\u115F\u1160\u17B4\u17B5\u180B\u180E\u2800\u3164\uFE0F\uFFA0\uFFF9\uFFFB\uE000"
            + tag + "\uD800" + "\tпривет 한😀";

        var escaped = VisibleText.Escape(input);

        Assert.Equal(
            "a<U+00AD><U+034F><U+115F><U+1160><U+17B4><U+17B5><U+180B><U+180E><U+2800><U+3164><U+FE0F><U+FFA0><U+FFF9><U+FFFB><U+E000><U+E0001><U+E0020><U+E0100><U+D800>\tпривет 한😀",
            escaped);
    }

    [Fact]
    public void LargeAnswersFillTheRingBySizeButNotForACancel()
    {
        var ring = new RemoteCommandRing();
        var answer = new string('a', 1024 * 1024);
        for (var index = 0; !ring.IsFull; index++)
        {
            ring.Record(Controller, "request-" + index, DateTimeOffset.UtcNow.AddMinutes(5), answer);
        }

        Assert.Equal(16, ring.Count);
        Assert.False(ring.IsAtEntryBound);
        Assert.True(ring.Prune(DateTimeOffset.UtcNow.AddMinutes(6)));
        Assert.False(ring.IsFull);
    }

    // ----- rule 28: the reduced Store build ---------------------------------------------------------------------

    [Fact]
    public void R19_TheStoreVariantNamesNeitherTheVerbNorTheClassAndTheFullBuildListsBoth()
    {
        var store = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "msix", "cli-commands.store.json"));
        var full = Encoding.UTF8.GetString(AppCommandManifest.EmbeddedBytes.Span);

        Assert.DoesNotContain("device exec", store, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("runs-code", store, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("device exec", full, StringComparison.Ordinal);
        Assert.Contains("runs-code", full, StringComparison.Ordinal);
        var reduced = AppCommandManifest.Parse(Encoding.UTF8.GetBytes(store));
        Assert.Equal(Manifest.CliVersion, reduced.CliVersion);
        Assert.Equal(Manifest.Commands.Where(entry => entry.Name != RemoteExec.Verb).Select(entry => entry.Name),
            reduced.Commands.Select(entry => entry.Name));
    }

    [Fact]
    public void AVerbACopyCannotRunIsNeitherListedNorKnown()
    {
        var offered = Manifest.Without(entry => entry.Name == RemoteExec.Verb);
        var view = RemoteCommandArguments.RemoteView(AppCommandManifest.EmbeddedBytes.Span, verb => offered.Find(verb) is not null);

        Assert.Null(offered.Find(RemoteExec.Verb));
        Assert.DoesNotContain(view["commands"]!.AsArray(), command => command!["name"]!.GetValue<string>() == RemoteExec.Verb);
        var grant = RemoteControllerGrant.Ticked(Controller, "Phone").With(RemoteRiskClass.RunsCode, RemoteConsent.Always);
        var decision = RemoteControlPolicy.Decide(RequestId, new RemoteControlSettings(true, [grant]), Controller, RemoteExec.Verb, offered);
        Assert.Equal(AppCommandReason.UnknownVerb, decision.Refusal!.Reason);
    }

    [Fact]
    public void AControllerLeavesOutAVerbOfAClassItDoesNotKnow()
    {
        var view = RemoteCommandArguments.RemoteView(AppCommandManifest.EmbeddedBytes.Span).ToJsonString()
            .Replace("\"runs-code\"", "\"future-class\"", StringComparison.Ordinal);

        var read = AppCommandManifest.ParseRemoteView(Encoding.UTF8.GetBytes(view));

        Assert.Null(read.Find(RemoteExec.Verb));
        Assert.NotNull(read.Find("device screenshot"));
        Assert.Throws<FormatException>(() => AppCommandManifest.Parse(Encoding.UTF8.GetBytes(view)));
    }

    // ----- rule 6: a path named as data -------------------------------------------------------------------------

    [Theory]
    [InlineData(@"C:\Streams\studio.spres")]
    [InlineData(@"d:/My streams/Kitchen camera.SPRES")]
    public void AFullPathOfAResourceFileOnADriveMayBeNamed(string path)
    {
        Assert.Null(RemoteResourcePath.Problem(path));
        Assert.Null(Refusal("open file", "--path", path));
    }

    [Theory]
    [InlineData(@"\\server\share\a.spres")]
    [InlineData(@"\\?\C:\a.spres")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData("a.spres")]
    [InlineData(@"C:a.spres")]
    [InlineData(@"C:\a\b.spres:hidden.spres")]
    [InlineData(@"C:\a\CON.spres")]
    [InlineData(@"C:\a\..\b.spres")]
    [InlineData(@"C:\a\b.spres.")]
    [InlineData(@"C:\Windows\win.ini")]
    public void AnyOtherPathIsRefusedBeforeAnythingIsRead(string path)
    {
        Assert.NotNull(RemoteResourcePath.Problem(path));
        Assert.Equal(AppCommandReason.BadArgument, Refusal("open file", "--path", path)!.Reason);
    }

    [Fact]
    public void AMappedNetworkDriveIsNotADriveOfThisPc()
    {
        Assert.Equal(RemoteResourcePath.NotLocalDrive,
            RemoteResourcePath.LocationProblem(@"Z:\a.spres", _ => DriveType.Network));
    }

    [Fact]
    public void PlayTakesNoPathFromAnotherDevice()
    {
        using var args = JsonDocument.Parse("""{"file":"C:\\a.spres"}""");

        Assert.Null(RemoteCommandArguments.ToWords(Entry("play"), args.RootElement, RequestId, out var refusal));
        Assert.Equal(AppCommandReason.BadArgument, refusal!.Reason);
        Assert.Equal(RemoteRiskClass.ReadsUserData, Entry("open file").Risk);
    }

    // ----- the window verbs and the screenshot file -------------------------------------------------------------

    [Fact]
    public void AWindowVerbNeverGuessesAmongSeveralVideoWindows()
    {
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();

        Assert.Equal(0, AppWindowCommands.Choose(RequestId, [first], null).Index);
        Assert.Equal(1, AppWindowCommands.Choose(RequestId, [first, second], second).Index);
        Assert.Equal(AppCommandReason.BadArgument, AppWindowCommands.Choose(RequestId, [first, second], null).Refusal!.Reason);
        Assert.Equal(AppCommandReason.TargetMissing, AppWindowCommands.Choose(RequestId, [], null).Refusal!.Reason);
        Assert.Equal(AppCommandReason.TargetMissing, AppWindowCommands.Choose(RequestId, [first], second).Refusal!.Reason);
    }

    [Fact]
    public void AScreenshotCarriesItsTimeInItsNameAndInThePng()
    {
        var takenAt = new DateTimeOffset(2026, 9, 26, 14, 30, 15, TimeSpan.FromHours(2));
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0, 0x90, 0x77, 0x53, 0xDE,
            0, 0, 0, 0, (byte)'I', (byte)'E', (byte)'N', (byte)'D', 0xAE, 0x42, 0x60, 0x82];

        var stamped = PngTimeChunk.Insert(png, takenAt.DateTime);

        Assert.Equal("screenshot_260926_143015.png", CaptureFileName.For(CaptureKind.Screenshot, takenAt, null));
        Assert.Equal(png.Length + 19, stamped.Length);
        Assert.Equal("tIME", Encoding.ASCII.GetString(stamped, 37, 4));
        Assert.Equal(new byte[] { 0x07, 0xEA, 9, 26, 14, 30, 15 }, stamped[41..48]);
        Assert.Equal(png[33..], stamped[52..]);
        Assert.Throws<InvalidDataException>(() => PngTimeChunk.Insert(new byte[40], takenAt.DateTime));
    }
}
