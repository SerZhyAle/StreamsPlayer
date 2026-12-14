using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

// SP-0016: prompts for a remote HTTP(S) playlist URL to import. Validation only checks the address is a
// fetchable http/https URL here; parsing and de-duplication happen in Core after the body is downloaded.
public partial class ImportUrlWindow : Window
{
    private string _playlistUrl = string.Empty;

    public ImportUrlWindow()
    {
    }

    public string PlaylistUrl => _playlistUrl;

    public new bool? ShowDialog()
    {
        try
        {
            var group = new SettingGroup("import-url-group", string.Empty)
            {
                Collapsible = false,
                Rows =
                [
                    new TextSetting("url", LocalizationService.Get("ImportFromUrlPrompt"))
                    {
                        LtrValue = true,
                        Read = () => _playlistUrl
                    }
                ]
            };

            var spec = new EditorDialog(
                "import-url",
                LocalizationService.Get("ImportFromUrlTitle"),
                [group],
                (draft, _) =>
                {
                    _playlistUrl = (draft.Get<string>("url") ?? string.Empty).Trim();
                    return Task.FromResult(DraftResult.Applied);
                })
            {
                HelpSurface = "import-url",
                Width = DialogWidth.Narrow,
                SaveCaption = LocalizationService.Get("ImportListPlain"),
                InitialFocus = "url",
                Validate = draft =>
                {
                    var candidate = (draft.Get<string>("url") ?? string.Empty).Trim();
                    return LaunchableAddress.TryParseHttp(candidate, out _)
                        ? DraftResult.Applied
                        : DraftResult.Refused(LocalizationService.Get("ImportUrlInvalid"), "url");
                }
            };

            return KitDialogHelper.ShowDialog(Owner, spec).IsAffirmative;
        }
        finally
        {
            Close();
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (!LaunchableAddress.TryParseHttp(PlaylistUrl, out _))
        {
            MessageBox.Show(this, LocalizationService.Get("ImportUrlInvalid"),
                LocalizationService.Get("InvalidUrlTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DialogResult = true;
    }
}
