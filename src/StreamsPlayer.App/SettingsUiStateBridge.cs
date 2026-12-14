using System.Windows;
using System.Windows.Media;
using StreamsPlayer.Core;
using Sza.UiKit.Host;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0361: bridges <c>Sza.UiKit</c> navigation state (<see cref="NavState"/>) and window
/// placement (<see cref="KitPlacement"/>) onto <see cref="SettingsUiStateStore"/> (<c>settings-ui.json</c>)
/// so the kit settings shell shares the v1 schema, legacy page indices, per-group expansion, viewport
/// anchors, and DIP normal-rectangle memory of <c>SettingsWindow</c>.
/// </summary>
internal sealed class SettingsUiStateBridge
{
    private readonly record struct PageMapping(string PageId, int PersistedIndex, string ViewportKey);

    // Preserves the on-disk PersistedPageIndices order [0, 1, 2, 3, 4, 6, 7, 5] where About stays 5.
    private static readonly PageMapping[] Mappings =
    [
        new("general", 0, "page0"),
        new("library", 1, "page1"),
        new("playback", 2, "page2"),
        new("audio", 3, "page3"),
        new("files", 4, "page4"),
        new("exchange", 6, "page6"),
        new("broadcast", 7, "page7"),
        new("about", 5, "page5")
    ];

