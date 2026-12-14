using System.IO;
using System.Windows;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Controls;
using Sza.UiKit.Glyphs;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0231, phase P6 / STRWIN-0356: hidden diagnostic component showcase launched via <c>--ui-showcase</c>
/// against a throw-away profile (<c>STREAMSPLAYER_DATA_DIRECTORY</c>) to render every button rank/state,
/// boolean option variant, group treatment, navigation rail sample, live Sza.UiKit 0.6.0 controls, and
/// native palette/metrics bridge status in one live WPF window.
/// </summary>
public partial class UiShowcaseWindow : Window
{
    internal const string Argument = "--ui-showcase";

    /// <summary>
    /// STRWIN-0387 (S12-3): the showcase writes UI profile state on startup and bypasses the single-instance lock,
    /// so it runs only when <see cref="AppDataProfile.Variable"/> relocates it away from the user's real profile.
    /// </summary>
    internal static bool HasIsolatedProfile() =>
        AppDataProfile.IsRelocated &&
        !string.Equals(
            Path.TrimEndingDirectorySeparator(AppDataProfile.DataDirectory),
            Path.TrimEndingDirectorySeparator(AppDataProfile.DefaultDirectory),
            StringComparison.OrdinalIgnoreCase);

    public UiShowcaseWindow()
    {
        InitializeComponent();
        KitDialogHelper.ApplyKitDialogSurface(this);
        ButtonStateWidth.ReserveCaptions(
            StatefulSampleButton,
            hasTrailingMarker: false,
            LocalizationService.Get("StopAudio"),
            LocalizationService.Get("ResumeAudio"));
        PopulateKitShowcase();
    }

