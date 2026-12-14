using System.Windows;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0215 requirement 7: the one prompt a protected broadcast opens - the password its broadcaster
/// told the person, typed once per descriptor (LIVE-BROADCAST item M). The user name is never asked
/// for: the descriptor's <c>auth</c> carries it. The typed value exists only in this window's answer
/// and then under the platform secret store; no log line and no diagnostic entry ever sees it.
/// </summary>
public partial class BroadcastPasswordWindow : Window
{
    private readonly string _broadcastTitle;

    private void ExchangeHelp_Click(object sender, RoutedEventArgs e)
        => ExchangeHelp.Open(this, ExchangePortalPage.Broadcasts);

    /// <summary>The password the person typed, or null when the prompt was dismissed without one.</summary>
    public string? Password { get; private set; }

    public BroadcastPasswordWindow(string broadcastTitle)
    {
        _broadcastTitle = broadcastTitle;
    }

    public new bool? ShowDialog()
    {
        Password = null;
        try
        {
            var prompt = LocalizationService.Format("BroadcastPasswordPrompt", StreamTitleFormatter.Display(_broadcastTitle));
            var spec = new SecretDialog(
                "broadcast-password",
                LocalizationService.Get("BroadcastPasswordTitle"),
                prompt,
                (secret, _) =>
                {
                    Password = secret;
                    return Task.FromResult<string?>(null);
                })
            {
                Width = DialogWidth.Narrow,
                FieldCaption = LocalizationService.Get("ExchangePassword"),
                MinLength = 1,
                Answers =
                [
                    new DialogAnswer("exchange-help", LocalizationService.Get("MediaExchange"), AnswerRole.Other)
                    {
                        Glyph = "nav.open-external",
                        OnPress = () => ExchangeHelp.Open(Owner, ExchangePortalPage.Broadcasts)
                    },
                    new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel),
                    new DialogAnswer("play", LocalizationService.Get("Play"), AnswerRole.Affirmative)
                    {
                        IsDefault = true
                    }
                ]
            };

            var outcome = KitDialogHelper.ShowDialog(Owner, spec);
            if (!outcome.IsAffirmative)
            {
                Password = null;
                return false;
            }

            return !string.IsNullOrEmpty(Password);
        }
        finally
        {
            Close();
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var password = PasswordBox.Password;
        if (password.Length == 0)
        {
            return;
        }

        Password = password;
        DialogResult = true;
    }
}
