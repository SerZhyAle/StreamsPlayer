#requires -Version 7.0
<#
.SYNOPSIS
    Gathers everything one release produced into ONE folder, checks every channel live, and writes README.md with
    what is done and what is left to do by hand.

.DESCRIPTION
    A release leaves its results in six places: the GitHub Release, the winget pull request, the Store package, the
    verdict files, the release notes and the site. This script is the one place that answers "where is it and what is
    its state". It changes nothing on any remote: it reads the release, the site, the winget pull request and (when
    msstore is configured) the Store submission - its status, its package and the What's new of every listing, which
    is STALE when the submission carries this version's package but a language's text does not name the version
    (scripts/StoreSubmission.ps1) - and it writes only under dist/release-<version>/ and a
    copy of the Store package into publishing/msix/dist/ (the folder a person looks in first).

    The Store package is built in a scratch CLONE of the tag, never in the working tree: a tag's package must be the
    tag's own tree, and a working tree may hold edits that are not part of the release (a queue robot's, a person's).

    Layout of dist/release-<version>/
        README.md      the state of every channel, the paths, and the steps left by hand
        github/        the four release assets, re-hashed against their sidecars
        store/         the unsigned MSIX (upload this one), its sha256, the What's new texts, the manual steps
        winget/        the five manifests rendered from the tag and validated; the pull request address
        evidence/      the audit, smoke and Store preflight verdicts as the tag holds them

    Exit 0 when every automated item is in the state it should be after a release; 1 when one is not (the README says which).

.PARAMETER Version
    YY.MMDD.HHmm. Default: the version of the newest v* tag.

.PARAMETER SkipStorePackage
    Do not build the Store package (it takes about a minute); an existing publishing/msix/dist copy is only reported.

.EXAMPLE
    pwsh -NoProfile -File ./scripts/New-ReleaseDossier.ps1
    pwsh -NoProfile -File ./scripts/New-ReleaseDossier.ps1 -Version 26.1112.1622
