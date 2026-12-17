#requires -Version 7.0
<#
.SYNOPSIS
    Locale-resilient UI Automation driver, profile isolation, screenshot, tray, and crash-log helpers
    for tools/stage-walk.

.DESCRIPTION
    Dot-sourced by Invoke-StageWalk.ps1 and scenario scripts. Prefers AutomationId selectors and
    falls back to bilingual EN/RU patterns so scenarios run identically on Russian STAGING and
    English Windows desktops without touching %LOCALAPPDATA%\StreamsPlayer.
#>

function Initialize-StageWalkUiRuntime {
    [CmdletBinding()]
    param()

    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing

    if (-not ('StageWalkNative' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public sealed class StageWalkWin32Control {
    public IntPtr Hwnd;
    public int ControlId;
    public string ClassName;
    public string Text;
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

public static class StageWalkNative {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    public delegate bool EnumChildProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr hDlg, int nIDDlgItem);
    [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr hwndCtl);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, string lParam);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out RECT r, int size);

    public static StageWalkWin32Control[] FindChildControls(IntPtr parentHwnd) {
        var list = new List<StageWalkWin32Control>();
        if (parentHwnd == IntPtr.Zero || !IsWindow(parentHwnd)) return list.ToArray();
        EnumChildWindows(parentHwnd, (hwnd, _) => {
            if (!IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd)) return true;
            var cls = new StringBuilder(128);
            GetClassName(hwnd, cls, cls.Capacity);
            var txt = new StringBuilder(256);
            GetWindowText(hwnd, txt, txt.Capacity);
            RECT r;
            if (!GetWindowRect(hwnd, out r)) return true;
            list.Add(new StageWalkWin32Control {
                Hwnd = hwnd,
                ControlId = GetDlgCtrlID(hwnd),
                ClassName = cls.ToString(),
                Text = txt.ToString().Replace("&", string.Empty).Trim(),
                Left = r.Left,
                Top = r.Top,
                Right = r.Right,
                Bottom = r.Bottom
            });
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
}
'@
    }
    [void][StageWalkNative]::SetProcessDPIAware()
}

function Set-StageProfile {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $ProfilesRoot,
        [string] $Name = 'p1'
    )

    $dir = Join-Path $ProfilesRoot $Name
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $env:STREAMSPLAYER_DATA_DIRECTORY = $dir
    return $dir
}

function Stop-StageApp {
    [CmdletBinding()]
    param([int] $WaitMs = 800)

    Get-Process -Name 'StreamsPlayer' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    if ($WaitMs -gt 0) { Start-Sleep -Milliseconds $WaitMs }
}

function Get-StageAppWindows {
    [CmdletBinding()]
    param()

    $ae = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]
    $list = [System.Collections.Generic.List[object]]::new()
    foreach ($p in @(Get-Process -Name 'StreamsPlayer' -ErrorAction SilentlyContinue)) {
        try {
            $cond = [System.Windows.Automation.PropertyCondition]::new($ae::ProcessIdProperty, $p.Id)
            foreach ($w in $ae::RootElement.FindAll($scope::Children, $cond)) {
                $list.Add($w)
            }
        }
        catch { }
    }
    return @($list)
}

function Start-StageApp {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $AppExe,
        [Parameter(Mandatory)] [string] $ProfilesRoot,
        [string] $ProfileName = 'p1',
        [string[]] $Arguments = @(),
        [int] $TimeoutSec = 60,
        [int] $SettleMs = 2500
    )

    if (-not (Test-Path -LiteralPath $AppExe -PathType Leaf)) {
        throw "StreamsPlayer executable not found: $AppExe"
    }
    [void](Set-StageProfile -ProfilesRoot $ProfilesRoot -Name $ProfileName)

    if ($Arguments.Count -gt 0) {
        Start-Process -FilePath $AppExe -ArgumentList $Arguments | Out-Null
    }
    else {
        Start-Process -FilePath $AppExe | Out-Null
    }

    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 400
        if (@(Get-StageAppWindows).Count -gt 0) {
            if ($SettleMs -gt 0) { Start-Sleep -Milliseconds $SettleMs }
            return @(Get-StageAppWindows)
        }
    }
    throw "No StreamsPlayer window appeared within $TimeoutSec s."
}

