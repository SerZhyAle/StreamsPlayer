#requires -Version 7.0
param([Parameter(Mandatory)] [System.Collections.IDictionary] $Context)

$checks = [System.Collections.Generic.List[string]]::new()
$shots = [System.Collections.Generic.List[object]]::new()
[void](Set-StageProfile -ProfilesRoot $Context.profilesDir -Name 'p1')

$mainWin = @(Get-StageAppWindows) | Where-Object { $_.Current.Name -match 'STREAMS Player|Трансляции' } | Select-Object -First 1
if ($null -eq $mainWin) {
    return @{ status = 'FAIL'; details = 'main window not found'; checks = @($checks); shots = @($shots); error = 'missing main window' }
}

$openedViaRow = $false
$moreBtn = Find-StageRowButton -MainWindow $mainWin -ChannelName 'Stand TV' -ButtonNamePattern '^(More stream actions|Ещё - действия с потоком)$' -TimeoutSec 6
if ($null -ne $moreBtn) {
    Invoke-StageElement -Element $moreBtn -SettleMs 800
    $guideMenuItem = Find-StageElement -Name '^(TV guide|Телепрограмма)\.\.$' -Type MenuItem -TimeoutSec 4
    if ($null -ne $guideMenuItem) {
        Invoke-StageElement -Element $guideMenuItem -Mouse -SettleMs 2000
        $openedViaRow = $true
        $checks.Add('opened TV guide from Stand TV row menu')
    }
    else {
        Send-StageVirtualKey -Vk 0x1B -SettleMs 300
    }
}

if (-not $openedViaRow) {
    $tvBtn = Find-StageElement -Id 'TvGuideButton' -Root $mainWin -TimeoutSec 5
    if ($null -eq $tvBtn) {
        $tvBtn = Find-StageElement -Name '^(TV guide|Телепрограмма)$' -Type Button -Root $mainWin -TimeoutSec 5
    }
    if ($null -eq $tvBtn) {
        return @{ status = 'FAIL'; details = 'could not locate TV guide button or row menu entry'; checks = @($checks); shots = @($shots); error = 'missing TV guide entry point' }
    }
    Invoke-StageElement -Element $tvBtn -SettleMs 2000
    $checks.Add('opened TV guide from main window button')
}

$guideWin = $null
$guideDeadline = (Get-Date).AddSeconds(10)
while ((Get-Date) -lt $guideDeadline) {
    $guideWin = @(Get-StageAppWindows) | Where-Object {
        try { -not $_.Current.IsOffscreen -and $_.Current.ClassName -ne '#32770' -and $_.Current.Name -match '^(TV guide|Телепрограмма)$' } catch { $false }
    } | Select-Object -First 1
    if ($null -ne $guideWin) { break }
    Start-Sleep -Milliseconds 300
}
if ($null -eq $guideWin) {
    $shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '13-tv-guide-window'))
    return @{ status = 'FAIL'; details = 'TV guide window did not open'; checks = @($checks); shots = @($shots); error = 'missing TV guide window' }
}

Start-Sleep -Milliseconds 1000
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '13-tv-guide-window'))

$programmeHit = Find-StageElement -Name 'Morning News|Nature Hour|Retro Concert|City Stories|Night Cinema|Sport Review' -Root $guideWin -TimeoutSec 4
$checks.Add("TV guide window opened; matched XMLTV programme visible=$($null -ne $programmeHit)")

Close-StageWindow -Window $guideWin -SettleMs 1000

if ($null -eq $programmeHit) {
    return @{ status = 'FAIL'; details = 'TV guide opened but no stand.tv XMLTV programme matched'; checks = @($checks); shots = @($shots); error = 'no matched XMLTV programme visible' }
}

return @{
    status  = 'PASS'
    details = "TV guide window matched XMLTV programme ($($programmeHit.Current.Name))"
    checks  = @($checks)
    shots   = @($shots)
}
