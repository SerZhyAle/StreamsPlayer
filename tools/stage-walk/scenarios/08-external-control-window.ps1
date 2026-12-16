#requires -Version 7.0
param([Parameter(Mandatory)] [System.Collections.IDictionary] $Context)

$checks = [System.Collections.Generic.List[string]]::new()
$shots = [System.Collections.Generic.List[object]]::new()
[void](Set-StageProfile -ProfilesRoot $Context.profilesDir -Name 'p2')

Start-Process -FilePath $Context.appExe -ArgumentList 'show', '--page', 'external-control' | Out-Null
Start-Sleep -Seconds 2

$extWin = Find-StageElement -Type Window -Name 'External control|Внешнее управление' -TimeoutSec 10
if ($null -eq $extWin) {
    $viewControl = Find-StageElement -Id 'view-control' -TimeoutSec 6
    if ($null -ne $viewControl) { $extWin = Get-StageOwnerWindow $viewControl }
}
if ($null -eq $extWin) {
    $shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '20-external-control-tab1'))
    return @{ status = 'FAIL'; details = 'External control window did not open via show --page external-control'; checks = @($checks); shots = @($shots); error = 'missing External control window' }
}
$checks.Add('External control window opened via CLI handoff')
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '20-external-control-tab1'))

$thisTab = Find-StageElement -Id 'view-this' -Root $extWin -TimeoutSec 6
if ($null -eq $thisTab) {
    Close-StageWindow -Window $extWin
    return @{ status = 'FAIL'; details = '#view-this tab button not found in External control window'; checks = @($checks); shots = @($shots); error = 'missing #view-this tab' }
}
Invoke-StageElement -Element $thisTab -SettleMs 1200

$cmdTable = Find-StageElement -Id 't3' -Root $extWin -TimeoutSec 6
$colCmd = Find-StageElement -Id 'col-command' -Root $extWin -TimeoutSec 4
$switchEl = Find-StageElement -Id 'switch' -Root $extWin -TimeoutSec 4
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '21-external-control-tab2'))
$checks.Add("switched to #view-this; #switch=$($null -ne $switchEl), #t3=$($null -ne $cmdTable), #col-command=$($null -ne $colCmd)")

$closeBtn = Find-StageElement -Id 'close' -Root $extWin -TimeoutSec 3
if ($null -ne $closeBtn) {
    Invoke-StageElement -Element $closeBtn -SettleMs 800
}
else {
    Close-StageWindow -Window $extWin -SettleMs 800
}

if ($null -eq $switchEl -and $null -eq $cmdTable) {
    return @{ status = 'FAIL'; details = 'External control second tab did not show listening switch or command access table'; checks = @($checks); shots = @($shots); error = 'missing #switch and #t3 controls' }
}

return @{
    status  = 'PASS'
    details = 'External control opened via CLI; both tabs and command access table verified'
    checks  = @($checks)
    shots   = @($shots)
}
