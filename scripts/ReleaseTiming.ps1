<#
.SYNOPSIS
    Append-only release step duration recorder and comparison helpers (STRWIN-0426).

.DESCRIPTION
    Dot-sourced by scripts/Invoke-ReleaseTiming.ps1 and optionally by scripts/Invoke-ReleaseGate.ps1.
    Stores one JSON object per line in dev/releases/timings.jsonl with fields:
      version, step, kind (automated|attended), startedUtc, finishedUtc, durationSeconds, outcome, [note].
#>

Set-StrictMode -Version Latest

function Get-ReleaseTimingPath {
    [CmdletBinding()]
    param(
        [string] $Root = (Split-Path $PSScriptRoot -Parent),
        [string] $LogPath
    )
    if ($LogPath) {
        return [IO.Path]::GetFullPath($LogPath)
    }
    return [IO.Path]::GetFullPath((Join-Path $Root 'dev/releases/timings.jsonl'))
}

function Write-ReleaseStepTiming {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $Version,

        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $Step,

        [ValidateSet('automated', 'attended')]
        [string] $Kind = 'automated',

        [string] $StartedUtc,
        [string] $FinishedUtc,
        [Nullable[double]] $DurationSeconds,

        [ValidateSet('PASS', 'FAIL', 'COULD_NOT_VERIFY', 'SKIPPED')]
        [string] $Outcome = 'PASS',

        [string] $Note,
        [string] $Root = (Split-Path $PSScriptRoot -Parent),
        [string] $LogPath
    )

    $cleanVersion = $Version.Trim()
    $cleanStep = $Step.Trim()
    if (-not $cleanVersion) { throw 'Version must not be empty.' }
    if (-not $cleanStep) { throw 'Step must not be empty.' }

    $nowUtc = [DateTimeOffset]::UtcNow
    $startDto = $null
    $finishDto = $null

    if ($StartedUtc) {
        $startDto = [DateTimeOffset]::Parse($StartedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal)
    }
    if ($FinishedUtc) {
        $finishDto = [DateTimeOffset]::Parse($FinishedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal)
    }

    if ($null -eq $startDto -and $null -eq $finishDto) {
        $finishDto = $nowUtc
        $dur = if ($null -ne $DurationSeconds) { [double]$DurationSeconds } else { 0.0 }
        if ($dur -lt 0) { throw "DurationSeconds must be >= 0 (got $dur)." }
        $startDto = $finishDto.AddSeconds(-$dur)
    }
    elseif ($null -ne $startDto -and $null -eq $finishDto) {
        if ($null -ne $DurationSeconds) {
            $dur = [double]$DurationSeconds
            if ($dur -lt 0) { throw "DurationSeconds must be >= 0 (got $dur)." }
            $finishDto = $startDto.AddSeconds($dur)
        }
        else {
            $finishDto = $nowUtc
        }
    }
    elseif ($null -eq $startDto -and $null -ne $finishDto) {
        $dur = if ($null -ne $DurationSeconds) { [double]$DurationSeconds } else { 0.0 }
        if ($dur -lt 0) { throw "DurationSeconds must be >= 0 (got $dur)." }
        $startDto = $finishDto.AddSeconds(-$dur)
    }

    $computedDuration = if ($null -ne $DurationSeconds) {
        [Math]::Round([double]$DurationSeconds, 3)
    }
    else {
        [Math]::Round(($finishDto - $startDto).TotalSeconds, 3)
    }
    if ($computedDuration -lt 0) {
        throw "DurationSeconds must be >= 0 (got $computedDuration)."
    }

    $record = [ordered]@{
        version         = $cleanVersion
        step            = $cleanStep
        kind            = $Kind
        startedUtc      = $startDto.ToUniversalTime().ToString('o')
        finishedUtc     = $finishDto.ToUniversalTime().ToString('o')
        durationSeconds = $computedDuration
        outcome         = $Outcome
    }
    if ($Note -and $Note.Trim()) {
        $record['note'] = $Note.Trim()
    }

    $targetPath = Get-ReleaseTimingPath -Root $Root -LogPath $LogPath
    $parentDir = Split-Path -Path $targetPath -Parent
    if ($parentDir -and -not [IO.Directory]::Exists($parentDir)) {
        [void][IO.Directory]::CreateDirectory($parentDir)
    }

    $jsonLine = ($record | ConvertTo-Json -Compress) + "`n"
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    [IO.File]::AppendAllText($targetPath, $jsonLine, $utf8NoBom)

    return [pscustomobject]$record
}

