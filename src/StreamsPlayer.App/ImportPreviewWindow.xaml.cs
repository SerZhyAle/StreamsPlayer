using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

// SP-0016: shows the atomic-import preview (new / duplicate / invalid / skipped counts) before any change is
// applied. Apply is enabled only when there is at least one new channel; the caller performs the single save.
public partial class ImportPreviewWindow : Window
{
    private readonly string _sourceLabel;
    private readonly M3uImportPreview _preview;

    public ImportPreviewWindow(string sourceLabel, M3uImportPreview preview)
    {
        _sourceLabel = sourceLabel;
        _preview = preview;
        InitializeComponent();
        SourceText.Text = sourceLabel;
        NewCountText.Text = preview.NewCount.ToString();
        DuplicateCountText.Text = preview.DuplicateCount.ToString();
        InvalidCountText.Text = preview.InvalidCount.ToString();
        SkippedCountText.Text = preview.SkippedCount.ToString();
        ApplyButton.IsEnabled = preview.NewCount > 0;
        if (preview.Truncated)
        {
            TruncatedText.Text = LocalizationService.Format("ImportPreviewTruncated", M3uPlaylistParser.MaximumNewEntries);
            TruncatedText.Visibility = Visibility.Visible;
        }
        ExplanationText.Text = preview.NewCount > 0
            ? LocalizationService.Format("ImportPreviewSummary", preview.NewCount)
            : LocalizationService.Get("ImportPreviewNothingNew");
    }

    public new bool? ShowDialog()
    {
        var lines = new List<ReportLine>
        {
            new(LocalizationService.Get("ImportCountNew"), _preview.NewCount.ToString()),
            new(LocalizationService.Get("ImportCountDuplicate"), _preview.DuplicateCount.ToString()),
            new(LocalizationService.Get("ImportCountInvalid"), _preview.InvalidCount.ToString()),
            new(LocalizationService.Get("ImportCountSkipped"), _preview.SkippedCount.ToString())
        };

        if (_preview.Truncated)
        {
            lines.Add(new ReportLine(string.Empty, LocalizationService.Format("ImportPreviewTruncated", M3uPlaylistParser.MaximumNewEntries))
            {
                Tone = Tone.Warning
            });
        }

        var explanation = _preview.NewCount > 0
            ? LocalizationService.Format("ImportPreviewSummary", _preview.NewCount)
            : LocalizationService.Get("ImportPreviewNothingNew");
        lines.Add(new ReportLine(string.Empty, explanation));

        var spec = new ReportDialog("import-preview", LocalizationService.Get("ImportPreviewTitle"), _sourceLabel)
        {
            HelpSurface = "import-preview",
            Width = DialogWidth.Narrow,
            Sections =
            [
                new ReportSection(LocalizationService.Get("ImportPreviewTitle"), [.. lines])
            ],
            Answers =
            [
                new DialogAnswer("cancel", LocalizationService.Get("Cancel"), AnswerRole.Cancel)
                {
                    IsDefault = _preview.NewCount <= 0
                },
                new DialogAnswer("apply", LocalizationService.Get("ImportApply"), AnswerRole.Affirmative)
                {
                    IsDefault = _preview.NewCount > 0,
                    Enabled = _preview.NewCount > 0
                }
            ]
        };

        return KitDialogHelper.ShowDialog(Owner, spec).IsAffirmative;
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
