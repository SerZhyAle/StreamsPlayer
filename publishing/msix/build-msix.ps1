#requires -Version 7.0
<#
.SYNOPSIS
  Build a Store-ready full-trust MSIX for StreamsPlayer.

.DESCRIPTION
  Publishes the WPF app self-contained for win-x64, copies the product logos,
  fills AppxManifest.xml and packs the resulting application. Use -SelfSign
  only for local testing; Partner Center packages must remain unsigned.

  SP-0190: the packed archive is read back and judged by publishing/msix/Assert-MsixPackage.ps1 against the reserved
  identity, the version derived from the tag, the absence of a signature on the upload and the presence of
  THIRD-PARTY-NOTICES.txt (WINDOWS-STORE rules 1-4). The build ends in that verdict, and a package that
  fails it is deleted rather than left where it could be uploaded. The self-signed test build writes
  StreamsPlayer-<version>-windows-x64-selfsigned.msix, so it never overwrites or poses as the upload.

  SP-0156: the package is built only from a clean working tree whose HEAD is
  exactly at a vYY.MMDD.HHmm tag, and the version comes from that tag - the
  script refuses a dirty tree and refuses a HEAD off the tag, because the
  Store once shipped a version no tag carries (26.0806.2225).

  S1-3: the Google Drive OAuth client is embedded at publish time, the way build.ps1 does it - process
  SP_DRIVE_CLIENT_ID / SP_DRIVE_CLIENT_SECRET first, otherwise the Desktop client JSON from
  ~/.fms-secrets/google-oauth/streamsplayer-desktop.json, -DriveClientFile or SP_DRIVE_CLIENT_JSON. The values
  live in the process environment only for the publish and are never printed. The published StreamsPlayer.dll
  is then read back; a build that carries no client fails unless -AllowNoDriveClient is passed (local test
  packages only - the Store package must offer Google sign-in).

  STRWIN-0342: the publish passes -p:StoreBuild=true (REMOTE-CONTROL rule 28): the package carries every command but
  the terminal one, and the read-back below refuses a package that names it (case R19).

  The package declares one Application unless -Companion is passed: the console companion's Application and its alias
  StreamsPlayerCli.exe (SP-0275) are left out of the manifest, because Partner Center refuses a hidden second
  Application from an account without the HeadlessAppBypass waiver (publishing/msix/MsixManifest.ps1, publishing/msix/README.md). The file
  StreamsPlayerCli.exe still sits in the package folder - the publish is the one the zip and the installer ship - but
  no alias puts it on the PATH.
#>
# SP-0261: the PERMANENT reserved Partner Center identity (Store ID 9NBTD5SXB8TB) is read from publishing/msix/identity.json,
# not kept here as parameter defaults; a run that finds no such file stops before it builds. Every Store update
# must ship the file's exact three values (IdentityName, Publisher, PublisherDisplayName). See publishing/msix/README.md.
[CmdletBinding()]
param(
    # Overrides of the identity file's values, for a one-off package under another identity (-TestIdentity).
    [string] $IdentityName,
    [string] $Publisher,
    [string] $PublisherDisplayName,
    [switch] $SelfSign,
    # A one-off package under another identity. The read-back then judges against the three values passed
    # here and says the package is not Store-valid; without this switch the reserved identity is the only one
    # accepted.
    [switch] $TestIdentity,
    # S1-3: the Desktop OAuth client JSON; the same fallbacks as build.ps1 apply when it is not given.
    [string] $DriveClientFile = '',
    # S1-3: accept a package that carries no Google Drive client. For local test packages, never the Store upload.
    [switch] $AllowNoDriveClient,
    # Declare the console companion's Application and its alias StreamsPlayerCli.exe. Only for an account that holds
    # the HeadlessAppBypass waiver: without it Partner Center refuses the package.
    [switch] $Companion
)

