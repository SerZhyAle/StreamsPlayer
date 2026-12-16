#requires -Version 7.0
param([Parameter(Mandatory)] [System.Collections.IDictionary] $Context)

$checks = [System.Collections.Generic.List[string]]::new()
$shots = [System.Collections.Generic.List[object]]::new()

[void](Start-StageApp -AppExe $Context.appExe -ProfilesRoot $Context.profilesDir -ProfileName 'p1' -TimeoutSec 60 -SettleMs 2500)
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '01-start'))
$checks.Add('app launched on clean profile p1')

$bundled = Find-StageElement -Id 'bundled' -TimeoutSec 15
if ($null -eq $bundled) {
    return @{ status = 'FAIL'; details = 'onboarding #bundled button not found'; checks = @($checks); shots = @($shots); error = 'missing #bundled button' }
}
Invoke-StageElement -Element $bundled -SettleMs 1500
$checks.Add('invoked #bundled catalog option')

# Wait until either the preferences step (#skip) or main catalog (#OperationsButton) becomes ready.
$deadline = (Get-Date).AddSeconds(30)
$skipBtn = $null
$opsBtn = $null
while ((Get-Date) -lt $deadline) {
    $skipBtn = Find-StageElement -Id 'skip' -TimeoutSec 1
    if ($null -ne $skipBtn) { break }
    $opsBtn = Find-StageElement -Id 'OperationsButton' -TimeoutSec 1
    if ($null -ne $opsBtn) { break }
    Start-Sleep -Milliseconds 500
}
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '02-after-bundled'))

if ($null -ne $skipBtn) {
    Invoke-StageElement -Element $skipBtn -SettleMs 2000
    $checks.Add('dismissed post-onboarding preferences via #skip')
}

$opsBtn = Find-StageElement -Id 'OperationsButton' -TimeoutSec 15
if ($null -eq $opsBtn) {
    return @{ status = 'FAIL'; details = 'main catalog #OperationsButton did not appear after onboarding'; checks = @($checks); shots = @($shots); error = 'missing #OperationsButton' }
}
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '03-catalog'))
$checks.Add('main catalog window visible')

Invoke-StageElement -Element $opsBtn -SettleMs 1200
$menuItems = @(Get-StageMenuItems)
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '04-operations'))
Send-StageVirtualKey -Vk 0x1B -SettleMs 400
$checks.Add("operations menu opened ($($menuItems.Count) visible items)")

if ($menuItems.Count -eq 0) {
    return @{ status = 'FAIL'; details = 'operations menu opened with 0 items'; checks = @($checks); shots = @($shots); error = 'empty operations menu' }
}

return @{
    status  = 'PASS'
    details = "bundled catalog applied; operations menu rendered ($($menuItems.Count) items)"
    checks  = @($checks)
    shots   = @($shots)
}
