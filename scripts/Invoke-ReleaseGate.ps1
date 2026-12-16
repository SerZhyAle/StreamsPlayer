#requires -Version 7.0
<#
.SYNOPSIS
    Unified clean-clone, single-publish local release gate for StreamsPlayer (STRWIN-0423).

.DESCRIPTION
    Creates one clean clone of the candidate commit, stages the maintainer-local gitignored inputs
    required for local parity checks (dev/DOCUMENT_REGISTRY.jsonl, docs/agent/, and tools/audit/*.ps1
    per scripts/release.ps1 step 3), publishes the self-contained win-x64 Release application ONCE
    outside the clone tree, and reuses that single publish across every local release gate in order:

      1. check            scripts/check.ps1 -Configuration Release
      2. help-capture     tools/help/capture-help.ps1 -Exe <published> -Check
      3. smoke-playback   scripts/smoke-playback.ps1 -AppPath <published>
      4. audit-verdict    scripts/Assert-AuditVerdict.ps1 -Version <version> -Root <clone>
      5. store-preflight  scripts/Invoke-StorePreflight.ps1 -Root <clone> -Version <version>

    Stops immediately at the first red gate. Copies newly written or updated files under
    release-verdicts/ back to the source repository ONLY when all five gates pass. Optionally
    records per-step durations via scripts/ReleaseTiming.ps1 when present.

    Strictly on the build side of the billable wall: never tags, pushes, deploys, uploads, or
    publishes anything.

    Exit codes (CHECK-VERDICT):
      0  PASS (all gates green and resulting verdicts copied back)
      1  FAIL (publish or a release gate failed)
      2  COULD NOT VERIFY (prerequisite/setup failure or a gate returned 2 or 4)

    Last stdout line:
      release-gate: PASS (<version>, commit <shortSha>, <n> gates, <m> verdict file(s) copied, <s> s)
      release-gate: FAIL (<version>, commit <shortSha>, stopped at <step>, exit <code>)
      release-gate: COULD NOT VERIFY (<version>, commit <shortSha>, <reason>)
#>
[CmdletBinding()]
param(
    [string] $Root = (Split-Path $PSScriptRoot -Parent),
    [string] $Ref = 'HEAD',
    [string] $Version,
    [string] $WorkspaceRoot,
    [switch] $KeepWorkspace,
    [string] $AudioUrl,
    [string] $VideoUrl,
    [ValidateRange(5, 600)]
    [int] $TimeoutSeconds,
    [string] $CredentialExpiry,
    [string] $PreflightPath,
    [string] $PublishScriptPath,
    [string] $CheckScriptPath,
    [string] $HelpCaptureScriptPath,
    [string] $SmokeScriptPath,
    [string] $AuditVerdictScriptPath,
    [string] $StorePreflightScriptPath,
    [string] $TimingHelperPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$clock = [System.Diagnostics.Stopwatch]::StartNew()
$workDir = $null
$resolvedVersion = if ($Version) { $Version } else { 'unknown' }
$commitSha = 'unknown'
$shortSha = 'unknown'
$timingCommand = $null
$repoRoot = $null
$fileDoLoaded = $false

function Resolve-TimingRecorder([string] $HelperPath) {
    if (-not $HelperPath -or -not (Test-Path -LiteralPath $HelperPath -PathType Leaf)) {
        return $null
    }
    try {
        . $HelperPath
        return (Get-Command -Name 'Write-ReleaseStepTiming', 'Add-ReleaseStepTiming', 'Add-ReleaseTiming' `
            -CommandType Function -ErrorAction SilentlyContinue | Select-Object -First 1)
    }
    catch {
        Write-Warning "release-gate: optional timing helper '$HelperPath' could not be loaded: $($_.Exception.Message)"
        return $null
    }
}

function Record-StepTiming {
    param(
        [Parameter(Mandatory)][string] $Step,
        [Parameter(Mandatory)][DateTime] $StartedUtc,
        [Parameter(Mandatory)][DateTime] $FinishedUtc,
        [Parameter(Mandatory)][string] $Outcome
    )
    if ($null -eq $script:timingCommand) { return }
    try {
        $duration = [Math]::Round(($FinishedUtc - $StartedUtc).TotalSeconds, 3)
        $params = $script:timingCommand.Parameters
        $invokeArgs = @{}
        if ($params.ContainsKey('Version')) { $invokeArgs['Version'] = $script:resolvedVersion }
        if ($params.ContainsKey('Step')) { $invokeArgs['Step'] = $Step }
        elseif ($params.ContainsKey('StepName')) { $invokeArgs['StepName'] = $Step }
        elseif ($params.ContainsKey('Name')) { $invokeArgs['Name'] = $Step }
        if ($params.ContainsKey('Kind')) { $invokeArgs['Kind'] = 'automated' }
        if ($params.ContainsKey('StartedUtc')) { $invokeArgs['StartedUtc'] = $StartedUtc.ToString('o') }
        elseif ($params.ContainsKey('StartUtc')) { $invokeArgs['StartUtc'] = $StartedUtc.ToString('o') }
        elseif ($params.ContainsKey('StartedAt')) { $invokeArgs['StartedAt'] = $StartedUtc.ToString('o') }
        if ($params.ContainsKey('FinishedUtc')) { $invokeArgs['FinishedUtc'] = $FinishedUtc.ToString('o') }
        elseif ($params.ContainsKey('EndUtc')) { $invokeArgs['EndUtc'] = $FinishedUtc.ToString('o') }
        elseif ($params.ContainsKey('FinishedAt')) { $invokeArgs['FinishedAt'] = $FinishedUtc.ToString('o') }
        if ($params.ContainsKey('DurationSeconds')) { $invokeArgs['DurationSeconds'] = $duration }
        if ($params.ContainsKey('Outcome')) { $invokeArgs['Outcome'] = $Outcome }
        if ($params.ContainsKey('Root') -and $script:repoRoot) { $invokeArgs['Root'] = $script:repoRoot }
        & $script:timingCommand @invokeArgs | Out-Null
    }
    catch {
        Write-Warning "release-gate: optional timing record for '$Step' failed: $($_.Exception.Message)"
    }
}

function Copy-LocalOnlyInputs([string] $SourceRoot, [string] $CloneRoot) {
    $registrySrc = Join-Path $SourceRoot 'dev/DOCUMENT_REGISTRY.jsonl'
    if (Test-Path -LiteralPath $registrySrc -PathType Leaf) {
        Copy-FileDoItem -Source $registrySrc -Destination (Join-Path $CloneRoot 'dev/DOCUMENT_REGISTRY.jsonl') -Replace -Permanent
    }

    $agentSrc = Join-Path $SourceRoot 'docs/agent'
    if (Test-Path -LiteralPath $agentSrc -PathType Container) {
        $agentDst = Join-Path $CloneRoot 'docs/agent'
        if (@(Get-ChildItem -LiteralPath $agentSrc -Force -ErrorAction SilentlyContinue).Count -gt 0) {
            Copy-FileDoItem -Source $agentSrc -Destination $agentDst -Replace -Permanent
        }
        else {
            [void][IO.Directory]::CreateDirectory($agentDst)
        }
    }

    $auditSrc = Join-Path $SourceRoot 'tools/audit'
    if (Test-Path -LiteralPath $auditSrc -PathType Container) {
        $auditScripts = @(Get-ChildItem -LiteralPath $auditSrc -Filter '*.ps1' -File)
        if ($auditScripts.Count -gt 0) {
            $auditDst = Join-Path $CloneRoot 'tools/audit'
            if (-not [IO.Directory]::Exists($auditDst)) {
                [void][IO.Directory]::CreateDirectory($auditDst)
            }
            foreach ($scriptFile in $auditScripts) {
                Copy-FileDoItem -Source $scriptFile.FullName -Destination (Join-Path $auditDst $scriptFile.Name) -Replace -Permanent
            }
        }
    }
}

function Get-VerdictSnapshot([string] $VerdictsDir) {
    $map = @{}
    if (-not (Test-Path -LiteralPath $VerdictsDir -PathType Container)) {
        return $map
    }
    foreach ($file in @(Get-ChildItem -LiteralPath $VerdictsDir -File)) {
        $map[$file.Name] = Get-FileDoSha256 -Path $file.FullName
    }
    return $map
}

function Resolve-GateScript([string] $ExplicitPath, [string] $CloneRoot, [string] $RelativePath, [string] $StepName) {
    if ($ExplicitPath) {
        $full = [IO.Path]::GetFullPath($ExplicitPath)
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
            throw "override script for '$StepName' not found: $full"
        }
        return $full
    }
    $candidate = Join-Path $CloneRoot $RelativePath
    if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
        throw "required gate script for '$StepName' missing from clone: $RelativePath"
    }
    return $candidate
}

try {
    . (Join-Path $PSScriptRoot 'ReleaseVersion.ps1')
    . (Join-Path $PSScriptRoot 'FileDoCli.ps1')
    $fileDoLoaded = $true

    if (-not (Test-Path -LiteralPath $Root -PathType Container)) {
        throw "repository root not found: $Root"
    }
    $repoRoot = (Resolve-Path -LiteralPath $Root).Path

    $gitCmd = Get-Command git -ErrorAction SilentlyContinue
    if ($null -eq $gitCmd) {
        throw 'git not found on PATH'
    }

    $global:LASTEXITCODE = 0
    $shaOut = & $gitCmd.Source -C $repoRoot rev-parse --verify "$Ref^{commit}" 2>&1
    if ($LASTEXITCODE -ne 0 -or -not $shaOut) {
        throw "cannot resolve candidate commit '$Ref': $(($shaOut | Out-String).Trim())"
    }
    $commitSha = ([string](@($shaOut)[0])).Trim()
    $shortSha = if ($commitSha.Length -ge 8) { $commitSha.Substring(0, 8) } else { $commitSha }

    $wsParent = if ($WorkspaceRoot) { [IO.Path]::GetFullPath($WorkspaceRoot) } else { [IO.Path]::GetTempPath() }
    [void][IO.Directory]::CreateDirectory($wsParent)
    $stamp = [DateTime]::Now.ToString('yyyyMMdd-HHmmss')
    $workDir = Join-Path $wsParent ("streamsplayer-release-gate-$stamp-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
    $cloneDir = Join-Path $workDir 'clone'
    $publishDir = Join-Path $workDir 'publish'
    [void][IO.Directory]::CreateDirectory($workDir)

    $timingPath = if ($TimingHelperPath) { [IO.Path]::GetFullPath($TimingHelperPath) } else { Join-Path $repoRoot 'scripts/ReleaseTiming.ps1' }
    $timingCommand = Resolve-TimingRecorder -HelperPath $timingPath

    # --- Step 0: clean clone + maintainer-local staging ---
    $cloneStart = [DateTime]::UtcNow
    Write-Host "==> Creating clean clone at commit $shortSha" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    $cloneOut = & $gitCmd.Source clone --no-hardlinks --quiet $repoRoot $cloneDir 2>&1
    if ($LASTEXITCODE -ne 0) {
        Record-StepTiming -Step 'clone' -StartedUtc $cloneStart -FinishedUtc ([DateTime]::UtcNow) -Outcome 'COULD_NOT_VERIFY'
        throw "git clone failed (exit $LASTEXITCODE): $(($cloneOut | Out-String).Trim())"
    }
    $global:LASTEXITCODE = 0
    $checkoutOut = & $gitCmd.Source -C $cloneDir checkout --quiet --detach $commitSha 2>&1
    if ($LASTEXITCODE -ne 0) {
        Record-StepTiming -Step 'clone' -StartedUtc $cloneStart -FinishedUtc ([DateTime]::UtcNow) -Outcome 'COULD_NOT_VERIFY'
        throw "git checkout $commitSha failed (exit $LASTEXITCODE): $(($checkoutOut | Out-String).Trim())"
    }
    Copy-LocalOnlyInputs -SourceRoot $repoRoot -CloneRoot $cloneDir

    # Resolve and validate candidate version from clone's Directory.Build.props unless explicitly supplied.
    if (-not $Version) {
        $propsPath = Join-Path $cloneDir 'Directory.Build.props'
        if (-not (Test-Path -LiteralPath $propsPath -PathType Leaf)) {
            throw "Directory.Build.props not found in clone at $propsPath"
        }
        $propsXml = [xml](Get-Content -LiteralPath $propsPath -Raw)
        $Version = $propsXml.SelectSingleNode('/Project/PropertyGroup/Version')?.InnerText
        if (-not $Version) {
            throw 'Directory.Build.props has no <Version>.'
        }
    }
    $resolvedVersion = ConvertFrom-ReleaseTag -Tag "v$Version"
    Record-StepTiming -Step 'clone' -StartedUtc $cloneStart -FinishedUtc ([DateTime]::UtcNow) -Outcome 'PASS'

    $preVerdicts = Get-VerdictSnapshot -VerdictsDir (Join-Path $cloneDir 'release-verdicts')

    $pwsh = Get-FileDoProcessPath -ProcessId $PID
    if (-not $pwsh) { $pwsh = (Get-Process -Id $PID).Path }

    Push-Location $cloneDir
    try {
        # --- Step 1: single self-contained win-x64 Release publish ---
        [void][IO.Directory]::CreateDirectory($publishDir)
        $publishStart = [DateTime]::UtcNow
        Write-Host "==> Publishing self-contained win-x64 Release build once for $resolvedVersion" -ForegroundColor Cyan
        $publishExit = 0
        if ($PublishScriptPath) {
            $resolvedPublish = [IO.Path]::GetFullPath($PublishScriptPath)
            if (-not (Test-Path -LiteralPath $resolvedPublish -PathType Leaf)) {
                throw "publish override script not found: $resolvedPublish"
            }
            $global:LASTEXITCODE = 0
            & $pwsh -NoProfile -File $resolvedPublish `
                -ProjectPath (Join-Path $cloneDir 'src/StreamsPlayer.App/StreamsPlayer.App.csproj') `
                -OutputDirectory $publishDir `
                -Configuration Release `
                -Runtime win-x64 `
                -Version $resolvedVersion
            $publishExit = $LASTEXITCODE
        }
        else {
            $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
            if ($null -eq $dotnetCmd) {
                Record-StepTiming -Step 'publish' -StartedUtc $publishStart -FinishedUtc ([DateTime]::UtcNow) -Outcome 'COULD_NOT_VERIFY'
                Write-Output "release-gate: COULD NOT VERIFY ($resolvedVersion, commit $shortSha, stopped at publish, dotnet not found on PATH)"
                exit 2
            }
            $global:LASTEXITCODE = 0
            & $dotnetCmd.Source publish (Join-Path $cloneDir 'src/StreamsPlayer.App/StreamsPlayer.App.csproj') `
                -c Release -r win-x64 --self-contained true -o $publishDir --nologo
            $publishExit = $LASTEXITCODE
        }

        if ($publishExit -ne 0) {
            $outcome = if ($publishExit -in 2, 4) { 'COULD_NOT_VERIFY' } else { 'FAIL' }
            Record-StepTiming -Step 'publish' -StartedUtc $publishStart -FinishedUtc ([DateTime]::UtcNow) -Outcome $outcome
            if ($publishExit -in 2, 4) {
                Write-Output "release-gate: COULD NOT VERIFY ($resolvedVersion, commit $shortSha, stopped at publish, exit $publishExit)"
                exit 2
            }
            Write-Output "release-gate: FAIL ($resolvedVersion, commit $shortSha, stopped at publish, exit $publishExit)"
            exit 1
        }

        $publishedExe = Join-Path $publishDir 'StreamsPlayer.exe'
        if (-not (Test-Path -LiteralPath $publishedExe -PathType Leaf)) {
            Record-StepTiming -Step 'publish' -StartedUtc $publishStart -FinishedUtc ([DateTime]::UtcNow) -Outcome 'FAIL'
            Write-Output "release-gate: FAIL ($resolvedVersion, commit $shortSha, stopped at publish, StreamsPlayer.exe missing from publish output)"
            exit 1
        }
        Record-StepTiming -Step 'publish' -StartedUtc $publishStart -FinishedUtc ([DateTime]::UtcNow) -Outcome 'PASS'

        # --- Step 2: run every local release gate in order, stopping on first red ---
        $smokeArgs = [System.Collections.Generic.List[object]]::new()
        $smokeArgs.Add('-AppPath'); $smokeArgs.Add($publishedExe)
        if ($PSBoundParameters.ContainsKey('AudioUrl') -and $AudioUrl) {
            $smokeArgs.Add('-AudioUrl'); $smokeArgs.Add($AudioUrl)
        }
        if ($PSBoundParameters.ContainsKey('VideoUrl') -and $VideoUrl) {
            $smokeArgs.Add('-VideoUrl'); $smokeArgs.Add($VideoUrl)
        }
        if ($PSBoundParameters.ContainsKey('TimeoutSeconds')) {
            $smokeArgs.Add('-TimeoutSeconds'); $smokeArgs.Add($TimeoutSeconds)
        }

        $preflightArgs = [System.Collections.Generic.List[object]]::new()
        $preflightArgs.Add('-Root'); $preflightArgs.Add($cloneDir)
        $preflightArgs.Add('-Version'); $preflightArgs.Add($resolvedVersion)
        if ($PSBoundParameters.ContainsKey('CredentialExpiry') -and $CredentialExpiry) {
            $preflightArgs.Add('-CredentialExpiry'); $preflightArgs.Add($CredentialExpiry)
        }
        if ($PSBoundParameters.ContainsKey('PreflightPath') -and $PreflightPath) {
            $preflightArgs.Add('-PreflightPath'); $preflightArgs.Add($PreflightPath)
        }

        $gates = @(
            [pscustomobject]@{
                Name      = 'check'
                Script    = Resolve-GateScript -ExplicitPath $CheckScriptPath -CloneRoot $cloneDir -RelativePath 'scripts/check.ps1' -StepName 'check'
                Arguments = @('-Configuration', 'Release')
            }
            [pscustomobject]@{
                Name      = 'help-capture'
                Script    = Resolve-GateScript -ExplicitPath $HelpCaptureScriptPath -CloneRoot $cloneDir -RelativePath 'tools/help/capture-help.ps1' -StepName 'help-capture'
                Arguments = @('-Exe', $publishedExe, '-Check')
            }
            [pscustomobject]@{
                Name      = 'smoke-playback'
                Script    = Resolve-GateScript -ExplicitPath $SmokeScriptPath -CloneRoot $cloneDir -RelativePath 'scripts/smoke-playback.ps1' -StepName 'smoke-playback'
                Arguments = $smokeArgs.ToArray()
            }
            [pscustomobject]@{
                Name      = 'audit-verdict'
                Script    = Resolve-GateScript -ExplicitPath $AuditVerdictScriptPath -CloneRoot $cloneDir -RelativePath 'scripts/Assert-AuditVerdict.ps1' -StepName 'audit-verdict'
                Arguments = @('-Version', $resolvedVersion, '-Root', $cloneDir)
            }
            [pscustomobject]@{
                Name      = 'store-preflight'
                Script    = Resolve-GateScript -ExplicitPath $StorePreflightScriptPath -CloneRoot $cloneDir -RelativePath 'scripts/Invoke-StorePreflight.ps1' -StepName 'store-preflight'
                Arguments = $preflightArgs.ToArray()
            }
        )

        foreach ($gate in $gates) {
            $gateStart = [DateTime]::UtcNow
            Write-Host "==> Gate: $($gate.Name)" -ForegroundColor Cyan
            $global:LASTEXITCODE = 0
            & $pwsh -NoProfile -File $gate.Script @($gate.Arguments)
            $gateExit = $LASTEXITCODE
            $gateEnd = [DateTime]::UtcNow

            if ($gateExit -ne 0) {
                $outcome = if ($gateExit -in 2, 4) { 'COULD_NOT_VERIFY' } else { 'FAIL' }
                Record-StepTiming -Step $gate.Name -StartedUtc $gateStart -FinishedUtc $gateEnd -Outcome $outcome
                if ($gateExit -in 2, 4) {
                    Write-Output "release-gate: COULD NOT VERIFY ($resolvedVersion, commit $shortSha, stopped at $($gate.Name), exit $gateExit)"
                    exit 2
                }
                Write-Output "release-gate: FAIL ($resolvedVersion, commit $shortSha, stopped at $($gate.Name), exit $gateExit)"
                exit 1
            }
            Record-StepTiming -Step $gate.Name -StartedUtc $gateStart -FinishedUtc $gateEnd -Outcome 'PASS'
        }
    }
    finally {
        Pop-Location
    }

    # --- Step 3: copy resulting release-verdicts/* back only when every gate passed ---
    $copiedVerdicts = [System.Collections.Generic.List[string]]::new()
    $cloneVerdictsDir = Join-Path $cloneDir 'release-verdicts'
    if (Test-Path -LiteralPath $cloneVerdictsDir -PathType Container) {
        $targetVerdictsDir = Join-Path $repoRoot 'release-verdicts'
        foreach ($file in @(Get-ChildItem -LiteralPath $cloneVerdictsDir -File)) {
            $currentHash = Get-FileDoSha256 -Path $file.FullName
            $wasPresent = $preVerdicts.ContainsKey($file.Name)
            $changed = (-not $wasPresent) -or ($preVerdicts[$file.Name] -cne $currentHash)
            $missingCurrentVersionFile = $file.Name.StartsWith("$resolvedVersion.", [StringComparison]::OrdinalIgnoreCase) -and
                (-not (Test-Path -LiteralPath (Join-Path $targetVerdictsDir $file.Name) -PathType Leaf))
            if ($changed -or $missingCurrentVersionFile) {
                if (-not [IO.Directory]::Exists($targetVerdictsDir)) {
                    [void][IO.Directory]::CreateDirectory($targetVerdictsDir)
                }
                Copy-FileDoItem -Source $file.FullName -Destination (Join-Path $targetVerdictsDir $file.Name) -Replace -Permanent
                $copiedVerdicts.Add($file.Name)
            }
        }
    }

    $clock.Stop()
    $seconds = '{0:N1}' -f $clock.Elapsed.TotalSeconds
    if ($copiedVerdicts.Count -gt 0) {
        Write-Host ("Copied release verdicts back: {0}" -f ($copiedVerdicts -join ', ')) -ForegroundColor Green
    }
    Write-Output "release-gate: PASS ($resolvedVersion, commit $shortSha, $($gates.Count) gates, $($copiedVerdicts.Count) verdict file(s) copied, $seconds s)"
    exit 0
}
catch {
    $reason = ($_.Exception.Message -replace '\s+', ' ').Trim()
    Write-Output "release-gate: COULD NOT VERIFY ($resolvedVersion, commit $shortSha, $reason)"
    exit 2
}
finally {
    if ($workDir -and -not $KeepWorkspace -and (Test-Path -LiteralPath $workDir)) {
        if ($fileDoLoaded) {
            Remove-FileDoItem -Path $workDir -Permanent -IgnoreErrors
        }
        else {
            Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}
