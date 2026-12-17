#requires -Version 7.0
<#
.SYNOPSIS
    Unattended stage walk runner exercising StreamsPlayer user-visible features via UI Automation.

.DESCRIPTION
    Generates deterministic synthetic media/XMLTV/M3U8 fixtures, starts the local loopback HTTP
    stand-in server (including /guarded/ User-Agent + Referer enforcement), runs the ordered
    scenarios declared in tools/stage-walk/scenarios.json against isolated STREAMSPLAYER_DATA_DIRECTORY
    profiles, captures screenshots, and writes structured report.json + report.md.

    Designed to run on STAGING via windows-stage.ps1 (never on the owner's desktop for live UI).
    Pass -DryRun for fast offline validation (fixtures + loopback server preflight + report output,
    without launching the WPF application).

    Exit codes (CHECK-VERDICT): 0 PASS, 1 FAIL, 2 COULD NOT VERIFY.
    Last stdout line: stage-walk: PASS|FAIL|COULD NOT VERIFY (..)
#>
[CmdletBinding()]
param(
    [string] $AppPath = '',
    [string] $OutputDirectory = '',
    [string[]] $Scenario = @(),
    [int] $Port = 0,
    [ValidateSet('Auto', 'PureSynthetic', 'Ffmpeg')]
    [string] $MediaMode = 'Auto',
    [switch] $DryRun,
    [switch] $KeepProfiles
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$walkRoot = $PSScriptRoot
$repoRoot = Split-Path (Split-Path $walkRoot -Parent) -Parent

. (Join-Path $walkRoot 'StageWalkMedia.ps1')
. (Join-Path $walkRoot 'StageWalkReport.ps1')
if (-not $DryRun) {
    . (Join-Path $walkRoot 'StageWalkUi.ps1')
    Initialize-StageWalkUiRuntime
}

function Resolve-StageAppExecutable {
    param([string] $InputPath)

    if (-not [string]::IsNullOrWhiteSpace($InputPath)) {
        $resolved = if ([System.IO.Path]::IsPathRooted($InputPath)) { $InputPath } else { Join-Path (Get-Location).Path $InputPath }
        if (Test-Path -LiteralPath $resolved -PathType Container) {
            $resolved = Join-Path $resolved 'StreamsPlayer.exe'
        }
        if (Test-Path -LiteralPath $resolved -PathType Leaf) {
            return [System.IO.Path]::GetFullPath($resolved)
        }
        return ''
    }

    $candidates = @(
        (Join-Path $repoRoot 'src\StreamsPlayer.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\StreamsPlayer.exe'),
        (Join-Path $repoRoot 'dist\local\win-x64\StreamsPlayer.exe'),
        (Join-Path (Get-Location).Path 'StreamsPlayer.exe')
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c -PathType Leaf) {
            return [System.IO.Path]::GetFullPath($c)
        }
    }
    return ''
}

function Invoke-StandInPreflight {
    param(
        [Parameter(Mandatory)] [string] $BaseUrl,
        [Parameter(Mandatory)] [string] $UserAgent,
        [Parameter(Mandatory)] [string] $RefererUrl
    )

    $http = [System.Net.Http.HttpClient]::new()
    $http.Timeout = [TimeSpan]::FromSeconds(5)
    try {
        $rGuide = $http.GetAsync("$BaseUrl/guide.xml").GetAwaiter().GetResult()
        if ([int]$rGuide.StatusCode -ne 200) { throw "Preflight /guide.xml returned $([int]$rGuide.StatusCode)" }

        $reqDenied = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Head, "$BaseUrl/guarded/video.ts")
        $rDenied = $http.SendAsync($reqDenied).GetAwaiter().GetResult()
        if ([int]$rDenied.StatusCode -ne 403) { throw "Preflight /guarded/video.ts without headers returned $([int]$rDenied.StatusCode), expected 403" }

        $reqAllowed = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Head, "$BaseUrl/guarded/video.ts")
        [void]$reqAllowed.Headers.TryAddWithoutValidation('User-Agent', $UserAgent)
        [void]$reqAllowed.Headers.TryAddWithoutValidation('Referer', $RefererUrl)
        $rAllowed = $http.SendAsync($reqAllowed).GetAwaiter().GetResult()
        if ([int]$rAllowed.StatusCode -ne 200) { throw "Preflight /guarded/video.ts with headers returned $([int]$rAllowed.StatusCode), expected 200" }
    }
    finally {
        $http.Dispose()
    }
}

