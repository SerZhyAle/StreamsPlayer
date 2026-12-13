using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// DIAGNOSTIC-REPORT 0.16 invariant 1: pre-send review of the already-redacted diagnostic archive
/// before any mail client or fallback handoff launches.
/// </summary>
public partial class LogArchiveReviewWindow : Window
{
    private readonly DiagnosticArchivePackage _package;

    public LogArchiveReviewWindow(DiagnosticArchivePackage package)
    {
        InitializeComponent();
        _package = package;

        ArchiveInfoText.Text = LocalizationService.Format(
            "LogReviewArchiveInfo",
            package.FileName,
            DiagnosticArchiveInspector.FormatByteSize(package.ByteSize));

        var rows = package.Entries.Select(entry => new EntryRow(entry, FormatEntry(entry))).ToList();
        EntriesList.ItemsSource = rows;
        if (rows.Count > 0)
        {
            EntriesList.SelectedIndex = 0;
        }
    }

    public new bool? ShowDialog()
    {
        var result = KitDialogHelper.ShowModalCanvas(
            Owner,
            "log-archive-review",
            LocalizationService.Get("LogReviewTitle"),
            defaultWidth: 680,
            defaultHeight: 560,
            minWidth: 540,
            minHeight: 420,
            createBody: BuildKitBody);
        return result is true;
    }

