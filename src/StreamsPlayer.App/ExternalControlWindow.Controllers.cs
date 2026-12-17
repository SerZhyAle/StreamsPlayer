using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

public partial class ExternalControlWindow
{
    private static readonly IReadOnlyList<RemoteTableGroupDef> TableStructure =
        RemoteControlTableModel.BuildStructure(AppRemoteSurface.Manifest);

    private KitRows? _t3TableRows;
    private RemoteControlSettings _t3Settings = RemoteControlSettings.Off;
    private IReadOnlyList<ExchangeDeviceRecord> _t3Listed = [];
    private string? _t3PickerId;
    private bool _t3PickerInitialized;
    private bool _syncingT3Picker;
    private bool _t3Busy;
    private IReadOnlyList<RemoteGrantUndoEntry>? _t3UndoEntries;
    private int _t3UndoCount;
    private readonly HashSet<(string DeviceId, string RiskClass)> _confirmedSingleRowClasses = [];

    // The help picture shows every group but only a sample of commands: the full table is taller than any picture.
    private bool _helpPicture;

    internal void PopulateT3ForCapture(IReadOnlyList<ExchangeDeviceRecord> listed, RemoteControlSettings settings)
    {
        _helpPicture = true;
        _t3UndoEntries = null;
        _t3UndoCount = 0;
        RenderControllers(settings, listed);
    }

    private void RefreshControllers(RemoteControlSettings settings)
    {
        var listed = settings.Listening ? Target.Controllers : [];
        RenderControllers(settings, listed);
    }

    private void RenderControllers(RemoteControlSettings settings, IReadOnlyList<ExchangeDeviceRecord> listed)
    {
        _t3Settings = settings;
        _t3Listed = listed;

        if (!settings.Listening || listed.Count == 0)
        {
            _t3UndoEntries = null;
            _t3UndoCount = 0;
            _t3PickerInitialized = false;
            _t3PickerId = null;
            ControllersTablePanel.Visibility = Visibility.Collapsed;
            ControllersState.Visibility = Visibility.Visible;
            ControllersState.SetResourceReference(TextBlock.TextProperty,
                settings.Listening ? "RemoteControllersEmpty" : "RemoteControllersOff");
            AutomationProperties.SetAutomationId(ControllersState,
                settings.Listening ? "t3-empty" : "t3-off");
            return;
        }

        ControllersState.Visibility = Visibility.Collapsed;
        ControllersTablePanel.Visibility = Visibility.Visible;

        var listedIds = listed.Select(device => device.DeviceId).ToArray();
        _t3PickerId = RemoteControlTableModel.ResolvePickerId(
            _t3PickerId, _t3PickerInitialized, settings, listedIds, AppRemoteSurface.Manifest);
        _t3PickerInitialized = true;

        UpdateT3PickerItems(settings, listed);
        UpdateT3Toolbar(settings, listed);
        EnsureT3TableHost();
        _t3TableRows!.RefreshInPlace();
    }

    private void UpdateT3PickerItems(RemoteControlSettings settings, IReadOnlyList<ExchangeDeviceRecord> listed)
    {
        _syncingT3Picker = true;
        try
        {
            T3DevicePicker.Items.Clear();

            var allItem = new ComboBoxItem
            {
                Tag = RemoteControlTableModel.AllDevicesId,
                Content = LocalizationService.Format("RemoteAllDevices", listed.Count)
            };
            AutomationProperties.SetAutomationId(allItem, "all-devices");
            T3DevicePicker.Items.Add(allItem);

            ComboBoxItem selectedItem = allItem;
            for (var index = 0; index < listed.Count; index++)
            {
                var device = listed[index];
                var item = new ComboBoxItem
                {
                    Tag = device.DeviceId,
                    Content = FormatT3DeviceEntry(settings, device)
                };
                AutomationProperties.SetAutomationId(item, $"device.{index + 1}");
                T3DevicePicker.Items.Add(item);
                if (string.Equals(device.DeviceId, _t3PickerId, StringComparison.Ordinal))
                {
                    selectedItem = item;
                }
            }

            T3DevicePicker.SelectedItem = selectedItem;
        }
        finally
        {
            _syncingT3Picker = false;
        }
    }

