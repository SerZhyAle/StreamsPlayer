using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0369: REMOTE-CONTROL 0.19 per-command grants, lossless non-widening upgrade migration,
// newly added command rules, and T3 command access table model. Not run between releases (RELEASE item).
public sealed class RemoteControl019Tests
{
    private const string RequestId = "11111111-2222-4333-8444-555555555555";
    private const string DeviceA = "device-a";
    private const string DeviceB = "device-b";

    private static readonly AppCommandManifest Manifest = AppCommandManifest.Embedded;

    // AppCommandManifest.Parse requires every member of APP-COMMANDS rule 18. The fixtures spell only the ones a
    // grant is judged by; the rest are filled here with values that decide nothing.
    private static AppCommandManifest ParseFixture(string json)
    {
        var root = JsonNode.Parse(json)!;
        foreach (var command in root["commands"]!.AsArray())
        {
            command!["synopsis"] = command["name"]!.GetValue<string>();
            command["returns"] = new JsonArray();
            command["exitCodes"] = new JsonArray();
            command["examples"] = new JsonArray();
            command["interactive"] = false;
            command["since"] = "1.7";
        }

        return AppCommandManifest.Parse(Encoding.UTF8.GetBytes(root.ToJsonString()));
    }

    [Fact]
    public async Task LegacyClassGrantsMigrateLosslesslyWithoutWideningAndCapConfirmDevice()
    {
        var manifestJson = """
            {
              "schemaVersion": 1,
              "product": "STREAMS Player",
              "exe": "StreamsPlayer.exe",
              "cliVersion": "1.7",
              "commands": [
                { "name": "commands", "aliases": [], "args": [], "risk": "safe", "coldStart": "oneshot", "wait": "done", "timeoutMs": 5000, "idempotent": true, "summary": "List.", "remote": { "confirm": "grant" } },
                { "name": "version", "aliases": [], "args": [], "risk": "safe", "coldStart": "oneshot", "wait": "done", "timeoutMs": 5000, "idempotent": true, "summary": "Ver.", "remote": { "confirm": "grant" } },
                { "name": "status", "aliases": [], "args": [], "risk": "safe", "coldStart": "oneshot", "wait": "done", "timeoutMs": 5000, "idempotent": true, "summary": "Stat.", "remote": { "confirm": "grant" } },
                { "name": "exchange status", "aliases": [], "args": [], "risk": "safe", "coldStart": "oneshot", "wait": "done", "timeoutMs": 5000, "idempotent": true, "summary": "Ex.", "remote": { "confirm": "grant" } },
                { "name": "show", "aliases": [], "args": [], "risk": "safe", "coldStart": "start", "wait": "done", "timeoutMs": 5000, "idempotent": true, "summary": "Show.", "remote": { "confirm": "grant" } },
                { "name": "open file", "aliases": [], "args": [], "risk": "reads-user-data", "coldStart": "refuse", "wait": "done", "timeoutMs": 5000, "idempotent": false, "summary": "Open.", "remote": { "confirm": "grant" } },
                { "name": "share add", "aliases": [], "args": [], "risk": "writes-user-data", "coldStart": "refuse", "wait": "done", "timeoutMs": 5000, "idempotent": false, "summary": "Share.", "remote": { "confirm": "device" } }
              ]
            }
            """;
        var customManifest = ParseFixture(manifestJson);

        var legacyJson = """
            {
              "listening": true,
              "grants": [
                {
                  "deviceId": "device-a",
                  "deviceName": "Laptop",
                  "classes": {
                    "safe": "always",
                    "reads-user-data": "ask",
                    "writes-user-data": "always"
                  }
                }
              ]
            }
            """;

        var directory = Path.Combine(Path.GetTempPath(), "strwin0369-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, RemoteControlStore.SettingsFileName), legacyJson);
            var store = new RemoteControlStore(directory);
            var (loaded, migrated) = await store.LoadSettingsWithMigrationAsync(customManifest);

            Assert.True(migrated);
            var grant = loaded.GrantFor(DeviceA)!;
            Assert.NotNull(grant.Verbs);
            Assert.Equal(RemoteConsent.Always, grant.EffectiveLevelFor(customManifest.Find("commands")!, customManifest));
            Assert.Equal(RemoteConsent.Always, grant.EffectiveLevelFor(customManifest.Find("version")!, customManifest));
            Assert.Equal(RemoteConsent.Always, grant.EffectiveLevelFor(customManifest.Find("status")!, customManifest));
            Assert.Equal(RemoteConsent.Always, grant.EffectiveLevelFor(customManifest.Find("exchange status")!, customManifest));
            Assert.Equal(RemoteConsent.Always, grant.EffectiveLevelFor(customManifest.Find("show")!, customManifest));
            Assert.Equal(RemoteConsent.Ask, grant.EffectiveLevelFor(customManifest.Find("open file")!, customManifest));
            Assert.Equal(RemoteConsent.Ask, grant.EffectiveLevelFor(customManifest.Find("share add")!, customManifest));
            Assert.Equal(RemoteConsent.Always, grant.ConsentFor(RemoteRiskClass.Safe));
            Assert.Equal(RemoteConsent.Ask, grant.ConsentFor(RemoteRiskClass.ReadsUserData));
            Assert.Equal(RemoteConsent.Ask, grant.ConsentFor(RemoteRiskClass.WritesUserData));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void NewlyAddedCommandNeverWidensOutsideSafeAndFollowsAllSafeRule()
    {
        var manifestJson = """
            {
              "schemaVersion": 1,
              "product": "STREAMS Player",
              "exe": "StreamsPlayer.exe",
              "cliVersion": "1.7",
              "commands": [
                { "name": "commands", "aliases": [], "args": [], "risk": "safe", "coldStart": "oneshot", "wait": "done", "timeoutMs": 5000, "idempotent": true, "summary": "List.", "remote": { "confirm": "grant" } },
                { "name": "show", "aliases": [], "args": [], "risk": "safe", "coldStart": "start", "wait": "done", "timeoutMs": 5000, "idempotent": true, "summary": "Show.", "remote": { "confirm": "grant" } },
                { "name": "new safe", "aliases": [], "args": [], "risk": "safe", "coldStart": "refuse", "wait": "done", "timeoutMs": 5000, "idempotent": true, "summary": "New safe.", "remote": { "confirm": "grant" } },
                { "name": "open file", "aliases": [], "args": [], "risk": "reads-user-data", "coldStart": "refuse", "wait": "done", "timeoutMs": 5000, "idempotent": false, "summary": "Open.", "remote": { "confirm": "grant" } },
                { "name": "new read", "aliases": [], "args": [], "risk": "reads-user-data", "coldStart": "refuse", "wait": "done", "timeoutMs": 5000, "idempotent": false, "summary": "New read.", "remote": { "confirm": "grant" } }
              ]
            }
            """;
        var extended = ParseFixture(manifestJson);

        var allSafeGrant = new RemoteControllerGrant(DeviceA, "Phone", new Dictionary<string, string>())
        {
            Verbs = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["commands"] = RemoteConsent.Always,
                ["show"] = RemoteConsent.Always,
                ["open file"] = RemoteConsent.Always
            }
        };
        Assert.Equal(RemoteConsent.Always, allSafeGrant.EffectiveLevelFor(extended.Find("new safe")!, extended));
        Assert.Equal(RemoteConsent.NoAccess, allSafeGrant.EffectiveLevelFor(extended.Find("new read")!, extended));

        var mixedSafeGrant = allSafeGrant with
        {
            Verbs = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["commands"] = RemoteConsent.Always,
                ["show"] = RemoteConsent.Ask,
                ["open file"] = RemoteConsent.Always
            }
        };
        Assert.Equal(RemoteConsent.NoAccess, mixedSafeGrant.EffectiveLevelFor(extended.Find("new safe")!, extended));
        Assert.Equal(RemoteConsent.NoAccess, mixedSafeGrant.EffectiveLevelFor(extended.Find("new read")!, extended));
    }

