#requires -Version 7.0
<#
.SYNOPSIS
  Outside-process measurement bench for STRWIN-0219 (StreamsPlayer dynamic audit).
.DESCRIPTION
  Provides native Win32 probing (SendMessageTimeout, GetGuiResources, GetClipboardSequenceNumber,
  GetExtendedTcpTable, SendInput), UI Automation key-latency probing, per-second process sampling,
  percentile and OLS 95%-CI slope analysis, isolated run-context management with mandatory recovery
  manifest & registry rollback, invalid-run evaluation, and version-stamped scene verdict emission.
#>

Set-StrictMode -Version Latest

$fileDoHelper = Join-Path $PSScriptRoot '../../scripts/FileDoCli.ps1'
if (Test-Path -LiteralPath $fileDoHelper -PathType Leaf) { . $fileDoHelper }

function Initialize-AuditNative {
    <#
    .SYNOPSIS
      Compiles the Win32 interop helper once per PowerShell session.
    #>
    if ('StreamsPlayerDynamicAudit.NativeMethods' -as [type]) { return }

    $code = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace StreamsPlayerDynamicAudit
{
    public sealed class WindowInfo
    {
        public IntPtr Hwnd { get; set; }
        public int ProcessId { get; set; }
        public string Title { get; set; } = string.Empty;
        public bool Visible { get; set; }
    }

    public sealed class TcpEndpointInfo
    {
        public string Protocol { get; set; } = string.Empty;
        public string LocalAddress { get; set; } = string.Empty;
        public int LocalPort { get; set; }
        public string RemoteAddress { get; set; } = string.Empty;
        public int RemotePort { get; set; }
        public uint State { get; set; }
    }

    public static class NativeMethods
    {
        public const uint WM_NULL = 0x0000;
        public const uint WM_CLOSE = 0x0010;
        public const uint SMTO_ABORTIFHUNG = 0x0002;
        public const uint GR_GDIOBJECTS = 0;
        public const uint GR_USEROBJECTS = 1;
        public const int AF_INET = 2;
        public const int AF_INET6 = 23;
        public const int TCP_TABLE_OWNER_PID_ALL = 5;
        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint KEYEVENTF_UNICODE = 0x0004;

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLengthW(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeoutW(
            IntPtr hWnd, uint Msg, UIntPtr wParam, IntPtr lParam,
            uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool PostMessageW(IntPtr hWnd, uint Msg, UIntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

        [DllImport("user32.dll")]
        public static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(
            IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int TableClass, uint Reserved);

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCPROW_OWNER_PID
        {
            public uint dwState;
            public uint dwLocalAddr;
            public uint dwLocalPort;
            public uint dwRemoteAddr;
            public uint dwRemotePort;
            public uint dwOwningPid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCP6ROW_OWNER_PID
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] ucLocalAddr;
            public uint dwLocalScopeId;
            public uint dwLocalPort;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] ucRemoteAddr;
            public uint dwRemoteScopeId;
            public uint dwRemotePort;
            public uint dwState;
            public uint dwOwningPid;
        }

        public static List<WindowInfo> GetTopLevelWindows(int processId)
        {
            var list = new List<WindowInfo>();
            EnumWindows((hwnd, _) =>
            {
                GetWindowThreadProcessId(hwnd, out uint pid);
                if ((int)pid != processId) return true;
                bool visible = IsWindowVisible(hwnd);
                int len = GetWindowTextLengthW(hwnd);
                var sb = new StringBuilder(len + 1);
                if (len > 0) GetWindowTextW(hwnd, sb, sb.Capacity);
                list.Add(new WindowInfo
                {
                    Hwnd = hwnd,
                    ProcessId = processId,
                    Title = sb.ToString(),
                    Visible = visible
                });
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static double PingWindowMs(IntPtr hwnd, uint timeoutMs, out bool hung, out int lastError)
        {
            var sw = Stopwatch.StartNew();
            IntPtr ok = SendMessageTimeoutW(
                hwnd, WM_NULL, UIntPtr.Zero, IntPtr.Zero,
                SMTO_ABORTIFHUNG, timeoutMs, out _);
            sw.Stop();
            lastError = ok == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            hung = ok == IntPtr.Zero;
            return sw.Elapsed.TotalMilliseconds;
        }

        public static bool SendUnicodeChar(char ch, out int lastError)
        {
            var inputs = new INPUT[2];
            inputs[0] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT { wVk = 0, wScan = ch, dwFlags = KEYEVENTF_UNICODE, time = 0, dwExtraInfo = IntPtr.Zero }
                }
            };
            inputs[1] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT { wVk = 0, wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP, time = 0, dwExtraInfo = IntPtr.Zero }
                }
            };
            uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
            lastError = sent == inputs.Length ? 0 : Marshal.GetLastWin32Error();
            return sent == inputs.Length;
        }

        private static int DecodePort(uint rawPort)
        {
            return (int)(((rawPort & 0xFF) << 8) | ((rawPort >> 8) & 0xFF));
        }

        public static List<TcpEndpointInfo> GetProcessTcpConnections(int processId)
        {
            var result = new List<TcpEndpointInfo>();
            CollectTcp4(processId, result);
            CollectTcp6(processId, result);
            return result;
        }

        private static void CollectTcp4(int processId, List<TcpEndpointInfo> target)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, true, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
            if (size <= 0) return;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buf, ref size, true, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0) != 0) return;
                int count = Marshal.ReadInt32(buf);
                IntPtr rowPtr = IntPtr.Add(buf, 4);
                int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr);
                    if ((int)row.dwOwningPid == processId)
                    {
                        target.Add(new TcpEndpointInfo
                        {
                            Protocol = "TCPv4",
                            LocalAddress = new IPAddress(row.dwLocalAddr).ToString(),
                            LocalPort = DecodePort(row.dwLocalPort),
                            RemoteAddress = new IPAddress(row.dwRemoteAddr).ToString(),
                            RemotePort = DecodePort(row.dwRemotePort),
                            State = row.dwState
                        });
                    }
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private static void CollectTcp6(int processId, List<TcpEndpointInfo> target)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, true, AF_INET6, TCP_TABLE_OWNER_PID_ALL, 0);
            if (size <= 0) return;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buf, ref size, true, AF_INET6, TCP_TABLE_OWNER_PID_ALL, 0) != 0) return;
                int count = Marshal.ReadInt32(buf);
                IntPtr rowPtr = IntPtr.Add(buf, 4);
                int rowSize = Marshal.SizeOf<MIB_TCP6ROW_OWNER_PID>();
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<MIB_TCP6ROW_OWNER_PID>(rowPtr);
                    if ((int)row.dwOwningPid == processId)
                    {
                        target.Add(new TcpEndpointInfo
                        {
                            Protocol = "TCPv6",
                            LocalAddress = new IPAddress(row.ucLocalAddr).ToString(),
                            LocalPort = DecodePort(row.dwLocalPort),
                            RemoteAddress = new IPAddress(row.ucRemoteAddr).ToString(),
                            RemotePort = DecodePort(row.dwRemotePort),
                            State = row.dwState
                        });
                    }
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }
}
'@

    Add-Type -TypeDefinition $code -Language CSharp -ErrorAction Stop
}

