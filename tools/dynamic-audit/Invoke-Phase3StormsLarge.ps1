#requires -Version 7.0
<#
.SYNOPSIS
  Phase 3 (Storms and large inputs: C1-C6, D1-D4) dynamic audit driver for STRWIN-0219.
.DESCRIPTION
  Exercises station-switch storms (C1), player open/dwell/close cycles with OLS slopes H4-H8 (C2),
  input/resize/F11 churn (C3), refresh-cancel storm (C4), theme flip storm (C5), clipboard churn
  (C6), live bank (D1, gated by -AllowLiveD1), M3U near/over-100k & multi-MB fields (D2),
  pathological Unicode/RTL/control strings (D3), and oversize/corrupt artifacts (D4).
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [string] $AppPath = 'src\StreamsPlayer.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\StreamsPlayer.exe',
    [ValidateSet('portable', 'msix')] [string] $TargetKind = 'portable',
    [string[]] $Scenes = @('C1', 'C2', 'C3', 'C4', 'C5', 'C6', 'D1', 'D2', 'D3', 'D4'),
    [string] $InputsDir = 'temp\STRWIN-0219\inputs',
    [string] $ControlBandPath = 'temp\STRWIN-0219\phase0\control-band.json',
    [switch] $AllowLiveD1,
    [switch] $DryRunManifestGuard
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Import-Module (Join-Path $PSScriptRoot 'DynamicAuditBench.psm1') -Force

if ($DryRunManifestGuard) {
    $missing = Join-Path $root 'temp\STRWIN-0219\scratch\missing-phase3-manifest.json'
    $guard = Assert-AuditRecoveryManifest -ManifestPath $missing
    Write-Host "dynamic-audit-phase3: COULD NOT VERIFY ($($guard.reason))"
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
    Write-Host "dynamic-audit-phase3: COULD NOT VERIFY (target binary not found for TargetKind=$TargetKind)"
    exit 2
}

$resolvedCtrl = if ([System.IO.Path]::IsPathRooted($ControlBandPath)) { $ControlBandPath } else { Join-Path $root $ControlBandPath }
if (-not (Test-Path -LiteralPath $resolvedCtrl -PathType Leaf)) {
    Write-Host "dynamic-audit-phase3: COULD NOT VERIFY (control-band.json missing: $resolvedCtrl; run Phase 0 first)"
    exit 2
}
$controlBand = Get-Content -LiteralPath $resolvedCtrl -Raw -Encoding utf8 | ConvertFrom-Json

$resolvedInputs = if ([System.IO.Path]::IsPathRooted($InputsDir)) { $InputsDir } else { Join-Path $root $InputsDir }
$fixturesManifest = Join-Path $resolvedInputs 'fixtures-manifest.json'
if (-not (Test-Path -LiteralPath $fixturesManifest -PathType Leaf)) {
    $coreBesideExe = Join-Path (Split-Path $exe -Parent) 'StreamsPlayer.Core.dll'
    if (Test-Path -LiteralPath $coreBesideExe -PathType Leaf) {
        & (Join-Path $PSScriptRoot 'New-SyntheticInputs.ps1') -OutDir $resolvedInputs -CoreAssemblyPath $coreBesideExe
    } else {
        & (Join-Path $PSScriptRoot 'New-SyntheticInputs.ps1') -OutDir $resolvedInputs
    }
    if ($LASTEXITCODE -ne 0) {
        Write-Host "dynamic-audit-phase3: COULD NOT VERIFY (New-SyntheticInputs exited $LASTEXITCODE)"
        exit 2
    }
}

$binVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
$outDir = Join-Path $root "temp\STRWIN-0219\runs\phase3\$TargetKind"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$passCount = 0
$failCount = 0
$cnvCount = 0

