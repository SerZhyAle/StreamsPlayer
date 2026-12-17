using System.Text.Json;
using System.Text.RegularExpressions;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0384: regression tests for device selection, controller UI guards,
/// CLI command-list return metadata, and session-startup tracking (S08-3..S08-5, S08-9, S13-2, S13-5, X1-8, L5).
/// </summary>
public sealed class RemoteControlControllerAuditTests
{
    private static AppSourceFile Source(string fileName) => Assert.Single(AppSourceFile.LoadAll(fileName));

    private static string Body(AppSourceFile file, string declarationPattern)
    {
        var match = Regex.Match(file.Masked, declarationPattern);
        Assert.True(match.Success, $"{file.Name}: no declaration matches {declarationPattern}");
        var open = file.Masked.IndexOf('{', match.Index);
        var arrow = file.Masked.IndexOf("=>", match.Index, StringComparison.Ordinal);
        if (arrow >= 0 && (open < 0 || arrow < open))
        {
            return file.Masked[arrow..file.ExpressionEnd(arrow)];
        }

        var depth = 0;
        for (var position = open; position < file.Masked.Length; position++)
        {
            depth += file.Masked[position] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return file.Masked[open..(position + 1)];
            }
        }

        throw new InvalidOperationException($"{file.Name}: unbalanced braces after {declarationPattern}");
    }

    [Fact]
    public void S08_3_ResolveDeviceSelectionPreservesChosenDeviceWhenOfflineOrVanished()
    {
        var phone = new ExchangeDeviceRecord("phone-1", "Phone", IsOnline: true, TakesCommands: true);
        var tablet = new ExchangeDeviceRecord("tablet-1", "Tablet", IsOnline: true, TakesCommands: true);

        var initial = RemoteControlPanelModel.ResolveDeviceSelection([phone, tablet], "missing-id", currentDevice: null);
        Assert.Equal(RemoteDeviceSelectionAction.SelectOnline, initial.Action);
        Assert.Equal("phone-1", initial.Device?.DeviceId);
        Assert.True(initial.ShouldLoad);

        var phoneOffline = phone with { IsOnline = false };
        var wentOffline = RemoteControlPanelModel.ResolveDeviceSelection([tablet, phoneOffline], "phone-1", phone);
        Assert.Equal(RemoteDeviceSelectionAction.KeepUnavailable, wentOffline.Action);
        Assert.Equal("phone-1", wentOffline.Device?.DeviceId);
        Assert.False(wentOffline.ShouldLoad);

        var cameBack = RemoteControlPanelModel.ResolveDeviceSelection([phone, tablet], "phone-1", phoneOffline);
        Assert.Equal(RemoteDeviceSelectionAction.SelectOnline, cameBack.Action);
        Assert.Equal("phone-1", cameBack.Device?.DeviceId);
        Assert.True(cameBack.ShouldLoad);

        var steady = RemoteControlPanelModel.ResolveDeviceSelection([phone, tablet], "phone-1", phone);
        Assert.Equal(RemoteDeviceSelectionAction.SelectOnline, steady.Action);
        Assert.False(steady.ShouldLoad);

        var vanished = RemoteControlPanelModel.ResolveDeviceSelection([tablet], "phone-1", phone);
        Assert.Equal(RemoteDeviceSelectionAction.KeepUnavailable, vanished.Action);
        Assert.Null(vanished.Device);
        Assert.False(vanished.ShouldLoad);

        var empty = RemoteControlPanelModel.ResolveDeviceSelection([], "phone-1", phone);
        Assert.Equal(RemoteDeviceSelectionAction.None, empty.Action);
        Assert.Null(empty.Device);

        // STRWIN-0417 (S21-2): the window keeps the vanished record offline, so later refreshes (an empty list included)
        // still hold the chosen device and never move the panel to another one.
        var kept = RemoteControlPanelModel.RetainChosenDevice(phone, "phone-1");
        Assert.NotNull(kept);
        Assert.False(kept.IsOnline);
        var second = RemoteControlPanelModel.ResolveDeviceSelection([tablet], "phone-1", kept);
        Assert.Equal(RemoteDeviceSelectionAction.KeepUnavailable, second.Action);
        var afterEmpty = RemoteControlPanelModel.RetainChosenDevice(kept, "phone-1");
        Assert.Equal(RemoteDeviceSelectionAction.KeepUnavailable,
            RemoteControlPanelModel.ResolveDeviceSelection([tablet], "phone-1", afterEmpty).Action);
        var back = RemoteControlPanelModel.ResolveDeviceSelection([phone, tablet], "phone-1", afterEmpty);
        Assert.Equal("phone-1", back.Device?.DeviceId);
        Assert.True(back.ShouldLoad);
        Assert.Null(RemoteControlPanelModel.RetainChosenDevice(tablet, "phone-1"));

        var window = Source("ExternalControlWindow.Controller.cs");
        Assert.Contains("RetainChosenDevice(", Body(window, @"private void ShowSelectedDeviceUnavailable\("), StringComparison.Ordinal);
        Assert.Contains("RetainChosenDevice(", Body(window, @"private void ClearSelectedDevicePanel\("), StringComparison.Ordinal);
    }

    [Fact]
    public void X1_8_CommandsManifestReturnsMatchRemoteViewTopLevelMembers()
    {
        using var doc = JsonDocument.Parse(AppCommandManifest.EmbeddedBytes);
        var commandsEntry = doc.RootElement.GetProperty("commands").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == "commands");
        var documentedReturns = commandsEntry.GetProperty("returns").EnumerateArray()
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();

        var remoteView = RemoteCommandArguments.RemoteView(AppCommandManifest.EmbeddedBytes.Span);
        var actualMembers = remoteView.Select(pair => pair.Key).ToArray();

        Assert.Equal(actualMembers, documentedReturns);
    }

    [Fact]
    public void S08_4_And_S08_5_ControllerPanelSyncsMuteFromAnswerAndGuardsRepeatedSubmissions()
    {
        var panel = Source("ExternalControlWindow.Panel.cs");
        var volumeControl = Body(panel, @"private UIElement BuildVolumeControl\(");
        var sendAt = volumeControl.IndexOf("SendPanelCommandAsync(", StringComparison.Ordinal);
        var mutedAssignAt = volumeControl.IndexOf("_volumeMuted =", StringComparison.Ordinal);
        Assert.True(sendAt >= 0 && mutedAssignAt > sendAt, "Mute state must update only after SendPanelCommandAsync completes");
        Assert.Contains("AppCommandStatus.Done", volumeControl, StringComparison.Ordinal);

        var slider = Body(panel, @"private Slider CreatePercentSlider\(");
        Assert.Contains("LostMouseCapture", slider, StringComparison.Ordinal);
        Assert.Contains("level != lastCommitted", slider, StringComparison.Ordinal);

        var form = Body(panel, @"private void ToggleInlineForm\(");
        Assert.Contains("sendButton.IsEnabled = false", form, StringComparison.Ordinal);
        Assert.Contains("submitting", form, StringComparison.Ordinal);

        var asyncButton = Body(panel, @"private static Button BuildAsyncActionButton\(");
        Assert.Contains("inFlight", asyncButton, StringComparison.Ordinal);
        Assert.Contains("button.IsEnabled = false", asyncButton, StringComparison.Ordinal);
        Assert.Contains("HandlerBoundary.Run(", asyncButton, StringComparison.Ordinal);
    }

    [Fact]
    public void S08_9_ExternalControlEscapeRespectsOpenComboBoxAndEditableFields()
    {
        var window = Source("ExternalControlWindow.xaml.cs");
        var keyDown = Body(window, @"private void Window_PreviewKeyDown\(");
        var comboAt = keyDown.IndexOf("IsInsideOpenComboBox(", StringComparison.Ordinal);
        var textAt = keyDown.IndexOf("FindAncestor<TextBoxBase>", StringComparison.Ordinal);
        var closeAt = keyDown.IndexOf("Close()", StringComparison.Ordinal);
        Assert.True(comboAt >= 0 && textAt > comboAt && closeAt > textAt,
            "Escape must check open ComboBox and editable TextBoxBase before closing the window");
        Assert.Contains("Keyboard.ClearFocus()", keyDown, StringComparison.Ordinal);
    }

    [Fact]
    public void S13_2_And_S13_5_ExternalControlAndOptInHandleCompactModeAndUseBoundary()
    {
        var externalControl = Source("MainWindow.ExternalControl.cs");
        var openBody = Body(externalControl, @"private async Task OpenExternalControlAsync\(");
        Assert.DoesNotContain("!IsVisible", openBody, StringComparison.Ordinal);

        var offerBody = Body(externalControl, @"internal async Task OfferNewDeviceRemoteOptInAsync\(");
        Assert.Contains("WhenCatalogShownAsync(", offerBody, StringComparison.Ordinal);
        Assert.Contains("ReleaseNewDeviceOffer(", offerBody, StringComparison.Ordinal);

        var drainBody = Body(externalControl, @"private void DrainPendingNewDeviceOffers\(");
        Assert.Contains("HandlerBoundary.Run(", drainBody, StringComparison.Ordinal);
        Assert.DoesNotContain("_ = OfferNewDeviceRemoteOptInAsync", drainBody, StringComparison.Ordinal);

        var resume = Source("MainWindow.ResumePlayback.cs");
        var closingBody = Body(resume, @"private void MainWindow_Closing\(");
        Assert.Contains("_externalControlWindow?.Close()", closingBody, StringComparison.Ordinal);
    }

    [Fact]
    public void L5_BroadcastProducerTracksAndDrainsBackgroundStartupWork()
    {
        var producer = Source("BroadcastProducerService.cs");
        var onOnline = Body(producer, @"private void OnSessionOnline\(");
        Assert.Contains("ScheduleEstablish(", onOnline, StringComparison.Ordinal);
        Assert.Contains("TrackBackground(", onOnline, StringComparison.Ordinal);

        var onKeepalive = Body(producer, @"private void OnSessionKeepalive\(");
        Assert.Contains("ScheduleEstablish(", onKeepalive, StringComparison.Ordinal);

        var stopAll = Body(producer, @"internal async Task StopAllAsync\(");
        Assert.Contains("CancelLifetime()", stopAll, StringComparison.Ordinal);
        Assert.Contains("DrainBackgroundWorkAsync()", stopAll, StringComparison.Ordinal);

        // The file declares a second Dispose (BroadcastRunningSource's, above the producer), so the search
        // starts inside the producer's own class.
        var dispose = Body(producer, @"(?<=class BroadcastProducerService\b[\s\S]*)public void Dispose\(");
        Assert.Contains("CancelLifetime(markDisposed: true)", dispose, StringComparison.Ordinal);
    }
}