function Read-ReleaseTimings {
    [CmdletBinding()]
    param(
        [string] $Root = (Split-Path $PSScriptRoot -Parent),
        [string] $LogPath,
        [string] $Version,
        [ValidateSet('', 'automated', 'attended')]
        [string] $Kind = ''
    )

    $targetPath = Get-ReleaseTimingPath -Root $Root -LogPath $LogPath
    if (-not (Test-Path -LiteralPath $targetPath -PathType Leaf)) {
        return @()
    }

    $records = [System.Collections.Generic.List[object]]::new()
    $lineNo = 0
    foreach ($line in [IO.File]::ReadLines($targetPath)) {
        $lineNo++
        $trimmed = $line.Trim()
        if (-not $trimmed) { continue }
        try {
            $obj = $trimmed | ConvertFrom-Json -ErrorAction Stop
        }
        catch {
            throw "Malformed JSON at ${targetPath}:${lineNo}: $($_.Exception.Message)"
        }
        if ($Version -and ([string]$obj.version) -ne $Version) { continue }
        if ($Kind -and ([string]$obj.kind) -ne $Kind) { continue }
        $records.Add($obj)
    }
    return @($records)
}

function Get-ReleaseTimingSummary {
    [CmdletBinding()]
    param(
        [object[]] $Records = @(),
        [string] $Version
    )

    $filtered = @($Records)
    if ($Version) {
        $filtered = @($filtered | Where-Object { ([string]$_.version) -eq $Version })
    }
    if ($filtered.Count -eq 0) {
        return @()
    }

    $versionOrder = [System.Collections.Generic.List[string]]::new()
    $byVersion = @{}
    foreach ($rec in $filtered) {
        $ver = [string]$rec.version
        if (-not $byVersion.ContainsKey($ver)) {
            $versionOrder.Add($ver)
            $byVersion[$ver] = [System.Collections.Generic.List[object]]::new()
        }
        $byVersion[$ver].Add($rec)
    }

    $summaries = [System.Collections.Generic.List[object]]::new()
    foreach ($ver in $versionOrder) {
        $items = @($byVersion[$ver])
        $autoTotal = 0.0
        $attendedTotal = 0.0
        $stepOrder = [System.Collections.Generic.List[string]]::new()
        $stepMap = @{}

        foreach ($item in $items) {
            $dur = [double]$item.durationSeconds
            $itemKind = [string]$item.kind
            if ($itemKind -eq 'attended') {
                $attendedTotal += $dur
            }
            else {
                $autoTotal += $dur
            }

            $key = "$([string]$item.step)|$itemKind"
            if (-not $stepMap.ContainsKey($key)) {
                $stepOrder.Add($key)
                $stepMap[$key] = [ordered]@{
                    step            = [string]$item.step
                    kind            = $itemKind
                    runs            = 0
                    durationSeconds = 0.0
                    lastOutcome     = [string]$item.outcome
                }
            }
            $entry = $stepMap[$key]
            $entry.runs += 1
            $entry.durationSeconds = [Math]::Round($entry.durationSeconds + $dur, 3)
            $entry.lastOutcome = [string]$item.outcome
        }

        $steps = foreach ($k in $stepOrder) { [pscustomobject]$stepMap[$k] }
        $summaries.Add([pscustomobject]@{
            version          = $ver
            recordCount      = $items.Count
            automatedSeconds = [Math]::Round($autoTotal, 3)
            attendedSeconds  = [Math]::Round($attendedTotal, 3)
            totalSeconds     = [Math]::Round($autoTotal + $attendedTotal, 3)
            steps            = @($steps)
        })
    }

    return @($summaries)
}

