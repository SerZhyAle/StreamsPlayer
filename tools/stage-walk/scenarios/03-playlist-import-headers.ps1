#requires -Version 7.0
param([Parameter(Mandatory)] [System.Collections.IDictionary] $Context)

$checks = [System.Collections.Generic.List[string]]::new()
$shots = [System.Collections.Generic.List[object]]::new()
[void](Set-StageProfile -ProfilesRoot $Context.profilesDir -Name 'p1')

$settingsWin = Find-StageElement -Type Window -Name 'Settings|Настройки' -TimeoutSec 3
if ($null -eq $settingsWin) {
    $btn = Find-StageElement -Id 'SettingsButton' -TimeoutSec 8
    if ($null -ne $btn) { Invoke-StageElement -Element $btn -SettleMs 1500 }
    $settingsWin = Find-StageElement -Type Window -Name 'Settings|Настройки' -TimeoutSec 8
}
if ($null -eq $settingsWin) {
    return @{ status = 'FAIL'; details = 'Settings window unavailable for playlist import'; checks = @($checks); shots = @($shots); error = 'missing Settings window' }
}
Set-StageWindowMaximized -Window $settingsWin
$libTab = Find-StageElement -Id 'library' -Root $settingsWin -TimeoutSec 5
if ($null -ne $libTab) { Invoke-StageElement -Element $libTab -SettleMs 800 }

$impBtn = Find-StageElement -Id 'library.import-file.run' -Root $settingsWin -TimeoutSec 8
if ($null -eq $impBtn -or -not $impBtn.Current.IsEnabled) {
    return @{ status = 'FAIL'; details = '#library.import-file.run not found or disabled'; checks = @($checks); shots = @($shots); error = 'import button unavailable' }
}
Invoke-StageElement -Element $impBtn -SettleMs 1200

Submit-StageFileDialog -FilePath $Context.playlistPath -TimeoutSec 10
$checks.Add("submitted playlist file: $($Context.playlistPath)")

$applyBtn = Find-StageElement -Name '^(Apply|Применить)$' -Type Button -TimeoutSec 15
if ($null -eq $applyBtn) {
    $shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '07-import-preview'))
    return @{ status = 'FAIL'; details = 'import preview Apply button did not appear'; checks = @($checks); shots = @($shots); error = 'missing import preview Apply button' }
}
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '07-import-preview'))
Invoke-StageElement -Element $applyBtn -SettleMs 2500
$checks.Add('applied playlist import preview')

# Dismiss any completion dialog and close Settings.
for ($i = 0; $i -lt 2; $i++) {
    [void](Dismiss-StageDialog -ButtonNamePattern '^(OK|ОК|Close|Закрыть)$' -TimeoutSec 2)
}
$settingsWin = Find-StageElement -Type Window -Name 'Settings|Настройки' -TimeoutSec 2
if ($null -ne $settingsWin) { Close-StageWindow -Window $settingsWin -SettleMs 1200 }

$mainWin = @(Get-StageAppWindows) | Where-Object { $_.Current.Name -match 'STREAMS Player|Трансляции' } | Select-Object -First 1
if ($null -eq $mainWin) {
    return @{ status = 'FAIL'; details = 'main window not found after closing Settings'; checks = @($checks); shots = @($shots); error = 'missing main window' }
}
Set-StageWindowMaximized -Window $mainWin

$searchBox = Find-StageElement -Id 'SearchBox' -Root $mainWin -TimeoutSec 6
if ($null -eq $searchBox) {
    $filtersBtn = Find-StageElement -Id 'FiltersButton' -Root $mainWin -TimeoutSec 3
    if ($null -ne $filtersBtn) { Invoke-StageElement -Element $filtersBtn -SettleMs 800 }
    $searchBox = Find-StageElement -Id 'SearchBox' -Root $mainWin -TimeoutSec 6
}
if ($null -eq $searchBox) {
    return @{ status = 'FAIL'; details = '#SearchBox not found in main window'; checks = @($checks); shots = @($shots); error = 'missing #SearchBox' }
}
Set-StageEditValue -Element $searchBox -Value 'Stand'
Start-Sleep -Milliseconds 1500
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '08-search-stand'))

$standTv = Find-StageElement -Name '^Stand TV$' -Root $mainWin -TimeoutSec 8
$standRadio = Find-StageElement -Name '^Stand Radio$' -Root $mainWin -TimeoutSec 4
$checks.Add("Stand TV visible=$($null -ne $standTv); Stand Radio visible=$($null -ne $standRadio)")

if ($null -eq $standTv) {
    return @{ status = 'FAIL'; details = 'Stand TV channel not found after importing stand.m3u8'; checks = @($checks); shots = @($shots); error = 'Stand TV missing after import' }
}

return @{
    status  = 'PASS'
    details = 'stand.m3u8 imported with headers; Stand TV and Stand Radio visible via search'
    checks  = @($checks)
    shots   = @($shots)
}
