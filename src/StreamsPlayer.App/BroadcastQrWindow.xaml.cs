using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// The link of a running broadcast as a QR code for a phone to scan. The code holds the description the way the link does
/// and never the password; the window shows no text of either, so nothing here can be read off a screen share.
/// </summary>
public partial class BroadcastQrWindow : Window
{
    private const int ModuleScale = 8;
    private readonly string _descriptorJson;

    public BroadcastQrWindow(string descriptorJson)
    {
        _descriptorJson = descriptorJson;
        InitializeComponent();
        var modules = BroadcastQrCode.Modules(FastMediaSorterBroadcastShare.BarcodeText(descriptorJson));
        if (modules is null)
        {
            QrImage.Visibility = Visibility.Collapsed;
            TooLongText.Visibility = Visibility.Visible;
            return;
        }

        QrImage.Source = BroadcastQrCode.Picture(modules, ModuleScale);
    }

    public new bool? ShowDialog()
    {
        KitDialogHelper.ShowModalCanvas(
            Owner,
            "broadcast-qr",
            LocalizationService.Get("BroadcastQrTitle"),
            defaultWidth: 420,
            defaultHeight: 490,
            minWidth: 380,
            minHeight: 420,
            createBody: BuildKitBody);
        return false;
    }

    private FrameworkElement BuildKitBody(IPageSession session)
    {
        var groupGap = KitDialogHelper.MetricGroupGap();
        var grid = new Grid { Margin = KitDialogHelper.DialogPadding() };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var hint = new TextBlock
        {
            Text = LocalizationService.Get("BroadcastQrHint"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, groupGap)
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        Grid.SetRow(hint, 0);
        grid.Children.Add(hint);

        var modules = BroadcastQrCode.Modules(FastMediaSorterBroadcastShare.BarcodeText(_descriptorJson));
        if (modules is not null)
        {
            var image = new Image
            {
                Width = 320,
                Height = 320,
                Stretch = Stretch.Uniform,
                FlowDirection = FlowDirection.LeftToRight,
                Source = BroadcastQrCode.Picture(modules, ModuleScale)
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            AutomationProperties.SetName(image, LocalizationService.Get("BroadcastQrImageName"));

            // Out of theme (APP-STYLE 5, a picture's own plate): a QR code is dark modules on a light field whatever the theme.
            var plate = new Border
            {
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = image
            };
            Grid.SetRow(plate, 1);
            grid.Children.Add(plate);
        }
        else
        {
            var tooLong = new TextBlock
            {
                Text = LocalizationService.Get("BroadcastQrTooLong"),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            tooLong.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
            Grid.SetRow(tooLong, 1);
            grid.Children.Add(tooLong);
        }

        var answerRow = new KitAnswerRow(
            [
                new KitCommand("close", LocalizationService.Get("Close"), _ =>
                {
                    session.CloseWindow(false);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "nav.close",
                    Rank = CommandRank.Primary
                }
            ],
            () => new CommandContext([], [], session))
        {
            Margin = new Thickness(0, groupGap, 0, 0)
        };
        Grid.SetRow(answerRow, 2);
        grid.Children.Add(answerRow);

        return grid;
    }
}
