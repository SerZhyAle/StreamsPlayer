<#
    SP-0092: builds the per-user setup executable locally, so it can be compiled and tested without
    cutting a release.

    This is the local twin of the "Build installer" step in .github/workflows/release.yml. Both compile
    publishing/installer/StreamsPlayer.iss against a staging tree; neither one releases anything. This script never
    tags, uploads, or publishes.

    Usage:
        ./tools/build-installer.ps1
            Publish a self-contained win-x64 tree into dist/installer-stage, then compile it.

        ./tools/build-installer.ps1 -SourceDir <path>
            Compile an existing staging tree - for example the release workflow's stage/StreamsPlayer.

        ./tools/build-installer.ps1 -Version 26.0820.1828
            Override the version. Default: the stamp in Directory.Build.props.

    The publish here is the whole self-contained folder. LibVLCSharp resolves its natives from
    libvlc\win-x64\ beside the executable, and no publish embeds them; every playback path runs on
    them. Since SP-0119 a copy without them starts but plays nothing. The installer exists precisely
    to deliver the whole tree.

    Requires Inno Setup 6 (ISCC.exe). It is not part of the .NET toolchain and is not installed by
    build.ps1; the script names the download if it is missing.
#>

[CmdletBinding()]
param(
    # The release version to stamp. Defaults to the stamp in Directory.Build.props.
    [string] $Version,
    # An already-published staging tree to package. Defaults to one this script publishes itself.
    [string] $SourceDir,
    # Where to write the installer. Defaults to dist/installer.
    [string] $OutputDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts/FileDoCli.ps1')
$script = Join-Path $root 'publishing/installer/StreamsPlayer.iss'

if (-not (Test-Path -LiteralPath $script)) {
    throw "Installer script not found: $script"
}

if (-not $Version) {
    $propsPath = Join-Path $root 'Directory.Build.props'
    $props = [xml](Get-Content -LiteralPath $propsPath -Raw)
    $Version = $props.SelectSingleNode('/Project/PropertyGroup/Version')?.InnerText
    if (-not $Version) { throw "Could not read <Version> from $propsPath." }
    Write-Host "Version not supplied; using the Directory.Build.props stamp: $Version"
}

if ($Version -notmatch '^\d{2}\.\d{4}\.\d{4}$') {
    throw "Version '$Version' must use the house stamp YY.MMDD.HHmm."
}

if (-not $OutputDir) { $OutputDir = Join-Path $root 'dist/installer' }
New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

# ---- the compiler, located before anything expensive -------------------------------------------
# Looked up first on purpose: publishing a self-contained tree takes minutes, and discovering the
# missing compiler afterwards would waste all of it.

# The per-user location is listed first and is not an afterthought: `winget install
# JRSoftware.InnoSetup` installs without elevation by default and lands in %LOCALAPPDATA%\Programs,
# not in either Program Files. Checking only the machine-wide paths reports "not installed" to someone
# who just installed it.
$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs/Inno Setup 6/ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6/ISCC.exe')
)
$iscc = $isccCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1

if (-not $iscc) {
    $looked = ($isccCandidates | ForEach-Object { "  $_" }) -join [Environment]::NewLine
    throw @"
ISCC.exe (Inno Setup 6) was not found.

Looked in:
$looked

Install it from https://jrsoftware.org/isdl.php - or with: winget install JRSoftware.InnoSetup
"@
}

Write-Host "Inno Setup: $iscc"

# ---- the staging tree -------------------------------------------------------------------------

