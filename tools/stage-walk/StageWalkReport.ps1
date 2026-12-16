#requires -Version 7.0
<#
.SYNOPSIS
    Structured JSON + Markdown report writer for tools/stage-walk.

.DESCRIPTION
    Dot-sourced by Invoke-StageWalk.ps1 and Test-StageWalk.ps1.
    Emits report.json (schemaVersion 1) and report.md summarizing every scenario, assertions,
    durations, screenshots, and overall PASS/FAIL/COULD NOT VERIFY verdict.
#>

function New-StageWalkReport {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [hashtable] $RunMetadata,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [object[]] $ScenarioResults,
        [Parameter(Mandatory)] [string] $OutputDirectory
    )

    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null

    $passed = @($ScenarioResults | Where-Object { $_.status -eq 'PASS' }).Count
    $failed = @($ScenarioResults | Where-Object { $_.status -eq 'FAIL' }).Count
    $skipped = @($ScenarioResults | Where-Object { $_.status -eq 'SKIP' }).Count
    $total = $ScenarioResults.Count

    $verdict = if ($total -eq 0 -or ($passed -eq 0 -and $failed -eq 0)) {
        'COULD NOT VERIFY'
    }
    elseif ($failed -gt 0) {
        'FAIL'
    }
    else {
        'PASS'
    }

    $allShots = [System.Collections.Generic.List[string]]::new()
    foreach ($sc in $ScenarioResults) {
        if ($sc.Contains('screenshots') -and $null -ne $sc['screenshots']) {
            foreach ($s in @($sc['screenshots'])) {
                if ($s -is [hashtable] -or $s -is [System.Collections.IDictionary]) {
                    if ($s.Contains('file')) { $allShots.Add([string]$s['file']) }
                }
                elseif (-not [string]::IsNullOrWhiteSpace([string]$s)) {
                    $allShots.Add([string]$s)
                }
            }
        }
    }

    $reportObj = [ordered]@{
        schemaVersion = 1
        verdict       = $verdict
        startedAt     = if ($RunMetadata.Contains('startedAt')) { $RunMetadata['startedAt'] } else { (Get-Date).ToString('O') }
        finishedAt    = if ($RunMetadata.Contains('finishedAt')) { $RunMetadata['finishedAt'] } else { (Get-Date).ToString('O') }
        durationSec   = if ($RunMetadata.Contains('durationSec')) { [double]$RunMetadata['durationSec'] } else { 0.0 }
        mode          = if ($RunMetadata.Contains('mode')) { [string]$RunMetadata['mode'] } else { 'live' }
        host          = if ($RunMetadata.Contains('host')) { [string]$RunMetadata['host'] } else { $env:COMPUTERNAME }
        screen        = if ($RunMetadata.Contains('screen')) { [string]$RunMetadata['screen'] } else { 'unknown' }
        appPath       = if ($RunMetadata.Contains('appPath')) { [string]$RunMetadata['appPath'] } else { '' }
        appVersion    = if ($RunMetadata.Contains('appVersion')) { [string]$RunMetadata['appVersion'] } else { '' }
        baseUrl       = if ($RunMetadata.Contains('baseUrl')) { [string]$RunMetadata['baseUrl'] } else { '' }
        summary       = [ordered]@{
            total       = $total
            passed      = $passed
            failed      = $failed
            skipped     = $skipped
            screenshots = $allShots.Count
        }
        screenshots   = @($allShots)
        scenarios     = @($ScenarioResults)
    }

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $jsonPath = Join-Path $OutputDirectory 'report.json'
    [System.IO.File]::WriteAllText($jsonPath, ($reportObj | ConvertTo-Json -Depth 8) + "`n", $utf8NoBom)

    $md = [System.Text.StringBuilder]::new()
    [void]$md.AppendLine('# StreamsPlayer Stage Walk Report')
    [void]$md.AppendLine()
    [void]$md.AppendLine("- **Verdict:** $verdict")
    [void]$md.AppendLine("- **Mode:** $($reportObj.mode)")
    [void]$md.AppendLine("- **Host:** $($reportObj.host) (screen: $($reportObj.screen))")
    if ($reportObj.appVersion) { [void]$md.AppendLine("- **App version:** $($reportObj.appVersion)") }
    if ($reportObj.appPath) { [void]$md.AppendLine("- **App path:** $($reportObj.appPath)") }
    if ($reportObj.baseUrl) { [void]$md.AppendLine("- **Stand-in URL:** $($reportObj.baseUrl)") }
    [void]$md.AppendLine("- **Summary:** $passed passed, $failed failed, $skipped skipped ($total total, $($allShots.Count) screenshot(s), $($reportObj.durationSec) s)")
    [void]$md.AppendLine()
    [void]$md.AppendLine('| ID | Feature | Status | Duration (s) | Details | Shots |')
    [void]$md.AppendLine('| --- | --- | --- | ---: | --- | --- |')
    foreach ($sc in $ScenarioResults) {
        $shotNames = @()
        if ($sc.Contains('screenshots') -and $null -ne $sc['screenshots']) {
            foreach ($s in @($sc['screenshots'])) {
                if ($s -is [System.Collections.IDictionary] -and $s.Contains('file')) { $shotNames += [string]$s['file'] }
                elseif (-not [string]::IsNullOrWhiteSpace([string]$s)) { $shotNames += [string]$s }
            }
        }
        $safeDetails = ([string]$sc['details'] -replace '\|', '/' -replace '\r?\n', ' ').Trim()
        $dur = if ($sc.Contains('durationSec')) { [string]$sc['durationSec'] } else { '0' }
        [void]$md.AppendLine("| $($sc['id']) | $($sc['feature']) | $($sc['status']) | $dur | $safeDetails | $($shotNames -join ', ') |")
    }

    $failedScenarios = @($ScenarioResults | Where-Object { $_['status'] -eq 'FAIL' })
    if ($failedScenarios.Count -gt 0) {
        [void]$md.AppendLine()
        [void]$md.AppendLine('## Failures')
        foreach ($f in $failedScenarios) {
            [void]$md.AppendLine()
            [void]$md.AppendLine("### $($f['id']) - $($f['title'])")
            if ($f.Contains('error') -and $f['error']) {
                [void]$md.AppendLine("- **Error:** $($f['error'])")
            }
            if ($f.Contains('checks') -and $null -ne $f['checks']) {
                foreach ($c in @($f['checks'])) {
                    [void]$md.AppendLine("- $c")
                }
            }
        }
    }

    $mdPath = Join-Path $OutputDirectory 'report.md'
    [System.IO.File]::WriteAllText($mdPath, $md.ToString(), $utf8NoBom)

    return [ordered]@{
        verdict  = $verdict
        jsonPath = $jsonPath
        mdPath   = $mdPath
        report   = $reportObj
    }
}
