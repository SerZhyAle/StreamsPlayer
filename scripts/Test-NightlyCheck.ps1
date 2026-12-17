#requires -Version 7.0
<#
.SYNOPSIS
    STRWIN-0421: fast stubbed fixture tests for scripts/Invoke-NightlyCheck.ps1 and scripts/Register-NightlyCheck.ps1.

.DESCRIPTION
    Fast, local, and isolated (<= 5 s): no dotnet build, no live test suite, no real Task Scheduler
    writes, and no writes to the repository's PLAN/ or temp/nightly/. Uses throwaway temp directories
    and stub scripts for the check runner, spec-draft.ps1, and schtasks.exe, running independent
    subprocess cases in parallel threads.

    Exit codes (CHECK-VERDICT): 0 PASS, 1 FAIL, 2 COULD NOT VERIFY.
    Last line: nightly-check-test: PASS|FAIL|COULD NOT VERIFY (..)
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$invokeScript = Join-Path $root 'scripts/Invoke-NightlyCheck.ps1'
$registerScript = Join-Path $root 'scripts/Register-NightlyCheck.ps1'

$failures = [System.Collections.Generic.List[string]]::new()
$passed = 0
function Check([bool] $Condition, [string] $Label) {
    if ($Condition) { $script:passed++ } else { $script:failures.Add($Label); Write-Output "FAIL: $Label" }
}

$work = Join-Path ([IO.Path]::GetTempPath()) ('nightly-check-test-' + [guid]::NewGuid().ToString('N'))
$startedJobs = [System.Collections.Generic.List[object]]::new()

function Start-CaseJob([scriptblock] $ScriptBlock, [object[]] $ArgumentList) {
    $job = Start-ThreadJob -ThrottleLimit 12 -ScriptBlock $ScriptBlock -ArgumentList $ArgumentList
    $script:startedJobs.Add($job)
    return $job
}

function Wait-CaseJob([object] $Job) {
    $res = @(Receive-Job -Job $Job -Wait -AutoRemoveJob)
    if ($res.Count -ne 1 -or $res[0] -isnot [hashtable]) {
        throw "fixture job returned unexpected payload count: $($res.Count)"
    }
    return $res[0]
}

try {
    New-Item -ItemType Directory -Path $work -Force | Out-Null

    # --- Shared minimal git repository fixture ---
    $gitSrc = Join-Path $work 'git-src'
    New-Item -ItemType Directory -Path (Join-Path $gitSrc 'dev'), (Join-Path $gitSrc 'docs/agent'), (Join-Path $gitSrc 'tools/audit'), (Join-Path $gitSrc 'scripts') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $gitSrc '.gitignore') -Value @('/dev/', '/docs/agent/', '/tools/audit/*.ps1', 'dirty-uncommitted.txt')
    Set-Content -LiteralPath (Join-Path $gitSrc 'committed.txt') -Value 'committed-content'
    Set-Content -LiteralPath (Join-Path $gitSrc 'scripts/Invoke-NightlyCheck.ps1') -Value '# stub placeholder'
    & git -C $gitSrc init --quiet
    if ($LASTEXITCODE -ne 0) { throw 'git init failed in fixture' }
    & git -C $gitSrc config user.name 'Test'
    & git -C $gitSrc config user.email 'test@example.com'
    & git -C $gitSrc add .gitignore committed.txt scripts/Invoke-NightlyCheck.ps1
    & git -C $gitSrc commit -m 'fixture commit' --quiet
    if ($LASTEXITCODE -ne 0) { throw 'git commit failed in fixture' }
    $fixtureSha = (& git -C $gitSrc rev-parse HEAD).Trim()
    # Add dirty untracked file and gitignored local-only check inputs.
    Set-Content -LiteralPath (Join-Path $gitSrc 'dirty-uncommitted.txt') -Value 'must-not-appear-in-clone'
    Set-Content -LiteralPath (Join-Path $gitSrc 'dev/DOCUMENT_REGISTRY.jsonl') -Value '{"path":"README.md"}'
    Set-Content -LiteralPath (Join-Path $gitSrc 'tools/audit/stub-audit.ps1') -Value '# local audit script'
    Set-Content -LiteralPath (Join-Path $gitSrc 'docs/agent/CODE_AUDIT.md') -Value '# local agent guide'

    # --- Stub scripts ---
    $stubsDir = Join-Path $work 'stubs'
    New-Item -ItemType Directory -Path $stubsDir -Force | Out-Null

    $passCloneRunner = Join-Path $stubsDir 'runner-pass-clone.ps1'
    Set-Content -LiteralPath $passCloneRunner -Value @"
