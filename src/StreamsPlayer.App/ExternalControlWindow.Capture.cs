using System.Windows;
using System.Windows.Controls;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

public partial class ExternalControlWindow
{
    internal static ExternalControlWindow ForHelpCapture()
    {
        const string deviceId = "demo-tablet";
        const string deviceName = "Demo Tablet";
        StreamsPlayerKitBootstrap.Ensure();
        var window = new ExternalControlWindow();
        window.ApplyKitControls();
        window.SetActiveView(1);
        window.RemoteListeningOption.IsChecked = true;
        window.StateText.SetResourceReference(TextBlock.TextProperty, "RemoteStateReady");
        window.ExchangeAction.Visibility = Visibility.Collapsed;
        window.ConsentSection.Visibility = Visibility.Visible;
        var command = RemoteCommands.Single(command => command.Name == AppPlaybackCommands.PauseVerb);
        window.PopulateConsent(new RemoteConsentQuestion(deviceName, command, [], DateTimeOffset.MaxValue));
        window.ConsentCountdown.Text = LocalizationService.Format("RemotePromptCountdown", (int)RemoteCommandTarget.ConsentWindow.TotalSeconds);
        window.ControllersState.Visibility = Visibility.Collapsed;
        window.PopulateT3ForCapture(
            [new ExchangeDeviceRecord(deviceId, deviceName, IsOnline: true) { Product = "streamsplayer-android" }],
            new RemoteControlSettings(true, [RemoteControllerGrant.Ticked(deviceId, deviceName)]));
        window.RefreshCommands();
        return window;
    }
}