function Get-AuditTopLevelWindows {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [int] $ProcessId,
        [switch] $IncludeHidden
    )
    Initialize-AuditNative
    $all = @([StreamsPlayerDynamicAudit.NativeMethods]::GetTopLevelWindows($ProcessId))
    if ($IncludeHidden) { return $all }
    return @($all | Where-Object { $_.Visible })
}

function Get-AuditPercentiles {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [AllowEmptyCollection()] [double[]] $Values)

    $arr = @($Values | Sort-Object)
    $n = $arr.Count
    if ($n -eq 0) {
        return [pscustomobject]@{ count = 0; min = 0.0; p50 = 0.0; p95 = 0.0; p99 = 0.0; max = 0.0; mean = 0.0 }
    }
    $sum = 0.0
    foreach ($v in $arr) { $sum += $v }
    $rank = {
        param([double] $q)
        $idx = [int][Math]::Ceiling($q * $n) - 1
        if ($idx -lt 0) { $idx = 0 }
        if ($idx -ge $n) { $idx = $n - 1 }
        [Math]::Round([double]$arr[$idx], 3)
    }
    return [pscustomobject]@{
        count = $n
        min   = [Math]::Round([double]$arr[0], 3)
        p50   = (& $rank 0.50)
        p95   = (& $rank 0.95)
        p99   = (& $rank 0.99)
        max   = [Math]::Round([double]$arr[$n - 1], 3)
        mean  = [Math]::Round($sum / $n, 3)
    }
}

