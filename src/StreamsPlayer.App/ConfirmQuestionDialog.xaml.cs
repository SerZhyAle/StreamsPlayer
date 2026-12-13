using System.Windows;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// Owned Yes/No confirmation dialog whose Escape, close box and No are one no-change path,
/// with No as the default answer (APP-BEHAVIOUR rule 1 &amp; 5, APP-SETTINGS 0.9 rule 4).
/// </summary>
public partial class ConfirmQuestionDialog : Window
{
    private ConfirmQuestionDialog(string message, string title)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
    }

    internal static bool Show(Window? owner, string message, string title)
    {
        var spec = new QuestionDialog("confirm-question", title, message)
        {
            Width = DialogWidth.Narrow,
            Answers =
            [
                new DialogAnswer("no", LocalizationService.Get("AboutValueNo"), AnswerRole.Cancel) { IsDefault = true },
                new DialogAnswer("yes", LocalizationService.Get("AboutValueYes"), AnswerRole.Affirmative)
            ]
        };

        return KitDialogHelper.ShowDialog(owner, spec).IsAffirmative;
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        NoButton.Focus();
    }

    private void Yes_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void No_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
