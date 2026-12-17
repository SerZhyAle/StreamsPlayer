<#
.SYNOPSIS
  Proves a payload folder carries the console companion of the command line and that it is a console program with no desktop
  framework behind it.

.DESCRIPTION
  SP-0275 (APP-COMMANDS rule 9): StreamsPlayerCli.exe is the executable a caller that pipes runs, so it must be in every
  payload the player ships in - the portable folder, the installer's staging tree and the Store package are all made from
  one publish folder of the application project, which publishes the companion into it - and it must stay what it was
  built to be: a console program that references the platform-neutral core and nothing of the window toolkit. The evidence
  is read from the published files: the executable and its host files are there, its dependency file names no
  window-toolkit assembly and no application assembly, and its runtime configuration names no desktop framework.

  The check is on the folder, so one script serves build.ps1 -Deploy, publishing/msix/build-msix.ps1 and release.yml, like the
  pinned-natives check beside it. Exit 0 = PASS, 1 = FAIL (finding in the payload), 2 = COULD NOT VERIFY (missing
  payload folder or unexpected read failure). The last stdout line is `console-companion: PASS|FAIL|COULD NOT VERIFY (..)`.

.EXAMPLE
  pwsh -NoProfile -File ./scripts/Assert-ConsoleCompanion.ps1 -Folder dist/publish/win-x64/Release
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Folder
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

try {
    if (-not (Test-Path -LiteralPath $Folder -PathType Container)) {
        Write-Host "console-companion: COULD NOT VERIFY (payload folder $Folder is missing)"
        exit 2
    }

    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($name in 'StreamsPlayerCli.exe', 'StreamsPlayerCli.dll', 'StreamsPlayerCli.deps.json', 'StreamsPlayerCli.runtimeconfig.json') {
        if (-not (Test-Path -LiteralPath (Join-Path $Folder $name) -PathType Leaf)) {
            $problems.Add("expected: $name in $Folder | actual: missing (the application project publishes the console companion into its own publish folder)")
        }
    }

    if ((Test-Path -LiteralPath (Join-Path $Folder 'StreamsPlayerCli.deps.json') -PathType Leaf) -and
        (Test-Path -LiteralPath (Join-Path $Folder 'StreamsPlayerCli.runtimeconfig.json') -PathType Leaf)) {
        # A console program that names one of these is no longer the small companion SP-0275 describes.
        # IndexOf, not Contains(string, StringComparison): build.ps1 may run this under Windows PowerShell 5.1.
        $forbidden = 'PresentationFramework', 'PresentationCore', 'Microsoft.WindowsDesktop.App', 'System.Windows.Forms'
        $dependencies = Get-Content -LiteralPath (Join-Path $Folder 'StreamsPlayerCli.deps.json') -Raw
        $runtime = Get-Content -LiteralPath (Join-Path $Folder 'StreamsPlayerCli.runtimeconfig.json') -Raw
        foreach ($term in $forbidden) {
            if ($dependencies.IndexOf($term, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) { $problems.Add("expected: no $term in StreamsPlayerCli.deps.json | actual: found") }
            if ($runtime.IndexOf($term, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) { $problems.Add("expected: no $term in StreamsPlayerCli.runtimeconfig.json | actual: found") }
        }

        if ($dependencies -match '"StreamsPlayer\.dll"') { $problems.Add('expected: StreamsPlayerCli.deps.json names no application assembly (StreamsPlayer.dll) | actual: found') }
        if ($dependencies.IndexOf('StreamsPlayer.Core', [System.StringComparison]::Ordinal) -lt 0) { $problems.Add('expected: StreamsPlayerCli.deps.json references StreamsPlayer.Core | actual: absent') }
    }

    # Both executables are built from one command line and one stamp into one folder; a folder where they differ was not made by
    # one publish, and the companion's `version` would then disagree with the player's.
    $player = Join-Path $Folder 'StreamsPlayer.exe'
    $companion = Join-Path $Folder 'StreamsPlayerCli.exe'
    if ((Test-Path -LiteralPath $player -PathType Leaf) -and (Test-Path -LiteralPath $companion -PathType Leaf)) {
        $playerVersion = (Get-Item -LiteralPath $player).VersionInfo.ProductVersion
        $companionVersion = (Get-Item -LiteralPath $companion).VersionInfo.ProductVersion
        if ($playerVersion -ne $companionVersion) { $problems.Add("expected: StreamsPlayerCli.exe carries the version of StreamsPlayer.exe ($playerVersion) | actual: $companionVersion") }
    }

    if ($problems.Count -gt 0) {
        foreach ($problem in $problems) { Write-Host "console-companion: FAIL - $problem" }
        Write-Host "console-companion: FAIL ($($problems.Count) finding(s))"
        exit 1
    }

    Write-Host "console-companion: PASS (StreamsPlayerCli.exe in $Folder, core only)"
    exit 0
}
catch {
    $reason = $_.Exception.Message -replace '\s+', ' '
    Write-Host "console-companion: COULD NOT VERIFY ($reason)"
    exit 2
}
