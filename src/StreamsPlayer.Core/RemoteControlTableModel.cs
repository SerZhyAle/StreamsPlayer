namespace StreamsPlayer.Core;

public enum RemoteDeviceSummaryKind
{
    None,
    Safe,
    All,
    Custom
}

public enum RemoteBulkOperation
{
    DenyAll,
    SafeOnly,
    AskAll,
    AllowAll,
    CopyToAll
}

public sealed record RemoteTableRowDef(
    string RowId,
    string RiskClass,
    bool IsBasics,
    bool ConfirmsOnDevice,
    IReadOnlyList<string> Verbs,
    AppCommandEntry PrimaryEntry,
    string AutomationId,
    string CellIdPrefix);

public sealed record RemoteTableGroupDef(
    string RiskClass,
    IReadOnlyList<RemoteTableRowDef> Rows,
    string AutomationId,
    string CellIdPrefix);

public sealed record RemoteTableRowSnapshot(
    RemoteTableRowDef Def,
    string? SelectedColumnId,
    bool IsMixed,
    bool OffersAlways);

public sealed record RemoteTableGroupSnapshot(
    RemoteTableGroupDef Def,
    string? SelectedColumnId,
    bool OffersAlways,
    IReadOnlyList<RemoteTableRowSnapshot> Rows);

public sealed record RemoteGrantUndoEntry(string DeviceId, RemoteControllerGrant? PreviousGrant);

public sealed record RemoteGrantEditPlan(
    RemoteControlSettings NextSettings,
    int ChangedCount,
    IReadOnlyList<string> RaisedNonSafeClasses,
    int RaisedDeviceCount,
    int RaisedRowCount,
    bool RecordsUndo,
    IReadOnlyList<RemoteGrantUndoEntry> UndoEntries);

/// <summary>
/// STRWIN-0369 (<c>REMOTE-CONTROL</c> 0.19 / <c>WINDOW.md</c> section 4 T3): pure Core command-access table layout,
/// snapshot evaluation, bulk/group/row edit planning, confirmation scope calculation, and one-step undo.
/// </summary>
public static class RemoteControlTableModel
{
    public const string AllDevicesId = "__all__";
    public const string ColNone = "none";
    public const string ColAsk = "ask";
    public const string ColAlways = "always";

    public static IReadOnlyList<RemoteTableGroupDef> BuildStructure(AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var remoteEntries = manifest.Commands.Where(command => command.Remote is not null).ToArray();
        var groups = new List<RemoteTableGroupDef>();

        foreach (var riskClass in RemoteRiskClass.All)
        {
            var entries = remoteEntries
                .Where(command => string.Equals(command.Risk, riskClass, StringComparison.Ordinal))
                .ToArray();
            if (entries.Length == 0)
            {
                continue;
            }

            var rows = new List<RemoteTableRowDef>();
            if (string.Equals(riskClass, RemoteRiskClass.Safe, StringComparison.Ordinal))
            {
                var baseEntries = entries
                    .Where(command => RemoteBaseVerbs.Contains(command.Name))
                    .ToArray();
                if (baseEntries.Length > 0)
                {
                    rows.Add(new RemoteTableRowDef(
                        RemoteBaseVerbs.RowId,
                        riskClass,
                        IsBasics: true,
                        ConfirmsOnDevice: baseEntries.Any(entry => entry.Remote!.ConfirmsOnDevice),
                        Verbs: baseEntries.Select(entry => entry.Name).ToArray(),
                        PrimaryEntry: baseEntries[0],
                        AutomationId: "row." + RemoteBaseVerbs.RowId,
                        CellIdPrefix: "cell." + RemoteBaseVerbs.RowId));
                }

                foreach (var entry in entries)
                {
                    if (RemoteBaseVerbs.Contains(entry.Name))
                    {
                        continue;
                    }

                    rows.Add(BuildVerbRow(entry));
                }
            }
            else
            {
                foreach (var entry in entries)
                {
                    rows.Add(BuildVerbRow(entry));
                }
            }

            groups.Add(new RemoteTableGroupDef(
                riskClass,
                rows,
                AutomationId: "class-" + riskClass,
                CellIdPrefix: "cell.class-" + riskClass));
        }

        return groups;
    }

