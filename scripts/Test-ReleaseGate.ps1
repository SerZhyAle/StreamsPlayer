#requires -Version 7.0
<#
.SYNOPSIS
    STRWIN-0423: fast stubbed fixture tests for scripts/Invoke-ReleaseGate.ps1.

.DESCRIPTION
    Fast, local, and isolated (<= 5 s): no dotnet publish, no build, no live playback, no Store
    network call, and no writes to the repository's release-verdicts/. Uses throwaway git
    repositories and stub scripts run in parallel threads to prove:

      - clean-clone isolation and maintainer-local input staging (dev/DOCUMENT_REGISTRY.jsonl,
        docs/agent/, tools/audit/*.ps1) while keeping git status clean and excluding dirty files;
      - single-publish reuse: publish runs once and the exact same published StreamsPlayer.exe is
        passed to help-capture (-Exe ... -Check) and smoke-playback (-AppPath ...);
      - ordered execution of all five gates and verdict copy-back ONLY when all gates pass;
      - stop-on-first-red at publish, check, or a later gate (after smoke wrote a verdict) with no
        subsequent gate execution and no verdict copy-back;
      - CHECK-VERDICT exit codes 0 (PASS), 1 (FAIL), and 2 (COULD NOT VERIFY, including child
        exit 2, child exit 4, and missing repository prerequisite);
      - optional scripts/ReleaseTiming.ps1 integration when present;
      - billable-wall static boundary (no tag, push, release, Store upload, winget, or -Deploy).

    Exit codes (CHECK-VERDICT): 0 PASS, 1 FAIL, 2 COULD NOT VERIFY.
    Last stdout line: release-gate-test: PASS|FAIL|COULD NOT VERIFY (..)
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$gateScript = Join-Path $root 'scripts/Invoke-ReleaseGate.ps1'

$failures = [System.Collections.Generic.List[string]]::new()
$passed = 0
function Check([bool] $Condition, [string] $Label) {
    if ($Condition) { $script:passed++ } else { $script:failures.Add($Label); Write-Output "FAIL: $Label" }
}

function Get-LastNonEmptyLine([string] $Text) {
    $lines = @($Text -split '\r?\n' | ForEach-Object { $_ -replace "`e\[[0-9;]*[A-Za-z]", '' } | Where-Object { $_.Trim() })
    if ($lines.Count -eq 0) { return '' }
    return $lines[-1].Trim()
}

$work = Join-Path ([IO.Path]::GetTempPath()) ('release-gate-test-' + [guid]::NewGuid().ToString('N'))
$startedJobs = [System.Collections.Generic.List[object]]::new()

function Start-CaseJob([scriptblock] $ScriptBlock, [object[]] $ArgumentList) {
    $job = Start-ThreadJob -ThrottleLimit 12 -ScriptBlock $ScriptBlock -ArgumentList $ArgumentList
    $script:startedJobs.Add($job)
    return $job
}

function Wait-CaseJob([object] $Job, [int] $Expected) {
    $res = @(Receive-Job -Job $Job -Wait -AutoRemoveJob)
    if ($res.Count -ne 1 -or $res[0] -isnot [hashtable]) {
        throw "fixture job returned unexpected payload count: $($res.Count)"
    }
    # A case that ends otherwise than expected shows its whole output: the verdict line alone names no place.
    if ($res[0].Exit -ne $Expected) {
        Write-Host "case output (exit $($res[0].Exit), expected $Expected):`n$($res[0].Text)"
    }
    return $res[0]
}

$savedDisableFileDo = $env:FILEDO_CLI_DISABLE
$env:FILEDO_CLI_DISABLE = '1'

try {
    New-Item -ItemType Directory -Path $work -Force | Out-Null

    # --- Shared minimal git repository fixture ---
    $gitBase = Join-Path $work 'git-base'
    New-Item -ItemType Directory -Path (Join-Path $gitBase 'dev'), (Join-Path $gitBase 'docs/agent'), (Join-Path $gitBase 'tools/audit'), (Join-Path $gitBase 'release-verdicts') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $gitBase '.gitignore') -Value @('/dev/', '/docs/agent/', '/tools/audit/*.ps1', 'dirty-uncommitted.txt')
    Set-Content -LiteralPath (Join-Path $gitBase 'Directory.Build.props') -Value '<Project><PropertyGroup><Version>26.1216.2315</Version></PropertyGroup></Project>'
    Set-Content -LiteralPath (Join-Path $gitBase 'release-verdicts/26.1101.0000.json') -Value '{"gate":"smoke-playback","result":"PASS","version":"26.1101.0000"}'
    & git -C $gitBase init --quiet
    if ($LASTEXITCODE -ne 0) { throw 'git init failed in fixture' }
    & git -C $gitBase config user.name 'Test'
    & git -C $gitBase config user.email 'test@example.com'
    & git -C $gitBase config commit.gpgsign false
    & git -C $gitBase add .gitignore Directory.Build.props release-verdicts/26.1101.0000.json
    & git -C $gitBase commit -m 'fixture release candidate' --quiet
    if ($LASTEXITCODE -ne 0) { throw 'git commit failed in fixture' }
    $fixtureSha = (& git -C $gitBase rev-parse HEAD).Trim()
    $shortSha = $fixtureSha.Substring(0, 8)

    # Add dirty untracked file and maintainer-local gitignored inputs.
    Set-Content -LiteralPath (Join-Path $gitBase 'dirty-uncommitted.txt') -Value 'must-not-appear-in-clone'
    Set-Content -LiteralPath (Join-Path $gitBase 'dev/DOCUMENT_REGISTRY.jsonl') -Value '{"path":"README.md"}'
    Set-Content -LiteralPath (Join-Path $gitBase 'docs/agent/CODE_AUDIT.md') -Value '# local agent guide'
    Set-Content -LiteralPath (Join-Path $gitBase 'tools/audit/stub-audit.ps1') -Value '# local audit script'

    function New-CaseFixture {
        param(
            [Parameter(Mandatory)][string] $Name,
            [int] $PublishExit = 0,
            [int] $CheckExit = 0,
            [int] $HelpExit = 0,
            [int] $SmokeExit = 0,
            [int] $AuditExit = 0,
            [int] $PreflightExit = 0,
            [switch] $WithTiming
        )
        $caseDir = Join-Path $work $Name
        $repoDir = Join-Path $caseDir 'repo'
        $wsDir = Join-Path $caseDir 'ws'
        $stubsDir = Join-Path $caseDir 'stubs'
        $tracePath = Join-Path $caseDir 'trace.log'
        $publishCountPath = Join-Path $caseDir 'publish-count.log'
        $timingLogPath = Join-Path $repoDir 'dev/releases/timings.jsonl'

        Copy-Item -LiteralPath $gitBase -Destination $repoDir -Recurse -Force
        New-Item -ItemType Directory -Path $wsDir, $stubsDir -Force | Out-Null

        $pubStub = Join-Path $stubsDir 'publish.ps1'
        Set-Content -LiteralPath $pubStub -Value @"
param([string]`$ProjectPath, [string]`$OutputDirectory, [string]`$Configuration, [string]`$Runtime, [string]`$Version)
Add-Content -LiteralPath '$publishCountPath' -Value "publish|`$Configuration|`$Runtime|`$Version|`$OutputDirectory"
if ($PublishExit -eq 0) {
    New-Item -ItemType Directory -Path `$OutputDirectory -Force | Out-Null
    Set-Content -LiteralPath (Join-Path `$OutputDirectory 'StreamsPlayer.exe') -Value 'stub-exe-payload'
}
exit $PublishExit
"@

        $checkStub = Join-Path $stubsDir 'check.ps1'
        Set-Content -LiteralPath $checkStub -Value @"
param([string]`$Configuration)
`$cwd = (Get-Location).Path
`$dirty = (Test-Path -LiteralPath (Join-Path `$cwd 'dirty-uncommitted.txt'))
`$reg = (Test-Path -LiteralPath (Join-Path `$cwd 'dev/DOCUMENT_REGISTRY.jsonl'))
`$agent = (Test-Path -LiteralPath (Join-Path `$cwd 'docs/agent/CODE_AUDIT.md'))
`$audit = (Test-Path -LiteralPath (Join-Path `$cwd 'tools/audit/stub-audit.ps1'))
`$gitClean = [string]::IsNullOrWhiteSpace(((& git -C `$cwd status --porcelain) | Out-String))
Add-Content -LiteralPath '$tracePath' -Value "check|cfg=`$Configuration|cwd=`$cwd|dirty=`$dirty|reg=`$reg|agent=`$agent|audit=`$audit|gitClean=`$gitClean"
exit $CheckExit
"@

        $helpStub = Join-Path $stubsDir 'capture-help.ps1'
        Set-Content -LiteralPath $helpStub -Value @"
param([string]`$Exe, [switch]`$Check)
Add-Content -LiteralPath '$tracePath' -Value "help-capture|exe=`$Exe|check=`$Check|exists=`$(Test-Path -LiteralPath `$Exe -PathType Leaf)"
exit $HelpExit
"@

        $smokeStub = Join-Path $stubsDir 'smoke-playback.ps1'
        Set-Content -LiteralPath $smokeStub -Value @"
param([string]`$AppPath, [string]`$AudioUrl, [string]`$VideoUrl, [int]`$TimeoutSeconds)
Add-Content -LiteralPath '$tracePath' -Value "smoke-playback|app=`$AppPath|exists=`$(Test-Path -LiteralPath `$AppPath -PathType Leaf)"
if ($SmokeExit -eq 0) {
    `$vDir = Join-Path (Get-Location).Path 'release-verdicts'
    New-Item -ItemType Directory -Path `$vDir -Force | Out-Null
    Set-Content -LiteralPath (Join-Path `$vDir '26.1216.2315.json') -Value '{"gate":"smoke-playback","result":"PASS","version":"26.1216.2315"}'
}
exit $SmokeExit
"@

        $auditStub = Join-Path $stubsDir 'audit-verdict.ps1'
        Set-Content -LiteralPath $auditStub -Value @"
param([string]`$Version, [string]`$Root)
Add-Content -LiteralPath '$tracePath' -Value "audit-verdict|version=`$Version|root=`$Root"
exit $AuditExit
"@

        $preflightStub = Join-Path $stubsDir 'store-preflight.ps1'
        Set-Content -LiteralPath $preflightStub -Value @"
param([string]`$Root, [string]`$Version, [string]`$CredentialExpiry, [string]`$PreflightPath)
Add-Content -LiteralPath '$tracePath' -Value "store-preflight|version=`$Version|root=`$Root"
if ($PreflightExit -in 0, 1) {
    `$vDir = Join-Path `$Root 'release-verdicts'
    New-Item -ItemType Directory -Path `$vDir -Force | Out-Null
    Add-Content -LiteralPath (Join-Path `$vDir "`$Version.store-preflight.jsonl") -Value '{"kind":"read-only-preflight","exit":$PreflightExit}'
}
exit $PreflightExit
"@

        # The real helper, never a stub: a recorder that calls a sibling function fails only with the shipping file.
        $timingHelper = if ($WithTiming) { Join-Path $root 'scripts/ReleaseTiming.ps1' } else { $null }

        return [pscustomobject]@{
            RepoDir       = $repoDir
            WsDir         = $wsDir
            TracePath     = $tracePath
            PublishLog    = $publishCountPath
            TimingLog     = $timingLogPath
            PublishStub   = $pubStub
            CheckStub     = $checkStub
            HelpStub      = $helpStub
            SmokeStub     = $smokeStub
            AuditStub     = $auditStub
            PreflightStub = $preflightStub
            TimingHelper  = $timingHelper
        }
    }

    $invokeJob = {
        param($Script, $Case)
        $env:FILEDO_CLI_DISABLE = '1'
        $params = @{
            Root                    = $Case.RepoDir
            WorkspaceRoot           = $Case.WsDir
            PublishScriptPath       = $Case.PublishStub
            CheckScriptPath         = $Case.CheckStub
            HelpCaptureScriptPath   = $Case.HelpStub
            SmokeScriptPath         = $Case.SmokeStub
            AuditVerdictScriptPath  = $Case.AuditStub
            StorePreflightScriptPath = $Case.PreflightStub
        }
        if ($Case.TimingHelper) {
            $params['TimingHelperPath'] = $Case.TimingHelper
        }
        $global:LASTEXITCODE = 0
        $txt = (& $Script @params *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Launch all fixture cases in parallel ---
    $c1 = New-CaseFixture -Name 'c1-green'
    $c2 = New-CaseFixture -Name 'c2-fail-check' -CheckExit 1
    $c3 = New-CaseFixture -Name 'c3-fail-audit-after-smoke' -AuditExit 1
    $c4a = New-CaseFixture -Name 'c4a-cnv-help-exit2' -HelpExit 2
    $c4b = New-CaseFixture -Name 'c4b-cnv-preflight-exit4' -PreflightExit 4
    $c5 = New-CaseFixture -Name 'c5-fail-publish' -PublishExit 1
    $c6 = New-CaseFixture -Name 'c6-timing' -WithTiming

    $c7 = New-CaseFixture -Name 'c7-refused-preflight' -PreflightExit 1
    # A line of an earlier run that no commit holds: neither a green nor a refused run may lose it.
    $earlierLine = '{"kind":"read-only-preflight","note":"earlier"}'
    foreach ($case in $c1, $c7) {
        Set-Content -LiteralPath (Join-Path $case.RepoDir 'release-verdicts/26.1216.2315.store-preflight.jsonl') -Value $earlierLine
    }

    $j7 = Start-CaseJob -ScriptBlock $invokeJob -ArgumentList @($gateScript, $c7)
    $j1 = Start-CaseJob -ScriptBlock $invokeJob -ArgumentList @($gateScript, $c1)
    $j2 = Start-CaseJob -ScriptBlock $invokeJob -ArgumentList @($gateScript, $c2)
    $j3 = Start-CaseJob -ScriptBlock $invokeJob -ArgumentList @($gateScript, $c3)
    $j4a = Start-CaseJob -ScriptBlock $invokeJob -ArgumentList @($gateScript, $c4a)
    $j4b = Start-CaseJob -ScriptBlock $invokeJob -ArgumentList @($gateScript, $c4b)
    $j5 = Start-CaseJob -ScriptBlock $invokeJob -ArgumentList @($gateScript, $c5)
    $j6 = Start-CaseJob -ScriptBlock $invokeJob -ArgumentList @($gateScript, $c6)
    $j4c = Start-CaseJob -ArgumentList @($gateScript, (Join-Path $work 'missing-repo-0423')) -ScriptBlock {
        param($Script, $MissingRoot)
        $env:FILEDO_CLI_DISABLE = '1'
        $global:LASTEXITCODE = 0
        $txt = (& $Script -Root $MissingRoot *>&1 | Out-String)
        @{ Exit = $LASTEXITCODE; Text = $txt }
    }

    # --- Case 1 assertions: green single-publish run ---
    $r1 = Wait-CaseJob $j1 0
    $last1 = Get-LastNonEmptyLine $r1.Text
    Check ($r1.Exit -eq 0) "green run exits 0 (actual: $($r1.Exit))"
    Check ($last1 -match "^release-gate: PASS \(26\.1216\.2315, commit $shortSha, 5 gates, 2 verdict file\(s\) copied, ") "green run emits PASS verdict line (actual: '$last1')"
    $pub1 = @(Get-Content -LiteralPath $c1.PublishLog)
    Check ($pub1.Count -eq 1) "publish runs exactly once (actual: $($pub1.Count))"
    Check ($pub1[0] -match '^publish\|Release\|win-x64\|26\.1216\.2315\|') "publish targets Release win-x64 for candidate version"
    $trace1 = @(Get-Content -LiteralPath $c1.TracePath)
    $order1 = @($trace1 | ForEach-Object { ($_ -split '\|')[0] }) -join ','
    Check ($order1 -eq 'check,help-capture,smoke-playback,audit-verdict,store-preflight') "all five gates run in order (actual: $order1)"
    Check ($trace1[0] -match 'cfg=Release' -and $trace1[0] -match 'dirty=False' -and $trace1[0] -match 'reg=True' -and $trace1[0] -match 'agent=True' -and $trace1[0] -match 'audit=True' -and $trace1[0] -match 'gitClean=True') "clean clone excludes dirty files, stages local-only inputs, and keeps git status clean ($($trace1[0]))"
    Check ($trace1[0] -notmatch [regex]::Escape("cwd=$($c1.RepoDir)")) 'gates execute in clean clone outside source checkout'
    $helpExe = if ($trace1[1] -match 'exe=([^|]+)') { $Matches[1] } else { '' }
    $smokeApp = if ($trace1[2] -match 'app=([^|]+)') { $Matches[1] } else { '' }
    Check ($trace1[1] -match 'check=True' -and $trace1[1] -match 'exists=True') 'help-capture receives -Check and existing published exe'
    Check ($trace1[2] -match 'exists=True') 'smoke-playback receives existing published exe'
    Check ($helpExe -and $smokeApp -and $helpExe -ceq $smokeApp) "help-capture and smoke-playback reuse the exact same published exe (help='$helpExe', smoke='$smokeApp')"
    Check (Test-Path -LiteralPath (Join-Path $c1.RepoDir 'release-verdicts/26.1216.2315.json') -PathType Leaf) 'green run copies smoke verdict back to source release-verdicts/'
    Check (Test-Path -LiteralPath (Join-Path $c1.RepoDir 'release-verdicts/26.1216.2315.store-preflight.jsonl') -PathType Leaf) 'green run copies store preflight record back to source release-verdicts/'
    Check (Test-Path -LiteralPath (Join-Path $c1.RepoDir 'release-verdicts/26.1101.0000.json') -PathType Leaf) 'green run preserves existing historical verdict files'
    Check (@(Get-ChildItem -LiteralPath $c1.WsDir -Directory -ErrorAction SilentlyContinue).Count -eq 0) 'scratch workspace is removed after green run'

    # --- Case 2 assertions: stop on first red at check ---
    $r2 = Wait-CaseJob $j2 1
    $last2 = Get-LastNonEmptyLine $r2.Text
    Check ($r2.Exit -eq 1) "fail at check exits 1 (actual: $($r2.Exit))"
    Check ($last2 -eq "release-gate: FAIL (26.1216.2315, commit $shortSha, stopped at check, exit 1)") "fail at check emits expected FAIL verdict line (actual: '$last2')"
    $trace2 = @(Get-Content -LiteralPath $c2.TracePath)
    $order2 = @($trace2 | ForEach-Object { ($_ -split '\|')[0] }) -join ','
    Check ($order2 -eq 'check') "stop-on-first-red at check skips remaining gates (actual: $order2)"
    Check (-not (Test-Path -LiteralPath (Join-Path $c2.RepoDir 'release-verdicts/26.1216.2315.json'))) 'fail at check copies no verdict files back'

    # --- Case 3 assertions: stop on red at audit-verdict after smoke wrote verdict ---
    $r3 = Wait-CaseJob $j3 1
    $last3 = Get-LastNonEmptyLine $r3.Text
    Check ($r3.Exit -eq 1) "fail at audit-verdict exits 1 (actual: $($r3.Exit))"
    Check ($last3 -eq "release-gate: FAIL (26.1216.2315, commit $shortSha, stopped at audit-verdict, exit 1)") "fail at audit-verdict emits expected FAIL verdict line (actual: '$last3')"
    $trace3 = @(Get-Content -LiteralPath $c3.TracePath)
    $order3 = @($trace3 | ForEach-Object { ($_ -split '\|')[0] }) -join ','
    Check ($order3 -eq 'check,help-capture,smoke-playback,audit-verdict') "stop-on-first-red at audit-verdict skips store-preflight (actual: $order3)"
    Check (-not (Test-Path -LiteralPath (Join-Path $c3.RepoDir 'release-verdicts/26.1216.2315.json'))) 'red gate after smoke-playback does NOT copy smoke verdict back'

    # --- Case 4 assertions: CHECK-VERDICT exit 2 (COULD NOT VERIFY) ---
    $r4a = Wait-CaseJob $j4a 2
    $last4a = Get-LastNonEmptyLine $r4a.Text
    Check ($r4a.Exit -eq 2) "gate exit 2 propagates as exit 2 (actual: $($r4a.Exit))"
    Check ($last4a -eq "release-gate: COULD NOT VERIFY (26.1216.2315, commit $shortSha, stopped at help-capture, exit 2)") "gate exit 2 emits COULD NOT VERIFY line (actual: '$last4a')"
    $order4a = @((Get-Content -LiteralPath $c4a.TracePath) | ForEach-Object { ($_ -split '\|')[0] }) -join ','
    Check ($order4a -eq 'check,help-capture') "COULD NOT VERIFY at help-capture stops immediately (actual: $order4a)"

    $r4b = Wait-CaseJob $j4b 2
    $last4b = Get-LastNonEmptyLine $r4b.Text
    Check ($r4b.Exit -eq 2) "gate exit 4 maps to exit 2 (actual: $($r4b.Exit))"
    Check ($last4b -eq "release-gate: COULD NOT VERIFY (26.1216.2315, commit $shortSha, stopped at store-preflight, exit 4)") "gate exit 4 emits COULD NOT VERIFY line (actual: '$last4b')"
    Check (-not (Test-Path -LiteralPath (Join-Path $c4b.RepoDir 'release-verdicts/26.1216.2315.json'))) 'COULD NOT VERIFY at store-preflight copies no verdicts back'

    $r4c = Wait-CaseJob $j4c 2
    $last4c = Get-LastNonEmptyLine $r4c.Text
    Check ($r4c.Exit -eq 2) "missing repository root exits 2 (actual: $($r4c.Exit))"
    Check ($last4c -match '^release-gate: COULD NOT VERIFY \(unknown, commit unknown, repository root not found:') "missing repository root emits COULD NOT VERIFY line (actual: '$last4c')"

    # --- Case 5 assertions: publish failure stops before any gate ---
    $r5 = Wait-CaseJob $j5 1
    $last5 = Get-LastNonEmptyLine $r5.Text
    Check ($r5.Exit -eq 1) "publish failure exits 1 (actual: $($r5.Exit))"
    Check ($last5 -eq "release-gate: FAIL (26.1216.2315, commit $shortSha, stopped at publish, exit 1)") "publish failure emits FAIL verdict line (actual: '$last5')"
    Check (-not (Test-Path -LiteralPath $c5.TracePath)) 'publish failure executes zero gates'

    # --- Case 6 assertions: optional ReleaseTiming.ps1 integration ---
    $r6 = Wait-CaseJob $j6 0
    Check ($r6.Exit -eq 0) "run with optional ReleaseTiming.ps1 exits 0 (actual: $($r6.Exit))"
    $timings6 = @(if (Test-Path -LiteralPath $c6.TimingLog) { Get-Content -LiteralPath $c6.TimingLog | ForEach-Object { $_ | ConvertFrom-Json } })
    $timedSteps = @($timings6 | ForEach-Object { $_.step }) -join ','
    Check ($timedSteps -eq 'clone,publish,check,help-capture,smoke-playback,audit-verdict,store-preflight') "optional timing helper records all executed steps (actual: $timedSteps)"
    Check (@($timings6 | Where-Object { $_.version -cne '26.1216.2315' -or $_.kind -cne 'automated' -or $_.outcome -cne 'PASS' }).Count -eq 0) 'every timing record carries candidate version, automated kind, and PASS outcome'

    # --- Preflight record: appended, never replaced, also when the preflight refuses ---
    $r7 = Wait-CaseJob $j7 1
    foreach ($case in @(@($c1, 0), @($c7, 1))) {
        $record = @(Get-Content -LiteralPath (Join-Path $case[0].RepoDir 'release-verdicts/26.1216.2315.store-preflight.jsonl'))
        Check ($record.Count -eq 2 -and $record[0] -ceq $earlierLine -and $record[1] -match ('"exit":{0}' -f $case[1])) "preflight exit $($case[1]) keeps the earlier line and appends its own (actual: $($record -join ' / '))"
    }

    # --- Billable-wall static boundary check ---
    $rawSrc = [IO.File]::ReadAllText($gateScript)
    $helpEnd = $rawSrc.IndexOf('#>')
    $codeSrc = if ($helpEnd -ge 0) { $rawSrc.Substring($helpEnd + 2) } else { $rawSrc }
    Check ($helpEnd -ge 0 -and $codeSrc -notmatch '\b(git\s+tag|git\s+push|gh\s+release|msstore|winget)\b') 'Invoke-ReleaseGate stays strictly on build side of billable wall'
    Check ($codeSrc -notmatch '(?i)-Deploy(?!:\$false)') 'Invoke-ReleaseGate never invokes -Deploy'
}
catch {
    $reason = $_.Exception.Message -replace '\s+', ' '
    if ($failures.Count -eq 0) { Write-Output "release-gate-test: COULD NOT VERIFY ($reason)"; exit 2 }
    Write-Output "release-gate-test: the run stopped early: $reason"
}
finally {
    if ($null -eq $savedDisableFileDo) { Remove-Item Env:FILEDO_CLI_DISABLE -ErrorAction SilentlyContinue }
    else { $env:FILEDO_CLI_DISABLE = $savedDisableFileDo }
    foreach ($j in $startedJobs) {
        try { Remove-Job -Job $j -Force -ErrorAction SilentlyContinue } catch { }
    }
    if (Test-Path -LiteralPath $work) {
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($failures.Count -eq 0) { Write-Output "release-gate-test: PASS (run=$passed skipped=0)"; exit 0 }
Write-Output "release-gate-test: FAIL ($($failures.Count) of $($passed + $failures.Count) checks)"
exit 1