$swTotal = [System.Diagnostics.Stopwatch]::StartNew()
$runStart = Get-Date
$serverProc = $null
$stopFile = ''

try {
    $manifestPath = Join-Path $walkRoot 'scenarios.json'
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        Write-Host "stage-walk: COULD NOT VERIFY (missing manifest: $manifestPath)"
        exit 2
    }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $allScenarios = @($manifest.scenarios)
    if ($allScenarios.Count -eq 0) {
        Write-Host 'stage-walk: COULD NOT VERIFY (scenarios.json declares zero scenarios)'
        exit 2
    }

    # @() around the whole if: a bare if-expression unrolls a 0/1-item array and loses .Count under StrictMode.
    # A filter token matches the full id, the feature, or the numeric id prefix (06 -> 06-tray-..).
    $selectedScenarios = @(if ($Scenario.Count -gt 0) {
        $tokens = @($Scenario | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
        $allScenarios | Where-Object {
            $s = $_
            @($tokens | Where-Object { ($_ -eq $s.id) -or ($_ -eq $s.feature) -or ($s.id -like "$_-*") }).Count -gt 0
        }
    }
    else {
        $allScenarios
    })
    if ($selectedScenarios.Count -eq 0) {
        Write-Host "stage-walk: COULD NOT VERIFY (no scenarios matched filter: $($Scenario -join ', '))"
        exit 2
    }

    $appExe = ''
    $appVersion = ''
    if (-not $DryRun) {
        $appExe = Resolve-StageAppExecutable -InputPath $AppPath
        if (-not $appExe) {
            Write-Host 'stage-walk: COULD NOT VERIFY (StreamsPlayer.exe not found; pass -AppPath <exe-or-dir>)'
            exit 2
        }
        try {
            $vi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($appExe)
            $appVersion = if ($vi.ProductVersion) { ($vi.ProductVersion -split '\+')[0] } else { $vi.FileVersion }
        }
        catch { }
    }

    if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
        $stamp = $runStart.ToString('yyyyMMdd-HHmmss')
        $OutputDirectory = Join-Path $repoRoot "temp\stage-walk\run-$stamp"
    }
    elseif (-not [System.IO.Path]::IsPathRooted($OutputDirectory)) {
        $OutputDirectory = Join-Path (Get-Location).Path $OutputDirectory
    }

    $mediaDir = Join-Path $OutputDirectory 'media'
    $shotsDir = Join-Path $OutputDirectory 'shots'
    $profilesDir = Join-Path $OutputDirectory 'profiles'
    $serverLogPath = Join-Path $OutputDirectory 'server-requests.jsonl'
    $readyFile = Join-Path $OutputDirectory 'server-ready.json'
    $stopFile = Join-Path $OutputDirectory 'server-stop.flag'

    New-Item -ItemType Directory -Path $OutputDirectory, $mediaDir, $shotsDir, $profilesDir -Force | Out-Null
    foreach ($f in $readyFile, $stopFile) {
        if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue }
    }

    # Start loopback stand-in server in a child process so streaming never blocks the runner.
    $serverScript = Join-Path $walkRoot 'StandInServer.ps1'
    $serverArgs = @(
        '-NoProfile', '-File', $serverScript,
        '-Serve',
        '-Port', [string]$Port,
        '-MediaDirectory', $mediaDir,
        '-LogPath', $serverLogPath,
        '-MediaMode', $MediaMode,
        '-ReadyFile', $readyFile,
        '-StopFile', $stopFile,
        '-DurationSeconds', '900'
    )
    $serverProc = Start-Process -FilePath pwsh -ArgumentList $serverArgs -WindowStyle Hidden -PassThru

    $readyDeadline = (Get-Date).AddSeconds(15)
    while (-not (Test-Path -LiteralPath $readyFile -PathType Leaf)) {
        if ($serverProc.HasExited) {
            throw "StandInServer exited prematurely with code $($serverProc.ExitCode)."
        }
        if ((Get-Date) -ge $readyDeadline) {
            throw 'Timed out waiting for StandInServer ready file.'
        }
        Start-Sleep -Milliseconds 100
    }
    $serverInfo = Get-Content -LiteralPath $readyFile -Raw | ConvertFrom-Json
    $baseUrl = [string]$serverInfo.baseUrl
    $refererUrl = [string]$serverInfo.refererUrl

    # Re-generate playlist with the exact bound port and fresh fixtures (StandInServer already wrote them,
    # but explicitly ensure playlist & fixtures match this run's audio frame size for dry-run speed).
    if ($DryRun) {
        [void](New-StageWalkFixtures -OutputDirectory $mediaDir -BaseUrl $baseUrl -MediaMode $MediaMode -AudioFrames 16 -UserAgent 'SpStand/1.0' -RefererPath '/portal')
    }

    Invoke-StandInPreflight -BaseUrl $baseUrl -UserAgent 'SpStand/1.0' -RefererUrl $refererUrl

    $screenText = 'dry-run'
    if (-not $DryRun) {
        try {
            $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
            $screenText = "$($b.Width)x$($b.Height)"
        }
        catch { $screenText = 'unknown' }
    }

    $context = [ordered]@{
        walkRoot       = $walkRoot
        appExe         = $appExe
        appVersion     = $appVersion
        baseUrl        = $baseUrl
        refererUrl     = $refererUrl
        userAgent      = 'SpStand/1.0'
        outputDir      = $OutputDirectory
        mediaDir       = $mediaDir
        playlistPath   = (Join-Path $mediaDir 'stand.m3u8')
        guideUrl       = "$baseUrl/guide.xml"
        shotsDir       = $shotsDir
        profilesDir    = $profilesDir
        serverLogPath  = $serverLogPath
        backupFilePath = (Join-Path $OutputDirectory 'backup.sza-library.json')
        runStartTime   = $runStart
    }

    $results = [System.Collections.Generic.List[object]]::new()

    if ($DryRun) {
        foreach ($sc in $selectedScenarios) {
            $scriptPath = Join-Path $walkRoot $sc.script
            $exists = Test-Path -LiteralPath $scriptPath -PathType Leaf
            $results.Add([ordered]@{
                id          = [string]$sc.id
                title       = [string]$sc.title
                feature     = [string]$sc.feature
                status      = if ($exists) { 'PASS' } else { 'FAIL' }
                durationSec = 0.0
                details     = if ($exists) { 'dry-run: manifest entry and script verified; stand-in preflight OK' } else { "missing script: $($sc.script)" }
                checks      = @("script exists: $exists", "stand-in preflight: OK ($baseUrl)")
                screenshots = @()
                error       = if ($exists) { '' } else { "missing scenario script: $scriptPath" }
            })
        }
    }
    else {
        Stop-StageApp
        foreach ($sc in $selectedScenarios) {
            $scriptPath = Join-Path $walkRoot $sc.script
            $scWatch = [System.Diagnostics.Stopwatch]::StartNew()
            Write-Host ("stage-walk: running {0} ({1})..." -f $sc.id, $sc.title)
            try {
                if (-not (Test-Path -LiteralPath $scriptPath -PathType Leaf)) {
                    throw "Scenario script not found: $scriptPath"
                }
                $rawResult = & $scriptPath -Context $context
                $scWatch.Stop()
                $resHash = if ($rawResult -is [System.Collections.IDictionary]) { $rawResult } else { @{ status = 'PASS'; details = [string]$rawResult } }
                $status = if ($resHash.Contains('status')) { [string]$resHash['status'] } else { 'PASS' }
                $details = if ($resHash.Contains('details')) { [string]$resHash['details'] } else { '' }
                $checks = @()
                if ($resHash.Contains('checks') -and $null -ne $resHash['checks']) { $checks = @($resHash['checks']) }
                $shots = @()
                if ($resHash.Contains('shots') -and $null -ne $resHash['shots']) { $shots = @($resHash['shots']) }
                $errMsg = if ($resHash.Contains('error')) { [string]$resHash['error'] } else { '' }

                $results.Add([ordered]@{
                    id          = [string]$sc.id
                    title       = [string]$sc.title
                    feature     = [string]$sc.feature
                    status      = $status
                    durationSec = [Math]::Round($scWatch.Elapsed.TotalSeconds, 2)
                    details     = $details
                    checks      = [object[]]$checks
                    screenshots = [object[]]$shots
                    error       = $errMsg
                })
                Write-Host ("stage-walk: {0} -> {1} ({2} s) {3}" -f $sc.id, $status, [Math]::Round($scWatch.Elapsed.TotalSeconds, 2), $details)
            }
            catch {
                $scWatch.Stop()
                $errShot = $null
                try { $errShot = Save-StageScreenshot -ShotsDirectory $shotsDir -Name "$($sc.id)-failure" } catch { }
                $results.Add([ordered]@{
                    id          = [string]$sc.id
                    title       = [string]$sc.title
                    feature     = [string]$sc.feature
                    status      = 'FAIL'
                    durationSec = [Math]::Round($scWatch.Elapsed.TotalSeconds, 2)
                    details     = 'unhandled scenario exception'
                    checks      = @()
                    screenshots = if ($null -ne $errShot) { @($errShot) } else { @() }
                    error       = ($_.Exception.Message -replace '\s+', ' ')
                })
                Write-Host ("stage-walk: {0} -> FAIL ({1} s) {2}" -f $sc.id, [Math]::Round($scWatch.Elapsed.TotalSeconds, 2), $_.Exception.Message)
            }
        }
        Stop-StageApp
    }

    $swTotal.Stop()
    $totalSec = [Math]::Round($swTotal.Elapsed.TotalSeconds, 2)
    $meta = @{
        startedAt   = $runStart.ToString('O')
        finishedAt  = (Get-Date).ToString('O')
        durationSec = $totalSec
        mode        = if ($DryRun) { 'dry-run' } else { 'live' }
        host        = $env:COMPUTERNAME
        screen      = $screenText
        appPath     = $appExe
        appVersion  = $appVersion
        baseUrl     = $baseUrl
    }
    $reportRes = New-StageWalkReport -RunMetadata $meta -ScenarioResults @($results) -OutputDirectory $OutputDirectory

    $failedList = @($results | Where-Object { $_.status -eq 'FAIL' } | ForEach-Object { $_.id })
    $passedCount = @($results | Where-Object { $_.status -eq 'PASS' }).Count
    $shotCount = $reportRes.report.summary.screenshots

    if ($reportRes.verdict -eq 'FAIL') {
        Write-Host ("stage-walk: FAIL ({0}/{1} scenarios failed: {2}; {3} s; report={4})" -f $failedList.Count, $results.Count, ($failedList -join ', '), $totalSec, $reportRes.jsonPath)
        exit 1
    }
    if ($reportRes.verdict -eq 'COULD NOT VERIFY') {
        Write-Host ("stage-walk: COULD NOT VERIFY (no scenario produced a verdict; {0} s)" -f $totalSec)
        exit 2
    }
    Write-Host ("stage-walk: PASS ({0}/{1} scenarios, {2} screenshots, {3} s; report={4})" -f $passedCount, $results.Count, $shotCount, $totalSec, $reportRes.jsonPath)
    exit 0
}
catch {
    Write-Host ("stage-walk: at {0}" -f ($_.InvocationInfo.PositionMessage -replace '\s+', ' '))
    Write-Host ("stage-walk: COULD NOT VERIFY ({0})" -f ($_.Exception.Message -replace '\s+', ' '))
    exit 2
}
finally {
    if ($stopFile) {
        try { [System.IO.File]::WriteAllText($stopFile, 'stop') } catch { }
    }
    if ($null -ne $serverProc) {
        try {
            if (-not $serverProc.WaitForExit(3000)) {
                $serverProc.Kill($true)
            }
        }
        catch { }
    }
    if (-not $DryRun) {
        try { Stop-StageApp -WaitMs 300 } catch { }
    }
    if (-not $KeepProfiles -and $OutputDirectory -and (Test-Path -LiteralPath (Join-Path $OutputDirectory 'profiles'))) {
        # Keep profile logs only if any error occurred; otherwise clean up large catalog copies.
        if (-not (Test-Path -LiteralPath (Join-Path $OutputDirectory 'report.json'))) {
            # leave for debugging on crash
        }
    }
}