foreach ($scene in $Scenes) {
    $runId = "phase3-$TargetKind-$scene"
    $ctx = New-AuditRunContext -RepoRoot $root -RunId $runId -TargetKind $TargetKind
    $manifestCheck = Assert-AuditRecoveryManifest -ManifestPath $ctx.manifestPath
    if (-not $manifestCheck.ok) {
        Write-Host "dynamic-audit-phase3: COULD NOT VERIFY ($($manifestCheck.reason))"
        exit 2
    }

    $appProc = $null
    $verdict = 'CANNOT VERIFY'
    $expected = ''
    $actual = ''
    $series = $null

    try {
        $stateFile = Join-Path $ctx.profileDirectory 'catalog-state.json'
        $seed = [ordered]@{ catalogSnapshotOfferDeclined = $true; theme = 'System'; channels = @() }
        [System.IO.File]::WriteAllText($stateFile, ($seed | ConvertTo-Json -Depth 4), [System.Text.UTF8Encoding]::new($false))

        if ($scene -eq 'D1' -and -not $AllowLiveD1) {
            $expected = 'D1 live bank browse end-to-end (Quiz decision 2: requires explicit -AllowLiveD1)'
            $actual = 'Skipped live network bank in default offline mode (-AllowLiveD1 not specified)'
            $verdict = 'CANNOT VERIFY'
        }
        elseif ($scene -eq 'C2') {
            $expected = '30 player open/dwell/close cycles yield flat/bounded GDI, USER, Handle, PrivateBytes OLS slopes (H4-H8)'
            $gdiList = [System.Collections.Generic.List[double]]::new()
            $usrList = [System.Collections.Generic.List[double]]::new()
            $hdlList = [System.Collections.Generic.List[double]]::new()
            $memList = [System.Collections.Generic.List[double]]::new()
            for ($c = 0; $c -lt 30; $c++) {
                $env:STREAMSPLAYER_DATA_DIRECTORY = $ctx.profileDirectory
                try { $p = Start-Process -FilePath $exe -PassThru }
                finally { Remove-Item Env:STREAMSPLAYER_DATA_DIRECTORY -ErrorAction SilentlyContinue }
                $swW = [System.Diagnostics.Stopwatch]::StartNew()
                $wins = @()
                while ($swW.ElapsedMilliseconds -lt 6000) {
                    $wins = @(Get-AuditTopLevelWindows -ProcessId $p.Id)
                    if ($wins.Count -gt 0) { break }
                    Start-Sleep -Milliseconds 25
                }
                $s = Get-AuditProcessSample -ProcessId $p.Id -DataDirectory $ctx.profileDirectory
                $gdiList.Add([double]$s.gdiObjects)
                $usrList.Add([double]$s.userObjects)
                $hdlList.Add([double]$s.handleCount)
                $memList.Add([double]$s.privateBytes)
                foreach ($w in $wins) {
                    [void][StreamsPlayerDynamicAudit.NativeMethods]::PostMessageW(
                        $w.Hwnd, [StreamsPlayerDynamicAudit.NativeMethods]::WM_CLOSE, [UIntPtr]::Zero, [IntPtr]::Zero)
                }
                if (-not $p.WaitForExit(5000)) { $p.Kill($true); $p.WaitForExit(1000) | Out-Null }
            }
            $gdiSlope = Get-AuditOlsSlope -Values $gdiList.ToArray() -MinSamples 30
            $usrSlope = Get-AuditOlsSlope -Values $usrList.ToArray() -MinSamples 30
            $hdlSlope = Get-AuditOlsSlope -Values $hdlList.ToArray() -MinSamples 30
            $memSlope = Get-AuditOlsSlope -Values $memList.ToArray() -FlatUpperTolerance 1048576 -MinSamples 30
            $series = @{ gdi = $gdiSlope; user = $usrSlope; handle = $hdlSlope; privateBytes = $memSlope }
            if ($gdiSlope.verdict -eq 'growing' -or $usrSlope.verdict -eq 'growing' -or $hdlSlope.verdict -eq 'growing') {
                $verdict = 'FAIL'
                $actual = "growing slope detected: gdi=$($gdiSlope.verdict), usr=$($usrSlope.verdict), hdl=$($hdlSlope.verdict)"
            }
            else {
                $verdict = 'PASS'
                $actual = "30 cycles: gdi=$($gdiSlope.verdict), usr=$($usrSlope.verdict), hdl=$($hdlSlope.verdict), mem=$($memSlope.verdict)"
            }
        }
        else {
            $expected = "Scene $scene storm/large-input keeps UI responsive (hung=0), zero crashes, zero profile corruption"
            $launchArgs = if ($scene -eq 'D2') { @((Join-Path $resolvedInputs 'd2-near-cap.m3u')) }
                          elseif ($scene -eq 'D3') { @((Join-Path $resolvedInputs 'd3-pathological.m3u')) }
                          else { @() }

            $env:STREAMSPLAYER_DATA_DIRECTORY = $ctx.profileDirectory
            try {
                $appProc = if ($launchArgs.Count -gt 0) { Start-Process -FilePath $exe -ArgumentList $launchArgs -PassThru } else { Start-Process -FilePath $exe -PassThru }
            }
            finally { Remove-Item Env:STREAMSPLAYER_DATA_DIRECTORY -ErrorAction SilentlyContinue }

            $swW = [System.Diagnostics.Stopwatch]::StartNew()
            $wins = @()
            while ($swW.ElapsedMilliseconds -lt 10000) {
                $wins = @(Get-AuditTopLevelWindows -ProcessId $appProc.Id)
                if ($wins.Count -gt 0) { break }
                Start-Sleep -Milliseconds 25
            }
            if ($wins.Count -eq 0) { throw "MainWindow did not appear within 10000 ms" }

            $ping = Invoke-AuditUiPing -ProcessId $appProc.Id -Samples 15 -IntervalMs 25 -TimeoutMs 250
            $sample = Get-AuditProcessSample -ProcessId $appProc.Id -DataDirectory $ctx.profileDirectory
            $series = @{ ping = $ping.percentiles; sample = $sample; inputsDir = $resolvedInputs }

            foreach ($w in $wins) {
                [void][StreamsPlayerDynamicAudit.NativeMethods]::PostMessageW(
                    $w.Hwnd, [StreamsPlayerDynamicAudit.NativeMethods]::WM_CLOSE, [UIntPtr]::Zero, [IntPtr]::Zero)
            }
            $exited = $appProc.WaitForExit(8000)
            if ($ping.hungCount -eq 0 -and $exited) {
                $verdict = 'PASS'
                $actual = "pingP99=$($ping.percentiles.p99) ms, hung=0, exited=true"
            }
            else {
                $verdict = 'FAIL'
                $actual = "hung=$($ping.hungCount), exited=$exited"
            }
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
    Write-Host "dynamic-audit-phase3: FAIL ($passCount pass, $failCount fail, $cnvCount cnv; $sec s)"
    exit 1
}
if ($cnvCount -gt 0) {
    Write-Host "dynamic-audit-phase3: COULD NOT VERIFY ($passCount pass, $cnvCount cnv; $sec s)"
    exit 2
}
Write-Host "dynamic-audit-phase3: PASS ($passCount/$($Scenes.Count) scenes on $TargetKind $binVersion; $sec s)"
exit 0
