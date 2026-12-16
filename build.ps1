[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [switch] $Run,
    [switch] $Test,
    [switch] $Clean,
    [switch] $Publish,
    [switch] $Deploy = $true,
    [switch] $NoRestore,

    [ValidateSet('win-x64', 'win-arm64')]
    [string] $Runtime = 'win-x64',

    [string] $OutputPath = '',

    [string] $DriveClientFile = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\FileDoCli.ps1')

$solutionPath = Join-Path $PSScriptRoot 'StreamsPlayer.sln'
$appProjectPath = Join-Path $PSScriptRoot 'src\StreamsPlayer.App\StreamsPlayer.App.csproj'
# SP-0133: these folders are shared with other tools - FastMediaSorter LITE keeps its own LibVLCSharp.dll and
# libvlc\ tree in their roots - so StreamsPlayer is installed into a StreamsPlayer\ folder of its own under each
# and never writes to the shared root. Before SP-0133 only a single-file StreamsPlayer.exe was copied into the
# root, where it ran on whatever libvlc\ the other tool had left there instead of the version this repo pins.
$localDeployRoots = @(
    'C:\GD\i',
    'C:\GD\tc\SZA\_APP'
)
$localDeployFolderName = 'StreamsPlayer'

if ($Deploy) {
    if ($PSBoundParameters.ContainsKey('Configuration') -and $Configuration -ne 'Release') {
        throw 'Local deployment supports only the Release configuration.'
    }
    if ($Runtime -ne 'win-x64') {
        throw 'Local deployment supports only win-x64 to avoid replacing the desktop build with an incompatible executable.'
    }

    $Configuration = 'Release'
}

# PACKAGE-VERSIONING rules 1 and 6 (dev/contracts/PACKAGE-VERSIONING.md): one instant per invocation, read once from
# the build machine's local clock, passed on the command line to every dotnet call below - so a local build shows when
# it was made. Directory.Build.props is never written here: its value stays the release sentinel that a release's
# hand-set stamp (scripts/release.ps1) or release.yml's tag replaces. A stamp from here is never a release version.
$buildStamp = (Get-Date).ToString('yy.MMdd.HHmm', [Globalization.CultureInfo]::InvariantCulture)
$versionArgs = @(
    "-p:Version=$buildStamp",
    "-p:AssemblyVersion=$buildStamp",
    "-p:FileVersion=$buildStamp",
    "-p:InformationalVersion=$buildStamp"
)

function Invoke-DotNet {
    param(
        [Parameter(Mandatory)]
        [string[]] $Arguments
    )

    Write-Host "dotnet $($Arguments -join ' ')" -ForegroundColor Cyan
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet exited with code $LASTEXITCODE."
    }
}

# SP-0133/SP-0156: the pin check has one home, scripts/Assert-PinnedNatives.ps1 - the same check the
# release workflow, the installer builder and the MSIX packager apply to what they ship.
function Assert-PinnedNatives {
    param(
        [Parameter(Mandatory)] [string] $Folder,
        [Parameter(Mandatory)] [string] $ProjectPath
    )

    & (Join-Path $PSScriptRoot 'scripts\Assert-PinnedNatives.ps1') -Folder $Folder -ProjectPath $ProjectPath
    if ($LASTEXITCODE -ne 0) { throw "Assert-PinnedNatives failed for $Folder (exit $LASTEXITCODE)." }
}

# SP-0275: the console companion of the command line ships in the same folder; one check, one home, applied by the
# release workflow and the MSIX packager as well.
function Assert-ConsoleCompanion {
    param([Parameter(Mandatory)] [string] $Folder)

    & (Join-Path $PSScriptRoot 'scripts\Assert-ConsoleCompanion.ps1') -Folder $Folder
    if ($LASTEXITCODE -ne 0) { throw "Assert-ConsoleCompanion failed for $Folder (exit $LASTEXITCODE)." }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET SDK not found. Install the .NET 10 SDK and try again.'
}