    private static readonly IReadOnlyDictionary<string, PageMapping> ByPageId =
        Mappings.ToDictionary(m => m.PageId, StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<int, PageMapping> ByPersistedIndex =
        Mappings.ToDictionary(m => m.PersistedIndex);

    private readonly SettingsUiStateStore _store;
    private readonly object _sync = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private SettingsUiState _state = new();
    private bool _loaded;
    private bool _dirty;
    private int _flushScheduled;

    internal SettingsUiStateBridge(SettingsUiStateStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    internal static string OwnerPageForGroupId(string groupId)
    {
        if (string.IsNullOrEmpty(groupId))
        {
            return "general";
        }

        if (groupId.StartsWith("library.exchange", StringComparison.Ordinal)
            || groupId.StartsWith("exchange.", StringComparison.Ordinal))
        {
            return "exchange";
        }

        if (groupId.StartsWith("library.broadcast", StringComparison.Ordinal)
            || groupId.StartsWith("broadcast.", StringComparison.Ordinal))
        {
            return "broadcast";
        }

        if (groupId.StartsWith("library.", StringComparison.Ordinal))
        {
            return "library";
        }

        if (groupId.StartsWith("playback.", StringComparison.Ordinal))
        {
            return "playback";
        }

        if (groupId.StartsWith("audio.", StringComparison.Ordinal))
        {
            return "audio";
        }

        if (groupId.StartsWith("files.", StringComparison.Ordinal))
        {
            return "files";
        }

        if (groupId.StartsWith("about.", StringComparison.Ordinal))
        {
            return "about";
        }

        return "general";
    }

    internal NavState LoadNavState()
    {
        lock (_sync)
        {
            EnsureLoadedLocked();

            var lastPageId = ByPersistedIndex.TryGetValue(_state.LastPageIndex, out var mapped)
                ? mapped.PageId
                : "general";

            var pages = new Dictionary<string, PageState>(Mappings.Length, StringComparer.Ordinal);
            foreach (var entry in Mappings)
            {
                var groups = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var (groupId, expanded) in _state.Groups)
                {
                    if (!string.IsNullOrEmpty(groupId)
                        && string.Equals(OwnerPageForGroupId(groupId), entry.PageId, StringComparison.Ordinal))
                    {
                        groups[groupId] = expanded;
                    }
                }

                var pageState = new PageState { Groups = groups };
                if (_state.Viewports.TryGetValue(entry.ViewportKey, out var anchor))
                {
                    pageState.AnchorId = anchor.GroupId;
                    pageState.AnchorOffset = anchor.OffsetWithinGroup;
                }

                pages[entry.PageId] = pageState;
            }

            return new NavState
            {
                LastPageId = lastPageId,
                Pages = pages,
                Sections = new Dictionary<string, bool>(StringComparer.Ordinal)
            };
        }
    }

    internal void SaveNavState(NavState navState)
    {
        if (navState is null)
        {
            return;
        }

        lock (_sync)
        {
            EnsureLoadedLocked();

            var lastPageIndex = !string.IsNullOrEmpty(navState.LastPageId)
                && ByPageId.TryGetValue(navState.LastPageId, out var mappedPage)
                ? mappedPage.PersistedIndex
                : _state.LastPageIndex;

            var mergedGroups = new Dictionary<string, bool>(_state.Groups, StringComparer.Ordinal);
            var mergedViewports = new Dictionary<string, SettingsViewportAnchor>(_state.Viewports, StringComparer.Ordinal);

            if (navState.Pages is not null)
            {
                foreach (var (pageId, pageState) in navState.Pages)
                {
                    if (pageState is null)
                    {
                        continue;
                    }

                    if (pageState.Groups is not null)
                    {
                        foreach (var (groupId, isOpen) in pageState.Groups)
                        {
                            if (!string.IsNullOrEmpty(groupId))
                            {
                                mergedGroups[groupId] = isOpen;
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(pageId) && ByPageId.TryGetValue(pageId, out var entry))
                    {
                        if (!string.IsNullOrWhiteSpace(pageState.AnchorId))
                        {
                            mergedViewports[entry.ViewportKey] = new SettingsViewportAnchor(
                                pageState.AnchorId,
                                Math.Max(0.0, pageState.AnchorOffset));
                        }
                        else
                        {
                            mergedViewports.Remove(entry.ViewportKey);
                        }
                    }
                }
            }

            _state = _state with
            {
                LastPageIndex = lastPageIndex,
                Groups = mergedGroups,
                Viewports = mergedViewports
            };
            _dirty = true;
            ScheduleFlush();
        }
    }

    internal KitPlacement LoadPlacement()
    {
        SettingsWindowRectangle? window;
        lock (_sync)
        {
            EnsureLoadedLocked();
            window = _state.Window;
        }

        if (window is null || !window.IsUsable)
        {
            return new KitPlacement { IsEmpty = true };
        }

        var rect = new ScreenRect(window.Left, window.Top, window.Width, window.Height);
        var workArea = WorkAreaAround(rect);
        if (workArea.Width > 0 && workArea.Height > 0)
        {
            rect = ScreenPlacement.Fit(
                rect,
                workArea,
                minWidth: KitSettingsShell.MinWidth,
                minHeight: KitSettingsShell.MinHeight);
        }

        var (dpiX, dpiY) = CurrentDpiScale();
        return new KitPlacement
        {
            IsEmpty = false,
            Left = (int)Math.Round(rect.Left * dpiX, MidpointRounding.AwayFromZero),
            Top = (int)Math.Round(rect.Top * dpiY, MidpointRounding.AwayFromZero),
            Width = (int)Math.Round(rect.Width * dpiX, MidpointRounding.AwayFromZero),
            Height = (int)Math.Round(rect.Height * dpiY, MidpointRounding.AwayFromZero),
            Maximized = false
        };
    }

    internal void SavePlacement(KitPlacement placement)
    {
        // APP-BEHAVIOUR rule 10: a maximized close never overwrites the remembered normal rectangle.
        if (placement is null || placement.IsEmpty || placement.Maximized || placement.Width <= 0 || placement.Height <= 0)
        {
            return;
        }

        var (dpiX, dpiY) = CurrentDpiScale();
        var rect = new SettingsWindowRectangle(
            placement.Left / dpiX,
            placement.Top / dpiY,
            placement.Width / dpiX,
            placement.Height / dpiY);
        if (!rect.IsUsable)
        {
            return;
        }

        lock (_sync)
        {
            EnsureLoadedLocked();
            _state = _state with { Window = rect };
            _dirty = true;
            ScheduleFlush();
        }
    }

    internal string? LoadTvScheduleAddressDraft()
    {
        lock (_sync)
        {
            EnsureLoadedLocked();
            return _state.TvScheduleAddressDraft;
        }
    }

    internal void SaveTvScheduleAddressDraft(string? address)
    {
        var normalized = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        lock (_sync)
        {
            EnsureLoadedLocked();
            if (string.Equals(_state.TvScheduleAddressDraft, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _state = _state with { TvScheduleAddressDraft = normalized };
            _dirty = true;
            ScheduleFlush();
        }
    }

    private void EnsureLoadedLocked()
    {
        if (_loaded)
        {
            return;
        }

        _state = SettingsUiStateSanitizer.Sanitize(_store.LoadSync());
        _loaded = true;
    }

    private void ScheduleFlush()
    {
        if (Interlocked.CompareExchange(ref _flushScheduled, 1, 0) == 0)
        {
            _ = FlushAsync();
        }
    }

    private async Task FlushAsync()
    {
        try
        {
            while (true)
            {
                SettingsUiState snapshot;
                lock (_sync)
                {
                    if (!_dirty)
                    {
                        Interlocked.Exchange(ref _flushScheduled, 0);
                        return;
                    }

                    snapshot = _state;
                    _dirty = false;
                }

                await _writeGate.WaitAsync().ConfigureAwait(false);
                try
                {
                    await _store.SaveAsync(snapshot).ConfigureAwait(false);
                }
                finally
                {
                    _writeGate.Release();
                }

                lock (_sync)
                {
                    if (!_dirty)
                    {
                        Interlocked.Exchange(ref _flushScheduled, 0);
                        return;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            Interlocked.Exchange(ref _flushScheduled, 0);
            HandlerBoundary.Report("SettingsUiStateBridge.Save", exception, notifyUser: false);
        }
    }

    internal static ScreenRect WorkAreaAround(ScreenRect rect)
    {
        if (Application.Current?.MainWindow is { } mainWindow)
        {
            return MonitorWorkArea.Around(rect, mainWindow);
        }

        var fallback = SystemParameters.WorkArea;
        return new ScreenRect(fallback.Left, fallback.Top, fallback.Width, fallback.Height);
    }

    internal static (double DpiX, double DpiY) CurrentDpiScale()
    {
        if (Application.Current?.MainWindow is { } mainWindow)
        {
            var dpi = VisualTreeHelper.GetDpi(mainWindow);
            if (dpi.DpiScaleX > 0 && dpi.DpiScaleY > 0)
            {
                return (dpi.DpiScaleX, dpi.DpiScaleY);
            }
        }

        return (1.0, 1.0);
    }
}