$ErrorActionPreference = 'Stop'
$msix = $PSScriptRoot
$root = Split-Path (Split-Path $msix -Parent) -Parent
# SP-0261: first thing, before the tree is judged and before anything is published - no identity file, no build.
. (Join-Path $msix 'MsixIdentity.ps1')
$identity = Read-MsixIdentity -Path (Join-Path $msix 'identity.json')
foreach ($field in 'IdentityName', 'Publisher', 'PublisherDisplayName') {
    if (-not $PSBoundParameters.ContainsKey($field)) { Set-Variable -Name $field -Value $identity.$field }
}
. (Join-Path $root 'scripts/FileDoCli.ps1')
$stage = Join-Path $msix 'stage'
$dist = Join-Path $msix 'dist'
# SP-0133: the package is built from a publish folder of its own, emptied first. It used to publish into the
# shared bin\Release\<tfm>\win-x64\publish folder, which no publish ever cleans, and then pack whichever such
# folder sorted newest - so a file dropped by an earlier build, or a folder left by an older target framework,
# could ship to the Store.
$publish = Join-Path $root 'dist\msix-publish'

function Find-SdkTool([string] $Name) {
    # Enumerate versioned SDK bin dirs and probe <version>\x64\<tool>. A single
    # Get-ChildItem '...\bin\*\x64' -Filter matches nothing (mid-path wildcard + -Filter),
    # so resolve the version directories explicitly, newest first.
    $roots = @("${env:ProgramFiles(x86)}\Windows Kits\10\bin", "$env:ProgramFiles\Windows Kits\10\bin")
    foreach ($sdkRoot in $roots) {
        if (-not (Test-Path $sdkRoot)) { continue }
        $tool = Get-FileDoSubdirectories -Path $sdkRoot |
            Where-Object { $_.Name -match '^\d+\.\d+' } |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName "x64\$Name" } |
            Where-Object { Test-Path $_ } |
            Select-Object -First 1
        if ($tool) { return $tool }
    }
    throw "$Name was not found. Install the Windows SDK: winget install Microsoft.WindowsSDK"
}

# SP-0156 (T-03): the version comes from the version tag at HEAD, never from the clock and never from a
# hand-typed value, and the tree is packed only when it is exactly that tag - the Store has already
# shipped a version no tag carries (26.0806.2225). The checklist builds the package after the tag exists
# locally and before it is pushed.
Push-Location $root
try {
    # Exclude dev/releases so a self-signed build (checklist step 6) updating builds.json/RELEASES.md does not block
    # the unsigned Store build (checklist step 10) on the same tagged commit; dev/releases is never packed into the MSIX.
    $dirty = git status --porcelain -- ':(exclude)dev/releases'
    if ($LASTEXITCODE -ne 0) { throw 'git status failed.' }
    if ($dirty) {
        throw "The working tree is not clean - the package would pack edits no commit carries. Build the Store package from a clean checkout at the version tag: git worktree add <dir> v<version> (publishing/msix/README.md)."
    }
    $tag = git describe --exact-match --tags HEAD 2>$null
    if ($LASTEXITCODE -ne 0 -or $tag -cnotmatch '^v\d{2}\.\d{4}\.\d{4}$') {
        throw "HEAD is not exactly at a vYY.MMDD.HHmm tag ($((git describe --tags --always HEAD))). The Store package takes its version from the tag; tag this commit first (the checklist tags before the package is built and before the tag is pushed)."
    }
}
finally { Pop-Location }
# SP-0247: the derivation and the MSIX remap below are the ones release.yml uses, held to fixed instants by
# scripts/Test-ReleaseVersion.ps1.
. (Join-Path $root 'scripts/ReleaseVersion.ps1')
$appVersion = ConvertFrom-ReleaseTag -Tag $tag
# SP-0184 (S1-6): the tag alone does not say the code was audited. The same gate release.yml runs must accept the
# committed audit verdict of this exact version before a package is packed from it; it fails when it does not.
& (Join-Path $root 'scripts/Assert-AuditVerdict.ps1') -Version $appVersion -Root $root
if ($LASTEXITCODE -ne 0) { throw "Assert-AuditVerdict failed for $appVersion (exit $LASTEXITCODE)." }
# SP-0212 (L4): the Store package is gated on the playback smoke verdict as well, through the same
# script release.yml runs - the check used to live only inline in that workflow, so a package built
# locally could come from a version the smoke gate never judged.
& (Join-Path $root 'scripts/Assert-SmokeVerdict.ps1') -Version $appVersion -Root $root
if ($LASTEXITCODE -ne 0) { throw "Assert-SmokeVerdict failed for $appVersion (exit $LASTEXITCODE)." }
$msixVersion = ConvertTo-MsixVersion -Version $appVersion

