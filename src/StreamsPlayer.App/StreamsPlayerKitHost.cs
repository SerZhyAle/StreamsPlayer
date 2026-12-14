using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using StreamsPlayer.Core;
using Sza.UiKit.Host;
using MediaColor = System.Windows.Media.Color;
using MediaGeometry = System.Windows.Media.Geometry;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0353: thin native-WPF <see cref="IKitHost"/>, <see cref="IKitPaletteBridge"/>, and
/// <see cref="IKitGlyphProvider"/> connecting <c>Sza.UiKit</c> to StreamsPlayer's localization,
/// theme palette, UI sizing/text-scale profile, precompiled glyphs, help, and title-bar helpers.
/// </summary>
internal sealed class StreamsPlayerKitHost : IKitHost, IKitPaletteBridge, IKitGlyphProvider
{
    private static readonly IReadOnlyDictionary<string, string> PaletteBridgeMap =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WindowBackground"] = "SurfaceWindow",
            ["SurfaceBrush"] = "SurfaceRaised",
            ["SectionBrush"] = "SurfaceSunken",
            ["CardSelectedBrush"] = "SurfaceSelected",
            ["ControlBrush"] = "Control",
            ["ControlHoverBrush"] = "ControlHover",
            ["ControlPressedBrush"] = "ControlPressed",
            ["BorderBrush"] = "Border",
            ["TextBrush"] = "TextPrimary",
            ["MutedBrush"] = "TextMuted",
            ["DisabledTextBrush"] = "TextDisabled",
            ["AccentBrush"] = "Accent",
            ["AccentTextBrush"] = "AccentInk",
            ["LinkBrush"] = "Link",
            ["InfoBrush"] = "Info",
            ["SuccessBrush"] = "Success",
            ["WarningBrush"] = "Warning",
            ["DangerBrush"] = "Danger"
        };

    private static readonly IReadOnlyDictionary<string, string> IdentityInkAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["general"] = "NavInkGeneral",
            ["library"] = "NavInkLibrary",
            ["playback"] = "NavInkPlayback",
            ["audio"] = "NavInkAudio",
            ["files"] = "NavInkFiles",
            ["about"] = "NavInkAbout",
            ["exchange"] = "NavInkLibrary",
            ["broadcast"] = "NavInkPlayback"
        };

    private readonly Dictionary<string, NavState> _navStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ListState> _listStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KitPlacement> _placements = new(StringComparer.Ordinal);
    private readonly Lazy<SettingsUiStateBridge> _settingsUiState =
        new(() => new SettingsUiStateBridge(new SettingsUiStateStore(AppPaths.DataDirectory)));
    private bool _detached;

    public StreamsPlayerKitHost()
    {
        Strings = new StreamsPlayerKitStrings();
        Parts = new StreamsPlayerInstalledParts();
        LocalizationService.LanguageChanged += OnLanguageChanged;
        ThemeService.PaletteChanged += OnThemeChanged;
        UiProfileService.Changed += OnScaleChanged;
    }

    public IKitStrings Strings { get; }

    public string LanguageCode => InterfaceLanguages.For(LocalizationService.CurrentLanguage).DictionaryCode;

    public CultureInfo UiCulture => CultureInfo.CurrentUICulture;

    public bool IsRightToLeft => InterfaceLanguages.For(LocalizationService.CurrentLanguage).RightToLeft;

    public string FontFamilyName => "Segoe UI";

    public bool IsHighContrast => ThemeService.IsHighContrast;

    public KitProfile Profile => UiProfileService.Current.Input == UiInputProfile.Touch
        ? KitProfile.Touch
        : KitProfile.Ordinary;

    public IInstalledParts Parts { get; }

    public event EventHandler? LanguageChanged;
    public event EventHandler? ThemeChanged;
    public event EventHandler? ScaleChanged;
    public event EventHandler? PartsChanged;

    internal void Detach()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
        ThemeService.PaletteChanged -= OnThemeChanged;
        UiProfileService.Changed -= OnScaleChanged;
    }

    internal void NotifyPartsChanged() => PartsChanged?.Invoke(this, EventArgs.Empty);

    internal string? LoadTvScheduleAddressDraft() => _settingsUiState.Value.LoadTvScheduleAddressDraft();

    internal void SaveTvScheduleAddressDraft(string? address) =>
        _settingsUiState.Value.SaveTvScheduleAddressDraft(address);

    public KitPalette Palette()
    {
        var current = ThemeService.CurrentColors;
        var baseColors = new Dictionary<string, MediaColor>(PaletteBridgeMap.Count, StringComparer.Ordinal);
        foreach (var (hostKey, kitRole) in PaletteBridgeMap)
        {
            if (current.TryGetValue(hostKey, out var color))
            {
                baseColors[kitRole] = color;
            }
        }

        return new KitPalette(ThemeService.IsDark, ThemeService.IsHighContrast, baseColors);
    }

    public IReadOnlyDictionary<string, string> PaletteKeyMap() => PaletteBridgeMap;

    public void PopulateExtraResources(KitPalette palette, ResourceDictionary target)
    {
        foreach (var (key, color) in ThemeService.CurrentColors)
        {
            if (PaletteBridgeMap.ContainsKey(key))
            {
                continue;
            }

            var brush = new SolidColorBrush(color);
            brush.Freeze();
            target[key] = brush;
            target[key + ".Color"] = color;
        }
    }

    public KitMetrics Metrics() =>
        KitMetrics.ForProfile(Profile, UiProfileService.Current.Scale, UiProfileService.TextScale);

    public Stream? OpenAsset(string logicalName) => null;

    public MediaGeometry? TryGetGlyphGeometry(string glyphId)
    {
        if (string.IsNullOrWhiteSpace(glyphId) || Application.Current is not { } app)
        {
            return null;
        }

        return app.TryFindResource("Icon." + glyphId) as MediaGeometry
            ?? app.TryFindResource(glyphId) as MediaGeometry;
    }

    public bool HelpExists(string surfaceId, string anchor) => HelpService.Exists(surfaceId, anchor);

    public void OpenHelp(string surfaceId, string anchor) => HelpService.Open(surfaceId, anchor);

    public NavState LoadNavState(string contextKey)
    {
        if (string.Equals(contextKey, KitSettingsShell.WindowId, StringComparison.Ordinal))
        {
            return _settingsUiState.Value.LoadNavState();
        }

        return !string.IsNullOrEmpty(contextKey) && _navStates.TryGetValue(contextKey, out var state)
            ? state
            : new NavState();
    }

    public void SaveNavState(string contextKey, NavState state)
    {
        if (string.Equals(contextKey, KitSettingsShell.WindowId, StringComparison.Ordinal))
        {
            if (state is not null)
            {
                _settingsUiState.Value.SaveNavState(state);
            }

            return;
        }

        if (!string.IsNullOrEmpty(contextKey) && state is not null)
        {
            _navStates[contextKey] = state;
        }
    }

    public ListState LoadListState(string contextKey, string listId)
    {
        if (string.IsNullOrEmpty(contextKey) || string.IsNullOrEmpty(listId))
        {
            return new ListState();
        }

        return _listStates.TryGetValue(contextKey + "|" + listId, out var state)
            ? state
            : new ListState();
    }

    public void SaveListState(string contextKey, string listId, ListState state)
    {
        if (!string.IsNullOrEmpty(contextKey) && !string.IsNullOrEmpty(listId) && state is not null)
        {
            _listStates[contextKey + "|" + listId] = state;
        }
    }

    public KitPlacement LoadPlacement(string placementKey)
    {
        if (string.Equals(placementKey, KitSettingsShell.WindowId, StringComparison.Ordinal))
        {
            return _settingsUiState.Value.LoadPlacement();
        }

        if (string.IsNullOrEmpty(placementKey) || !_placements.TryGetValue(placementKey, out var saved)
            || saved.IsEmpty || saved.Width <= 0 || saved.Height <= 0)
        {
            return new KitPlacement { IsEmpty = true };
        }

        var (dpiX, dpiY) = SettingsUiStateBridge.CurrentDpiScale();
        var rect = new ScreenRect(
            saved.Left / dpiX,
            saved.Top / dpiY,
            saved.Width / dpiX,
            saved.Height / dpiY);
        var workArea = SettingsUiStateBridge.WorkAreaAround(rect);
        if (workArea.Width > 0 && workArea.Height > 0)
        {
            rect = ScreenPlacement.Fit(
                rect,
                workArea,
                minWidth: 200,
                minHeight: 200);
        }

        return new KitPlacement
        {
            IsEmpty = false,
            Left = (int)Math.Round(rect.Left * dpiX, MidpointRounding.AwayFromZero),
            Top = (int)Math.Round(rect.Top * dpiY, MidpointRounding.AwayFromZero),
            Width = (int)Math.Round(rect.Width * dpiX, MidpointRounding.AwayFromZero),
            Height = (int)Math.Round(rect.Height * dpiY, MidpointRounding.AwayFromZero),
            Maximized = saved.Maximized
        };
    }

    public void SavePlacement(string placementKey, KitPlacement placement)
    {
        if (string.Equals(placementKey, KitSettingsShell.WindowId, StringComparison.Ordinal))
        {
            if (placement is not null)
            {
                _settingsUiState.Value.SavePlacement(placement);
            }

            return;
        }

        if (!string.IsNullOrEmpty(placementKey) && placement is not null)
        {
            _placements[placementKey] = placement;
        }
    }

    public bool SearchMatches(string query, string caption, string hint, IEnumerable<string> options)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        var combined = string.Concat(
            caption ?? string.Empty,
            "\n",
            hint ?? string.Empty,
            "\n",
            options is null ? string.Empty : string.Join("\n", options));
        var compare = UiCulture.CompareInfo;
        const CompareOptions compareOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        foreach (var term in query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (compare.IndexOf(combined, term, compareOptions) < 0)
            {
                return false;
            }
        }

        return true;
    }

    public long TimingBegin() => Stopwatch.GetTimestamp();

    public void TimingComplete(string name, KitTimingKind kind, long startTicks)
    {
        var path = Environment.GetEnvironmentVariable(KitSettingsShell.TimingLogVariable);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var elapsedMs = Math.Round(Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds, 3);
            var line = JsonSerializer.Serialize(new
            {
                page = name,
                visit = kind == KitTimingKind.FirstVisit ? "first" : "warm",
                elapsedMs,
                scale = UiProfileService.Metrics.Scale,
                input = UiProfileService.Current.Input.ToString()
            });
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report("StreamsPlayerKitHost.TimingComplete", exception, notifyUser: false);
        }
    }

    public void ApplyTitleBar(IntPtr hwnd) => WindowTitleBar.ApplyToHandle(hwnd);

    public void EnableModelessKeyboard(Window window)
    {
    }

    public void PrepareDialog(IntPtr dialogHwnd, IntPtr ownerHwnd) => WindowTitleBar.ApplyToHandle(dialogHwnd);

    public MediaColor? IdentityInk(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (ThemeService.TryGetCurrentColor(name, out var direct))
        {
            return direct;
        }

        return IdentityInkAliases.TryGetValue(name, out var mapped)
            && ThemeService.TryGetCurrentColor(mapped, out var aliased)
            ? aliased
            : null;
    }

    private void OnLanguageChanged() => LanguageChanged?.Invoke(this, EventArgs.Empty);

    private void OnThemeChanged() => ThemeChanged?.Invoke(this, EventArgs.Empty);

    private void OnScaleChanged() => ScaleChanged?.Invoke(this, EventArgs.Empty);

    private sealed class StreamsPlayerInstalledParts : IInstalledParts
    {
        public string SetId => "streamsplayer";

        public bool Has(string partId) => true;
    }
}
