#Requires -Version 7.0
<#
.SYNOPSIS
    SP-0230: holds the generated in-app help set to CONTEXT-HELP - anatomy, language, no request, every link.

.DESCRIPTION
    The static half of rung 1 (CONTEXT-HELP section 4) over docs/help/, the render target of
    tools/help/build-help.ps1. The other half - the windows of the source against the map, the baseline, the
    copy, the anchors and F1 - is HelpGateTests in the test project; the map and the resolver have their own
    tests there as well.

      pages      every written page of the map exists in every authored locale, plus the index; no page is
                 left over that the map does not name
      anatomy    the parts of rule 8 in order - title, purpose line, picture (until the `shot` baseline is
                 empty only the pages not on it must have one), the order, the elements, related, footer;
                 `lang` and `dir` match the folder; every picture has alt text
      index      the index of a locale links every written page of that locale, by a relative same-folder link
                 (DOC-EXTERNAL-QUALITY section 8 item B: a subject index that links every page, held complete);
                 a page the index does not link fails, so a page nobody reaches cannot ship
      requests   a page makes none (rule 12): the referrer is withheld; nothing but an anchor leads to
                 another origin; no web font, script source, @import or url()
      search     a page carries <meta name="robots" content="noindex"> (item G: help pages are built for the
                 application and stay out of the corpus; they are not in the sitemap and robots.txt does not block them)
      links      every relative link and style sheet resolves; every #anchor names an id of its target; a
                 link between pages never leaves the locale; an address of the product site resolves against
                 docs/ (offline), and no other address appears
      assets     sza-kit.css beside the pages is byte-identical to docs/assets/sza-kit.css, help.css to
                 help/templates/help.css, and uikit/{tokens.css,glyphs.css,sza-uikit.css,sza-uikit.js} to
                 docs/assets/uikit/* (PAGE-STYLE 3.15, STRWIN-0350)
      baseline   help/help-baseline.txt holds no line that its copy at HEAD does not (CHECK-BASELINE item B); a
                 line the working file added is named. Without git, a commit or a committed copy the comparison is
                 skipped and the verdict line says "baseline not compared with HEAD"

    Exit code (CHECK-VERDICT): 0 pass, 1 a defect, 2 could not verify. The last line is the verdict.
#>
[CmdletBinding()]
param(
    [string] $Help,
    [string] $Root,
    [string] $BaseUrl = 'https://serzhyale.github.io/StreamsPlayer/',
    [string] $PortalBaseUrl = 'https://serzhyale.github.io/FastMediaSorter_mob_v2/docs/media-exchange-portal/'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$global:LASTEXITCODE = 0
if (-not $Root) { $Root = Split-Path $PSScriptRoot -Parent }
if (-not $Help) { $Help = Join-Path $Root 'docs/help' }
. (Join-Path $PSScriptRoot 'FileDoCli.ps1')

function Stop-Unverified([string] $Why) {
    Write-Host "help: COULD NOT VERIFY ($Why)"
    exit 2
}

function Has([object] $Object, [string] $Name) {
    return $null -ne $Object -and $Object.PSObject.Properties.Name -contains $Name -and $null -ne $Object.$Name
}

$mapFile = Join-Path $Root 'help/help-map.json'
if (-not (Test-Path -LiteralPath $mapFile)) { Stop-Unverified 'no help/help-map.json' }
if (-not (Test-Path -LiteralPath $Help)) { Stop-Unverified "no $Help - run tools/help/build-help.ps1" }
# The sources the generated copies beside the pages are compared with: without one there is nothing to compare against.
$kit = Join-Path $Root 'docs/assets/sza-kit.css'
$layer = Join-Path $Root 'help/templates/help.css'
$productLayer = Join-Path $Root 'help/templates/help-product.css'
$uikitRuntimeFiles = @('tokens.css', 'glyphs.css', 'sza-uikit.css', 'sza-uikit.js')
$uikitSources = @($uikitRuntimeFiles | ForEach-Object { Join-Path $Root "docs/assets/uikit/$_" })
foreach ($source in @($kit, $layer, $productLayer) + $uikitSources) {
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { Stop-Unverified "no $source - the source of a generated copy" }
}
try { $map =Get-Content -LiteralPath $mapFile -Raw -Encoding utf8 | ConvertFrom-Json -Depth 30 }
catch { Stop-Unverified "help-map.json does not parse: $($_.Exception.Message)" }

$failures = [System.Collections.Generic.List[string]]::new()
function Fail([string] $Message) { $failures.Add($Message) }

# A terminating error nothing below anticipated (an unreadable page, a failing file API) stops the run before it can judge:
# could not verify, with a verdict line, not a stack trace and exit 1 (CHECK-VERDICT 2.1, 2.5, 2.11). Problems already
# recorded still outrank it (2.14).
trap {
    $reason = $_.Exception.Message -replace '\s+', ' '
    if ($failures.Count -eq 0) { Stop-Unverified $reason }
    foreach ($failure in $failures) { Write-Host "  FAIL  $failure" }
    Write-Host "help: the run stopped early: $reason"
    Write-Host "help: FAIL ($($failures.Count) problem(s))"
    exit 1
}

$baselineFile = Join-Path $Root 'help/help-baseline.txt'
$baseline = if (Test-Path -LiteralPath $baselineFile) {
    @(Get-Content -LiteralPath $baselineFile -Encoding utf8 | Where-Object { $_.Trim() -and -not $_.TrimStart().StartsWith('#') })
} else { @() }
# CHECK-BASELINE item B: rule 4 binds a set whether or not a tool rewrites it, so a line the working file holds and the
# copy at HEAD does not is a rise, fails the run and is named. The comparison needs git, a commit and a committed copy;
# without one it is skipped and the verdict line says so (a fixture tree or a source archive has none), never a silent pass.
function Get-CommittedBaseline {
    if (-not (Get-Command git -CommandType Application -ErrorAction SilentlyContinue)) { return $null }
    $committed = @(& git -C $Root show 'HEAD:./help/help-baseline.txt' 2>$null)
    if ($LASTEXITCODE -ne 0) { return $null }
    return @($committed | Where-Object { $_.Trim() -and -not $_.TrimStart().StartsWith('#') })
}
$committedBaseline = Get-CommittedBaseline
$baselineNote = 'baseline not compared with HEAD, no committed copy'
if ($null -ne $committedBaseline) {
    $baselineNote = 'baseline held against HEAD'
    $known = [System.Collections.Generic.HashSet[string]]::new([string[]] $committedBaseline, [StringComparer]::Ordinal)
    $added = @($baseline | Where-Object { -not $known.Contains($_) })
    if ($added.Count) {
        Fail ("baseline: help/help-baseline.txt gained $($added.Count) line(s) that the copy at HEAD does not hold: " + ($added -join '; ') +
            ' - a baseline may only fall (CHECK-BASELINE rule 2). Accepting new debt is a deliberate act: commit the line with its reason in the message' +
            ' or in a # comment beside it, and the next run passes (rule 6)')
    }
}
$unwritten = @($baseline | Where-Object { $_ -match '^page (\S+)$' } | ForEach-Object { $Matches[1] })
$noPicture = @($baseline | Where-Object { $_ -match '^shot (\S+)$' } | ForEach-Object { $Matches[1] })

$written = @($map.surfaces | Where-Object { $_.form -in 'page', 'both' -and $_.help -notin $unwritten } | ForEach-Object { $_.help })
$expected = @($written) + @($map.index)
$locales = @(Get-ChildItem -LiteralPath $Help -Directory | Where-Object { $_.Name -ne 'uikit' } | ForEach-Object { $_.Name } | Sort-Object)
if ($locales.Count -eq 0) { Fail 'pages: docs/help holds no locale folder' }
if ($locales -notcontains $map.sourceLocale) { Fail "pages: the source locale $($map.sourceLocale) has no folder" }
$rightToLeft = @('ar', 'ur')

# ------------------------------------------------------------------------------------------- assets
$helpKitFile = Join-Path $Help 'sza-kit.css'
$helpLayerFile = Join-Path $Help 'help.css'
$helpProductLayerFile = Join-Path $Help 'help-product.css'
if (-not (Test-Path -LiteralPath $helpKitFile)) { Fail 'assets: sza-kit.css is not beside the pages' }
elseif ((Get-FileDoSha256 -Path $kit -Upper) -ne (Get-FileDoSha256 -Path $helpKitFile -Upper)) { Fail 'assets: sza-kit.css differs from docs/assets/sza-kit.css' }
if (-not (Test-Path -LiteralPath $helpLayerFile)) { Fail 'assets: help.css is not beside the pages' }
elseif ((Get-FileDoSha256 -Path $layer -Upper) -ne (Get-FileDoSha256 -Path $helpLayerFile -Upper)) { Fail 'assets: help.css differs from help/templates/help.css' }
if (-not (Test-Path -LiteralPath $helpProductLayerFile)) { Fail 'assets: help-product.css is not beside the pages' }
elseif ((Get-FileDoSha256 -Path $productLayer -Upper) -ne (Get-FileDoSha256 -Path $helpProductLayerFile -Upper)) { Fail 'assets: help-product.css differs from help/templates/help-product.css' }
$srcUikitMap = Get-FileDoDirSha256Map -Path (Join-Path $Root 'docs/assets/uikit') -Upper
$dstUikitMap = Get-FileDoDirSha256Map -Path (Join-Path $Help 'uikit') -Upper
foreach ($uFile in $uikitRuntimeFiles) {
    $srcUikit = Join-Path $Root "docs/assets/uikit/$uFile"
    $dstUikit = Join-Path $Help "uikit/$uFile"
    if (-not (Test-Path -LiteralPath $dstUikit -PathType Leaf)) { Fail "assets: uikit/$uFile is not beside the pages" }
    else {
        $srcHash = if ($srcUikitMap.ContainsKey($uFile)) { $srcUikitMap[$uFile] } else { Get-FileDoSha256 -Path $srcUikit -Upper }
        $dstHash = if ($dstUikitMap.ContainsKey($uFile)) { $dstUikitMap[$uFile] } else { Get-FileDoSha256 -Path $dstUikit -Upper }
        if ($srcHash -ne $dstHash) { Fail "assets: uikit/$uFile differs from docs/assets/uikit/$uFile" }
    }
}

# ------------------------------------------------------------------------------------------- pages
$siteRoot = Join-Path $Root 'docs'
$idCache = @{}
function Get-Ids([string] $Path) {
    if (-not $idCache.ContainsKey($Path)) {
        $idCache[$Path] = @([regex]::Matches((Get-Content -LiteralPath $Path -Raw -Encoding utf8), '\bid="([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    }
    return $idCache[$Path]
}

function Check-HelpShot([string] $Markup, [string] $Locale, [string] $Id) {
    $where = "$Locale/$Id.html"
    $figure = [regex]::Match($Markup, '<figure class="shot">(?<body>.*?)</figure>', 'Singleline')
    if (!$figure.Success) { Fail "anatomy: $where has no help picture"; return }
    $entryIds = @([regex]::Matches($Markup, '<details class="el" id="(e-[a-z0-9-]+)">') | ForEach-Object { $_.Groups[1].Value })
    foreach ($theme in 'light', 'dark') {
        $frames = [regex]::Matches($figure.Groups['body'].Value, "<div class=`"frame on-$theme`">(?<body>.*?)</div>", 'Singleline')
        if ($frames.Count -ne 1) { Fail "anatomy: $where needs one $theme help picture"; continue }
        $frame = $frames[0].Groups['body'].Value
        $image = [regex]::Escape("../shot-$Id-$Locale-$theme.png")
        if ($frame -cnotmatch "<img src=`"$image`" width=`"[1-9]\d*`" height=`"[1-9]\d*`" alt=`"[^`"]+`">") {
            Fail "anatomy: $where does not show its $theme capture with alt text"
        }
        $pins = [regex]::Matches($frame, '<a class="pin" style="--x:\d+(?:\.\d+)?%;--y:\d+(?:\.\d+)?%" href="#(e-[a-z0-9-]+)" aria-label="[^"]+">([1-9]\d*)</a>')
        $pinIds = @($pins | ForEach-Object { $_.Groups[1].Value })
        $numbers = @($pins | ForEach-Object { $_.Groups[2].Value })
        if (!$entryIds.Count -or ($pinIds -join ',') -cne ($entryIds -join ',') -or
            ($numbers -join ',') -cne ((1..$entryIds.Count) -join ',')) {
            Fail "anatomy: $where $theme picture needs one numbered marker per help entry in order"
        }
    }
}

$pageCount = 0
$linkCount = 0
foreach ($locale in $locales) {
    $folder = Join-Path $Help $locale
    foreach ($leftover in @(Get-ChildItem -LiteralPath $folder -File | Where-Object { $_.BaseName -notin $expected -or $_.Extension -ne '.html' })) {
        Fail "pages: $locale/$($leftover.Name) is not a page the map names"
    }

    foreach ($id in $expected) {
        $file = Join-Path $folder "$id.html"
        $where = "$locale/$id.html"
        if (-not (Test-Path -LiteralPath $file)) { Fail "pages: $where is missing"; continue }
        $pageCount++
        $html = Get-Content -LiteralPath $file -Raw -Encoding utf8
        $markup = [regex]::Replace($html, '<script>.*?</script>', '', 'Singleline')

        $direction = if ($rightToLeft -contains $locale) { 'rtl' } else { 'ltr' }
        if ($html -notmatch ('<html lang="' + $locale + '" dir="' + $direction + '">')) { Fail "anatomy: $where has the wrong lang or dir" }
        if ($html -notmatch '<meta name="referrer" content="no-referrer">') { Fail "requests: $where does not withhold the referrer (rule 12)" }
        if ($html -notmatch '<meta name="robots" content="noindex">') { Fail "search: $where carries no noindex (CONTEXT-HELP item G, DOC-EXTERNAL-QUALITY item O)" }
        if ($markup -match '<(?!a )[^>]*\b(src|href)="https?:') { Fail "requests: $where loads something from another origin (rule 12)" }
        # STRWIN-0350 (PAGE-STYLE 3.15): only the vendored classic local script ../uikit/sza-uikit.js is allowed;
        # any remote script, ES module, @import, url() or remote font remains forbidden (CONTEXT-HELP rule 12).
        $badScripts = @([regex]::Matches($html, '<script\b[^>]*\bsrc\s*=\s*(?:"([^"]*)"|''([^'']*)'')') | Where-Object {
            $srcVal = if ($_.Groups[1].Success) { $_.Groups[1].Value } else { $_.Groups[2].Value }
            $srcVal -cne '../uikit/sza-uikit.js' -or $_.Value -match '\btype\s*=\s*["'']module["'']'
        })
        if ($markup -match '@import|url\(' -or $badScripts.Count -gt 0 -or $html -match 'fonts\.googleapis') { Fail "requests: $where imports a style, a script or a font (rule 12)" }
        if ($html -match '\.\./sza-kit\.css') {
            $pKit = $html.IndexOf('../sza-kit.css', [StringComparison]::Ordinal)
            $pTok = $html.IndexOf('../uikit/tokens.css', [StringComparison]::Ordinal)
            $pGly = $html.IndexOf('../uikit/glyphs.css', [StringComparison]::Ordinal)
            $pUk  = $html.IndexOf('../uikit/sza-uikit.css', [StringComparison]::Ordinal)
            $pHlp = $html.IndexOf('../help.css', [StringComparison]::Ordinal)
            if (-not ($pKit -ge 0 -and $pKit -lt $pTok -and $pTok -lt $pGly -and $pGly -lt $pUk -and $pUk -lt $pHlp)) {
                Fail "assets: $where must link stylesheets in strict order (sza-kit.css -> uikit/tokens.css -> uikit/glyphs.css -> uikit/sza-uikit.css -> help.css)"
            }
            if ($html -notmatch '<script src="\.\./uikit/sza-uikit\.js" defer></script>') {
                Fail "assets: $where must load classic ../uikit/sza-uikit.js with defer"
            }
        }
        if ($html -match '<img\b(?![^>]*\balt=)') { Fail "anatomy: $where has a picture with no alt text" }

        # The parts of rule 8, in order. The index is a different page: it has no screenshot and no order.
        $isIndex = $id -eq $map.index
        $parts = if ($isIndex) {
            @('<h1>', 'class="lead"', 'class="related"', 'class="help-foot"')
        } else {
            $list = @('<h1>', 'class="lead"')
            if ($id -notin $noPicture) { $list += 'class="shot"' }
            $list + @('<h2>', 'class="elements"', 'class="related"', 'class="help-foot"')
        }
        $at = -1
        foreach ($part in $parts) {
            $index = $html.IndexOf($part, $at + 1, [StringComparison]::Ordinal)
            if ($index -lt 0) { Fail "anatomy: $where lacks '$part' in its place (CONTEXT-HELP rule 8)"; break }
            $at = $index
        }
        if (-not $isIndex -and $id -notin $noPicture) { Check-HelpShot $markup $locale $id }
        if (-not $isIndex -and $html -notmatch 'class="order"' -and $html -notmatch '</h2>\s*<p>') { Fail "anatomy: $where has neither an order list nor a note that it has none" }

        $pageIds = Get-Ids $file
        if (@($pageIds | Group-Object | Where-Object Count -gt 1).Count) { Fail "anatomy: $where repeats an id" }

        foreach ($match in [regex]::Matches($markup, '(?:href|src)="([^"]+)"')) {
            $target = $match.Groups[1].Value
            $linkCount++
            if ($target.StartsWith('#')) {
                if ($target.Length -gt 1 -and $target.Substring(1) -notin $pageIds) { Fail "links: $where points at $target, which is no id of the page" }
                continue
            }
            if ($target -like 'https://*') {
                if ($target.StartsWith($PortalBaseUrl, [StringComparison]::Ordinal)) {
                    # SP-0221 requirement 10: shared media-exchange portal page
                    continue
                }
                if (-not $target.StartsWith($BaseUrl, [StringComparison]::Ordinal)) { Fail "links: $where links $target, an address that is neither relative nor the product site's"; continue }
                $path, $fragment = ($target.Substring($BaseUrl.Length)) -split '#', 2
                if ([string]::IsNullOrEmpty($path) -or $path.EndsWith('/')) { $path += 'index.html' }
                $resolved = Join-Path $siteRoot $path
                if (-not (Test-Path -LiteralPath $resolved)) { Fail "links: $where links the site page $path, which docs/ does not hold"; continue }
                if ($fragment -and $fragment -notin (Get-Ids $resolved)) { Fail "links: $where links $target, whose page has no such id" }
                continue
            }
            if ($target -match '^[a-z][a-z0-9+.-]*:') { Fail "links: $where uses the scheme of $target"; continue }
            $path, $fragment = $target -split '#', 2
            $resolved = [System.IO.Path]::GetFullPath((Join-Path $folder $path))
            if (-not $resolved.StartsWith([System.IO.Path]::GetFullPath($Help), [StringComparison]::OrdinalIgnoreCase)) { Fail "links: $where links $target, which leaves the help folder"; continue }
            if (-not (Test-Path -LiteralPath $resolved)) { Fail "links: $where links $target, which is not there"; continue }
            if ($path -match '\.html$') {
                if ((Split-Path $resolved -Parent) -ne (Resolve-Path -LiteralPath $folder).Path) { Fail "links: $where links $target, a page of another locale (a page stays in its own language)" }
                if ($fragment -and $fragment -notin (Get-Ids $resolved)) { Fail "links: $where links $target, which has no such id" }
            }
        }
    }

    # Completeness of the index: a page of the map that this locale's index does not link is a page nobody reaches.
    $indexFile = Join-Path $folder "$($map.index).html"
    if (Test-Path -LiteralPath $indexFile) {
        $indexMarkup = [regex]::Replace((Get-Content -LiteralPath $indexFile -Raw -Encoding utf8), '<script>.*?</script>', '', 'Singleline')
        $indexLinks = @([regex]::Matches($indexMarkup, 'href="([^"#/:]+)\.html(?:#[^"]*)?"') | ForEach-Object { $_.Groups[1].Value })
        foreach ($id in $written) {
            if ($id -notin $indexLinks) { Fail "index: $locale/$($map.index).html does not link the page $id.html" }
        }
    }
}

foreach ($failure in $failures) { Write-Host "  FAIL  $failure" }
$summary = "$pageCount pages in $($locales.Count) locales, $(@($map.surfaces).Count) surfaces, $linkCount links, $(@($baseline).Count) baseline lines, $baselineNote"
if ($failures.Count) {
    Write-Host "help: FAIL ($($failures.Count) problem(s); $summary)"
    exit 1
}
Write-Host "help: PASS ($summary)"
exit 0
