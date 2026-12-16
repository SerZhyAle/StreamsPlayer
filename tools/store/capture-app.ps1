<#
    Captures a real screenshot of a StreamsPlayer window as a Store-ready 1366x768 PNG
    (the Store minimum). Use this to produce genuine in-app shots on the stage machine
    (via windows-stage.ps1 run) or interactively on a desktop.

    Usage:
      1. Stage / pushed build mode (launches the pushed app in an isolated profile and captures):
         pwsh -NoProfile -File tools/store/capture-app.ps1 -Name catalog-en `
           -AppPath src/StreamsPlayer.App/bin/Release/net10.0-windows10.0.19041.0/win-x64/StreamsPlayer.exe `
           -OutputDirectory temp/stage-shots
      2. Running process mode (captures the main window of -ProcessName without countdown):
         pwsh -NoProfile -File tools/store/capture-app.ps1 -Name catalog-en -ProcessName StreamsPlayer
      3. Interactive foreground mode (5s countdown to click the target window):
         pwsh -NoProfile -File tools/store/capture-app.ps1 -Name catalog-en
      Output: <OutputDirectory>/shot-<Name>-1366x768.png (default OutputDirectory: assets/store)
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Name,
    [int] $CountdownSeconds = 5,
    [string] $AppPath = '',
    [string[]] $AppArguments = @(),
    [string] $ProfileDirectory = '',
    [string] $ProcessName = '',
    [int] $LoadWaitSeconds = 5,
    [string] $OutputDirectory = ''
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
. "$PSScriptRoot/StoreCanvas.ps1"

if (-not ('Win32Cap' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Win32Cap {
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hWnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
}
'@
}

function Get-CapturedWindowBitmap {
    param([Parameter(Mandatory)] [IntPtr] $Handle)

    $rect = New-Object Win32Cap+RECT
    [void][Win32Cap]::GetWindowRect($Handle, [ref]$rect)
    $w = $rect.Right - $rect.Left
    $ht = $rect.Bottom - $rect.Top
    if ($w -le 0 -or $ht -le 0) { throw 'Could not read the target window bounds.' }

    $full = New-Object System.Drawing.Bitmap($w, $ht)
    $gg = [System.Drawing.Graphics]::FromImage($full)
    $hdc = $gg.GetHdc()
    $printed = $false
    try {
        $printed = [Win32Cap]::PrintWindow($Handle, $hdc, 2)
    }
    finally {
        $gg.ReleaseHdc($hdc)
        $gg.Dispose()
    }

    if ($printed) {
        $frame = New-Object Win32Cap+RECT
        if ([Win32Cap]::DwmGetWindowAttribute($Handle, 9, [ref]$frame, 16) -eq 0) {
            $cx = [Math]::Max(0, $frame.Left - $rect.Left)
            $cy = [Math]::Max(0, $frame.Top - $rect.Top)
            $cw = [Math]::Min($w - $cx, $frame.Right - $frame.Left)
            $ch = [Math]::Min($ht - $cy, $frame.Bottom - $frame.Top)
            if ($cw -gt 0 -and $ch -gt 0 -and ($cx -ne 0 -or $cy -ne 0 -or $cw -ne $w -or $ch -ne $ht)) {
                $cropped = $full.Clone((New-Object System.Drawing.Rectangle($cx, $cy, $cw, $ch)), $full.PixelFormat)
                $full.Dispose()
                $full = $cropped
            }
        }
        $WS_EX_LAYOUTRTL = 0x00400000
        if ([Win32Cap]::GetWindowLong($Handle, -20) -band $WS_EX_LAYOUTRTL) {
            $full.RotateFlip([System.Drawing.RotateFlipType]::RotateNoneFlipX)
        }
        return $full
    }

    $full.Dispose()
    $grab = New-Object System.Drawing.Bitmap($w, $ht)
    $gg2 = [System.Drawing.Graphics]::FromImage($grab)
    try {
        $gg2.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size($w, $ht)))
    }
    finally {
        $gg2.Dispose()
    }
    return $grab
}

$Root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$fileDoHelper = Join-Path $Root 'scripts/FileDoCli.ps1'
if (Test-Path -LiteralPath $fileDoHelper -PathType Leaf) { . $fileDoHelper }
$OutDir = if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    Join-Path $Root 'assets\store'
} elseif ([System.IO.Path]::IsPathRooted($OutputDirectory)) {
    $OutputDirectory
} else {
    Join-Path $Root $OutputDirectory
}
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$OutFile = Join-Path $OutDir "shot-$Name-1366x768.png"