if ($SourceDir) {
    if (-not (Test-Path -LiteralPath $SourceDir)) { throw "SourceDir does not exist: $SourceDir" }
    Write-Host "Packaging the supplied staging tree: $SourceDir"
} else {
    $SourceDir = Join-Path $root 'dist/installer-stage'
    if (Test-Path -LiteralPath $SourceDir) { Remove-FileDoItem -Path $SourceDir -Permanent }
    New-Item -ItemType Directory -Path $SourceDir -Force | Out-Null

    Write-Host "Publishing a self-contained win-x64 tree into $SourceDir .."
    $appProject = Join-Path $root 'src/StreamsPlayer.App/StreamsPlayer.App.csproj'
    & dotnet publish $appProject `
        -c Release -r win-x64 --self-contained true `
        "-p:Version=$Version" "-p:AssemblyVersion=$Version" `
        "-p:FileVersion=$Version" "-p:InformationalVersion=$Version" `
        -o $SourceDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)." }

    # The release workflow copies these three beside the publish; the installer must carry the same set,
    # and THIRD-PARTY-NOTICES.txt is required inside every distributed package.
    foreach ($file in @('README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.txt')) {
        Copy-FileDoItem -Source (Join-Path $root $file) -Destination $SourceDir -Replace -Permanent
    }
}

$notices = Join-Path $SourceDir 'THIRD-PARTY-NOTICES.txt'
if (-not (Test-Path -LiteralPath $notices)) {
    throw "THIRD-PARTY-NOTICES.txt is missing from the staging tree. Every distributed package must carry it."
}

# SP-0156 (T-10): the same pinned-natives evidence the local build, the MSIX packager and the release
# workflow apply - the native tree present and byte-identical to the pinned package, not merely present.
Write-Host "Asserting the pinned natives in $SourceDir .."
& (Join-Path $root 'scripts/Assert-PinnedNatives.ps1') -Folder $SourceDir -ProjectPath (Join-Path $root 'src/StreamsPlayer.App/StreamsPlayer.App.csproj')
if ($LASTEXITCODE -ne 0) { throw "Assert-PinnedNatives failed for $SourceDir (exit $LASTEXITCODE)." }

# SP-0275: the installer's recursive [Files] line carries whatever the staging tree holds, so the console companion
# (published beside the player by the application project) is installed too; prove it is there and still a console program.
Write-Host "Asserting the console companion in $SourceDir .."
& (Join-Path $root 'scripts/Assert-ConsoleCompanion.ps1') -Folder $SourceDir
if ($LASTEXITCODE -ne 0) { throw "Assert-ConsoleCompanion failed for $SourceDir (exit $LASTEXITCODE)." }

# ---- compile ----------------------------------------------------------------------------------

$sourceAbs = (Resolve-Path -LiteralPath $SourceDir).Path
$outputAbs = (Resolve-Path -LiteralPath $OutputDir).Path

Write-Host "Compiling $script .."
# STRWIN-0436: the install record carries the command set version; docs/cli-commands.json is its one source.
$cliVersion = (Get-Content -LiteralPath (Join-Path $PSScriptRoot "..\docs\cli-commands.json") -Raw | ConvertFrom-Json).cliVersion
if (-not $cliVersion) { throw "Could not read cliVersion from docs/cli-commands.json." }
& $iscc "/DVersion=$Version" "/DCliVersion=$cliVersion" "/DSourceDir=$sourceAbs" "/O$outputAbs" $script
if ($LASTEXITCODE -ne 0) { throw "ISCC failed (exit $LASTEXITCODE)." }

$expected = Join-Path $outputAbs "StreamsPlayer-$Version-windows-x64-setup.exe"
if (-not (Test-Path -LiteralPath $expected)) {
    throw "ISCC reported success but the installer is not at $expected. Check OutputBaseFilename in the script."
}

$size = (Get-Item -LiteralPath $expected).Length
$hash = Get-FileDoSha256 -Path $expected -Upper
Write-Host ""
Write-Host "Installer: $expected"
Write-Host ("Size:      {0:N0} bytes ({1:N1} MB)" -f $size, ($size / 1MB))
Write-Host "SHA256:    $hash"
Write-Host ""
# STRWIN-0377: local installer builds run from any tree (dirty, untagged) and default to the props stamp,
# so they are test builds and must never be recorded as release builds.
& (Join-Path $root 'scripts/Invoke-ReleaseLedger.ps1') -Verb build -Package 'app' -Kind 'test' -Flavor 'installer' -Version $Version -Artifact $expected -BestEffort
Write-Host "This built an installer. It released nothing."