    private FrameworkElement BuildKitBody(IPageSession session)
    {
        var gap = KitDialogHelper.MetricGap();
        var groupGap = KitDialogHelper.MetricGroupGap();
        var grid = new Grid { Margin = KitDialogHelper.DialogPadding() };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var infoBlock = new TextBlock
        {
            Text = LocalizationService.Format(
                "LogReviewArchiveInfo",
                _package.FileName,
                DiagnosticArchiveInspector.FormatByteSize(_package.ByteSize)),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        infoBlock.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        Grid.SetRow(infoBlock, 0);
        grid.Children.Add(infoBlock);

        var entriesLabel = new TextBlock
        {
            Text = LocalizationService.Get("LogReviewEntriesLabel"),
            Margin = new Thickness(0, gap, 0, gap / 2.0)
        };
        entriesLabel.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        Grid.SetRow(entriesLabel, 1);
        grid.Children.Add(entriesLabel);

        var rows = _package.Entries.Select(entry => new EntryRow(entry, FormatEntry(entry))).ToList();
        var listBox = new ListBox
        {
            MaxHeight = 140,
            ItemsSource = rows
        };
        listBox.SetResourceReference(FrameworkElement.StyleProperty, "Dialog.QuestionDetailsList");
        AutomationProperties.SetName(listBox, LocalizationService.Get("LogReviewEntriesLabel"));
        Grid.SetRow(listBox, 2);
        grid.Children.Add(listBox);

        var previewLabel = new TextBlock
        {
            Text = LocalizationService.Get("LogReviewPreviewLabel"),
            Margin = new Thickness(0, gap, 0, gap / 2.0)
        };
        previewLabel.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        Grid.SetRow(previewLabel, 3);
        grid.Children.Add(previewLabel);

        var logView = new KitLogView(LocalizationService.Get("LogReviewPreviewLabel"))
        {
            CopyAllCaption = LocalizationService.Get("AboutCopyAll")
        };
        Grid.SetRow(logView, 4);
        grid.Children.Add(logView);

        void UpdatePreview()
        {
            logView.Clear();
            if (listBox.SelectedItem is not EntryRow row)
            {
                return;
            }

            string text;
            if (row.Entry.Status == DiagnosticArchiveEntryStatus.Unreadable)
            {
                text = LocalizationService.Get("LogReviewPreviewUnreadable");
            }
            else
            {
                try
                {
                    var preview = DiagnosticArchiveInspector.ReadEntryPreview(_package.ArchivePath, row.Entry.Name);
                    text = preview.Truncated
                        ? preview.Text + Environment.NewLine + Environment.NewLine +
                          LocalizationService.Format("LogReviewPreviewTruncated", preview.ShownCharacters)
                        : preview.Text;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    text = LocalizationService.Get("LogReviewPreviewUnreadable");
                }
            }

            logView.AppendLines(text.Split(["\r\n", "\n"], StringSplitOptions.None));
        }

        listBox.SelectionChanged += (_, _) => UpdatePreview();
        if (rows.Count > 0)
        {
            listBox.SelectedIndex = 0;
        }

        var privacyNotice = new TextBlock
        {
            Text = LocalizationService.Get("LogReviewPrivacyNotice"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, gap, 0, 0)
        };
        privacyNotice.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        Grid.SetRow(privacyNotice, 5);
        grid.Children.Add(privacyNotice);

        var guideLink = KitDialogHelper.CreateLinkButton(
            LocalizationService.Get("Documentation"),
            LocalizationService.Get("DocumentationTip"),
            () => GuideHelp.Open(Owner, GuideSection.Logs));

        var answerRow = new KitAnswerRow(
            [
                new KitCommand("inspect", LocalizationService.Get("LogReviewInspect"), _ =>
                {
                    if (!LogReportMailer.OpenFile(_package.ArchivePath))
                    {
                        session.Notify(
                            LocalizationService.Format("LogReviewInspectFailed", _package.ArchivePath),
                            Tone.Danger);
                    }

                    return Task.CompletedTask;
                })
                {
                    Glyph = "nav.open-external"
                },
                new KitCommand("cancel", LocalizationService.Get("Cancel"), _ =>
                {
                    session.CloseWindow(false);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.cancel"
                },
                new KitCommand("send", LocalizationService.Get("LogReviewConfirmSend"), _ =>
                {
                    session.CloseWindow(true);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.confirm",
                    Rank = CommandRank.Primary
                }
            ],
            () => new CommandContext([], [], session),
            guideLink)
        {
            Margin = new Thickness(0, groupGap, 0, 0)
        };
        Grid.SetRow(answerRow, 6);
        grid.Children.Add(answerRow);

        return grid;
    }

    private void EntriesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntriesList.SelectedItem is not EntryRow row)
        {
            PreviewBox.Text = string.Empty;
            return;
        }

        if (row.Entry.Status == DiagnosticArchiveEntryStatus.Unreadable)
        {
            PreviewBox.Text = LocalizationService.Get("LogReviewPreviewUnreadable");
            return;
        }

        try
        {
            var preview = DiagnosticArchiveInspector.ReadEntryPreview(_package.ArchivePath, row.Entry.Name);
            PreviewBox.Text = preview.Truncated
                ? preview.Text + Environment.NewLine + Environment.NewLine +
                  LocalizationService.Format("LogReviewPreviewTruncated", preview.ShownCharacters)
                : preview.Text;
            PreviewBox.ScrollToHome();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            PreviewBox.Text = LocalizationService.Get("LogReviewPreviewUnreadable");
        }
    }

    private void OpenArchive_Click(object sender, RoutedEventArgs e)
    {
        if (!LogReportMailer.OpenFile(_package.ArchivePath))
        {
            MessageBox.Show(
                this,
                LocalizationService.Format("LogReviewInspectFailed", _package.ArchivePath),
                Title,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Send_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private static string FormatEntry(DiagnosticArchiveEntryInfo entry)
    {
        var statusLabel = entry.Status switch
        {
            DiagnosticArchiveEntryStatus.Truncated => LocalizationService.Get("LogReviewEntryStatusTruncated"),
            DiagnosticArchiveEntryStatus.Omitted => LocalizationService.Get("LogReviewEntryStatusOmitted"),
            DiagnosticArchiveEntryStatus.Unreadable => LocalizationService.Get("LogReviewEntryStatusUnreadable"),
            _ => LocalizationService.Get("LogReviewEntryStatusIncluded")
        };

        var sizeText = DiagnosticArchiveInspector.FormatByteSize(entry.UncompressedBytes);
        return $"{entry.Name} - {sizeText} - {statusLabel}";
    }

    /// <remarks>
    /// The kit's <c>Dialog.QuestionDetailsList</c> style brings an item template that draws the item's own text and
    /// wins over <c>DisplayMemberPath</c>, so the text of a row is its <see cref="ToString"/>.
    /// </remarks>
    private sealed record EntryRow(DiagnosticArchiveEntryInfo Entry, string DisplayText)
    {
        public override string ToString() => DisplayText;
    }

    private void Guide_Click(object sender, RoutedEventArgs e) => GuideHelp.Open(this, GuideSection.Logs);
}
