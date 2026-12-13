using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0349: modal topic preference picker shown once on launch (and reopenable from Settings -> Library).
/// Returns the selected canonical <see cref="CatalogTopics"/> identifiers without touching disk; persistence
/// and catalog re-sorting belong to the caller.
/// </summary>
public partial class StreamPreferencesWindow : Window
{
    private readonly List<CheckBox> _checkBoxes = [];
    private readonly IReadOnlyList<string> _initialTopics;
    private readonly bool _hideAdultContent;
    private readonly bool _isLaunchPrompt;

    public bool Saved { get; private set; }

    public IReadOnlyList<string> SelectedTopics { get; private set; } = [];

    public StreamPreferencesWindow(
        IReadOnlyList<string> initialTopics,
        bool hideAdultContent,
        bool isLaunchPrompt)
    {
        _initialTopics = initialTopics;
        _hideAdultContent = hideAdultContent;
        _isLaunchPrompt = isLaunchPrompt;

        InitializeComponent();

        if (!isLaunchPrompt)
        {
            var cancelLabel = LocalizationService.Get("Cancel");
            SkipButton.Content = cancelLabel;
            AutomationProperties.SetName(SkipButton, cancelLabel);
        }

        var selected = new HashSet<string>(
            StreamPreferences.NormalizeTopics(initialTopics),
            StringComparer.OrdinalIgnoreCase);

        PopulateGroup(MusicTopicsPanel, CatalogTopics.MusicTopics, selected, hideAdultContent);
        PopulateGroup(OtherTopicsPanel, CatalogTopics.OtherPreferenceTopics, selected, hideAdultContent);

        Loaded += (_, _) => SaveButton.Focus();
    }

    public new bool? ShowDialog()
    {
        Saved = false;
        var result = KitDialogHelper.ShowModalCanvas(
            Owner,
            "stream-preferences",
            LocalizationService.Get("StreamPreferencesTitle"),
            defaultWidth: 560,
            defaultHeight: 540,
            minWidth: 480,
            minHeight: 400,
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
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleBlock = new TextBlock
        {
            Text = LocalizationService.Get("StreamPreferencesTitle"),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        titleBlock.SetResourceReference(TextBlock.FontSizeProperty, "Metric.TitleText");
        titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        Grid.SetRow(titleBlock, 0);
        grid.Children.Add(titleBlock);

        var introBlock = new TextBlock
        {
            Text = LocalizationService.Get("StreamPreferencesIntro"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, gap, 0, 0)
        };
        introBlock.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        Grid.SetRow(introBlock, 1);
        grid.Children.Add(introBlock);

        var hintBlock = new TextBlock
        {
            Text = LocalizationService.Get("StreamPreferencesHint"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, gap / 2.0, 0, groupGap)
        };
        hintBlock.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        Grid.SetRow(hintBlock, 2);
        grid.Children.Add(hintBlock);

        var selected = new HashSet<string>(
            StreamPreferences.NormalizeTopics(_initialTopics),
            StringComparer.OrdinalIgnoreCase);
        var boxes = new List<CheckBox>();

        void AddTopics(Panel target, IReadOnlyList<string> topics)
        {
            foreach (var topic in topics)
            {
                if (_hideAdultContent && CatalogTopics.IsAdult(topic))
                {
                    continue;
                }

                var label = TopicLabels.Text(topic);
                var box = new CheckBox
                {
                    Content = label,
                    Tag = topic,
                    IsChecked = selected.Contains(topic),
                    MinWidth = 148,
                    Margin = new Thickness(0, 4, 12, 4)
                };
                box.SetResourceReference(FrameworkElement.StyleProperty, "Kit.CheckBox");
                AutomationProperties.SetName(box, label);
                target.Children.Add(box);
                boxes.Add(box);
            }
        }

        var groupsStack = new StackPanel();

        var musicHeader = new TextBlock
        {
            Text = LocalizationService.Get("StreamPreferencesMusicGroup"),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, gap / 2.0)
        };
        musicHeader.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        var musicPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, groupGap) };
        AddTopics(musicPanel, CatalogTopics.MusicTopics);
        groupsStack.Children.Add(musicHeader);
        groupsStack.Children.Add(musicPanel);

        var otherHeader = new TextBlock
        {
            Text = LocalizationService.Get("StreamPreferencesOtherGroup"),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, gap / 2.0)
        };
        otherHeader.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        var otherPanel = new WrapPanel();
        AddTopics(otherPanel, CatalogTopics.OtherPreferenceTopics);
        groupsStack.Children.Add(otherHeader);
        groupsStack.Children.Add(otherPanel);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 6, 0),
            Content = groupsStack
        };
        Grid.SetRow(scroll, 3);
        grid.Children.Add(scroll);

        var skipCaption = LocalizationService.Get(_isLaunchPrompt ? "StreamPreferencesSkip" : "Cancel");
        var answerRow = new KitAnswerRow(
            [
                new KitCommand("clear", LocalizationService.Get("StreamPreferencesClear"), _ =>
                {
                    foreach (var box in boxes)
                    {
                        box.IsChecked = false;
                    }

                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.clear-all"
                },
                new KitCommand("skip", skipCaption, _ =>
                {
                    session.CloseWindow(false);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.cancel"
                },
                new KitCommand("save", LocalizationService.Get("StreamPreferencesSave"), _ =>
                {
                    SelectedTopics = boxes
                        .Where(box => box.IsChecked == true && box.Tag is string)
                        .Select(box => (string)box.Tag)
                        .ToArray();
                    Saved = true;
                    session.CloseWindow(true);
                    return Task.CompletedTask;
                })
                {
                    Glyph = "action.confirm",
                    Rank = CommandRank.Primary
                }
            ],
            () => new CommandContext([], [], session))
        {
            Margin = new Thickness(0, groupGap, 0, 0)
        };
        Grid.SetRow(answerRow, 4);
        grid.Children.Add(answerRow);

        return grid;
    }

    private void PopulateGroup(
        Panel host,
        IReadOnlyList<string> topics,
        HashSet<string> selected,
        bool hideAdultContent)
    {
        foreach (var topic in topics)
        {
            if (hideAdultContent && CatalogTopics.IsAdult(topic))
            {
                continue;
            }

            var label = TopicLabels.Text(topic);
            var box = new CheckBox
            {
                Content = label,
                Tag = topic,
                IsChecked = selected.Contains(topic),
                MinWidth = 148,
                Margin = new Thickness(0, 4, 12, 4)
            };
            AutomationProperties.SetName(box, label);
            host.Children.Add(box);
            _checkBoxes.Add(box);
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        foreach (var box in _checkBoxes)
        {
            box.IsChecked = false;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SelectedTopics = _checkBoxes
            .Where(box => box.IsChecked == true && box.Tag is string)
            .Select(box => (string)box.Tag)
            .ToArray();
        Saved = true;
        DialogResult = true;
    }
}