#>
[CmdletBinding()]
param(
    [string] $Version,
    [switch] $SkipStorePackage
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# What's new texts and verdicts travel through `git show | Set-Content`: without this a non-ASCII character is decoded in the console code page.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $root
. (Join-Path $PSScriptRoot 'FileDoCli.ps1')

if (-not $Version) {
    $tag = (git describe --tags --abbrev=0 --match 'v*' 2>$null)
    if (-not $tag) { throw 'No v* tag found; pass -Version.' }
    $Version = $tag.Substring(1)
}
if ($Version -notmatch '^\d{2}\.\d{4}\.\d{4}$') { throw "Version '$Version' must use YY.MMDD.HHmm." }
$releaseDay = [datetime]::ParseExact($Version, 'yy.MMdd.HHmm', [Globalization.CultureInfo]::InvariantCulture).ToString('yyyy-MM-dd')
$tag = "v$Version"
$commit = (git rev-parse --verify "refs/tags/$tag^{commit}" 2>$null)
if (-not $commit) { throw "Tag $tag does not exist locally." }

$dossier = Join-Path $root "dist/release-$Version"
foreach ($sub in '', 'github', 'store', 'winget', 'evidence') { New-Item -ItemType Directory -Force (Join-Path $dossier $sub) | Out-Null }

$items = [System.Collections.Generic.List[object]]::new()
function Add-Item([string] $Channel, [string] $Item, [string] $State, [string] $Where = '', [string] $Note = '') {
    $items.Add([pscustomobject]@{ Channel = $Channel; Item = $Item; State = $State; Where = $Where; Note = $Note })
    Write-Host ('{0,-8} {1,-34} {2,-8} {3}' -f $Channel, $Item, $State, $Note)
}
function Step([string] $Channel, [string] $Item, [scriptblock] $Body) {
    try { & $Body }
    catch { Add-Item $Channel $Item 'FAIL' '' ($_.Exception.Message -replace '\s+', ' ') }
}
function Show-Path([string] $Path) { [IO.Path]::GetRelativePath($root, $Path).Replace('\', '/') }

# --- the tag --------------------------------------------------------------------------------------------------------
Step 'git' 'tag on origin' {
    $remote = (git ls-remote --tags origin $tag 2>$null)
    if ($remote) { Add-Item 'git' 'tag on origin' 'ok' '' "$tag -> $($commit.Substring(0, 7))" }
    else { Add-Item 'git' 'tag on origin' 'FAIL' '' "$tag is not on origin" }
}

# --- GitHub Release ---------------------------------------------------------------------------------------------------
$setupSha = $null
Step 'github' 'release assets' {
    $dir = Join-Path $dossier 'github'
    gh release download $tag --dir $dir --clobber 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "gh release download failed (exit $LASTEXITCODE)." }
    $names = @("StreamsPlayer-$Version-windows-x64.zip", "StreamsPlayer-$Version-windows-x64-setup.exe")
    foreach ($name in $names) {
        $path = Join-Path $dir $name
        $side = "$path.sha256"
        if (-not (Test-Path $path) -or -not (Test-Path $side)) { throw "Asset or sidecar missing: $name" }
        $want = ((Get-Content $side -Raw).Trim() -split '\s+')[0].ToUpperInvariant()
        $got = Get-FileDoSha256 -Path $path -Upper
        if ($want -ne $got) { throw "$name does not match its .sha256 sidecar." }
        if ($name -like '*setup.exe') { $script:setupSha = $got }
        Add-Item 'github' $name 'ok' (Show-Path $path) ('sha256 matches the sidecar, {0:N1} MB' -f ((Get-Item $path).Length / 1MB))
    }
}

# --- evidence and notes, read from the tag itself -----------------------------------------------------------------------
Step 'evidence' 'verdicts and notes' {
    $files = @("release-verdicts/$Version.audit.json", "release-verdicts/$Version.json", "release-verdicts/$Version.store-preflight.jsonl")
    foreach ($f in $files) {
        $target = Join-Path $dossier "evidence/$(Split-Path $f -Leaf)"
        git show "${tag}:$f" 2>$null | Set-Content -LiteralPath $target -Encoding utf8
        if ($LASTEXITCODE -ne 0 -or -not (Get-Item $target).Length) { Remove-FileDoItem -Path $target -Permanent -IgnoreErrors; Add-Item 'evidence' (Split-Path $f -Leaf) 'MISSING' '' "not in $tag"; continue }
        Add-Item 'evidence' (Split-Path $f -Leaf) 'ok' (Show-Path $target)
    }
    foreach ($lang in 'en-us', 'ru', 'uk') {
        $f = "publishing/msix/listing/release-notes/$Version.$lang.txt"
        $target = Join-Path $dossier "store/whats-new.$lang.txt"
        git show "${tag}:$f" 2>$null | Set-Content -LiteralPath $target -Encoding utf8
        if ($LASTEXITCODE -ne 0) { Add-Item 'store' "What's new $lang" 'MISSING' '' "not in $tag"; continue }
        Add-Item 'store' "What's new $lang" 'ok' (Show-Path $target)
    }
}

# --- the Store package, built from the tag in a scratch clone --------------------------------------------------------------
$storePackage = Join-Path $dossier "store/StreamsPlayer-$Version-windows-x64.msix"
Step 'store' 'unsigned MSIX' {
    if ($SkipStorePackage) {
        $existing = Join-Path $root "publishing/msix/dist/StreamsPlayer-$Version-windows-x64.msix"
        if (Test-Path $existing) { Copy-FileDoItem -Source $existing -Destination $storePackage -Replace -Permanent; Add-Item 'store' 'unsigned MSIX' 'ok' (Show-Path $storePackage) 'copied from publishing/msix/dist, not rebuilt' }
        else { Add-Item 'store' 'unsigned MSIX' 'MISSING' '' 'run without -SkipStorePackage' }
        return
    }
    $scratch = Join-Path ([IO.Path]::GetTempPath()) "sp-release-$Version"
    if (Test-Path $scratch) { Remove-FileDoItem -Path $scratch -Permanent }
    try {
        git clone --quiet --no-hardlinks $root $scratch 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'git clone of the tag failed.' }
        git -C $scratch checkout --quiet --detach $tag 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "git checkout of $tag failed." }
        # The build script takes the version from the tag at HEAD, refuses a dirty tree and asserts the packed identity.
        pwsh -NoProfile -File (Join-Path $scratch 'publishing/msix/build-msix.ps1') 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "publishing/msix/build-msix.ps1 failed (exit $LASTEXITCODE); run it in a clone of $tag to read its output." }
        $built = Join-Path $scratch "publishing/msix/dist/StreamsPlayer-$Version-windows-x64.msix"
        if (-not (Test-Path $built)) { throw 'The build produced no unsigned package.' }
        Copy-FileDoItem -Source $built -Destination $storePackage -Replace -Permanent
    }
    finally { if (Test-Path $scratch) { Remove-FileDoItem -Path $scratch -Permanent -IgnoreErrors } }
    $hash = Get-FileDoSha256 -Path $storePackage -Upper
    Set-Content "$storePackage.sha256" "$hash  StreamsPlayer-$Version-windows-x64.msix" -Encoding ascii
    # The folder a person looks in first.
    $dist = Join-Path $root 'publishing/msix/dist'; New-Item -ItemType Directory -Force $dist | Out-Null
    Copy-FileDoItem -Source $storePackage -Destination $dist -Replace -Permanent
    Add-Item 'store' 'unsigned MSIX' 'ok' (Show-Path $storePackage) ('built from {0} in a scratch clone; also copied to publishing/msix/dist; {1:N1} MB' -f $tag, ((Get-Item $storePackage).Length / 1MB))
}