if (-not [string]::IsNullOrWhiteSpace($AppPath)) {
    $resolvedApp = if ([System.IO.Path]::IsPathRooted($AppPath)) { $AppPath } else { Join-Path $Root $AppPath }
    if (Test-Path -LiteralPath $resolvedApp -PathType Container) {
        $resolvedApp = Join-Path $resolvedApp 'StreamsPlayer.exe'
    }
    if (-not (Test-Path -LiteralPath $resolvedApp -PathType Leaf)) {
        throw "StreamsPlayer.exe not found at '$resolvedApp'."
    }
    $exe = (Resolve-Path -LiteralPath $resolvedApp).ProviderPath

    $createdTempProfile = [string]::IsNullOrWhiteSpace($ProfileDirectory)
    $profileDir = if ($createdTempProfile) {
        Join-Path $Root ('temp/capture-app-' + [guid]::NewGuid().ToString('N'))
    } elseif ([System.IO.Path]::IsPathRooted($ProfileDirectory)) {
        $ProfileDirectory
    } else {
        Join-Path $Root $ProfileDirectory
    }

    $proc = $null
    $prevDataDir = [Environment]::GetEnvironmentVariable('STREAMSPLAYER_DATA_DIRECTORY')
    try {
        New-Item -ItemType Directory -Path $profileDir -Force | Out-Null
        $statePath = Join-Path $profileDir 'catalog-state.json'
        if (-not (Test-Path -LiteralPath $statePath -PathType Leaf)) {
            [System.IO.File]::WriteAllText($statePath, '{"catalogSnapshotOfferDeclined":true}', [System.Text.UTF8Encoding]::new($false))
        }

        $env:STREAMSPLAYER_DATA_DIRECTORY = $profileDir
        $proc = if ($AppArguments.Count -gt 0) {
            Start-Process -FilePath $exe -ArgumentList $AppArguments -PassThru
        } else {
            Start-Process -FilePath $exe -PassThru
        }

        $handle = [IntPtr]::Zero
        for ($attempt = 0; $attempt -lt 40; $attempt++) {
            Start-Sleep -Milliseconds 500
            $proc.Refresh()
            if ($proc.HasExited) { throw "StreamsPlayer.exe exited early with code $($proc.ExitCode)." }
            if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { $handle = $proc.MainWindowHandle; break }
        }
        if ($handle -eq [IntPtr]::Zero) { throw 'MainWindowHandle did not appear within 20 s.' }

        [void][Win32Cap]::ShowWindow($handle, 9)
        $work = [System.Windows.Forms.Screen]::FromHandle($handle).WorkingArea
        $winW = [Math]::Min($work.Width, [int]($work.Height * 16 / 9))
        $winH = [int]($winW * 9 / 16)
        [void][Win32Cap]::SetWindowPos($handle, [IntPtr]::Zero, $work.Left, $work.Top, $winW, $winH, 0x0004)
        [void][Win32Cap]::SetForegroundWindow($handle)
        if ($LoadWaitSeconds -gt 0) { Start-Sleep -Seconds $LoadWaitSeconds }

        $grab = Get-CapturedWindowBitmap -Handle $handle
        try {
            $saved = Save-StoreCanvasImage -Image $grab -Path $OutFile
        }
        finally {
            $grab.Dispose()
        }
    }
    finally {
        [Environment]::SetEnvironmentVariable('STREAMSPLAYER_DATA_DIRECTORY', $prevDataDir)
        if ($null -ne $proc -and -not $proc.HasExited) {
            [void]$proc.CloseMainWindow()
            if (-not $proc.WaitForExit(4000)) {
                try { $proc.Kill($true); $proc.WaitForExit(1500) | Out-Null } catch { }
            }
        }
        if ($createdTempProfile -and (Test-Path -LiteralPath $profileDir)) {
            if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
                Remove-FileDoItem -Path $profileDir -Permanent -IgnoreErrors
            } else {
                Remove-Item -LiteralPath $profileDir -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }
    Write-Host ("Wrote {0} ({1} x {2})" -f $saved.Path, $saved.Width, $saved.Height) -ForegroundColor Green
    exit 0
}

if (-not [string]::IsNullOrWhiteSpace($ProcessName)) {
    $session = (Get-Process -Id $PID).SessionId
    $shortName = $ProcessName -replace '\.exe$', ''
    $target = Get-Process -Name $shortName -ErrorAction SilentlyContinue |
        Where-Object { $_.SessionId -eq $session -and $_.MainWindowHandle -ne [IntPtr]::Zero } |
        Sort-Object StartTime -Descending | Select-Object -First 1
    if (-not $target) { throw "No visible window found for process '$shortName' in session $session." }
    [void][Win32Cap]::ShowWindow($target.MainWindowHandle, 9)
    [void][Win32Cap]::SetForegroundWindow($target.MainWindowHandle)
    Start-Sleep -Milliseconds 300
    $grab = Get-CapturedWindowBitmap -Handle $target.MainWindowHandle
    try {
        $saved = Save-StoreCanvasImage -Image $grab -Path $OutFile
    }
    finally {
        $grab.Dispose()
    }
    Write-Host ("Wrote {0} ({1} x {2})" -f $saved.Path, $saved.Width, $saved.Height) -ForegroundColor Green
    exit 0
}

for ($i = $CountdownSeconds; $i -gt 0; $i--) {
    Write-Host "Capturing the foreground window in $i s - click the StreamsPlayer window now..." -NoNewline
    Start-Sleep -Seconds 1
    Write-Host "`r" -NoNewline
}

$h = [Win32Cap]::GetForegroundWindow()
$r = New-Object Win32Cap+RECT
[void][Win32Cap]::GetWindowRect($h, [ref]$r)
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
if ($w -le 0 -or $ht -le 0) { throw 'Could not read the foreground window bounds.' }

$grab = New-Object System.Drawing.Bitmap($w, $ht)
$gg = [System.Drawing.Graphics]::FromImage($grab)
$gg.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $ht)))
$gg.Dispose()

# Compose onto the shared Store canvas (tools/store/StoreCanvas.ps1) so both capture scripts produce
# the same size and the same letterboxing.
$saved = Save-StoreCanvasImage -Image $grab -Path $OutFile
$grab.Dispose()
Write-Host ("Wrote {0} ({1} x {2})" -f $saved.Path, $saved.Width, $saved.Height) -ForegroundColor Green
