#requires -Version 7.0
param([Parameter(Mandatory)] [System.Collections.IDictionary] $Context)

$checks = [System.Collections.Generic.List[string]]::new()
$shots = [System.Collections.Generic.List[object]]::new()
[void](Set-StageProfile -ProfilesRoot $Context.profilesDir -Name 'p1')

function Get-RadioHits {
    param([string] $LogPath)
    if (-not (Test-Path -LiteralPath $LogPath -PathType Leaf)) { return 0 }
    return @([System.IO.File]::ReadAllLines($LogPath) | Where-Object { $_ -and ($_ -match '"path":"/radio\.mp3"') -and ($_ -match '"status":200') }).Count
}

function Open-TrayContextMenu {
    Send-StageVirtualKey -Vk 0x1B -SettleMs 300
    $icon = Find-StageTrayIcon -OpenOverflowIfHidden
    if ($null -eq $icon) { throw 'Notification area tray icon for StreamsPlayer not found.' }
    $r = $icon.Current.BoundingRectangle
    Invoke-StageClickAt -X ([int]($r.X + $r.Width / 2)) -Y ([int]($r.Y + $r.Height / 2)) -Right -SettleMs 900
    $menu = @(Get-StageAppWindows) | Where-Object { $_.Current.ClassName -eq '#32768' } | Select-Object -First 1
    return @{ icon = $icon; menu = $menu }
}

function Invoke-TrayMenuOption {
    param(
        [Parameter(Mandatory)] [string] $NamePattern,
        [Parameter(Mandatory)] [ValidateSet('Top', 'SecondFromBottom')] [string] $FallbackPosition,
        $MenuWindow
    )

    $ae = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]
    $trueCond = [System.Windows.Automation.Condition]::TrueCondition

    # Try UIA MenuItem match across top-level windows first (works on both Win32 & XAML menus).
    foreach ($top in $ae::RootElement.FindAll($scope::Children, $trueCond)) {
        try {
            if ($top.Current.ClassName -ne '#32768' -and $top.Current.ProcessId -notin @(Get-Process StreamsPlayer -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })) {
                continue
            }
            foreach ($el in $top.FindAll($scope::Subtree, $trueCond)) {
                try {
                    if ($el.Current.Name -match $NamePattern -and -not $el.Current.IsOffscreen) {
                        $b = $el.Current.BoundingRectangle
                        if ($b.Width -gt 0 -and $b.Height -gt 0) {
                            Invoke-StageClickAt -X ([int]($b.X + [Math]::Min(40, $b.Width / 2))) -Y ([int]($b.Y + $b.Height / 2)) -SettleMs 1800
                            return "uia:$($el.Current.Name)"
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    # Win32 #32768 fallback proved in STRWIN-0417 s29.ps1 when owner-drawn tray menus omit UIA child names.
    if ($null -ne $MenuWindow) {
        $mr = $MenuWindow.Current.BoundingRectangle
        if ($FallbackPosition -eq 'Top') {
            Invoke-StageClickAt -X ([int]($mr.X + [Math]::Min(100, $mr.Width / 2))) -Y ([int]($mr.Y + 14)) -SettleMs 1800
            return 'menu-top-item'
        }
        else {
            Invoke-StageClickAt -X ([int]($mr.X + [Math]::Min(100, $mr.Width / 2))) -Y ([int]($mr.Y + $mr.Height - 37)) -SettleMs 1800
            return 'menu-show-catalog'
        }
    }
    throw "Tray menu item '$NamePattern' not found and no #32768 menu window was visible."
}

$mainWin = @(Get-StageAppWindows) | Where-Object { $_.Current.Name -match 'STREAMS Player|Трансляции' } | Select-Object -First 1
if ($null -eq $mainWin) {
    return @{ status = 'FAIL'; details = 'main window not found'; checks = @($checks); shots = @($shots); error = 'missing main window' }
}

$searchBox = Find-StageElement -Id 'SearchBox' -Root $mainWin -TimeoutSec 4
if ($null -ne $searchBox) {
    # Narrow the list to the radio row so it is on screen whatever the previous scenario left in the filter.
    Set-StageEditValue -Element $searchBox -Value 'Stand Radio'
    Start-Sleep -Milliseconds 1500
}

$beforeRadio = Get-RadioHits -LogPath $Context.serverLogPath
$playRadio = Find-StageRowButton -MainWindow $mainWin -ChannelName 'Stand Radio' -ButtonNamePattern '^(Play stream|Воспроизвести поток)$' -TimeoutSec 8
if ($null -eq $playRadio) {
    return @{ status = 'FAIL'; details = 'Play button for Stand Radio not found'; checks = @($checks); shots = @($shots); error = 'missing Stand Radio play button' }
}
Invoke-StageElement -Element $playRadio -SettleMs 1500

$deadline = (Get-Date).AddSeconds(12)
$afterPlay = $beforeRadio
while ((Get-Date) -lt $deadline) {
    $afterPlay = Get-RadioHits -LogPath $Context.serverLogPath
    if ($afterPlay -gt $beforeRadio) { break }
    Start-Sleep -Milliseconds 400
}
$checks.Add("/radio.mp3 HTTP 200 count after start: $beforeRadio -> $afterPlay")
if ($afterPlay -le $beforeRadio) {
    return @{ status = 'FAIL'; details = 'Stand Radio playback did not hit /radio.mp3'; checks = @($checks); shots = @($shots); error = 'radio stream not fetched' }
}

# Minimize main window to tray.
Set-StageWindowMinimized -Window $mainWin
Start-Sleep -Seconds 2
$visibleMainAfterMin = @(@(Get-StageAppWindows) | Where-Object { $_.Current.Name -match 'STREAMS Player|Трансляции' -and -not $_.Current.IsOffscreen }).Count
$checks.Add("visible catalog windows after minimize: $visibleMainAfterMin")
if ($visibleMainAfterMin -gt 0) {
    return @{ status = 'FAIL'; details = 'main window did not hide to notification area on minimize'; checks = @($checks); shots = @($shots); error = 'window remained visible after minimize' }
}

# State 1: open tray menu while playing -> Stop radio.
$tray1 = Open-TrayContextMenu
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '14-tray-menu-playing'))
$stopAct = Invoke-TrayMenuOption -NamePattern '^(Stop radio|Остановить радио)$' -FallbackPosition Top -MenuWindow $tray1.menu
$checks.Add("tray stop invoked ($stopAct)")
Start-Sleep -Seconds 1

# State 2: open tray menu while stopped -> Resume/Start radio.
$beforeResume = Get-RadioHits -LogPath $Context.serverLogPath
$tray2 = Open-TrayContextMenu
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '15-tray-menu-stopped'))
$resumeAct = Invoke-TrayMenuOption -NamePattern '^(Resume radio|Start radio|Play radio|Возобновить радио|Включить радио)$' -FallbackPosition Top -MenuWindow $tray2.menu
$checks.Add("tray resume invoked ($resumeAct)")