# --- winget manifests ---------------------------------------------------------------------------------------------------
Step 'winget' 'manifests' {
    if (-not $setupSha) { throw 'No installer hash: the GitHub step did not finish.' }
    function Notes([string] $lang) {
        $p = Join-Path $dossier "store/whats-new.$lang.txt"
        if (-not (Test-Path $p)) { throw "whats-new.$lang.txt is missing." }
        # publishing/winget/New-WingetManifests.ps1 writes the text as a double-quoted YAML scalar, so ': ' in a note is safe.
        (Get-Content $p -Encoding utf8 | Select-Object -Skip 2 | Where-Object { $_.StartsWith('- ') } | ForEach-Object { $_.Substring(2).Trim() }) -join ' '
    }
    $out = Join-Path $dossier 'winget'
    foreach ($existingFile in @(Get-ChildItem $out -File -ErrorAction SilentlyContinue)) {
        Remove-FileDoItem -Path $existingFile.FullName -Permanent -IgnoreErrors
    }
    $renderDir = Join-Path $dossier 'winget-render'
    if (Test-Path $renderDir) { Remove-FileDoItem -Path $renderDir -Permanent }
    # The renderer, its templates and the version rule are exported from the tag: the working tree may have moved on.
    $source = Join-Path ([IO.Path]::GetTempPath()) "sp-winget-$Version"
    if (Test-Path $source) { Remove-FileDoItem -Path $source -Permanent }
    try {
        New-Item -ItemType Directory -Force $source | Out-Null
        $archive = Join-Path $source 'tag.zip'
        git archive --format=zip "--output=$archive" $tag publishing/winget scripts/ReleaseVersion.ps1 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "git archive of $tag failed (exit $LASTEXITCODE)." }
        Expand-Archive -LiteralPath $archive -DestinationPath $source
        pwsh -NoProfile -File (Join-Path $source 'publishing/winget/New-WingetManifests.ps1') -Tag $tag -OutputDirectory $renderDir `
            -InstallerSha256 $setupSha -ReleaseDate $releaseDay -ReleaseNotes (Notes 'en-us') -ReleaseNotesRu (Notes 'ru') -ReleaseNotesUk (Notes 'uk') 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "publishing/winget/New-WingetManifests.ps1 of $tag failed (exit $LASTEXITCODE)." }
    }
    finally { if (Test-Path $source) { Remove-FileDoItem -Path $source -Permanent -IgnoreErrors } }
    foreach ($manifestFile in @(Get-ChildItem -LiteralPath $renderDir -File)) {
        Move-FileDoItem -Source $manifestFile.FullName -Destination (Join-Path $out $manifestFile.Name) -Replace -Permanent
    }
    Remove-FileDoItem -Path $renderDir -Permanent
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        winget validate --manifest $out 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'winget validate rejected the manifests.' }
        Add-Item 'winget' 'manifests' 'ok' (Show-Path $out) 'five files rendered from the tag, winget validate passed'
    }
    else { Add-Item 'winget' 'manifests' 'ok' (Show-Path $out) 'rendered; winget is not installed here, so not validated' }
}
Step 'winget' 'pull request' {
    $login = (gh api user --jq .login 2>$null)
    if ($LASTEXITCODE -ne 0 -or -not $login) { throw "The pull requests could not be read: gh api user failed (exit $LASTEXITCODE)." }
    $json = gh pr list -R microsoft/winget-pkgs --author $login --state all --search "SerZhyAle.StreamsPlayer $Version in:title" --json number,state,url,title 2>$null
    if ($LASTEXITCODE -ne 0) { throw "The pull requests could not be read: gh pr list failed (exit $LASTEXITCODE)." }
    $found = @($json | ConvertFrom-Json)
    if ($found) {
        # A closed request that was resubmitted must not hide the one that replaced it.
        $pr = @($found | Where-Object { $_.state -ne 'CLOSED' }) + $found | Select-Object -First 1
        $meaning = if ($pr.state -eq 'CLOSED') { 'closed without a merge: read why and submit again' } else { 'merged means live in a day; open means the bots or a moderator are working' }
        Add-Item 'winget' 'pull request' $pr.state.ToLowerInvariant() $pr.url "#$($pr.number): $meaning"
        Set-Content (Join-Path $dossier 'winget/PULL_REQUEST.txt') $pr.url -Encoding ascii
    }
    else { Add-Item 'winget' 'pull request' 'TODO' '' "none found: submit the manifests of $(Show-Path (Join-Path $dossier 'winget')) (publishing/winget/README.md)" }
}

# --- the site -----------------------------------------------------------------------------------------------------------
Step 'site' 'Pages' {
    $r = Invoke-WebRequest 'https://serzhyale.github.io/StreamsPlayer/whats-new.html' -UseBasicParsing -TimeoutSec 30
    if ($r.Content.Contains($Version)) { Add-Item 'site' 'What''s new page' 'ok' 'https://serzhyale.github.io/StreamsPlayer/whats-new.html' "lists $Version" }
    else { Add-Item 'site' 'What''s new page' 'WAIT' 'https://serzhyale.github.io/StreamsPlayer/whats-new.html' 'does not list the version yet; Pages deploys after release.yml succeeds' }
}

# --- the Store submission, read only --------------------------------------------------------------------------------------
$storeId = $null
try { $storeId = (Get-Content (Join-Path $root 'publishing/msix/identity.json') -Raw | ConvertFrom-Json).StoreId } catch { }
. (Join-Path $root 'scripts/StoreSubmission.ps1')
Step 'store' 'submission status' {
    if (-not $storeId) { Add-Item 'store' 'submission status' 'n/a' '' 'publishing/msix/identity.json names no StoreId'; return }
    if (-not (Get-Command msstore -ErrorAction SilentlyContinue)) { Add-Item 'store' 'submission status' 'n/a' '' 'msstore is not configured here; read the console'; return }
    # One read-only call answers both lines: the status and the listings of the pending (or last published) submission.
    $read = ConvertFrom-MsstoreSubmissionText ((msstore submission get $storeId 2>&1 | ForEach-Object { "$_" }) -join "`n")
    $console = "https://partner.microsoft.com/en-us/dashboard/products/$storeId/overview"
    if (-not $read.Submission) {
        Add-Item 'store' 'submission status' 'unknown' $console 'msstore printed no submission; read the console'
        Add-Item 'store' "What's new (listing)" 'n/a' $console 'no submission to read'
        return
    }
    $status = if ($read.Submission.Status) { ([string] $read.Submission.Status).ToLowerInvariant() } else { 'unknown' }
    $note = if ($read.Pending) { 'a submission is pending' } else { 'nothing pending, this is the last published submission' }
    Add-Item 'store' 'submission status' $status $console $note

    $state = Get-StoreWhatsNewState -Submission $read.Submission -Version $Version
    if (-not $state.HasPackage) {
        Add-Item 'store' "What's new (listing)" 'TODO' $console "the submission read holds package(s) $($state.PackageVersions -join ', '), not $($state.MsixVersion); read again after the upload"
    }
    elseif ($state.Stale.Count) {
        $named = ($state.Stale | ForEach-Object { "$($_.Language) ($($_.Head))" }) -join ', '
        Add-Item 'store' "What's new (listing)" 'STALE' $console "$($state.Stale.Count) of $($state.Languages) languages do not name $Version in What's new: $named. Replace the text in Partner Center (STORE_PUBLISHING.md, Phase 7)"
    }
    else { Add-Item 'store' "What's new (listing)" 'ok' $console "all $($state.Languages) languages name $Version" }
}