    public static RemoteDeviceSummaryKind DeviceSummary(
        RemoteControlSettings settings,
        string deviceId,
        IReadOnlyList<RemoteTableGroupDef> groups,
        AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(manifest);

        var grant = settings.GrantFor(deviceId);
        if (grant is null || !grant.HasAnyAccess(manifest))
        {
            return RemoteDeviceSummaryKind.None;
        }

        var allRows = groups.SelectMany(group => group.Rows).ToArray();
        if (allRows.Length == 0)
        {
            return RemoteDeviceSummaryKind.None;
        }

        var allNone = true;
        var allMax = true;
        var safeOnly = true;

        foreach (var row in allRows)
        {
            var level = EffectiveRowLevel(grant, row, manifest);
            var maxLevel = RemoteConsent.Cap(RemoteConsent.Always, row.ConfirmsOnDevice);
            var isSafe = string.Equals(row.RiskClass, RemoteRiskClass.Safe, StringComparison.Ordinal);

            if (!string.Equals(level, RemoteConsent.NoAccess, StringComparison.Ordinal))
            {
                allNone = false;
            }

            if (!string.Equals(level, maxLevel, StringComparison.Ordinal))
            {
                allMax = false;
            }

            var expectedSafeOnly = isSafe ? maxLevel : RemoteConsent.NoAccess;
            if (!string.Equals(level, expectedSafeOnly, StringComparison.Ordinal))
            {
                safeOnly = false;
            }
        }

        if (allNone)
        {
            return RemoteDeviceSummaryKind.None;
        }

        if (allMax)
        {
            return RemoteDeviceSummaryKind.All;
        }

        return safeOnly ? RemoteDeviceSummaryKind.Safe : RemoteDeviceSummaryKind.Custom;
    }

    public static string ChooseInitialPickerId(
        RemoteControlSettings settings,
        IReadOnlyList<string> listedDeviceIds,
        AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(listedDeviceIds);
        ArgumentNullException.ThrowIfNull(manifest);

        foreach (var deviceId in listedDeviceIds)
        {
            if (settings.GrantFor(deviceId)?.HasAnyAccess(manifest) == true)
            {
                return deviceId;
            }
        }

        return AllDevicesId;
    }

    public static string ResolvePickerId(
        string? currentPickerId,
        bool initialized,
        RemoteControlSettings settings,
        IReadOnlyList<string> listedDeviceIds,
        AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(listedDeviceIds);
        ArgumentNullException.ThrowIfNull(manifest);

        if (!initialized)
        {
            return ChooseInitialPickerId(settings, listedDeviceIds, manifest);
        }

        if (string.Equals(currentPickerId, AllDevicesId, StringComparison.Ordinal))
        {
            return AllDevicesId;
        }

        if (!string.IsNullOrEmpty(currentPickerId)
            && listedDeviceIds.Contains(currentPickerId, StringComparer.Ordinal))
        {
            return currentPickerId;
        }

        return ChooseInitialPickerId(settings, listedDeviceIds, manifest);
    }

    public static IReadOnlyList<RemoteTableGroupSnapshot> BuildSnapshot(
        RemoteControlSettings settings,
        IReadOnlyList<string> targetDeviceIds,
        IReadOnlyList<RemoteTableGroupDef> groups,
        AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(targetDeviceIds);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(manifest);

        var snapshots = new List<RemoteTableGroupSnapshot>(groups.Count);
        foreach (var group in groups)
        {
            var rowSnapshots = new List<RemoteTableRowSnapshot>(group.Rows.Count);
            foreach (var row in group.Rows)
            {
                string? commonLevel = null;
                var mixed = false;

                foreach (var deviceId in targetDeviceIds)
                {
                    var level = EffectiveRowLevel(settings.GrantFor(deviceId), row, manifest);
                    if (commonLevel is null)
                    {
                        commonLevel = level;
                    }
                    else if (!string.Equals(commonLevel, level, StringComparison.Ordinal))
                    {
                        mixed = true;
                        commonLevel = null;
                        break;
                    }
                }

                var selectedCol = mixed || commonLevel is null ? null : RemoteConsent.ToColumnId(commonLevel);
                rowSnapshots.Add(new RemoteTableRowSnapshot(row, selectedCol, mixed, OffersAlways: !row.ConfirmsOnDevice));
            }

            var groupOffersAlways = group.Rows.Any(row => !row.ConfirmsOnDevice);
            var groupSelected = ResolveGroupSelectedColumn(settings, targetDeviceIds, group.Rows, groupOffersAlways, manifest);
            snapshots.Add(new RemoteTableGroupSnapshot(group, groupSelected, groupOffersAlways, rowSnapshots));
        }

        return snapshots;
    }

    public static RemoteGrantEditPlan PlanRowChange(
        RemoteControlSettings settings,
        IReadOnlyList<(string DeviceId, string DeviceName)> targetDevices,
        string rowId,
        string targetColumnId,
        IReadOnlyList<RemoteTableGroupDef> groups,
        AppCommandManifest manifest,
        bool isAllDevicesScope)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(targetDevices);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(manifest);