function Invoke-AuditUiPing {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [int] $ProcessId,
        [int] $Samples = 10,
        [int] $IntervalMs = 20,
        [uint32] $TimeoutMs = 200
    )
    Initialize-AuditNative
    $windows = @(Get-AuditTopLevelWindows -ProcessId $ProcessId)
    if ($windows.Count -eq 0) {
        return [pscustomobject]@{
            ok          = $false
            windowCount = 0
            hungCount   = 0
            samples     = @()
            percentiles = Get-AuditPercentiles -Values @()
            reason      = "No visible top-level windows for PID $ProcessId"
        }
    }

    $latencies = [System.Collections.Generic.List[double]]::new()
    $records = [System.Collections.Generic.List[object]]::new()
    $hungCount = 0

    for ($i = 0; $i -lt $Samples; $i++) {
        foreach ($w in $windows) {
            $hung = $false
            $err = 0
            $ms = [StreamsPlayerDynamicAudit.NativeMethods]::PingWindowMs($w.Hwnd, $TimeoutMs, [ref]$hung, [ref]$err)
            if ($hung) { $hungCount++ }
            $latencies.Add($ms)
            $records.Add([pscustomobject]@{
                sample    = $i
                hwnd      = "0x$($w.Hwnd.ToString('X'))"
                title     = $w.Title
                latencyMs = [Math]::Round($ms, 3)
                hung      = $hung
                lastError = $err
            })
        }
        if ($IntervalMs -gt 0 -and $i -lt ($Samples - 1)) {
            Start-Sleep -Milliseconds $IntervalMs
        }
    }

    return [pscustomobject]@{
        ok          = ($hungCount -eq 0)
        windowCount = $windows.Count
        hungCount   = $hungCount
        samples     = $records.ToArray()
        percentiles = Get-AuditPercentiles -Values $latencies.ToArray()
        reason      = if ($hungCount -gt 0) { "Detected $hungCount hung-window probe(s)" } else { 'ok' }
    }
}

function Invoke-AuditKeyProbe {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [int] $ProcessId,
        [Parameter(Mandatory)] [string] $ControlAutomationId,
        [string] $WindowTitlePattern = '',
        [char] $KeyChar = 'x',
        [int] $TimeoutMs = 500
    )
    Initialize-AuditNative
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

    $windows = @(Get-AuditTopLevelWindows -ProcessId $ProcessId)
    if ($WindowTitlePattern) {
        $filtered = @($windows | Where-Object { $_.Title -match $WindowTitlePattern })
        if ($filtered.Count -gt 0) { $windows = $filtered }
    }
    if ($windows.Count -eq 0) {
        return [pscustomobject]@{
            ok                    = $false
            interactiveForeground = $false
            elapsedMs             = 0.0
            before                = ''
            after                 = ''
            reason                = "No visible top-level windows for PID $ProcessId"
        }
    }

    $condId = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
        $ControlAutomationId)
    $condName = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $ControlAutomationId)

    $target = $null
    $targetWindow = $null
    foreach ($w in $windows) {
        try {
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($w.Hwnd)
            $found = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condId)
            if ($null -eq $found) {
                $found = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condName)
            }
            if ($null -ne $found) {
                $target = $found
                $targetWindow = $w
                break
            }
        } catch { continue }
    }

    if ($null -eq $target) {
        $titles = ($windows | ForEach-Object { "'$($_.Title)'" }) -join ', '
        return [pscustomobject]@{
            ok                    = $false
            interactiveForeground = $false
            elapsedMs             = 0.0
            before                = ''
            after                 = ''
            reason                = "Control AutomationId '$ControlAutomationId' not found under PID $ProcessId (windows: $titles)"
        }
    }

    $readText = {
        param($el)
        $vp = $null
        if ($el.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$vp)) {
            return [string]$vp.Current.Value
        }
        return [string]$el.Current.Name
    }

    $before = & $readText $target
    [void][StreamsPlayerDynamicAudit.NativeMethods]::SetForegroundWindow($targetWindow.Hwnd)
    Start-Sleep -Milliseconds 30
    $fg = [StreamsPlayerDynamicAudit.NativeMethods]::GetForegroundWindow()
    if ($fg -ne $targetWindow.Hwnd) {
        return [pscustomobject]@{
            ok                    = $false
            interactiveForeground = $false
            elapsedMs             = 0.0
            before                = $before
            after                 = $before
            reason                = "Desktop session did not grant foreground focus to '$($targetWindow.Title)'"
        }
    }

    try { $target.SetFocus() } catch {
        return [pscustomobject]@{
            ok                    = $false
            interactiveForeground = $false
            elapsedMs             = 0.0
            before                = $before
            after                 = $before
            reason                = "Target control SetFocus failed: $($_.Exception.Message)"
        }
    }
    Start-Sleep -Milliseconds 15

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $err = 0
    $sent = [StreamsPlayerDynamicAudit.NativeMethods]::SendUnicodeChar($KeyChar, [ref]$err)
    if (-not $sent) {
        $sw.Stop()
        return [pscustomobject]@{
            ok                    = $false
            interactiveForeground = $true
            elapsedMs             = [Math]::Round($sw.Elapsed.TotalMilliseconds, 3)
            before                = $before
            after                 = $before
            reason                = "SendInput failed with Win32 error $err"
        }
    }

    $after = $before
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $after = & $readText $target
        if ($after -cne $before) {
            $sw.Stop()
            return [pscustomobject]@{
                ok                    = $true
                interactiveForeground = $true
                elapsedMs             = [Math]::Round($sw.Elapsed.TotalMilliseconds, 3)
                before                = $before
                after                 = $after
                reason                = 'ok'
            }
        }
        Start-Sleep -Milliseconds 5
    }

    $sw.Stop()
    return [pscustomobject]@{
        ok                    = $false
        interactiveForeground = $true
        elapsedMs             = [Math]::Round($sw.Elapsed.TotalMilliseconds, 3)
        before                = $before
        after                 = $after
        reason                = "Timed out after $TimeoutMs ms waiting for UIA value change"
    }
}

