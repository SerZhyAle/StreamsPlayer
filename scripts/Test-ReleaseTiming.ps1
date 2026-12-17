#requires -Version 7.0
<#
.SYNOPSIS
    Fast offline fixture tests for scripts/ReleaseTiming.ps1 and scripts/Invoke-ReleaseTiming.ps1 (STRWIN-0426).

.DESCRIPTION
    Exercises AST syntax, append-only JSONL recording, report aggregation (per-step, automated, attended),
    consecutive release comparison, error handling, and Invoke-ReleaseGate.ps1 timing-hook compatibility
    in an isolated temporary directory. Never modifies dev/releases/timings.jsonl.

    Exit codes (CHECK-VERDICT):
      0  PASS
      1  FAIL
      2  COULD NOT VERIFY (setup: a script under test or the scratch folder is missing)
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$clock = [System.Diagnostics.Stopwatch]::StartNew()
$repoRoot = Split-Path $PSScriptRoot -Parent
$helperPath = Join-Path $PSScriptRoot 'ReleaseTiming.ps1'
$cliPath = Join-Path $PSScriptRoot 'Invoke-ReleaseTiming.ps1'
$gatePath = Join-Path $PSScriptRoot 'Invoke-ReleaseGate.ps1'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('streamsplayer-release-timing-test-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$cases = 0

function Assert-True([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw "Assertion failed: $Message" }
}

try {
    foreach ($required in @($helperPath, $cliPath, $gatePath)) {
        if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw "missing file: $required" }
    }
    [void][IO.Directory]::CreateDirectory($scratch)
}
catch {
    Write-Host "release-timing-test: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
    exit 2
}

