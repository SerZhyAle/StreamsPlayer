using System.IO;
using System.Windows;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0049: a truthful post-write confirmation. The path remains selectable even if the user closes
/// every other window, and opening its folder is an explicit choice rather than a side effect.
/// </summary>
public partial class LogArchiveReadyWindow : Window
{
    private readonly string _archivePath;
    private readonly bool _mailClientOpened;

    public LogArchiveReadyWindow(string archivePath, bool mailClientOpened = true)
    {
        InitializeComponent();
        _archivePath = archivePath;
        _mailClientOpened = mailClientOpened;
        ArchivePathBox.Text = archivePath;
        HintText.Text = mailClientOpened
            ? LocalizationService.Get("SendLogsFallbackHint")
            : LocalizationService.Get("SendLogsNoMailClientFallback");
        Loaded += (_, _) =>
        {
            ArchivePathBox.Focus();
            ArchivePathBox.SelectAll();
        };
    }

    public new bool? ShowDialog()
    {
        var hintText = _mailClientOpened
            ? LocalizationService.Get("SendLogsFallbackHint")
            : LocalizationService.Get("SendLogsNoMailClientFallback");
        var spec = new ReportDialog("log-archive-ready", LocalizationService.Get("SendLogs"), LocalizationService.Get("LogArchiveReady"))
        {
            Width = DialogWidth.Medium,
            Sections =
            [
                new ReportSection(
                    LocalizationService.Get("SendLogs"),
                    [
                        new ReportLine(string.Empty, _archivePath),
                        new ReportLine(string.Empty, hintText)
                    ])
            ],
            Commands =
            [
                new KitCommand("guide", LocalizationService.Get("Documentation"), _ =>
                {
                    GuideHelp.Open(Owner, GuideSection.Logs);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "nav.open-external"
                },
                new KitCommand("open-folder", LocalizationService.Get("LogArchiveOpenFolder"), ctx =>
                {
                    OpenFolderForSession(ctx.Session);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "nav.open-external"
                }
            ],
            Answers =
            [
                new DialogAnswer("close", LocalizationService.Get("Close"), AnswerRole.Cancel) { IsDefault = true }
            ]
        };

        KitDialogHelper.ShowDialog(Owner, spec);
        return false;
    }

    private void OpenFolderForSession(IPageSession? session)
    {
        var folder = Path.GetDirectoryName(_archivePath);
        if (string.IsNullOrWhiteSpace(folder) || !LogReportMailer.OpenFolder(folder))
        {
            session?.Notify(LocalizationService.Format("LogArchiveOpenFolderFailed", folder ?? _archivePath), Tone.Danger);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(_archivePath);
        if (string.IsNullOrWhiteSpace(folder) || !LogReportMailer.OpenFolder(folder))
        {
            MessageBox.Show(this, LocalizationService.Format("LogArchiveOpenFolderFailed", folder ?? _archivePath), Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Guide_Click(object sender, RoutedEventArgs e) => GuideHelp.Open(this, GuideSection.Logs);
}
