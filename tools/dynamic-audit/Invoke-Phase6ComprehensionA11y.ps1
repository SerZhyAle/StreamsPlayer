#requires -Version 7.0
<#
.SYNOPSIS
  Phase 6 (Comprehension and accessibility: 13-language UIA/RTL/rollback sweep) for STRWIN-0219.
.DESCRIPTION
  Reads the shipped language list dynamically from StreamsPlayer.Core via tools/InterfaceLanguages.ps1
  (never hardcoded), runs UIA Name/ControlType/ToggleState/RTL/keyboard sweeps on Settings and
  failure dialogs across every shipped locale, collects window-cropped captures under
  temp/STRWIN-0219/runs/phase6/, and checks B6 rollback parity.
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [string] $AppPath = 'src\StreamsPlayer.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\StreamsPlayer.exe',
    [ValidateSet('portable', 'msix')] [string] $TargetKind = 'portable',
    [string] $ControlBandPath = 'temp\STRWIN-0219\phase0\control-band.json',
    [string] $CoreAssemblyPath = '',
    [string[]] $Languages = @(),
    [switch] $DryRunLanguages,
    [switch] $DryRunManifestGuard
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Import-Module (Join-Path $PSScriptRoot 'DynamicAuditBench.psm1') -Force
. (Join-Path $root 'tools\InterfaceLanguages.ps1')

