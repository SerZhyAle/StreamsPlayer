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
    public bool CreateGroupCollections { get; private set; }

    public ImportPreviewWindow(string sourceLabel, M3uImportPreview preview)
    {
        _sourceLabel = sourceLabel;
        _preview = preview;
    }

    public new bool? ShowDialog()
    {
        try
        {
            var lines = new List<ReportLine>
            {
                new(LocalizationService.Get("ImportCountNew"), _preview.NewCount.ToString()),
                new(LocalizationService.Get("ImportCountDuplicate"), _preview.DuplicateCount.ToString()),
                new(LocalizationService.Get("ImportCountInvalid"), _preview.InvalidCount.ToString()),
                new(LocalizationService.Get("ImportCountSkipped"), _preview.SkippedCount.ToString())
            };

            var groupCount = _preview.NewEntries.Count(entry => entry.Category is not null);
            var guideCount = _preview.NewEntries.Count(entry => entry.TvgId is not null);
            var headerCount = _preview.NewEntries.Count(entry => entry.HttpHeaders is not null);
            if (groupCount + guideCount + headerCount + _preview.IgnoredHeaderCount > 0)
            {
                lines.Add(new ReportLine(LocalizationService.Get("PlaylistGroupCount"), groupCount.ToString()));
                lines.Add(new ReportLine(LocalizationService.Get("PlaylistGuideCount"), guideCount.ToString()));
                lines.Add(new ReportLine(LocalizationService.Get("PlaylistHeaderCount"), headerCount.ToString()));
            }

            if (_preview.IgnoredHeaderCount > 0)
            {
                lines.Add(new ReportLine(LocalizationService.Get("PlaylistIgnoredHeaders"), _preview.IgnoredHeaderCount.ToString())
                {
                    Tone = Tone.Warning
                });
            }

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
                HelpSurface = "settings",
                HelpAnchor = "e-import-file",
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

            if (groupCount == 0)
            {
                return KitDialogHelper.ShowDialog(Owner, spec).IsAffirmative;
            }

            var question = new QuestionDialog("import-preview", spec.Title, _sourceLabel)
            {
                HelpSurface = spec.HelpSurface,
                HelpAnchor = spec.HelpAnchor,
                Width = DialogWidth.Medium,
                Severity = _preview.IgnoredHeaderCount > 0 || _preview.Truncated ? Tone.Warning : Tone.Info,
                Detail = string.Join(Environment.NewLine, lines.Select(line => string.IsNullOrEmpty(line.Label)
                    ? line.Value : $"{line.Label}: {line.Value}")),
                Option = new DialogOption(LocalizationService.Get("PlaylistCreateCollections")),
                Answers = spec.Answers
            };
            var outcome = KitDialogHelper.ShowDialog(Owner, question);
            CreateGroupCollections = outcome.IsAffirmative && outcome.OptionChecked;
            return outcome.IsAffirmative;
        }
        finally
        {
            Close();
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
