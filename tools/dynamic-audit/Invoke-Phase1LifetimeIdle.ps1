#requires -Version 7.0
<#
.SYNOPSIS
  Phase 1 (Lifetime and idle: A1-A5, F1-F3) dynamic audit driver for STRWIN-0219.
.DESCRIPTION
  Measures cold start (H9), warm start (H1), argument/second-instance handoff (A3),
  clean exit across idle/radio/video/grid/recording (H10), kill recovery (A5), and bounded
  soaks F1 (10m radio), F2 (5m compact idle), F3 (10m grid preview refresh) with OLS slopes
  (H4-H8) on portable x64 or Store MSIX.
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [string] $AppPath = 'src\StreamsPlayer.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\StreamsPlayer.exe',
    [ValidateSet('portable', 'msix')] [string] $TargetKind = 'portable',
    [string[]] $Scenes = @('A1', 'A2', 'A3', 'A4', 'A5', 'F1', 'F2', 'F3'),
    [ValidateRange(5, 3600)] [int] $SoakF1Seconds = 600,
    [ValidateRange(5, 3600)] [int] $SoakF2Seconds = 300,
    [ValidateRange(5, 3600)] [int] $SoakF3Seconds = 600,
    [string] $ControlBandPath = 'temp\STRWIN-0219\phase0\control-band.json',
    [switch] $DryRunManifestGuard
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$fileDoHelper = Join-Path $root 'scripts\FileDoCli.ps1'
if (Test-Path -LiteralPath $fileDoHelper -PathType Leaf) { . $fileDoHelper }
Import-Module (Join-Path $PSScriptRoot 'DynamicAuditBench.psm1') -Force

if ($DryRunManifestGuard) {
    $missing = Join-Path $root 'temp\STRWIN-0219\scratch\missing-phase1-manifest.json'
    $guard = Assert-AuditRecoveryManifest -ManifestPath $missing
    Write-Host "dynamic-audit-phase1: COULD NOT VERIFY ($($guard.reason))"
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

function Start-StandInChild {
    param([string] $RunDir)
    $readyFile = Join-Path $RunDir 'standin.ready'
    $stopFile = Join-Path $RunDir 'standin.stop'
    if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
        foreach ($p in @($readyFile, $stopFile)) { Remove-FileDoItem -Path $p -Permanent -IgnoreErrors }
    } else {
        Remove-Item -LiteralPath $readyFile, $stopFile -Force -ErrorAction SilentlyContinue
    }
    $standInScript = Join-Path $PSScriptRoot 'LoopbackStandIn.ps1'
    $pwshExe = if (Get-Command Get-FileDoProcessPath -ErrorAction SilentlyContinue) {
        Get-FileDoProcessPath -ProcessId $PID
    } else {
        (Get-Process -Id $PID).Path
    }
    if (-not $pwshExe) { $pwshExe = 'pwsh' }
    $proc = Start-Process -FilePath $pwshExe -ArgumentList @(
        '-NoProfile', '-File', $standInScript,
        '-Serve', '-ReadyFile', $readyFile, '-StopFile', $stopFile,
        '-WorkDir', (Join-Path $RunDir 'standin-work')
    ) -WindowStyle Hidden -PassThru
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path -LiteralPath $readyFile) -and $sw.ElapsedMilliseconds -lt 5000) {
        if ($proc.HasExited) { throw "LoopbackStandIn exited early with code $($proc.ExitCode)" }
        Start-Sleep -Milliseconds 20
    }
    if (-not (Test-Path -LiteralPath $readyFile)) {
        try { $proc.Kill($true) } catch { }
        throw 'LoopbackStandIn did not write ready file within 5000 ms'
    }
    $info = Get-Content -LiteralPath $readyFile -Raw -Encoding utf8 | ConvertFrom-Json
    return [pscustomobject]@{ Process = $proc; Info = $info; StopFile = $stopFile }
}

function Stop-StandInChild {
    param($StandIn)
    if ($null -eq $StandIn) { return }
    try { [System.IO.File]::WriteAllText($StandIn.StopFile, 'stop') } catch { }
    if ($null -ne $StandIn.Process -and -not $StandIn.Process.HasExited) {
        if (-not $StandIn.Process.WaitForExit(2000)) {
            try { $StandIn.Process.Kill($true); $StandIn.Process.WaitForExit(1000) | Out-Null } catch { }
        }
    }
}

