#requires -Version 7.0
param([Parameter(Mandatory)] [System.Collections.IDictionary] $Context)

$checks = [System.Collections.Generic.List[string]]::new()
$shots = [System.Collections.Generic.List[object]]::new()
[void](Set-StageProfile -ProfilesRoot $Context.profilesDir -Name 'p1')

function Get-GuardedVideoCount {
    param([string] $LogPath)
    if (-not (Test-Path -LiteralPath $LogPath -PathType Leaf)) { return 0 }
    return @([System.IO.File]::ReadAllLines($LogPath) | Where-Object { $_ -and ($_ -match '"path":"/guarded/video\.ts"') -and ($_ -match '"method":"GET"') -and ($_ -match '"status":200') }).Count
}

$backupFile = $Context.backupFilePath
if (Test-Path -LiteralPath $backupFile) { Remove-Item -LiteralPath $backupFile -Force -ErrorAction SilentlyContinue }

# --- Export backup from profile p1 ---
Send-StageVirtualKey -Vk 0x1B -SettleMs 300
$settingsBtn = Find-StageElement -Id 'SettingsButton' -TimeoutSec 8
if ($null -eq $settingsBtn) {
    return @{ status = 'FAIL'; details = '#SettingsButton not found before export'; checks = @($checks); shots = @($shots); error = 'missing #SettingsButton' }
}
Invoke-StageElement -Element $settingsBtn -SettleMs 1500
$settingsWin = Find-StageElement -Type Window -Name 'Settings|Настройки' -TimeoutSec 8
Set-StageWindowMaximized -Window $settingsWin

$libTab = Find-StageElement -Id 'library' -Root $settingsWin -TimeoutSec 6
Invoke-StageElement -Element $libTab -SettleMs 900

$exportBtn = Find-StageElement -Id 'library.backup-export.run' -Root $settingsWin -TimeoutSec 8
if ($null -eq $exportBtn) {
    return @{ status = 'FAIL'; details = '#library.backup-export.run not found'; checks = @($checks); shots = @($shots); error = 'missing backup export button' }
}
Invoke-StageElement -Element $exportBtn -SettleMs 1200

# Step 1: confirm export options dialog ("Save" / "Сохранить").
$saveOptBtn = Find-StageElement -Name '^(Save|Сохранить)$' -Type Button -TimeoutSec 8
if ($null -ne $saveOptBtn) {
    $checks.Add("export options confirmed ($($saveOptBtn.Current.Name))")
    Invoke-StageElement -Element $saveOptBtn -SettleMs 1200
}

# Step 2: submit target path in SaveFileDialog.
Submit-StageFileDialog -FilePath $backupFile -TimeoutSec 10

# Step 3: confirm secrets warning dialog ("Write backup" / "Записать копию") if private headers/addresses exist.
$writeAnyway = Find-StageElement -Name '^(Write backup|Записать копию)$' -Type Button -TimeoutSec 6
if ($null -ne $writeAnyway) {
    $checks.Add("secrets warning confirmed ($($writeAnyway.Current.Name))")
    Invoke-StageElement -Element $writeAnyway -SettleMs 1200
}

$deadline = (Get-Date).AddSeconds(12)
while ((Get-Date) -lt $deadline -and -not (Test-Path -LiteralPath $backupFile -PathType Leaf)) {
    Start-Sleep -Milliseconds 300
}
Start-Sleep -Milliseconds 800
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '17-backup-exported'))

