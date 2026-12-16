#requires -Version 7.0
<#
.SYNOPSIS
  Phase 0 (Bench truth) orchestrator for STRWIN-0219.
.DESCRIPTION
  Executes:
    1. Capability manifest check (Test-CapabilityManifest.ps1)
    2. Bench self-test (Test-BenchSelfTest.ps1)
    3. Control run noise band measurement (clipboard, sample jitter, ping jitter)
    4. Isolated real-binary profile redirect proof (STREAMSPLAYER_DATA_DIRECTORY -> DATA DIRECTORY | relocated=true,
       zero registry delta, owner %LOCALAPPDATA%\StreamsPlayer witness intact)
  For stage runs (without full repo), pass -SkipCapabilityManifest and -AppPath pointing to the pushed build.
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [string] $AppPath = 'src\StreamsPlayer.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\StreamsPlayer.exe',
    [switch] $Fast,
    [switch] $SkipRealBinary,
    [switch] $SkipCapabilityManifest,
    [switch] $AllowHeadlessProbe
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$fileDoHelper = Join-Path $root 'scripts\FileDoCli.ps1'
if (Test-Path -LiteralPath $fileDoHelper -PathType Leaf) { . $fileDoHelper }
Import-Module (Join-Path $PSScriptRoot 'DynamicAuditBench.psm1') -Force

$swPhase0 = [System.Diagnostics.Stopwatch]::StartNew()
$phase0Dir = Join-Path $root 'temp\STRWIN-0219\phase0'
New-Item -ItemType Directory -Path $phase0Dir -Force | Out-Null

# 1. Capability manifest gate (skipped when running pushed subset on stage machine).
if (-not $SkipCapabilityManifest) {
    & (Join-Path $PSScriptRoot 'Test-CapabilityManifest.ps1')
    if ($LASTEXITCODE -ne 0) {
        Write-Host "dynamic-audit-phase0: COULD NOT VERIFY (capability manifest exited $LASTEXITCODE)"
        exit 2
    }
}

# 2. Bench self-test gate.
$selfTestLines = @(& (Join-Path $PSScriptRoot 'Test-BenchSelfTest.ps1') *>&1 | ForEach-Object { "$_" })
$selfTestExit = $LASTEXITCODE
foreach ($l in $selfTestLines) { Write-Host $l }
$selfTestPartial = $false
$selfTestChecksLine = [string]($selfTestLines | Where-Object { $_ -like 'selftest-checks:*' } | Select-Object -First 1)

if ($selfTestExit -eq 1) {
    Write-Host 'dynamic-audit-phase0: FAIL (bench self-test failed)'
    exit 1
}
if ($selfTestExit -ne 0) {
    $fiveNonInteractivePassed = $selfTestChecksLine -match 'manifest-guard=PASS' -and
        $selfTestChecksLine -match 'healthy-ping=PASS' -and
        $selfTestChecksLine -match 'hung-ping=PASS' -and
        $selfTestChecksLine -match 'leak-slope=PASS' -and
        $selfTestChecksLine -match 'clean-flat=PASS'
    if ($AllowHeadlessProbe -and $fiveNonInteractivePassed -and $selfTestChecksLine -match 'key-probe=COULD_NOT_VERIFY') {
        $selfTestPartial = $true
    }
    else {
        Write-Host "dynamic-audit-phase0: COULD NOT VERIFY (bench self-test exited $selfTestExit)"
        exit 2
    }
}

# 3. Control run noise band (no-app sample intervals + idle ping against self-owned lightweight window).
Initialize-AuditNative
$ctrlSamples = if ($Fast) { 10 } else { 30 }
$ctrlIntervalMs = if ($Fast) { 25 } else { 100 }
$ctrlIntervals = [System.Collections.Generic.List[double]]::new()
$ctrlClipChanges = 0
$prevClip = [StreamsPlayerDynamicAudit.NativeMethods]::GetClipboardSequenceNumber()
$swTick = [System.Diagnostics.Stopwatch]::StartNew()
$prevMs = $swTick.Elapsed.TotalMilliseconds

for ($i = 0; $i -lt $ctrlSamples; $i++) {
    Start-Sleep -Milliseconds $ctrlIntervalMs
    $nowMs = $swTick.Elapsed.TotalMilliseconds
    $ctrlIntervals.Add($nowMs - $prevMs)
    $prevMs = $nowMs
    $clip = [StreamsPlayerDynamicAudit.NativeMethods]::GetClipboardSequenceNumber()
    if ($clip -ne $prevClip) { $ctrlClipChanges++; $prevClip = $clip }
}

