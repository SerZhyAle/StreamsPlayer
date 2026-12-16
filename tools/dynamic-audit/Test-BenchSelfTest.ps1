#requires -Version 7.0
<#
.SYNOPSIS
  Phase 0 bench self-test: proves the outside-process bench detects hangs, leaks, clean loops,
  injected key latency, and missing-manifest refusal on a controlled WinForms stub process.
.DESCRIPTION
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$fileDoHelper = Join-Path $root 'scripts\FileDoCli.ps1'
if (Test-Path -LiteralPath $fileDoHelper -PathType Leaf) { . $fileDoHelper }
Import-Module (Join-Path $PSScriptRoot 'DynamicAuditBench.psm1') -Force

$swTotal = [System.Diagnostics.Stopwatch]::StartNew()
$selftestDir = Join-Path $root 'temp\STRWIN-0219\selftest'
if (Test-Path -LiteralPath $selftestDir) {
    if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
        Remove-FileDoItem -Path $selftestDir -Permanent -IgnoreErrors
    } else {
        Remove-Item -LiteralPath $selftestDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
New-Item -ItemType Directory -Path $selftestDir -Force | Out-Null

$cmdFile = Join-Path $selftestDir 'stub.cmd'
$ackFile = Join-Path $selftestDir 'stub.ack'
$readyFile = Join-Path $selftestDir 'stub.ready'
$stubScriptPath = Join-Path $selftestDir 'stub.ps1'

$stubCode = @'
param([string] $CmdFile, [string] $AckFile, [string] $ReadyFile)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class StubNative {
    [DllImport("gdi32.dll")] public static extern IntPtr CreatePen(int fnPenStyle, int nWidth, uint crColor);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr CreateEventW(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string lpName);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr hObject);
}
"@

$leakedGdi = [System.Collections.Generic.List[IntPtr]]::new()
$leakedHandles = [System.Collections.Generic.List[IntPtr]]::new()

$form = New-Object System.Windows.Forms.Form
$form.Text = 'DynamicAuditStub'
$form.Width = 320
$form.Height = 140
$form.StartPosition = 'Manual'
$form.Location = New-Object System.Drawing.Point(40, 40)
$form.TopMost = $true
$form.ShowInTaskbar = $false

$box = New-Object System.Windows.Forms.TextBox
$box.Name = 'ProbeBox'
$box.AccessibleName = 'ProbeBox'
$box.Text = 'init'
$box.Dock = 'Fill'
$form.Controls.Add($box)

$seq = 0
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 5
$timer.Add_Tick({
    if (Test-Path -LiteralPath $CmdFile) {
        $raw = ''
        try { $raw = (Get-Content -LiteralPath $CmdFile -Raw -ErrorAction Stop).Trim() } catch { return }
        Remove-Item -LiteralPath $CmdFile -Force -ErrorAction SilentlyContinue
        $script:seq++
        $parts = $raw.Split(':')
        switch ($parts[0]) {
            'HANG' {
                $ms = [int]$parts[1]
                [System.IO.File]::WriteAllText($AckFile, "HANG_START:$($script:seq)")
                [System.Threading.Thread]::Sleep($ms)
            }
            'LEAK' {
                $count = [int]$parts[1]
                for ($i = 0; $i -lt $count; $i++) {
                    $pen = [StubNative]::CreatePen(0, 1, 0x00FF00)
                    if ($pen -ne [IntPtr]::Zero) { $leakedGdi.Add($pen) }
                    $evt = [StubNative]::CreateEventW([IntPtr]::Zero, $true, $false, $null)
                    if ($evt -ne [IntPtr]::Zero) { $leakedHandles.Add($evt) }
                }
                [System.IO.File]::WriteAllText($AckFile, "LEAK_DONE:$($script:seq)")
            }
            'CLEAN' {
                $count = [int]$parts[1]
                for ($i = 0; $i -lt $count; $i++) {
                    $pen = [StubNative]::CreatePen(0, 1, 0x00FF00)
                    if ($pen -ne [IntPtr]::Zero) { [void][StubNative]::DeleteObject($pen) }
                    $evt = [StubNative]::CreateEventW([IntPtr]::Zero, $true, $false, $null)
                    if ($evt -ne [IntPtr]::Zero) { [void][StubNative]::CloseHandle($evt) }
                }
                [System.IO.File]::WriteAllText($AckFile, "CLEAN_DONE:$($script:seq)")
            }
            'QUIT' {
                $timer.Stop()
                $form.Close()
            }
        }
    }
})