function Get-AuditManagedHeapBytes {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [int] $ProcessId)
    # Best-effort .NET CLR Memory counter without modifying the target process.
    try {
        $cat = [System.Diagnostics.PerformanceCounterCategory]::new('.NET CLR Memory')
        foreach ($inst in $cat.GetInstanceNames()) {
            try {
                $pidCounter = [System.Diagnostics.PerformanceCounter]::new('.NET CLR Memory', 'Process ID', $inst, $true)
                try {
                    if ([int]$pidCounter.RawValue -eq $ProcessId) {
                        $heapCounter = [System.Diagnostics.PerformanceCounter]::new('.NET CLR Memory', '# Bytes in all Heaps', $inst, $true)
                        try {
                            return [pscustomobject]@{ bytes = [int64]$heapCounter.RawValue; source = 'clr-perfcounter' }
                        } finally { $heapCounter.Dispose() }
                    }
                } finally { $pidCounter.Dispose() }
            } catch { continue }
        }
    } catch { }
    return [pscustomobject]@{ bytes = $null; source = 'unavailable' }
}

function Get-AuditProcessSample {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [int] $ProcessId,
        [string] $DataDirectory = '',
        [switch] $IncludeManagedHeap
    )
    Initialize-AuditNative
    $proc = Get-Process -Id $ProcessId -ErrorAction Stop
    $proc.Refresh()

    $gdi = [int][StreamsPlayerDynamicAudit.NativeMethods]::GetGuiResources($proc.Handle, [StreamsPlayerDynamicAudit.NativeMethods]::GR_GDIOBJECTS)
    $user = [int][StreamsPlayerDynamicAudit.NativeMethods]::GetGuiResources($proc.Handle, [StreamsPlayerDynamicAudit.NativeMethods]::GR_USEROBJECTS)
    $clipSeq = [int64][StreamsPlayerDynamicAudit.NativeMethods]::GetClipboardSequenceNumber()
    $wins = @(Get-AuditTopLevelWindows -ProcessId $ProcessId)
    $tcps = @([StreamsPlayerDynamicAudit.NativeMethods]::GetProcessTcpConnections($ProcessId))

    $fileCount = 0
    $dirBytes = [int64]0
    $currentLogBytes = [int64]0
    $sessionLogCount = 0
    $sessionLogBytes = [int64]0
    if ($DataDirectory -and (Test-Path -LiteralPath $DataDirectory -PathType Container)) {
        $files = @(Get-ChildItem -LiteralPath $DataDirectory -Recurse -File -ErrorAction SilentlyContinue)
        $fileCount = $files.Count
        foreach ($f in $files) { $dirBytes += $f.Length }
        $cur = Join-Path $DataDirectory 'Current.log'
        if (Test-Path -LiteralPath $cur -PathType Leaf) {
            $currentLogBytes = (Get-Item -LiteralPath $cur).Length
        }
        $sLogs = @(Get-ChildItem -LiteralPath $DataDirectory -Filter 'Session-*.log' -File -ErrorAction SilentlyContinue)
        $sessionLogCount = $sLogs.Count
        foreach ($s in $sLogs) { $sessionLogBytes += $s.Length }
    }

    $heap = if ($IncludeManagedHeap) { Get-AuditManagedHeapBytes -ProcessId $ProcessId } else { [pscustomobject]@{ bytes = $null; source = 'skipped' } }

    return [pscustomobject]@{
        timestampUtc        = [DateTimeOffset]::UtcNow.ToString('o')
        processId           = $ProcessId
        gdiObjects          = $gdi
        userObjects         = $user
        handleCount         = [int]$proc.HandleCount
        threadCount         = [int]$proc.Threads.Count
        privateBytes        = [int64]$proc.PrivateMemorySize64
        workingSetBytes     = [int64]$proc.WorkingSet64
        managedHeapBytes    = $heap.bytes
        managedHeapSource   = $heap.source
        topLevelWindowCount = $wins.Count
        clipboardSequence   = $clipSeq
        dataFolderFileCount = $fileCount
        dataFolderBytes     = $dirBytes
        currentLogBytes     = $currentLogBytes
        sessionLogCount     = $sessionLogCount
        sessionLogBytes     = $sessionLogBytes
        tcpConnectionCount  = $tcps.Count
        tcpConnections      = $tcps
    }
}

