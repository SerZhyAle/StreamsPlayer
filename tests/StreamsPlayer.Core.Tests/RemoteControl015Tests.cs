using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0359: REMOTE-CONTROL 0.15 Core checks - exchange status, broadcast list, and rule 8 opt-in state transitions.
// Not run between releases (RELEASE item).
public sealed class RemoteControl015Tests
{
    private const string RequestId = "11111111-2222-4333-8444-555555555555";

    [Fact]
    public void FormatServerFormatsIpv4HostnameIpv6AndRejectsInvalid()
    {
        Assert.Null(AppExchangeCommands.FormatServer(null, 44022));
        Assert.Null(AppExchangeCommands.FormatServer("   ", 44022));
        Assert.Null(AppExchangeCommands.FormatServer("exchange.example.net", 0));
        Assert.Null(AppExchangeCommands.FormatServer("exchange.example.net", 70000));
        Assert.Equal("192.168.1.10:44022", AppExchangeCommands.FormatServer("192.168.1.10", 44022));
        Assert.Equal("exchange.example.net:44022", AppExchangeCommands.FormatServer(" exchange.example.net ", 44022));
        Assert.Equal("[::1]:44022", AppExchangeCommands.FormatServer("::1", 44022));
        Assert.Equal("[2001:db8::1]:44022", AppExchangeCommands.FormatServer("[2001:db8::1]", 44022));
    }

    [Fact]
    public void EnabledFunctionsReflectActiveStateGuestAndFeatures()
    {
        Assert.Equal(
            ["receive", "broadcast", "remote-control", "cast"],
            AppExchangeCommands.EnabledFunctions(
                exchangeActive: true, isGuest: false, broadcastAllowed: true, remoteListening: true, canCast: true));

        Assert.Equal(
            ["receive"],
            AppExchangeCommands.EnabledFunctions(
                exchangeActive: true, isGuest: true, broadcastAllowed: true, remoteListening: false, canCast: false));

        Assert.Equal(
            ["remote-control"],
            AppExchangeCommands.EnabledFunctions(
                exchangeActive: false, isGuest: false, broadcastAllowed: true, remoteListening: true, canCast: true));
    }

    [Fact]
    public void ExchangeStatusBuildsExpectedJsonShape()
    {
        var since = new DateTimeOffset(2026, 12, 12, 0, 15, 0, TimeSpan.Zero);
        var online = AppExchangeCommands.Status(RequestId, connected: true, "exchange.example.net:44022", since, ["receive", "remote-control"]);
        Assert.Equal(AppCommandStatus.Done, online.Status);
        Assert.True(online.Data!["connected"]!.GetValue<bool>());
        Assert.Equal("exchange.example.net:44022", online.Data["server"]!.GetValue<string>());
        Assert.Equal("2026-12-12T00:15:00.0000000Z", online.Data["since"]!.GetValue<string>());
        Assert.Equal(["receive", "remote-control"], online.Data["functions"]!.AsArray().Select(n => n!.GetValue<string>()));

        var offline = AppExchangeCommands.Status(RequestId, connected: false, null, since, []);
        Assert.False(offline.Data!["connected"]!.GetValue<bool>());
        Assert.Null(offline.Data["server"]);
        Assert.Null(offline.Data["since"]);
        Assert.Empty(offline.Data["functions"]!.AsArray());
    }

    [Fact]
    public void BroadcastListSerializesActiveAndStartingItemsWithoutSecrets()
    {
        var started = new DateTimeOffset(2026, 12, 12, 0, 20, 0, TimeSpan.Zero);
        var response = AppBroadcastCommands.List(RequestId,
        [
            new AppBroadcastItem("bcast-1", BroadcastSource.Microphone, "Studio Mic", Starting: false, started, Lan: true, Exchange: true, Receivers: 2),
            new AppBroadcastItem("", BroadcastSource.Screen, "Screen", Starting: true, null, Lan: false, Exchange: false, Receivers: 0)
        ]);

        var list = response.Data!["broadcasts"]!.AsArray();
        Assert.Equal(2, list.Count);
        var first = list[0]!.AsObject();
        Assert.Equal("bcast-1", first["id"]!.GetValue<string>());
        Assert.Equal("mic", first["source"]!.GetValue<string>());
        Assert.Equal("Studio Mic", first["title"]!.GetValue<string>());
        Assert.Equal("live", first["state"]!.GetValue<string>());
        Assert.Equal("2026-12-12T00:20:00.0000000Z", first["startedAt"]!.GetValue<string>());
        Assert.True(first["lan"]!.GetValue<bool>());
        Assert.True(first["exchange"]!.GetValue<bool>());
        Assert.Equal(2, first["receivers"]!.GetValue<int>());
        Assert.False(first.ContainsKey("url"));
        Assert.False(first.ContainsKey("password"));

        var second = list[1]!.AsObject();
        Assert.Equal("starting", second["state"]!.GetValue<string>());
        Assert.Null(second["startedAt"]);
    }

