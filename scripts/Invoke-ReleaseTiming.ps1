#requires -Version 7.0
<#
.SYNOPSIS
    CLI wrapper for recording, reporting, and comparing StreamsPlayer release step durations (STRWIN-0426).

.DESCRIPTION
    Verbs:
      record   Append one release step timing record to dev/releases/timings.jsonl.
      report   Summarize per-step, automated total, and attended total durations per release.
      compare  Compare two releases (default: the two latest consecutive releases in the log).

    Exit codes:
      0  Success
      1  Invalid arguments or comparison unavailable (e.g., fewer than 2 releases)
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('record', 'report', 'compare')]
    [string] $Verb,

    [string] $Root = (Split-Path $PSScriptRoot -Parent),
    [string] $LogPath,
    [string] $Version,
    [string] $Step,

    [ValidateSet('automated', 'attended')]
    [string] $Kind = 'automated',

    [string] $StartedUtc,
    [string] $FinishedUtc,
    [Nullable[double]] $DurationSeconds,

    [ValidateSet('PASS', 'FAIL', 'COULD_NOT_VERIFY', 'SKIPPED')]
    [string] $Outcome = 'PASS',

    [string] $Note,
    [string] $BaseVersion,
    [string] $TargetVersion,
    [switch] $Json
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'ReleaseTiming.ps1')

try {
    switch ($Verb) {
        'record' {
            if (-not $Version) { throw 'record requires -Version.' }
            if (-not $Step) { throw 'record requires -Step.' }
            $recordArgs = @{
                Version = $Version
                Step    = $Step
                Kind    = $Kind
                Outcome = $Outcome
                Root    = $Root
            }
            if ($StartedUtc) { $recordArgs['StartedUtc'] = $StartedUtc }
            if ($FinishedUtc) { $recordArgs['FinishedUtc'] = $FinishedUtc }
            if ($null -ne $DurationSeconds) { $recordArgs['DurationSeconds'] = $DurationSeconds }
            if ($Note) { $recordArgs['Note'] = $Note }
            if ($LogPath) { $recordArgs['LogPath'] = $LogPath }

            $rec = Write-ReleaseStepTiming @recordArgs
            if ($Json) {
                $rec | ConvertTo-Json -Depth 5
            }
            else {
                Write-Host "release-timing: recorded $($rec.version) $($rec.step) [$($rec.kind)] $($rec.durationSeconds)s ($($rec.outcome))"
            }
            exit 0
        }
        'report' {
            $records = @(Read-ReleaseTimings -Root $Root -LogPath $LogPath -Version $Version)
            $summaries = @(Get-ReleaseTimingSummary -Records $records)
            if ($Json) {
                ConvertTo-Json -InputObject @($summaries) -Depth 6
            }
            else {
                Write-Host (Format-ReleaseTimingReport -Summaries $summaries)
            }
            exit 0
        }
        'compare' {
            $records = @(Read-ReleaseTimings -Root $Root -LogPath $LogPath)
            $comparison = Compare-ReleaseTimings -Records $records -BaseVersion $BaseVersion -TargetVersion $TargetVersion
            if ($Json) {
                $comparison | ConvertTo-Json -Depth 6
            }
            else {
                Write-Host (Format-ReleaseTimingComparison -Comparison $comparison)
            }
            exit 0
        }
    }
}
catch {
    Write-Error "release-timing: $($_.Exception.Message)" -ErrorAction Continue
    exit 1
}
