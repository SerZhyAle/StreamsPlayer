using System.Text.Json.Nodes;
using StreamsPlayer.App;
using StreamsPlayer.Core;

namespace StreamsPlayer.Exchange.Tests;

/// <summary>STRWIN-0417 (S06-4): every verb the target counts down offers the controller its cancel.</summary>
public sealed partial class ExchangeLoopRecoveryTests
{
    [Theory]
    [InlineData("device lock")]
    [InlineData("device screen-off")]
    [InlineData("device sleep")]
    [InlineData("device shutdown")]
    public async Task S06_4_ACountedDownPowerVerbStandsAsACountdownWhileItIsOut(string verb)
    {
        using var scope = new TestDirectory();
        // Never started: the send is refused locally at once, after the countdown was raised and before it is lowered.
        var controller = new RemoteCommandController(new ExchangeSourceService(scope.Path), () => AppLanguage.English);
        var standing = new List<bool>();
        controller.PowerCountdownChanged += id => standing.Add(controller.HasActivePowerCountdown(id));

        await controller.SendAsync(new ExchangeDeviceRecord("pc", "PC", true), AppCommandManifest.Embedded.Find(verb)!,
            "caption", new JsonObject(), 0, CancellationToken.None);

        Assert.Equal([true, false], standing);
    }
}