function Get-StudentTCritical95 {
    param([Parameter(Mandatory)] [int] $DegreesOfFreedom)
    if ($DegreesOfFreedom -le 0) { return 12.706 }
    if ($DegreesOfFreedom -gt 120) { return 1.960 }
    $pairs = @(
        @(1, 12.706), @(2, 4.303), @(3, 3.182), @(4, 2.776), @(5, 2.571),
        @(6, 2.447), @(7, 2.365), @(8, 2.306), @(9, 2.262), @(10, 2.228),
        @(12, 2.179), @(15, 2.131), @(20, 2.086), @(25, 2.060), @(28, 2.048),
        @(30, 2.042), @(40, 2.021), @(60, 2.000), @(120, 1.980)
    )
    for ($i = 0; $i -lt $pairs.Count; $i++) {
        $k = [int]$pairs[$i][0]
        $v = [double]$pairs[$i][1]
        if ($DegreesOfFreedom -eq $k) { return $v }
        if ($DegreesOfFreedom -lt $k -and $i -gt 0) {
            $k0 = [int]$pairs[$i - 1][0]
            $v0 = [double]$pairs[$i - 1][1]
            return ($v0 + ($v - $v0) * (($DegreesOfFreedom - $k0) / [double]($k - $k0)))
        }
    }
    return 1.980
}

function Get-AuditOlsSlope {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [double[]] $Values,
        [double] $FlatUpperTolerance = 0.2,
        [double] $PlateauBandRatio = 0.05,
        [int] $MinSamples = 30
    )

    $n = $Values.Count
    if ($n -lt 3) {
        return [pscustomobject]@{
            n          = $n
            slope      = 0.0
            intercept  = 0.0
            stdError   = 0.0
            ciLower95  = 0.0
            ciUpper95  = 0.0
            verdict    = 'inconclusive'
            reason     = 'Need at least 3 samples for OLS'
        }
    }

    $sumX = 0.0
    $sumY = 0.0
    for ($i = 0; $i -lt $n; $i++) {
        $sumX += $i
        $sumY += $Values[$i]
    }
    $meanX = $sumX / $n
    $meanY = $sumY / $n

    $sxx = 0.0
    $sxy = 0.0
    for ($i = 0; $i -lt $n; $i++) {
        $dx = $i - $meanX
        $dy = $Values[$i] - $meanY
        $sxx += $dx * $dx
        $sxy += $dx * $dy
    }

    $slope = if ($sxx -gt 0) { $sxy / $sxx } else { 0.0 }
    $intercept = $meanY - $slope * $meanX

    $sse = 0.0
    for ($i = 0; $i -lt $n; $i++) {
        $pred = $intercept + $slope * $i
        $res = $Values[$i] - $pred
        $sse += $res * $res
    }
    $df = $n - 2
    $mse = $sse / $df
    $se = if ($sxx -gt 0) { [Math]::Sqrt($mse / $sxx) } else { 0.0 }
    $tCrit = Get-StudentTCritical95 -DegreesOfFreedom $df
    $margin = $tCrit * $se
    $ciLow = $slope - $margin
    $ciHigh = $slope + $margin

    # Check tail plateau stability on the second half of samples.
    $tailStart = [int][Math]::Floor($n / 2.0)
    $tail = @($Values[$tailStart..($n - 1)])
    $tailStats = Get-AuditPercentiles -Values $tail
    $tailSpan = $tailStats.max - $tailStats.min
    $tailScale = [Math]::Max(1.0, [Math]::Abs($tailStats.mean))
    $tailBandRatio = $tailSpan / $tailScale

    $verdict = 'inconclusive'
    if ($ciLow -gt $FlatUpperTolerance) {
        $verdict = 'growing'
    }
    elseif ($n -ge $MinSamples -and $ciHigh -le $FlatUpperTolerance -and $ciLow -ge (-1.0 * [Math]::Max(0.2, $FlatUpperTolerance))) {
        $verdict = 'flat'
    }
    elseif ($n -ge $MinSamples -and $ciHigh -le $FlatUpperTolerance -and $tailBandRatio -le $PlateauBandRatio) {
        $verdict = 'bounded'
    }

    return [pscustomobject]@{
        n             = $n
        slope         = [Math]::Round($slope, 6)
        intercept     = [Math]::Round($intercept, 4)
        stdError      = [Math]::Round($se, 6)
        ciLower95     = [Math]::Round($ciLow, 6)
        ciUpper95     = [Math]::Round($ciHigh, 6)
        tailMin       = $tailStats.min
        tailMax       = $tailStats.max
        tailMean      = $tailStats.mean
        tailBandRatio = [Math]::Round($tailBandRatio, 6)
        verdict       = $verdict
    }
}

