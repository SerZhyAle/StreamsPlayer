using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0417: a refused <c>commands</c> read is worded by its reason (S19-1), live access redraws the panel only when it
/// changed (S19-2), and a late refusal never reloads a device that is no longer chosen (S19-3).
/// </summary>
public sealed class ExternalControlPanelFixTests
{
    [Theory]
    [InlineData("not-permitted", "not-permitted")]
    [InlineData("unsupported", "unsupported")]
    [InlineData("expired", "expired")]
    [InlineData("timeout", "timeout")]
    [InlineData("schema", "unavailable")]
    [InlineData("refused", "unavailable")]
    [InlineData(null, "unavailable")]
    public void S19_1_AFailedCommandsReadIsWordedByItsReason(string? recorded, string worded) =>
        Assert.Equal(worded, RemoteControlPanelModel.ReadRefusalReason(recorded));

    [Fact]
    public void S19_2_OnlyAChangedAccessLevelOrVerbRedrawsThePanel()
    {
        var entry = AppCommandManifest.Embedded.Commands.First(command => command.Remote is not null);
        var denied = entry with { Remote = entry.Remote! with { Access = AppCommandRemote.AccessNoAccess } };
        var allowed = entry with { Remote = entry.Remote! with { Access = AppCommandRemote.AccessAlways } };

        Assert.False(RemoteControlPanelModel.AccessChanged([denied], [denied with { }]));
        Assert.True(RemoteControlPanelModel.AccessChanged([denied], [allowed]));
        Assert.True(RemoteControlPanelModel.AccessChanged([allowed], [allowed, denied]));
    }

    [Fact]
    public void S19_3_ALateRefusalReloadsOnlyTheStillChosenDevice()
    {
        var window = Assert.Single(AppSourceFile.LoadAll("ExternalControlWindow.Controller.cs")).Masked;
        string Between(string from, string to)
        {
            var start = window.IndexOf(from, StringComparison.Ordinal);
            var end = window.IndexOf(to, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, $"'{from}' must precede '{to}'");
            return window[start..end];
        }

        // The two places an answer is read: after the send returns, and when the target's own answer says so.
        foreach (var body in new[]
                 {
                     Between("SendPanelCommandAsync(", "Task ReloadIfStillChosenAsync("),
                     Between("void ShowPanelAnswer(", "string FormatAnswerSummary(")
                 })
        {
            Assert.Contains("ReloadIfStillChosenAsync(device.DeviceId)", body, StringComparison.Ordinal);
            Assert.DoesNotContain("LoadSelectedDeviceAsync(device", body, StringComparison.Ordinal);
        }
    }
}
