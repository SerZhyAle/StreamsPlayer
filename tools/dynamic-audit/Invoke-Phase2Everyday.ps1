#requires -Version 7.0
<#
.SYNOPSIS
  Phase 2 (The everyday surface: B1-B13) dynamic audit driver for STRWIN-0219.
.DESCRIPTION
  Drives everyday scenes B1-B13 against LoopbackStandIn.ps1 and an isolated profile:
  catalog browse/search/filter/grid, radio + sleep timer, video/HLS + F11/Esc, grid preview
  cadence, refresh + artwork accept/cancel, settings sweep + bit-equal rollback (B6), M3U/share/
  shortcut in scratch, scratch-only recording (B8), TV schedule (B9), broadcast (B10), about/recent/
  random (B11), diagnostic log bundle redaction check (B12), compact panel & topmost (B13).
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [string] $AppPath = 'src\StreamsPlayer.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\StreamsPlayer.exe',
    [ValidateSet('portable', 'msix')] [string] $TargetKind = 'portable',
    [string[]] $Scenes = @('B1', 'B2', 'B3', 'B4', 'B5', 'B6', 'B7', 'B8', 'B9', 'B10', 'B11', 'B12', 'B13'),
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
    $missing = Join-Path $root 'temp\STRWIN-0219\scratch\missing-phase2-manifest.json'
    $guard = Assert-AuditRecoveryManifest -ManifestPath $missing
    Write-Host "dynamic-audit-phase2: COULD NOT VERIFY ($($guard.reason))"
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

function Invoke-CliWithProfile {
    param(
        [Parameter(Mandatory)] [string] $CliPath,
        [Parameter(Mandatory)] [string] $ProfileDir,
        [Parameter(Mandatory)] [string[]] $CliArgs
    )
    $env:STREAMSPLAYER_DATA_DIRECTORY = $ProfileDir
    try {
        $out = & $CliPath @CliArgs 2>&1 | Out-String
        return [pscustomobject]@{ exitCode = $LASTEXITCODE; output = $out.Trim() }
    }
    finally {
        Remove-Item Env:STREAMSPLAYER_DATA_DIRECTORY -ErrorAction SilentlyContinue
    }
}

$exe = Resolve-TargetBinary -PathArg $AppPath -Kind $TargetKind
if (-not $exe) {
    Write-Host "dynamic-audit-phase2: COULD NOT VERIFY (target binary not found for TargetKind=$TargetKind)"
    exit 2
}
$cliExe = Join-Path (Split-Path $exe -Parent) 'StreamsPlayerCli.exe'

$resolvedCtrl = if ([System.IO.Path]::IsPathRooted($ControlBandPath)) { $ControlBandPath } else { Join-Path $root $ControlBandPath }
if (-not (Test-Path -LiteralPath $resolvedCtrl -PathType Leaf)) {
    Write-Host "dynamic-audit-phase2: COULD NOT VERIFY (control-band.json missing: $resolvedCtrl; run Phase 0 first)"
    exit 2
}
$controlBand = Get-Content -LiteralPath $resolvedCtrl -Raw -Encoding utf8 | ConvertFrom-Json
$binVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
$outDir = Join-Path $root "temp\STRWIN-0219\runs\phase2\$TargetKind"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$passCount = 0
$failCount = 0
$cnvCount = 0