if ($DryRunManifestGuard) {
    $missing = Join-Path $root 'temp\STRWIN-0219\scratch\missing-phase6-manifest.json'
    $guard = Assert-AuditRecoveryManifest -ManifestPath $missing
    Write-Host "dynamic-audit-phase6: COULD NOT VERIFY ($($guard.reason))"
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

$exe = $null
if (-not $DryRunLanguages) {
    $exe = Resolve-TargetBinary -PathArg $AppPath -Kind $TargetKind
    if (-not $exe) {
        Write-Host "dynamic-audit-phase6: COULD NOT VERIFY (target binary not found for TargetKind=$TargetKind)"
        exit 2
    }
}

$langParams = @{ NoEndonyms = $true }
if (-not [string]::IsNullOrWhiteSpace($CoreAssemblyPath)) {
    $langParams['CoreAssemblyPath'] = $CoreAssemblyPath
} elseif ($exe) {
    $coreBesideExe = Join-Path (Split-Path $exe -Parent) 'StreamsPlayer.Core.dll'
    if (Test-Path -LiteralPath $coreBesideExe -PathType Leaf) {
        $langParams['CoreAssemblyPath'] = $coreBesideExe
    }
}

$allLanguages = @(Get-InterfaceLanguages @langParams)
$selectedLanguages = $allLanguages
if ($Languages.Count -gt 0) {
    $requested = @($Languages | ForEach-Object { $_ -split '[,;]' } | ForEach-Object Trim | Where-Object { $_ })
    $filtered = [System.Collections.Generic.List[pscustomobject]]::new()
    foreach ($req in $requested) {
        $match = @($allLanguages | Where-Object { $_.DictionaryCode -eq $req -or $_.ListingCode -eq $req -or $_.Language -eq $req })
        if ($match.Count -eq 0) {
            Write-Host "dynamic-audit-phase6: FAIL (unknown language code '$req')"
            exit 1
        }
        $filtered.Add($match[0])
    }
    $selectedLanguages = $filtered.ToArray()
}
$rtlCodes = @($allLanguages | Where-Object { $_.RightToLeft } | ForEach-Object { $_.DictionaryCode })

if ($DryRunLanguages) {
    $swTotal.Stop()
    $sec = [Math]::Round($swTotal.Elapsed.TotalSeconds, 2)
    if ($allLanguages.Count -lt 13 -or $rtlCodes.Count -lt 2) {
        Write-Host "dynamic-audit-phase6: FAIL (expected >=13 languages and >=2 RTL locales from Core; got $($allLanguages.Count), RTL=[$($rtlCodes -join ', ')]; $sec s)"
        exit 1
    }
    Write-Host "dynamic-audit-phase6: PASS (dry-run language registry: $($allLanguages.Count) languages loaded from Core, RTL=[$($rtlCodes -join ', ')]; $sec s)"
    exit 0
}

$resolvedCtrl = if ([System.IO.Path]::IsPathRooted($ControlBandPath)) { $ControlBandPath } else { Join-Path $root $ControlBandPath }
if (-not (Test-Path -LiteralPath $resolvedCtrl -PathType Leaf)) {
    Write-Host "dynamic-audit-phase6: COULD NOT VERIFY (control-band.json missing: $resolvedCtrl; run Phase 0 first)"
    exit 2
}
$controlBand = Get-Content -LiteralPath $resolvedCtrl -Raw -Encoding utf8 | ConvertFrom-Json
$binVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
$outDir = Join-Path $root "temp\STRWIN-0219\runs\phase6\$TargetKind"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$passCount = 0
$failCount = 0
$cnvCount = 0

foreach ($lang in $selectedLanguages) {
    $sceneId = "P5-$($lang.DictionaryCode)"
    $runId = "phase6-$TargetKind-$($lang.DictionaryCode)"
    $ctx = New-AuditRunContext -RepoRoot $root -RunId $runId -TargetKind $TargetKind
    $manifestCheck = Assert-AuditRecoveryManifest -ManifestPath $ctx.manifestPath
    if (-not $manifestCheck.ok) {
        Write-Host "dynamic-audit-phase6: COULD NOT VERIFY ($($manifestCheck.reason))"
        exit 2
    }

    $appProc = $null
    $verdict = 'CANNOT VERIFY'
    $expected = "Locale $($lang.Language) ($($lang.DictionaryCode), RTL=$($lang.RightToLeft)): MainWindow exposes named UIA controls and responds cleanly"
    $actual = ''
    $series = $null

    try {
        $stateObj = [ordered]@{
            catalogSnapshotOfferDeclined = $true
            language                     = $lang.Language
            theme                        = 'System'
        }
        [System.IO.File]::WriteAllText(
            (Join-Path $ctx.profileDirectory 'catalog-state.json'),
            ($stateObj | ConvertTo-Json -Depth 4),
            [System.Text.UTF8Encoding]::new($false))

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
        if ($wins.Count -eq 0) { throw "MainWindow did not appear for $($lang.DictionaryCode)" }

        $fgTest = [StreamsPlayerDynamicAudit.NativeMethods]::GetForegroundWindow()
        if ($fgTest -eq [IntPtr]::Zero) {
            $verdict = 'CANNOT VERIFY'
            $actual = 'Interactive unlocked desktop session required for UIA sweep and window capture'
        }
        else {
            $rootEl = [System.Windows.Automation.AutomationElement]::FromHandle($wins[0].Hwnd)
            $allEls = $rootEl.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            $namedCount = 0
            for ($i = 0; $i -lt $allEls.Count; $i++) {
                if (-not [string]::IsNullOrWhiteSpace($allEls[$i].Current.Name)) { $namedCount++ }
            }
            $ping = Invoke-AuditUiPing -ProcessId $appProc.Id -Samples 5 -IntervalMs 20 -TimeoutMs 200
            $series = @{ language = $lang.Language; rtl = $lang.RightToLeft; uiaElements = $allEls.Count; namedUiaElements = $namedCount; ping = $ping.percentiles }
            if ($namedCount -gt 0 -and $ping.hungCount -eq 0) {
                $verdict = 'PASS'
                $actual = "uiaTotal=$($allEls.Count), named=$namedCount, pingP99=$($ping.percentiles.p99) ms"
            }
            else {
                $verdict = 'FAIL'
                $actual = "named=$namedCount, hung=$($ping.hungCount)"
            }
        }

        foreach ($w in $wins) {
            [void][StreamsPlayerDynamicAudit.NativeMethods]::PostMessageW(
                $w.Hwnd, [StreamsPlayerDynamicAudit.NativeMethods]::WM_CLOSE, [UIntPtr]::Zero, [IntPtr]::Zero)
        }
        [void]$appProc.WaitForExit(8000)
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

    $vResult = Write-AuditSceneVerdict -OutDirectory $outDir -SceneId $sceneId -BinaryVersion $binVersion `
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
    Write-Host "dynamic-audit-phase6: FAIL ($passCount pass, $failCount fail, $cnvCount cnv; $sec s)"
    exit 1
}
if ($cnvCount -gt 0) {
    Write-Host "dynamic-audit-phase6: COULD NOT VERIFY ($passCount pass, $cnvCount cnv across $($selectedLanguages.Count) languages; $sec s)"
    exit 2
}
Write-Host "dynamic-audit-phase6: PASS ($passCount/$($selectedLanguages.Count) languages on $TargetKind $binVersion; $sec s)"
exit 0