    private static string FormatT3DeviceEntry(RemoteControlSettings settings, ExchangeDeviceRecord device)
    {
        var presence = device.IsOnline
            ? LocalizationService.Get("RemoteOnline")
            : device.LastSeen is { } seen
                ? LocalizationService.Format(
                    RemoteControlPanelModel.ShowsLastSeenWhenOffline(device) ? "RemoteLastSeen" : "RemoteOfflineSince",
                    RemoteControlText.Time(seen))
                : LocalizationService.Get("RemoteOffline");

        var summaryKey = RemoteControlTableModel.DeviceSummary(settings, device.DeviceId, TableStructure, AppRemoteSurface.Manifest) switch
        {
            RemoteDeviceSummaryKind.Safe => "RemoteSumSafe",
            RemoteDeviceSummaryKind.All => "RemoteSumAll",
            RemoteDeviceSummaryKind.Custom => "RemoteSumCustom",
            _ => "RemoteSumNone"
        };

        return $"{device.DeviceName} · {RemoteControlText.Program(device.Product)} · {presence} · {LocalizationService.Get(summaryKey)}";
    }

    private void UpdateT3Toolbar(RemoteControlSettings settings, IReadOnlyList<ExchangeDeviceRecord> listed)
    {
        var targets = CurrentT3Targets();
        var allListed = ToDevicePairs(listed);
        var isSingle = !IsAllDevicesPicked;
        var singleSourceId = isSingle ? _t3PickerId : null;

        BulkNoneButton.IsEnabled = !_t3Busy && PlanBulk(settings, targets, allListed, singleSourceId, RemoteBulkOperation.DenyAll).ChangedCount > 0;
        BulkSafeButton.IsEnabled = !_t3Busy && PlanBulk(settings, targets, allListed, singleSourceId, RemoteBulkOperation.SafeOnly).ChangedCount > 0;
        BulkAskButton.IsEnabled = !_t3Busy && PlanBulk(settings, targets, allListed, singleSourceId, RemoteBulkOperation.AskAll).ChangedCount > 0;
        BulkAlwaysButton.IsEnabled = !_t3Busy && PlanBulk(settings, targets, allListed, singleSourceId, RemoteBulkOperation.AllowAll).ChangedCount > 0;

        BulkCopyButton.Visibility = isSingle && listed.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        BulkCopyButton.IsEnabled = !_t3Busy && isSingle && listed.Count > 1
            && PlanBulk(settings, targets, allListed, singleSourceId, RemoteBulkOperation.CopyToAll).ChangedCount > 0;

        T3DevicePicker.IsEnabled = !_t3Busy;
        if (_t3UndoEntries is { Count: > 0 } && _t3UndoCount > 0)
        {
            T3UndoText.Text = LocalizationService.Format("RemoteBulkDone", _t3UndoCount);
            T3UndoButton.IsEnabled = !_t3Busy;
            T3UndoBar.Visibility = Visibility.Visible;
        }
        else
        {
            T3UndoBar.Visibility = Visibility.Collapsed;
        }
    }

    private void EnsureT3TableHost()
    {
        if (_t3TableRows is not null)
        {
            return;
        }

        var tableSetting = new ChoiceTableSetting("t3-table", string.Empty)
        {
            Read = BuildChoiceTableData,
            SelectCell = OnChoiceTableCellSelectedAsync
        };
        var group = new SettingGroup("t3-table", string.Empty)
        {
            Collapsible = false,
            InitiallyOpen = true,
            Flow = GroupFlow.OneColumn,
            Rows = [tableSetting]
        };

        _t3TableRows = new KitRows([group], session: null);
        T3TableHost.Content = _t3TableRows;
    }

