#requires -Version 7.0
<#
.SYNOPSIS
    Windows Task Scheduler registration helper for scripts/Invoke-NightlyCheck.ps1 (STRWIN-0421).

.DESCRIPTION
    Registers, queries, or unregisters a daily non-elevated Windows Scheduled Task for the current user
    that runs scripts/Invoke-NightlyCheck.ps1 outside working hours (default 03:30 local time).
    Supports -WhatIf and an injectable -SchtasksPath for deterministic fast fixture tests.

    Exit codes (CHECK-VERDICT):
      0  PASS
      1  FAIL (invalid parameters or schtasks returned non-zero)
      2  COULD NOT VERIFY (missing prerequisite such as Invoke-NightlyCheck.ps1 or schtasks)

    Verdict line:
      nightly-scheduler: PASS (<Action>, task=<TaskName>, time=<Time>)
      nightly-scheduler: FAIL (<Action>, task=<TaskName>, <reason>)
      nightly-scheduler: COULD NOT VERIFY (<Action>, <reason>)
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('Register', 'Unregister', 'Status')]
    [string] $Action = 'Register',
    [string] $TaskName = 'StreamsPlayer-NightlyCheck',
    [string] $Time = '03:30',
    [ValidateSet('check', 'test')]
    [string] $Mode = 'check',
    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',
    [string] $Root = (Split-Path $PSScriptRoot -Parent),
    [string] $SchtasksPath = 'schtasks.exe'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

try {
    if ([string]::IsNullOrWhiteSpace($TaskName)) {
        Write-Host "nightly-scheduler: FAIL ($Action, task=, TaskName must not be empty)"
        exit 1
    }

    if ($Action -eq 'Register') {
        $parsedTime = [DateTime]::MinValue
        if ($Time -notmatch '^\d{2}:\d{2}$' -or -not [DateTime]::TryParseExact($Time, 'HH:mm', [System.Globalization.CultureInfo]::InvariantCulture, [System.Globalization.DateTimeStyles]::None, [ref]$parsedTime)) {
            Write-Host "nightly-scheduler: FAIL ($Action, task=$TaskName, invalid 24-hour time '$Time'; expected HH:mm)"
            exit 1
        }
    }

    $repoRoot = [IO.Path]::GetFullPath($Root)
    $runnerScript = Join-Path $repoRoot 'scripts/Invoke-NightlyCheck.ps1'
    if ($Action -eq 'Register' -and -not (Test-Path -LiteralPath $runnerScript -PathType Leaf)) {
        Write-Host "nightly-scheduler: COULD NOT VERIFY ($Action, missing $runnerScript)"
        exit 2
    }

    $invoker = $null
    $isPs1Stub = $SchtasksPath.EndsWith('.ps1', [StringComparison]::OrdinalIgnoreCase)
    if ($isPs1Stub) {
        if (-not (Test-Path -LiteralPath $SchtasksPath -PathType Leaf)) {
            Write-Host "nightly-scheduler: COULD NOT VERIFY ($Action, schtasks stub not found: $SchtasksPath)"
            exit 2
        }
        $invoker = [IO.Path]::GetFullPath($SchtasksPath)
    }
    else {
        $cmd = Get-Command $SchtasksPath -ErrorAction SilentlyContinue
        if ($null -eq $cmd) {
            Write-Host "nightly-scheduler: COULD NOT VERIFY ($Action, $SchtasksPath not found on PATH)"
            exit 2
        }
        $invoker = $cmd.Source
    }

    $pwshExe = (Get-Process -Id $PID).Path
    $taskCommand = "`"$pwshExe`" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$runnerScript`" -Mode $Mode -Configuration $Configuration"

    $schtasksArgs = switch ($Action) {
        'Register'   { @('/Create', '/SC', 'DAILY', '/ST', $Time, '/TN', $TaskName, '/TR', $taskCommand, '/F') }
        'Unregister' { @('/Delete', '/TN', $TaskName, '/F') }
        'Status'     { @('/Query', '/TN', $TaskName, '/FO', 'LIST') }
    }

    if ($Action -ne 'Status' -and -not $PSCmdlet.ShouldProcess($TaskName, "$Action scheduled nightly check ($Time)")) {
        Write-Host "nightly-scheduler: PASS ($Action, task=$TaskName, time=$Time, whatif=true)"
        exit 0
    }

    $global:LASTEXITCODE = 0
    if ($isPs1Stub) {
        $out = & $pwshExe -NoProfile -File $invoker @schtasksArgs 2>&1
    }
    else {
        $out = & $invoker @schtasksArgs 2>&1
    }
    $code = $LASTEXITCODE
    foreach ($line in @($out)) { Write-Host ([string]$line) }

    if ($code -ne 0) {
        Write-Host "nightly-scheduler: FAIL ($Action, task=$TaskName, exit=$code)"
        exit 1
    }

    Write-Host "nightly-scheduler: PASS ($Action, task=$TaskName, time=$Time)"
    exit 0
}
catch {
    $msg = ($_.Exception.Message -replace '\s+', ' ').Trim()
    Write-Host "nightly-scheduler: COULD NOT VERIFY ($Action, $msg)"
    exit 2
}
