using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0362: builds the General page on the <c>Sza.UiKit 0.6.0</c> settings shell
/// (language, theme, interface size and input profile with live window scaling, tile size,
/// animated backdrop, restricted commands, and the command-line guide link).
/// </summary>
internal static class KitSettingsGeneralPage
{
    internal static SettingsPage Build(KitSettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return new SettingsPage
        {
            Groups =
            [
                KitSettingsSession.Group(
                    "general.basics",
                    LocalizationService.Get("SettingsGeneralBasics"),
                    session.AsyncChoiceRow(
                        "general.language",
                        LocalizationService.Get("Language"),
                        LocalizationService.Get("MachineTranslationNotice"),
                        BuildLanguageChoices,
                        () => LocalizationService.CurrentLanguage.ToString(),
                        value => ApplyLanguageAsync(session, value),
                        glyph: "app.language",
                        helpAnchor: "e-language"),
                    session.AsyncChoiceRow(
                        "general.theme",
                        LocalizationService.Get("ThemeLabel"),
                        LocalizationService.Get("ThemeHint"),
                        BuildThemeChoices,
                        () => session.State.Theme.ToString(),
                        value => ApplyThemeAsync(session, value),
                        glyph: "app.theme",
                        helpAnchor: "e-theme")),
                KitSettingsSession.Group(
                    "general.interface",
                    LocalizationService.Get("SettingsGeneralInterface"),
                    KitSettingsSession.ChoiceRow(
                        "general.interface-size",
                        LocalizationService.Get("InterfaceSizeLabel"),
                        LocalizationService.Get("InterfaceSizeHint"),
                        BuildInterfaceSizeChoices,
                        () => UiProfileService.Current.Size.ToString(),
                        value => ApplyInterfaceSize(session, value),
                        helpAnchor: "e-interface-size"),
                    KitSettingsSession.ChoiceRow(
                        "general.input-profile",
                        LocalizationService.Get("InputProfileLabel"),
                        LocalizationService.Get("InputProfileHint"),
                        BuildInputProfileChoices,
                        () => UiProfileService.Current.Input.ToString(),
                        ApplyInputProfile,
                        helpAnchor: "e-input-profile")),
                KitSettingsSession.Group(
                    "general.view",
                    LocalizationService.Get("SettingsGeneralView"),
                    session.AsyncChoiceRow(
                        "general.tile-size",
                        LocalizationService.Get("StreamTileSizeLabel"),
                        LocalizationService.Get("TileSizeHint"),
                        BuildTileSizeChoices,
                        () => session.State.TileSize.ToString(),
                        value => ApplyTileSizeAsync(session, value),
                        helpAnchor: "e-tile-size"),
                    session.AsyncBoolRow(
                        "general.animated-backdrop",
                        LocalizationService.Get("AnimatedBackdrop"),
                        LocalizationService.Get("AnimatedBackdropHint"),
                        () => session.State.AnimatedBackdrop,
                        value => session.MainWindow.ApplyAnimatedBackdropFromSettingsAsync(value),
                        helpAnchor: "e-animated-backdrop"),
                    session.AsyncBoolRow(
                        "general.minimize-to-tray",
                        LocalizationService.Get("MinimizeToTray"),
                        LocalizationService.Get("MinimizeToTrayHint"),
                        () => session.State.MinimizeToTray,
                        value => session.MainWindow.ApplyMinimizeToTrayFromSettingsAsync(value),
                        helpAnchor: "e-minimize-to-tray")),
                KitSettingsSession.Group(
                    "general.commands",
                    LocalizationService.Get("SettingsGeneralCommands"),
                    [session.GuideCommand("general.commands.guide", GuideSection.CommandLine)],
                    session.AsyncBoolRow(
                        "general.accepts-restricted-commands",
                        LocalizationService.Get("AcceptsRestrictedCommands"),
                        LocalizationService.Get("AcceptsRestrictedCommandsHint"),
                        () => session.MainWindow.AcceptsRestrictedCommands,
                        value => session.MainWindow.ApplyAcceptsRestrictedCommandsFromSettingsAsync(value),
                        helpAnchor: "e-accepts-restricted-commands"))
            ]
        };
    }

    private static ChoiceItem[] BuildLanguageChoices() =>
        InterfaceLanguages.All
            .Select(entry => new ChoiceItem(entry.Language.ToString(), LocalizationService.NativeName(entry.Language)))
            .ToArray();

