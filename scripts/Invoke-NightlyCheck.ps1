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

function Resolve-SpecDraftScript([string] $ExplicitPath) {
    if ($ExplicitPath) {
        if (Test-Path -LiteralPath $ExplicitPath -PathType Leaf) { return [IO.Path]::GetFullPath($ExplicitPath) }
        return $null
    }
    $candidates = [System.Collections.Generic.List[string]]::new()
    if ($env:SZA_HARNESS_ROOT) {
        $candidates.Add((Join-Path $env:SZA_HARNESS_ROOT 'portfolio/spec-draft.ps1'))
    }
    if ($env:CLAUDE_PLUGIN_ROOT) {
        $candidates.Add((Join-Path $env:CLAUDE_PLUGIN_ROOT 'tools/harness/portfolio/spec-draft.ps1'))
    }
    $userHome = [Environment]::GetFolderPath('UserProfile')
    $portfolioRegistry = Join-Path $userHome '.sza/portfolio/registry.json'
    if (Test-Path -LiteralPath $portfolioRegistry -PathType Leaf) {
        try {
            $reg = Get-Content -LiteralPath $portfolioRegistry -Raw -Encoding utf8 | ConvertFrom-Json
            $projects = if ($reg.PSObject.Properties['projects']) { @($reg.projects) } else { @() }
            foreach ($p in $projects) {
                if ($p.PSObject.Properties['key'] -and $p.key -eq 'canon' -and $p.PSObject.Properties['path'] -and $p.path) {
                    $candidates.Add((Join-Path ([string]$p.path) 'tools/harness/portfolio/spec-draft.ps1'))
                }
            }
        }
        catch { }
    }
    $cache = Join-Path $userHome '.claude/plugins/cache/sza-unified-rules/sza'
    if (Test-Path -LiteralPath $cache -PathType Container) {
        $newestFirst = Get-ChildItem -LiteralPath $cache -Directory | Sort-Object -Descending -Property {
            $parsed = $null
            if ([version]::TryParse($_.Name, [ref]$parsed)) { $parsed } else { [version]'0.0' }
        }
        foreach ($dir in $newestFirst) {
            $candidates.Add((Join-Path $dir.FullName 'tools/harness/portfolio/spec-draft.ps1'))
        }
    }
    return $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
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

function Find-DuplicateNightlyTicket([string] $RepoRoot, [string] $Signature, [string] $CommitSha) {
    $planDir = Join-Path $RepoRoot 'PLAN'
    $ledgerPaths = @(
        (Join-Path $planDir 'spec-catalog.jsonl'),
        (Join-Path $planDir 'spec-catalog-archive.jsonl')
    ) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }

    $closedSameCommit = $null
    foreach ($ledgerPath in $ledgerPaths) {
        $lines = @([IO.File]::ReadAllLines($ledgerPath) | Where-Object { $_.Trim() })
        foreach ($line in $lines) {
            try { $row = $line | ConvertFrom-Json -ErrorAction Stop }
            catch { continue }
            $id = if ($row.PSObject.Properties['id']) { [string]$row.id } else { '' }
            $status = if ($row.PSObject.Properties['status']) { [string]$row.status } else { '' }
            if (-not $id) { continue }

            $specPath = $null
            if ($row.PSObject.Properties['file'] -and $row.file) {
                $candidate = Join-Path $RepoRoot ([string]$row.file)
                if (Test-Path -LiteralPath $candidate -PathType Leaf) { $specPath = $candidate }
            }
            if (-not $specPath -and (Test-Path -LiteralPath $planDir -PathType Container)) {
                $found = Get-ChildItem -LiteralPath $planDir -Filter "${id}_*.md" -File -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
                if ($found) { $specPath = $found.FullName }
            }
            if (-not $specPath) { continue }

            $content = [IO.File]::ReadAllText($specPath)
            if ($content.IndexOf("Nightly signature: $Signature", [StringComparison]::OrdinalIgnoreCase) -lt 0) {
                continue
            }

            $isClosed = $status -in @('Verified', 'Archived')
            if (-not $isClosed) {
                return [pscustomobject]@{ Action = 'deduplicated-open'; TicketId = $id }
            }
            if ($CommitSha -and $CommitSha -ne 'unknown' -and
                $content.IndexOf("Commit: $CommitSha", [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $closedSameCommit = $id
            }
        }
    }
    if ($closedSameCommit) {
        return [pscustomobject]@{ Action = 'deduplicated-closed-same-commit'; TicketId = $closedSameCommit }
    }
    return $null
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

$repoRoot = [IO.Path]::GetFullPath($Root)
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
        Copy-WorkingTreeFiltered -SourceDir $repoRoot -DestDir $workDir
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

    Write-Utf8File -Path $logPath -Text (($capturedLines.ToArray()) -join "`n")

    $verdict = if ($runnerExit -eq 0) { 'PASS' } elseif ($runnerExit -in 2, 4) { 'COULD NOT VERIFY' } else { 'FAIL' }
    $exitCode = if ($verdict -eq 'PASS') { 0 } elseif ($verdict -eq 'COULD NOT VERIFY') { 2 } else { 1 }
    $sigInfo = Get-FailureSignature -RunMode $Mode -ExitCode $runnerExit -LogLines ($capturedLines.ToArray())

    $ticketAction = 'none'
    $ticketId = ''

    if ($verdict -eq 'COULD NOT VERIFY') {
        $ticketAction = 'skipped-unverified'
    }
    elseif ($verdict -eq 'FAIL') {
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

    $clock.Stop()
    $durationSeconds = [Math]::Round($clock.Elapsed.TotalSeconds, 2)
    $relLogPath = ([IO.Path]::GetRelativePath($repoRoot, $logPath)) -replace '\\', '/'
    $record = [ordered]@{
        stamp           = $Stamp
        startedUtc      = $startedUtc
        finishedUtc     = [DateTime]::UtcNow.ToString('o')
        durationSeconds = $durationSeconds
        configuration   = $Configuration
        mode            = $Mode
        isolationMode   = $IsolationMode
        commit          = $commitSha
        exitCode        = $exitCode
        runnerExitCode  = $runnerExit
        verdict         = $verdict
        verdictLine     = $sigInfo.VerdictLine
        signature       = if ($verdict -eq 'PASS') { '' } else { $sigInfo.Signature }
        ticketAction    = $ticketAction
        ticketId        = $ticketId
        logPath         = $relLogPath
    }
    $prettyJson = $record | ConvertTo-Json -Depth 4
    $compactJson = $record | ConvertTo-Json -Compress -Depth 4
    Write-Utf8File -Path $verdictPath -Text ($prettyJson + "`n")
    Write-Utf8File -Path $latestPath -Text ($prettyJson + "`n")
    Append-Utf8Line -Path $historyPath -Line $compactJson

    Prune-OldNightlyRuns -NightlyRoot $OutputRoot -KeepCount $RetainRuns

    if ($verdict -eq 'PASS') {
        Write-Host ("nightly-check: PASS ({0}, {1}, commit {2}, {3:N1} s)" -f $Configuration, $Mode, $shortSha, $durationSeconds)
    }
    elseif ($verdict -eq 'FAIL') {
        $ticketSummary = if ($ticketId) { "${ticketAction}:${ticketId}" } else { $ticketAction }
        Write-Host ("nightly-check: FAIL ({0}, {1}, commit {2}, {3}, ticket={4})" -f $Configuration, $Mode, $shortSha, $sigInfo.Signature, $ticketSummary)
    }
    else {
        $reason = if ($sigInfo.VerdictLine) { $sigInfo.VerdictLine } else { "runner exit $runnerExit" }
        Write-Host ("nightly-check: COULD NOT VERIFY ({0}, {1}, {2})" -f $Configuration, $Mode, $reason)
    }
    exit $exitCode
}
catch {
    $msg = ($_.Exception.Message -replace '\s+', ' ').Trim()
    Write-Host "nightly-check: COULD NOT VERIFY ($Configuration, $Mode, $msg)"
    exit 2
}
finally {
    if ($workDir -and -not $KeepWorkspace -and (Test-Path -LiteralPath $workDir)) {
        Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