$makeappx = Find-SdkTool 'makeappx.exe'
if ($SelfSign) { $signtool = Find-SdkTool 'signtool.exe' }

if (Test-Path -LiteralPath $publish) { Remove-FileDoItem -Path $publish -Permanent }
# S1-3: the Google Drive OAuth client reaches the assembly only through these two process variables (the project
# embeds them as AssemblyMetadata), and only build.ps1 and release.yml used to supply them - so a Store package built
# from a plain shell carried no Google sign-in. The load below mirrors build.ps1; the previous values come back in
# the finally, and nothing here prints a value.
$previousDriveClientId = [Environment]::GetEnvironmentVariable('SP_DRIVE_CLIENT_ID', 'Process')
$previousDriveClientSecret = [Environment]::GetEnvironmentVariable('SP_DRIVE_CLIENT_SECRET', 'Process')
Push-Location $root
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
    # STRWIN-0342, REMOTE-CONTROL rule 28: every package this script makes - the upload and the self-signed test one - is
    # the Store build, without the terminal verb. publishing/msix/Assert-MsixPackage.ps1 reads the packed file back for it (R19).
    dotnet publish .\src\StreamsPlayer.App\StreamsPlayer.App.csproj -c Release -r win-x64 --self-contained true --nologo `
        -o $publish -p:StoreBuild=true `
        -p:Version=$appVersion -p:AssemblyVersion=$appVersion -p:FileVersion=$appVersion -p:InformationalVersion=$appVersion
    if ($LASTEXITCODE -ne 0) { throw "Publish failed (exit $LASTEXITCODE)." }
}
finally {
    [Environment]::SetEnvironmentVariable('SP_DRIVE_CLIENT_ID', $previousDriveClientId, 'Process')
    [Environment]::SetEnvironmentVariable('SP_DRIVE_CLIENT_SECRET', $previousDriveClientSecret, 'Process')
    Pop-Location
}
if (-not (Test-Path -LiteralPath (Join-Path $publish 'StreamsPlayer.exe'))) { throw "Published StreamsPlayer.exe not found in $publish." }

# S1-3: read the embedded client back out of the published assembly. AssemblyMetadata("SP_DRIVE_CLIENT_ID", <value>) is stored
# as a UTF-8 custom-attribute blob, so its key is plain ASCII bytes in the file; the same name used as a code string
# literal (DriveSourceService reads it) lives in the UTF-16 user-string heap, which an ASCII search cannot match - the
# search therefore finds the embedded metadata and nothing else. Latin1 maps every byte to one char, so the search is a
# byte search.
$publishedAssembly = Join-Path $publish 'StreamsPlayer.dll'
if (-not (Test-Path -LiteralPath $publishedAssembly -PathType Leaf)) { throw "Published StreamsPlayer.dll not found in $publish." }
$assemblyText = [System.Text.Encoding]::Latin1.GetString([System.IO.File]::ReadAllBytes($publishedAssembly))
# SP-0263 (S1-1): MSBuild embeds each of the two keys only when its value is non-empty, so a client id with an empty
# secret publishes cleanly and Google sign-in then fails at the token exchange. Both keys have to be present.
$hasDriveClientId = $assemblyText.Contains('SP_DRIVE_CLIENT_ID', [System.StringComparison]::Ordinal)
$hasDriveClientSecret = $assemblyText.Contains('SP_DRIVE_CLIENT_SECRET', [System.StringComparison]::Ordinal)
if (-not ($hasDriveClientId -and $hasDriveClientSecret)) {
    if ($AllowNoDriveClient) {
        Write-Warning 'The published StreamsPlayer.dll carries no Google Drive OAuth client - Google sign-in is unavailable in this package (-AllowNoDriveClient). Never upload it.'
    }
    else {
        throw 'The published StreamsPlayer.dll carries no Google Drive OAuth client, so the package would ship with Google sign-in unavailable. Set SP_DRIVE_CLIENT_ID and SP_DRIVE_CLIENT_SECRET, or pass -DriveClientFile (default ~/.fms-secrets/google-oauth/streamsplayer-desktop.json); -AllowNoDriveClient accepts a local test package without one.'
    }
}

