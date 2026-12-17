using System.Runtime.InteropServices;
using System.Text;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0341: the Windows surface the <c>device *</c> verbs of <c>REMOTE-CONTROL</c> rule 19 call - power status,
/// idle time, the desktop lock, Core Audio master volume, media keys, the monitor power, the execution state,
/// DDC-CI brightness and the power actions. One OS action per verb, through the platform's own API; nothing here
/// runs a shell, a script or a path (rule 6).
/// </summary>
internal static class AppDeviceInterop
{
    internal const int MonitorPowerOff = 2;
    internal const int MonitorPowerOn = -1;

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        internal byte AcLineStatus;
        internal byte BatteryFlag;
        internal byte BatteryLifePercent;
        internal byte Reserved1;
        internal int BatteryLifeTime;
        internal int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        internal uint Size;
        internal uint Time;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("user32.dll")]
    private static extern IntPtr OpenInputDesktop(int flags, bool inherit, int access);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);


    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder value, int bytes, out int needed);

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(int action, int param, ref int value, int winIni);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr word, IntPtr number);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clipRectangle, MonitorEnumProc proc, IntPtr parameter);

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr parameter);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte code, out int type, out uint current, out uint maximum);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitor(IntPtr monitor);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetVCPFeature(IntPtr monitor, byte code, uint value);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        internal IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string Description;
    }

    // The powrprof functions answer a one-byte BOOLEAN; read as the default four-byte BOOL it is not a verdict.
    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate,
        [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool wakeEventsDisabled);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ExitWindowsEx(int flags, IntPtr reason);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessShutdownParameters(uint level, uint flags);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivilege state,
        int length, IntPtr previous, IntPtr previousLength);

    /// <summary><c>TOKEN_PRIVILEGES</c> with its one entry; the LUID is at offset 4, so the struct is packed.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TokenPrivilege
    {
        internal int Count;
        internal long Luid;
        internal int Attributes;
    }

    private const int HwndBroadcast = 0xFFFF;
    private const int WmSysCommand = 0x0112;
    private const int ScMonitorPower = 0xF170;
    private const int SpiGetScreensaverRunning = 0x0072;

    // STRWIN-0382 (L3, REMOTE-CONTROL rule 22): 0x100..0x1FF is the last application shutdown range so Windows
    // queries and ends ordinary programs (default 0x280) before this target reads WM_ENDSESSION(TRUE) as accepted.
    private const uint LateShutdownLevel = 0x100;

    private static readonly object MediaKeyGate = new();

    /// <summary>STRWIN-0382 (S05-18): tracks synthetic media-key ticks so power countdowns only cancel on genuine user input.</summary>
    internal static RemotePowerInputGuard PowerInputGuard { get; } = new();


    internal static (int? BatteryPercent, bool? OnExternalPower) ReadPowerStatus()
    {
        if (!GetSystemPowerStatus(out var status))
        {
            return (null, null);
        }

        int? charge = status.BatteryFlag != 128 && status.BatteryLifePercent <= 100
            ? status.BatteryLifePercent : null;
        bool? externalPower = status.AcLineStatus switch
        {
            1 => true,
            0 => false,
            _ => null
        };
        return (charge, externalPower);
    }

    /// <summary>Seconds since the machine started.</summary>
    internal static long UptimeSeconds() => (long)(GetTickCount64() / 1000);

    /// <summary>Milliseconds since the last input of any user of this session; 0 when the API refuses.</summary>
    internal static uint IdleMilliseconds() =>
        LastInputTime() is { } lastInput ? unchecked((uint)GetTickCount64() - lastInput) : 0;

    /// <summary>The raw 32-bit OS tick of the last input of this session, or null when the API refuses.</summary>
    internal static uint? LastInputTime()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? info.Time : null;
    }

    /// <summary>The tick of the last input of any user of this session - a later tick means a person acted.</summary>
    internal static ulong LastInputTick()
    {
        if (LastInputTime() is not { } lastInput)
        {
            return GetTickCount64();
        }

        var now = GetTickCount64();
        return now - unchecked((uint)now - lastInput);
    }

    /// <summary>
    /// Whether the input desktop is locked: while the secure desktop is in front, opening the input desktop fails
    /// or opens one that is not the person's own ("Default") - either way a present person is not reading this one.
    /// </summary>
    internal static bool IsWorkstationLocked()
    {
        const int desktopReadObjects = 0x0001;
        const int objectName = 2;
        var input = OpenInputDesktop(0, false, desktopReadObjects);
        if (input == IntPtr.Zero)
        {
            return true;
        }

        try
        {
            var name = new StringBuilder(256);
            return !GetUserObjectInformationW(input, objectName, name, name.Capacity * sizeof(char), out _)
                || !string.Equals(name.ToString(), "Default", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CloseDesktop(input);
        }
    }

    /// <summary>Whether a screensaver is running now - the closest queryable signal that the screen is dark.</summary>
    internal static bool ScreensaverRunning()
    {
        var running = 0;
        return SystemParametersInfo(SpiGetScreensaverRunning, 0, ref running, 0) && running != 0;
    }

    // STRWIN-0444 (S20-5): the last-input tick is read under the same gate as an injection and its record, so a poll
    // never sees the injected key before the guard knows it was synthetic.
    internal static RemotePowerInputSession StartPowerInputSession()
    {
        lock (MediaKeyGate)
        {
            return PowerInputGuard.StartSession(LastInputTime());
        }
    }

    internal static bool HasGenuinePowerInput(RemotePowerInputSession session)
    {
        lock (MediaKeyGate)
        {
            return session.HasGenuineInput(LastInputTime());
        }
    }

    /// <summary>Sends one media key of the transport control set (GSMTC); no elevation needed.</summary>
    internal static void SendMediaKey(byte key)
    {
        const int KeyEventKeyUp = 0x0002;
        lock (MediaKeyGate)
        {
            var beforeInput = LastInputTime();
            var beforeTick = unchecked((uint)GetTickCount64());
            keybd_event(key, 0, 0, IntPtr.Zero);
            keybd_event(key, 0, KeyEventKeyUp, IntPtr.Zero);
            var afterTick = unchecked((uint)GetTickCount64());
            var afterInput = LastInputTime();
            PowerInputGuard.RecordSynthetic(beforeInput, afterInput, beforeTick, afterTick);
        }
    }

    internal static byte MediaPlayPause => 0xB3;
    internal static byte MediaNext => 0xB0;
    internal static byte MediaPrevious => 0xB1;
    internal static byte MediaStop => 0xB2;

    /// <summary>Locks the workstation (rule 19: <c>LockWorkStation</c>).</summary>
    internal static bool Lock() => LockWorkStation();

    /// <summary>Turns every monitor off or on (rule 19: <c>SC_MONITORPOWER</c>).</summary>
    internal static bool SetMonitorPower(bool on)
    {
        // SC_MONITORPOWER: -1 on, 1 low power, 2 off. Posted, not sent: a program that hangs must not hold this one.
        return PostMessage((IntPtr)HwndBroadcast, WmSysCommand, (IntPtr)ScMonitorPower,
            (IntPtr)(on ? MonitorPowerOn : MonitorPowerOff));
    }


    /// <summary>
    /// Sets every physical monitor's brightness (VCP code 0x10) through DDC-CI - the contract's "where supported":
    /// a monitor whose driver refuses the code answers <c>failed</c> and nothing is set on it.
    /// </summary>
    internal static (bool Any, bool All) SetBrightness(int level)
    {
        var percent = (uint)Math.Clamp(level, 0, 100);
        var any = false;
        var all = true;
        var enumerated = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count))
            {
                all = false;
                return true;
            }

            if (count == 0)
            {
                return true;
            }

            var physical = new PhysicalMonitor[count];
            if (GetPhysicalMonitorsFromHMONITOR(monitor, count, physical))
            {
                foreach (var screen in physical)
                {
                    // The range is the monitor's own (0 to 100 on most), so the level is a share of what it reports.
                    var set = GetVCPFeatureAndVCPFeatureReply(screen.Handle, 0x10, out _, out _, out var maximum)
                        && maximum > 0 && SetVCPFeature(screen.Handle, 0x10, percent * maximum / 100);
                    any |= set;
                    all &= set;
                    DestroyPhysicalMonitor(screen.Handle);
                }
            }
            else
            {
                all = false;
            }

            return true;
        }, IntPtr.Zero);
        return (any, any && all && enumerated);
    }

    /// <summary>
    /// Suspends the machine (rule 22: <c>SetSuspendState(bForce = FALSE, bWakeupEventsDisabled = FALSE)</c>). True
    /// when the OS accepted the request; the machine suspends shortly after the call returns.
    /// </summary>
    internal static bool Suspend(bool hibernate) => SetSuspendState(hibernate, false, false);

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool IsPwrSuspendAllowed();

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool IsPwrHibernateAllowed();

    /// <summary>Rule 22: verify OS capability before suspending - refused here means <c>failed</c>, nothing suspends.</summary>
    internal static bool CanSuspend(bool hibernate) => hibernate ? IsPwrHibernateAllowed() : IsPwrSuspendAllowed();

    /// <summary>
    /// STRWIN-0382 (L3, <c>REMOTE-CONTROL</c> rule 22): places this process in the last application shutdown range
    /// (<c>0x100</c> to <c>0x1FF</c>) so Windows queries ordinary programs before it during restart or shutdown.
    /// </summary>
    internal static bool SetLateShutdownOrder() => SetProcessShutdownParameters(LateShutdownLevel, 0);

    /// <summary>
    /// Submits a strictly non-forced restart or shutdown (canon invariant 9): no <c>EWX_FORCE</c>, no
    /// <c>EWX_FORCEIFHUNG</c> - an application with unsaved work can still veto it.
    /// </summary>
    internal static bool RequestShutdown(bool restart)
    {
        const int EwxRestart = 0x00000002;
        const int EwxPowerOff = 0x00000008;
        SetLateShutdownOrder();
        return EnableShutdownPrivilege() && ExitWindowsEx(restart ? EwxRestart : EwxPowerOff, IntPtr.Zero);
    }

    /// <summary>
    /// Every account of the machine holds the shutdown privilege, but a program gets it switched off:
    /// <c>ExitWindowsEx</c> refuses until the program switches it on for itself.
    /// </summary>
    internal static bool EnableShutdownPrivilege()
    {
        const uint tokenAdjustPrivileges = 0x0020;
        const uint tokenQuery = 0x0008;
        const int sePrivilegeEnabled = 0x0002;
        if (!OpenProcessToken(GetCurrentProcess(), tokenAdjustPrivileges | tokenQuery, out var token))
        {
            return false;
        }

        try
        {
            if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out var luid))
            {
                return false;
            }

            var privilege = new TokenPrivilege { Count = 1, Luid = luid, Attributes = sePrivilegeEnabled };
            // The call succeeds even when the account holds no such privilege; the last error tells the two apart.
            return AdjustTokenPrivileges(token, false, ref privilege, 0, IntPtr.Zero, IntPtr.Zero)
                && Marshal.GetLastWin32Error() == 0;
        }
        finally
        {
            CloseHandle(token);
        }
    }
}

