using System.ComponentModel;
using System.Diagnostics;
using System.Windows;

namespace StreamsPlayer.App;

internal static class GuideHelp
{
    internal static void Open(Window owner, GuideSection section)
    {
        try
        {
            Process.Start(new ProcessStartInfo(ProductInfo.GuideUrl(LocalizationService.CurrentLanguage, section))
            {
                UseShellExecute = true
            });
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(owner, LocalizationService.Get("SettingsOpenLinkFailed"),
                LocalizationService.Get("SettingsOpenLinkFailedTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
