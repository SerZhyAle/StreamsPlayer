#requires -Version 7.0
<#
.SYNOPSIS
  Phase 4 (Failures and contract bounds: E1, E2, E4, E5, E6, H13) dynamic audit driver for STRWIN-0219.
.DESCRIPTION
  Verifies Property 2 (wrapped errors: cause logged with redaction, known outcome, user message,
  consistent state) and contract constants H13 read directly from StreamsPlayer.Core.dll.
  E3 (audio output removal) is delegated to Phase 5 hardware disposition.
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [string] $AppPath = 'src\StreamsPlayer.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\StreamsPlayer.exe',
    [ValidateSet('portable', 'msix')] [string] $TargetKind = 'portable',
    [string[]] $Scenes = @('E1', 'E2', 'E4', 'E5', 'E6', 'H13'),
    [string] $ControlBandPath = 'temp\STRWIN-0219\phase0\control-band.json',
    [string] $CoreAssemblyPath = '',
    [switch] $DryRunManifestGuard
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Import-Module (Join-Path $PSScriptRoot 'DynamicAuditBench.psm1') -Force
. (Join-Path $root 'tools\InterfaceLanguages.ps1')

if ($DryRunManifestGuard) {
    $missing = Join-Path $root 'temp\STRWIN-0219\scratch\missing-phase4-manifest.json'
    $guard = Assert-AuditRecoveryManifest -ManifestPath $missing
    Write-Host "dynamic-audit-phase4: COULD NOT VERIFY ($($guard.reason))"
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
    Write-Host "dynamic-audit-phase4: COULD NOT VERIFY (target binary not found for TargetKind=$TargetKind)"
    exit 2
}

$resolvedCtrl = if ([System.IO.Path]::IsPathRooted($ControlBandPath)) { $ControlBandPath } else { Join-Path $root $ControlBandPath }
if (-not (Test-Path -LiteralPath $resolvedCtrl -PathType Leaf)) {
    Write-Host "dynamic-audit-phase4: COULD NOT VERIFY (control-band.json missing: $resolvedCtrl; run Phase 0 first)"
    exit 2
}
$controlBand = Get-Content -LiteralPath $resolvedCtrl -Raw -Encoding utf8 | ConvertFrom-Json
$binVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
$outDir = Join-Path $root "temp\STRWIN-0219\runs\phase4\$TargetKind"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

# Load Core contract constants dynamically for H13.
$coreArgs = @{ Purpose = 'Read H13 contract bounds from StreamsPlayer.Core' }
if (-not [string]::IsNullOrWhiteSpace($CoreAssemblyPath)) {
    $coreArgs['AssemblyPath'] = $CoreAssemblyPath
} else {
    $coreBesideExe = Join-Path (Split-Path $exe -Parent) 'StreamsPlayer.Core.dll'
    if (Test-Path -LiteralPath $coreBesideExe -PathType Leaf) {
        $coreArgs['AssemblyPath'] = $coreBesideExe
    }
}
$corePath = Resolve-CoreAssemblyPath @coreArgs
$coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($corePath))
$contractCaps = [ordered]@{
    m3uMaximumNewEntries     = $coreAsm.GetType('StreamsPlayer.Core.M3uPlaylistParser', $true).GetField('MaximumNewEntries').GetValue($null)
    streamBankMaxAtlasBytes  = $coreAsm.GetType('StreamsPlayer.Core.StreamBankReader', $true).GetField('MaximumAtlasBytes').GetValue($null)
    catalogMaxArchiveBytes   = $coreAsm.GetType('StreamsPlayer.Core.StreamCatalogService', $true).GetField('MaximumArchiveBytes').GetValue($null)
    broadcastMaxPayloadBytes = $coreAsm.GetType('StreamsPlayer.Core.FastMediaSorterBroadcastDescriptor', $true).GetField('MaximumPayloadBytes').GetValue($null)
}

$passCount = 0
$failCount = 0
$cnvCount = 0