    private static ChoiceItem[] BuildThemeChoices() =>
    [
        new(nameof(AppTheme.System), LocalizationService.Get("ThemeSystem")),
        new(nameof(AppTheme.Light), LocalizationService.Get("ThemeLight")),
        new(nameof(AppTheme.Dark), LocalizationService.Get("ThemeDark"))
    ];

    private static ChoiceItem[] BuildInterfaceSizeChoices() =>
    [
        new(nameof(UiInterfaceSize.Compact), LocalizationService.Get("InterfaceSizeCompact")),
        new(nameof(UiInterfaceSize.Standard), LocalizationService.Get("InterfaceSizeStandard")),
        new(nameof(UiInterfaceSize.Large), LocalizationService.Get("InterfaceSizeLarge")),
        new(nameof(UiInterfaceSize.VeryLarge), LocalizationService.Get("InterfaceSizeVeryLarge"))
    ];

    private static ChoiceItem[] BuildInputProfileChoices() =>
    [
        new(nameof(UiInputProfile.Pointer), LocalizationService.Get("InputProfilePointer")),
        new(nameof(UiInputProfile.Touch), LocalizationService.Get("InputProfileTouch"))
    ];

    private static ChoiceItem[] BuildTileSizeChoices() =>
    [
        new(nameof(StreamTileSize.VerySmall), LocalizationService.Get("TileVerySmall")),
        new(nameof(StreamTileSize.Small), LocalizationService.Get("TileSmall")),
        new(nameof(StreamTileSize.Medium), LocalizationService.Get("TileMedium")),
        new(nameof(StreamTileSize.Large), LocalizationService.Get("TileLarge"))
    ];

    private static async Task ApplyLanguageAsync(KitSettingsSession session, string value)
    {
        if (Enum.TryParse<AppLanguage>(value, out var language)
            && Enum.IsDefined(language)
            && language != LocalizationService.CurrentLanguage)
        {
            await session.MainWindow.ChangeLanguageFromSettingsAsync(language);
        }
    }

    private static async Task ApplyThemeAsync(KitSettingsSession session, string value)
    {
        if (Enum.TryParse<AppTheme>(value, out var theme) && Enum.IsDefined(theme))
        {
            await session.MainWindow.ApplyThemeFromSettingsAsync(theme);
        }
    }

    private static async Task ApplyTileSizeAsync(KitSettingsSession session, string value)
    {
        if (Enum.TryParse<StreamTileSize>(value, out var tileSize) && Enum.IsDefined(tileSize))
        {
            await session.MainWindow.ApplyTileSizeFromSettingsAsync(tileSize);
        }
    }

    private static void ApplyInterfaceSize(KitSettingsSession session, string value)
    {
        if (!Enum.TryParse<UiInterfaceSize>(value, out var size) || !Enum.IsDefined(size))
        {
            return;
        }

        // Capture pre-apply bounds before UiProfileService.Apply triggers KitWindow.ApplyScale and
        // raises MinWidth/MinHeight, so minimum clamping cannot double-scale the window rectangle.
        var previousScale = session.WindowScale;
        var window = session.ActiveWindow;
        var captureBounds = window is { IsLoaded: true, WindowState: WindowState.Normal };
        var previousWidth = captureBounds ? (double.IsNaN(window!.Width) ? window.ActualWidth : window.Width) : 0;
        var previousHeight = captureBounds ? (double.IsNaN(window!.Height) ? window.ActualHeight : window.Height) : 0;

        UiProfileService.Apply(UiProfileService.Current with { Size = size });

        var nextScale = UiProfileService.Metrics.Scale;
        session.WindowScale = nextScale;
        var ratio = previousScale > 0 ? nextScale / previousScale : 1.0;
        if (!captureBounds || window is null || session.IsClosed || Math.Abs(ratio - 1.0) < 1e-9
            || previousWidth <= 0 || previousHeight <= 0)
        {
            return;
        }

        var wanted = new ScreenRect(window.Left, window.Top, previousWidth * ratio, previousHeight * ratio);
        var fit = ScreenPlacement.Fit(wanted, MonitorWorkArea.Around(wanted, window), window.MinWidth, window.MinHeight);
        window.Left = fit.Left;
        window.Top = fit.Top;
        window.Width = fit.Width;
        window.Height = fit.Height;
    }

    private static void ApplyInputProfile(string value)
    {
        if (Enum.TryParse<UiInputProfile>(value, out var input) && Enum.IsDefined(input))
        {
            UiProfileService.Apply(UiProfileService.Current with { Input = input });
        }
    }
}