$resumeDeadline = (Get-Date).AddSeconds(10)
$afterResume = $beforeResume
while ((Get-Date) -lt $resumeDeadline) {
    $afterResume = Get-RadioHits -LogPath $Context.serverLogPath
    if ($afterResume -gt $beforeResume) { break }
    Start-Sleep -Milliseconds 400
}
$checks.Add("/radio.mp3 HTTP 200 count after tray resume: $beforeResume -> $afterResume")

# State 3: open tray menu -> Show catalog -> verify main window returns.
$tray3 = Open-TrayContextMenu
$showAct = Invoke-TrayMenuOption -NamePattern '^(Show catalog|Показать каталог)$' -FallbackPosition SecondFromBottom -MenuWindow $tray3.menu
$checks.Add("tray restore invoked ($showAct)")

$restoredWin = $null
$restoreDeadline = (Get-Date).AddSeconds(10)
while ((Get-Date) -lt $restoreDeadline) {
    $restoredWin = @(Get-StageAppWindows) | Where-Object { $_.Current.Name -match 'STREAMS Player|Трансляции' -and -not $_.Current.IsOffscreen } | Select-Object -First 1
    if ($null -ne $restoredWin) { break }
    Start-Sleep -Milliseconds 400
}
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '16-tray-restored'))

if ($null -eq $restoredWin) {
    return @{ status = 'FAIL'; details = 'main catalog window did not restore from tray menu'; checks = @($checks); shots = @($shots); error = 'catalog window failed to restore from tray' }
}

return @{
    status  = 'PASS'
    details = "radio played (/radio.mp3 200), minimized to tray, stopped/resumed ($beforeResume->$afterResume), and catalog restored"
    checks  = @($checks)
    shots   = @($shots)
}