function Compare-ReleaseTimings {
    [CmdletBinding()]
    param(
        [object[]] $Records = @(),
        [string] $BaseVersion,
        [string] $TargetVersion
    )

    $summaries = @(Get-ReleaseTimingSummary -Records $Records)
    if ($summaries.Count -lt 2) {
        throw "Need at least 2 versions to compare (found $($summaries.Count))."
    }

    $baseSummary = if ($BaseVersion) {
        $summaries | Where-Object { $_.version -eq $BaseVersion } | Select-Object -First 1
    }
    else {
        $summaries[$summaries.Count - 2]
    }
    $targetSummary = if ($TargetVersion) {
        $summaries | Where-Object { $_.version -eq $TargetVersion } | Select-Object -First 1
    }
    else {
        $summaries[$summaries.Count - 1]
    }

    if ($null -eq $baseSummary) {
        throw "Base version '$BaseVersion' not found in timings log."
    }
    if ($null -eq $targetSummary) {
        throw "Target version '$TargetVersion' not found in timings log."
    }

    $baseStepMap = @{}
    $stepOrder = [System.Collections.Generic.List[string]]::new()
    foreach ($s in @($baseSummary.steps)) {
        $k = "$($s.step)|$($s.kind)"
        $baseStepMap[$k] = $s
        if (-not $stepOrder.Contains($k)) { $stepOrder.Add($k) }
    }
    $targetStepMap = @{}
    foreach ($s in @($targetSummary.steps)) {
        $k = "$($s.step)|$($s.kind)"
        $targetStepMap[$k] = $s
        if (-not $stepOrder.Contains($k)) { $stepOrder.Add($k) }
    }

    $stepDiffs = foreach ($k in $stepOrder) {
        $b = if ($baseStepMap.ContainsKey($k)) { $baseStepMap[$k] } else { $null }
        $t = if ($targetStepMap.ContainsKey($k)) { $targetStepMap[$k] } else { $null }
        $bSec = if ($null -ne $b) { [double]$b.durationSeconds } else { 0.0 }
        $tSec = if ($null -ne $t) { [double]$t.durationSeconds } else { 0.0 }
        $stepName = if ($null -ne $t) { $t.step } else { $b.step }
        $stepKind = if ($null -ne $t) { $t.kind } else { $b.kind }
        [pscustomobject]@{
            step          = $stepName
            kind          = $stepKind
            baseSeconds   = [Math]::Round($bSec, 3)
            targetSeconds = [Math]::Round($tSec, 3)
            deltaSeconds  = [Math]::Round($tSec - $bSec, 3)
        }
    }

    $autoDelta = [Math]::Round($targetSummary.automatedSeconds - $baseSummary.automatedSeconds, 3)
    $attendedDelta = [Math]::Round($targetSummary.attendedSeconds - $baseSummary.attendedSeconds, 3)
    $totalDelta = [Math]::Round($targetSummary.totalSeconds - $baseSummary.totalSeconds, 3)
    $attendedPct = if ($baseSummary.attendedSeconds -gt 0) {
        [Math]::Round(($attendedDelta / $baseSummary.attendedSeconds) * 100.0, 1)
    }
    else { $null }
    $totalPct = if ($baseSummary.totalSeconds -gt 0) {
        [Math]::Round(($totalDelta / $baseSummary.totalSeconds) * 100.0, 1)
    }
    else { $null }

    return [pscustomobject]@{
        baseVersion           = $baseSummary.version
        targetVersion         = $targetSummary.version
        baseAutomatedSeconds  = $baseSummary.automatedSeconds
        targetAutomatedSeconds = $targetSummary.automatedSeconds
        automatedDeltaSeconds = $autoDelta
        baseAttendedSeconds   = $baseSummary.attendedSeconds
        targetAttendedSeconds = $targetSummary.attendedSeconds
        attendedDeltaSeconds  = $attendedDelta
        attendedDeltaPercent  = $attendedPct
        baseTotalSeconds      = $baseSummary.totalSeconds
        targetTotalSeconds    = $targetSummary.totalSeconds
        totalDeltaSeconds     = $totalDelta
        totalDeltaPercent     = $totalPct
        steps                 = @($stepDiffs)
    }
}

function Format-ReleaseTimingReport {
    [CmdletBinding()]
    param(
        [object[]] $Summaries = @()
    )

    if (@($Summaries).Count -eq 0) {
        return 'No release timing records found.'
    }

    $lines = [System.Collections.Generic.List[string]]::new()
    foreach ($s in $Summaries) {
        $lines.Add("Release $($s.version): total=$($s.totalSeconds)s (automated=$($s.automatedSeconds)s, attended=$($s.attendedSeconds)s, records=$($s.recordCount))")
        foreach ($st in @($s.steps)) {
            $lines.Add("  - $($st.step) [$($st.kind)]: $($st.durationSeconds)s (runs=$($st.runs), last=$($st.lastOutcome))")
        }
    }
    return ($lines -join "`n")
}

function Format-ReleaseTimingComparison {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object] $Comparison
    )

    $fmtSigned = {
        param([double] $Value)
        if ($Value -gt 0) { "+$Value" } else { "$Value" }
    }

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("Release timing comparison: $($Comparison.baseVersion) -> $($Comparison.targetVersion)")
    $lines.Add("  Automated: $($Comparison.baseAutomatedSeconds)s -> $($Comparison.targetAutomatedSeconds)s ($(& $fmtSigned $Comparison.automatedDeltaSeconds)s)")
    $attPctText = if ($null -ne $Comparison.attendedDeltaPercent) { ", $(& $fmtSigned $Comparison.attendedDeltaPercent)%" } else { '' }
    $lines.Add("  Attended:  $($Comparison.baseAttendedSeconds)s -> $($Comparison.targetAttendedSeconds)s ($(& $fmtSigned $Comparison.attendedDeltaSeconds)s$attPctText)")
    $totPctText = if ($null -ne $Comparison.totalDeltaPercent) { ", $(& $fmtSigned $Comparison.totalDeltaPercent)%" } else { '' }
    $lines.Add("  Total:     $($Comparison.baseTotalSeconds)s -> $($Comparison.targetTotalSeconds)s ($(& $fmtSigned $Comparison.totalDeltaSeconds)s$totPctText)")
    $lines.Add('  Steps:')
    foreach ($st in @($Comparison.steps)) {
        $lines.Add("    - $($st.step) [$($st.kind)]: $($st.baseSeconds)s -> $($st.targetSeconds)s ($(& $fmtSigned $st.deltaSeconds)s)")
    }
    return ($lines -join "`n")
}
