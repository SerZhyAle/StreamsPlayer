#requires -Version 7.0
<#
.SYNOPSIS
    Nightly unattended Release build and full test/check runner for StreamsPlayer (STRWIN-0421).

.DESCRIPTION
    Executes the full Release build and test/check suite in an isolated clean clone (or filtered
    working copy) outside the shared checkout so it never collides with robots or attended sessions
    (canon TESTING_AND_QA.md section 2, CANONR-0505). Strictly on the build side of the billable wall:
    never tags, deploys, releases, or publishes.

    Writes dated logs and structured verdicts under temp/nightly/<stamp>/, updates temp/nightly/latest.json
    and temp/nightly/history.jsonl, prunes older run folders beyond -RetainRuns, and on FAIL files a
    deduplicated Draft bugfix ticket via spec-draft.ps1.

    Exit codes (CHECK-VERDICT):
      0  PASS
      1  FAIL (build, tests, or gate failed)
      2  COULD NOT VERIFY (setup, isolation, or tool prerequisite error)

    Verdict line:
      nightly-check: PASS (<Configuration>, <Mode>, commit <shortSha>, <seconds> s)
      nightly-check: FAIL (<Configuration>, <Mode>, commit <shortSha>, <signature>, ticket=<ticketAction>)
      nightly-check: COULD NOT VERIFY (<Configuration>, <Mode>, <reason>)