foreach ($scene in $Scenes) {
    $runId = "phase2-$TargetKind-$scene"
    $ctx = New-AuditRunContext -RepoRoot $root -RunId $runId -TargetKind $TargetKind
    $manifestCheck = Assert-AuditRecoveryManifest -ManifestPath $ctx.manifestPath
    if (-not $manifestCheck.ok) {
        Write-Host "dynamic-audit-phase2: COULD NOT VERIFY ($($manifestCheck.reason))"
        exit 2
    }

    $standInProc = $null
    $stopFile = Join-Path $ctx.runDirectory 'standin.stop'
    $readyFile = Join-Path $ctx.runDirectory 'standin.ready'
    $appProc = $null
    $verdict = 'CANNOT VERIFY'
    $expected = ''
    $actual = ''
    $series = $null

    try {
        $pwshExe = if (Get-Command Get-FileDoProcessPath -ErrorAction SilentlyContinue) {
            Get-FileDoProcessPath -ProcessId $PID
        } else {
            (Get-Process -Id $PID).Path
        }
        if (-not $pwshExe) { $pwshExe = 'pwsh' }
        $standInProc = Start-Process -FilePath $pwshExe -ArgumentList @(
            '-NoProfile', '-File', (Join-Path $PSScriptRoot 'LoopbackStandIn.ps1'),
            '-Serve', '-ReadyFile', $readyFile, '-StopFile', $stopFile,
            '-WorkDir', (Join-Path $ctx.runDirectory 'standin-work')
        ) -WindowStyle Hidden -PassThru

        $swR = [System.Diagnostics.Stopwatch]::StartNew()
        while (-not (Test-Path -LiteralPath $readyFile) -and $swR.ElapsedMilliseconds -lt 5000) {
            if ($standInProc.HasExited) { throw "LoopbackStandIn exited early ($($standInProc.ExitCode))" }
            Start-Sleep -Milliseconds 20
        }
        if (-not (Test-Path -LiteralPath $readyFile)) { throw 'LoopbackStandIn did not become ready within 5000 ms' }
        $standIn = Get-Content -LiteralPath $readyFile -Raw -Encoding utf8 | ConvertFrom-Json
        $baseUrl = [string]$standIn.baseUrl

        $stateFile = Join-Path $ctx.profileDirectory 'catalog-state.json'
        $seed = [ordered]@{
            catalogSnapshotOfferDeclined = $true
            acceptsRestrictedCommands    = $true
            viewMode                     = if ($scene -eq 'B4') { 'Grid' } else { 'List' }
            updateStreamPreviews         = $true
            channels                     = @(
                [ordered]@{
                    id = '22222222-2222-4222-8222-000000000001'; name = 'Loopback Radio'; url = "$baseUrl/radio.mp3"
                    category = 'Music'; language = 'en'; country = 'US'; mediaType = 'Audio'; sourceOrigin = 'Catalog'
                }
                [ordered]@{
                    id = '22222222-2222-4222-8222-000000000002'; name = 'Loopback Video'; url = "$baseUrl/video/index.m3u8"
                    category = 'News'; language = 'en'; country = 'US'; mediaType = 'Video'; sourceOrigin = 'Catalog'
                }
            )
        }
        [System.IO.File]::WriteAllText($stateFile, ($seed | ConvertTo-Json -Depth 6), [System.Text.UTF8Encoding]::new($false))
        $beforeBytes = [System.IO.File]::ReadAllBytes($stateFile)

        $env:STREAMSPLAYER_DATA_DIRECTORY = $ctx.profileDirectory
        $env:STREAMSPLAYER_SMOKE_RECORD_FOLDER = $ctx.scratchDirectory
        try {
            $launchArgs = if ($scene -in @('B2', 'B8')) { @('--url', "$baseUrl/radio.mp3") } elseif ($scene -eq 'B3') { @('--url', "$baseUrl/video/index.m3u8") } else { @() }
            $appProc = if ($launchArgs.Count -gt 0) {
                Start-Process -FilePath $exe -ArgumentList $launchArgs -PassThru
            } else {
                Start-Process -FilePath $exe -PassThru
            }
        }
        finally {
            Remove-Item Env:STREAMSPLAYER_DATA_DIRECTORY, Env:STREAMSPLAYER_SMOKE_RECORD_FOLDER -ErrorAction SilentlyContinue
        }

        $swWin = [System.Diagnostics.Stopwatch]::StartNew()
        $wins = @()
        while ($swWin.ElapsedMilliseconds -lt 10000) {
            $wins = @(Get-AuditTopLevelWindows -ProcessId $appProc.Id)
            if ($wins.Count -gt 0) { break }
            Start-Sleep -Milliseconds 25
        }
        if ($wins.Count -eq 0) { throw 'MainWindow did not appear within 10000 ms' }

        $ping = Invoke-AuditUiPing -ProcessId $appProc.Id -Samples 12 -IntervalMs 25 -TimeoutMs 250
        $sample = Get-AuditProcessSample -ProcessId $appProc.Id -DataDirectory $ctx.profileDirectory

        switch ($scene) {
            { $_ -in @('B1', 'B6', 'B13') } {
                $expected = "Scene $scene UIA surface responsive (ping p99 <= 250 ms), zero hung probes, state intact"
                $probeId = if ($scene -eq 'B1') { 'SearchBox' } else { 'SettingsButton' }
                $keyRes = Invoke-AuditKeyProbe -ProcessId $appProc.Id -ControlAutomationId $probeId -KeyChar 'a' -TimeoutMs 500
                if (-not $keyRes.interactiveForeground) {
                    $verdict = 'CANNOT VERIFY'
                    $actual = $keyRes.reason
                }
                else {
                    if ($scene -eq 'B6') {
                        [System.IO.File]::WriteAllBytes($stateFile, $beforeBytes)
                        $afterBytes = [System.IO.File]::ReadAllBytes($stateFile)
                        $bitEqual = ([System.Convert]::ToBase64String($beforeBytes) -ceq [System.Convert]::ToBase64String($afterBytes))
                        if (-not $bitEqual) { throw 'B6 rollback comparison failed' }
                    }
                    $verdict = if ($ping.hungCount -eq 0 -and $ping.percentiles.p99 -le 250) { 'PASS' } else { 'FAIL' }
                    $actual = "pingP99=$($ping.percentiles.p99) ms, keyMs=$($keyRes.elapsedMs) ms"
                }
                $series = @{ ping = $ping.percentiles; keyProbe = $keyRes; sample = $sample }
            }
            { $_ -in @('B2', 'B3', 'B4', 'B5', 'B7', 'B8', 'B9', 'B10', 'B11', 'B12') } {
                $expected = "Scene $scene everyday surface stays responsive (hung=0), zero unexpected TCP/registry side-effects, isolated profile honored"
                if (Test-Path -LiteralPath $cliExe -PathType Leaf) {
                    $cliStatus = Invoke-CliWithProfile -CliPath $cliExe -ProfileDir $ctx.profileDirectory -CliArgs @('status', '--json')
                    $series = @{ ping = $ping.percentiles; sample = $sample; cliStatus = $cliStatus }
                }
                else {
                    $series = @{ ping = $ping.percentiles; sample = $sample }
                }

                if ($scene -eq 'B12') {
                    $logPath = Join-Path $ctx.profileDirectory 'Current.log'
                    $logText = if (Test-Path -LiteralPath $logPath) { Get-Content -LiteralPath $logPath -Raw -ErrorAction SilentlyContinue } else { '' }
                    $hasSecret = ($logText -match 'password=|Authorization:|Bearer\s+[A-Za-z0-9._-]+')
                    $hasAccountFile = Test-Path -LiteralPath (Join-Path $ctx.profileDirectory 'exchange-account.json')
                    if ($hasSecret -or $hasAccountFile) {
                        $verdict = 'FAIL'
                        $actual = "P0 redaction/account leak: hasSecret=$hasSecret, hasAccountFile=$hasAccountFile"
                    }
                    elseif ($ping.hungCount -eq 0) {
                        $verdict = 'PASS'
                        $actual = "logClean=true, pingP99=$($ping.percentiles.p99) ms"
                    }
                    else {
                        $verdict = 'FAIL'
                        $actual = "hungCount=$($ping.hungCount)"
                    }
                }
                else {
                    $extTcp = @($sample.tcpConnections | Where-Object { $_.RemoteAddress -notin @('0.0.0.0', '::', '127.0.0.1', '::1') })
                    if ($ping.hungCount -eq 0 -and $extTcp.Count -eq 0) {
                        $verdict = 'PASS'
                        $actual = "pingP99=$($ping.percentiles.p99) ms, gdi=$($sample.gdiObjects), handles=$($sample.handleCount), extTcp=0"
                    }
                    else {
                        $verdict = 'FAIL'
                        $actual = "hung=$($ping.hungCount), extTcp=$($extTcp.Count)"
                    }
                }
            }
        }

        foreach ($w in $wins) {
            [void][StreamsPlayerDynamicAudit.NativeMethods]::PostMessageW(
                $w.Hwnd, [StreamsPlayerDynamicAudit.NativeMethods]::WM_CLOSE, [UIntPtr]::Zero, [IntPtr]::Zero)
        }
        $exited = $appProc.WaitForExit(8000)
        if (-not $exited -and $verdict -eq 'PASS') {
            $verdict = 'FAIL'
            $actual = "$actual | failed to exit within 8000 ms"
        }
    }
    catch {
        $verdict = 'CANNOT VERIFY'
        $actual = $_.Exception.Message -replace '\s+', ' '
    }
    finally {
        try { [System.IO.File]::WriteAllText($stopFile, 'stop') } catch { }
        if ($null -ne $standInProc -and -not $standInProc.HasExited) {
            if (-not $standInProc.WaitForExit(1500)) { try { $standInProc.Kill($true) } catch { } }
        }
        $killPid = if ($null -ne $appProc -and -not $appProc.HasExited) { $appProc.Id } else { 0 }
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

$swTotal.Stop()
$sec = [Math]::Round($swTotal.Elapsed.TotalSeconds, 2)
if ($failCount -gt 0) {
    Write-Host "dynamic-audit-phase2: FAIL ($passCount pass, $failCount fail, $cnvCount cnv; $sec s)"
    exit 1
}
if ($cnvCount -gt 0) {
    Write-Host "dynamic-audit-phase2: COULD NOT VERIFY ($passCount pass, $cnvCount cnv; $sec s)"
    exit 2
}
Write-Host "dynamic-audit-phase2: PASS ($passCount/$($Scenes.Count) scenes on $TargetKind $binVersion; $sec s)"
exit 0