    [Fact]
    public void PolicyJudgesPerCommandAndSynchronizesBaseVerbsAndClassesMirror()
    {
        var grant = RemoteControllerGrant.Ticked(DeviceA, "Phone", Manifest)
            .WithVerb("open file", RemoteConsent.Always, Manifest)
            .WithVerb("device screenshot", RemoteConsent.NoAccess, Manifest)
            .WithVerb("playback pause", RemoteConsent.Ask, Manifest)
            .WithVerb(RemoteBaseVerbs.RowId, RemoteConsent.Ask, Manifest);

        var settings = new RemoteControlSettings(true, [grant]);

        Assert.Equal(RemoteDecisionKind.Run,
            RemoteControlPolicy.Decide(RequestId, settings, DeviceA, "open file", Manifest).Kind);
        Assert.Equal(RemoteDecisionKind.Refuse,
            RemoteControlPolicy.Decide(RequestId, settings, DeviceA, "device screenshot", Manifest).Kind);
        Assert.Equal(RemoteDecisionKind.Ask,
            RemoteControlPolicy.Decide(RequestId, settings, DeviceA, "playback pause", Manifest).Kind);

        foreach (var baseVerb in RemoteBaseVerbs.All)
        {
            Assert.Equal(RemoteDecisionKind.Ask,
                RemoteControlPolicy.Decide(RequestId, settings, DeviceA, baseVerb, Manifest).Kind);
            Assert.Equal(AppCommandRemote.AccessAsk,
                RemoteControlPolicy.AccessFor(settings, DeviceA, Manifest.Find(baseVerb)!, Manifest));
        }

        Assert.Equal(AppCommandRemote.AccessAlways,
            RemoteControlPolicy.AccessFor(settings, DeviceA, Manifest.Find("open file")!, Manifest));
        Assert.Equal(AppCommandRemote.AccessNoAccess,
            RemoteControlPolicy.AccessFor(settings, DeviceA, Manifest.Find("device screenshot")!, Manifest));

        // Backward-compatible class mirror stores lowest level across verbs in each class.
        Assert.Null(grant.ConsentFor(RemoteRiskClass.ReadsUserData));
        Assert.Equal(RemoteConsent.Ask, grant.ConsentFor(RemoteRiskClass.Safe));

        var loweredReads = grant.WithVerb("open file", RemoteConsent.Ask, Manifest)
            .WithVerb("device screenshot", RemoteConsent.Always, Manifest);
        Assert.Equal(RemoteConsent.Ask, loweredReads.ConsentFor(RemoteRiskClass.ReadsUserData));
    }