$form.Add_Shown({
    $box.Focus() | Out-Null
    [System.IO.File]::WriteAllText($ReadyFile, "$PID")
    $timer.Start()
})
$form.Add_FormClosed({
    foreach ($p in $leakedGdi) { [void][StubNative]::DeleteObject($p) }
    foreach ($h in $leakedHandles) { [void][StubNative]::CloseHandle($h) }
})

[System.Windows.Forms.Application]::Run($form)
'@

Set-Content -LiteralPath $stubScriptPath -Value $stubCode -Encoding utf8NoBOM

$stubProc = $null
$failures = [System.Collections.Generic.List[string]]::new()
$cannotVerifyReasons = [System.Collections.Generic.List[string]]::new()
$checkStates = [ordered]@{
    'manifest-guard' = 'NOT_RUN'
    'healthy-ping'   = 'NOT_RUN'
    'hung-ping'      = 'NOT_RUN'
    'leak-slope'     = 'NOT_RUN'
    'clean-flat'     = 'NOT_RUN'
    'key-probe'      = 'NOT_RUN'
}

function Send-StubCommand {
    param([string] $Command, [string] $ExpectedPrefix, [int] $TimeoutMs = 2000)
    if (Test-Path -LiteralPath $ackFile) {
        if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
            Remove-FileDoItem -Path $ackFile -Permanent -IgnoreErrors
        } else {
            Remove-Item -LiteralPath $ackFile -Force -ErrorAction SilentlyContinue
        }
    }
    [System.IO.File]::WriteAllText($cmdFile, $Command)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        if (Test-Path -LiteralPath $ackFile) {
            try {
                $txt = [System.IO.File]::ReadAllText($ackFile)
                if ($txt.StartsWith($ExpectedPrefix)) { return $true }
            } catch { }
        }
        Start-Sleep -Milliseconds 5
    }
    return $false
}

