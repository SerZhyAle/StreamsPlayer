<#
.SYNOPSIS
  Require the committed playback smoke verdict for one version (SP-0156, SP-0212 L4).

.DESCRIPTION
  The smoke gate runs only on the owner's machine, so its PASS travels as a committed file:
  release-verdicts/<version>.json, written by scripts/Write-SmokeVerdict.ps1. This is the gate that
  file has to pass, extracted from release.yml so the Store package build (publishing/msix/build-msix.ps1) refuses
  the same thing the release workflow refuses: a package must not be built from a version the smoke
  gate never judged.

  Exit 0 = PASS or NOT APPLICABLE (waived); 1 = FAIL (missing/invalid verdict or binding check failure);
  2 = COULD NOT VERIFY (invalid -Version, missing -Root, or git failure). The last stdout line is
  `smoke-verdict: PASS|NOT APPLICABLE|FAIL|COULD NOT VERIFY (..)`.

  The verdict must name this version, carry gate 'smoke-playback' and result 'PASS', skip nothing
  (SP-0184 A2-4), and bind the code it judged (SP-0183 D2): its commit must be a full id that is HEAD
  or an ancestor of it, and nothing outside release-verdicts/ may have changed since - otherwise a PASS
  recorded for other code (same version stamp, older tree) would unlock this build.

.PARAMETER Version
  The YY.MMDD.HHmm version whose verdict the tagged tree must carry.

.PARAMETER Root
  The repository holding the verdict. Defaults to the one this script lives in.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $Root
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Fail-Smoke([string] $Message, [string] $Short) {
    Write-Host $Message
    Write-Host "smoke-verdict: FAIL ($Short)"
    exit 1
}

try {
    if (-not $Root) { $Root = Split-Path $PSScriptRoot -Parent }
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) {
        $reason = "repository root not found: $Root"
        Write-Host $reason
        Write-Host "smoke-verdict: COULD NOT VERIFY ($reason)"
        exit 2
    }
    if ($Version -notmatch '^\d{2}\.\d{4}\.\d{4}$') {
        $reason = "Version '$Version' must use YY.MMDD.HHmm"
        Write-Host $reason
        Write-Host "smoke-verdict: COULD NOT VERIFY ($reason)"
        exit 2
    }

    $verdictPath = Join-Path $Root (Join-Path 'release-verdicts' "$Version.json")
    if (-not (Test-Path -LiteralPath $verdictPath)) {
        . (Join-Path $PSScriptRoot 'ReleaseWaiver.ps1')
        $waiver = Get-ReleaseWaiver -Version $Version -Root $Root -Gate 'smoke-playback'
        if ($waiver) {
            Write-ReleaseWaiverNotice -Waiver $waiver -Gate 'smoke-playback'
            Write-Host "smoke-verdict: NOT APPLICABLE (waived for $Version)"
            exit 0
        }
        Fail-Smoke "No smoke verdict for $Version at $verdictPath in this tree. Run scripts/smoke-playback.ps1 on a clean committed tree, commit release-verdicts/$Version.json, and put the tag on that commit." "no smoke verdict for $Version"
    }
    try { $verdict = Get-Content -LiteralPath $verdictPath -Raw | ConvertFrom-Json }
    catch { Fail-Smoke "Smoke verdict $verdictPath is not valid JSON: $($_.Exception.Message)" 'verdict is not valid JSON' }

    if ($verdict.gate -ne 'smoke-playback') { Fail-Smoke "Verdict $verdictPath names gate '$($verdict.gate)', not smoke-playback." "gate is '$($verdict.gate)'" }
    if ($verdict.result -ne 'PASS') { Fail-Smoke "Verdict $verdictPath records result '$($verdict.result)', not PASS." "result is '$($verdict.result)'" }
    # SP-0184 (A2-4): a PASS that skipped video or recording is a developer-machine run, not a release's.
    $skippedChecks = @($verdict.skipped | Where-Object { $_ })
    if ($skippedChecks.Count -gt 0) { Fail-Smoke "Verdict $verdictPath skipped $($skippedChecks -join ', '); run scripts/smoke-playback.ps1 without -SkipVideo or -SkipRecording." "skipped $($skippedChecks -join ', ')" }
    if ($verdict.version -ne $Version) { Fail-Smoke "Verdict $verdictPath names version '$($verdict.version)', not $Version." "version is '$($verdict.version)'" }
    # SP-0183 D2: the verdict binds the code it judged.
    $smokeCommit = [string]$verdict.commit
    if ($smokeCommit -notmatch '^[0-9a-f]{40}$') { Fail-Smoke "Verdict $verdictPath names commit '$smokeCommit', which is not a full commit id." 'commit is not a full id' }
    Push-Location $Root
    try {
        git merge-base --is-ancestor $smokeCommit HEAD
        if ($LASTEXITCODE -ne 0) { Fail-Smoke "The smoke verdict's commit $smokeCommit is not HEAD or an ancestor of it." "commit $smokeCommit is not an ancestor" }
        $changedSinceSmoke = @(git diff --no-renames --name-only $smokeCommit HEAD)
        if ($LASTEXITCODE -ne 0) {
            $reason = "git diff $smokeCommit HEAD failed (exit $LASTEXITCODE)."
            Write-Host $reason
            Write-Host "smoke-verdict: COULD NOT VERIFY ($reason)"
            exit 2
        }
    }
    finally { Pop-Location }
    $materialSinceSmoke = @($changedSinceSmoke | Where-Object { $_ -notlike 'release-verdicts/*' })
    if ($materialSinceSmoke.Count -gt 0) {
        Fail-Smoke "$($materialSinceSmoke.Count) file(s) changed after the smoke-tested commit $smokeCommit outside release-verdicts/ (first: $(($materialSinceSmoke | Select-Object -First 5) -join ', ')). The smoke judged different code; run scripts/smoke-playback.ps1 again." "$($materialSinceSmoke.Count) file(s) changed after smoke commit"
    }
    Write-Host "Smoke verdict for $Version (commit $smokeCommit): PASS, $($verdict.when)."
    Write-Host "smoke-verdict: PASS ($Version, commit $smokeCommit)"
    exit 0
}
catch {
    $reason = $_.Exception.Message -replace '\s+', ' '
    Write-Host "smoke-verdict: COULD NOT VERIFY ($reason)"
    exit 2
}
