#requires -Version 7.0
<#
.SYNOPSIS
    STRWIN-0424: fast offline fixture tests for tools/stage-walk/.

.DESCRIPTION
    Fast, local, and isolated (<= 5 s): no dotnet build, no WPF window launch, no external network.
    Verifies:
      - AST syntax parse of every PowerShell script under tools/stage-walk/ (including scenarios);
      - scenarios.json manifest schema, unique IDs, existing script paths, and coverage of all
        required user-visible feature areas;
      - StageWalkMedia.ps1 deterministic byte-identical XMLTV, M3U8, MP3, and MPEG-TS generation
        (both compressed seed decompression and pure-PS fallback);
      - StandInServer.ps1 live loopback HTTP /guarded/ User-Agent + Referer enforcement, 403/404
        and path-traversal rejection, and structured JSONL request logging;
      - StageWalkReport.ps1 JSON + Markdown generation for PASS, FAIL, and COULD NOT VERIFY;
      - Invoke-StageWalk.ps1 unattended -DryRun end-to-end execution and CHECK-VERDICT exit 2
        handling on missing binary or unknown scenario filter.

    Exit codes (CHECK-VERDICT): 0 PASS, 1 FAIL, 2 COULD NOT VERIFY.
    Last stdout line: stage-walk-test: PASS|FAIL|COULD NOT VERIFY (..)
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$walkRoot = $PSScriptRoot
$failures = [System.Collections.Generic.List[string]]::new()
$passed = 0

function Check([bool] $Condition, [string] $Label) {
    if ($Condition) { $script:passed++ }
    else { $script:failures.Add($Label); Write-Output "FAIL: $Label" }
}

function Get-LastLine([string] $Text) {
    $lines = @($Text -split '\r?\n' | ForEach-Object { $_ -replace "`e\[[0-9;]*[A-Za-z]", '' } | Where-Object { $_.Trim() })
    if ($lines.Count -eq 0) { return '' }
    return $lines[-1].Trim()
}

function Get-FileSha256([string] $Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $fs = [System.IO.File]::OpenRead($Path)
        try { return [BitConverter]::ToString($sha.ComputeHash($fs)).Replace('-', '') }
        finally { $fs.Dispose() }
    }
    finally { $sha.Dispose() }
}

$work = Join-Path ([System.IO.Path]::GetTempPath()) ('stage-walk-test-' + [guid]::NewGuid().ToString('N'))

