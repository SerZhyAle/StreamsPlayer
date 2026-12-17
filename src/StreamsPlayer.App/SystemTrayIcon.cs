using System.Runtime.InteropServices;
using System.Windows.Interop;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>One item in the native Windows notification-area context menu.</summary>
internal sealed record TrayMenuItem(
    uint Id,
    string Text,
    bool IsEnabled = true,
    bool IsChecked = false,
    bool IsDefault = false,
    bool IsSeparator = false,
    IReadOnlyList<TrayMenuItem>? SubItems = null);

/// <summary>Snapshot of the localized menu items and layout direction for one popup open.</summary>
internal sealed record TrayMenuSpec(IReadOnlyList<TrayMenuItem> Items, bool RightToLeft);

/// <summary>
/// STRWIN-0398: pure Win32 notification-area icon and native context menu hosted on a dedicated invisible
/// top-level <see cref="HwndSource"/>. Hosting on a non-message-only hidden window ensures Windows delivers
/// <c>TaskbarCreated</c> broadcasts after Explorer restarts and prevents right-clicking from flashing the main window.
/// </summary>
internal sealed class SystemTrayIcon : IDisposable
{
    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NimSetVersion = 0x00000004;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint NotifyIconVersion = 3;
    private const uint TrayIconId = 1;

    private const uint WmNull = 0x0000;
    private const uint WmContextMenu = 0x007B;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonUp = 0x0205;
    private const uint NinKeySelect = 0x0401;
    private const uint WmTrayCallback = 0x8001; // WM_APP + 1

    private const int WsExToolWindow = 0x00000080;

    private const uint MfString = 0x00000000;
    private const uint MfGrayed = 0x00000001;
    private const uint MfChecked = 0x00000008;
    private const uint MfPopup = 0x00000010;
    private const uint MfSeparator = 0x00000800;

    private const uint TpmRightButton = 0x0002;
    private const uint TpmNoNotify = 0x0080;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmLayoutRtl = 0x8000;

    private static readonly IntPtr IdiApplication = new(32512);

    private readonly Func<TrayMenuSpec> _buildMenu;
    private readonly Action<uint> _onCommand;
    private readonly Action _onActivate;
    private readonly Action<string, string[]>? _logEvent;
    private readonly uint _taskbarCreatedMessage;
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private IntPtr _iconHandle;
    private bool _ownsIcon;
    private bool _usesVersion3;
    private bool _menuOpen;
    private string _lastTooltip = string.Empty;
    private int _added;
    private int _disposed;

    internal SystemTrayIcon(
        Func<TrayMenuSpec> buildMenu,
        Action<uint> onCommand,
        Action onActivate,
        Action<string, string[]>? logEvent = null)
    {
        _buildMenu = buildMenu ?? throw new ArgumentNullException(nameof(buildMenu));
        _onCommand = onCommand ?? throw new ArgumentNullException(nameof(onCommand));
        _onActivate = onActivate ?? throw new ArgumentNullException(nameof(onActivate));
        _logEvent = logEvent;
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

        var parameters = new HwndSourceParameters("StreamsPlayerTrayHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ExtendedWindowStyle = WsExToolWindow
        };
        _hwndSource = new HwndSource(parameters);
        _hwnd = _hwndSource.Handle;
        _hwndSource.AddHook(WndProc);

        (_iconHandle, _ownsIcon) = LoadSmallAppIcon();
    }

    internal bool IsActive => Volatile.Read(ref _added) != 0 && Volatile.Read(ref _disposed) == 0;

    internal bool TryShow(string tooltip)
    {
        if (Volatile.Read(ref _disposed) != 0 || _hwnd == IntPtr.Zero)
        {
            return false;
        }

        _lastTooltip = TrayRadioTooltip.Clamp(tooltip);
        if (Volatile.Read(ref _added) != 0)
        {
            SetTooltip(_lastTooltip);
            return true;
        }

        var data = CreateData(NifMessage | NifIcon | NifTip, _lastTooltip);
        if (!Shell_NotifyIcon(NimAdd, ref data))
        {
            _logEvent?.Invoke("TRAY ICON ADD FAILED", ["op=nim_add"]);
            return false;
        }

        Volatile.Write(ref _added, 1);
        data.uTimeoutOrVersion = NotifyIconVersion;
        _usesVersion3 = Shell_NotifyIcon(NimSetVersion, ref data);
        return true;
    }

