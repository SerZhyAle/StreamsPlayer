#requires -Version 7.0
param([Parameter(Mandatory)] [System.Collections.IDictionary] $Context)

$checks = [System.Collections.Generic.List[string]]::new()
$shots = [System.Collections.Generic.List[object]]::new()
[void](Set-StageProfile -ProfilesRoot $Context.profilesDir -Name 'p1')

function Get-GuideSuccessCount {
    param([string] $LogPath)
    if (-not (Test-Path -LiteralPath $LogPath -PathType Leaf)) { return 0 }
    return @([System.IO.File]::ReadAllLines($LogPath) | Where-Object { $_ -and ($_ -match '"path":"/guide\.xml"') -and ($_ -match '"status":200') }).Count
}

$settingsBtn = Find-StageElement -Id 'SettingsButton' -TimeoutSec 10
if ($null -eq $settingsBtn) {
    return @{ status = 'FAIL'; details = '#SettingsButton not found'; checks = @($checks); shots = @($shots); error = 'missing #SettingsButton' }
}
Invoke-StageElement -Element $settingsBtn -SettleMs 1500

$settingsWin = Find-StageElement -Type Window -Name 'Settings|Настройки' -TimeoutSec 10
if ($null -eq $settingsWin) {
    return @{ status = 'FAIL'; details = 'Settings window did not open'; checks = @($checks); shots = @($shots); error = 'missing Settings window' }
}
Set-StageWindowMaximized -Window $settingsWin
$checks.Add('Settings window opened and maximized')

$genTab = Find-StageElement -Id 'general' -Root $settingsWin -TimeoutSec 6
if ($null -ne $genTab) { Invoke-StageElement -Element $genTab -SettleMs 800 }

$trayCb = Find-StageElement -Id 'general.minimize-to-tray' -Type CheckBox -Root $settingsWin -TimeoutSec 8
if ($null -eq $trayCb) {
    return @{ status = 'FAIL'; details = '#general.minimize-to-tray checkbox not found'; checks = @($checks); shots = @($shots); error = 'missing #general.minimize-to-tray' }
}
$togglePat = $trayCb.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
if ($togglePat.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) {
    Invoke-StageElement -Element $trayCb -SettleMs 800
}
$trayState = $trayCb.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '05-settings-general'))
if ($trayState -ne [System.Windows.Automation.ToggleState]::On) {
    # Fallback click on checkbox box itself (learned in STRWIN-0417 s06/s07).
    $r = $trayCb.Current.BoundingRectangle
    Invoke-StageClickAt -X ([int]($r.X + 9)) -Y ([int]($r.Y + [Math]::Min(12, $r.Height / 2))) -SettleMs 800
    $trayState = $trayCb.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
}
$checks.Add("minimize-to-tray state=$trayState")
if ($trayState -ne [System.Windows.Automation.ToggleState]::On) {
    return @{ status = 'FAIL'; details = "could not enable minimize-to-tray (state=$trayState)"; checks = @($checks); shots = @($shots); error = 'minimize-to-tray remained off' }
}

$libTab = Find-StageElement -Id 'library' -Root $settingsWin -TimeoutSec 6
if ($null -eq $libTab) {
    return @{ status = 'FAIL'; details = '#library settings page button not found'; checks = @($checks); shots = @($shots); error = 'missing #library' }
}
Invoke-StageElement -Element $libTab -SettleMs 1000

$addrEdit = Find-StageElement -Id 'library.tv-address' -Type Edit -Root $settingsWin -TimeoutSec 8
if ($null -eq $addrEdit) {
    return @{ status = 'FAIL'; details = '#library.tv-address edit not found'; checks = @($checks); shots = @($shots); error = 'missing #library.tv-address' }
}
# The row is a multi-line box: Tab may be taken as text, so the commit is a real focus move to the download
# button (a UIA Invoke does not move focus, so a LostFocus binding would never push the value).
Set-StageEditValue -Element $addrEdit -Value $Context.guideUrl
$checks.Add("set TV schedule URL=$($Context.guideUrl)")
$readBack = ''
$vpRead = $null
if ($addrEdit.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$vpRead)) { $readBack = $vpRead.Current.Value }
$checks.Add("address box reads back: $readBack")

$beforeGuide = Get-GuideSuccessCount -LogPath $Context.serverLogPath
$dlBtn = Find-StageElement -Id 'library.tv-download.run' -Root $settingsWin -TimeoutSec 6
if ($null -eq $dlBtn) {
    return @{ status = 'FAIL'; details = '#library.tv-download.run button not found'; checks = @($checks); shots = @($shots); error = 'missing #library.tv-download.run' }
}
try { $dlBtn.SetFocus() } catch { }
Start-Sleep -Milliseconds 400
Invoke-StageElement -Element $dlBtn -SettleMs 1200
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '06a-tv-after-click'))

# Confirm the explicit download prompt (Yes / Да / OK / Download).
[void](Dismiss-StageDialog -ButtonNamePattern '^(Yes|Да|OK|ОК|Download|Загрузить)$' -TimeoutSec 5)

$deadline = (Get-Date).AddSeconds(20)
$afterGuide = $beforeGuide
while ((Get-Date) -lt $deadline) {
    $afterGuide = Get-GuideSuccessCount -LogPath $Context.serverLogPath
    if ($afterGuide -gt $beforeGuide) { break }
    # Dismiss any nested confirmation box if still present.
    [void](Dismiss-StageDialog -ButtonNamePattern '^(Yes|Да|OK|ОК)$' -TimeoutSec 1)
    Start-Sleep -Milliseconds 400
}
Start-Sleep -Milliseconds 1200
[void](Dismiss-StageDialog -ButtonNamePattern '^(OK|ОК|Close|Закрыть)$' -TimeoutSec 2)

$tvStatus = ''
$statusEdit = Find-StageElement -Id 'library.tv-status' -Type Edit -Root $settingsWin -TimeoutSec 3
if ($null -ne $statusEdit) {
    $vp = $null
    if ($statusEdit.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$vp)) {
        $tvStatus = $vp.Current.Value
    }
}
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '06-tv-downloaded'))
$checks.Add("server /guide.xml 200 count: $beforeGuide -> $afterGuide")
if ($tvStatus) { $checks.Add("tv status: $tvStatus") }

if ($afterGuide -le $beforeGuide) {
    return @{ status = 'FAIL'; details = 'stand-in server never observed HTTP 200 for /guide.xml'; checks = @($checks); shots = @($shots); error = 'TV schedule download did not reach server' }
}

return @{
    status  = 'PASS'
    details = "minimize-to-tray enabled; TV guide downloaded via HTTP 200 ($tvStatus)"
    checks  = @($checks)
    shots   = @($shots)
}