try {
    New-Item -ItemType Directory -Path $work -Force | Out-Null

    # Launch subprocess checks in parallel right away so fast-tier wall time stays well under 5 s.
    $serverScript = Join-Path $walkRoot 'StandInServer.ps1'
    $runnerScript = Join-Path $walkRoot 'Invoke-StageWalk.ps1'
    $dryDir = Join-Path $work 'dry-run-out'

    $jSelf = Start-ThreadJob -ThrottleLimit 6 -ScriptBlock {
        param($Script)
        $out = (& pwsh -NoProfile -File $Script -SelfCheck 2>&1) -join "`n"
        return @{ exit = $LASTEXITCODE; out = $out }
    } -ArgumentList $serverScript

    $jDry = Start-ThreadJob -ThrottleLimit 6 -ScriptBlock {
        param($Script, $OutDir)
        $out = (& pwsh -NoProfile -File $Script -DryRun -OutputDirectory $OutDir -MediaMode PureSynthetic 2>&1) -join "`n"
        return @{ exit = $LASTEXITCODE; out = $out }
    } -ArgumentList $runnerScript, $dryDir

    $jMissingApp = Start-ThreadJob -ThrottleLimit 6 -ScriptBlock {
        param($Script, $MissingExe)
        $out = (& pwsh -NoProfile -File $Script -AppPath $MissingExe 2>&1) -join "`n"
        return @{ exit = $LASTEXITCODE; out = $out }
    } -ArgumentList $runnerScript, (Join-Path $work 'no-such-dir\StreamsPlayer.exe')

    $jBadFilter = Start-ThreadJob -ThrottleLimit 6 -ScriptBlock {
        param($Script, $OutDir)
        $out = (& pwsh -NoProfile -File $Script -DryRun -OutputDirectory $OutDir -Scenario 'nonexistent-scenario' 2>&1) -join "`n"
        return @{ exit = $LASTEXITCODE; out = $out }
    } -ArgumentList $runnerScript, (Join-Path $work 'bad-filter-out')

    # --- 1. AST parse of every .ps1 under tools/stage-walk/ ---
    $psFiles = @(Get-ChildItem -LiteralPath $walkRoot -Recurse -Filter '*.ps1' -File)
    Check ($psFiles.Count -ge 14) "tools/stage-walk contains expected scripts ($($psFiles.Count) found)"
    $parseErrors = [System.Collections.Generic.List[string]]::new()
    foreach ($f in $psFiles) {
        $e = $null
        [void][System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$null, [ref]$e)
        if ($e.Count -gt 0) { $parseErrors.Add("$($f.Name): $($e[0].Message)") }
    }
    Check ($parseErrors.Count -eq 0) "all stage-walk .ps1 files parse cleanly ($($parseErrors -join '; '))"

    # --- 2. Manifest schema and required feature coverage ---
    $manifestPath = Join-Path $walkRoot 'scenarios.json'
    Check (Test-Path -LiteralPath $manifestPath -PathType Leaf) 'scenarios.json exists'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    Check ($manifest.schemaVersion -eq 1) 'scenarios.json schemaVersion is 1'
    $scenarios = @($manifest.scenarios)
    Check ($scenarios.Count -ge 9) "scenarios.json declares at least 9 scenarios ($($scenarios.Count))"

    $ids = @($scenarios | ForEach-Object { $_.id })
    Check ((@($ids | Select-Object -Unique).Count) -eq $ids.Count) 'scenario IDs are unique'

    $allScriptsExist = $true
    foreach ($sc in $scenarios) {
        $sp = Join-Path $walkRoot $sc.script
        if (-not (Test-Path -LiteralPath $sp -PathType Leaf)) { $allScriptsExist = $false }
        if ([string]::IsNullOrWhiteSpace($sc.title) -or [string]::IsNullOrWhiteSpace($sc.feature)) { $allScriptsExist = $false }
    }
    Check $allScriptsExist 'every manifest scenario has a non-empty title, feature, and existing script'

    $features = @($scenarios | ForEach-Object { $_.feature } | Select-Object -Unique)
    foreach ($reqFeature in 'onboarding', 'tv-guide', 'playlist-import', 'video-player', 'tray', 'library-backup', 'external-control', 'stability') {
        Check ($features -contains $reqFeature) "manifest covers required feature area: $reqFeature"
    }

    # --- 3. Deterministic synthetic media/XMLTV/M3U8 generation ---
    . (Join-Path $walkRoot 'StageWalkMedia.ps1')
    $refTime = [datetime]::new(2026, 12, 16, 12, 0, 0, [DateTimeKind]::Local)
    $genA = Join-Path $work 'gen-a'
    $genB = Join-Path $work 'gen-b'
    $fixA = New-StageWalkFixtures -OutputDirectory $genA -BaseUrl 'http://127.0.0.1:18765' -ReferenceTime $refTime -MediaMode PureSynthetic -AudioFrames 16
    $fixB = New-StageWalkFixtures -OutputDirectory $genB -BaseUrl 'http://127.0.0.1:18765' -ReferenceTime $refTime -MediaMode PureSynthetic -AudioFrames 16

    Check ((Get-FileSha256 $fixA.guidePath) -eq (Get-FileSha256 $fixB.guidePath)) 'guide.xml generation is byte-deterministic'
    Check ((Get-FileSha256 $fixA.playlistPath) -eq (Get-FileSha256 $fixB.playlistPath)) 'stand.m3u8 generation is byte-deterministic'
    Check ((Get-FileSha256 $fixA.radioPath) -eq (Get-FileSha256 $fixB.radioPath)) 'radio.mp3 generation is byte-deterministic'
    Check ((Get-FileSha256 $fixA.videoPath) -eq (Get-FileSha256 $fixB.videoPath)) 'video.ts generation is byte-deterministic'

    [xml]$xmlDoc = Get-Content -LiteralPath $fixA.guidePath -Raw
    Check ($xmlDoc.tv.channel.id -eq 'stand.tv') 'guide.xml defines stand.tv channel'
    Check ($xmlDoc.tv.programme.Count -eq 40) "guide.xml contains 40 programmes ($($xmlDoc.tv.programme.Count))"

    $m3uText = Get-Content -LiteralPath $fixA.playlistPath -Raw
    Check ($m3uText -match 'x-tvg-url="http://127\.0\.0\.1:18765/guide\.xml"') 'stand.m3u8 links local XMLTV guide'
    Check ($m3uText -match '#EXTVLCOPT:http-user-agent=SpStand/1\.0') 'stand.m3u8 carries custom User-Agent header'
    Check ($m3uText -match '#EXTVLCOPT:http-referrer=http://127\.0\.0\.1:18765/portal') 'stand.m3u8 carries custom Referer header'
    Check ($m3uText -match 'http://127\.0\.0\.1:18765/guarded/video\.ts') 'stand.m3u8 references /guarded/video.ts'
    Check ($m3uText -match 'http://127\.0\.0\.1:18765/radio\.mp3') 'stand.m3u8 references /radio.mp3'

    $mp3Bytes = [System.IO.File]::ReadAllBytes($fixA.radioPath)
    Check ($mp3Bytes.Length -eq (417 * 16) -and $mp3Bytes[0] -eq 0xFF -and $mp3Bytes[1] -eq 0xFB) 'radio.mp3 has valid MPEG-1 Layer III frame sync'

    $tsBytes = [System.IO.File]::ReadAllBytes($fixA.videoPath)
    Check ($tsBytes.Length -ge (188 * 100) -and $tsBytes[0] -eq 0x47 -and ($tsBytes.Length % 188) -eq 0) 'video.ts decompresses real aligned 188-byte MPEG-TS seed'

    $stubPath = Join-Path $work 'stub-only.ts'
    [void](New-StageWalkSyntheticVideoTs -OutputPath $stubPath -MediaMode PureSynthetic -StubPacketsOnly)
    $stubBytes = [System.IO.File]::ReadAllBytes($stubPath)
    Check ($stubBytes.Length -eq (188 * 64) -and $stubBytes[0] -eq 0x47) 'video.ts pure-PS stub fallback produces aligned 188-byte MPEG-TS packets'

    # --- 4. Stand-in server loopback /guarded/ enforcement & logging ---
    $rSelf = Receive-Job -Job $jSelf -Wait -AutoRemoveJob
    $selfVerdict = Get-LastLine $rSelf.out
    Check ($rSelf.exit -eq 0 -and $selfVerdict -match '^stage-walk-server: PASS \(9/9 probes') "StandInServer -SelfCheck passes all 9 probes (exit=$($rSelf.exit), verdict=$selfVerdict)"

    # --- 5. Report builder (PASS, FAIL, COULD NOT VERIFY) ---
    . (Join-Path $walkRoot 'StageWalkReport.ps1')
    $repPassDir = Join-Path $work 'report-pass'
    $passRes = New-StageWalkReport -RunMetadata @{ mode = 'live'; host = 'STAGING'; screen = '1920x1080'; durationSec = 42.5 } -ScenarioResults @(
        @{ id = '01-a'; title = 'Alpha'; feature = 'onboarding'; status = 'PASS'; durationSec = 5.1; details = 'ok'; checks = @('c1'); screenshots = @(@{ file = '01.png' }); error = '' }
        @{ id = '02-b'; title = 'Beta'; feature = 'tray'; status = 'PASS'; durationSec = 4.2; details = 'ok'; checks = @('c2'); screenshots = @(@{ file = '02.png' }); error = '' }
    ) -OutputDirectory $repPassDir
    Check ($passRes.verdict -eq 'PASS') 'report builder returns PASS when all scenarios pass'
    $parsedPass = Get-Content -LiteralPath $passRes.jsonPath -Raw | ConvertFrom-Json
    Check ($parsedPass.schemaVersion -eq 1 -and $parsedPass.summary.passed -eq 2 -and $parsedPass.summary.failed -eq 0 -and $parsedPass.summary.screenshots -eq 2) 'report.json records accurate PASS summary and screenshot count'
    $mdPass = Get-Content -LiteralPath $passRes.mdPath -Raw
    Check ($mdPass -match '\*\*Verdict:\*\* PASS' -and $mdPass -match '\| 01-a \| onboarding \| PASS \|') 'report.md renders PASS verdict and scenario table'

    $repFailDir = Join-Path $work 'report-fail'
    $failRes = New-StageWalkReport -RunMetadata @{ mode = 'live'; host = 'STAGING'; screen = '1920x1080'; durationSec = 10.0 } -ScenarioResults @(
        @{ id = '01-a'; title = 'Alpha'; feature = 'onboarding'; status = 'PASS'; durationSec = 5.0; details = 'ok'; checks = @(); screenshots = @(); error = '' }
        @{ id = '02-b'; title = 'Beta'; feature = 'tray'; status = 'FAIL'; durationSec = 5.0; details = 'boom'; checks = @('tray missing'); screenshots = @(); error = 'icon not found' }
    ) -OutputDirectory $repFailDir
    Check ($failRes.verdict -eq 'FAIL') 'report builder returns FAIL when any scenario fails'
    $mdFail = Get-Content -LiteralPath $failRes.mdPath -Raw
    Check ($mdFail -match '## Failures' -and $mdFail -match 'icon not found') 'report.md includes Failures section with error details'

    $repEmptyDir = Join-Path $work 'report-empty'
    $emptyRes = New-StageWalkReport -RunMetadata @{ mode = 'dry-run' } -ScenarioResults @() -OutputDirectory $repEmptyDir
    Check ($emptyRes.verdict -eq 'COULD NOT VERIFY') 'report builder returns COULD NOT VERIFY for empty scenario list'

    # --- 6. Invoke-StageWalk.ps1 unattended -DryRun + exit 2 edge cases ---
    $rDry = Receive-Job -Job $jDry -Wait -AutoRemoveJob
    $rMissing = Receive-Job -Job $jMissingApp -Wait -AutoRemoveJob
    $rBadFilter = Receive-Job -Job $jBadFilter -Wait -AutoRemoveJob

    $dryVerdict = Get-LastLine $rDry.out
    Check ($rDry.exit -eq 0 -and $dryVerdict -match '^stage-walk: PASS \(9/9 scenarios') "Invoke-StageWalk -DryRun exits 0 with PASS verdict (exit=$($rDry.exit), line=$dryVerdict)"
    Check ((Test-Path -LiteralPath (Join-Path $dryDir 'report.json') -PathType Leaf) -and (Test-Path -LiteralPath (Join-Path $dryDir 'report.md') -PathType Leaf)) 'Invoke-StageWalk -DryRun writes report.json and report.md'
    if (Test-Path -LiteralPath (Join-Path $dryDir 'report.json') -PathType Leaf) {
        $dryJson = Get-Content -LiteralPath (Join-Path $dryDir 'report.json') -Raw | ConvertFrom-Json
        Check ($dryJson.verdict -eq 'PASS' -and $dryJson.summary.passed -eq 9 -and $dryJson.mode -eq 'dry-run') 'dry-run report.json records PASS across all 9 scenarios'
    }
    if (Test-Path -LiteralPath (Join-Path $dryDir 'server-requests.jsonl') -PathType Leaf) {
        $logText = Get-Content -LiteralPath (Join-Path $dryDir 'server-requests.jsonl') -Raw
        Check (($logText -match '"path":"/guide\.xml"') -and ($logText -match '"status":403') -and ($logText -match '"status":200')) 'dry-run preflight exercised /guide.xml 200 and /guarded/video.ts 403+200'
    }
    else {
        Check $false 'dry-run wrote server-requests.jsonl'
    }

    $missVerdict = Get-LastLine $rMissing.out
    Check ($rMissing.exit -eq 2 -and $missVerdict -match '^stage-walk: COULD NOT VERIFY ') "missing -AppPath exits 2 COULD NOT VERIFY (exit=$($rMissing.exit), line=$missVerdict)"

    $badVerdict = Get-LastLine $rBadFilter.out
    Check ($rBadFilter.exit -eq 2 -and $badVerdict -match '^stage-walk: COULD NOT VERIFY ') "unmatched -Scenario filter exits 2 COULD NOT VERIFY (exit=$($rBadFilter.exit), line=$badVerdict)"

    if ($failures.Count -gt 0) {
        Write-Output "stage-walk-test: FAIL ($($failures.Count) failed, $passed passed)"
        exit 1
    }
    Write-Output "stage-walk-test: PASS (run=$passed skipped=0)"
    exit 0
}
catch {
    Write-Output "stage-walk-test: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
    exit 2
}
finally {
    if (Test-Path -LiteralPath $work) {
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}
