using System.Windows;
using System.Windows.Input;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

public partial class ExchangeFailureWindow : Window
{
    private readonly ExchangeFailureRow _row;

    internal ExchangeFailureWindow(ExchangeFailureRow row)
    {
        _row = row;
        HandlerBoundary.Record($"EXCHANGE FAILURE code={row.Code}");
    }

    public new bool? ShowDialog()
    {
        try
        {
            var detail = _row.Step is { } step
                ? LocalizationService.Get(ExchangeDiagnosisSteps.MessageKey(step))
                : null;
            var codeLine = LocalizationService.Format("ExchangeDiagnosisCodeLine", _row.Code);
            var spec = new QuestionDialog(
                "exchange-failure",
                LocalizationService.Get("ExchangeTitle"),
                LocalizationService.Get(_row.MessageKey))
            {
                Detail = detail,
                Details = () => [codeLine],
                Width = DialogWidth.Medium,
                Answers =
                [
                    new DialogAnswer("close", LocalizationService.Get("Close"), AnswerRole.Cancel) { IsDefault = true }
                ]
            };

            KitDialogHelper.ShowDialog(Owner, spec);
            return false;
        }
        finally
        {
            Close();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }
}