# --- README -------------------------------------------------------------------------------------------------------------------
# A closed pull request and every *failed Store status (certificationfailed, publishfailed, ..) are bad too.
$bad = @($items | Where-Object { $_.State -in 'FAIL', 'MISSING', 'STALE', 'closed', 'canceled' -or $_.State -like '*failed' })
$sb = [System.Text.StringBuilder]::new()
[void]$sb.AppendLine("# Release $Version")
[void]$sb.AppendLine('')
[void]$sb.AppendLine("Tag ``$tag`` at ``$($commit.Substring(0, 7))``, released $releaseDay. Written by scripts/New-ReleaseDossier.ps1 at $((Get-Date).ToString('yyyy-MM-dd HH:mm')); run it again to refresh.")
[void]$sb.AppendLine('')
[void]$sb.AppendLine('| Channel | Item | State | Where | Note |')
[void]$sb.AppendLine('| --- | --- | --- | --- | --- |')
foreach ($i in $items) { [void]$sb.AppendLine("| $($i.Channel) | $($i.Item) | **$($i.State)** | $($i.Where) | $($i.Note) |") }
[void]$sb.AppendLine('')
[void]$sb.AppendLine('## Left to do by hand')
[void]$sb.AppendLine('')
[void]$sb.AppendLine('**Microsoft Store** - the upload, the listing text and the submit stay in Partner Center (STORE_PUBLISHING.md, Phase 7; the machine channel cannot upload a package for this product).')
[void]$sb.AppendLine('')
[void]$sb.AppendLine("1. Open https://partner.microsoft.com/en-us/dashboard/products/$storeId/overview and press Start update (or continue the draft).")
[void]$sb.AppendLine("2. Packages: upload ``$(Show-Path $storePackage)`` (the unsigned one; its .sha256 is beside it). Never upload a file with -selfsigned in its name.")
[void]$sb.AppendLine("3. Store listings: export the listing CSV in Partner Center (Store listings -> Export listing), run ``pwsh -NoProfile -File tools/store/build-store-listing-csv.ps1 -Export <exported.csv> -ReleaseNotesVersion $Version -ReleaseNotesOnly`` (or ``tools/store/write-release-notes.ps1 -Export <exported.csv> -Version $Version``), and import ``publishing/msix/dist/store-listing-import.csv`` once (Store listings -> Import listing). That fills What's new for all 13 shipped languages (authored en-us, ru, uk plus any per-language note files, falling back to en-us for the rest).")
[void]$sb.AppendLine('4. Submit for certification. Certification takes days; the status shows in the console and in this script''s Store line.')
[void]$sb.AppendLine('')
[void]$sb.AppendLine('**winget** - nothing by hand while the pull request is open. A moderator or the bots act; do not push to it or re-run the submission.')
[void]$sb.AppendLine('')
if ($bad.Count) {
    [void]$sb.AppendLine('## Needs attention')
    [void]$sb.AppendLine('')
    foreach ($b in $bad) { [void]$sb.AppendLine("- $($b.Channel) / $($b.Item): $($b.State) - $($b.Note)") }
}
[IO.File]::WriteAllText((Join-Path $dossier 'README.md'), $sb.ToString(), [Text.UTF8Encoding]::new($false))

Write-Host ''
Write-Host "dossier: $(Show-Path $dossier)/README.md"
if ($bad.Count) { Write-Host "release-dossier: FAIL ($($bad.Count) item(s) need attention)"; exit 1 }
Write-Host 'release-dossier: PASS'
exit 0