/// <summary>The Core Audio master endpoint (REMOTE-CONTROL rule 19: master volume and mute, no elevation).</summary>
internal static class AppDeviceVolume
{
    private const int ClsidEnumerator = 0;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorObject
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr client);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int classContext, IntPtr activationParameters,
            [MarshalAs(UnmanagedType.IUnknown)] out object instance);

        [PreserveSig]
        int OpenPropertyStore(int access, out IntPtr properties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetState(out int state);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig]
        int RegisterControlChangeCallback(IntPtr client);

        [PreserveSig]
        int UnregisterControlChangeCallback(IntPtr client);

        [PreserveSig]
        int GetChannelCount(out int channels);

        [PreserveSig]
        int SetMasterVolumeLevel(float level, IntPtr context);

        [PreserveSig]
        int SetMasterVolumeLevelScalar(float level, IntPtr context);

        [PreserveSig]
        int GetMasterVolumeLevel(out float level);

        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float level);

        [PreserveSig]
        int SetChannelVolumeLevel(int channel, float level, IntPtr context);

        [PreserveSig]
        int SetChannelVolumeLevelScalar(int channel, float level, IntPtr context);

        [PreserveSig]
        int GetChannelVolumeLevel(int channel, out float level);

        [PreserveSig]
        int GetChannelVolumeLevelScalar(int channel, out float level);

        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);

        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);

        [PreserveSig]
        int GetVolumeStepInfo(out int step, out int stepCount);

        [PreserveSig]
        int VolumeStepUp(IntPtr context);

        [PreserveSig]
        int VolumeStepDown(IntPtr context);

        [PreserveSig]
        int QueryHardwareSupport(out int support);

        [PreserveSig]
        int GetVolumeRange(out float minimum, out float maximum, out float increment);
    }

    private static IAudioEndpointVolume? Endpoint()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorObject();
        if (enumerator.GetDefaultAudioEndpoint(0, 0, out var device) != 0)
        {
            return null;
        }

        var iid = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        return device.Activate(ref iid, 1, IntPtr.Zero, out var instance) == 0 ? instance as IAudioEndpointVolume : null;
    }

    /// <summary>The master volume in percent (0 to 100) and its mute, or null when Core Audio answers nothing.</summary>
    internal static (int Level, bool Muted)? Master()
    {
        var endpoint = Endpoint();
        if (endpoint is null || endpoint.GetMasterVolumeLevelScalar(out var scalar) != 0
            || endpoint.GetMute(out var muted) != 0)
        {
            return null;
        }

        return ((int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100), muted);
    }

    /// <summary>Sets the master volume in percent, the mute, or a relative change; null when the OS refuses.</summary>
    internal static (int Level, bool Muted)? SetMaster(int? level, int? delta, bool? muted)
    {
        var endpoint = Endpoint();
        if (endpoint is null || endpoint.GetMasterVolumeLevelScalar(out var currentScalar) != 0
            || endpoint.GetMute(out _) != 0)
        {
            return null;
        }

        if (level.HasValue || delta.HasValue)
        {
            var current = (int)Math.Round(Math.Clamp(currentScalar, 0f, 1f) * 100);
            var wanted = Math.Clamp(level ?? (current + delta.GetValueOrDefault()), 0, 100);
            if (endpoint.SetMasterVolumeLevelScalar(wanted / 100f, IntPtr.Zero) != 0)
            {
                return null;
            }
        }

        if ((muted is { } wantMute && endpoint.SetMute(wantMute, IntPtr.Zero) != 0)
            || endpoint.GetMasterVolumeLevelScalar(out var setScalar) != 0 || endpoint.GetMute(out var setMute) != 0)
        {
            return null;
        }

        return ((int)Math.Round(Math.Clamp(setScalar, 0f, 1f) * 100), setMute);
    }
}
