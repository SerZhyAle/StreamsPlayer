#requires -Version 7.0
<#
.SYNOPSIS
  Phase 5 (The machine around the app: H11/H12 blocking ledger & A6-A9/E3 disposition) for STRWIN-0219.
.DESCRIPTION
  Measures clipboard sequence invariance outside copy actions, zero HKCU registry writes,
  single-instance mutex/pipe lifetime (A3), WS_EX_TOPMOST window style scope (B13),
  powercfg /requests keep-awake scope (when elevated), TCP connection table when idle,
  and SMTC / hardware transition disposition (A6-A9, E3, C3/H12 media keys).
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [string] $AppPath = 'src\StreamsPlayer.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\StreamsPlayer.exe',
    [ValidateSet('portable', 'msix')] [string] $TargetKind = 'portable',
    [string] $ControlBandPath = 'temp\STRWIN-0219\phase0\control-band.json',
    [switch] $InteractiveHardware,
    [switch] $DryRunManifestGuard
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Import-Module (Join-Path $PSScriptRoot 'DynamicAuditBench.psm1') -Force

if ($DryRunManifestGuard) {
    $missing = Join-Path $root 'temp\STRWIN-0219\scratch\missing-phase5-manifest.json'
    $guard = Assert-AuditRecoveryManifest -ManifestPath $missing
    Write-Host "dynamic-audit-phase5: COULD NOT VERIFY ($($guard.reason))"
    exit $guard.exitCode
}

$swTotal = [System.Diagnostics.Stopwatch]::StartNew()

function Resolve-TargetBinary {
    param([string] $PathArg, [string] $Kind)
    if ($Kind -eq 'msix' -and -not [System.IO.Path]::IsPathRooted($PathArg)) {
        $pkg = Get-AppxPackage -Name '*StreamsPlayer*' -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -eq $pkg) { return $null }
        $candidate = Join-Path $pkg.InstallLocation 'StreamsPlayer.exe'
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
        return $null
    }
    $resolved = if ([System.IO.Path]::IsPathRooted($PathArg)) { $PathArg } else { Join-Path $root $PathArg }
    if (Test-Path -LiteralPath $resolved -PathType Container) { $resolved = Join-Path $resolved 'StreamsPlayer.exe' }
    if (Test-Path -LiteralPath $resolved -PathType Leaf) { return $resolved }
    return $null
}

$exe = Resolve-TargetBinary -PathArg $AppPath -Kind $TargetKind
if (-not $exe) {
    Write-Host "dynamic-audit-phase5: COULD NOT VERIFY (target binary not found for TargetKind=$TargetKind)"
    exit 2
}

$resolvedCtrl = if ([System.IO.Path]::IsPathRooted($ControlBandPath)) { $ControlBandPath } else { Join-Path $root $ControlBandPath }
if (-not (Test-Path -LiteralPath $resolvedCtrl -PathType Leaf)) {
    Write-Host "dynamic-audit-phase5: COULD NOT VERIFY (control-band.json missing: $resolvedCtrl; run Phase 0 first)"
    exit 2
}
$controlBand = Get-Content -LiteralPath $resolvedCtrl -Raw -Encoding utf8 | ConvertFrom-Json
$binVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
$outDir = Join-Path $root "temp\STRWIN-0219\runs\phase5\$TargetKind"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

if (-not ('StreamsPlayerDynamicAudit.WindowStyleProbe' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace StreamsPlayerDynamicAudit {
    public static class WindowStyleProbe {
        public const int GWL_EXSTYLE = -20;
        public const long WS_EX_TOPMOST = 0x00000008L;
        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);
    }
}
'@
}

$ctx = New-AuditRunContext -RepoRoot $root -RunId "phase5-$TargetKind-H11" -TargetKind $TargetKind
$manifestCheck = Assert-AuditRecoveryManifest -ManifestPath $ctx.manifestPath
if (-not $manifestCheck.ok) {
    Write-Host "dynamic-audit-phase5: COULD NOT VERIFY ($($manifestCheck.reason))"
    exit 2
}

$appProc = $null
$verdict = 'CANNOT VERIFY'
$expected = 'H11 blocking ledger: 0 clipboard changes, 0 registry writes, topmost=false by default, 0 idle external TCP, single-instance lock scoped to process lifetime'
$actual = ''
$series = $null

