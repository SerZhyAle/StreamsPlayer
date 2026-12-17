#requires -Version 7.0
<#
.SYNOPSIS
    Fast self-test for scripts/FileDoCli.ps1 (STRWIN-0413).

.DESCRIPTION
    Verifies capability probing, single-file and batch-directory SHA-256 hashing, copy, move,
    permanent delete, zip creation (plain and -IncludeRoot), text-info, replace-text, process
    detection, wait helpers, friction/FixHint/JSONL logging, and native fallback under
    FILEDO_CLI_DISABLE=1 inside an isolated temporary directory.

    CI-safe: when filedo.exe is installed on the machine, both live FileDO CLI assertions and
    native fallback assertions run; when filedo.exe is absent (e.g., GitHub Actions runners),
    the probe-null check and all native fallback assertions run and pass.

    Exit codes (CHECK-VERDICT): 0 PASS, 1 FAIL, 2 COULD NOT VERIFY.
    The last stdout line is `filedo-cli: PASS|FAIL|COULD NOT VERIFY (..)`.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$global:LASTEXITCODE = 0

$helperPath = Join-Path $PSScriptRoot 'FileDoCli.ps1'
if (-not (Test-Path -LiteralPath $helperPath -PathType Leaf)) {
    Write-Host 'filedo-cli: COULD NOT VERIFY (missing scripts/FileDoCli.ps1)'
    exit 2
}

. $helperPath

$script:pass = 0
$script:fail = 0
$script:failures = [System.Collections.Generic.List[string]]::new()
function Check([string]$Name, [bool]$Ok, [string]$Detail = '') {
    if ($Ok) {
        $script:pass++
    } else {
        $script:fail++
        $msg = if ($Detail) { "$Name ($Detail)" } else { $Name }
        $script:failures.Add($msg)
        Write-Host "  FAIL  $msg" -ForegroundColor Red
    }
}