param([string]`$Configuration, [string]`$Mode)
`$cwd = (Get-Location).Path
Write-Output "CWD=`$cwd"
Write-Output ("HAS_COMMITTED=" + (Test-Path -LiteralPath (Join-Path `$cwd 'committed.txt')))
Write-Output ("HAS_DIRTY=" + (Test-Path -LiteralPath (Join-Path `$cwd 'dirty-uncommitted.txt')))
Write-Output ("HAS_REGISTRY=" + (Test-Path -LiteralPath (Join-Path `$cwd 'dev/DOCUMENT_REGISTRY.jsonl')))
Write-Output ("HAS_AUDIT=" + (Test-Path -LiteralPath (Join-Path `$cwd 'tools/audit/stub-audit.ps1')))
Write-Output ("HAS_AGENT=" + (Test-Path -LiteralPath (Join-Path `$cwd 'docs/agent/CODE_AUDIT.md')))
Write-Output ("TRACKED=" + (@(git ls-files --cached --others --exclude-standard 2>`$null) -join ','))
Write-Output "check: PASS (`$Configuration, 2 checks, 0 skipped)"
exit 0
"@

    $failMultiRunner = Join-Path $stubsDir 'runner-fail-multi.ps1'
    Set-Content -LiteralPath $failMultiRunner -Value @'
param([string]$Configuration, [string]$Mode)
Write-Output "compiling solution..."
Write-Output "error CS1002: ; expected"
Write-Output "check: FAIL ($Configuration, tests, build; 1 skipped)"
exit 1
'@

    $failTestsRunner = Join-Path $stubsDir 'runner-fail-tests.ps1'
    Set-Content -LiteralPath $failTestsRunner -Value @'
param([string]$Configuration, [string]$Mode)
Write-Output "running tests..."
Write-Output "check: FAIL ($Configuration, tests)"
exit 1
'@

    $unverifiedRunner = Join-Path $stubsDir 'runner-unverified.ps1'
    Set-Content -LiteralPath $unverifiedRunner -Value @'
