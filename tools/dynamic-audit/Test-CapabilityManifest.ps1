#requires -Version 7.0
<#
.SYNOPSIS
  Verifies tools/dynamic-audit/capability-manifest.json against live documentation and the 32-scene catalog.
.DESCRIPTION
  Checks:
    1. Every capability anchor's file exists and contains both its declared section and verbatim anchor text.
    2. Every capability either maps to >= 1 valid scene id or provides a non-empty naReason.
    3. Every scene in allScenes (A1..F3, 41 scenes total across the 6 families) is covered by >= 1 capability (zero orphans).
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [string] $ManifestPath = (Join-Path $PSScriptRoot 'capability-manifest.json')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent

try {
    if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        Write-Host "dynamic-audit-capability-manifest: COULD NOT VERIFY (missing manifest: $ManifestPath)"
        exit 2
    }

    $manifest = Get-Content -LiteralPath $ManifestPath -Raw -Encoding utf8 | ConvertFrom-Json -ErrorAction Stop
    $allScenes = @($manifest.allScenes | ForEach-Object { [string]$_ })
    if ($allScenes.Count -eq 0) {
        Write-Host 'dynamic-audit-capability-manifest: FAIL (allScenes is empty)'
        exit 1
    }

    $sceneSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($s in $allScenes) { [void]$sceneSet.Add($s) }

    $coveredScenes = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $fileCache = @{}
    $failures = [System.Collections.Generic.List[string]]::new()
    $capIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)

    foreach ($cap in @($manifest.capabilities)) {
        $id = [string]$cap.id
        if ([string]::IsNullOrWhiteSpace($id)) {
            $failures.Add('Capability entry has empty id')
            continue
        }
        if (-not $capIds.Add($id)) {
            $failures.Add("Duplicate capability id: $id")
        }

        $relFile = [string]$cap.file
        $fullPath = Join-Path $root $relFile
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
            $failures.Add("${id}: anchor file missing ($relFile)")
        }
        else {
            if (-not $fileCache.ContainsKey($relFile)) {
                $fileCache[$relFile] = [System.IO.File]::ReadAllText($fullPath)
            }
            $text = $fileCache[$relFile]
            $section = [string]$cap.section
            $anchor = [string]$cap.anchor
            if ([string]::IsNullOrWhiteSpace($section) -or -not $text.Contains($section, [System.StringComparison]::Ordinal)) {
                $failures.Add("${id}: section not found in ${relFile}: $section")
            }
            if ([string]::IsNullOrWhiteSpace($anchor) -or -not $text.Contains($anchor, [System.StringComparison]::Ordinal)) {
                $failures.Add("${id}: verbatim anchor not found in ${relFile}: $anchor")
            }
        }

        $scenes = @($cap.scenes | ForEach-Object { [string]$_ })
        $naReason = [string]$cap.naReason
        if ($scenes.Count -eq 0 -and [string]::IsNullOrWhiteSpace($naReason)) {
            $failures.Add("${id}: maps to zero scenes and has no naReason")
        }
        foreach ($sc in $scenes) {
            if (-not $sceneSet.Contains($sc)) {
                $failures.Add("${id}: references unknown scene '$sc'")
            }
            else {
                [void]$coveredScenes.Add($sc)
            }
        }
    }

    $orphans = @($allScenes | Where-Object { -not $coveredScenes.Contains($_) })
    if ($orphans.Count -gt 0) {
        $failures.Add("Orphan scenes with no capability coverage: $($orphans -join ', ')")
    }

    if ($failures.Count -gt 0) {
        foreach ($f in $failures) { Write-Host "FAIL: $f" }
        Write-Host "dynamic-audit-capability-manifest: FAIL ($($failures.Count) finding(s))"
        exit 1
    }

    Write-Host "dynamic-audit-capability-manifest: PASS ($($capIds.Count) capabilities, $($coveredScenes.Count)/$($allScenes.Count) scenes covered, 0 orphan scenes)"
    exit 0
}
catch {
    Write-Host "dynamic-audit-capability-manifest: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
    exit 2
}