# SP-0156 (T-10): the Store package carries the same pinned-natives evidence as every other channel -
# the native tree present and byte-identical to the package the project pins, not merely present.
& (Join-Path $root 'scripts/Assert-PinnedNatives.ps1') -Folder $publish -ProjectPath (Join-Path $root 'src/StreamsPlayer.App/StreamsPlayer.App.csproj')
if ($LASTEXITCODE -ne 0) { throw "Assert-PinnedNatives failed for $publish (exit $LASTEXITCODE)." }

# SP-0275: the application project publishes the console companion into this folder, so the package carries the file with
# or without -Companion; it is still a console program with no window toolkit behind it. With -Companion the manifest's
# second alias runs it.
& (Join-Path $root 'scripts/Assert-ConsoleCompanion.ps1') -Folder $publish
if ($LASTEXITCODE -ne 0) { throw "Assert-ConsoleCompanion failed for $publish (exit $LASTEXITCODE)." }

# SP-0157: the stage is overlaid below, so whatever survives this removal is packed. A locked file from an earlier
# stage fails the build here rather than riding into the Store package.
if (Test-Path -LiteralPath $stage) {
    try { Remove-FileDoItem -Path $stage -Permanent }
    catch { throw "Cannot empty the stage folder $stage - a leftover would be packed: $($_.Exception.Message)" }
    if (Test-Path -LiteralPath $stage) { throw "Cannot empty the stage folder $stage - it still exists after removal." }
}
New-Item -ItemType Directory -Path (Join-Path $stage 'Assets'), $dist -Force | Out-Null
Copy-FileDoItem -Source $publish -Destination $stage -Replace -Permanent
Copy-FileDoItem -Source (Join-Path $root 'LICENSE') -Destination (Join-Path $stage 'LICENSE.txt') -Replace -Permanent
Copy-FileDoItem -Source (Join-Path $root 'THIRD-PARTY-NOTICES.txt') -Destination (Join-Path $stage 'THIRD-PARTY-NOTICES.txt') -Replace -Permanent
$logoSource = Join-Path $root 'assets\msix'
foreach ($logo in 'Square44x44Logo.png', 'Square71x71Logo.png', 'Square150x150Logo.png', 'StoreLogo.png') {
    $source = Join-Path $logoSource $logo
    if (-not (Test-Path $source)) { throw "Product logo not found: $source" }
    Copy-FileDoItem -Source $source -Destination (Join-Path $stage "Assets\$logo") -Replace -Permanent
}

. (Join-Path $root 'tools/InterfaceLanguages.ps1')
$languageResources = (Get-InterfaceLanguages -Configuration Release | ForEach-Object {
    '<Resource Language="' + $_.ListingCode + '" />'
}) -join ''
# Dot-sourced here, not at the top: a run with no identity file must stop before it needs anything else.
. (Join-Path $msix 'MsixManifest.ps1')
$manifest = Get-MsixManifestText -TemplatePath (Join-Path $msix 'AppxManifest.xml') -LanguageResources $languageResources -IdentityName $IdentityName -Publisher $Publisher -PublisherDisplayName $PublisherDisplayName -Version $msixVersion -Companion:$Companion
Set-Content -Path (Join-Path $stage 'AppxManifest.xml') -Value $manifest -Encoding utf8
$applicationNote = if ($Companion) { 'two Applications - the console companion and its alias StreamsPlayerCli.exe are declared (needs the HeadlessAppBypass waiver)' } else { 'one Application - the console companion is not declared (-Companion declares it once the HeadlessAppBypass waiver is on the account)' }
Write-Host "Manifest: $applicationNote"