function Format-StageElement {
    param($Element)
    if ($null -eq $Element) { return '<null>' }
    try {
        $c = $Element.Current
        $t = $c.ControlType.ProgrammaticName -replace '^ControlType\.', ''
        $s = "$t '$($c.Name)'"
        if ($c.AutomationId) { $s += " #$($c.AutomationId)" }
        if (-not $c.IsEnabled) { $s += ' [disabled]' }
        return $s
    }
    catch {
        return '<stale>'
    }
}

function Find-StageElement {
    [CmdletBinding()]
    param(
        [string] $Id = '',
        [string] $Name = '',
        [string] $Type = '',
        $Root = $null,
        [int] $TimeoutSec = 8,
        [switch] $IncludeOffscreen
    )

    $scope = [System.Windows.Automation.TreeScope]
    $trueCond = [System.Windows.Automation.Condition]::TrueCondition
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    do {
        $roots = if ($null -ne $Root) { @($Root) } else { @(Get-StageAppWindows) }
        foreach ($r in $roots) {
            try {
                foreach ($e in $r.FindAll($scope::Subtree, $trueCond)) {
                    try {
                        $c = $e.Current
                        if ($Id -and $c.AutomationId -ne $Id) { continue }
                        if ($Name -and $c.Name -notmatch $Name) { continue }
                        if ($Type -and $c.ControlType.ProgrammaticName -ne "ControlType.$Type") { continue }
                        if (-not $IncludeOffscreen -and $c.IsOffscreen) { continue }
                        return $e
                    }
                    catch { }
                }
            }
            catch { }
        }
        if ($TimeoutSec -le 0) { break }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Get-StageOwnerWindow {
    param($Element)
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $cur = $Element
    while ($null -ne $cur -and $cur.Current.ControlType -ne [System.Windows.Automation.ControlType]::Window) {
        $cur = $walker.GetParent($cur)
    }
    return $cur
}

function Invoke-StageClickAt {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [int] $X,
        [Parameter(Mandatory)] [int] $Y,
        [switch] $Right,
        [int] $SettleMs = 500
    )

    [void][StageWalkNative]::SetCursorPos($X, $Y)
    Start-Sleep -Milliseconds 120
    $down, $up = if ($Right) { 8, 16 } else { 2, 4 }
    [StageWalkNative]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero)
    [StageWalkNative]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero)
    if ($SettleMs -gt 0) { Start-Sleep -Milliseconds $SettleMs }
}

function Invoke-StageElement {
    [CmdletBinding()]
    param(
        $Element,
        [switch] $Right,
        [switch] $Mouse,
        [int] $SettleMs = 700
    )

    if ($null -eq $Element) {
        throw 'Invoke-StageElement: element was null.'
    }

    $pat = $null
    if (-not $Right -and -not $Mouse) {
        if ($Element.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and
            $Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) {
            $pat.Invoke()
            if ($SettleMs -gt 0) { Start-Sleep -Milliseconds $SettleMs }
            return
        }
        if ($Element.Current.ControlType -eq [System.Windows.Automation.ControlType]::CheckBox -and
            $Element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) {
            $pat.Toggle()
            if ($SettleMs -gt 0) { Start-Sleep -Milliseconds $SettleMs }
            return
        }
    }

    if ($Element.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$pat)) {
        try {
            $pat.ScrollIntoView()
            Start-Sleep -Milliseconds 250
        }
        catch { }
    }

    $r = $Element.Current.BoundingRectangle
    if ($r.Width -le 0 -or $r.Height -le 0) {
        throw "Invoke-StageElement: element has empty bounds ($(Format-StageElement $Element))."
    }

    $x = [int]($r.X + $r.Width / 2)
    $y = [int]($r.Y + $r.Height / 2)
    $owner = Get-StageOwnerWindow $Element
    if ($null -ne $owner) {
        $wr = $owner.Current.BoundingRectangle
        if ($wr.Width -gt 0 -and $wr.Height -gt 0 -and -not $wr.Contains([System.Windows.Point]::new($x, $y))) {
            throw "Invoke-StageElement: click refused outside owner window ($(Format-StageElement $Element) at $x,$y)."
        }
    }
    Invoke-StageClickAt -X $x -Y $y -Right:$Right -SettleMs $SettleMs
}