if (-not (Test-Path -LiteralPath $backupFile -PathType Leaf)) {
    $strays = @(Get-ChildItem -Path @($env:USERPROFILE, 'C:\SzaStage') -Filter '*.sza-library*' -File -Recurse -ErrorAction SilentlyContinue | ForEach-Object FullName)
    $checks.Add("stray exports: $($strays -join '; ')")
    return @{ status = 'FAIL'; details = "backup file was not written to $backupFile"; checks = @($checks); shots = @($shots); error = 'missing exported backup JSON' }
}
$backupJson = Get-Content -LiteralPath $backupFile -Raw | ConvertFrom-Json
$titles = @($backupJson.channels | ForEach-Object { $_.title })
$checks.Add("exported backup JSON channels=$($titles.Count) ($($titles -join ', '))")
if ($titles -notcontains 'Stand TV') {
    return @{ status = 'FAIL'; details = 'exported backup JSON does not contain Stand TV'; checks = @($checks); shots = @($shots); error = 'Stand TV missing in backup JSON' }
}

for ($i = 0; $i -lt 2; $i++) { [void](Dismiss-StageDialog -ButtonNamePattern '^(OK|ОК|Close|Закрыть)$' -TimeoutSec 2) }

# --- Restart on clean isolated profile p2 and restore backup ---
Stop-StageApp
[void](Start-StageApp -AppExe $Context.appExe -ProfilesRoot $Context.profilesDir -ProfileName 'p2' -TimeoutSec 60 -SettleMs 2500)
$checks.Add('restarted app on clean profile p2')

for ($skipStep = 0; $skipStep -lt 2; $skipStep++) {
    $skipBtn = Find-StageElement -Id 'skip' -TimeoutSec 6
    if ($null -ne $skipBtn) {
        Invoke-StageElement -Element $skipBtn -SettleMs 1500
    }
}

$settingsBtn2 = Find-StageElement -Id 'SettingsButton' -TimeoutSec 10
Invoke-StageElement -Element $settingsBtn2 -SettleMs 1500
$settingsWin2 = Find-StageElement -Type Window -Name 'Settings|Настройки' -TimeoutSec 8
Set-StageWindowMaximized -Window $settingsWin2

$libTab2 = Find-StageElement -Id 'library' -Root $settingsWin2 -TimeoutSec 6
Invoke-StageElement -Element $libTab2 -SettleMs 900

$restoreBtn = Find-StageElement -Id 'library.backup-restore.run' -Root $settingsWin2 -TimeoutSec 8
if ($null -eq $restoreBtn) {
    return @{ status = 'FAIL'; details = '#library.backup-restore.run not found on p2'; checks = @($checks); shots = @($shots); error = 'missing backup restore button' }
}
Invoke-StageElement -Element $restoreBtn -SettleMs 1200

Submit-StageFileDialog -FilePath $backupFile -TimeoutSec 10

$mergeBtn = Find-StageElement -Name '^(Merge|Объединить)$' -Type Button -TimeoutSec 12
if ($null -eq $mergeBtn) {
    $shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '18-restore-preview'))
    return @{ status = 'FAIL'; details = 'restore preview Merge button did not appear'; checks = @($checks); shots = @($shots); error = 'missing Merge button' }
}
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '18-restore-preview'))
Invoke-StageElement -Element $mergeBtn -SettleMs 2500
$checks.Add("restored backup into p2 via $($mergeBtn.Current.Name)")

for ($i = 0; $i -lt 2; $i++) { [void](Dismiss-StageDialog -ButtonNamePattern '^(OK|ОК|Close|Закрыть)$' -TimeoutSec 2) }
$settingsWin2 = Find-StageElement -Type Window -Name 'Settings|Настройки' -TimeoutSec 2
if ($null -ne $settingsWin2) { Close-StageWindow -Window $settingsWin2 -SettleMs 1200 }

# The list rebuilt in place after a restore renders but stays out of the UIA tree (live13-15: the row is
# on screen, no row control is exposed). Relaunching on p2 also proves the restored rows were persisted.
Stop-StageApp
[void](Start-StageApp -AppExe $Context.appExe -ProfilesRoot $Context.profilesDir -ProfileName 'p2' -TimeoutSec 60 -SettleMs 2500)
$checks.Add('relaunched app on p2 to load persisted restored catalog')
for ($skipStep = 0; $skipStep -lt 2; $skipStep++) {
    $skipBtn = Find-StageElement -Id 'skip' -TimeoutSec 4
    if ($null -ne $skipBtn) { Invoke-StageElement -Element $skipBtn -SettleMs 1500 }
}