try {
    # 1. Missing manifest guard refusal check (must exit 2).
    $missingCheck = Assert-AuditRecoveryManifest -ManifestPath (Join-Path $selftestDir 'nonexistent-manifest.json')
    if ($missingCheck.ok -or $missingCheck.exitCode -ne 2) {
        $checkStates['manifest-guard'] = 'FAIL'
        $failures.Add("Manifest guard failed to refuse missing manifest (ok=$($missingCheck.ok), exit=$($missingCheck.exitCode))")
    }
    else {
        $checkStates['manifest-guard'] = 'PASS'
    }

    # Start stub WinForms target process.
    $pwshExe = if (Get-Command Get-FileDoProcessPath -ErrorAction SilentlyContinue) {
        Get-FileDoProcessPath -ProcessId $PID
    } else {
        (Get-Process -Id $PID).Path
    }
    if (-not $pwshExe) { $pwshExe = 'pwsh' }
    $stubProc = Start-Process -FilePath $pwshExe -ArgumentList @(
        '-NoProfile', '-STA', '-File', $stubScriptPath,
        '-CmdFile', $cmdFile, '-AckFile', $ackFile, '-ReadyFile', $readyFile
    ) -WindowStyle Normal -PassThru

    $swReady = [System.Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path -LiteralPath $readyFile) -and $swReady.ElapsedMilliseconds -lt 5000) {
        if ($stubProc.HasExited) { throw "Stub exited prematurely with code $($stubProc.ExitCode)" }
        Start-Sleep -Milliseconds 15
    }
    if (-not (Test-Path -LiteralPath $readyFile)) {
        $cannotVerifyReasons.Add('Stub window did not signal ready within 5000 ms')
    }
    else {
        $stubPid = $stubProc.Id

        # 2. Healthy UI ping check.
        $healthyPing = Invoke-AuditUiPing -ProcessId $stubPid -Samples 6 -IntervalMs 5 -TimeoutMs 150
        if (-not $healthyPing.ok -or $healthyPing.hungCount -ne 0 -or $healthyPing.percentiles.p99 -gt 150) {
            $checkStates['healthy-ping'] = 'FAIL'
            $failures.Add("Healthy ping check failed: hung=$($healthyPing.hungCount), p99=$($healthyPing.percentiles.p99) ms")
        }
        else {
            $checkStates['healthy-ping'] = 'PASS'
        }

        # 3. Induced hang detection check.
        if (-not (Send-StubCommand -Command 'HANG:220' -ExpectedPrefix 'HANG_START')) {
            $checkStates['hung-ping'] = 'COULD_NOT_VERIFY'
            $cannotVerifyReasons.Add('Stub did not acknowledge HANG command')
        }
        else {
            Start-Sleep -Milliseconds 15
            $hangPing = Invoke-AuditUiPing -ProcessId $stubPid -Samples 2 -IntervalMs 5 -TimeoutMs 80
            if ($hangPing.hungCount -lt 1) {
                $checkStates['hung-ping'] = 'FAIL'
                $failures.Add("Hung ping check missed induced 220 ms UI stall (hungCount=$($hangPing.hungCount))")
            }
            else {
                $checkStates['hung-ping'] = 'PASS'
            }
            Start-Sleep -Milliseconds 210
        }

        # 4. Leak slope detection (30 cycles, 1 GDI + 1 kernel handle per cycle).
        $gdiSeries = [System.Collections.Generic.List[double]]::new()
        $hdlSeries = [System.Collections.Generic.List[double]]::new()
        for ($c = 0; $c -lt 30; $c++) {
            if (-not (Send-StubCommand -Command 'LEAK:1' -ExpectedPrefix 'LEAK_DONE')) {
                $checkStates['leak-slope'] = 'COULD_NOT_VERIFY'
                $cannotVerifyReasons.Add("Stub failed to acknowledge LEAK at cycle $c")
                break
            }
            $s = Get-AuditProcessSample -ProcessId $stubPid
            $gdiSeries.Add([double]$s.gdiObjects)
            $hdlSeries.Add([double]$s.handleCount)
        }
        if ($gdiSeries.Count -eq 30) {
            $gdiSlope = Get-AuditOlsSlope -Values $gdiSeries.ToArray() -FlatUpperTolerance 0.2 -MinSamples 30
            $hdlSlope = Get-AuditOlsSlope -Values $hdlSeries.ToArray() -FlatUpperTolerance 0.2 -MinSamples 30
            $leakFail = $false
            if ($gdiSlope.verdict -ne 'growing' -or $gdiSlope.ciLower95 -le 0.5) {
                $leakFail = $true
                $failures.Add("GDI leak check failed: verdict=$($gdiSlope.verdict), slope=$($gdiSlope.slope), ciLow=$($gdiSlope.ciLower95)")
            }
            if ($hdlSlope.verdict -ne 'growing' -or $hdlSlope.ciLower95 -le 0.5) {
                $leakFail = $true
                $failures.Add("Handle leak check failed: verdict=$($hdlSlope.verdict), slope=$($hdlSlope.slope), ciLow=$($hdlSlope.ciLower95)")
            }
            $checkStates['leak-slope'] = if ($leakFail) { 'FAIL' } else { 'PASS' }
        }

        # 5. Clean loop flat slope check (30 cycles, allocate + release).
        $cleanGdi = [System.Collections.Generic.List[double]]::new()
        $cleanHdl = [System.Collections.Generic.List[double]]::new()
        for ($c = 0; $c -lt 30; $c++) {
            if (-not (Send-StubCommand -Command 'CLEAN:2' -ExpectedPrefix 'CLEAN_DONE')) {
                $checkStates['clean-flat'] = 'COULD_NOT_VERIFY'
                $cannotVerifyReasons.Add("Stub failed to acknowledge CLEAN at cycle $c")
                break
            }
            $s = Get-AuditProcessSample -ProcessId $stubPid
            $cleanGdi.Add([double]$s.gdiObjects)
            $cleanHdl.Add([double]$s.handleCount)
        }
        if ($cleanGdi.Count -eq 30) {
            $cGdiSlope = Get-AuditOlsSlope -Values $cleanGdi.ToArray() -FlatUpperTolerance 0.2 -MinSamples 30
            $cHdlSlope = Get-AuditOlsSlope -Values $cleanHdl.ToArray() -FlatUpperTolerance 0.2 -MinSamples 30
            $cleanFail = $false
            if ($cGdiSlope.verdict -ne 'flat') {
                $cleanFail = $true
                $failures.Add("Clean GDI loop flagged non-flat: verdict=$($cGdiSlope.verdict), ciHigh=$($cGdiSlope.ciUpper95)")
            }
            if ($cHdlSlope.verdict -ne 'flat') {
                $cleanFail = $true
                $failures.Add("Clean handle loop flagged non-flat: verdict=$($cHdlSlope.verdict), ciHigh=$($cHdlSlope.ciUpper95)")
            }
            $checkStates['clean-flat'] = if ($cleanFail) { 'FAIL' } else { 'PASS' }
        }

        # 6. Key latency probe (SendInput + UIA observation).
        $keyProbe = Invoke-AuditKeyProbe -ProcessId $stubPid -ControlAutomationId 'ProbeBox' -KeyChar 'z' -TimeoutMs 500
        if (-not $keyProbe.interactiveForeground) {
            $checkStates['key-probe'] = 'COULD_NOT_VERIFY'
            $cannotVerifyReasons.Add("Key probe could not verify: $($keyProbe.reason)")
        }
        elseif (-not $keyProbe.ok -or $keyProbe.elapsedMs -le 0) {
            $checkStates['key-probe'] = 'FAIL'
            $failures.Add("Key probe failed: $($keyProbe.reason) (before='$($keyProbe.before)', after='$($keyProbe.after)')")
        }
        else {
            $checkStates['key-probe'] = 'PASS'
        }
    }
}
catch {
    $cannotVerifyReasons.Add(($_.Exception.Message -replace '\s+', ' '))
}
finally {
    if ($null -ne $stubProc -and -not $stubProc.HasExited) {
        try {
            [System.IO.File]::WriteAllText($cmdFile, 'QUIT')
            if (-not $stubProc.WaitForExit(1000)) { $stubProc.Kill($true); $stubProc.WaitForExit(1000) | Out-Null }
        } catch { }
    }
    if (Test-Path -LiteralPath $selftestDir) {
        if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
            Remove-FileDoItem -Path $selftestDir -Permanent -IgnoreErrors
        } else {
            Remove-Item -LiteralPath $selftestDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    $swTotal.Stop()
}

$elapsed = [Math]::Round($swTotal.Elapsed.TotalSeconds, 2)
$breakdown = ($checkStates.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' '
Write-Host "selftest-checks: $breakdown"
if ($cannotVerifyReasons.Count -gt 0 -and $failures.Count -eq 0) {
    Write-Host "dynamic-audit-bench-selftest: COULD NOT VERIFY ($($cannotVerifyReasons -join '; '); $elapsed s)"
    exit 2
}
if ($failures.Count -gt 0) {
    foreach ($f in $failures) { Write-Host "FAIL: $f" }
    Write-Host "dynamic-audit-bench-selftest: FAIL ($($failures.Count) failure(s); $elapsed s)"
    exit 1
}

Write-Host "dynamic-audit-bench-selftest: PASS (6/6 checks: manifest-guard, healthy-ping, hung-ping, leak-slope, clean-flat, key-probe; $elapsed s)"
exit 0