    internal void SetTooltip(string tooltip)
    {
        var clamped = TrayRadioTooltip.Clamp(tooltip);
        _lastTooltip = clamped;
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _added) == 0 || _hwnd == IntPtr.Zero)
        {
            return;
        }

        var data = CreateData(NifTip, clamped);
        Shell_NotifyIcon(NimModify, ref data);
    }

    /// <summary>
    /// Removes the notification-area icon and releases native handles. Idempotent and safe even when called
    /// from a non-UI crash handler thread: <c>Shell_NotifyIcon(NIM_DELETE)</c> runs regardless of thread.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        var hwnd = Interlocked.Exchange(ref _hwnd, IntPtr.Zero);
        if (Interlocked.Exchange(ref _added, 0) != 0 && hwnd != IntPtr.Zero)
        {
            DeleteIcon(hwnd);
        }

        var icon = Interlocked.Exchange(ref _iconHandle, IntPtr.Zero);
        if (icon != IntPtr.Zero && _ownsIcon)
        {
            DestroyIcon(icon);
        }

        var source = Interlocked.Exchange(ref _hwndSource, null);
        if (source is not null && source.Dispatcher.CheckAccess())
        {
            source.RemoveHook(WndProc);
            source.Dispose();
        }
    }

    // An icon is named by its window and identifier alone; Windows ignores the removal of one that is not there.
    private static void DeleteIcon(IntPtr hwnd)
    {
        var data = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = hwnd,
            uID = TrayIconId,
            szTip = string.Empty,
            szInfo = string.Empty,
            szInfoTitle = string.Empty
        };
        Shell_NotifyIcon(NimDelete, ref data);
    }

    private NotifyIconData CreateData(uint flags, string tooltip) =>
        new()
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = flags,
            uCallbackMessage = WmTrayCallback,
            hIcon = _iconHandle,
            szTip = tooltip,
            szInfo = string.Empty,
            szInfoTitle = string.Empty
        };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return IntPtr.Zero;
        }

        var message = unchecked((uint)msg);
        if (_taskbarCreatedMessage != 0 && message == _taskbarCreatedMessage)
        {
            handled = true;
            // STRWIN-0417 (S10-2): this also arrives on a primary-display DPI change, with the icon still there,
            // and adding it a second time fails. Removed first, so the add succeeds in both cases.
            DeleteIcon(_hwnd);
            Volatile.Write(ref _added, 0);
            _logEvent?.Invoke("TRAY ICON RECREATE", ["reason=taskbar_created"]);
            TryShow(_lastTooltip);
            return IntPtr.Zero;
        }

        if (message != WmTrayCallback)
        {
            return IntPtr.Zero;
        }

        var eventCode = unchecked((uint)(lParam.ToInt64() & 0xFFFF));
        if (eventCode is WmLButtonUp or NinKeySelect)
        {
            handled = true;
            if (!_menuOpen)
            {
                try
                {
                    _onActivate();
                }
                catch (Exception exception)
                {
                    HandlerBoundary.Report("SystemTrayIcon.Activate", exception);
                }
            }

            return IntPtr.Zero;
        }

        var isMenuTrigger = _usesVersion3 ? eventCode == WmContextMenu : eventCode == WmRButtonUp;
        if (isMenuTrigger)
        {
            handled = true;
            try
            {
                ShowContextMenu();
            }
            catch (Exception exception)
            {
                HandlerBoundary.Report("SystemTrayIcon.ContextMenu", exception);
            }
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        if (_menuOpen || Volatile.Read(ref _disposed) != 0 || _hwnd == IntPtr.Zero)
        {
            return;
        }

        _menuOpen = true;
        uint chosen = 0;
        var menuHandle = IntPtr.Zero;
        try
        {
            var spec = _buildMenu();
            menuHandle = BuildNativeMenu(spec.Items);
            if (menuHandle == IntPtr.Zero)
            {
                return;
            }

            GetCursorPos(out var cursor);
            // KB135788: the menu's owner must be foreground before TrackPopupMenuEx and receive a dummy message
            // afterwards so clicking outside the popup dismisses it reliably.
            SetForegroundWindow(_hwnd);
            var flags = TpmRightButton | TpmReturnCmd | TpmNoNotify | (spec.RightToLeft ? TpmLayoutRtl : 0u);
            chosen = TrackPopupMenuEx(menuHandle, flags, cursor.X, cursor.Y, _hwnd, IntPtr.Zero);
            PostMessage(_hwnd, WmNull, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            if (menuHandle != IntPtr.Zero)
            {
                DestroyMenu(menuHandle);
            }

            _menuOpen = false;
        }

        if (chosen != 0 && Volatile.Read(ref _disposed) == 0)
        {
            _onCommand(chosen);
        }
    }

    private static IntPtr BuildNativeMenu(IReadOnlyList<TrayMenuItem> items)
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        uint? defaultId = null;
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                AppendMenu(menu, MfSeparator, UIntPtr.Zero, null);
                continue;
            }

            if (item.SubItems is { Count: > 0 } children)
            {
                var subMenu = BuildNativeMenu(children);
                if (subMenu == IntPtr.Zero)
                {
                    continue;
                }

                var subFlags = MfPopup | (item.IsEnabled ? 0u : MfGrayed);
                if (!AppendMenu(menu, subFlags, (UIntPtr)(ulong)subMenu.ToInt64(), item.Text))
                {
                    DestroyMenu(subMenu);
                }

                continue;
            }

            var flags = MfString
                | (item.IsEnabled ? 0u : MfGrayed)
                | (item.IsChecked ? MfChecked : 0u);
            AppendMenu(menu, flags, new UIntPtr(item.Id), item.Text);
            if (item.IsDefault)
            {
                defaultId = item.Id;
            }
        }

        if (defaultId is { } id)
        {
            SetMenuDefaultItem(menu, id, 0);
        }

        return menu;
    }

    private static (IntPtr Handle, bool OwnsHandle) LoadSmallAppIcon()
    {
        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            var smallIcons = new IntPtr[1];
            var extracted = ExtractIconEx(exePath, 0, null, smallIcons, 1);
            if (extracted > 0 && smallIcons[0] != IntPtr.Zero)
            {
                return (smallIcons[0], true);
            }
        }

        return (LoadIcon(IntPtr.Zero, IdiApplication), false);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "ExtractIconExW")]
    private static extern uint ExtractIconEx(string fileName, int iconIndex, IntPtr[]? largeIcons, IntPtr[]? smallIcons, uint icons);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadIconW")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr iconName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr idNewItem, string? newItem);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpmParams);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