function Get-RegistryRangeSnapshot {
    param([string[]] $RegistryPaths)
    $snap = [ordered]@{}
    foreach ($rp in $RegistryPaths) {
        if (-not (Test-Path -LiteralPath $rp)) {
            $snap[$rp] = [pscustomobject]@{ exists = $false; values = @{} }
            continue
        }
        $item = Get-Item -LiteralPath $rp
        $vals = [ordered]@{}
        foreach ($name in $item.GetValueNames()) {
            $vals[$name] = [pscustomobject]@{
                kind  = [string]$item.GetValueKind($name)
                value = $item.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
            }
        }
        $snap[$rp] = [pscustomobject]@{ exists = $true; values = $vals }
    }
    return $snap
}

function Get-OwnerProfileWitness {
    <#
    .SYNOPSIS
      Read-only integrity witness of the owner's %LOCALAPPDATA%\StreamsPlayer profile. Never mutates anything there.
    #>
    $folder = Join-Path $env:LOCALAPPDATA 'StreamsPlayer'
    if (-not (Test-Path -LiteralPath $folder -PathType Container)) {
        return [pscustomobject]@{ exists = $false; folder = $folder; catalogStateSha256 = $null; catalogStateBytes = $null; sessionLogs = @() }
    }
    $catPath = Join-Path $folder 'catalog-state.json'
    $catHash = $null
    $catBytes = $null
    if (Test-Path -LiteralPath $catPath -PathType Leaf) {
        $catHash = if (Get-Command Get-FileDoSha256 -ErrorAction SilentlyContinue) {
            Get-FileDoSha256 -Path $catPath -Upper
        } else {
            (Get-FileHash -LiteralPath $catPath -Algorithm SHA256).Hash
        }
        $catBytes = (Get-Item -LiteralPath $catPath).Length
    }
    $sLogs = @(Get-ChildItem -LiteralPath $folder -Filter 'Session-*.log' -File -ErrorAction SilentlyContinue |
        Sort-Object Name | ForEach-Object { "$($_.Name):$($_.Length)" })
    return [pscustomobject]@{
        exists             = $true
        folder             = $folder
        catalogStateSha256 = $catHash
        catalogStateBytes  = $catBytes
        sessionLogs        = $sLogs
    }
}

function New-AuditRunContext {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $RepoRoot,
        [Parameter(Mandatory)] [string] $RunId,
        [ValidateSet('portable', 'msix', 'control')] [string] $TargetKind = 'portable'
    )

    $base = Join-Path $RepoRoot 'temp\STRWIN-0219'
    $profileDir = Join-Path $base "profile\$RunId"
    $scratchDir = Join-Path $base "scratch\$RunId"
    $runDir = Join-Path $base "runs\$RunId"

    foreach ($dir in @($profileDir, $scratchDir, $runDir)) {
        if (Test-Path -LiteralPath $dir) {
            if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
                Remove-FileDoItem -Path $dir -Permanent
            } else {
                Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction Stop
            }
        }
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }

    $regRanges = @('HKCU:\Software\StreamsPlayer', 'HKCU:\Software\Classes\streamsplayer')
    $regBackupPath = Join-Path $runDir 'backup-registry.json'
    $regSnapshot = Get-RegistryRangeSnapshot -RegistryPaths $regRanges
    $regSnapshot | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $regBackupPath -Encoding utf8NoBOM

    $witnessPath = Join-Path $runDir 'owner-profile-witness.json'
    $witness = Get-OwnerProfileWitness
    $witness | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $witnessPath -Encoding utf8NoBOM

    $manifestId = "manifest-$RunId"
    $manifestPath = Join-Path $runDir 'recovery-manifest.json'
    $manifest = [ordered]@{
        manifestId       = $manifestId
        runId            = $RunId
        targetKind       = $TargetKind
        createdUtc       = [DateTimeOffset]::UtcNow.ToString('o')
        surfaces         = [ordered]@{
            profileDirectory = $profileDir
            scratchDirectory = $scratchDir
            registryRanges   = $regRanges
            ownerProfileReadOnlyWitness = $witness.folder
        }
        backups          = [ordered]@{
            registrySnapshotPath = $regBackupPath
            ownerWitnessPath     = $witnessPath
        }
        rollbackCommands = @(
            "Restore HKCU registry ranges from $regBackupPath",
            "Remove isolated profile $profileDir and scratch $scratchDir"
        )
    }
    $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $manifestPath -Encoding utf8NoBOM

    return [pscustomobject]@{
        manifestId       = $manifestId
        manifestPath     = $manifestPath
        runId            = $RunId
        targetKind       = $TargetKind
        profileDirectory = $profileDir
        scratchDirectory = $scratchDir
        runDirectory     = $runDir
        registryBackup   = $regBackupPath
        registryRanges   = $regRanges
        ownerWitness     = $witness
    }
}