# Idle window ping noise band using a minimal hidden-from-taskbar idle Form in a child pwsh process.
$ctrlWinScript = Join-Path $phase0Dir 'ctrl-idle.ps1'
$ctrlReady = Join-Path $phase0Dir 'ctrl.ready'
$ctrlQuit = Join-Path $phase0Dir 'ctrl.quit'
foreach ($marker in @($ctrlReady, $ctrlQuit)) {
    if (Test-Path -LiteralPath $marker) {
        if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
            Remove-FileDoItem -Path $marker -Permanent -IgnoreErrors
        } else {
            Remove-Item -LiteralPath $marker -Force -ErrorAction SilentlyContinue
        }
    }
}

Set-Content -LiteralPath $ctrlWinScript -Encoding utf8NoBOM -Value @'
param([string] $ReadyFile, [string] $QuitFile)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$f = New-Object System.Windows.Forms.Form
$f.Text = 'ControlIdleWindow'
$f.Width = 200; $f.Height = 100
$f.ShowInTaskbar = $false
$t = New-Object System.Windows.Forms.Timer
$t.Interval = 20
$t.Add_Tick({ if (Test-Path -LiteralPath $QuitFile) { $t.Stop(); $f.Close() } })
$f.Add_Shown({ [System.IO.File]::WriteAllText($ReadyFile, "$PID"); $t.Start() })
[System.Windows.Forms.Application]::Run($f)
'@

$ctrlProc = $null
$pingResult = $null
$pwshExe = if (Get-Command Get-FileDoProcessPath -ErrorAction SilentlyContinue) {
    Get-FileDoProcessPath -ProcessId $PID
} else {
    (Get-Process -Id $PID).Path
}
if (-not $pwshExe) { $pwshExe = 'pwsh' }
try {
    $ctrlProc = Start-Process -FilePath $pwshExe -ArgumentList @(
        '-NoProfile', '-STA', '-File', $ctrlWinScript,
        '-ReadyFile', $ctrlReady, '-QuitFile', $ctrlQuit
    ) -WindowStyle Normal -PassThru
    $swR = [System.Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path -LiteralPath $ctrlReady) -and $swR.ElapsedMilliseconds -lt 4000) {
        if ($ctrlProc.HasExited) { throw "Control idle window exited $($ctrlProc.ExitCode)" }
        Start-Sleep -Milliseconds 15
    }
    if (-not (Test-Path -LiteralPath $ctrlReady)) {
        Write-Host 'dynamic-audit-phase0: COULD NOT VERIFY (control idle window did not open in 4000 ms)'
        exit 2
    }
    $pingResult = Invoke-AuditUiPing -ProcessId $ctrlProc.Id -Samples $ctrlSamples -IntervalMs 5 -TimeoutMs 200
}
finally {
    if ($null -ne $ctrlProc -and -not $ctrlProc.HasExited) {
        try {
            [System.IO.File]::WriteAllText($ctrlQuit, '1')
            if (-not $ctrlProc.WaitForExit(1000)) { $ctrlProc.Kill($true); $ctrlProc.WaitForExit(1000) | Out-Null }
        } catch { }
    }
    if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
        foreach ($p in @($ctrlWinScript, $ctrlReady, $ctrlQuit)) {
            Remove-FileDoItem -Path $p -Permanent -IgnoreErrors
        }
    } else {
        Remove-Item -LiteralPath $ctrlWinScript, $ctrlReady, $ctrlQuit -Force -ErrorAction SilentlyContinue
    }
}

$intervalStats = Get-AuditPercentiles -Values $ctrlIntervals.ToArray()
$controlBand = [ordered]@{
    controlBandId      = "ctrl-$((Get-Date).ToString('yyyyMMdd-HHmmss'))"
    timestampUtc       = [DateTimeOffset]::UtcNow.ToString('o')
    fastMode           = [bool]$Fast
    samples            = $ctrlSamples
    targetIntervalMs   = $ctrlIntervalMs
    intervalStatsMs    = $intervalStats
    clipboardChanges   = $ctrlClipChanges
    pingPercentiles    = $pingResult.percentiles
    pingHungCount      = $pingResult.hungCount
}
$controlBandPath = Join-Path $phase0Dir 'control-band.json'
$controlBand | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $controlBandPath -Encoding utf8NoBOM