# SP-0190: the signed test build has a name of its own, so neither build can overwrite or stand in for the other.
$packageName = if ($SelfSign) { "StreamsPlayer-$appVersion-windows-x64-selfsigned.msix" } else { "StreamsPlayer-$appVersion-windows-x64.msix" }
$package = Join-Path $dist $packageName
& $makeappx pack /o /d $stage /p $package
if ($LASTEXITCODE -ne 0) { throw "makeappx failed (exit $LASTEXITCODE)." }

if ($SelfSign) {
    $cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature -FriendlyName 'StreamsPlayer MSIX test certificate' -CertStoreLocation 'Cert:\CurrentUser\My' -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    $pfx = Join-Path $dist 'streamsplayer-test.pfx'
    $cer = Join-Path $dist 'streamsplayer-test.cer'
    $password = ConvertTo-SecureString -String 'streamsplayer-msix-test' -AsPlainText -Force
    try {
        Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $password | Out-Null
        Export-Certificate -Cert $cert -FilePath $cer | Out-Null
        & $signtool sign /fd SHA256 /f $pfx /p 'streamsplayer-msix-test' $package
        if ($LASTEXITCODE -ne 0) { throw "signtool failed (exit $LASTEXITCODE)." }
    }
    finally {
        if (Test-Path -LiteralPath $pfx) {
            Remove-Item -LiteralPath $pfx -Force -ErrorAction SilentlyContinue
        }
        # STRWIN-0441: the exported .cer is all a later install needs; a private key left in the store on every run
        # piles up signing keys behind the machine-wide trust the maintainer gives that .cer.
        Remove-Item -LiteralPath (Join-Path 'Cert:\CurrentUser\My' $cert.Thumbprint) -DeleteKey -ErrorAction SilentlyContinue
    }
}

# SP-0190: the verdict is read out of the packed file. A package that fails it is removed, so a file that is
# not Store-valid is never left in dist\ for an upload to pick up.
$assertArguments = @{ PackagePath = $package; ExpectedVersion = $msixVersion; SelfSigned = $SelfSign.IsPresent }
if ($TestIdentity) { $assertArguments += @{ TestIdentity = $true; IdentityName = $IdentityName; Publisher = $Publisher; PublisherDisplayName = $PublisherDisplayName } }
# S1-4: a throw out of the assertion script (not only a non-zero exit) must remove the package too, or an
# unvalidated .msix would stay in dist\.
$readBackFailure = $null
try {
    & (Join-Path $msix 'Assert-MsixPackage.ps1') @assertArguments
    if ($LASTEXITCODE -ne 0) { $readBackFailure = "exit $LASTEXITCODE" }
}
catch { $readBackFailure = "it threw: $($_.Exception.Message)" }
if ($readBackFailure) {
    Remove-FileDoItem -Path $package -Permanent -IgnoreErrors
    throw "The packed archive failed the Store read-back ($readBackFailure); $package was removed. A different identity needs -TestIdentity."
}

$ledgerKind = if ($SelfSign -or $TestIdentity) { 'test' } else { 'release' }
$ledgerFlavor = if ($SelfSign) { 'msix-selfsigned' } elseif ($TestIdentity) { 'msix-test' } else { 'msix' }
& (Join-Path $root 'scripts/Invoke-ReleaseLedger.ps1') -Verb build -Package 'app' -Kind $ledgerKind -Flavor $ledgerFlavor -Version $appVersion -Artifact $package -BestEffort

if ($SelfSign) {
    Write-Host "Local test package (never upload it): $package" -ForegroundColor Green
    Write-Host "Trust the certificate as administrator, then install:" -ForegroundColor Yellow
    Write-Host "Import-Certificate -FilePath `"$cer`" -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
    Write-Host "Add-AppxPackage -Path `"$package`""
}
elseif ($TestIdentity) { Write-Host "Test-identity package, NOT Store-valid: $package" -ForegroundColor Yellow }
else { Write-Host "Unsigned Store-ready package: $package" -ForegroundColor Green }