function Assert-AuditRecoveryManifest {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $ManifestPath)

    if ([string]::IsNullOrWhiteSpace($ManifestPath) -or -not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        return [pscustomobject]@{ ok = $false; exitCode = 2; reason = "Recovery manifest missing or unreadable: $ManifestPath" }
    }
    try {
        $doc = Get-Content -LiteralPath $ManifestPath -Raw -Encoding utf8 | ConvertFrom-Json -ErrorAction Stop
        if ([string]::IsNullOrWhiteSpace([string]$doc.manifestId)) {
            return [pscustomobject]@{ ok = $false; exitCode = 2; reason = 'Recovery manifest lacks manifestId' }
        }
        foreach ($prop in @('registrySnapshotPath', 'ownerWitnessPath')) {
            $b = [string]$doc.backups.$prop
            if ([string]::IsNullOrWhiteSpace($b) -or -not (Test-Path -LiteralPath $b -PathType Leaf)) {
                return [pscustomobject]@{ ok = $false; exitCode = 2; reason = "Backup artifact missing ($prop): $b" }
            }
        }
        return [pscustomobject]@{ ok = $true; exitCode = 0; manifestId = [string]$doc.manifestId; reason = 'ok' }
    }
    catch {
        return [pscustomobject]@{ ok = $false; exitCode = 2; reason = "Invalid recovery manifest JSON: $($_.Exception.Message)" }
    }
}

function Close-AuditRunContext {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] $Context,
        [int] $TargetPid = 0,
        [switch] $KeepArtifacts
    )

    if ($TargetPid -gt 0) {
        $p = Get-Process -Id $TargetPid -ErrorAction SilentlyContinue
        if ($null -ne $p -and -not $p.HasExited) {
            try { $p.Kill($true); $p.WaitForExit(3000) | Out-Null } catch { }
        }
    }

    # Diff and rollback registry ranges against snapshot.
    $deltas = [System.Collections.Generic.List[string]]::new()
    if (Test-Path -LiteralPath $Context.registryBackup -PathType Leaf) {
        $before = Get-Content -LiteralPath $Context.registryBackup -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
        $after = Get-RegistryRangeSnapshot -RegistryPaths $Context.registryRanges
        foreach ($rp in $Context.registryRanges) {
            $b = $before[$rp]
            $a = $after[$rp]
            if (-not $b.exists -and $a.exists) {
                $deltas.Add("Added registry key: $rp")
                Remove-Item -LiteralPath $rp -Recurse -Force -ErrorAction SilentlyContinue
            }
            elseif ($b.exists -and $a.exists) {
                foreach ($k in $a.values.Keys) {
                    if (-not $b.values.ContainsKey($k)) {
                        $deltas.Add("Added registry value: $rp\$k")
                        Remove-ItemProperty -LiteralPath $rp -Name $k -Force -ErrorAction SilentlyContinue
                    }
                    else {
                        $bv = [string]($b.values[$k].value)
                        $av = [string]($a.values[$k].value)
                        if ($bv -cne $av) {
                            $deltas.Add("Modified registry value: $rp\$k")
                            Set-ItemProperty -LiteralPath $rp -Name $k -Value $b.values[$k].value -ErrorAction SilentlyContinue
                        }
                    }
                }
            }
        }
    }

    # Verify owner profile witness stayed untouched.
    $witnessAfter = Get-OwnerProfileWitness
    $ownerIntact = $true
    $ownerReason = 'ok'
    if ($Context.ownerWitness.exists) {
        if (-not $witnessAfter.exists) {
            $ownerIntact = $false
            $ownerReason = 'Owner %LOCALAPPDATA%\StreamsPlayer folder disappeared'
        }
        elseif ($Context.ownerWitness.catalogStateSha256 -cne $witnessAfter.catalogStateSha256) {
            $ownerIntact = $false
            $ownerReason = 'Owner catalog-state.json SHA-256 changed'
        }
        elseif ((@($Context.ownerWitness.sessionLogs) -join '|') -cne (@($witnessAfter.sessionLogs) -join '|')) {
            $ownerIntact = $false
            $ownerReason = 'Owner Session-*.log list changed'
        }
    }

    if (-not $KeepArtifacts) {
        foreach ($dir in @($Context.profileDirectory, $Context.scratchDirectory)) {
            if (Test-Path -LiteralPath $dir) {
                if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
                    Remove-FileDoItem -Path $dir -Permanent -IgnoreErrors
                } else {
                    Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
                }
            }
        }
    }

    return [pscustomobject]@{
        registryDeltaCount = $deltas.Count
        registryDeltas     = $deltas.ToArray()
        ownerProfileIntact = $ownerIntact
        ownerProfileReason = $ownerReason
    }
}

