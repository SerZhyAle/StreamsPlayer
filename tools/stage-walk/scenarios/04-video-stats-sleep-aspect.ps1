#requires -Version 7.0
param([Parameter(Mandatory)] [System.Collections.IDictionary] $Context)

$checks = [System.Collections.Generic.List[string]]::new()
$shots = [System.Collections.Generic.List[object]]::new()
[void](Set-StageProfile -ProfilesRoot $Context.profilesDir -Name 'p1')

function Get-GuardedVideoHits {
    param([string] $LogPath)
    if (-not (Test-Path -LiteralPath $LogPath -PathType Leaf)) { return @() }
    $hits = [System.Collections.Generic.List[object]]::new()
    foreach ($line in [System.IO.File]::ReadAllLines($LogPath)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $e = $line | ConvertFrom-Json
        if ($e.path -eq '/guarded/video.ts' -and $e.method -eq 'GET' -and $e.status -eq 200) {
            $hits.Add($e)
        }
    }
    return @($hits)
}

$mainWin = @(Get-StageAppWindows) | Where-Object { $_.Current.Name -match 'STREAMS Player|Трансляции' } | Select-Object -First 1
if ($null -eq $mainWin) {
    return @{ status = 'FAIL'; details = 'main window not found'; checks = @($checks); shots = @($shots); error = 'missing main window' }
}

$beforeHits = @(Get-GuardedVideoHits -LogPath $Context.serverLogPath).Count
$playBtn = Find-StageRowButton -MainWindow $mainWin -ChannelName 'Stand TV' -ButtonNamePattern '^(Play stream|Воспроизвести поток)$' -TimeoutSec 8
if ($null -eq $playBtn) {
    return @{ status = 'FAIL'; details = 'Play button for Stand TV not found'; checks = @($checks); shots = @($shots); error = 'missing Stand TV play button' }
}
Invoke-StageElement -Element $playBtn -SettleMs 1500

# Wait for video window AND HTTP 200 on /guarded/video.ts with expected headers.
$videoWin = $null
$deadline = (Get-Date).AddSeconds(20)
$afterHits = @()
while ((Get-Date) -lt $deadline) {
    if ($null -eq $videoWin) {
        $videoWin = @(Get-StageAppWindows) | Where-Object { $_.Current.Name -match 'Stand TV' } | Select-Object -First 1
    }
    $afterHits = @(Get-GuardedVideoHits -LogPath $Context.serverLogPath)
    if ($null -ne $videoWin -and $afterHits.Count -gt $beforeHits) { break }
    Start-Sleep -Milliseconds 500
}
Start-Sleep -Seconds 2
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '09-video-playing'))

if ($null -eq $videoWin) {
    return @{ status = 'FAIL'; details = 'Stand TV video window did not open'; checks = @($checks); shots = @($shots); error = 'missing Stand TV video window' }
}
if ($afterHits.Count -le $beforeHits) {
    Close-StageWindow -Window $videoWin
    return @{ status = 'FAIL'; details = '/guarded/video.ts did not receive HTTP 200 with playlist headers'; checks = @($checks); shots = @($shots); error = 'guarded video stream headers missing or rejected' }
}
$latestHit = $afterHits[-1]
$checks.Add("/guarded/video.ts HTTP 200 UA=$($latestHit.userAgent) Ref=$($latestHit.referer)")

function Open-VideoActionsMenu {
    param($Window)
    $wr = $Window.Current.BoundingRectangle
    # Move cursor inside the lower-center area of the video window to reveal the auto-hiding HUD.
    $cx = [int]($wr.X + $wr.Width * 0.5)
    $cy = [int]($wr.Y + $wr.Height * 0.80)
    [void][StageWalkNative]::SetCursorPos($cx, $cy)
    Start-Sleep -Milliseconds 300
    Invoke-StageClickAt -X $cx -Y $cy -SettleMs 500
    $btn = Find-StageElement -Id 'ActionsButton' -Root $Window -TimeoutSec 5
    if ($null -eq $btn) { $btn = Find-StageElement -Id 'ActionsButton' -TimeoutSec 3 }
    if ($null -eq $btn) { throw 'Video player #ActionsButton not found.' }
    Invoke-StageElement -Element $btn -SettleMs 800
}

function Select-VideoMenuItem {
    param([string] $Pattern)
    $item = Get-StageMenuItems | Where-Object { $_.Current.Name -match $Pattern } | Select-Object -First 1
    if ($null -eq $item) { throw "Video menu item not found matching '$Pattern'." }
    Invoke-StageElement -Element $item -Mouse -SettleMs 900
    return $item.Current.Name
}

try {
    # 1. Stream statistics
    Open-VideoActionsMenu -Window $videoWin
    $statsLabel = Select-VideoMenuItem -Pattern '^(Stream stats|Статистика потока)$'
    Start-Sleep -Seconds 2
    $shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '10-video-stats'))
    $checks.Add("opened $statsLabel")

    # 2. Sleep timer -> 15 min
    Open-VideoActionsMenu -Window $videoWin
    [void](Select-VideoMenuItem -Pattern '^(Sleep timer|Таймер сна)')
    $sleepPick = Select-VideoMenuItem -Pattern '^15\b'
    Start-Sleep -Milliseconds 1200
    $shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '11-video-sleep'))
    $checks.Add("selected sleep timer: $sleepPick")

    # 3. Aspect ratio -> 4:3
    Open-VideoActionsMenu -Window $videoWin
    [void](Select-VideoMenuItem -Pattern '^(Aspect ratio|Соотношение сторон)$')
    $aspectPick = Select-VideoMenuItem -Pattern '4:3'
    Start-Sleep -Milliseconds 1500
    $shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '12-video-aspect'))
    $checks.Add("selected aspect ratio: $aspectPick")
}
finally {
    Send-StageVirtualKey -Vk 0x1B -SettleMs 300
    Close-StageWindow -Window $videoWin -SettleMs 1200
}

return @{
    status  = 'PASS'
    details = 'guarded video HTTP 200 with UA+Referer; stream stats, 15m sleep timer, and 4:3 aspect ratio exercised'
    checks  = @($checks)
    shots   = @($shots)
}