    internal static int RunStandalone()
    {
        var app = new App { DrawsHelpPictures = true, ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.InitializeComponent();
        try
        {
            ThemeService.Initialize();
            UiProfileService.Initialize(AppPaths.DataDirectory);
            StreamsPlayerKitBootstrap.Ensure();
            var window = new UiShowcaseWindow();
            return app.Run(window);
        }
        finally
        {
            StreamsPlayerKitBootstrap.Shutdown();
            ThemeService.Shutdown();
        }
    }

    private void PopulateKitShowcase()
    {
        var gap = KitDialogHelper.MetricGap();
        var groupGap = KitDialogHelper.MetricGroupGap();
        var host = KitApp.Host;
        var bridgedCount = (host as Sza.UiKit.Host.IKitPaletteBridge)?.PaletteKeyMap().Count ?? 0;

        var summary = new TextBlock
        {
            Text =
                $"Bridge: profile={host?.Profile}, scale={UiProfileService.Current.Scale:0.00}, " +
                $"textScale={UiProfileService.TextScale:0.00}, dark={ThemeService.IsDark}, " +
                $"highContrast={ThemeService.IsHighContrast}, bridgedRoles={bridgedCount}",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, gap)
        };
        summary.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        KitShowcaseHost.Children.Add(summary);

        var glyphs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, gap)
        };
        foreach (var (glyphId, inkKey) in new[]
        {
            ("app.settings", "Theme.TextPrimary"),
            ("media.play", "Theme.Accent"),
            ("action.refresh", "Theme.TextPrimary"),
            ("action.delete", "Theme.Danger")
        })
        {
            var glyph = new KitGlyph
            {
                GlyphId = glyphId,
                Side = 20,
                Margin = new Thickness(0, 0, gap, 0)
            };
            glyph.SetResourceReference(KitGlyph.InkProperty, inkKey);
            glyphs.Children.Add(glyph);
        }

        KitShowcaseHost.Children.Add(glyphs);

        var commandBar = new KitCommandBar(
            [
                new KitCommand("play", LocalizationService.Get("Play"), _ => Task.CompletedTask)
                {
                    Glyph = "media.play",
                    Rank = CommandRank.Primary
                },
                new KitCommand("refresh", "Refresh", _ => Task.CompletedTask)
                {
                    Glyph = "action.refresh"
                },
                new KitCommand("delete", "Delete", _ => Task.CompletedTask)
                {
                    Glyph = "action.delete",
                    Rank = CommandRank.Destructive
                }
            ],
            () => new CommandContext([], [], null))
        {
            Margin = new Thickness(0, 0, 0, gap)
        };
        KitShowcaseHost.Children.Add(commandBar);

        var textBox = new KitTextBox
        {
            Placeholder = "Sza.UiKit KitTextBox",
            MaxWidth = 340,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, gap)
        };
        KitShowcaseHost.Children.Add(textBox);

        var chips = new KitChipStrip(() =>
        [
            new KitChip("ok", "OK", "Bridge") { Tone = Tone.Ok },
            new KitChip("info", "Info", "Metrics") { Tone = Tone.Info },
            new KitChip("warn", "Warn", "Touch 48u") { Tone = Tone.Warning },
            new KitChip("danger", "Danger", "Semantic") { Tone = Tone.Danger }
        ])
        {
            Margin = new Thickness(0, 0, 0, gap)
        };
        KitShowcaseHost.Children.Add(chips);

        var stateStrip = new KitStateStrip
        {
            State = Availability.Off("Sample kit state strip", null),
            Margin = new Thickness(0, 0, 0, gap)
        };
        KitShowcaseHost.Children.Add(stateStrip);

        var emptyState = new KitEmptyState
        {
            State = new EmptyState("Sample kit empty state") { Glyph = "app.info" },
            Visibility = Visibility.Visible,
            Margin = new Thickness(0, 0, 0, gap)
        };
        KitShowcaseHost.Children.Add(emptyState);

        var sampleRows = new ShowcaseRow[]
        {
            new("KitWindow / Canvas", "Modal management and diagnostic dialogs"),
            new("KitList / KitCommandBar / KitMenus", "Structured list, toolbar, and context menus"),
            new("IKitPaletteBridge / UiProfileService", "Shared Theme.* and Metric.* tokens for native WPF")
        };
        var listSpec = new ListSpec<ShowcaseRow>(
            "showcase-list",
            row => row.Component,
            _ => Task.FromResult<IReadOnlyList<ShowcaseRow>>(sampleRows))
        {
            Columns =
            [
                new ListColumn<ShowcaseRow>("component", "Component", row => row.Component) { Weight = 1.2, Required = true },
                new ListColumn<ShowcaseRow>("role", "Role", row => row.Role) { Weight = 2.0 }
            ]
        };
        var kitList = new KitList(listSpec, null, null)
        {
            Height = 140,
            Margin = new Thickness(0, 0, 0, gap)
        };
        KitShowcaseHost.Children.Add(kitList);

        var logView = new KitLogView("UI Showcase Log")
        {
            MaxHeight = 96,
            Margin = new Thickness(0, 0, 0, groupGap)
        };
        logView.AppendLines(
        [
            "Sza.UiKit 0.6.0 host bootstrapped",
            "Native palette and metrics bridge active"
        ]);
        KitShowcaseHost.Children.Add(logView);

        var answerRow = new KitAnswerRow(
            [
                new KitCommand("cancel", LocalizationService.Get("Cancel"), _ => Task.CompletedTask)
                {
                    Glyph = "action.cancel"
                },
                new KitCommand("close", LocalizationService.Get("Close"), _ => Task.CompletedTask)
                {
                    Glyph = "action.cancel"
                },
                new KitCommand("save", LocalizationService.Get("Save"), _ => Task.CompletedTask)
                {
                    Glyph = "action.confirm",
                    Rank = CommandRank.Primary
                }
            ],
            () => new CommandContext([], [], null));
        KitShowcaseHost.Children.Add(answerRow);

        KitShowcaseHost.Loaded += (_, _) =>
            HandlerBoundary.Run(nameof(UiShowcaseWindow), () => kitList.RefreshAsync());
    }

    private sealed record ShowcaseRow(string Component, string Role);
}