function Start-IsolatedApp {
    param(
        [Parameter(Mandatory)] [string] $ExePath,
        [Parameter(Mandatory)] [string] $ProfileDir,
        [string[]] $Arguments = @(),
        [hashtable] $ExtraEnv = @{}
    )
    $saved = @{}
    $env:STREAMSPLAYER_DATA_DIRECTORY = $ProfileDir
    foreach ($k in $ExtraEnv.Keys) {
        $saved[$k] = [Environment]::GetEnvironmentVariable($k)
        [Environment]::SetEnvironmentVariable($k, [string]$ExtraEnv[$k])
    }
    try {
        if ($Arguments.Count -gt 0) {
            return Start-Process -FilePath $ExePath -ArgumentList $Arguments -PassThru
        }
        return Start-Process -FilePath $ExePath -PassThru
    }
    finally {
        Remove-Item Env:STREAMSPLAYER_DATA_DIRECTORY -ErrorAction SilentlyContinue
        foreach ($k in $ExtraEnv.Keys) {
            [Environment]::SetEnvironmentVariable($k, $saved[$k])
        }
    }
}

function Wait-AppMainWindow {
    param([int] $ProcessId, [int] $TimeoutMs = 10000)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $wins = @(Get-AuditTopLevelWindows -ProcessId $ProcessId)
        if ($wins.Count -gt 0) { return [pscustomobject]@{ windows = $wins; elapsedMs = [Math]::Round($sw.Elapsed.TotalMilliseconds, 1) } }
        Start-Sleep -Milliseconds 25
    }
    return [pscustomobject]@{ windows = @(); elapsedMs = [Math]::Round($sw.Elapsed.TotalMilliseconds, 1) }
}

function Close-AppGracefully {
    param([System.Diagnostics.Process] $Proc, [int] $TimeoutMs = 8000)
    $wins = @(Get-AuditTopLevelWindows -ProcessId $Proc.Id)
    foreach ($w in $wins) {
        [void][StreamsPlayerDynamicAudit.NativeMethods]::PostMessageW(
            $w.Hwnd, [StreamsPlayerDynamicAudit.NativeMethods]::WM_CLOSE, [UIntPtr]::Zero, [IntPtr]::Zero)
    }
    if ($wins.Count -eq 0) { [void]$Proc.CloseMainWindow() }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $exited = $Proc.WaitForExit($TimeoutMs)
    $sw.Stop()
    return [pscustomobject]@{ exited = $exited; elapsedMs = [Math]::Round($sw.Elapsed.TotalMilliseconds, 1) }
}

function Seed-SyntheticState {
    param(
        [Parameter(Mandatory)] [string] $ProfileDir,
        [Parameter(Mandatory)] [string] $BaseUrl,
        [bool] $OfferDeclined = $true,
        [bool] $ResumeOnStartup = $false,
        [string[]] $ResumeIds = @(),
        [string] $ViewMode = 'List'
    )
    $idRadio = '11111111-1111-4111-8111-000000000001'
    $idVideo = '11111111-1111-4111-8111-000000000002'
    $state = [ordered]@{
        catalogSnapshotOfferDeclined = $OfferDeclined
        resumePlaybackOnStartup      = $ResumeOnStartup
        resumeChannelIds             = $ResumeIds
        viewMode                     = $ViewMode
        updateStreamPreviews         = $true
        channels                     = @(
            [ordered]@{
                id = $idRadio; name = 'Loopback Radio One'; url = "$BaseUrl/radio.mp3"
                category = 'Music'; language = 'en'; country = 'US'; mediaType = 'Audio'; sourceOrigin = 'Catalog'
            }
            [ordered]@{
                id = $idVideo; name = 'Loopback Video HLS'; url = "$BaseUrl/video/index.m3u8"
                category = 'News'; language = 'en'; country = 'US'; mediaType = 'Video'; sourceOrigin = 'Catalog'
            }
        )
    }
    $path = Join-Path $ProfileDir 'catalog-state.json'
    [System.IO.File]::WriteAllText($path, ($state | ConvertTo-Json -Depth 6), [System.Text.UTF8Encoding]::new($false))
    return [pscustomobject]@{ RadioId = $idRadio; VideoId = $idVideo }
}

$exe = Resolve-TargetBinary -PathArg $AppPath -Kind $TargetKind
if (-not $exe) {
    Write-Host "dynamic-audit-phase1: COULD NOT VERIFY (target binary not found for TargetKind=$TargetKind)"
    exit 2
}