#>
[CmdletBinding()]
param(
    [string] $Root = (Split-Path $PSScriptRoot -Parent),
    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',
    [ValidateSet('check', 'test')]
    [string] $Mode = 'check',
    [string] $OutputRoot,
    [string] $WorkspaceRoot,
    [ValidateSet('git-clone', 'working-copy')]
    [string] $IsolationMode = 'git-clone',
    [switch] $KeepWorkspace,
    [switch] $NoFileTicket,
    [string] $SpecDraftPath,
    [string] $RunnerScriptPath,
    [string] $ProjectKey = 'streams-win',
    [string] $Stamp,
    [ValidateRange(1, 365)]
    [int] $RetainRuns = 14
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
. (Join-Path $PSScriptRoot 'NightlyTicket.ps1')

function Write-Utf8File([string] $Path, [string] $Text) {
    $dir = Split-Path -Parent $Path
    if ($dir -and -not [IO.Directory]::Exists($dir)) {
        [void][IO.Directory]::CreateDirectory($dir)
    }
    [IO.File]::WriteAllText($Path, $Text, $utf8NoBom)
}

function Append-Utf8Line([string] $Path, [string] $Line) {
    $dir = Split-Path -Parent $Path
    if ($dir -and -not [IO.Directory]::Exists($dir)) {
        [void][IO.Directory]::CreateDirectory($dir)
    }
    [IO.File]::AppendAllText($Path, $Line + "`n", $utf8NoBom)
}

function Copy-WorkingTreeFiltered([string] $SourceDir, [string] $DestDir) {
    $excludedDirs = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($name in '.git', 'bin', 'obj', 'temp', 'tmp', 'dist', 'PLAN', '.vs', 'node_modules') {
        [void]$excludedDirs.Add($name)
    }
    [void][IO.Directory]::CreateDirectory($DestDir)
    $stack = [System.Collections.Generic.Stack[string]]::new()
    $stack.Push($SourceDir)
    while ($stack.Count -gt 0) {
        $current = $stack.Pop()
        $rel = [IO.Path]::GetRelativePath($SourceDir, $current)
        $targetDir = if ($rel -eq '.') { $DestDir } else { Join-Path $DestDir $rel }
        if (-not [IO.Directory]::Exists($targetDir)) { [void][IO.Directory]::CreateDirectory($targetDir) }
        foreach ($file in [IO.Directory]::GetFiles($current)) {
            $destFile = Join-Path $targetDir ([IO.Path]::GetFileName($file))
            [IO.File]::Copy($file, $destFile, $true)
        }
        foreach ($sub in [IO.Directory]::GetDirectories($current)) {
            $name = [IO.Path]::GetFileName($sub)
            if (-not $excludedDirs.Contains($name)) {
                $stack.Push($sub)
            }
        }
    }
}

function Copy-LocalOnlyCheckInputs([string] $SourceRoot, [string] $CloneRoot) {
    $registrySrc = Join-Path $SourceRoot 'dev/DOCUMENT_REGISTRY.jsonl'
    if (Test-Path -LiteralPath $registrySrc -PathType Leaf) {
        $registryDst = Join-Path $CloneRoot 'dev/DOCUMENT_REGISTRY.jsonl'
        $dstParent = Split-Path -Parent $registryDst
        if (-not [IO.Directory]::Exists($dstParent)) { [void][IO.Directory]::CreateDirectory($dstParent) }
        [IO.File]::Copy($registrySrc, $registryDst, $true)
    }
    # tools/audit/Test-AuditTools.ps1 reads the gitignored method documents, as Invoke-ReleaseGate.ps1 stages them.
    $agentSrc = Join-Path $SourceRoot 'docs/agent'
    if (Test-Path -LiteralPath $agentSrc -PathType Container) {
        Copy-WorkingTreeFiltered -SourceDir $agentSrc -DestDir (Join-Path $CloneRoot 'docs/agent')
    }
    $auditSrc = Join-Path $SourceRoot 'tools/audit'
    if (Test-Path -LiteralPath $auditSrc -PathType Container) {
        $auditScripts = @(Get-ChildItem -LiteralPath $auditSrc -Filter '*.ps1' -File)
        if ($auditScripts.Count -gt 0) {
            $auditDst = Join-Path $CloneRoot 'tools/audit'
            if (-not [IO.Directory]::Exists($auditDst)) { [void][IO.Directory]::CreateDirectory($auditDst) }
            foreach ($scriptFile in $auditScripts) {
                [IO.File]::Copy($scriptFile.FullName, (Join-Path $auditDst $scriptFile.Name), $true)
            }
        }
    }
}

function Get-FailureSignature([string] $RunMode, [int] $ExitCode, [string[]] $LogLines) {
    $verdictLine = ''
    for ($i = $LogLines.Count - 1; $i -ge 0; $i--) {
        $trimmed = $LogLines[$i].Trim()
        if ($trimmed -match '^(check|tests):\s*(FAIL|COULD NOT VERIFY|PASS)\b') {
            $verdictLine = $trimmed
            break
        }
    }
    if (-not $verdictLine) {
        for ($i = $LogLines.Count - 1; $i -ge 0; $i--) {
            $trimmed = $LogLines[$i].Trim()
            if ($trimmed) { $verdictLine = $trimmed; break }
        }
    }

    $token = "exit-$ExitCode"
    if ($verdictLine -match '^check:\s*FAIL\s*\((?:Release|Debug),\s*([^;)]+)') {
        $items = @($Matches[1] -split ',' | ForEach-Object { ($_.Trim().ToLowerInvariant() -replace '[^a-z0-9_-]', '') } | Where-Object { $_ } | Sort-Object -Unique)
        if ($items.Count -gt 0) { $token = ($items -join '+') }
    }
    elseif ($verdictLine -match '^tests:\s*FAIL\b') {
        $token = 'tests'
    }
    elseif ($verdictLine -match '^(?:restore|build|tests)\s+failed') {
        $token = ($verdictLine -split '\s+')[0].ToLowerInvariant()
    }
    return [pscustomobject]@{
        Signature   = "nightly-red:${RunMode}:${token}"
        ShortToken  = $token
        VerdictLine = $verdictLine
    }
}

function Prune-OldNightlyRuns([string] $NightlyRoot, [int] $KeepCount) {
    if (-not (Test-Path -LiteralPath $NightlyRoot -PathType Container)) { return }
    $datedDirs = @(Get-ChildItem -LiteralPath $NightlyRoot -Directory |
        Where-Object { $_.Name -match '^\d{8}-\d{6}$' } |
        Sort-Object -Descending -Property Name)
    if ($datedDirs.Count -le $KeepCount) { return }
    foreach ($old in $datedDirs | Select-Object -Skip $KeepCount) {
        Remove-Item -LiteralPath $old.FullName -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Save-Verdict([System.Collections.IDictionary] $Record, [switch] $History) {
    $Record.finishedUtc = [DateTime]::UtcNow.ToString('o')
    $Record.durationSeconds = [Math]::Round($clock.Elapsed.TotalSeconds, 2)
    $pretty = ($Record | ConvertTo-Json -Depth 4) + "`n"
    Write-Utf8File -Path $verdictPath -Text $pretty
    Write-Utf8File -Path $latestPath -Text $pretty
    if ($History) { Append-Utf8Line -Path $historyPath -Line ($Record | ConvertTo-Json -Compress -Depth 4) }
}

function New-VerdictRecord([string] $Verdict, [int] $ExitCode, $RunnerExit, [string] $VerdictLine, [string] $Signature, [string] $TicketAction) {
    return [ordered]@{
        stamp           = $Stamp
        startedUtc      = $startedUtc
        finishedUtc     = ''
        durationSeconds = 0
        configuration   = $Configuration
        mode            = $Mode
        isolationMode   = $IsolationMode
        commit          = $commitSha
        exitCode        = $ExitCode
        runnerExitCode  = $RunnerExit
        verdict         = $Verdict
        verdictLine     = $VerdictLine
        signature       = $Signature
        ticketAction    = $TicketAction
        ticketId        = ''
        logPath         = ([IO.Path]::GetRelativePath($repoRoot, $logPath)) -replace '\\', '/'
    }
}

function Write-VerdictLine([System.Collections.IDictionary] $Record) {
    if ($Record.verdict -eq 'PASS') {
        Write-Host ("nightly-check: PASS ({0}, {1}, commit {2}, {3:N1} s)" -f $Configuration, $Mode, $shortSha, $Record.durationSeconds)
    }
    elseif ($Record.verdict -eq 'FAIL') {
        $ticketSummary = if ($Record.ticketId) { "$($Record.ticketAction):$($Record.ticketId)" } else { $Record.ticketAction }
        Write-Host ("nightly-check: FAIL ({0}, {1}, commit {2}, {3}, ticket={4})" -f $Configuration, $Mode, $shortSha, $Record.signature, $ticketSummary)
    }
    else {
        $reason = if ($Record.verdictLine) { $Record.verdictLine } else { "runner exit $($Record.runnerExitCode)" }
        Write-Host ("nightly-check: COULD NOT VERIFY ({0}, {1}, {2})" -f $Configuration, $Mode, $reason)
    }
}

$repoRoot = [IO.Path]::GetFullPath($Root)
$hasExplicitOutput = [bool]$OutputRoot
if (-not $OutputRoot) { $OutputRoot = Join-Path $repoRoot 'temp/nightly' }
else { $OutputRoot = [IO.Path]::GetFullPath($OutputRoot) }
if (-not $Stamp) { $Stamp = [DateTime]::Now.ToString('yyyyMMdd-HHmmss') }

$runDir = Join-Path $OutputRoot $Stamp
$logPath = Join-Path $runDir 'run.log'
$verdictPath = Join-Path $runDir 'verdict.json'
$latestPath = Join-Path $OutputRoot 'latest.json'
$historyPath = Join-Path $OutputRoot 'history.jsonl'

$startedUtc = [DateTime]::UtcNow.ToString('o')
$clock = [System.Diagnostics.Stopwatch]::StartNew()
$workDir = $null
$commitSha = 'unknown'
$shortSha = 'unknown'
$record = $null
$historyWritten = $false

try {
    if (-not (Test-Path -LiteralPath $repoRoot -PathType Container)) {
        throw "repository root does not exist: $repoRoot"
    }
    [void][IO.Directory]::CreateDirectory($runDir)

    $gitCmd = Get-Command git -ErrorAction SilentlyContinue
    if ($null -ne $gitCmd) {
        $global:LASTEXITCODE = 0
        $shaOut = & $gitCmd.Source -C $repoRoot rev-parse HEAD 2>$null
        if ($LASTEXITCODE -eq 0 -and $shaOut) {
            $commitSha = ([string](@($shaOut)[0])).Trim()
            $shortSha = if ($commitSha.Length -ge 8) { $commitSha.Substring(0, 8) } else { $commitSha }
        }
    }

    $wsParent = if ($WorkspaceRoot) { [IO.Path]::GetFullPath($WorkspaceRoot) } else { [IO.Path]::GetTempPath() }
    [void][IO.Directory]::CreateDirectory($wsParent)
    $workDir = Join-Path $wsParent ("streamsplayer-nightly-$Stamp-" + [guid]::NewGuid().ToString('N').Substring(0, 8))

    if ($IsolationMode -eq 'git-clone') {
        if ($null -eq $gitCmd) { throw 'git not found on PATH for git-clone isolation' }
        $global:LASTEXITCODE = 0
        $cloneOut = & $gitCmd.Source clone --no-hardlinks --quiet $repoRoot $workDir 2>&1
        if ($LASTEXITCODE -ne 0) {
            throw "git clone failed (exit $LASTEXITCODE): $(($cloneOut | Out-String).Trim())"
        }
        if ($Mode -eq 'check') {
            Copy-LocalOnlyCheckInputs -SourceRoot $repoRoot -CloneRoot $workDir
        }
    }
    else {
        # A copy without .git fails every `git ls-files` check. A no-checkout clone plus an index reset gives the
        # copy git metadata without reading a live .git another session may be writing.
        $isGitSource = $null -ne $gitCmd -and (Test-Path -LiteralPath (Join-Path $repoRoot '.git'))
        if ($isGitSource) {
            $global:LASTEXITCODE = 0
            $cloneOut = & $gitCmd.Source clone --no-checkout --no-hardlinks --quiet $repoRoot $workDir 2>&1
            if ($LASTEXITCODE -eq 0) { $cloneOut = & $gitCmd.Source -C $workDir reset --quiet 2>&1 }
            if ($LASTEXITCODE -ne 0) {
                throw "git metadata for the working copy failed (exit $LASTEXITCODE): $(($cloneOut | Out-String).Trim())"
            }
        }
        Copy-WorkingTreeFiltered -SourceDir $repoRoot -DestDir $workDir
        $excludeSrc = Join-Path $repoRoot '.git/info/exclude'
        if ($isGitSource -and (Test-Path -LiteralPath $excludeSrc -PathType Leaf)) {
            Write-Utf8File -Path (Join-Path $workDir '.git/info/exclude') -Text ([IO.File]::ReadAllText($excludeSrc))
        }
    }

    $pwsh = (Get-Process -Id $PID).Path
    $capturedLines = [System.Collections.Generic.List[string]]::new()
    $runnerExit = 0

    Push-Location $workDir
    try {
        if ($RunnerScriptPath) {
            $resolvedRunner = [IO.Path]::GetFullPath($RunnerScriptPath)
            if (-not (Test-Path -LiteralPath $resolvedRunner -PathType Leaf)) {
                throw "runner script not found: $resolvedRunner"
            }
            $global:LASTEXITCODE = 0
            $out = & $pwsh -NoProfile -File $resolvedRunner -Configuration $Configuration -Mode $Mode 2>&1
            $runnerExit = $LASTEXITCODE
            foreach ($line in @($out)) { $capturedLines.Add([string]$line) }
        }
        elseif ($Mode -eq 'check') {
            $checkScript = Join-Path $workDir 'scripts/check.ps1'
            if (-not (Test-Path -LiteralPath $checkScript -PathType Leaf)) {
                throw "scripts/check.ps1 missing from isolated workspace"
            }
            $global:LASTEXITCODE = 0
            $out = & $pwsh -NoProfile -File $checkScript -Configuration $Configuration 2>&1
            $runnerExit = $LASTEXITCODE
            foreach ($line in @($out)) { $capturedLines.Add([string]$line) }
        }
        else {
            $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
            if ($null -eq $dotnetCmd) {
                $capturedLines.Add('restore: COULD NOT VERIFY (dotnet not found on PATH)')
                $runnerExit = 2
            }
            else {
                $global:LASTEXITCODE = 0
                $restoreOut = & $dotnetCmd.Source restore StreamsPlayer.sln 2>&1
                $restoreExit = $LASTEXITCODE
                foreach ($line in @($restoreOut)) { $capturedLines.Add([string]$line) }
                if ($restoreExit -ne 0) {
                    $capturedLines.Add("restore failed (exit $restoreExit)")
                    $runnerExit = $restoreExit
                }
                else {
                    $global:LASTEXITCODE = 0
                    $buildOut = & $dotnetCmd.Source build StreamsPlayer.sln -c $Configuration --no-restore 2>&1
                    $buildExit = $LASTEXITCODE
                    foreach ($line in @($buildOut)) { $capturedLines.Add([string]$line) }
                    if ($buildExit -ne 0) {
                        $capturedLines.Add("build failed (exit $buildExit)")
                        $runnerExit = $buildExit
                    }
                    else {
                        $testScript = Join-Path $workDir 'scripts/test.ps1'
                        $global:LASTEXITCODE = 0
                        $testOut = & $pwsh -NoProfile -File $testScript -Configuration $Configuration -NoBuild 2>&1
                        $runnerExit = $LASTEXITCODE
                        foreach ($line in @($testOut)) { $capturedLines.Add([string]$line) }
                    }
                }
            }
        }
    }
    finally {
        Pop-Location
    }

    $verdict = if ($runnerExit -eq 0) { 'PASS' } elseif ($runnerExit -in 2, 4) { 'COULD NOT VERIFY' } else { 'FAIL' }
    $exitCode = if ($verdict -eq 'PASS') { 0 } elseif ($verdict -eq 'COULD NOT VERIFY') { 2 } else { 1 }
    $sigInfo = Get-FailureSignature -RunMode $Mode -ExitCode $runnerExit -LogLines ($capturedLines.ToArray())
    $signature = if ($verdict -eq 'PASS') { '' } else { $sigInfo.Signature }
    $initialAction = if ($verdict -eq 'PASS') { 'none' } elseif ($verdict -eq 'FAIL') { 'pending' } else { 'skipped-unverified' }
    $record = New-VerdictRecord -Verdict $verdict -ExitCode $exitCode -RunnerExit $runnerExit -VerdictLine $sigInfo.VerdictLine -Signature $signature -TicketAction $initialAction

    Write-Utf8File -Path $logPath -Text (($capturedLines.ToArray()) -join "`n")
    Save-Verdict -Record $record

    if ($verdict -eq 'FAIL') {
        $ticketAction = 'file-failed-error'
        $ticketId = ''
        try {
            if ($NoFileTicket) {
                $ticketAction = 'skipped-flag'
            }
            else {
                $dup = Find-DuplicateNightlyTicket -RepoRoot $repoRoot -Signature $sigInfo.Signature -CommitSha $commitSha
                if ($null -ne $dup) {
                    $ticketAction = $dup.Action
                    $ticketId = $dup.TicketId
                }
                else {
                    $specDraft = Resolve-SpecDraftScript -ExplicitPath $SpecDraftPath
                    if (-not $specDraft) {
                        $ticketAction = 'missing-spec-draft'
                    }
                    else {
                        $tailLines = if ($capturedLines.Count -gt 40) {
                            $capturedLines.GetRange($capturedLines.Count - 40, 40).ToArray()
                        } else {
                            $capturedLines.ToArray()
                        }
                        $relLog = ([IO.Path]::GetRelativePath($repoRoot, $logPath)) -replace '\\', '/'
                        $draftText = @(
                            "Nightly unattended $Mode ($Configuration) failed on commit $shortSha."
                            ''
                            "Nightly signature: $($sigInfo.Signature)"
                            "Commit: $commitSha"
                            "Verdict: $($sigInfo.VerdictLine)"
                            "Log: $relLog"
                            ''
                            'Last log lines:'
                            '```'
                        ) + $tailLines + @('```')
                        $draftTextPath = Join-Path $runDir 'ticket-draft.txt'
                        Write-Utf8File -Path $draftTextPath -Text ($draftText -join "`n")

                        $safeToken = ($sigInfo.ShortToken -replace '[^a-z0-9-]', '-' -replace '-+', '-').Trim('-')
                        if (-not $safeToken) { $safeToken = 'failure' }
                        $slug = "bugfix-nightly-$Mode-$safeToken"
                        if ($slug.Length -gt 56) { $slug = $slug.Substring(0, 56).TrimEnd('-') }

                        $global:LASTEXITCODE = 0
                        $draftArgs = @(
                            '-NoProfile', '-File', $specDraft,
                            '-Project', $ProjectKey,
                            '-Slug', $slug,
                            '-TextFile', $draftTextPath,
                            '-Complexity', '3 - fix nightly unattended build or test failure',
                            '-DedupQuery', $sigInfo.Signature,
                            '-AllowClosedDuplicate',
                            '-NoPin'
                        )
                        $draftOut = & $pwsh @draftArgs 2>&1
                        $draftExit = $LASTEXITCODE
                        $draftOutText = ($draftOut | Out-String).Trim()
                        if ($draftExit -eq 0) {
                            $ticketAction = 'filed'
                            if ($draftOutText -match 'drafted\s+\S+:([A-Z]+-\d+)') {
                                $ticketId = $Matches[1]
                            }
                        }
                        elseif ($draftExit -eq 3) {
                            $ticketAction = 'deduplicated-closed'
                        }
                        else {
                            $ticketAction = "file-failed-exit-$draftExit"
                        }
                    }
                }
            }
        }
        catch {
            $ticketAction = 'file-failed-error'
            Write-Host "nightly-check: ticket filing failed: $(($_.Exception.Message -replace '\s+', ' ').Trim())"
        }
        $record.ticketAction = $ticketAction
        $record.ticketId = $ticketId
    }

    Save-Verdict -Record $record -History
    $historyWritten = $true

    Prune-OldNightlyRuns -NightlyRoot $OutputRoot -KeepCount $RetainRuns

    Write-VerdictLine -Record $record
    exit $exitCode
}
catch {
    $msg = ($_.Exception.Message -replace '\s+', ' ').Trim()
    if ($null -ne $record) {
        # The runner was judged: a later error never downgrades that answer.
        Write-Host "nightly-check: error after the verdict: $msg"
        if (-not $historyWritten) {
            if ($record.ticketAction -eq 'pending') { $record.ticketAction = 'file-failed-error' }
            try { Save-Verdict -Record $record -History }
            catch { Write-Host "nightly-check: verdict files not written: $($_.Exception.Message -replace '\s+', ' ')" }
        }
        Write-VerdictLine -Record $record
        exit $record.exitCode
    }
    # A missing repository root is not created just to hold the default output folder.
    if ($hasExplicitOutput -or (Test-Path -LiteralPath $repoRoot -PathType Container)) {
        try {
            $unjudged = New-VerdictRecord -Verdict 'COULD NOT VERIFY' -ExitCode 2 -RunnerExit $null -VerdictLine $msg -Signature '' -TicketAction 'skipped-unverified'
            Save-Verdict -Record $unjudged -History
        }
        catch { Write-Host "nightly-check: verdict files not written: $($_.Exception.Message -replace '\s+', ' ')" }
    }
    Write-Host "nightly-check: COULD NOT VERIFY ($Configuration, $Mode, $msg)"
    exit 2
}
finally {
    if ($workDir -and -not $KeepWorkspace -and (Test-Path -LiteralPath $workDir)) {
        Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