    [Fact]
    public void TableStructureGroupsAndOrdersRowsAndCollapsesBaseVerbs()
    {
        var structure = RemoteControlTableModel.BuildStructure(Manifest);

        // WritesUserData has 0 remote verbs in StreamsPlayer, so it is omitted.
        Assert.Equal(
            [RemoteRiskClass.Safe, RemoteRiskClass.ReadsUserData, RemoteRiskClass.LeavesMachine, RemoteRiskClass.DevicePower, RemoteRiskClass.RunsCode],
            structure.Select(g => g.RiskClass));

        var safe = structure[0];
        Assert.Equal("class-safe", safe.AutomationId);
        Assert.Equal("cell.class-safe", safe.CellIdPrefix);
        Assert.Equal(RemoteBaseVerbs.RowId, safe.Rows[0].RowId);
        Assert.True(safe.Rows[0].IsBasics);
        Assert.Equal("row.row-basics", safe.Rows[0].AutomationId);
        Assert.Equal("cell.row-basics", safe.Rows[0].CellIdPrefix);
        Assert.Equal(4, safe.Rows[0].Verbs.Count);
        Assert.DoesNotContain(safe.Rows.Skip(1), row => RemoteBaseVerbs.Contains(row.RowId));

        var lockRow = structure.Single(g => g.RiskClass == RemoteRiskClass.DevicePower).Rows
            .Single(row => row.RowId == "device lock");
        Assert.Equal("row.device-lock", lockRow.AutomationId);
        Assert.Equal("cell.device-lock", lockRow.CellIdPrefix);
    }