# 4. Real-binary STREAMSPLAYER_DATA_DIRECTORY redirect proof.
$redirectReport = $null
if (-not $SkipRealBinary) {
    $resolvedExe = if ([System.IO.Path]::IsPathRooted($AppPath)) { $AppPath } else { Join-Path $root $AppPath }
    if (Test-Path -LiteralPath $resolvedExe -PathType Container) {
        $resolvedExe = Join-Path $resolvedExe 'StreamsPlayer.exe'
    }
    if (-not (Test-Path -LiteralPath $resolvedExe -PathType Leaf)) {
        Write-Host "dynamic-audit-phase0: COULD NOT VERIFY (binary not found: $resolvedExe)"
        exit 2
    }

    $exeItem = Get-Item -LiteralPath $resolvedExe
    $vi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($resolvedExe)
    $srcDir = Join-Path $root 'src'
    $newestSrc = if (Test-Path -LiteralPath $srcDir -PathType Container) {
        Get-ChildItem -LiteralPath $srcDir -Recurse -File -Filter '*.cs' |
            Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    } else { $null }
    $binaryStaleAgainstSrc = ($null -ne $newestSrc -and $newestSrc.LastWriteTimeUtc -gt $exeItem.LastWriteTimeUtc)

    $ctx = New-AuditRunContext -RepoRoot $root -RunId 'phase0-redirect' -TargetKind 'portable'
    $manifestCheck = Assert-AuditRecoveryManifest -ManifestPath $ctx.manifestPath
    if (-not $manifestCheck.ok) {
        Write-Host "dynamic-audit-phase0: COULD NOT VERIFY ($($manifestCheck.reason))"
        exit 2
    }

    # Seed catalog-state.json so FirstRunCatalogWindow does not block startup in headless/automated runs.
    [System.IO.File]::WriteAllText(
        (Join-Path $ctx.profileDirectory 'catalog-state.json'),
        '{"catalogSnapshotOfferDeclined":true}',
        [System.Text.UTF8Encoding]::new($false))

    $appProc = $null
    $cleanupReport = $null
    $relocatedLine = $null
    $sample = $null
    $appPing = $null
    $cleanExit = $false
    $exitMs = 0.0

    try {
        $env:STREAMSPLAYER_DATA_DIRECTORY = $ctx.profileDirectory
        try {
            $appProc = Start-Process -FilePath $resolvedExe -PassThru
        }
        finally {
            Remove-Item Env:STREAMSPLAYER_DATA_DIRECTORY -ErrorAction SilentlyContinue
        }

        $logPath = Join-Path $ctx.profileDirectory 'Current.log'
        $swApp = [System.Diagnostics.Stopwatch]::StartNew()
        while ($swApp.ElapsedMilliseconds -lt 8000) {
            if ($appProc.HasExited) { break }
            if (Test-Path -LiteralPath $logPath -PathType Leaf) {
                $lines = @(Get-Content -LiteralPath $logPath -ErrorAction SilentlyContinue)
                $hit = $lines | Where-Object { $_ -match 'DATA DIRECTORY \| relocated=true' } | Select-Object -First 1
                if ($hit) { $relocatedLine = [string]$hit; break }
            }
            Start-Sleep -Milliseconds 50
        }

        if (-not $relocatedLine) {
            $cleanupReport = Close-AuditRunContext -Context $ctx -TargetPid $appProc.Id -KeepArtifacts
            Write-Host 'dynamic-audit-phase0: FAIL (StreamsPlayer.exe did not log DATA DIRECTORY | relocated=true within 8000 ms)'
            exit 1
        }

        # Wait briefly for MainWindow handle to appear, then sample and ping.
        $swWin = [System.Diagnostics.Stopwatch]::StartNew()
        $wins = @()
        while ($swWin.ElapsedMilliseconds -lt 5000) {
            $wins = @(Get-AuditTopLevelWindows -ProcessId $appProc.Id)
            if ($wins.Count -gt 0) { break }
            Start-Sleep -Milliseconds 50
        }

        $sample = Get-AuditProcessSample -ProcessId $appProc.Id -DataDirectory $ctx.profileDirectory
        if ($wins.Count -gt 0) {
            $appPing = Invoke-AuditUiPing -ProcessId $appProc.Id -Samples 5 -IntervalMs 10 -TimeoutMs 200
            foreach ($w in $wins) {
                [void][StreamsPlayerDynamicAudit.NativeMethods]::PostMessageW(
                    $w.Hwnd, [StreamsPlayerDynamicAudit.NativeMethods]::WM_CLOSE, [UIntPtr]::Zero, [IntPtr]::Zero)
            }
        }
        else {
            $appProc.CloseMainWindow() | Out-Null
        }

        $swExit = [System.Diagnostics.Stopwatch]::StartNew()
        $cleanExit = $appProc.WaitForExit(8000)
        $swExit.Stop()
        $exitMs = [Math]::Round($swExit.Elapsed.TotalMilliseconds, 1)

        $cleanupReport = Close-AuditRunContext -Context $ctx -TargetPid $(if ($cleanExit) { 0 } else { $appProc.Id })
    }
    catch {
        $cleanupReport = Close-AuditRunContext -Context $ctx -TargetPid $(if ($null -ne $appProc) { $appProc.Id } else { 0 })
        Write-Host "dynamic-audit-phase0: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
        exit 2
    }

    if (-not $cleanupReport.ownerProfileIntact) {
        Write-Host "dynamic-audit-phase0: FAIL (owner profile modified: $($cleanupReport.ownerProfileReason))"
        exit 1
    }
    if ($cleanupReport.registryDeltaCount -gt 0) {
        Write-Host "dynamic-audit-phase0: FAIL (unexpected registry delta: $($cleanupReport.registryDeltas -join '; '))"
        exit 1
    }
    if (-not $cleanExit) {
        Write-Host "dynamic-audit-phase0: FAIL (StreamsPlayer.exe did not exit within 8000 ms after WM_CLOSE)"
        exit 1
    }

    $redirectReport = [ordered]@{
        binaryPath            = $AppPath
        binaryVersion         = $vi.ProductVersion
        binaryLastWriteUtc    = $exeItem.LastWriteTimeUtc.ToString('o')
        newestSrcLastWriteUtc = if ($newestSrc) { $newestSrc.LastWriteTimeUtc.ToString('o') } else { $null }
        binaryStaleAgainstSrc = $binaryStaleAgainstSrc
        relocatedLogLine      = $relocatedLine
        cleanExitMs           = $exitMs
        registryDeltaCount    = $cleanupReport.registryDeltaCount
        ownerProfileIntact    = $cleanupReport.ownerProfileIntact
        sampleSummary         = [ordered]@{
            gdiObjects       = $sample.gdiObjects
            userObjects      = $sample.userObjects
            handleCount      = $sample.handleCount
            threadCount      = $sample.threadCount
            privateBytes     = $sample.privateBytes
            workingSetBytes  = $sample.workingSetBytes
            topLevelWindows  = $sample.topLevelWindowCount
            tcpConnections   = $sample.tcpConnectionCount
        }
        pingPercentiles       = if ($appPing) { $appPing.percentiles } else { $null }
    }
}