function Set-StageEditValue {
    [CmdletBinding()]
    param(
        $Element,
        [Parameter(Mandatory)] [AllowEmptyString()] [string] $Value,
        [switch] $CommitWithTab
    )

    if ($null -eq $Element) { throw 'Set-StageEditValue: element was null.' }
    try { $Element.SetFocus() } catch { }
    Start-Sleep -Milliseconds 150
    $pat = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pat)) {
        $pat.SetValue($Value)
    }
    else {
        Invoke-StageElement -Element $Element -Mouse -SettleMs 200
        [System.Windows.Forms.SendKeys]::SendWait('^a')
        [System.Windows.Forms.SendKeys]::SendWait($Value)
    }
    if ($CommitWithTab) {
        Start-Sleep -Milliseconds 150
        [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
    }
    Start-Sleep -Milliseconds 300
}

function Set-StageWindowMaximized {
    param($Window)
    if ($null -eq $Window) { return }
    try {
        $pat = $null
        if ($Window.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$pat)) {
            if ($pat.Current.WindowVisualState -ne [System.Windows.Automation.WindowVisualState]::Maximized) {
                $pat.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
                Start-Sleep -Milliseconds 700
            }
        }
    }
    catch { }
}

function Set-StageWindowMinimized {
    param($Window)
    if ($null -eq $Window) { return }
    $pat = $null
    if ($Window.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$pat)) {
        $pat.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Minimized)
        Start-Sleep -Milliseconds 1000
    }
}

function Close-StageWindow {
    param($Window, [int] $SettleMs = 800)
    if ($null -eq $Window) { return }
    $pat = $null
    if ($Window.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$pat)) {
        $pat.Close()
        if ($SettleMs -gt 0) { Start-Sleep -Milliseconds $SettleMs }
    }
}

function Send-StageKeys {
    param([Parameter(Mandatory)] [string] $Keys, [int] $SettleMs = 450)
    [System.Windows.Forms.SendKeys]::SendWait($Keys)
    if ($SettleMs -gt 0) { Start-Sleep -Milliseconds $SettleMs }
}

function Send-StageVirtualKey {
    param([Parameter(Mandatory)] [byte] $Vk, [int] $SettleMs = 450)
    [StageWalkNative]::keybd_event($Vk, 0, 0, [UIntPtr]::Zero)
    [StageWalkNative]::keybd_event($Vk, 0, 2, [UIntPtr]::Zero)
    if ($SettleMs -gt 0) { Start-Sleep -Milliseconds $SettleMs }
}