try {
    # Case 1: AST parse of both scripts
    foreach ($scriptFile in @($helperPath, $cliPath)) {
        $tokens = $null
        $errors = $null
        [void][System.Management.Automation.Language.Parser]::ParseFile($scriptFile, [ref]$tokens, [ref]$errors)
        Assert-True ($errors.Count -eq 0) "AST parse errors in ${scriptFile}: $(($errors | ForEach-Object { $_.Message }) -join '; ')"
    }
    $cases++

    . $helperPath

    # Case 2: Append-only recording via Write-ReleaseStepTiming (computed and explicit durations)
    $r1 = Write-ReleaseStepTiming -Root $scratch -Version '26.1201.1000' -Step 'publish' -Kind 'automated' `
        -StartedUtc '2026-12-01T10:00:00.0000000Z' -FinishedUtc '2026-12-01T10:01:30.5000000Z' -Outcome 'PASS'
    Assert-True ($r1.durationSeconds -eq 90.5) "expected 90.5s, got $($r1.durationSeconds)"
    $logFile = Join-Path $scratch 'dev/releases/timings.jsonl'
    Assert-True (Test-Path -LiteralPath $logFile -PathType Leaf) 'timings.jsonl should be created'
    $firstLineSnapshot = ([IO.File]::ReadAllLines($logFile))[0]

    $r2 = Write-ReleaseStepTiming -Root $scratch -Version '26.1201.1000' -Step 'store-upload' -Kind 'attended' `
        -DurationSeconds 120 -Outcome 'PASS' -Note 'Partner Center'
    Assert-True ($r2.durationSeconds -eq 120) "expected 120s, got $($r2.durationSeconds)"
    Assert-True ($r2.note -eq 'Partner Center') 'note should be preserved'
    $linesAfter2 = [IO.File]::ReadAllLines($logFile)
    Assert-True ($linesAfter2.Count -eq 2) "expected 2 lines, got $($linesAfter2.Count)"
    Assert-True ($linesAfter2[0] -eq $firstLineSnapshot) 'first line must remain byte-identical (append-only)'
    $cases++

    # Case 3: CLI record, report, and compare verbs in one child pwsh (keeps test well under 5 s)
    $pwsh = (Get-Process -Id $PID).Path
    $cliBatch = @"
`$ErrorActionPreference = 'Stop'
& '$cliPath' -Verb record -Root '$scratch' -Version '26.1215.1000' -Step 'publish' -Kind 'automated' -DurationSeconds 60 -Outcome 'PASS' -Json | Out-Null
if (`$LASTEXITCODE -ne 0) { exit 11 }
& '$cliPath' -Verb record -Root '$scratch' -Version '26.1215.1000' -Step 'store-upload' -Kind 'attended' -DurationSeconds 45 -Outcome 'PASS' 6>&1 | Out-Null
if (`$LASTEXITCODE -ne 0) { exit 12 }
`$rep = (& '$cliPath' -Verb report -Root '$scratch' -Json | Out-String)
if (`$LASTEXITCODE -ne 0) { exit 13 }
`$cmp = (& '$cliPath' -Verb compare -Root '$scratch' -Json | Out-String)
if (`$LASTEXITCODE -ne 0) { exit 14 }
`$cmpText = (& '$cliPath' -Verb compare -Root '$scratch' 6>&1 | Out-String)
if (`$LASTEXITCODE -ne 0) { exit 15 }
[pscustomobject]@{ report = (`$rep | ConvertFrom-Json); compare = (`$cmp | ConvertFrom-Json); compareText = `$cmpText } | ConvertTo-Json -Depth 8
"@
    $global:LASTEXITCODE = 0
    $batchOut = & $pwsh -NoProfile -Command $cliBatch 2>&1
    Assert-True ($LASTEXITCODE -eq 0) "CLI batch failed (exit $LASTEXITCODE): $batchOut"
    $batch = ($batchOut | Out-String) | ConvertFrom-Json
    Assert-True (([IO.File]::ReadAllLines($logFile)).Count -eq 4) 'expected 4 JSONL lines after 4 records'
    $cases++

    # Case 4: report verb aggregates automated, attended, total, and per-step
    $summaries = @($batch.report)
    Assert-True ($summaries.Count -eq 2) "expected 2 release summaries, got $($summaries.Count)"
    Assert-True ($summaries[0].version -eq '26.1201.1000') 'first version mismatch'
    Assert-True ($summaries[0].automatedSeconds -eq 90.5) "v1 automatedSeconds expected 90.5, got $($summaries[0].automatedSeconds)"
    Assert-True ($summaries[0].attendedSeconds -eq 120) "v1 attendedSeconds expected 120, got $($summaries[0].attendedSeconds)"
    Assert-True ($summaries[0].totalSeconds -eq 210.5) "v1 totalSeconds expected 210.5, got $($summaries[0].totalSeconds)"
    Assert-True ($summaries[1].version -eq '26.1215.1000') 'second version mismatch'
    Assert-True ($summaries[1].attendedSeconds -eq 45) "v2 attendedSeconds expected 45, got $($summaries[1].attendedSeconds)"
    $cases++

    # Case 5: compare verb defaults to consecutive releases and computes deltas
    $cmp = $batch.compare
    Assert-True ($cmp.baseVersion -eq '26.1201.1000' -and $cmp.targetVersion -eq '26.1215.1000') 'default consecutive versions mismatch'
    Assert-True ($cmp.automatedDeltaSeconds -eq -30.5) "expected automatedDeltaSeconds -30.5, got $($cmp.automatedDeltaSeconds)"
    Assert-True ($cmp.attendedDeltaSeconds -eq -75) "expected attendedDeltaSeconds -75, got $($cmp.attendedDeltaSeconds)"
    Assert-True ($cmp.attendedDeltaPercent -eq -62.5) "expected attendedDeltaPercent -62.5, got $($cmp.attendedDeltaPercent)"
    Assert-True ($cmp.totalDeltaSeconds -eq -105.5) "expected totalDeltaSeconds -105.5, got $($cmp.totalDeltaSeconds)"
    Assert-True (@($cmp.steps).Count -eq 2) "expected 2 step diffs, got $(@($cmp.steps).Count)"

    $cmpText = [string]$batch.compareText
    Assert-True ($cmpText -match '26\.1201\.1000 -> 26\.1215\.1000') 'compare text missing version header'
    Assert-True ($cmpText -match 'Attended:') 'compare text missing Attended line'
    $cases++

    # Case 6: compare fails cleanly (exit 1) when fewer than 2 versions exist
    $singleDir = Join-Path $scratch 'single'
    [void][IO.Directory]::CreateDirectory($singleDir)
    $null = Write-ReleaseStepTiming -Root $singleDir -Version '26.1201.1000' -Step 'clone' -DurationSeconds 5
    $global:LASTEXITCODE = 0
    $null = & $pwsh -NoProfile -File $cliPath -Verb compare -Root $singleDir 2>&1
    Assert-True ($LASTEXITCODE -eq 1) "expected exit 1 for single-version compare, got $LASTEXITCODE"
    $cases++

    # Case 7: Invoke-ReleaseGate.ps1 timing-hook contract compatibility
    $cmd = Get-Command -Name 'Write-ReleaseStepTiming' -CommandType Function -ErrorAction Stop
    foreach ($paramName in @('Version', 'Step', 'Kind', 'StartedUtc', 'FinishedUtc', 'DurationSeconds', 'Outcome', 'Root')) {
        Assert-True ($cmd.Parameters.ContainsKey($paramName)) "Write-ReleaseStepTiming missing parameter '$paramName' expected by Invoke-ReleaseGate.ps1"
    }
    $gateContent = Get-Content -LiteralPath $gatePath -Raw
    Assert-True ($gateContent -match 'ReleaseTiming\.ps1') 'Invoke-ReleaseGate.ps1 should reference ReleaseTiming.ps1'
    $cases++

    $clock.Stop()
    $elapsed = '{0:N2}' -f $clock.Elapsed.TotalSeconds
    Write-Host "release-timing-test: PASS (run=$cases skipped=0, seconds=$elapsed)"
    exit 0
}
catch {
    $clock.Stop()
    $elapsed = '{0:N2}' -f $clock.Elapsed.TotalSeconds
    Write-Host "release-timing-test: FAIL (run=$($cases + 1) skipped=0, failed=1, seconds=$elapsed; $($_.Exception.Message -replace '\s+', ' '))"
    exit 1
}
finally {
    if (Test-Path -LiteralPath $scratch) {
        Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    }
}