$swPhase0.Stop()
$summary = [ordered]@{
    timestampUtc       = [DateTimeOffset]::UtcNow.ToString('o')
    elapsedSec         = [Math]::Round($swPhase0.Elapsed.TotalSeconds, 2)
    selfTestExit       = $selfTestExit
    selfTestChecks     = $selfTestChecksLine
    selfTestPartial    = $selfTestPartial
    controlBand        = $controlBand
    redirect           = $redirectReport
}
$summaryPath = Join-Path $phase0Dir 'phase0-summary.json'
$summary | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $summaryPath -Encoding utf8NoBOM

$verNote = if ($redirectReport) {
    "version=$($redirectReport.binaryVersion), relocated=true, regDelta=$($redirectReport.registryDeltaCount), ownerIntact=$($redirectReport.ownerProfileIntact)"
} else {
    'real-binary skipped'
}
if ($selfTestPartial) {
    Write-Host "dynamic-audit-phase0: COULD NOT VERIFY (5/6 self-tests + manifest + controlBand(p99=$($controlBand.pingPercentiles.p99)ms) + $verNote passed; SendInput key-probe requires active unlocked desktop session; $($summary.elapsedSec) s)"
    exit 2
}
Write-Host "dynamic-audit-phase0: PASS (manifest+selftest+controlBand(p99=$($controlBand.pingPercentiles.p99)ms)+$verNote; $($summary.elapsedSec) s)"
exit 0
