using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0370: REMOTE-CONTROL 0.20 target manifest extensions, remote.access, and Core C1-C2 panel model.
// Not run between releases (RELEASE item).
public sealed class RemoteControl020Tests
{
    private const string Controller = "controller-device";

    private static readonly AppCommandManifest Manifest = AppCommandManifest.Embedded;

    private static readonly HashSet<string> Section6Verbs = new(StringComparer.Ordinal)
    {
        "commands", "version", "status", "exchange status",
        "device status", "device volume-get", "device volume-set", "device media-control",
        "device brightness-set", "device screen-off", "device keep-awake", "device flashlight",
        "device power-cancel", "device lock", "device sleep", "device hibernate", "device restart", "device shutdown",
        "device ring", "device notify", "device screenshot", "device dnd-set",
        "show", "quit", "broadcast list", "broadcast stop", "share list", "share add", "share remove",
        "schedule list", "schedule history", "schedule add", "schedule run", "schedule remove",
        "resource list", "device exec"
    };

    [Fact]
    public void ManifestCarriesCliVersion17CommandsLangAndRemoteTitles()
    {
        Assert.Equal("1.7", Manifest.CliVersion);
        var commandsEntry = Manifest.Find("commands")!;
        Assert.NotNull(commandsEntry.FindArgument("lang"));

        var view = RemoteCommandArguments.RemoteView(AppCommandManifest.EmbeddedBytes.Span);
        var commandsNode = view["commands"]!.AsArray().OfType<JsonObject>()
            .Single(c => c["name"]!.GetValue<string>() == "commands");
        Assert.Contains(commandsNode["args"]!.AsArray().OfType<JsonObject>(),
            a => a["name"]!.GetValue<string>() == "lang");

        foreach (var entry in Manifest.Commands.Where(c => c.Remote is not null && !Section6Verbs.Contains(c.Name)))
        {
            var title = entry.Remote!.Title;
            Assert.False(string.IsNullOrWhiteSpace(title), $"{entry.Name} lacks remote.title");
            Assert.True(title!.Length <= AppCommandRemote.MaximumTitleLength, $"{entry.Name} title '{title}' > 40 chars");
            Assert.DoesNotContain("--", title, StringComparison.Ordinal);
            Assert.DoesNotContain("StreamsPlayer", title, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var entry in Manifest.Commands.Where(c => c.Remote is not null))
        {
            foreach (var arg in entry.Args.Where(RemoteCommandArguments.IsRemote))
            {
                if (arg.Title is not null)
                {
                    Assert.True(arg.Title.Length <= AppCommandRemote.MaximumTitleLength);
                    Assert.DoesNotContain("--", arg.Title, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void RemoteViewOmitsLocalOnlyOptionsAndInjectsLiveAccessAndLocalizedTitles()
    {
        var settings = new RemoteControlSettings(true,
            [RemoteControllerGrant.Ticked(Controller, "Phone").With(RemoteRiskClass.ReadsUserData, RemoteConsent.Ask)]);

        var view = RemoteCommandArguments.RemoteView(
            AppCommandManifest.EmbeddedBytes.Span,
            offers: null,
            verb => Manifest.Find(verb) is { } entry ? RemoteControlPolicy.AccessFor(settings, Controller, entry) : null,
            verb => verb == "play" ? "Проиграть поток" : null,
            (verb, arg) => verb == "play" && arg == "url" ? "Адрес потока" : null);

        var parsed = AppCommandManifest.ParseRemoteView(Encoding.UTF8.GetBytes(view.ToJsonString()));
        var play = parsed.Find("play")!;
        Assert.Equal(AppCommandRemote.AccessAlways, play.Remote!.Access);
        Assert.Equal("Проиграть поток", play.Remote.Title);
        Assert.Equal("Адрес потока", play.FindArgument("url")!.Title);
        Assert.Null(play.FindArgument("json"));
        Assert.Null(play.FindArgument("result"));
        Assert.Null(play.FindArgument("file"));

        Assert.Equal(AppCommandRemote.AccessAsk, parsed.Find("open file")!.Remote!.Access);
        Assert.Equal(AppCommandRemote.AccessNoAccess, parsed.Find("device sleep")!.Remote!.Access);
    }

    [Fact]
    public void AccessForEnforcesListeningGrantsAndConfirmDeviceCap()
    {
        var grant = RemoteControllerGrant.Ticked(Controller, "Phone")
            .With(RemoteRiskClass.Safe, RemoteConsent.Always)
            .With(RemoteRiskClass.LeavesMachine, RemoteConsent.Ask);
        var listening = new RemoteControlSettings(true, [grant]);
        var off = listening with { Listening = false };

        var show = Manifest.Find("show")!;
        var bcastStart = Manifest.Find("broadcast start")!;
        var sleep = Manifest.Find("device sleep")!;

        Assert.Equal(AppCommandRemote.AccessNoAccess, RemoteControlPolicy.AccessFor(off, Controller, show));
        Assert.Equal(AppCommandRemote.AccessAlways, RemoteControlPolicy.AccessFor(listening, Controller, show));
        Assert.Equal(AppCommandRemote.AccessAsk, RemoteControlPolicy.AccessFor(listening, Controller, bcastStart));
        Assert.Equal(AppCommandRemote.AccessNoAccess, RemoteControlPolicy.AccessFor(listening, Controller, sleep));

        var confirmDeviceEntry = show with { Remote = new AppCommandRemote(AppCommandRemote.ConfirmDevice, "1.1") };
        Assert.Equal(AppCommandRemote.AccessAsk, RemoteControlPolicy.AccessFor(listening, Controller, confirmDeviceEntry));
    }

    [Fact]
    public void PanelModelPlacesGroupsInFixedOrderHidesMetaVerbsAndTracksPowerCancel()
    {
        var remoteJson = RemoteCommandArguments.RemoteView(
            AppCommandManifest.EmbeddedBytes.Span,
            offers: null,
            verb => verb == "device sleep" ? AppCommandRemote.AccessNoAccess : AppCommandRemote.AccessAlways)
            .ToJsonString();
        var commands = AppCommandManifest.ParseRemoteView(Encoding.UTF8.GetBytes(remoteJson)).Commands;

        var idleSpec = RemoteControlPanelModel.Build(commands, powerCountdownActive: false);
        Assert.Equal(
            [RemotePanelGroup.Sound, RemotePanelGroup.Screen, RemotePanelGroup.Power, RemotePanelGroup.Find, RemotePanelGroup.Program, RemotePanelGroup.Broadcasts, RemotePanelGroup.Terminal],
            idleSpec.Groups.Select(g => g.Group));

        var allControls = idleSpec.Groups.SelectMany(g => g.Controls).ToArray();
        Assert.DoesNotContain(allControls, c => c.Entry.Name is "commands" or "version" or "status" or "exchange status" or "device status" or "device volume-get" or "device power-cancel" or "broadcast stop");
        Assert.Single(idleSpec.NotAllowed, e => e.Name == "device sleep");

        var bcastList = Assert.Single(idleSpec.Groups.Single(g => g.Group == RemotePanelGroup.Broadcasts).Controls);
        Assert.Equal(RemotePanelControlKind.ListButton, bcastList.Kind);
        Assert.Single(bcastList.RowActions, a => a.Name == "broadcast stop");

        var activeSpec = RemoteControlPanelModel.Build(commands, powerCountdownActive: true);
        var powerControls = activeSpec.Groups.Single(g => g.Group == RemotePanelGroup.Power).Controls;
        Assert.Equal("device power-cancel", powerControls[0].Entry.Name);
    }

    [Fact]
    public void PanelModelOrdersFallbackSummariesLastAndSortsPickerAndExtractsRows()
    {
        var titled = new AppCommandEntry("custom one", [], [], RemoteRiskClass.Safe, "refuse", "done", 5000, true)
        {
            Summary = "Run custom one.",
            Remote = new AppCommandRemote(AppCommandRemote.ConfirmGrant, "1.0") { Title = "Run custom one" }
        };
        var untitled = new AppCommandEntry("legacy verb", [], [], RemoteRiskClass.Safe, "refuse", "done", 5000, true)
        {
            Summary = "First sentence here. Second sentence omitted.",
            Remote = new AppCommandRemote(AppCommandRemote.ConfirmGrant, "1.0")
        };

        var spec = RemoteControlPanelModel.Build([untitled, titled], powerCountdownActive: false);
        var program = spec.Groups.Single(g => g.Group == RemotePanelGroup.Program).Controls;
        Assert.Equal(["custom one", "legacy verb"], program.Select(c => c.Entry.Name));
        Assert.False(program[0].IsFallbackSummary);
        Assert.True(program[1].IsFallbackSummary);
        Assert.Equal("First sentence here", RemoteControlPanelModel.FirstSentence(untitled.Summary));

        var sorted = RemoteControlPanelModel.SortDevicesForPicker([
            new ExchangeDeviceRecord("off-1", "Tablet", IsOnline: false),
            new ExchangeDeviceRecord("on-1", "Desktop", IsOnline: true),
            new ExchangeDeviceRecord("off-2", "Watch", IsOnline: false),
            new ExchangeDeviceRecord("on-2", "Laptop", IsOnline: true)
        ]);
        Assert.Equal(["on-1", "on-2", "off-1", "off-2"], sorted.Select(d => d.DeviceId));

        using var bcastDoc = JsonDocument.Parse("""{"broadcasts":[{"id":"b-1","source":"mic","title":"Studio Mic","state":"live"}]}""");
        var bcastRows = RemoteControlPanelModel.ExtractListRows("broadcast list", bcastDoc.RootElement);
        var row = Assert.Single(bcastRows);
        Assert.Equal("id", row.ActionArgName);
        Assert.Equal("b-1", row.ActionArgValue);
        Assert.Equal("Studio Mic", row.Label);

        using var statusDoc = JsonDocument.Parse("""{"activeSessions":1}""");
        using var deviceDoc = JsonDocument.Parse("""{"batteryPercent":85,"screenOn":true,"locked":false,"volume":42,"muted":false,"keepAwake":true}""");
        var probe = RemoteControlPanelModel.ParseStateProbe(statusDoc.RootElement, null, deviceDoc.RootElement);
        Assert.True(probe.IsRunning);
        Assert.Equal(85, probe.BatteryPercent);
        Assert.Equal(42, probe.VolumeLevel);
        Assert.False(probe.Muted);
    }

    [Fact]
    public void W19_OfflineDeviceWithoutCommandV1ShowsLastSeenInT3()
    {
        var controllerOnly = new ExchangeDeviceRecord("web-1", "Browser", IsOnline: false, TakesCommands: false);
        var fullTarget = new ExchangeDeviceRecord("phone-1", "Phone", IsOnline: false, TakesCommands: true);

        Assert.True(RemoteControlPanelModel.ShowsLastSeenWhenOffline(controllerOnly));
        Assert.False(RemoteControlPanelModel.ShowsLastSeenWhenOffline(fullTarget));

        var en = LocalizationDictionary.Load(Path.Combine(LocalizationDictionary.Directory, "Localization.en.xaml")).Values;
        var ru = LocalizationDictionary.Load(Path.Combine(LocalizationDictionary.Directory, "Localization.ru.xaml")).Values;
        var uk = LocalizationDictionary.Load(Path.Combine(LocalizationDictionary.Directory, "Localization.uk.xaml")).Values;
        Assert.Equal("Last seen {0}", en["RemoteLastSeen"]);
        Assert.Equal("Последний раз в сети: {0}", ru["RemoteLastSeen"]);
        Assert.Equal("Востаннє в мережі: {0}", uk["RemoteLastSeen"]);
    }
}