    [Fact]
    public void AllDevicesSnapshotBulkOperationsConfirmationUndoAndNewDeviceIsolationWork()
    {
        var structure = RemoteControlTableModel.BuildStructure(Manifest);
        var grantA = RemoteControllerGrant.Ticked(DeviceA, "Phone", Manifest);
        var settings = new RemoteControlSettings(true, [grantA]);
        var listed = new (string DeviceId, string DeviceName)[] { (DeviceA, "Phone"), (DeviceB, "Tablet") };

        // Initial picker prefers first allowed device; when none allowed, selects AllDevicesId.
        Assert.Equal(DeviceA, RemoteControlTableModel.ChooseInitialPickerId(settings, [DeviceB, DeviceA], Manifest));
        Assert.Equal(RemoteControlTableModel.AllDevicesId,
            RemoteControlTableModel.ChooseInitialPickerId(new RemoteControlSettings(true, []), [DeviceA, DeviceB], Manifest));

        // All-devices snapshot marks differing safe rows as mixed and identical non-safe rows as none.
        var mixedSnap = RemoteControlTableModel.BuildSnapshot(settings, [DeviceA, DeviceB], structure, Manifest);
        var safeRowSnap = mixedSnap[0].Rows[0];
        Assert.True(safeRowSnap.IsMixed);
        Assert.Null(safeRowSnap.SelectedColumnId);
        var readRowSnap = mixedSnap[1].Rows[0];
        Assert.False(readRowSnap.IsMixed);
        Assert.Equal(RemoteControlTableModel.ColNone, readRowSnap.SelectedColumnId);

        // Bulk AllowAll across all devices raises all non-safe classes in contract order and records undo.
        var allowAll = RemoteControlTableModel.PlanBulkOperation(
            settings, listed, listed, null, RemoteBulkOperation.AllowAll, structure, Manifest);
        Assert.True(allowAll.RecordsUndo);
        Assert.True(allowAll.ChangedCount > 0);
        Assert.Equal(
            [RemoteRiskClass.ReadsUserData, RemoteRiskClass.LeavesMachine, RemoteRiskClass.DevicePower, RemoteRiskClass.RunsCode],
            allowAll.RaisedNonSafeClasses);
        Assert.Equal(RemoteDeviceSummaryKind.All,
            RemoteControlTableModel.DeviceSummary(allowAll.NextSettings, DeviceA, structure, Manifest));
        Assert.Equal(RemoteDeviceSummaryKind.All,
            RemoteControlTableModel.DeviceSummary(allowAll.NextSettings, DeviceB, structure, Manifest));

        // Repeating AllowAll is a no-op (button disabled).
        var repeatAllowAll = RemoteControlTableModel.PlanBulkOperation(
            allowAll.NextSettings, listed, listed, null, RemoteBulkOperation.AllowAll, structure, Manifest);
        Assert.Equal(0, repeatAllowAll.ChangedCount);

        // A third device joining later starts with no access (bulk is an act over listed devices, not a standing rule).
        Assert.Equal(RemoteDeviceSummaryKind.None,
            RemoteControlTableModel.DeviceSummary(allowAll.NextSettings, "device-c", structure, Manifest));

        // Undo restores exact prior state and skips devices no longer eligible.
        var undone = RemoteControlTableModel.ApplyUndo(
            allowAll.NextSettings, allowAll.UndoEntries, new HashSet<string>(StringComparer.Ordinal) { DeviceA });
        Assert.Equal(RemoteDeviceSummaryKind.Safe,
            RemoteControlTableModel.DeviceSummary(undone, DeviceA, structure, Manifest));

        // CopyToAll copies DeviceA's custom grants to DeviceB without asking for DeviceA again.
        var customA = grantA.WithVerb("open file", RemoteConsent.Ask, Manifest);
        var customSettings = new RemoteControlSettings(true, [customA]);
        var copyPlan = RemoteControlTableModel.PlanBulkOperation(
            customSettings, [(DeviceA, "Phone")], listed, DeviceA, RemoteBulkOperation.CopyToAll, structure, Manifest);
        Assert.True(copyPlan.RecordsUndo);
        Assert.Empty(copyPlan.RaisedNonSafeClasses);
        Assert.Equal(RemoteConsent.Ask,
            copyPlan.NextSettings.GrantFor(DeviceB)!.EffectiveLevelFor(Manifest.Find("open file")!, Manifest));
    }
}