param([string]$Configuration, [string]$Mode)
Write-Output "check: COULD NOT VERIFY ($Configuration, restore)"
exit 2
'@

    function New-SpecDraftStub([string] $CaseDir, [string] $TicketId) {
        $stubPath = Join-Path $CaseDir 'spec-draft-stub.ps1'
        $calledPath = Join-Path $CaseDir 'spec-draft-called.txt'
        Set-Content -LiteralPath $stubPath -Value @"
param(
    [string]`$Project,
    [string]`$Slug,
    [string]`$TextFile,
    [string]`$Complexity,
    [string]`$DedupQuery,
    [switch]`$AllowClosedDuplicate,
    [switch]`$NoPin
)
`$lines = @()
foreach (`$k in (`$PSBoundParameters.Keys | Sort-Object)) { `$lines += "`$k=`$(`$PSBoundParameters[`$k])" }
Set-Content -LiteralPath '$calledPath' -Value `$lines
Write-Output "drafted `${Project}:$TicketId file=PLAN/${TicketId}_`${Slug}.md priority=90 pq=dispatchable position=0/0"
exit 0
"@
        return [pscustomobject]@{ Stub = $stubPath; Called = $calledPath }
    }

    function New-CaseRepoCopy([string] $Name, [switch] $WithGit) {
        $dir = Join-Path $work $Name
        if ($WithGit) {
            Copy-Item -LiteralPath $gitSrc -Destination $dir -Recurse -Force
        }
        else {
            New-Item -ItemType Directory -Path (Join-Path $dir 'scripts') -Force | Out-Null
            Set-Content -LiteralPath (Join-Path $dir 'committed.txt') -Value 'wc-content'
            Set-Content -LiteralPath (Join-Path $dir 'scripts/Invoke-NightlyCheck.ps1') -Value '# stub'
        }
        return $dir
    }

    # --- Case 1: git-clone isolation + local-only staging + PASS + workspace cleanup ---
    $c1Out = Join-Path $work 'c1-out'
    $c1Ws = Join-Path $work 'c1-ws'
    $j1 = Start-CaseJob -ArgumentList @($invokeScript, $gitSrc, $c1Out, $c1Ws, $passCloneRunner) -ScriptBlock {
        param($Script, $Src, $OutDir, $WsDir, $Runner)
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $Src -OutputRoot $OutDir -WorkspaceRoot $WsDir -IsolationMode git-clone -RunnerScriptPath $Runner -NoFileTicket -Stamp '20261216-033000' *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Case 2: FAIL files Draft ticket via spec-draft.ps1 ---
    $c2Dir = New-CaseRepoCopy 'c2-repo'
    $c2Stub = New-SpecDraftStub $c2Dir 'STRWIN-9991'
    $c2Out = Join-Path $c2Dir 'temp/nightly'
    $c2Ws = Join-Path $work 'c2-ws'
    $j2 = Start-CaseJob -ArgumentList @($invokeScript, $c2Dir, $c2Out, $c2Ws, $failMultiRunner, $c2Stub.Stub) -ScriptBlock {
        param($Script, $Src, $OutDir, $WsDir, $Runner, $DraftStub)
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $Src -OutputRoot $OutDir -WorkspaceRoot $WsDir -IsolationMode working-copy -RunnerScriptPath $Runner -SpecDraftPath $DraftStub -Stamp '20261216-033100' *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Case 3: Deduplication when an open ticket already carries the same Nightly signature ---
    $c3Dir = New-CaseRepoCopy 'c3-repo'
    New-Item -ItemType Directory -Path (Join-Path $c3Dir 'PLAN') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $c3Dir 'PLAN/STRWIN-9901_bugfix-nightly-check-tests.md') -Value @(
        '# STRWIN-9901_bugfix-nightly-check-tests'
        '**Status:** Draft'
        'Nightly signature: nightly-red:check:tests'
    )
    Set-Content -LiteralPath (Join-Path $c3Dir 'PLAN/spec-catalog.jsonl') -Value '{"id":"STRWIN-9901","status":"Draft","file":"PLAN/STRWIN-9901_bugfix-nightly-check-tests.md"}'
    $c3Stub = New-SpecDraftStub $c3Dir 'STRWIN-9999'
    $c3Out = Join-Path $c3Dir 'temp/nightly'
    $c3Ws = Join-Path $work 'c3-ws'
    $j3 = Start-CaseJob -ArgumentList @($invokeScript, $c3Dir, $c3Out, $c3Ws, $failTestsRunner, $c3Stub.Stub) -ScriptBlock {
        param($Script, $Src, $OutDir, $WsDir, $Runner, $DraftStub)
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $Src -OutputRoot $OutDir -WorkspaceRoot $WsDir -IsolationMode working-copy -RunnerScriptPath $Runner -SpecDraftPath $DraftStub -Stamp '20261216-033200' *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Case 4: Deduplication when a closed ticket matches BOTH signature and same commit SHA ---
    $c4Dir = New-CaseRepoCopy 'c4-repo' -WithGit
    New-Item -ItemType Directory -Path (Join-Path $c4Dir 'PLAN/DONE') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $c4Dir 'PLAN/DONE/STRWIN-9902_bugfix-nightly-check-tests.md') -Value @(
        '# STRWIN-9902_bugfix-nightly-check-tests'
        '**Status:** Verified'
        'Nightly signature: nightly-red:check:tests'
        "Commit: $fixtureSha"
    )
    Set-Content -LiteralPath (Join-Path $c4Dir 'PLAN/spec-catalog.jsonl') -Value '{"id":"STRWIN-9902","status":"Verified","file":"PLAN/DONE/STRWIN-9902_bugfix-nightly-check-tests.md"}'
    $c4Stub = New-SpecDraftStub $c4Dir 'STRWIN-9998'
    $c4Out = Join-Path $c4Dir 'temp/nightly'
    $c4Ws = Join-Path $work 'c4-ws'
    $j4 = Start-CaseJob -ArgumentList @($invokeScript, $c4Dir, $c4Out, $c4Ws, $failTestsRunner, $c4Stub.Stub) -ScriptBlock {
        param($Script, $Src, $OutDir, $WsDir, $Runner, $DraftStub)
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $Src -OutputRoot $OutDir -WorkspaceRoot $WsDir -IsolationMode git-clone -RunnerScriptPath $Runner -SpecDraftPath $DraftStub -Stamp '20261216-033300' *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Case 5: Regression on a NEW commit after a closed ticket files a fresh Draft ticket ---
    $c5Dir = New-CaseRepoCopy 'c5-repo' -WithGit
    New-Item -ItemType Directory -Path (Join-Path $c5Dir 'PLAN/DONE') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $c5Dir 'PLAN/DONE/STRWIN-9903_bugfix-nightly-check-tests.md') -Value @(
        '# STRWIN-9903_bugfix-nightly-check-tests'
        '**Status:** Verified'
        'Nightly signature: nightly-red:check:tests'
        'Commit: 0000000000000000000000000000000000000000'
    )
    Set-Content -LiteralPath (Join-Path $c5Dir 'PLAN/spec-catalog.jsonl') -Value '{"id":"STRWIN-9903","status":"Verified","file":"PLAN/DONE/STRWIN-9903_bugfix-nightly-check-tests.md"}'
    $c5Stub = New-SpecDraftStub $c5Dir 'STRWIN-9992'
    $c5Out = Join-Path $c5Dir 'temp/nightly'
    $c5Ws = Join-Path $work 'c5-ws'
    $j5 = Start-CaseJob -ArgumentList @($invokeScript, $c5Dir, $c5Out, $c5Ws, $failTestsRunner, $c5Stub.Stub) -ScriptBlock {
        param($Script, $Src, $OutDir, $WsDir, $Runner, $DraftStub)
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $Src -OutputRoot $OutDir -WorkspaceRoot $WsDir -IsolationMode git-clone -RunnerScriptPath $Runner -SpecDraftPath $DraftStub -Stamp '20261216-033400' *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Case 6: COULD NOT VERIFY (exit 2) skips ticket filing + retention pruning ---
    $c6Dir = New-CaseRepoCopy 'c6-repo'
    $c6Stub = New-SpecDraftStub $c6Dir 'STRWIN-9997'
    $c6Out = Join-Path $c6Dir 'temp/nightly'
    foreach ($oldStamp in '20261201-033000', '20261202-033000', '20261203-033000') {
        New-Item -ItemType Directory -Path (Join-Path $c6Out $oldStamp) -Force | Out-Null
    }
    $c6Ws = Join-Path $work 'c6-ws'
    $j6 = Start-CaseJob -ArgumentList @($invokeScript, $c6Dir, $c6Out, $c6Ws, $unverifiedRunner, $c6Stub.Stub) -ScriptBlock {
        param($Script, $Src, $OutDir, $WsDir, $Runner, $DraftStub)
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $Src -OutputRoot $OutDir -WorkspaceRoot $WsDir -IsolationMode working-copy -RunnerScriptPath $Runner -SpecDraftPath $DraftStub -Stamp '20261204-033000' -RetainRuns 2 *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Case 7: Register-NightlyCheck.ps1 (Register / Status / Unregister / WhatIf / invalid time) ---
    $c7Dir = New-CaseRepoCopy 'c7-repo'
    $schStub = Join-Path $c7Dir 'schtasks-stub.ps1'
    $schLog = Join-Path $c7Dir 'schtasks-calls.txt'
    Set-Content -LiteralPath $schStub -Value @"
Add-Content -LiteralPath '$schLog' -Value (`$args -join '|')
Write-Output 'SUCCESS: stub schtasks ok'
exit 0
"@
    $j7 = Start-CaseJob -ArgumentList @($registerScript, $c7Dir, $schStub) -ScriptBlock {
        param($Script, $RepoDir, $Stub)
        $out = @{}
        $global:LASTEXITCODE = 0
        $tReg = (& $Script -Action Register -Root $RepoDir -SchtasksPath $Stub -Time '03:30' *>&1 | Out-String)
        $out['regExit'] = $LASTEXITCODE; $out['regText'] = $tReg

        $global:LASTEXITCODE = 0
        $tStat = (& $Script -Action Status -Root $RepoDir -SchtasksPath $Stub *>&1 | Out-String)
        $out['statExit'] = $LASTEXITCODE; $out['statText'] = $tStat

        $global:LASTEXITCODE = 0
        $tUnreg = (& $Script -Action Unregister -Root $RepoDir -SchtasksPath $Stub *>&1 | Out-String)
        $out['unregExit'] = $LASTEXITCODE; $out['unregText'] = $tUnreg

        $global:LASTEXITCODE = 0
        $tWhatIf = (& $Script -Action Register -Root $RepoDir -SchtasksPath $Stub -Time '03:30' -WhatIf *>&1 | Out-String)
        $out['whatIfExit'] = $LASTEXITCODE; $out['whatIfText'] = $tWhatIf

        $global:LASTEXITCODE = 0
        $tBad = (& $Script -Action Register -Root $RepoDir -SchtasksPath $Stub -Time '25:99' *>&1 | Out-String)
        $out['badExit'] = $LASTEXITCODE; $out['badText'] = $tBad
        return $out
    }

    # --- Case 8: an error while filing the ticket keeps the judged FAIL ---
    $c8Dir = New-CaseRepoCopy 'c8-repo'
    $c8Stub = New-SpecDraftStub $c8Dir 'STRWIN-9996'
    $c8Out = Join-Path $c8Dir 'temp/nightly'
    # A folder where the draft text file belongs makes the write throw.
    New-Item -ItemType Directory -Path (Join-Path $c8Out '20261216-033500/ticket-draft.txt') -Force | Out-Null
    $j8 = Start-CaseJob -ArgumentList @($invokeScript, $c8Dir, $c8Out, (Join-Path $work 'c8-ws'), $failTestsRunner, $c8Stub.Stub) -ScriptBlock {
        param($Script, $Src, $OutDir, $WsDir, $Runner, $DraftStub)
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $Src -OutputRoot $OutDir -WorkspaceRoot $WsDir -IsolationMode working-copy -RunnerScriptPath $Runner -SpecDraftPath $DraftStub -Stamp '20261216-033500' *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Case 9: a setup failure replaces the previous night's latest.json ---
    $c9Out = Join-Path $work 'c9-out'
    New-Item -ItemType Directory -Path $c9Out -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $c9Out 'latest.json') -Value '{"verdict":"PASS"}'
    $j9 = Start-CaseJob -ArgumentList @($invokeScript, $gitSrc, $c9Out, (Join-Path $work 'c9-ws'), (Join-Path $stubsDir 'no-such-runner.ps1')) -ScriptBlock {
        param($Script, $Src, $OutDir, $WsDir, $Runner)
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $Src -OutputRoot $OutDir -WorkspaceRoot $WsDir -RunnerScriptPath $Runner -NoFileTicket -Stamp '20261216-033600' *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Case 10: working-copy isolation answers git ls-files ---
    $c10Out = Join-Path $work 'c10-out'
    $j10 = Start-CaseJob -ArgumentList @($invokeScript, $gitSrc, $c10Out, (Join-Path $work 'c10-ws'), $passCloneRunner) -ScriptBlock {
        param($Script, $Src, $OutDir, $WsDir, $Runner)
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $Src -OutputRoot $OutDir -WorkspaceRoot $WsDir -IsolationMode working-copy -RunnerScriptPath $Runner -NoFileTicket -Stamp '20261216-033700' *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Assertions ---
    $r1 = Wait-CaseJob $j1
    Check ($r1.Exit -eq 0) "pass git-clone exits 0 (actual: $($r1.Exit))"
    Check ($r1.Text -match 'nightly-check: PASS \(Release, check, commit ') 'pass git-clone emits PASS verdict line'
    $c1Log = [IO.File]::ReadAllText((Join-Path $c1Out '20261216-033000/run.log'))
    Check ($c1Log -match 'HAS_COMMITTED=True') 'clone contains committed file'
    Check ($c1Log -match 'HAS_DIRTY=False') 'clone excludes dirty uncommitted file'
    Check ($c1Log -match 'HAS_REGISTRY=True') 'clone stages local-only DOCUMENT_REGISTRY.jsonl'
    Check ($c1Log -match 'HAS_AUDIT=True') 'clone stages local-only tools/audit/*.ps1'
    Check ($c1Log -match 'HAS_AGENT=True') 'clone stages local-only docs/agent/'
    Check ($c1Log -notmatch ([regex]::Escape("CWD=$gitSrc"))) 'runner executes outside shared source checkout'
    Check (Test-Path -LiteralPath (Join-Path $c1Out '20261216-033000/verdict.json')) 'dated verdict.json written'
    Check (Test-Path -LiteralPath (Join-Path $c1Out 'latest.json')) 'latest.json written'
    Check (Test-Path -LiteralPath (Join-Path $c1Out 'history.jsonl')) 'history.jsonl appended'
    $leftoverWs = @(Get-ChildItem -LiteralPath $c1Ws -Directory -ErrorAction SilentlyContinue)
    Check ($leftoverWs.Count -eq 0) 'isolated workspace cleaned up after run'

    $r2 = Wait-CaseJob $j2
    Check ($r2.Exit -eq 1) "fail case exits 1 (actual: $($r2.Exit))"
    Check ($r2.Text -match 'nightly-check: FAIL \(Release, check, .*, nightly-red:check:build\+tests, ticket=filed:STRWIN-9991\)') 'fail case emits FAIL verdict with sorted signature and filed ticket'
    Check (Test-Path -LiteralPath $c2Stub.Called) 'fail case invokes spec-draft.ps1'
    $c2Called = if (Test-Path -LiteralPath $c2Stub.Called) { [IO.File]::ReadAllText($c2Stub.Called) } else { '' }
    Check ($c2Called -match 'Project=streams-win') 'spec-draft receives Project=streams-win'
    Check ($c2Called -match 'Slug=bugfix-nightly-check-build-tests') 'spec-draft receives normalized bugfix-nightly slug'
    Check ($c2Called -match 'DedupQuery=nightly-red:check:build\+tests') 'spec-draft receives failure signature as DedupQuery'
    Check ($c2Called -match 'NoPin=True') 'spec-draft receives -NoPin'
    $c2Verdict = Get-Content -LiteralPath (Join-Path $c2Out '20261216-033100/verdict.json') -Raw | ConvertFrom-Json
    Check ($c2Verdict.ticketAction -eq 'filed' -and $c2Verdict.ticketId -eq 'STRWIN-9991') 'verdict.json records filed ticket id'

    $r3 = Wait-CaseJob $j3
    Check ($r3.Exit -eq 1) "open-dedup case exits 1 (actual: $($r3.Exit))"
    Check (-not (Test-Path -LiteralPath $c3Stub.Called)) 'open-dedup does not invoke spec-draft.ps1'
    $c3Verdict = Get-Content -LiteralPath (Join-Path $c3Out '20261216-033200/verdict.json') -Raw | ConvertFrom-Json
    Check ($c3Verdict.ticketAction -eq 'deduplicated-open' -and $c3Verdict.ticketId -eq 'STRWIN-9901') 'open-dedup records existing open ticket id'

    $r4 = Wait-CaseJob $j4
    Check ($r4.Exit -eq 1) "closed-same-commit case exits 1 (actual: $($r4.Exit))"
    Check (-not (Test-Path -LiteralPath $c4Stub.Called)) 'closed-same-commit does not invoke spec-draft.ps1'
    $c4Verdict = Get-Content -LiteralPath (Join-Path $c4Out '20261216-033300/verdict.json') -Raw | ConvertFrom-Json
    Check ($c4Verdict.ticketAction -eq 'deduplicated-closed-same-commit' -and $c4Verdict.ticketId -eq 'STRWIN-9902') 'closed-same-commit records existing closed ticket id'

    $r5 = Wait-CaseJob $j5
    Check ($r5.Exit -eq 1) "regression-new-commit case exits 1 (actual: $($r5.Exit))"
    Check (Test-Path -LiteralPath $c5Stub.Called) 'regression on new commit invokes spec-draft.ps1'
    $c5Called = if (Test-Path -LiteralPath $c5Stub.Called) { [IO.File]::ReadAllText($c5Stub.Called) } else { '' }
    Check ($c5Called -match 'AllowClosedDuplicate=True') 'regression passes -AllowClosedDuplicate'
    $c5Verdict = Get-Content -LiteralPath (Join-Path $c5Out '20261216-033400/verdict.json') -Raw | ConvertFrom-Json
    Check ($c5Verdict.ticketAction -eq 'filed' -and $c5Verdict.ticketId -eq 'STRWIN-9992') 'regression verdict records new ticket id'

    $r6 = Wait-CaseJob $j6
    Check ($r6.Exit -eq 2) "unverified case exits 2 (actual: $($r6.Exit))"
    Check ($r6.Text -match 'nightly-check: COULD NOT VERIFY') 'unverified case emits COULD NOT VERIFY verdict'
    Check (-not (Test-Path -LiteralPath $c6Stub.Called)) 'unverified case does not file a bugfix ticket'
    $c6Verdict = Get-Content -LiteralPath (Join-Path $c6Out '20261204-033000/verdict.json') -Raw | ConvertFrom-Json
    Check ($c6Verdict.ticketAction -eq 'skipped-unverified') 'unverified verdict records skipped-unverified'
    $remainingDirs = @(Get-ChildItem -LiteralPath $c6Out -Directory | Select-Object -ExpandProperty Name | Sort-Object)
    Check (($remainingDirs -join ',') -eq '20261203-033000,20261204-033000') "retention pruning keeps newest 2 runs (actual: $($remainingDirs -join ','))"

    $r7 = Wait-CaseJob $j7
    Check ($r7.regExit -eq 0 -and $r7.regText -match 'nightly-scheduler: PASS \(Register, task=StreamsPlayer-NightlyCheck, time=03:30\)') 'scheduler Register succeeds with PASS verdict'
    Check ($r7.statExit -eq 0 -and $r7.statText -match 'nightly-scheduler: PASS \(Status,') 'scheduler Status succeeds with PASS verdict'
    Check ($r7.unregExit -eq 0 -and $r7.unregText -match 'nightly-scheduler: PASS \(Unregister,') 'scheduler Unregister succeeds with PASS verdict'
    Check ($r7.whatIfExit -eq 0 -and $r7.whatIfText -match 'whatif=true') 'scheduler -WhatIf exits 0 without executing schtasks'
    Check ($r7.badExit -eq 1 -and $r7.badText -match 'nightly-scheduler: FAIL') 'scheduler rejects invalid 24-hour time'
    $schCalls = @(Get-Content -LiteralPath $schLog)
    Check ($schCalls.Count -eq 3) "schtasks stub invoked exactly 3 times (Register, Status, Unregister; actual: $($schCalls.Count))"
    Check ($schCalls[0] -match '/Create\|/SC\|DAILY\|/ST\|03:30\|/TN\|StreamsPlayer-NightlyCheck\|/TR\|.*Invoke-NightlyCheck\.ps1.*\|/F' -and $schCalls[0] -notmatch 'HIGHEST') 'Register call uses daily 03:30 non-elevated task command'
    Check ($schCalls[1] -match '/Query\|/TN\|StreamsPlayer-NightlyCheck\|/FO\|LIST') 'Status call queries task'
    Check ($schCalls[2] -match '/Delete\|/TN\|StreamsPlayer-NightlyCheck\|/F') 'Unregister call deletes task'

    $r8 = Wait-CaseJob $j8
    Check ($r8.Exit -eq 1) "filing-error case exits 1 (actual: $($r8.Exit))"
    $c8Latest = Get-Content -LiteralPath (Join-Path $c8Out 'latest.json') -Raw | ConvertFrom-Json
    Check ($c8Latest.verdict -eq 'FAIL' -and $c8Latest.ticketAction -eq 'file-failed-error') "filing error keeps FAIL in latest.json (actual: $($c8Latest.verdict), $($c8Latest.ticketAction))"

    $r9 = Wait-CaseJob $j9
    Check ($r9.Exit -eq 2) "setup-failure case exits 2 (actual: $($r9.Exit))"
    $c9Latest = Get-Content -LiteralPath (Join-Path $c9Out 'latest.json') -Raw | ConvertFrom-Json
    Check ($c9Latest.verdict -eq 'COULD NOT VERIFY') "setup failure replaces latest.json (actual: $($c9Latest.verdict))"

    $r10 = Wait-CaseJob $j10
    Check ($r10.Exit -eq 0) "working-copy git case exits 0 (actual: $($r10.Exit))"
    $c10Log = [IO.File]::ReadAllText((Join-Path $c10Out '20261216-033700/run.log'))
    Check ($c10Log -match 'TRACKED=.*committed\.txt' -and $c10Log -notmatch 'TRACKED=.*dirty-uncommitted') 'working copy answers git ls-files with the ignore rules'

    # --- Billable-wall static boundary check ---
    $invokeSrc = [IO.File]::ReadAllText($invokeScript) + [IO.File]::ReadAllText((Join-Path $root 'scripts/NightlyTicket.ps1'))
    $registerSrc = [IO.File]::ReadAllText($registerScript)
    Check ($invokeSrc -notmatch '\b(git\s+tag|git\s+push|gh\s+release)\b' -and $registerSrc -notmatch '\b(git\s+tag|git\s+push|gh\s+release)\b') 'nightly scripts stay on build side of billable wall'
    Check ($invokeSrc -notmatch '(?i)-Deploy(?!:\$false)') 'Invoke-NightlyCheck never invokes -Deploy'

    if ($failures.Count -gt 0) {
        Write-Host "nightly-check-test: FAIL (run=$($passed + $failures.Count) skipped=0, failed=$($failures.Count))"
        exit 1
    }
    Write-Host "nightly-check-test: PASS (run=$passed skipped=0)"
    exit 0
}
catch {
    # A check already failed outranks what could not be judged (CHECK-VERDICT 2.14).
    if ($failures.Count -gt 0) {
        Write-Host "nightly-check-test: FAIL (run=$($passed + $failures.Count) skipped=0, failed=$($failures.Count); stopped early: $($_.Exception.Message -replace '\s+', ' '))"
        exit 1
    }
    Write-Host "nightly-check-test: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
    exit 2
}
finally {
    foreach ($j in $startedJobs) {
        try { Remove-Job -Job $j -Force -ErrorAction SilentlyContinue } catch { }
    }
    if (Test-Path -LiteralPath $work) {
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}