    private ChoiceTableData BuildChoiceTableData()
    {
        var targetIds = CurrentT3Targets().Select(target => target.DeviceId).ToArray();
        var snapshots = RemoteControlTableModel.BuildSnapshot(
            _t3Settings, targetIds, TableStructure, AppRemoteSurface.Manifest);

        var groups = new ChoiceTableGroup[snapshots.Count];
        for (var groupIndex = 0; groupIndex < snapshots.Count; groupIndex++)
        {
            var groupSnap = snapshots[groupIndex];
            var shown = !_helpPicture ? groupSnap.Rows.Count : groupIndex == 0 ? Math.Min(2, groupSnap.Rows.Count) : 0;
            var rows = new ChoiceTableRow[shown];
            for (var rowIndex = 0; rowIndex < shown; rowIndex++)
            {
                var rowSnap = groupSnap.Rows[rowIndex];
                var caption = rowSnap.Def.IsBasics
                    ? LocalizationService.Get("RemoteRowBasics")
                    : RemoteControlText.Summary(rowSnap.Def.PrimaryEntry);
                rows[rowIndex] = new ChoiceTableRow(rowSnap.Def.RowId, caption)
                {
                    Description = rowSnap.Def.ConfirmsOnDevice ? LocalizationService.Get("RemoteAsksHere") : null,
                    SelectedColumnId = rowSnap.SelectedColumnId,
                    Badge = rowSnap.IsMixed ? LocalizationService.Get("RemoteMixed") : null,
                    BadgeTone = Tone.Warning,
                    UnavailableColumns = rowSnap.OffersAlways ? null : [RemoteControlTableModel.ColAlways],
                    IsEnabled = !_t3Busy,
                    AutomationId = rowSnap.Def.AutomationId,
                    CellIdPrefix = rowSnap.Def.CellIdPrefix
                };
            }

            groups[groupIndex] = new ChoiceTableGroup(groupSnap.Def.RiskClass, RemoteControlText.ClassName(groupSnap.Def.RiskClass))
            {
                SelectedColumnId = groupSnap.SelectedColumnId,
                UnavailableColumns = groupSnap.OffersAlways ? null : [RemoteControlTableModel.ColAlways],
                Selectable = true,
                IsEnabled = !_t3Busy,
                AutomationId = groupSnap.Def.AutomationId,
                CellIdPrefix = groupSnap.Def.CellIdPrefix,
                Rows = rows
            };
        }

        return new ChoiceTableData
        {
            CaptionHeading = LocalizationService.Get("RemoteColCommand"),
            CaptionHeadingAutomationId = "col-command",
            Columns =
            [
                new ChoiceTableColumn(
                    RemoteControlTableModel.ColNone,
                    LocalizationService.Get("RemoteColNone"),
                    LocalizationService.Get("RemoteConsentNone"))
                {
                    AutomationId = "col-none"
                },
                new ChoiceTableColumn(
                    RemoteControlTableModel.ColAsk,
                    LocalizationService.Get("RemoteColAsk"),
                    LocalizationService.Get("RemoteConsentAsk"))
                {
                    AutomationId = "col-ask"
                },
                new ChoiceTableColumn(
                    RemoteControlTableModel.ColAlways,
                    LocalizationService.Get("RemoteColAlways"),
                    LocalizationService.Get("RemoteConsentAlways"))
                {
                    AutomationId = "col-always"
                }
            ],
            Groups = groups
        };
    }