# Play restored Stand TV to prove custom headers survived backup/restore.
Start-Sleep -Milliseconds 1500
# The Settings window title also contains "Трансляции"; take only the catalog window.
$mainWin2 = @(Get-StageAppWindows) | Where-Object { $_.Current.Name -match '^(STREAMS Player|Трансляции)$' } | Select-Object -First 1
Set-StageWindowMaximized -Window $mainWin2

$searchBox2 = Find-StageElement -Id 'SearchBox' -Root $mainWin2 -TimeoutSec 6
if ($null -ne $searchBox2) {
    # A clean profile lists the whole catalog; narrow it so the restored row is on screen.
    Set-StageEditValue -Element $searchBox2 -Value 'Stand TV'
    Start-Sleep -Milliseconds 1500
}

$beforeGuarded = Get-GuardedVideoCount -LogPath $Context.serverLogPath
# A relaunched process exposes list rows only as bare DataItem placeholders (live19-22: no children, no
# Name, only SynchronizedInput), so the row's Play button has no UIA element. The placeholder still has the
# row's bounding box; the Play button sits at a fixed fraction of the list-mode card (screenshot 19).
$playRestored = Find-StageRowButton -MainWindow $mainWin2 -ChannelName 'Stand TV' -ButtonNamePattern '^(Play stream|Воспроизвести поток)$' -TimeoutSec 3
$rowItem = $null
if ($null -eq $playRestored) {
    $rowItem = Find-StageElement -Type DataItem -Name 'ChannelRow' -Root $mainWin2 -TimeoutSec 6
}
if ($null -eq $playRestored -and $null -eq $rowItem) {
    $shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '19-restored-playback'))
    return @{ status = 'FAIL'; details = 'Stand TV not found in p2 after restore'; checks = @($checks); shots = @($shots); error = 'Stand TV missing after restore' }
}
if ($null -ne $playRestored) {
    Invoke-StageElement -Element $playRestored -SettleMs 1500
}
else {
    $rr = $rowItem.Current.BoundingRectangle
    $checks.Add("row placeholder rect x=$([int]$rr.X) y=$([int]$rr.Y) w=$([int]$rr.Width) h=$([int]$rr.Height); clicking Play by row geometry")
    Invoke-StageClickAt -X ([int]($rr.X + $rr.Width * 0.79)) -Y ([int]($rr.Y + 31)) -SettleMs 1500
}

$afterGuarded = $beforeGuarded
$videoDeadline = (Get-Date).AddSeconds(18)
while ((Get-Date) -lt $videoDeadline) {
    $afterGuarded = Get-GuardedVideoCount -LogPath $Context.serverLogPath
    if ($afterGuarded -gt $beforeGuarded) { break }
    Start-Sleep -Milliseconds 400
}
Start-Sleep -Seconds 1
$shots.Add((Save-StageScreenshot -ShotsDirectory $Context.shotsDir -Name '19-restored-playback'))

$videoWin = @(Get-StageAppWindows) | Where-Object { $_.Current.Name -match 'Stand TV' } | Select-Object -First 1
if ($null -ne $videoWin) { Close-StageWindow -Window $videoWin -SettleMs 1000 }

$checks.Add("restored /guarded/video.ts HTTP 200 count: $beforeGuarded -> $afterGuarded")
if ($afterGuarded -le $beforeGuarded) {
    return @{ status = 'FAIL'; details = 'restored Stand TV did not pass /guarded/ header check'; checks = @($checks); shots = @($shots); error = 'custom headers lost after backup/restore' }
}

return @{
    status  = 'PASS'
    details = "exported backup ($($titles.Count) channels), merged into clean profile p2, and replayed guarded stream (HTTP 200)"
    checks  = @($checks)
    shots   = @($shots)
}