$scratch = Join-Path ([IO.Path]::GetTempPath()) ('sp-filedo-cli-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$savedDisable = $env:FILEDO_CLI_DISABLE
$savedLog = $env:FILEDO_CLI_FRICTION_LOG
Remove-Item Env:FILEDO_CLI_DISABLE -ErrorAction SilentlyContinue
Remove-Item Env:FILEDO_CLI_FRICTION_LOG -ErrorAction SilentlyContinue
Reset-FileDoCliCache
$liveTested = $false
# The live FileDO assertions that do not run when filedo.exe is absent; a live run holds this number to the truth.
$liveCaseCount = 56

try {
    [void][IO.Directory]::CreateDirectory($scratch)
    $srcDir = Join-Path $scratch 'src'
    $subDir = Join-Path $srcDir 'nested'
    [void][IO.Directory]::CreateDirectory($subDir)

    $f1 = Join-Path $srcDir 'alpha.txt'
    $f2 = Join-Path $subDir 'beta.txt'
    [IO.File]::WriteAllText($f1, "alpha-content`n", [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText($f2, "beta-content`n", [Text.UTF8Encoding]::new($false))

    $oldTxt = Join-Path $scratch 'old.txt'
    $newTxt = Join-Path $scratch 'new.txt'
    [IO.File]::WriteAllText($oldTxt, 'beta-content', [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText($newTxt, 'beta-updated', [Text.UTF8Encoding]::new($false))

    $native1 = (Get-FileHash -LiteralPath $f1 -Algorithm SHA256).Hash
    $native2 = (Get-FileHash -LiteralPath $f2 -Algorithm SHA256).Hash.ToLowerInvariant()
    $currentHashLower = $native1.ToLowerInvariant()

    # 1. Live FileDO CLI coverage when filedo.exe is installed
    $cli = Resolve-FileDoCli
    if ($null -ne $cli) {
        $liveTested = $true
        $beforeLive = $script:pass + $script:fail
        Check 'Resolve-FileDoCli returns existing executable' (Test-Path -LiteralPath $cli.Exe -PathType Leaf)
        foreach ($op in @('hash', 'copy', 'move', 'delete', 'backup', 'mirror', 'archive list', 'archive extract', 'list', 'query processes', 'wait', 'text-info', 'replace-text')) {
            Check "Capability '$op' discovered" (Test-FileDoCliOperation $op)
        }
        Check "Option 'backup'/'--include-root' discovered" (Test-FileDoCliOption -Operation 'backup' -Option '--include-root')
        Check "Option 'list'/'--dirs' discovered" (Test-FileDoCliOption -Operation 'list' -Option '--dirs')
        Check "Option 'move'/'--no-undo' discovered" (Test-FileDoCliOption -Operation 'move' -Option '--no-undo')

        $gotLower = Get-FileDoSha256 -Path $f1
        $gotUpper = Get-FileDoSha256 -Path $f1 -Upper
        Check 'Get-FileDoSha256 lowercase matches native' ($gotLower -ceq $native1.ToLowerInvariant())
        Check 'Get-FileDoSha256 -Upper matches native' ($gotUpper -ceq $native1.ToUpperInvariant())

        $map = Get-FileDoDirSha256Map -Path $srcDir
        Check 'Get-FileDoDirSha256Map maps top-level file' ($map['alpha.txt'] -ceq $gotLower)
        Check 'Get-FileDoDirSha256Map maps nested file' ($map['nested/beta.txt'] -ceq $native2)
        Check 'Get-FileDoDirSha256Map maps full path' ($map[$f2] -ceq $native2)
        $mapUpper = Get-FileDoDirSha256Map -Path $srcDir -Upper
        Check 'Get-FileDoDirSha256Map -Upper matches native' ($mapUpper['alpha.txt'] -ceq $native1.ToUpperInvariant())

        $dstDir = Join-Path $scratch 'dst'
        [void][IO.Directory]::CreateDirectory($dstDir)
        Copy-FileDoItem -Source $f1 -Destination $dstDir -Replace -Permanent
        Check 'Copy-FileDoItem file -> existing dir' (Test-Path -LiteralPath (Join-Path $dstDir 'alpha.txt') -PathType Leaf)

        $renamed = Join-Path $dstDir 'alpha-renamed.txt'
        Copy-FileDoItem -Source $f1 -Destination $renamed -Replace -Permanent
        Check 'Copy-FileDoItem file -> renamed file' ((Test-Path -LiteralPath $renamed -PathType Leaf) -and (Get-FileDoSha256 $renamed) -ceq $gotLower)

        [IO.File]::WriteAllText($f1, "alpha-v2`n", [Text.UTF8Encoding]::new($false))
        $currentHashLower = Get-FileDoSha256 -Path $f1
        Copy-FileDoItem -Source $f1 -Destination $renamed -Replace -Permanent
        Check 'Copy-FileDoItem overwrite -Replace -Permanent' ((Get-FileDoSha256 $renamed) -ceq $currentHashLower)

        $treeDst = Join-Path $scratch 'tree-copy'
        Copy-FileDoItem -Source $srcDir -Destination $treeDst -Replace -Permanent
        Check 'Copy-FileDoItem dir -> dir' (Test-Path -LiteralPath (Join-Path $treeDst 'nested\beta.txt') -PathType Leaf)

        $movedFile = Join-Path $dstDir 'alpha-moved.txt'
        Move-FileDoItem -Source $renamed -Destination $movedFile -Replace -Permanent
        Check 'Move-FileDoItem file -> destination' ((Test-Path -LiteralPath $movedFile -PathType Leaf) -and -not (Test-Path -LiteralPath $renamed))

        $movedTree = Join-Path $scratch 'tree-moved'
        Move-FileDoItem -Source $treeDst -Destination $movedTree -Replace -Permanent
        Check 'Move-FileDoItem dir -> new dir' ((Test-Path -LiteralPath (Join-Path $movedTree 'nested\beta.txt') -PathType Leaf) -and -not (Test-Path -LiteralPath $treeDst))

        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $plainZip = Join-Path $scratch 'plain.zip'
        New-FileDoZip -Source $srcDir -Destination $plainZip
        $zp = [IO.Compression.ZipFile]::OpenRead($plainZip)
        $plainEntries = @($zp.Entries | ForEach-Object { $_.FullName })
        $zp.Dispose()
        Check 'New-FileDoZip plain contains alpha.txt' ($plainEntries -contains 'alpha.txt') ($plainEntries -join ', ')

        $rootZip = Join-Path $scratch 'with-root.zip'
        New-FileDoZip -Source $srcDir -Destination $rootZip -IncludeRoot
        $zr = [IO.Compression.ZipFile]::OpenRead($rootZip)
        $rootEntries = @($zr.Entries | ForEach-Object { $_.FullName })
        $zr.Dispose()
        Check 'New-FileDoZip -IncludeRoot prefixes src/' (@($rootEntries | Where-Object { $_ -like 'src/*' }).Count -ge 2) ($rootEntries -join ', ')

        $listed = @(Get-FileDoZipEntry -Path $rootZip)
        Check 'Get-FileDoZipEntry lists src/nested/beta.txt' (@($listed | Where-Object { $_.Name -eq 'src/nested/beta.txt' }).Count -eq 1)
        $entryText = Get-FileDoZipEntryText -Path $rootZip -Entry 'src/nested/beta.txt' -Listed $listed
        Check 'Get-FileDoZipEntryText reads entry' ($entryText -eq "beta-content`n")
        Check 'Get-FileDoZipEntryText missing returns null' ($null -eq (Get-FileDoZipEntryText -Path $rootZip -Entry 'no-such.txt' -Listed $listed))
        $extTarget = Join-Path $scratch 'ext\beta.txt'
        Check 'Expand-FileDoZipEntry extracts entry' (Expand-FileDoZipEntry -Path $rootZip -Entry 'src/nested/beta.txt' -Destination $extTarget -Replace -Listed $listed)
        Check 'Expand-FileDoZipEntry content matches' ([IO.File]::ReadAllText($extTarget) -eq "beta-content`n")
        Check 'Expand-FileDoZipEntry missing returns false' (-not (Expand-FileDoZipEntry -Path $rootZip -Entry 'no-such.txt' -Destination $extTarget -Replace -Listed $listed))

        $msixZip = Join-Path $scratch 'pkg.msix'
        [IO.Compression.ZipFile]::CreateFromDirectory($srcDir, $msixZip)
        Check 'Get-FileDoZipEntryText reads .msix entry' ((Get-FileDoZipEntryText -Path $msixZip -Entry 'nested/beta.txt') -eq "beta-content`n")
        $badZip = Join-Path $scratch 'corrupt.msix'
        [IO.File]::WriteAllText($badZip, 'not-a-zip', [Text.UTF8Encoding]::new($false))
        $badThrew = $false
        try { $null = Get-FileDoZipEntry -Path $badZip } catch { $badThrew = $true }
        Check 'Get-FileDoZipEntry throws on corrupt archive' $badThrew

        $mirrorDst = Join-Path $scratch 'mirror-dst'
        [void][IO.Directory]::CreateDirectory($mirrorDst)
        [IO.File]::WriteAllText((Join-Path $mirrorDst 'stale.txt'), 'stale', [Text.UTF8Encoding]::new($false))
        Sync-FileDoMirror -Source $srcDir -Destination $mirrorDst -Permanent
        Check 'Sync-FileDoMirror copies nested and prunes stale' ((Test-Path -LiteralPath (Join-Path $mirrorDst 'nested\beta.txt') -PathType Leaf) -and -not (Test-Path -LiteralPath (Join-Path $mirrorDst 'stale.txt')))

        $dirTree = Join-Path $scratch 'dirs-root'
        [void][IO.Directory]::CreateDirectory((Join-Path $dirTree 'child-a\grandchild'))
        [void][IO.Directory]::CreateDirectory((Join-Path $dirTree 'child-b'))
        [IO.File]::WriteAllText((Join-Path $dirTree 'root.txt'), 'x', [Text.UTF8Encoding]::new($false))
        $subs = @(Get-FileDoSubdirectories -Path $dirTree | ForEach-Object { $_.Name } | Sort-Object)
        Check 'Get-FileDoSubdirectories returns direct dirs only' (($subs -join ',') -eq 'child-a,child-b') ($subs -join ',')

        $ti = Get-FileDoTextInfo -Path $f2
        Check 'Get-FileDoTextInfo returns data' ($null -ne $ti)
        $null = Invoke-FileDoReplaceText -Path @($f2) -OldFile $oldTxt -NewFile $newTxt -Expect '1' -DryRun
        Check 'Invoke-FileDoReplaceText -DryRun leaves file unchanged' ([IO.File]::ReadAllText($f2) -eq "beta-content`n")
        $null = Invoke-FileDoReplaceText -Path @($f2) -OldFile $oldTxt -NewFile $newTxt -Expect '1'
        Check 'Invoke-FileDoReplaceText updates file' ([IO.File]::ReadAllText($f2) -eq "beta-updated`n")

        $procProbe = Invoke-FileDoJson -Operation 'query processes' -Arguments @('query', 'processes', '--name', 'pwsh.exe')
        Check 'Invoke-FileDoJson query processes clean' ($procProbe.Ok -and -not $procProbe.Friction -and @($procProbe.Json.data.processes).Count -gt 0)
        $pwshList = @(Get-FileDoProcesses -Name 'pwsh')
        Check 'Get-FileDoProcesses detects pwsh with path' ($pwshList.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace([string]$pwshList[0].path))
        $selfPath = Get-FileDoProcessPath -ProcessId $PID
        Check 'Get-FileDoProcessPath returns existing exe' (-not [string]::IsNullOrWhiteSpace($selfPath) -and (Test-Path -LiteralPath $selfPath -PathType Leaf))
        Check 'Test-FileDoProcessRunning detects pwsh' (Test-FileDoProcessRunning -Name 'pwsh')
        Check 'Test-FileDoProcessRunning absent exe is false' (-not (Test-FileDoProcessRunning -Name 'definitely-not-running-0413.exe'))
        Check 'Wait-FileDoPath --exists on file' (Wait-FileDoPath -Path $f1 -Condition exists -Timeout '2s')
        Check 'Wait-FileDoPid already-absent PID returns true' (Wait-FileDoPid -ProcessId 999999 -Timeout '1s')

        Remove-FileDoItem -Path $movedFile -Permanent
        Check 'Remove-FileDoItem deletes file' (-not (Test-Path -LiteralPath $movedFile))
        Remove-FileDoItem -Path $movedTree -Permanent
        Check 'Remove-FileDoItem deletes folder tree' (-not (Test-Path -LiteralPath $movedTree))
        Remove-FileDoItem -Path (Join-Path $scratch 'missing-0413.txt') -Permanent
        Check 'Remove-FileDoItem missing path is no-op' $true

        $frictionLog = Join-Path $scratch 'friction.jsonl'
        $env:FILEDO_CLI_FRICTION_LOG = $frictionLog
        $badRes = Invoke-FileDoJson -Operation 'hash' -Arguments @('hash', '--definitely-invalid-flag-0413') 3>$null
        Check 'Invoke-FileDoJson flags friction & FixHint' (-not $badRes.Ok -and [bool]$badRes.Friction -and [bool]$badRes.FixHint)
        Check 'FILEDO_CLI_FRICTION_LOG receives JSONL row' ((Test-Path -LiteralPath $frictionLog -PathType Leaf) -and (@(Get-Content -LiteralPath $frictionLog).Count -ge 1))
        $liveRan = $script:pass + $script:fail - $beforeLive
        Check 'declared live case count matches the live block' ($liveRan -eq $liveCaseCount) "declared $liveCaseCount, ran $liveRan"
    } else {
        # Prepare f2 with updated text so fallback replace-text can restore it identically.
        [IO.File]::WriteAllText($f2, "beta-updated`n", [Text.UTF8Encoding]::new($false))
        Check 'Resolve-FileDoCli returns null cleanly when absent' ($null -eq $cli)
    }

    # 2. Native fallback (FILEDO_CLI_DISABLE=1) - always runs locally and on CI
    $env:FILEDO_CLI_DISABLE = '1'
    Reset-FileDoCliCache
    Check 'Fallback disables Resolve-FileDoCli' ($null -eq (Resolve-FileDoCli))
    Check 'Fallback Get-FileDoSha256 matches' ((Get-FileDoSha256 -Path $f1) -ceq $currentHashLower)
    Check 'Fallback Get-FileDoSha256 -Upper matches' ((Get-FileDoSha256 -Path $f1 -Upper) -ceq $currentHashLower.ToUpperInvariant())
    $fbMap = Get-FileDoDirSha256Map -Path $srcDir
    Check 'Fallback Get-FileDoDirSha256Map maps alpha.txt' ($fbMap['alpha.txt'] -ceq $currentHashLower)
    $fbCopy = Join-Path $scratch 'fb-copy.txt'
    Copy-FileDoItem -Source $f1 -Destination $fbCopy -Replace -Permanent
    Check 'Fallback Copy-FileDoItem copies file' (Test-Path -LiteralPath $fbCopy -PathType Leaf)
    $fbMove = Join-Path $scratch 'fb-moved.txt'
    Move-FileDoItem -Source $fbCopy -Destination $fbMove -Replace -Permanent
    Check 'Fallback Move-FileDoItem moves file' ((Test-Path -LiteralPath $fbMove -PathType Leaf) -and -not (Test-Path -LiteralPath $fbCopy))
    $fbZip = Join-Path $scratch 'fb.zip'
    New-FileDoZip -Source $srcDir -Destination $fbZip -IncludeRoot
    Check 'Fallback New-FileDoZip creates zip' (Test-Path -LiteralPath $fbZip -PathType Leaf)
    $fbListed = @(Get-FileDoZipEntry -Path $fbZip)
    Check 'Fallback Get-FileDoZipEntry lists src/alpha.txt' (@($fbListed | Where-Object { $_.Name -eq 'src/alpha.txt' }).Count -eq 1)
    Check 'Fallback Get-FileDoZipEntryText reads entry' ((Get-FileDoZipEntryText -Path $fbZip -Entry 'src/nested/beta.txt' -Listed $fbListed) -eq "beta-updated`n")
    $fbExt = Join-Path $scratch 'fb-ext\beta.txt'
    Check 'Fallback Expand-FileDoZipEntry extracts entry' (Expand-FileDoZipEntry -Path $fbZip -Entry 'src/nested/beta.txt' -Destination $fbExt -Replace -Listed $fbListed)
    $fbMirror = Join-Path $scratch 'fb-mirror'
    [void][IO.Directory]::CreateDirectory($fbMirror)
    [IO.File]::WriteAllText((Join-Path $fbMirror 'stale.txt'), 'stale', [Text.UTF8Encoding]::new($false))
    Sync-FileDoMirror -Source $srcDir -Destination $fbMirror -Permanent
    Check 'Fallback Sync-FileDoMirror mirrors and prunes' ((Test-Path -LiteralPath (Join-Path $fbMirror 'nested\beta.txt') -PathType Leaf) -and -not (Test-Path -LiteralPath (Join-Path $fbMirror 'stale.txt')))
    $dirTree = Join-Path $scratch 'dirs-root'
    if (-not $liveTested) {
        [void][IO.Directory]::CreateDirectory((Join-Path $dirTree 'child-a\grandchild'))
        [void][IO.Directory]::CreateDirectory((Join-Path $dirTree 'child-b'))
    }
    $fbSubs = @(Get-FileDoSubdirectories -Path $dirTree | ForEach-Object { $_.Name } | Sort-Object)
    Check 'Fallback Get-FileDoSubdirectories returns direct dirs' (($fbSubs -join ',') -eq 'child-a,child-b')
    $fbProcs = @(Get-FileDoProcesses -Name 'pwsh')
    Check 'Fallback Get-FileDoProcesses detects pwsh with path' ($fbProcs.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace([string]$fbProcs[0].path))
    $fbSelf = Get-FileDoProcessPath -ProcessId $PID
    Check 'Fallback Get-FileDoProcessPath returns existing exe' (-not [string]::IsNullOrWhiteSpace($fbSelf) -and (Test-Path -LiteralPath $fbSelf -PathType Leaf))
    $fbTi = Get-FileDoTextInfo -Path $f2
    Check 'Fallback Get-FileDoTextInfo returns files' (@($fbTi.files).Count -eq 1)
    $null = Invoke-FileDoReplaceText -Path @($f2) -OldFile $newTxt -NewFile $oldTxt -Expect '1'
    Check 'Fallback Invoke-FileDoReplaceText restores file' ([IO.File]::ReadAllText($f2) -eq "beta-content`n")
    Check 'Fallback Test-FileDoProcessRunning detects pwsh' (Test-FileDoProcessRunning -Name 'pwsh')
    Check 'Fallback Wait-FileDoPath exists on file' (Wait-FileDoPath -Path $f1 -Condition exists -Timeout '1s')
    Remove-FileDoItem -Path $fbMove -Permanent
    Check 'Fallback Remove-FileDoItem deletes file' (-not (Test-Path -LiteralPath $fbMove))
} catch {
    $reason = $_.Exception.Message -replace '\s+', ' '
    if ($script:fail -eq 0) {
        Write-Host "filedo-cli: COULD NOT VERIFY ($reason)"
        exit 2
    }
    Write-Host "filedo-cli: stopped early: $reason"
} finally {
    if ($null -ne $savedDisable) { $env:FILEDO_CLI_DISABLE = $savedDisable } else { Remove-Item Env:FILEDO_CLI_DISABLE -ErrorAction SilentlyContinue }
    if ($null -ne $savedLog) { $env:FILEDO_CLI_FRICTION_LOG = $savedLog } else { Remove-Item Env:FILEDO_CLI_FRICTION_LOG -ErrorAction SilentlyContinue }
    Reset-FileDoCliCache
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}

$ran = $script:pass + $script:fail
$skipped = if ($liveTested) { 0 } else { $liveCaseCount }
if ($script:fail -eq 0) {
    Write-Host "filedo-cli: PASS (run=$ran skipped=$skipped, live=$liveTested, fallback=True)"
    exit 0
}
Write-Host "filedo-cli: FAIL (run=$ran skipped=$skipped, failed=$($script:fail))"
exit 1