    private void T3DevicePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingT3Picker || _t3Listed.Count == 0)
        {
            return;
        }

        if (T3DevicePicker.SelectedItem is ComboBoxItem { Tag: string pickedId })
        {
            _t3PickerId = pickedId;
            _t3PickerInitialized = true;
            UpdateT3Toolbar(_t3Settings, _t3Listed);
            _t3TableRows?.RefreshInPlace();
        }
    }

    private void BulkNone_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(BulkNone_Click), () => RunBulkAsync(RemoteBulkOperation.DenyAll));

    private void BulkSafe_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(BulkSafe_Click), () => RunBulkAsync(RemoteBulkOperation.SafeOnly));

    private void BulkAsk_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(BulkAsk_Click), () => RunBulkAsync(RemoteBulkOperation.AskAll));

    private void BulkAlways_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(BulkAlways_Click), () => RunBulkAsync(RemoteBulkOperation.AllowAll));

    private void BulkCopy_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(BulkCopy_Click), () => RunBulkAsync(RemoteBulkOperation.CopyToAll));

    private void T3Undo_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(T3Undo_Click), UndoT3ChangeAsync);

    private async Task RunBulkAsync(RemoteBulkOperation operation)
    {
        if (_t3Busy || _t3Listed.Count == 0)
        {
            return;
        }

        var allListed = ToDevicePairs(_t3Listed);
        var targets = CurrentT3Targets();
        var sourceId = IsAllDevicesPicked ? null : _t3PickerId;
        RemoteGrantEditPlan PlanFor(RemoteControlSettings settings, IReadOnlySet<string> eligibleIds)
        {
            var liveAll = allListed.Where(device => eligibleIds.Contains(device.DeviceId)).ToArray();
            var liveTargets = targets.Where(device => eligibleIds.Contains(device.DeviceId)).ToArray();
            if (operation == RemoteBulkOperation.CopyToAll
                && (string.IsNullOrEmpty(sourceId) || !eligibleIds.Contains(sourceId)))
            {
                return PlanBulk(settings, [], [], null, operation);
            }

            return PlanBulk(settings, liveTargets, liveAll, sourceId, operation);
        }

        await ApplyEditPlanAsync(
            PlanFor,
            isSingleRowSingleDevice: false,
            isAllDevicesScope: IsAllDevicesPicked || operation == RemoteBulkOperation.CopyToAll,
            fromTableCell: false);
    }

    private async Task OnChoiceTableCellSelectedAsync(ChoiceTableSelection selection)
    {
        if (_t3Busy || _t3Listed.Count == 0)
        {
            return;
        }

        var targets = CurrentT3Targets();
        var isAllDevices = IsAllDevicesPicked;
        RemoteGrantEditPlan PlanFor(RemoteControlSettings settings, IReadOnlySet<string> eligibleIds)
        {
            var liveTargets = targets.Where(device => eligibleIds.Contains(device.DeviceId)).ToArray();
            return selection.IsGroup
                ? RemoteControlTableModel.PlanGroupChange(
                    settings, liveTargets, selection.GroupId, selection.ColumnId, TableStructure, AppRemoteSurface.Manifest)
                : RemoteControlTableModel.PlanRowChange(
                    settings, liveTargets, selection.RowId, selection.ColumnId, TableStructure, AppRemoteSurface.Manifest, isAllDevices);
        }

        await ApplyEditPlanAsync(
            PlanFor,
            isSingleRowSingleDevice: !selection.IsGroup && !isAllDevices,
            isAllDevicesScope: isAllDevices,
            fromTableCell: true);
    }

    private async Task ApplyEditPlanAsync(
        Func<RemoteControlSettings, IReadOnlySet<string>, RemoteGrantEditPlan> buildPlan,
        bool isSingleRowSingleDevice,
        bool isAllDevicesScope,
        bool fromTableCell)
    {
        var previewEligible = _t3Listed.Select(device => device.DeviceId).ToHashSet(StringComparer.Ordinal);
        var preview = buildPlan(_t3Settings, previewEligible);
        if (preview.ChangedCount == 0)
        {
            if (!fromTableCell)
            {
                RefreshControllers(Target.Settings);
            }
            return;
        }

        if (preview.RaisedNonSafeClasses.Count > 0)
        {
            var alreadyConfirmed = isSingleRowSingleDevice
                && preview.RaisedNonSafeClasses.Count == 1
                && _t3PickerId is { } pickerId
                && _confirmedSingleRowClasses.Contains((pickerId, preview.RaisedNonSafeClasses[0]));

            if (!alreadyConfirmed)
            {
                if (!ConfirmAlwaysRaise(preview, isSingleRowSingleDevice, isAllDevicesScope))
                {
                    if (!fromTableCell)
                    {
                        RefreshControllers(Target.Settings);
                    }
                    return;
                }

                if (isSingleRowSingleDevice
                    && preview.RaisedNonSafeClasses.Count == 1
                    && _t3PickerId is { } acceptedDeviceId)
                {
                    _confirmedSingleRowClasses.Add((acceptedDeviceId, preview.RaisedNonSafeClasses[0]));
                }
            }
        }

        _t3Busy = true;
        UpdateT3Toolbar(_t3Settings, _t3Listed);
        RemoteGrantEditPlan? committed = null;
        var saved = await Target.UpdateSettingsAsync(settings =>
        {
            var eligibleIds = Target.Controllers.Select(device => device.DeviceId).ToHashSet(StringComparer.Ordinal);
            var activePlan = buildPlan(settings, eligibleIds);
            committed = activePlan;
            return activePlan.ChangedCount == 0 ? settings : activePlan.NextSettings;
        }, "external-control");

        if (_closed)
        {
            return;
        }

        _t3Busy = false;
        T3SaveError.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
        if (saved && committed is { ChangedCount: > 0 } done)
        {
            _t3UndoEntries = done.RecordsUndo ? done.UndoEntries : null;
            _t3UndoCount = done.RecordsUndo ? done.ChangedCount : 0;
        }

        RefreshControllers(Target.Settings);
    }

    private async Task UndoT3ChangeAsync()
    {
        if (_t3Busy || _t3UndoEntries is not { Count: > 0 } undoEntries)
        {
            return;
        }

        _t3Busy = true;
        UpdateT3Toolbar(_t3Settings, _t3Listed);
        var saved = await Target.UpdateSettingsAsync(settings =>
        {
            var eligibleIds = Target.Controllers.Select(device => device.DeviceId).ToHashSet(StringComparer.Ordinal);
            return RemoteControlTableModel.ApplyUndo(settings, undoEntries, eligibleIds);
        }, "external-control-undo");

        if (_closed)
        {
            return;
        }

        _t3Busy = false;
        T3SaveError.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
        if (saved)
        {
            _t3UndoEntries = null;
            _t3UndoCount = 0;
        }

        RefreshControllers(Target.Settings);
    }

    private bool ConfirmAlwaysRaise(RemoteGrantEditPlan plan, bool isSingleRowSingleDevice, bool isAllDevicesScope)
    {
        string body;
        var singleDeviceName = _t3Listed
            .FirstOrDefault(device => string.Equals(device.DeviceId, _t3PickerId, StringComparison.Ordinal))
            ?.DeviceName ?? string.Empty;

        if (isSingleRowSingleDevice
            && plan.RaisedDeviceCount == 1
            && plan.RaisedNonSafeClasses.Count == 1
            && plan.RaisedRowCount == 1)
        {
            body = LocalizationService.Format("RemoteAlwaysBody", singleDeviceName);
        }
        else
        {
            var who = isAllDevicesScope || plan.RaisedDeviceCount > 1 || string.IsNullOrWhiteSpace(singleDeviceName)
                ? LocalizationService.Format("RemoteAllDevices", _t3Listed.Count)
                : singleDeviceName;
            var classNames = string.Join(", ", plan.RaisedNonSafeClasses.Select(RemoteControlText.ClassName));
            body = LocalizationService.Format("RemoteBulkAlwaysBody", who, classNames);
        }

        return KitDialogHelper.ShowQuestion(
            this,
            "remote-confirm-always",
            LocalizationService.Get("RemoteAlwaysTitle"),
            body,
            Tone.Warning,
            [
                new DialogAnswer("cancel", LocalizationService.Get("RemoteCancel"), AnswerRole.Cancel) { IsDefault = true },
                new DialogAnswer("allow", LocalizationService.Get("RemoteConsentAlways"), AnswerRole.Affirmative)
            ]).IsAffirmative;
    }

    private bool IsAllDevicesPicked =>
        string.IsNullOrEmpty(_t3PickerId)
        || string.Equals(_t3PickerId, RemoteControlTableModel.AllDevicesId, StringComparison.Ordinal);

    private IReadOnlyList<(string DeviceId, string DeviceName)> CurrentT3Targets()
    {
        if (IsAllDevicesPicked)
        {
            return ToDevicePairs(_t3Listed);
        }

        var selected = _t3Listed.FirstOrDefault(device => string.Equals(device.DeviceId, _t3PickerId, StringComparison.Ordinal));
        return selected is null ? [] : [(selected.DeviceId, selected.DeviceName)];
    }

    private static IReadOnlyList<(string DeviceId, string DeviceName)> ToDevicePairs(IReadOnlyList<ExchangeDeviceRecord> listed) =>
        listed.Select(device => (device.DeviceId, device.DeviceName)).ToArray();

    private static RemoteGrantEditPlan PlanBulk(
        RemoteControlSettings settings,
        IReadOnlyList<(string DeviceId, string DeviceName)> targets,
        IReadOnlyList<(string DeviceId, string DeviceName)> allListed,
        string? sourceDeviceId,
        RemoteBulkOperation operation) =>
        RemoteControlTableModel.PlanBulkOperation(
            settings, targets, allListed, sourceDeviceId, operation, TableStructure, AppRemoteSurface.Manifest);
}