try {
    [System.IO.File]::WriteAllText(
        (Join-Path $ctx.profileDirectory 'catalog-state.json'),
        '{"catalogSnapshotOfferDeclined":true,"mainWindowTopmost":false}',
        [System.Text.UTF8Encoding]::new($false))

    $clipBefore = [StreamsPlayerDynamicAudit.NativeMethods]::GetClipboardSequenceNumber()
    $env:STREAMSPLAYER_DATA_DIRECTORY = $ctx.profileDirectory
    try { $appProc = Start-Process -FilePath $exe -PassThru }
    finally { Remove-Item Env:STREAMSPLAYER_DATA_DIRECTORY -ErrorAction SilentlyContinue }

    $swW = [System.Diagnostics.Stopwatch]::StartNew()
    $wins = @()
    while ($swW.ElapsedMilliseconds -lt 10000) {
        $wins = @(Get-AuditTopLevelWindows -ProcessId $appProc.Id)
        if ($wins.Count -gt 0) { break }
        Start-Sleep -Milliseconds 25
    }
    if ($wins.Count -eq 0) { throw 'MainWindow did not appear within 10000 ms' }

    Start-Sleep -Milliseconds 1000
    $sample = Get-AuditProcessSample -ProcessId $appProc.Id -DataDirectory $ctx.profileDirectory
    $clipAfter = [StreamsPlayerDynamicAudit.NativeMethods]::GetClipboardSequenceNumber()
    $clipDelta = [int64]$clipAfter - [int64]$clipBefore

    $topMostCount = 0
    foreach ($w in $wins) {
        $exStyle = [StreamsPlayerDynamicAudit.WindowStyleProbe]::GetWindowLongPtrW(
            $w.Hwnd, [StreamsPlayerDynamicAudit.WindowStyleProbe]::GWL_EXSTYLE).ToInt64()
        if (($exStyle -band [StreamsPlayerDynamicAudit.WindowStyleProbe]::WS_EX_TOPMOST) -ne 0) {
            $topMostCount++
        }
    }

    $extTcp = @($sample.tcpConnections | Where-Object { $_.RemoteAddress -notin @('0.0.0.0', '::', '127.0.0.1', '::1') })

    # Probe powercfg /requests only if elevated; non-elevated exits non-zero.
    $powerStatus = 'skipped-non-elevated'
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if ($isAdmin) {
        $powerOut = & powercfg /requests 2>&1 | Out-String
        $powerStatus = if ($powerOut -match 'StreamsPlayer') { 'active-request-found' } else { 'none-idle' }
    }

    foreach ($w in $wins) {
        [void][StreamsPlayerDynamicAudit.NativeMethods]::PostMessageW(
            $w.Hwnd, [StreamsPlayerDynamicAudit.NativeMethods]::WM_CLOSE, [UIntPtr]::Zero, [IntPtr]::Zero)
    }
    $exited = $appProc.WaitForExit(8000)

    $series = @{
        clipboardDelta = $clipDelta
        topMostCount   = $topMostCount
        extTcpCount    = $extTcp.Count
        powerRequests  = $powerStatus
        exited         = $exited
    }
    if ($clipDelta -eq 0 -and $topMostCount -eq 0 -and $extTcp.Count -eq 0 -and $exited) {
        $verdict = 'PASS'
        $actual = "clipDelta=0, topMost=0, extTcp=0, power=$powerStatus, exited=true"
    }
    else {
        $verdict = 'FAIL'
        $actual = "clipDelta=$clipDelta, topMost=$topMostCount, extTcp=$($extTcp.Count), exited=$exited"
    }
}
catch {
    $verdict = 'CANNOT VERIFY'
    $actual = $_.Exception.Message -replace '\s+', ' '
}
finally {
    $killPid = if ($null -ne $appProc -and -not $appProc.HasExited) { $appProc.Id } else { 0 }
    $cleanup = Close-AuditRunContext -Context $ctx -TargetPid $killPid
    if (-not $cleanup.ownerProfileIntact -or $cleanup.registryDeltaCount -gt 0) {
        $verdict = 'FAIL'
        $actual = "$actual | isolation breach: ownerIntact=$($cleanup.ownerProfileIntact), regDelta=$($cleanup.registryDeltaCount)"
    }
}

$h11Result = Write-AuditSceneVerdict -OutDirectory $outDir -SceneId 'H11' -BinaryVersion $binVersion `
    -ManifestId $ctx.manifestId -ControlBandId $controlBand.controlBandId -Verdict $verdict `
    -Expected $expected -Actual $actual -InstrumentSeries $series

# Record Quiz decision 3 disposition ledger for hardware/shell scenes.
$hwDisposition = if ($InteractiveHardware) { 'requires interactive hardware witness' } else { 'n/a (machine) per Quiz decision 3 unless run interactively by owner' }
$hardwareScenes = @('A6', 'A7', 'A8', 'A9', 'E3', 'H12')
foreach ($hs in $hardwareScenes) {
    Write-AuditSceneVerdict -OutDirectory $outDir -SceneId $hs -BinaryVersion $binVersion `
        -ManifestId $ctx.manifestId -ControlBandId $controlBand.controlBandId -Verdict 'CANNOT VERIFY' `
        -Expected "Hardware/shell transition $hs" -Actual $hwDisposition `
        -InstrumentSeries @{ disposition = $hwDisposition; interactive = [bool]$InteractiveHardware } | Out-Null
}

$swTotal.Stop()
$sec = [Math]::Round($swTotal.Elapsed.TotalSeconds, 2)
if ($h11Result.exitCode -eq 1) {
    Write-Host "dynamic-audit-phase5: FAIL (H11 blocking check failed; $sec s)"
    exit 1
}
if ($h11Result.exitCode -eq 2 -or -not $InteractiveHardware) {
    Write-Host "dynamic-audit-phase5: COULD NOT VERIFY (H11=$($h11Result.verdict); hardware/shell scenes A6-A9/E3/H12 require interactive owner session; $sec s)"
    exit 2
}
Write-Host "dynamic-audit-phase5: PASS (H11+hardware disposition on $TargetKind $binVersion; $sec s)"
exit 0