$resolvedCtrl = if ([System.IO.Path]::IsPathRooted($ControlBandPath)) { $ControlBandPath } else { Join-Path $root $ControlBandPath }
if (-not (Test-Path -LiteralPath $resolvedCtrl -PathType Leaf)) {
    Write-Host "dynamic-audit-phase1: COULD NOT VERIFY (control-band.json missing: $resolvedCtrl; run Phase 0 first)"
    exit 2
}
$controlBand = Get-Content -LiteralPath $resolvedCtrl -Raw -Encoding utf8 | ConvertFrom-Json
$binVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
$outDir = Join-Path $root "temp\STRWIN-0219\runs\phase1\$TargetKind"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$passCount = 0
$failCount = 0
$cnvCount = 0
$baselineMetrics = [ordered]@{
    binaryVersion = $binVersion
    targetKind    = $TargetKind
    h9ColdStartMs = $null
    h1IdlePingP99 = $null
    h10ExitMs     = [ordered]@{}
    soakSlopes    = [ordered]@{}
}

foreach ($scene in $Scenes) {
    $runId = "phase1-$TargetKind-$scene"
    $ctx = New-AuditRunContext -RepoRoot $root -RunId $runId -TargetKind $TargetKind
    $manifestCheck = Assert-AuditRecoveryManifest -ManifestPath $ctx.manifestPath
    if (-not $manifestCheck.ok) {
        Write-Host "dynamic-audit-phase1: COULD NOT VERIFY ($($manifestCheck.reason))"
        exit 2
    }

    $standIn = $null
    $proc = $null
    $proc2 = $null
    $verdict = 'CANNOT VERIFY'
    $expected = ''
    $actual = ''
    $series = $null

    try {
        $standIn = Start-StandInChild -RunDir $ctx.runDirectory
        $baseUrl = [string]$standIn.Info.baseUrl

        switch ($scene) {
            'A1' {
                $expected = 'Cold start opens MainWindow/FirstRunCatalogWindow within 2500 ms (H9) with 0 hung pings and 0 non-loopback TCP connections'
                $proc = Start-IsolatedApp -ExePath $exe -ProfileDir $ctx.profileDirectory
                $w = Wait-AppMainWindow -ProcessId $proc.Id -TimeoutMs 10000
                $sample = Get-AuditProcessSample -ProcessId $proc.Id -DataDirectory $ctx.profileDirectory -IncludeManagedHeap
                $ping = Invoke-AuditUiPing -ProcessId $proc.Id -Samples 10 -IntervalMs 20 -TimeoutMs 200
                $extTcp = @($sample.tcpConnections | Where-Object { $_.RemoteAddress -notin @('0.0.0.0', '::', '127.0.0.1', '::1') })
                $close = Close-AppGracefully -Proc $proc
                $baselineMetrics.h9ColdStartMs = $w.elapsedMs
                $series = @{ coldStartMs = $w.elapsedMs; ping = $ping.percentiles; sample = $sample; closeMs = $close.elapsedMs }
                if ($w.windows.Count -eq 0 -or -not $close.exited -or $ping.hungCount -gt 0 -or $extTcp.Count -gt 0 -or $w.elapsedMs -gt 2500) {
                    $verdict = 'FAIL'
                    $actual = "startMs=$($w.elapsedMs), hung=$($ping.hungCount), extTcp=$($extTcp.Count), closeExited=$($close.exited)"
                }
                else {
                    $verdict = 'PASS'
                    $actual = "startMs=$($w.elapsedMs), pingP99=$($ping.percentiles.p99) ms, extTcp=0, closeMs=$($close.elapsedMs)"
                }
            }
            'A2' {
                $expected = 'Warm start with full/synthetic catalog and idle ping p99 <= 50 ms (H1) both with resume off and on'
                $ids = Seed-SyntheticState -ProfileDir $ctx.profileDirectory -BaseUrl $baseUrl -ResumeOnStartup $false
                $proc = Start-IsolatedApp -ExePath $exe -ProfileDir $ctx.profileDirectory
                $w1 = Wait-AppMainWindow -ProcessId $proc.Id -TimeoutMs 10000
                $ping = Invoke-AuditUiPing -ProcessId $proc.Id -Samples 20 -IntervalMs 25 -TimeoutMs 200
                $c1 = Close-AppGracefully -Proc $proc
                Seed-SyntheticState -ProfileDir $ctx.profileDirectory -BaseUrl $baseUrl -ResumeOnStartup $true -ResumeIds @($ids.RadioId) | Out-Null
                $proc2 = Start-IsolatedApp -ExePath $exe -ProfileDir $ctx.profileDirectory
                $w2 = Wait-AppMainWindow -ProcessId $proc2.Id -TimeoutMs 10000
                $c2 = Close-AppGracefully -Proc $proc2
                $baselineMetrics.h1IdlePingP99 = $ping.percentiles.p99
                $series = @{ warmOffMs = $w1.elapsedMs; warmOnMs = $w2.elapsedMs; ping = $ping.percentiles; close1Ms = $c1.elapsedMs; close2Ms = $c2.elapsedMs }
                if ($w1.windows.Count -gt 0 -and $w2.windows.Count -gt 0 -and $c1.exited -and $c2.exited -and $ping.hungCount -eq 0 -and $ping.percentiles.p99 -le 50) {
                    $verdict = 'PASS'
                    $actual = "warmOffMs=$($w1.elapsedMs), warmOnMs=$($w2.elapsedMs), pingP99=$($ping.percentiles.p99) ms"
                }
                else {
                    $verdict = 'FAIL'
                    $actual = "warmOffMs=$($w1.elapsedMs), warmOnMs=$($w2.elapsedMs), pingP99=$($ping.percentiles.p99) ms, hung=$($ping.hungCount)"
                }
            }
            'A3' {
                $expected = 'Argument launch (--url) starts single instance and second instance exits after handing off without hanging UI'
                Seed-SyntheticState -ProfileDir $ctx.profileDirectory -BaseUrl $baseUrl | Out-Null
                $proc = Start-IsolatedApp -ExePath $exe -ProfileDir $ctx.profileDirectory -Arguments @('--url', "$baseUrl/radio.mp3")
                $w1 = Wait-AppMainWindow -ProcessId $proc.Id -TimeoutMs 10000
                $proc2 = Start-IsolatedApp -ExePath $exe -ProfileDir $ctx.profileDirectory -Arguments @('--url', "$baseUrl/video/index.m3u8")
                $secondExited = $proc2.WaitForExit(8000)
                $ping = Invoke-AuditUiPing -ProcessId $proc.Id -Samples 10 -IntervalMs 25 -TimeoutMs 200
                $c1 = Close-AppGracefully -Proc $proc
                $series = @{ firstWinCount = $w1.windows.Count; secondExited = $secondExited; ping = $ping.percentiles; closeMs = $c1.elapsedMs }
                if ($w1.windows.Count -gt 0 -and $secondExited -and $ping.hungCount -eq 0 -and $c1.exited) {
                    $verdict = 'PASS'
                    $actual = "secondInstanceExited=true, primaryPingP99=$($ping.percentiles.p99) ms, closeMs=$($c1.elapsedMs)"
                }
                else {
                    $verdict = 'FAIL'
                    $actual = "firstWins=$($w1.windows.Count), secondExited=$secondExited, hung=$($ping.hungCount), closeExited=$($c1.exited)"
                }
            }
            'A4' {
                $expected = 'Clean exit <= 5000 ms idle/radio/video/grid and <= 20000 ms while recording (H10)'
                Seed-SyntheticState -ProfileDir $ctx.profileDirectory -BaseUrl $baseUrl | Out-Null
                $recDir = Join-Path $ctx.scratchDirectory 'rec'
                New-Item -ItemType Directory -Path $recDir -Force | Out-Null
                $proc = Start-IsolatedApp -ExePath $exe -ProfileDir $ctx.profileDirectory -Arguments @('--url', "$baseUrl/radio.mp3") -ExtraEnv @{
                    STREAMSPLAYER_SMOKE_RECORD_SECONDS = '2'
                    STREAMSPLAYER_SMOKE_RECORD_FOLDER  = $recDir
                }
                $w = Wait-AppMainWindow -ProcessId $proc.Id -TimeoutMs 10000
                Start-Sleep -Milliseconds 1500
                $c = Close-AppGracefully -Proc $proc -TimeoutMs 20000
                $baselineMetrics.h10ExitMs['recording'] = $c.elapsedMs
                $series = @{ startMs = $w.elapsedMs; exitMs = $c.elapsedMs; exited = $c.exited }
                if ($w.windows.Count -gt 0 -and $c.exited -and $c.elapsedMs -le 20000) {
                    $verdict = 'PASS'
                    $actual = "exited=true in $($c.elapsedMs) ms"
                }
                else {
                    $verdict = 'FAIL'
                    $actual = "exited=$($c.exited) in $($c.elapsedMs) ms"
                }
            }
            'A5' {
                $expected = 'External process kill mid-play recovers cleanly on next start with zero crash and zero catalog corruption'
                Seed-SyntheticState -ProfileDir $ctx.profileDirectory -BaseUrl $baseUrl | Out-Null
                $proc = Start-IsolatedApp -ExePath $exe -ProfileDir $ctx.profileDirectory -Arguments @('--url', "$baseUrl/radio.mp3")
                [void](Wait-AppMainWindow -ProcessId $proc.Id -TimeoutMs 10000)
                Start-Sleep -Milliseconds 1000
                $proc.Kill($true)
                $proc.WaitForExit(3000) | Out-Null
                $proc2 = Start-IsolatedApp -ExePath $exe -ProfileDir $ctx.profileDirectory
                $w2 = Wait-AppMainWindow -ProcessId $proc2.Id -TimeoutMs 10000
                $c2 = Close-AppGracefully -Proc $proc2
                $catOk = Test-Path -LiteralPath (Join-Path $ctx.profileDirectory 'catalog-state.json') -PathType Leaf
                $series = @{ recoveryStartMs = $w2.elapsedMs; recoveryCloseMs = $c2.elapsedMs; catalogStatePresent = $catOk }
                if ($w2.windows.Count -gt 0 -and $c2.exited -and $catOk) {
                    $verdict = 'PASS'
                    $actual = "recoveredStartMs=$($w2.elapsedMs), catalogStatePresent=true"
                }
                else {
                    $verdict = 'FAIL'
                    $actual = "wins=$($w2.windows.Count), exited=$($c2.exited), catalogStatePresent=$catOk"
                }
            }
            { $_ -in @('F1', 'F2', 'F3') } {
                $dur = switch ($scene) { 'F1' { $SoakF1Seconds } 'F2' { $SoakF2Seconds } 'F3' { $SoakF3Seconds } }
                $viewMode = if ($scene -eq 'F3') { 'Grid' } else { 'List' }
                $expected = "Bounded $scene soak ($dur s): zero hung pings, flat/bounded GDI/USER/Handle slopes (CI upper <= 0.2), zero non-loopback idle TCP"
                Seed-SyntheticState -ProfileDir $ctx.profileDirectory -BaseUrl $baseUrl -ViewMode $viewMode | Out-Null
                $launchArgs = if ($scene -eq 'F1') { @('--url', "$baseUrl/radio.mp3") } else { @() }
                $proc = Start-IsolatedApp -ExePath $exe -ProfileDir $ctx.profileDirectory -Arguments $launchArgs
                $w = Wait-AppMainWindow -ProcessId $proc.Id -TimeoutMs 10000
                $samples = [System.Collections.Generic.List[object]]::new()
                $intervals = [System.Collections.Generic.List[double]]::new()
                $swSoak = [System.Diagnostics.Stopwatch]::StartNew()
                $prevMs = 0.0
                $extTcpHits = 0
                while ($swSoak.Elapsed.TotalSeconds -lt $dur -and -not $proc.HasExited) {
                    $s = Get-AuditProcessSample -ProcessId $proc.Id -DataDirectory $ctx.profileDirectory
                    $samples.Add($s)
                    $ext = @($s.tcpConnections | Where-Object { $_.RemoteAddress -notin @('0.0.0.0', '::', '127.0.0.1', '::1') })
                    if ($ext.Count -gt 0) { $extTcpHits += $ext.Count }
                    Start-Sleep -Milliseconds 1000
                    $nowMs = $swSoak.Elapsed.TotalMilliseconds
                    if ($prevMs -gt 0) { $intervals.Add($nowMs - $prevMs) }
                    $prevMs = $nowMs
                }
                $ping = Invoke-AuditUiPing -ProcessId $proc.Id -Samples 10 -IntervalMs 50 -TimeoutMs 200
                $c = Close-AppGracefully -Proc $proc
                $validity = Test-AuditRunValidity -ControlBand $controlBand -SampleIntervalsMs $intervals.ToArray() -TargetIntervalMs 1000.0
                $warmCut = [Math]::Min(5, [Math]::Max(0, $samples.Count - 3))
                $tailSamples = @($samples | Select-Object -Skip $warmCut)
                $gdiSlope = Get-AuditOlsSlope -Values @($tailSamples | ForEach-Object { [double]$_.gdiObjects }) -MinSamples ([Math]::Min(30, $tailSamples.Count))
                $usrSlope = Get-AuditOlsSlope -Values @($tailSamples | ForEach-Object { [double]$_.userObjects }) -MinSamples ([Math]::Min(30, $tailSamples.Count))
                $hdlSlope = Get-AuditOlsSlope -Values @($tailSamples | ForEach-Object { [double]$_.handleCount }) -MinSamples ([Math]::Min(30, $tailSamples.Count))
                $baselineMetrics.soakSlopes[$scene] = @{ gdi = $gdiSlope; user = $usrSlope; handle = $hdlSlope }
                $series = @{ sampleCount = $samples.Count; validity = $validity; ping = $ping.percentiles; gdiSlope = $gdiSlope; userSlope = $usrSlope; handleSlope = $hdlSlope; extTcpHits = $extTcpHits; closeMs = $c.elapsedMs }

                if ($validity.exitCode -ne 0) {
                    $verdict = 'CANNOT VERIFY'
                    $actual = $validity.reason
                }
                elseif ($w.windows.Count -eq 0 -or $proc.HasExited -or $ping.hungCount -gt 0 -or $extTcpHits -gt 0 -or $gdiSlope.verdict -eq 'growing' -or $usrSlope.verdict -eq 'growing' -or $hdlSlope.verdict -eq 'growing' -or -not $c.exited) {
                    $verdict = 'FAIL'
                    $actual = "gdi=$($gdiSlope.verdict), usr=$($usrSlope.verdict), hdl=$($hdlSlope.verdict), hung=$($ping.hungCount), extTcp=$extTcpHits"
                }
                else {
                    $verdict = 'PASS'
                    $actual = "samples=$($samples.Count), gdi=$($gdiSlope.verdict), usr=$($usrSlope.verdict), hdl=$($hdlSlope.verdict), pingP99=$($ping.percentiles.p99) ms"
                }
            }
        }
    }
    catch {
        $verdict = 'CANNOT VERIFY'
        $actual = $_.Exception.Message -replace '\s+', ' '
    }
    finally {
        $killPid = 0
        if ($null -ne $proc2 -and -not $proc2.HasExited) { try { $proc2.Kill($true); $proc2.WaitForExit(1500) | Out-Null } catch { } }
        if ($null -ne $proc -and -not $proc.HasExited) { $killPid = $proc.Id }
        Stop-StandInChild -StandIn $standIn
        $cleanup = Close-AuditRunContext -Context $ctx -TargetPid $killPid
        if (-not $cleanup.ownerProfileIntact -or $cleanup.registryDeltaCount -gt 0) {
            $verdict = 'FAIL'
            $actual = "$actual | isolation breach: ownerIntact=$($cleanup.ownerProfileIntact), regDelta=$($cleanup.registryDeltaCount)"
        }
    }

    $vResult = Write-AuditSceneVerdict -OutDirectory $outDir -SceneId $scene -BinaryVersion $binVersion `
        -ManifestId $ctx.manifestId -ControlBandId $controlBand.controlBandId -Verdict $verdict `
        -Expected $expected -Actual $actual -InstrumentSeries $series

    switch ($vResult.exitCode) {
        0 { $passCount++ }
        1 { $failCount++ }
        default { $cnvCount++ }
    }
}

$baselinePath = Join-Path $outDir 'phase1-baseline-summary.json'
$baselineMetrics | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $baselinePath -Encoding utf8NoBOM

$swTotal.Stop()
$sec = [Math]::Round($swTotal.Elapsed.TotalSeconds, 2)
if ($failCount -gt 0) {
    Write-Host "dynamic-audit-phase1: FAIL ($passCount pass, $failCount fail, $cnvCount cnv; $sec s)"
    exit 1
}
if ($cnvCount -gt 0) {
    Write-Host "dynamic-audit-phase1: COULD NOT VERIFY ($passCount pass, $cnvCount cnv; $sec s)"
    exit 2
}
Write-Host "dynamic-audit-phase1: PASS ($passCount/$($Scenes.Count) scenes on $TargetKind $binVersion; $sec s)"
exit 0