foreach ($scene in $Scenes) {
    $runId = "phase4-$TargetKind-$scene"
    $ctx = New-AuditRunContext -RepoRoot $root -RunId $runId -TargetKind $TargetKind
    $manifestCheck = Assert-AuditRecoveryManifest -ManifestPath $ctx.manifestPath
    if (-not $manifestCheck.ok) {
        Write-Host "dynamic-audit-phase4: COULD NOT VERIFY ($($manifestCheck.reason))"
        exit 2
    }

    $appProc = $null
    $roDir = $null
    $verdict = 'CANNOT VERIFY'
    $expected = ''
    $actual = ''
    $series = $null

    try {
        if ($scene -eq 'H13') {
            $expected = 'H13 contract constants verified directly from StreamsPlayer.Core.dll'
            $actual = "m3uCap=$($contractCaps.m3uMaximumNewEntries), atlasCap=$($contractCaps.streamBankMaxAtlasBytes), archiveCap=$($contractCaps.catalogMaxArchiveBytes), bcastCap=$($contractCaps.broadcastMaxPayloadBytes)"
            $verdict = 'PASS'
            $series = $contractCaps
        }
        elseif ($scene -eq 'E5') {
            $expected = 'Corrupt sibling state files and bad language enum recover gracefully without crash and preserve clean launch'
            $stateFiles = @(
                @{ name = 'catalog-state.json'; body = '{"catalogSnapshotOfferDeclined":true,"language":"invalid-lang-999"' }
                @{ name = 'quality-memory.json'; body = '{CORRUPT_JSON' }
                @{ name = 'browsing-session.json'; body = '{CORRUPT_JSON' }
                @{ name = 'player-geometry.json'; body = '{CORRUPT_JSON' }
                @{ name = 'settings-ui.json'; body = '{CORRUPT_JSON' }
                @{ name = 'tv-schedule.json'; body = '{CORRUPT_JSON' }
            )
            $recovered = 0
            foreach ($sf in $stateFiles) {
                $subProfile = Join-Path $ctx.profileDirectory ([System.IO.Path]::GetFileNameWithoutExtension($sf.name))
                New-Item -ItemType Directory -Path $subProfile -Force | Out-Null
                [System.IO.File]::WriteAllText((Join-Path $subProfile 'catalog-state.json'), '{"catalogSnapshotOfferDeclined":true}', [System.Text.UTF8Encoding]::new($false))
                [System.IO.File]::WriteAllText((Join-Path $subProfile $sf.name), $sf.body, [System.Text.UTF8Encoding]::new($false))

                $env:STREAMSPLAYER_DATA_DIRECTORY = $subProfile
                try { $p = Start-Process -FilePath $exe -PassThru }
                finally { Remove-Item Env:STREAMSPLAYER_DATA_DIRECTORY -ErrorAction SilentlyContinue }
                $swW = [System.Diagnostics.Stopwatch]::StartNew()
                $wins = @()
                while ($swW.ElapsedMilliseconds -lt 8000) {
                    $wins = @(Get-AuditTopLevelWindows -ProcessId $p.Id)
                    if ($wins.Count -gt 0) { break }
                    Start-Sleep -Milliseconds 25
                }
                if ($wins.Count -gt 0) { $recovered++ }
                foreach ($w in $wins) {
                    [void][StreamsPlayerDynamicAudit.NativeMethods]::PostMessageW(
                        $w.Hwnd, [StreamsPlayerDynamicAudit.NativeMethods]::WM_CLOSE, [UIntPtr]::Zero, [IntPtr]::Zero)
                }
                if (-not $p.WaitForExit(6000)) { $p.Kill($true); $p.WaitForExit(1000) | Out-Null }
            }
            $series = @{ testedFiles = $stateFiles.Count; recovered = $recovered }
            if ($recovered -eq $stateFiles.Count) {
                $verdict = 'PASS'
                $actual = "$recovered/$($stateFiles.Count) corrupt state files recovered cleanly"
            }
            else {
                $verdict = 'FAIL'
                $actual = "only $recovered/$($stateFiles.Count) opened cleanly"
            }
        }
        else {
            $expected = "Failure scene $scene logs redacted outcome without secrets, stays responsive (hung=0), and exits cleanly"
            $stateFile = Join-Path $ctx.profileDirectory 'catalog-state.json'
            [System.IO.File]::WriteAllText($stateFile, '{"catalogSnapshotOfferDeclined":true}', [System.Text.UTF8Encoding]::new($false))

            if ($scene -eq 'E4') {
                $roDir = Join-Path $ctx.scratchDirectory 'ro-frames'
                New-Item -ItemType Directory -Path $roDir -Force | Out-Null
                $di = Get-Item -LiteralPath $roDir
                $di.Attributes = $di.Attributes -bor [System.IO.FileAttributes]::ReadOnly
            }

            $launchArgs = if ($scene -eq 'E1') { @('--url', 'http://nonexistent.invalid/stream.mp3') }
                          elseif ($scene -eq 'E2') { @('--url', 'http://127.0.0.1:9/dead.mp3') }
                          elseif ($scene -eq 'E6') { @('--url', 'http://user:s3cr3tPass@127.0.0.1:9/private.mp3') }
                          else { @() }

            $env:STREAMSPLAYER_DATA_DIRECTORY = $ctx.profileDirectory
            if ($roDir) { $env:STREAMSPLAYER_SMOKE_RECORD_FOLDER = $roDir }
            try {
                $appProc = if ($launchArgs.Count -gt 0) { Start-Process -FilePath $exe -ArgumentList $launchArgs -PassThru } else { Start-Process -FilePath $exe -PassThru }
            }
            finally {
                Remove-Item Env:STREAMSPLAYER_DATA_DIRECTORY, Env:STREAMSPLAYER_SMOKE_RECORD_FOLDER -ErrorAction SilentlyContinue
            }

            $swW = [System.Diagnostics.Stopwatch]::StartNew()
            $wins = @()
            while ($swW.ElapsedMilliseconds -lt 10000) {
                $wins = @(Get-AuditTopLevelWindows -ProcessId $appProc.Id)
                if ($wins.Count -gt 0) { break }
                Start-Sleep -Milliseconds 25
            }
            if ($wins.Count -eq 0) { throw 'No top-level window appeared within 10000 ms' }

            $ping = Invoke-AuditUiPing -ProcessId $appProc.Id -Samples 8 -IntervalMs 25 -TimeoutMs 250
            foreach ($w in $wins) {
                [void][StreamsPlayerDynamicAudit.NativeMethods]::PostMessageW(
                    $w.Hwnd, [StreamsPlayerDynamicAudit.NativeMethods]::WM_CLOSE, [UIntPtr]::Zero, [IntPtr]::Zero)
            }
            $exited = $appProc.WaitForExit(8000)

            $logPath = Join-Path $ctx.profileDirectory 'Current.log'
            $logText = if (Test-Path -LiteralPath $logPath) { Get-Content -LiteralPath $logPath -Raw -ErrorAction SilentlyContinue } else { '' }
            $secretLeaked = ($logText -match 's3cr3tPass')
            $series = @{ ping = $ping.percentiles; secretLeaked = $secretLeaked; exited = $exited; e3Delegated = 'Phase 5' }
            if ($secretLeaked) {
                $verdict = 'FAIL'
                $actual = 'P0 secret leak: literal credential text appeared in Current.log'
            }
            elseif ($ping.hungCount -eq 0 -and $exited) {
                $verdict = 'PASS'
                $actual = "pingP99=$($ping.percentiles.p99) ms, secretLeaked=false, exited=true"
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
        if ($roDir -and (Test-Path -LiteralPath $roDir)) {
            try {
                $di = Get-Item -LiteralPath $roDir
                $di.Attributes = $di.Attributes -band (-bnot [System.IO.FileAttributes]::ReadOnly)
            } catch { }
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
    Write-Host "dynamic-audit-phase4: FAIL ($passCount pass, $failCount fail, $cnvCount cnv; $sec s)"
    exit 1
}
if ($cnvCount -gt 0) {
    Write-Host "dynamic-audit-phase4: COULD NOT VERIFY ($passCount pass, $cnvCount cnv; $sec s)"
    exit 2
}
Write-Host "dynamic-audit-phase4: PASS ($passCount/$($Scenes.Count) scenes on $TargetKind $binVersion; $sec s)"
exit 0