        var targetLevel = RemoteConsent.FromColumnId(targetColumnId);
        return PlanCore(
            settings,
            targetDevices,
            groups,
            manifest,
            recordsUndo: isAllDevicesScope,
            (grant, row) => string.Equals(row.RowId, rowId, StringComparison.Ordinal)
                ? targetLevel
                : EffectiveRowLevel(grant, row, manifest));
    }

    public static RemoteGrantEditPlan PlanGroupChange(
        RemoteControlSettings settings,
        IReadOnlyList<(string DeviceId, string DeviceName)> targetDevices,
        string riskClass,
        string targetColumnId,
        IReadOnlyList<RemoteTableGroupDef> groups,
        AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(targetDevices);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(manifest);

        var targetLevel = RemoteConsent.FromColumnId(targetColumnId);
        return PlanCore(
            settings,
            targetDevices,
            groups,
            manifest,
            recordsUndo: true,
            (grant, row) => string.Equals(row.RiskClass, riskClass, StringComparison.Ordinal)
                ? targetLevel
                : EffectiveRowLevel(grant, row, manifest));
    }

    public static RemoteGrantEditPlan PlanBulkOperation(
        RemoteControlSettings settings,
        IReadOnlyList<(string DeviceId, string DeviceName)> targetDevices,
        IReadOnlyList<(string DeviceId, string DeviceName)> allListedDevices,
        string? sourceDeviceId,
        RemoteBulkOperation operation,
        IReadOnlyList<RemoteTableGroupDef> groups,
        AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(targetDevices);
        ArgumentNullException.ThrowIfNull(allListedDevices);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(manifest);

        if (operation == RemoteBulkOperation.CopyToAll)
        {
            if (string.IsNullOrEmpty(sourceDeviceId))
            {
                return EmptyPlan(settings);
            }

            var sourceGrant = settings.GrantFor(sourceDeviceId);
            var destinations = allListedDevices
                .Where(device => !string.Equals(device.DeviceId, sourceDeviceId, StringComparison.Ordinal))
                .ToArray();
            return PlanCore(
                settings,
                destinations,
                groups,
                manifest,
                recordsUndo: true,
                (_, row) => EffectiveRowLevel(sourceGrant, row, manifest));
        }

        return PlanCore(
            settings,
            targetDevices,
            groups,
            manifest,
            recordsUndo: true,
            (_, row) => operation switch
            {
                RemoteBulkOperation.DenyAll => RemoteConsent.NoAccess,
                RemoteBulkOperation.SafeOnly => string.Equals(row.RiskClass, RemoteRiskClass.Safe, StringComparison.Ordinal)
                    ? RemoteConsent.Always
                    : RemoteConsent.NoAccess,
                RemoteBulkOperation.AskAll => RemoteConsent.Ask,
                RemoteBulkOperation.AllowAll => RemoteConsent.Always,
                _ => RemoteConsent.NoAccess
            });
    }

    public static RemoteControlSettings ApplyUndo(
        RemoteControlSettings current,
        IReadOnlyList<RemoteGrantUndoEntry> undoEntries,
        IReadOnlySet<string> eligibleDeviceIds)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(undoEntries);
        ArgumentNullException.ThrowIfNull(eligibleDeviceIds);

        var updated = current;
        foreach (var entry in undoEntries)
        {
            if (!eligibleDeviceIds.Contains(entry.DeviceId))
            {
                continue;
            }

            updated = entry.PreviousGrant is { } prior
                ? updated.WithGrant(prior)
                : updated.WithoutGrant(entry.DeviceId);
        }

        return updated;
    }

    public static string EffectiveRowLevel(
        RemoteControllerGrant? grant,
        RemoteTableRowDef row,
        AppCommandManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(manifest);
        return grant is null
            ? RemoteConsent.NoAccess
            : grant.EffectiveLevelFor(row.PrimaryEntry, manifest);
    }

    private static RemoteTableRowDef BuildVerbRow(AppCommandEntry entry)
    {
        var slug = entry.Name.Replace(' ', '-');
        return new RemoteTableRowDef(
            entry.Name,
            entry.Risk,
            IsBasics: false,
            ConfirmsOnDevice: entry.Remote!.ConfirmsOnDevice,
            Verbs: [entry.Name],
            PrimaryEntry: entry,
            AutomationId: "row." + slug,
            CellIdPrefix: "cell." + slug);
    }

    private static string? ResolveGroupSelectedColumn(
        RemoteControlSettings settings,
        IReadOnlyList<string> targetDeviceIds,
        IReadOnlyList<RemoteTableRowDef> rows,
        bool groupOffersAlways,
        AppCommandManifest manifest)
    {
        if (targetDeviceIds.Count == 0 || rows.Count == 0)
        {
            return null;
        }

        var allNone = true;
        var allAsk = true;
        var allMax = groupOffersAlways;

        foreach (var deviceId in targetDeviceIds)
        {
            var grant = settings.GrantFor(deviceId);
            foreach (var row in rows)
            {
                var level = EffectiveRowLevel(grant, row, manifest);
                var maxLevel = RemoteConsent.Cap(RemoteConsent.Always, row.ConfirmsOnDevice);

                if (!string.Equals(level, RemoteConsent.NoAccess, StringComparison.Ordinal))
                {
                    allNone = false;
                }

                if (!string.Equals(level, RemoteConsent.Ask, StringComparison.Ordinal))
                {
                    allAsk = false;
                }

                if (!string.Equals(level, maxLevel, StringComparison.Ordinal))
                {
                    allMax = false;
                }
            }
        }

        if (allNone)
        {
            return ColNone;
        }

        if (allMax)
        {
            return ColAlways;
        }

        return allAsk ? ColAsk : null;
    }

    private static RemoteGrantEditPlan PlanCore(
        RemoteControlSettings settings,
        IReadOnlyList<(string DeviceId, string DeviceName)> targetDevices,
        IReadOnlyList<RemoteTableGroupDef> groups,
        AppCommandManifest manifest,
        bool recordsUndo,
        Func<RemoteControllerGrant?, RemoteTableRowDef, string> desiredLevel)
    {
        var next = settings;
        var changedCount = 0;
        var raisedClasses = new HashSet<string>(StringComparer.Ordinal);
        var raisedDevices = new HashSet<string>(StringComparer.Ordinal);
        var raisedRowCount = 0;
        var undoEntries = new List<RemoteGrantUndoEntry>();
        var allRows = groups.SelectMany(group => group.Rows).ToArray();

        foreach (var (deviceId, deviceName) in targetDevices)
        {
            var prevGrant = settings.GrantFor(deviceId);
            var updates = new Dictionary<string, string>(StringComparer.Ordinal);
            var deviceChanged = false;

            foreach (var row in allRows)
            {
                var oldLevel = EffectiveRowLevel(prevGrant, row, manifest);
                var nextLevel = RemoteConsent.Cap(desiredLevel(prevGrant, row), row.ConfirmsOnDevice);
                updates[row.RowId] = nextLevel;

                if (!string.Equals(oldLevel, nextLevel, StringComparison.Ordinal))
                {
                    deviceChanged = true;
                    changedCount++;
                    if (!string.Equals(row.RiskClass, RemoteRiskClass.Safe, StringComparison.Ordinal)
                        && string.Equals(nextLevel, RemoteConsent.Always, StringComparison.Ordinal))
                    {
                        raisedClasses.Add(row.RiskClass);
                        raisedDevices.Add(deviceId);
                        raisedRowCount++;
                    }
                }
            }

            if (!deviceChanged)
            {
                continue;
            }

            var baseGrant = prevGrant ?? new RemoteControllerGrant(
                deviceId,
                deviceName,
                new Dictionary<string, string>(StringComparer.Ordinal))
            {
                Verbs = new Dictionary<string, string>(StringComparer.Ordinal)
            };

            var updatedGrant = baseGrant.WithVerbs(updates, manifest);
            if (!string.IsNullOrWhiteSpace(deviceName)
                && !string.Equals(updatedGrant.DeviceName, deviceName, StringComparison.Ordinal))
            {
                updatedGrant = updatedGrant with { DeviceName = deviceName };
            }

            next = updatedGrant.HasAnyAccess(manifest)
                ? next.WithGrant(updatedGrant)
                : next.WithoutGrant(deviceId);
            undoEntries.Add(new RemoteGrantUndoEntry(deviceId, prevGrant));
        }

        var orderedRaised = RemoteRiskClass.All
            .Where(raisedClasses.Contains)
            .ToArray();

        return new RemoteGrantEditPlan(
            next,
            changedCount,
            orderedRaised,
            raisedDevices.Count,
            raisedRowCount,
            recordsUndo && changedCount > 0,
            undoEntries);
    }

    private static RemoteGrantEditPlan EmptyPlan(RemoteControlSettings settings) =>
        new(settings, 0, [], 0, 0, false, []);
}