    [Fact]
    public void FirstSignInYesTurnsListeningOnAndGrantsSafeAlwaysOnlyToCurrentE2eDevices()
    {
        var existingGrant = RemoteControllerGrant.Ticked("dev-existing", "Existing")
            .With(RemoteRiskClass.ReadsUserData, RemoteConsent.Ask);
        var initial = RemoteControlSettings.Off.WithGrant(existingGrant);

        var accepted = initial.AcceptFirstSignIn([("dev-existing", "Existing"), ("dev-phone", "Phone")]);

        Assert.True(accepted.Listening);
        Assert.True(accepted.FirstSignInAsked);
        Assert.True(accepted.KnownDevicesSeeded);
        Assert.Equal(["dev-existing", "dev-phone"], accepted.KnownDeviceIds);

        var phoneGrant = accepted.GrantFor("dev-phone")!;
        Assert.Equal(RemoteConsent.Always, phoneGrant.ConsentFor(RemoteRiskClass.Safe));
        Assert.Null(phoneGrant.ConsentFor(RemoteRiskClass.ReadsUserData));
        Assert.Null(phoneGrant.ConsentFor(RemoteRiskClass.WritesUserData));
        Assert.Null(phoneGrant.ConsentFor(RemoteRiskClass.LeavesMachine));
        Assert.Null(phoneGrant.ConsentFor(RemoteRiskClass.DevicePower));

        // Existing grants are preserved, not overwritten.
        Assert.Equal(RemoteConsent.Ask, accepted.GrantFor("dev-existing")!.ConsentFor(RemoteRiskClass.ReadsUserData));
    }

    [Fact]
    public void NotNowAndRefusalOfferAndNewDeviceTransitionsFollowRule8()
    {
        var declined = RemoteControlSettings.Off.DeclineFirstSignIn();
        Assert.False(declined.Listening);
        Assert.True(declined.FirstSignInAsked);
        Assert.Empty(declined.Grants);

        var refusedDeclined = declined.DeclineRefusalOffer();
        Assert.False(refusedDeclined.Listening);
        Assert.True(refusedDeclined.RefusalOfferAsked);

        var refusedAccepted = declined.AcceptRefusalOffer([("dev-1", "Tablet")]);
        Assert.True(refusedAccepted.Listening);
        Assert.True(refusedAccepted.RefusalOfferAsked);
        Assert.Equal(RemoteConsent.Always, refusedAccepted.GrantFor("dev-1")!.ConsentFor(RemoteRiskClass.Safe));

        var seeded = new RemoteControlSettings(true, []).SeedKnownDevices(["dev-old"]);
        var unoffered = seeded.UnofferedNewDevices([("dev-old", "Old"), ("dev-new", "New Phone")]);
        Assert.Equal([("dev-new", "New Phone")], unoffered);

        var newDeclined = seeded.DeclineNewDevice("dev-new");
        Assert.Null(newDeclined.GrantFor("dev-new"));
        Assert.Empty(newDeclined.UnofferedNewDevices([("dev-old", "Old"), ("dev-new", "New Phone")]));

        var newAccepted = seeded.AcceptNewDevice("dev-new", "New Phone");
        Assert.Equal(RemoteConsent.Always, newAccepted.GrantFor("dev-new")!.ConsentFor(RemoteRiskClass.Safe));

        var json = JsonSerializer.Serialize(newAccepted);
        var roundTripped = JsonSerializer.Deserialize<RemoteControlSettings>(json)!.Sanitized();
        Assert.True(roundTripped.FirstSignInAsked == newAccepted.FirstSignInAsked);
        Assert.True(roundTripped.KnownDevicesSeeded);
        Assert.Contains("dev-new", roundTripped.KnownDeviceIds);
    }
}