function Test-AuditRunValidity {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] $ControlBand,
        [double[]] $SampleIntervalsMs = @(),
        [double] $TargetIntervalMs = 1000.0,
        [double] $MaxGapRatio = 0.10,
        [double] $MeasuredEffectMs = [double]::NaN,
        [double] $BudgetMs = [double]::NaN,
        [int] $PriorInvalidCount = 0
    )

    $gapCount = 0
    $maxGapThreshold = $TargetIntervalMs * 1.75
    foreach ($dt in $SampleIntervalsMs) {
        if ($dt -gt $maxGapThreshold) { $gapCount++ }
    }
    $gapRatio = if ($SampleIntervalsMs.Count -gt 0) { $gapCount / [double]$SampleIntervalsMs.Count } else { 0.0 }

    $ctrlP99 = [double]$ControlBand.pingPercentiles.p99
    if (-not [double]::IsNaN($BudgetMs) -and $ctrlP99 -gt $BudgetMs) {
        $nextInvalid = $PriorInvalidCount + 1
        return [pscustomobject]@{
            status  = if ($nextInvalid -ge 2) { 'CannotVerifyBenchMachine' } else { 'Invalid' }
            exitCode = 2
            gapRatio = [Math]::Round($gapRatio, 4)
            reason   = "Control p99 ($ctrlP99 ms) already exceeds budget ($BudgetMs ms)"
        }
    }

    if ($gapRatio -gt $MaxGapRatio) {
        $nextInvalid = $PriorInvalidCount + 1
        return [pscustomobject]@{
            status   = if ($nextInvalid -ge 2) { 'CannotVerifyBenchMachine' } else { 'Invalid' }
            exitCode = 2
            gapRatio = [Math]::Round($gapRatio, 4)
            reason   = "Sampler starvation gap ratio $([Math]::Round($gapRatio * 100, 1))% > $([Math]::Round($MaxGapRatio * 100, 1))%"
        }
    }

    if (-not [double]::IsNaN($MeasuredEffectMs) -and $MeasuredEffectMs -le [double]$ControlBand.pingPercentiles.max) {
        return [pscustomobject]@{
            status   = 'CannotVerifyBelowNoise'
            exitCode = 2
            gapRatio = [Math]::Round($gapRatio, 4)
            reason   = "Measured effect ($MeasuredEffectMs ms) lies inside control band max ($($ControlBand.pingPercentiles.max) ms)"
        }
    }

    return [pscustomobject]@{
        status   = 'Valid'
        exitCode = 0
        gapRatio = [Math]::Round($gapRatio, 4)
        reason   = 'ok'
    }
}

function Write-AuditSceneVerdict {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $OutDirectory,
        [Parameter(Mandatory)] [string] $SceneId,
        [Parameter(Mandatory)] [string] $BinaryVersion,
        [Parameter(Mandatory)] [string] $ManifestId,
        [Parameter(Mandatory)] [string] $ControlBandId,
        [Parameter(Mandatory)] [ValidateSet('PASS', 'FAIL', 'CANNOT VERIFY')] [string] $Verdict,
        [Parameter(Mandatory)] [string] $Expected,
        [Parameter(Mandatory)] [string] $Actual,
        $InstrumentSeries = $null
    )

    if (-not (Test-Path -LiteralPath $OutDirectory -PathType Container)) {
        New-Item -ItemType Directory -Path $OutDirectory -Force | Out-Null
    }
    $exitCode = switch ($Verdict) {
        'PASS' { 0 }
        'FAIL' { 1 }
        default { 2 }
    }
    $payload = [ordered]@{
        sceneId          = $SceneId
        timestampUtc     = [DateTimeOffset]::UtcNow.ToString('o')
        binaryVersion    = $BinaryVersion
        manifestId       = $ManifestId
        controlBandId    = $ControlBandId
        verdict          = $Verdict
        exitCode         = $exitCode
        expected         = $Expected
        actual           = $Actual
        instrumentSeries = $InstrumentSeries
    }
    $path = Join-Path $OutDirectory "$SceneId.verdict.json"
    $payload | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $path -Encoding utf8NoBOM
    return [pscustomobject]@{ path = $path; exitCode = $exitCode; verdict = $Verdict }
}

Export-ModuleMember -Function @(
    'Initialize-AuditNative',
    'Get-AuditTopLevelWindows',
    'Get-AuditPercentiles',
    'Invoke-AuditUiPing',
    'Invoke-AuditKeyProbe',
    'Get-AuditManagedHeapBytes',
    'Get-AuditProcessSample',
    'Get-AuditOlsSlope',
    'Get-OwnerProfileWitness',
    'New-AuditRunContext',
    'Assert-AuditRecoveryManifest',
    'Close-AuditRunContext',
    'Test-AuditRunValidity',
    'Write-AuditSceneVerdict'
)