Push-Location $PSScriptRoot
$previousDriveClientId = [Environment]::GetEnvironmentVariable('SP_DRIVE_CLIENT_ID', 'Process')
$previousDriveClientSecret = [Environment]::GetEnvironmentVariable('SP_DRIVE_CLIENT_SECRET', 'Process')
try {
    if ([string]::IsNullOrWhiteSpace($previousDriveClientId)) {
        if (-not $DriveClientFile) {
            $DriveClientFile = if ($env:SP_DRIVE_CLIENT_JSON) { $env:SP_DRIVE_CLIENT_JSON }
                else { Join-Path ([Environment]::GetFolderPath('UserProfile')) '.fms-secrets/google-oauth/streamsplayer-desktop.json' }
        }
        if (Test-Path -LiteralPath $DriveClientFile -PathType Leaf) {
            try {
                $driveClient = Get-Content -LiteralPath $DriveClientFile -Raw | ConvertFrom-Json
                if ([string]::IsNullOrWhiteSpace($driveClient.installed.client_id)) { throw 'Missing desktop client.' }
                $env:SP_DRIVE_CLIENT_ID = $driveClient.installed.client_id
                $env:SP_DRIVE_CLIENT_SECRET = $driveClient.installed.client_secret
                Write-Host 'Google Drive OAuth: configured from the local desktop-client file.'
            }
            catch { throw 'Could not read the Google Desktop OAuth client file. Its contents were not logged.' }
        }
        elseif ($PSBoundParameters.ContainsKey('DriveClientFile') -or $env:SP_DRIVE_CLIENT_JSON) {
            throw 'The Google Desktop OAuth client file does not exist.'
        }
    }
    $sdkVersion = (& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not determine the .NET SDK version.'
    }

    $sdkMajor = [int]($sdkVersion.Split('.')[0])
    if ($sdkMajor -lt 10) {
        throw ".NET 10 SDK or newer is required. Found version: $sdkVersion."
    }

    Write-Host "StreamsPlayer - .NET SDK $sdkVersion, configuration $Configuration, stamp $buildStamp" -ForegroundColor Green

    if ($Clean) {
        Invoke-DotNet @('clean', $solutionPath, '--configuration', $Configuration)
    }

    # The everyday build is the application the owner runs or deploys; the test projects are large and are
    # compiled only for -Test, where they also execute. Building the whole solution here cost minutes of
    # test compilation that no default path consumed - scripts/check.ps1 restores and builds the full
    # solution itself, so the release gate loses nothing.
    $buildTargetPath = if ($Test) { $solutionPath } else { $appProjectPath }

    if (-not $NoRestore) {
        Invoke-DotNet @('restore', $buildTargetPath)
    }

    Invoke-DotNet (@(
        'build',
        $buildTargetPath,
        '--configuration', $Configuration,
        '--no-restore'
    ) + $versionArgs)

    if ($Test) {
        & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'scripts/test.ps1') -Configuration $Configuration -NoBuild
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    if ($Publish) {
        if ([string]::IsNullOrWhiteSpace($OutputPath)) {
            $OutputPath = Join-Path $PSScriptRoot "dist\publish\$Runtime\$Configuration"
        }

        if (-not $NoRestore) {
            Invoke-DotNet @(
                'restore',
                $appProjectPath,
                '--runtime', $Runtime
            )
        }

        Invoke-DotNet (@(
            'publish',
            $appProjectPath,
            '--configuration', $Configuration,
            '--runtime', $Runtime,
            '--self-contained', 'false',
            '--output', $OutputPath,
            '--no-restore'
        ) + $versionArgs)
        Write-Host "Publish output: $OutputPath" -ForegroundColor Green
    }

    if ($Deploy) {
        # SP-0133: the local install is the release's payload - the same self-contained folder publish that
        # release.yml ships, the native LibVLC tree included - mirrored into a folder of its own. A single-file
        # executable carries no libvlc\ (the natives are content files, not bundled), so it ran on whatever
        # native tree the target folder happened to hold; in a clean one it died at startup until SP-0119, and
        # still plays nothing there.
        $localOutputPath = Join-Path $PSScriptRoot "dist\local\$Runtime"
        $deployTargets = @($localDeployRoots | ForEach-Object { Join-Path $_ $localDeployFolderName })
        $legacyExePaths = @($localDeployRoots | ForEach-Object { Join-Path $_ 'StreamsPlayer.exe' })

        # Only the copies this deploy replaces are closed: one running from the publish folder, from a target
        # folder, or from a pre-SP-0133 root executable this deploy removes. Any other StreamsPlayer is left alone.
        $replacedFolders = @($localOutputPath) + $deployTargets
        foreach ($process in @(Get-Process -Name 'StreamsPlayer' -ErrorAction SilentlyContinue)) {
            $processPath = try { $process.Path } catch { $null }
            if (-not $processPath) { continue }
            $insideReplaced = @($replacedFolders | Where-Object {
                $processPath.StartsWith($_.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)
            }).Count -gt 0
            if ($insideReplaced -or $legacyExePaths -contains $processPath) {
                Write-Host "Stopping local StreamsPlayer: $processPath" -ForegroundColor Cyan
                Stop-Process -Id $process.Id -Force
                $process.WaitForExit(5000) | Out-Null
            }
        }

        if (-not $NoRestore) {
            Invoke-DotNet @(
                'restore',
                $appProjectPath,
                '--runtime', $Runtime
            )
        }

        # Emptied first, so nothing an earlier publish left behind can be mirrored out.
        if (Test-Path -LiteralPath $localOutputPath) { Remove-FileDoItem -Path $localOutputPath -Permanent }
        # The release.yml publish, with this invocation's local-clock stamp in place of the tag's version.
        Invoke-DotNet (@(
            'publish',
            $appProjectPath,
            '--configuration', 'Release',
            '--runtime', $Runtime,
            '--self-contained', 'true',
            '--output', $localOutputPath,
            '--no-restore'
        ) + $versionArgs)

        $localExePath = Join-Path $localOutputPath 'StreamsPlayer.exe'
        if (-not (Test-Path -LiteralPath $localExePath -PathType Leaf)) {
            throw "Published executable was not created: $localExePath"
        }
        Assert-PinnedNatives -Folder $localOutputPath -ProjectPath $appProjectPath
        Assert-ConsoleCompanion -Folder $localOutputPath

        foreach ($target in $deployTargets) {
            # /MIR deletes whatever the source lacks, so it is only ever pointed at a folder of our own name.
            if ((Split-Path $target -Leaf) -ne $localDeployFolderName) { throw "Refusing to mirror into $target." }
            New-Item -ItemType Directory -Path $target -Force | Out-Null
            & robocopy $localOutputPath $target /MIR /R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
            if ($LASTEXITCODE -ge 8) { throw "robocopy failed (exit $LASTEXITCODE) mirroring into $target." }
            $global:LASTEXITCODE = 0 # robocopy's 1-7 are success codes; do not let one become this script's exit code
            Assert-PinnedNatives -Folder $target -ProjectPath $appProjectPath
            Assert-ConsoleCompanion -Folder $target
            Write-Host "Local build deployed: $(Join-Path $target 'StreamsPlayer.exe')" -ForegroundColor Green
        }

        # The owner's decision (SP-0133): the pre-SP-0133 root executable is removed rather than left to run on
        # the other tool's natives. Only that one file - nothing else in the shared root is ours.
        foreach ($legacy in $legacyExePaths) {
            if (Test-Path -LiteralPath $legacy -PathType Leaf) {
                Remove-FileDoItem -Path $legacy -Permanent
                Write-Host "Removed the old single-file copy: $legacy (shortcuts to it must point into $localDeployFolderName\)" -ForegroundColor Yellow
            }
        }
    }

    # RELEASE-LEDGER rule 4: record the last local/test/debug build without ever failing the build on a ledger error.
    $ledgerKind = if ($Test) { 'test' } elseif ($Configuration -eq 'Debug') { 'debug' } else { 'test' }
    $ledgerArgs = @{
        Verb       = 'build'
        Package    = 'app'
        Kind       = $ledgerKind
        Flavor     = $Runtime
        Version    = $buildStamp
        BestEffort = $true
    }
    if ($Deploy) { $ledgerArgs['Artifact'] = Join-Path $localOutputPath 'StreamsPlayer.exe' }
    elseif ($Publish) { $ledgerArgs['Artifact'] = Join-Path $OutputPath 'StreamsPlayer.exe' }
    & (Join-Path $PSScriptRoot 'scripts/Invoke-ReleaseLedger.ps1') @ledgerArgs

    if ($Run) {
        Write-Host 'Launching StreamsPlayer...' -ForegroundColor Green
        # Interactive launch: the app's own exit code must not be treated as a build failure.
        # LibVLC native teardown can return a non-zero code on a normal close; surface it, do not throw.
        $runArgs = @(
            'run',
            '--project', $appProjectPath,
            '--configuration', $Configuration,
            '--no-build',
            '--no-restore'
        )
        Write-Host "dotnet $($runArgs -join ' ')" -ForegroundColor Cyan
        & dotnet @runArgs
        $appExitCode = $LASTEXITCODE
        if ($appExitCode -ne 0) {
            Write-Host "StreamsPlayer exited with code $appExitCode (usually a native LibVLC teardown, not a build failure)." -ForegroundColor Yellow
        }
        exit $appExitCode
    }
}
finally {
    [Environment]::SetEnvironmentVariable('SP_DRIVE_CLIENT_ID', $previousDriveClientId, 'Process')
    [Environment]::SetEnvironmentVariable('SP_DRIVE_CLIENT_SECRET', $previousDriveClientSecret, 'Process')
    Pop-Location
}