function Submit-StageFileDialog {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $FilePath,
        [int] $TimeoutSec = 10
    )

    $ae = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]
    $trueCond = [System.Windows.Automation.Condition]::TrueCondition
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    $dialog = $null

    while ((Get-Date) -lt $deadline) {
        $candidates = [System.Collections.Generic.List[object]]::new()
        foreach ($w in @(Get-StageAppWindows)) {
            try {
                if ($w.Current.ClassName -eq '#32770') { $candidates.Add($w) }
                foreach ($sub in $w.FindAll($scope::Subtree, [System.Windows.Automation.PropertyCondition]::new($ae::ClassNameProperty, '#32770'))) {
                    $candidates.Add($sub)
                }
            }
            catch { }
        }
        foreach ($cand in $candidates) {
            try {
                $candHwnd = [IntPtr]$cand.Current.NativeWindowHandle
                $rooted = if ($candHwnd -ne [IntPtr]::Zero) { $ae::FromHandle($candHwnd) } else { $cand }
                $win32Edits = @(if ($candHwnd -ne [IntPtr]::Zero) {
                    @([StageWalkNative]::FindChildControls($candHwnd) | Where-Object { $_.ClassName -eq 'Edit' })
                } else { @() })
                if ($win32Edits.Count -gt 0) {
                    $dialog = $rooted
                    break
                }
                $candEdits = @($rooted.FindAll($scope::Subtree, [System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
                $usableEdit = $candEdits | Where-Object {
                    try { -not $_.Current.IsOffscreen -and $_.Current.IsEnabled } catch { $false }
                } | Select-Object -First 1
                if ($null -ne $usableEdit) {
                    $dialog = $rooted
                    break
                }
            }
            catch { Write-Host ('stage-walk: file dialog probe: ' + $_.Exception.Message) }
        }
        if ($null -ne $dialog) { break }
        Start-Sleep -Milliseconds 250
    }

    if ($null -eq $dialog) {
        throw "Native file dialog (#32770 with Edit control) did not open within $TimeoutSec s."
    }

    $dlgHwnd = [IntPtr]$dialog.Current.NativeWindowHandle
    $win32Ctrls = @(if ($dlgHwnd -ne [IntPtr]::Zero) { [StageWalkNative]::FindChildControls($dlgHwnd) })

    # Locate the File Name Edit box (avoid matching the Explorer address bar edit).
    $edits = @($dialog.FindAll($scope::Subtree, [System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
    # The common dialog's file-name box is the Win32 Edit with control id 1148; the UIA tree also holds the search box.
    $edit = $null
    $nameEdit = $win32Ctrls | Where-Object { $_.ClassName -eq 'Edit' -and $_.ControlId -eq 1148 } | Select-Object -First 1
    # The Save dialog has no Win32 Edit 1148 (WM_SETTEXT on its Edit 1001 is ignored) and the only UIA Edit is the
    # Explorer search box, so the file-name box is filled by keyboard: it holds focus, selected, when the dialog opens.
    $viaKeys = $null -eq $nameEdit -and $null -ne ($win32Ctrls | Where-Object { $_.ClassName -eq 'Edit' -and $_.ControlId -eq 1001 })
    if ($viaKeys) { $edit = $dialog }
    elseif ($null -ne $nameEdit) { $edit = $ae::FromHandle($nameEdit.Hwnd) }
    if ($null -eq $edit) {
        $edit = $edits | Where-Object {
            try { -not $_.Current.IsOffscreen -and $_.Current.IsEnabled -and $_.Current.Name -match 'File name|Имя файла' } catch { $false }
        } | Select-Object -First 1
    }
    if ($null -eq $edit) {
        foreach ($candidateId in '1148', '1001') {
            $edit = $edits | Where-Object {
                try { -not $_.Current.IsOffscreen -and $_.Current.IsEnabled -and $_.Current.AutomationId -eq $candidateId } catch { $false }
            } | Select-Object -Last 1
            if ($null -ne $edit) { break }
        }
    }
    if ($null -eq $edit) {
        $edit = $edits | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.IsEnabled } | Select-Object -Last 1
    }
    if ($null -eq $edit -and $win32Ctrls.Count -gt 0) {
        $wEdit = $win32Ctrls | Where-Object { $_.ClassName -eq 'Edit' -and $_.ControlId -eq 1148 } | Select-Object -Last 1
        if ($null -eq $wEdit) {
            $wEdit = $win32Ctrls | Where-Object { $_.ClassName -eq 'Edit' -and $_.ControlId -eq 1001 } | Sort-Object Top -Descending | Select-Object -First 1
        }
        if ($null -eq $wEdit) {
            $wEdit = $win32Ctrls | Where-Object { $_.ClassName -eq 'Edit' } | Sort-Object Top -Descending | Select-Object -First 1
        }
        if ($null -ne $wEdit) {
            $edit = $ae::FromHandle($wEdit.Hwnd)
        }
    }

    if ($null -ne $edit) {
        if ($viaKeys) {
            if ($dlgHwnd -ne [IntPtr]::Zero) { [void][StageWalkNative]::SetForegroundWindow($dlgHwnd) }
            Start-Sleep -Milliseconds 300
            # Paste, not type: SendKeys drops ':' under the Russian layout. The name is already selected.
            Set-Clipboard -Value $FilePath
            # SendKeys drops the Ctrl modifier in the stage session (it typed a literal 'v'), so press Ctrl+V as raw key events.
            [StageWalkNative]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
            [StageWalkNative]::keybd_event(0x56, 0, 0, [UIntPtr]::Zero)
            [StageWalkNative]::keybd_event(0x56, 0, 2, [UIntPtr]::Zero)
            [StageWalkNative]::keybd_event(0x11, 0, 2, [UIntPtr]::Zero)
            Start-Sleep -Milliseconds 400
        }
        elseif ($null -ne $nameEdit) {
            # WM_SETTEXT: the Win32 edit has no ValuePattern, and SendKeys Ctrl+A is unreliable in the stage session.
            [void][StageWalkNative]::SendMessage($nameEdit.Hwnd, 0x000C, [IntPtr]::Zero, $FilePath)
        }
        else {
            Set-StageEditValue -Element $edit -Value $FilePath
        }
        Start-Sleep -Milliseconds 350
        $okRect = $null
        $wOk = $win32Ctrls | Where-Object { $_.ClassName -eq 'Button' -and $_.ControlId -eq 1 -and ($_.Right -gt $_.Left) -and ($_.Bottom -gt $_.Top) } | Select-Object -First 1
        if ($null -ne $wOk) {
            $okRect = @{ cx = [int](($wOk.Left + $wOk.Right) / 2); cy = [int](($wOk.Top + $wOk.Bottom) / 2) }
        }
        else {
            $okBtn = $dialog.FindFirst($scope::Subtree, [System.Windows.Automation.PropertyCondition]::new($ae::AutomationIdProperty, '1'))
            if ($null -ne $okBtn -and $okBtn.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) {
                $r = $okBtn.Current.BoundingRectangle
                if ($r.Width -gt 0 -and $r.Height -gt 0) {
                    $okRect = @{ cx = [int]($r.X + $r.Width / 2); cy = [int]($r.Y + $r.Height / 2) }
                }
            }
        }
        if ($null -ne $okRect) {
            if ($dlgHwnd -ne [IntPtr]::Zero) { [void][StageWalkNative]::SetForegroundWindow($dlgHwnd) }
            Invoke-StageClickAt -X $okRect.cx -Y $okRect.cy -SettleMs 900
            if ($dlgHwnd -ne [IntPtr]::Zero -and [StageWalkNative]::IsWindowVisible($dlgHwnd)) {
                Invoke-StageClickAt -X $okRect.cx -Y $okRect.cy -SettleMs 900
            }
            if ($dlgHwnd -ne [IntPtr]::Zero -and [StageWalkNative]::IsWindowVisible($dlgHwnd)) {
                Send-StageKeys -Keys '{ENTER}' -SettleMs 1000
            }
            return
        }
    }

    Send-StageKeys -Keys '{ENTER}' -SettleMs 1200
}

function Dismiss-StageDialog {
    [CmdletBinding()]
    param(
        [string] $ButtonNamePattern = '^(OK|ОК|Yes|Да|Close|Закрыть|Download|Загрузить)$',
        [int] $TimeoutSec = 3
    )

    $ae = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    do {
        # Check native #32770 MessageBoxes first (Win32 IDYES=6, IDOK=1).
        # Native MessageBoxes refuse UIA InvokePattern and inactive PostMessage(BM_CLICK) on Russian Windows,
        # so click the button bounding box directly with the mouse and retry once if the first click only focused it.
        $boxes = [System.Collections.Generic.List[object]]::new()
        foreach ($w in @(Get-StageAppWindows)) {
            try {
                if ($w.Current.ClassName -eq '#32770') { $boxes.Add($w) }
                else {
                    foreach ($sub in $w.FindAll($scope::Subtree, [System.Windows.Automation.PropertyCondition]::new($ae::ClassNameProperty, '#32770'))) {
                        $boxes.Add($sub)
                    }
                }
            }
            catch { }
        }
        foreach ($box in $boxes) {
            try {
                $boxHwnd = [IntPtr]$box.Current.NativeWindowHandle
                if ($boxHwnd -ne [IntPtr]::Zero) {
                    # Use Win32 EnumChildWindows directly: WPF-owned #32770 MessageBoxes do not expose
                    # child Button elements through UIA FindAll(Subtree) on Windows 11.
                    $controls = @([StageWalkNative]::FindChildControls($boxHwnd))
                    if (@($controls | Where-Object { $_.ClassName -eq 'Edit' }).Count -gt 0) {
                        continue
                    }
                    $winBtns = @($controls | Where-Object { $_.ClassName -eq 'Button' -and ($_.Right -gt $_.Left) -and ($_.Bottom -gt $_.Top) })
                    $picked = $winBtns | Where-Object { $_.Text -match $ButtonNamePattern } | Select-Object -First 1
                    if ($null -eq $picked) {
                        $allowedIds = [System.Collections.Generic.List[int]]::new()
                        if ($ButtonNamePattern -match 'Yes|Да') { $allowedIds.Add(6) }
                        if ($ButtonNamePattern -match 'OK|ОК|Download|Загрузить') { $allowedIds.Add(1) }
                        if ($winBtns.Count -eq 1 -and $ButtonNamePattern -match 'OK|ОК|Close|Закрыть') { $allowedIds.Add(2) }
                        foreach ($cid in $allowedIds) {
                            $picked = $winBtns | Where-Object { $_.ControlId -eq $cid } | Select-Object -First 1
                            if ($null -ne $picked) { break }
                        }
                    }
                    if ($null -ne $picked) {
                        [void][StageWalkNative]::SetForegroundWindow($boxHwnd)
                        $cx = [int](($picked.Left + $picked.Right) / 2)
                        $cy = [int](($picked.Top + $picked.Bottom) / 2)
                        Invoke-StageClickAt -X $cx -Y $cy -SettleMs 700
                        if ([StageWalkNative]::IsWindowVisible($boxHwnd)) {
                            Invoke-StageClickAt -X $cx -Y $cy -SettleMs 800
                        }
                        return $true
                    }
                }
            }
            catch { }
        }

        $btn = Find-StageElement -Name $ButtonNamePattern -Type Button -TimeoutSec 0
        if ($null -ne $btn) {
            Invoke-StageElement -Element $btn -SettleMs 700
            return $true
        }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    return $false
}

function Find-StageRowButton {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] $MainWindow,
        [Parameter(Mandatory)] [string] $ChannelName,
        [Parameter(Mandatory)] [string] $ButtonNamePattern,
        [int] $TimeoutSec = 8
    )

    $ae = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]
    $label = Find-StageElement -Name ("^" + [regex]::Escape($ChannelName) + "$") -Root $MainWindow -TimeoutSec $TimeoutSec
    if ($null -eq $label) { return $null }

    $y = $label.Current.BoundingRectangle.Y
    $x = $label.Current.BoundingRectangle.X
    $buttons = @($MainWindow.FindAll($scope::Subtree, [System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
    return $buttons | Where-Object {
        try {
            -not $_.Current.IsOffscreen -and
            $_.Current.Name -match $ButtonNamePattern -and
            [Math]::Abs($_.Current.BoundingRectangle.Y - $y) -lt 36 -and
            $_.Current.BoundingRectangle.X -gt ($x - 20)
        }
        catch { $false }
    } | Sort-Object { $_.Current.BoundingRectangle.X } | Select-Object -First 1
}

function Get-StageMenuItems {
    [CmdletBinding()]
    param()

    $ae = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]
    $cond = [System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem)
    $items = [System.Collections.Generic.List[object]]::new()
    foreach ($w in @(Get-StageAppWindows)) {
        try {
            foreach ($m in $w.FindAll($scope::Subtree, $cond)) {
                try {
                    if (-not $m.Current.IsOffscreen) { $items.Add($m) }
                }
                catch { }
            }
        }
        catch { }
    }
    return @($items)
}

function Get-StageTrayButtons {
    $ae = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]
    $trueCond = [System.Windows.Automation.Condition]::TrueCondition
    $btnCond = [System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $list = [System.Collections.Generic.List[object]]::new()
    foreach ($w in $ae::RootElement.FindAll($scope::Children, $trueCond)) {
        try {
            if ($w.Current.ClassName -match 'Shell_TrayWnd|NotifyIconOverflowWindow|TopLevelWindowForOverflowXamlIsland') {
                foreach ($b in $w.FindAll($scope::Subtree, $btnCond)) { $list.Add($b) }
            }
        }
        catch { }
    }
    return @($list)
}

function Find-StageTrayIcon {
    [CmdletBinding()]
    param(
        [string] $NamePattern = 'Трансляции|STREAMS|Stand Radio',
        [switch] $OpenOverflowIfHidden
    )

    $match = Get-StageTrayButtons | Where-Object {
        try { $_.Current.Name -match $NamePattern -and $_.Current.AutomationId -notmatch 'Appid' } catch { $false }
    } | Select-Object -First 1

    if ($null -eq $match -and $OpenOverflowIfHidden) {
        $chev = Get-StageTrayButtons | Where-Object {
            try { $_.Current.Name -match 'скрыт|hidden|Show Hidden Icons' } catch { $false }
        } | Select-Object -First 1
        if ($null -ne $chev) {
            $cr = $chev.Current.BoundingRectangle
            Invoke-StageClickAt -X ([int]($cr.X + $cr.Width / 2)) -Y ([int]($cr.Y + $cr.Height / 2)) -SettleMs 900
            $match = Get-StageTrayButtons | Where-Object {
                try { $_.Current.Name -match $NamePattern -and $_.Current.AutomationId -notmatch 'Appid' } catch { $false }
            } | Select-Object -First 1
        }
    }
    return $match
}

function Save-StageScreenshot {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $ShotsDirectory,
        [Parameter(Mandatory)] [string] $Name
    )

    New-Item -ItemType Directory -Path $ShotsDirectory -Force | Out-Null
    $safeName = $Name -replace '[^A-Za-z0-9._-]', '-'
    if (-not $safeName.EndsWith('.png', [StringComparison]::OrdinalIgnoreCase)) {
        $safeName += '.png'
    }
    $path = Join-Path $ShotsDirectory $safeName

    $captured = $false
    try {
        $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
        $bmp = [System.Drawing.Bitmap]::new($b.Width, $b.Height)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try {
            $g.CopyFromScreen(0, 0, 0, 0, $bmp.Size)
            $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
            $captured = $true
        }
        finally {
            $g.Dispose()
            $bmp.Dispose()
        }
    }
    catch {
        # Disconnected desktop session fallback: capture topmost StreamsPlayer window via PrintWindow.
        foreach ($w in @(Get-StageAppWindows)) {
            try {
                $hwnd = [IntPtr]$w.Current.NativeWindowHandle
                if ($hwnd -eq [IntPtr]::Zero) { continue }
                $wr = New-Object StageWalkNative+RECT
                if (-not [StageWalkNative]::GetWindowRect($hwnd, [ref]$wr)) { continue }
                $width = $wr.Right - $wr.Left
                $height = $wr.Bottom - $wr.Top
                if ($width -le 0 -or $height -le 0) { continue }
                $bmp = [System.Drawing.Bitmap]::new($width, $height)
                $g = [System.Drawing.Graphics]::FromImage($bmp)
                try {
                    $hdc = $g.GetHdc()
                    try { [void][StageWalkNative]::PrintWindow($hwnd, $hdc, 2) }
                    finally { $g.ReleaseHdc($hdc) }
                    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
                    $captured = $true
                    break
                }
                finally {
                    $g.Dispose()
                    $bmp.Dispose()
                }
            }
            catch { }
        }
    }

    if ($captured -and (Test-Path -LiteralPath $path -PathType Leaf)) {
        return [ordered]@{
            name  = [System.IO.Path]::GetFileNameWithoutExtension($safeName)
            file  = $safeName
            path  = $path
            bytes = (Get-Item -LiteralPath $path).Length
        }
    }
    return [ordered]@{
        name  = [System.IO.Path]::GetFileNameWithoutExtension($safeName)
        file  = ''
        path  = ''
        bytes = 0
    }
}

function Get-StageProfileLogErrors {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $ProfilesRoot,
        [string] $Pattern = 'Unhandled|Fatal|\[Error\]'
    )

    $hits = [System.Collections.Generic.List[string]]::new()
    if (-not (Test-Path -LiteralPath $ProfilesRoot -PathType Container)) { return @() }
    foreach ($file in (Get-ChildItem -LiteralPath $ProfilesRoot -Recurse -File -Filter '*.log' -ErrorAction SilentlyContinue)) {
        foreach ($line in (Get-Content -LiteralPath $file.FullName -ErrorAction SilentlyContinue)) {
            if ($line -match $Pattern) {
                $hits.Add("$($file.Name): $line")
            }
        }
    }
    return @($hits)
}

function Get-StageWinEventCrashes {
    [CmdletBinding()]
    param([datetime] $Since = (Get-Date).AddMinutes(-30))

    $hits = [System.Collections.Generic.List[string]]::new()
    try {
        $events = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Id = 1000, 1026; StartTime = $Since } -ErrorAction SilentlyContinue
        foreach ($ev in $events) {
            if ($ev.Message -match 'StreamsPlayer') {
                $msg = ($ev.Message -replace '\s+', ' ')
                if ($msg.Length -gt 500) { $msg = $msg.Substring(0, 500) }
                $hits.Add("$($ev.TimeCreated.ToString('O')) [ID $($ev.Id)] $msg")
            }
        }
    }
    catch { }
    return @($hits)
}
