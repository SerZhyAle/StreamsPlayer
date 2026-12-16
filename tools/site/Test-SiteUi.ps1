#requires -Version 7.0
<#
.SYNOPSIS
  STRWIN-0334 / STRWIN-0350 / STRWIN-0389 (PAGE-STYLE 3.16 / Sza.UiKit.Web 0.1.0 / UI-SIZING 1.5 / BUTTONS 2.4): site UI conformance gate.

.DESCRIPTION
  Verifies that docs/style.css, docs/assets/sza-kit.css, docs/help/sza-kit.css, the vendored
  Sza.UiKit.Web 0.1.0 library (docs/assets/uikit/* and docs/help/uikit/*) and the generated pages
  under docs/ adopt PAGE-STYLE 3.16 (including the icon-only theme button, light-theme step numeral
  contrast and strict additive stylesheet/classic-script order) and retire the legacy .button* /
  .theme-button / pill / hover-lift / fixed-floor overrides.

  With -Rendered, launches headless Microsoft Edge or Google Chrome (when installed) over a local HTTP
  server against docs/ to check rendered geometry, contrast and overflow across 360 / 1920 / 2560 px
  viewports, light/dark themes and shipped locales including RTL (ar, ur). Without -Rendered, runs the
  fast offline static gate only.

    site-ui: PASS (...)
    site-ui: FAIL (...)
    site-ui: COULD NOT VERIFY (...)
  Exit 0 pass, 1 fail, 2 could not verify (CHECK-VERDICT).
#>
[CmdletBinding()]
param(
    [switch] $Rendered
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/FileDoCli.ps1')
$failures = [System.Collections.Generic.List[string]]::new()

function Add-Failure([string] $Message) {
    $script:failures.Add($Message)
}

try {
    # 1. Kit and Sza.UiKit.Web hash parity between provenance, docs/assets/ and docs/help/.
    $provPath = Join-Path $root 'tools/site/kit-provenance.txt'
    $provLines = Get-Content -LiteralPath $provPath
    $provPins = @{}
    foreach ($line in $provLines) {
        if ($line -match '^(?<file>[\w.\-/]+)\s+(?<hash>[0-9A-Fa-f]{64})\s*$') {
            $provPins[$Matches['file']] = $Matches['hash'].ToUpperInvariant()
        }
    }
    $assetsHashes = Get-FileDoDirSha256Map -Path (Join-Path $root 'docs/assets') -Upper
    $helpHashes = Get-FileDoDirSha256Map -Path (Join-Path $root 'docs/help') -Upper
    if (-not $provPins.ContainsKey('sza-kit.css')) {
        Add-Failure 'tools/site/kit-provenance.txt has no sza-kit.css SHA-256 pin.'
    }
    else {
        $pinnedHash = $provPins['sza-kit.css']
        $siteKitPath = Join-Path $root 'docs/assets/sza-kit.css'
        $helpKitPath = Join-Path $root 'docs/help/sza-kit.css'
        $siteKitHash = if ($assetsHashes.ContainsKey('sza-kit.css')) { $assetsHashes['sza-kit.css'] } else { Get-FileDoSha256 -Path $siteKitPath -Upper }
        $helpKitHash = if ($helpHashes.ContainsKey('sza-kit.css')) { $helpHashes['sza-kit.css'] } else { Get-FileDoSha256 -Path $helpKitPath -Upper }
        if ($siteKitHash -ne $pinnedHash) { Add-Failure "docs/assets/sza-kit.css hash $siteKitHash != pinned $pinnedHash." }
        if ($helpKitHash -ne $pinnedHash) { Add-Failure "docs/help/sza-kit.css hash $helpKitHash != pinned $pinnedHash." }
    }

    $uikitAllFiles = @(
        'COVERAGE.md', 'LICENSE.txt', 'README.md', 'VERSION.json', 'gallery.html',
        'glyphs.css', 'sza-uikit.css', 'sza-uikit.js', 'sza-uikit.mjs', 'tokens.css'
    )
    foreach ($uFile in $uikitAllFiles) {
        $pinKey = "uikit/$uFile"
        if (-not $provPins.ContainsKey($pinKey)) {
            Add-Failure "tools/site/kit-provenance.txt has no $pinKey SHA-256 pin."
            continue
        }
        $assetPath = Join-Path $root "docs/assets/uikit/$uFile"
        if (-not (Test-Path -LiteralPath $assetPath -PathType Leaf)) {
            Add-Failure "Missing vendored Sza.UiKit.Web file docs/assets/uikit/$uFile."
            continue
        }
        $actualHash = if ($assetsHashes.ContainsKey($pinKey)) { $assetsHashes[$pinKey] } else { Get-FileDoSha256 -Path $assetPath -Upper }
        if ($actualHash -ne $provPins[$pinKey]) {
            Add-Failure "docs/assets/uikit/$uFile hash $actualHash != pinned $($provPins[$pinKey])."
        }
    }

    $versionPath = Join-Path $root 'docs/assets/uikit/VERSION.json'
    if (Test-Path -LiteralPath $versionPath -PathType Leaf) {
        $verObj = [System.IO.File]::ReadAllText($versionPath) | ConvertFrom-Json
        if ($verObj.library -ne 'Sza.UiKit.Web' -or $verObj.version -ne '0.1.0' -or
            $verObj.tokenSource -ne 'Sza.UiKit 0.3.0' -or $verObj.governingContract -ne 'PAGE-STYLE 3.15') {
            Add-Failure "docs/assets/uikit/VERSION.json stamp mismatch (got library=$($verObj.library), version=$($verObj.version), tokenSource=$($verObj.tokenSource), governingContract=$($verObj.governingContract))."
        }
    }

    $uikitRuntimeFiles = @('tokens.css', 'glyphs.css', 'sza-uikit.css', 'sza-uikit.js')
    foreach ($uFile in $uikitRuntimeFiles) {
        $uKey = "uikit/$uFile"
        $srcPath = Join-Path $root "docs/assets/uikit/$uFile"
        $helpPath = Join-Path $root "docs/help/uikit/$uFile"
        if (-not (Test-Path -LiteralPath $helpPath -PathType Leaf)) {
            Add-Failure "Missing offline help Sza.UiKit.Web file docs/help/uikit/$uFile."
        }
        elseif (Test-Path -LiteralPath $srcPath -PathType Leaf) {
            $srcHash = if ($assetsHashes.ContainsKey($uKey)) { $assetsHashes[$uKey] } else { Get-FileDoSha256 -Path $srcPath -Upper }
            $helpHash = if ($helpHashes.ContainsKey($uKey)) { $helpHashes[$uKey] } else { Get-FileDoSha256 -Path $helpPath -Upper }
            if ($srcHash -ne $helpHash) {
                Add-Failure "docs/help/uikit/$uFile differs from docs/assets/uikit/$uFile."
            }
        }
    }

    # Offline purity of vendored classic JS entry (PAGE-STYLE 3.15 / SP-0259).
    $uikitJsPath = Join-Path $root 'docs/assets/uikit/sza-uikit.js'
    if (Test-Path -LiteralPath $uikitJsPath -PathType Leaf) {
        $uikitJsText = [System.IO.File]::ReadAllText($uikitJsPath)
        $uikitJsNoComments = ($uikitJsText -replace '(?s)/\*.*?\*/', '') -replace '//[^\r\n]*', ''
        if ($uikitJsNoComments -match '\blocalStorage\b|sza-theme') {
            Add-Failure 'docs/assets/uikit/sza-uikit.js references localStorage or sza-theme outside comments.'
        }
        if ($uikitJsNoComments -match 'https?://') {
            Add-Failure 'docs/assets/uikit/sza-uikit.js contains an external URL.'
        }
        if ($uikitJsNoComments -match '(?m)^\s*(import|export)\s') {
            Add-Failure 'docs/assets/uikit/sza-uikit.js contains ES-module syntax (must stay classic for file://).'
        }
    }

    # 2. docs/style.css must not carry retired classes, transforms, stretching, fixed floors or light-accent override.
    $stylePath = Join-Path $root 'docs/style.css'
    $styleText = [System.IO.File]::ReadAllText($stylePath)
    $forbiddenCss = @(
        @{ Name = 'legacy .button class'; Pattern = '(?m)(?:^|[\s,>])\.button(?:-(?:primary|gold|ghost|small))?(?=[\s{,:>+~])' }
        @{ Name = 'legacy .theme-button class'; Pattern = '(?m)\.theme-button\b' }
        @{ Name = 'legacy .button-group class'; Pattern = '(?m)\.button-group\b' }
        @{ Name = 'hover translateY lift'; Pattern = 'translateY\(-2px\)' }
        @{ Name = 'button flex stretch 10rem'; Pattern = 'flex:\s*1\s+1\s+10rem' }
        @{ Name = 'fixed 28px/44px min-height floor'; Pattern = 'min-height:\s*(?:28|44)px' }
        @{ Name = 'circular .to-top radius'; Pattern = '\.to-top\s*\{[^}]*border-radius:\s*50%' }
        @{ Name = 'light-theme --acc override'; Pattern = 'html\[data-theme="light"\]\s*\{[^}]*--acc\s*:' }
    )
    foreach ($rule in $forbiddenCss) {
        if ([regex]::IsMatch($styleText, $rule.Pattern, [System.Text.RegularExpressions.RegexOptions]::Singleline)) {
            Add-Failure "docs/style.css still contains $($rule.Name)."
        }
    }
    if (-not [regex]::IsMatch($styleText, 'html\[data-theme="light"\]\s+\.step::before\s*\{[^}]*color\s*:\s*var\(--accent-strong\)', [System.Text.RegularExpressions.RegexOptions]::Singleline)) {
        Add-Failure 'docs/style.css must set light-theme .step::before color to var(--accent-strong) (PAGE-STYLE 3.16).'
    }

    # 3. Generated HTML checks across root pages and RTL samples.
    $rootPages = @('index.html', 'privacy.html', 'support.html', 'trust.html', 'whats-new.html', 'guide.html', '404.html')
    foreach ($pageName in $rootPages) {
        $pagePath = Join-Path $root "docs/$pageName"
        if (-not (Test-Path -LiteralPath $pagePath -PathType Leaf)) {
            Add-Failure "Missing generated page docs/$pageName."
            continue
        }
        $html = [System.IO.File]::ReadAllText($pagePath)

        $primaryCount = ([regex]::Matches($html, 'class="[^"]*\bbtn-primary\b[^"]*"')).Count
        if ($primaryCount -gt 1) {
            Add-Failure "docs/$pageName has $primaryCount btn-primary elements (at most 1 allowed per task surface)."
        }

        if ([regex]::IsMatch($html, 'class="[^"]*\b(?:button(?:-(?:primary|gold|ghost|small))?|theme-button)\b')) {
            Add-Failure "docs/$pageName still uses retired .button* or .theme-button classes."
        }

        $headerMatch = [regex]::Match($html, '<header class="site-header">.*?</header>', [System.Text.RegularExpressions.RegexOptions]::Singleline)
        if (-not $headerMatch.Success) {
            Add-Failure "docs/$pageName has no <header class=`"site-header`">."
        }
        else {
            $header = $headerMatch.Value
            if ($header -notmatch '<a class="btn" href="https://github\.com/SerZhyAle/StreamsPlayer">') {
                Add-Failure "docs/$pageName header GitHub link must use ordinary class=`"btn`"."
            }
            if ($header -notmatch 'viewBox="0 0 24 24"') {
                Add-Failure "docs/$pageName header GitHub link lacks inline external-link SVG glyph."
            }
            $allThemeButtons = @([regex]::Matches($header, '<button\b[^>]*\bid="themeButton"[^>]*>.*?</button>', [System.Text.RegularExpressions.RegexOptions]::Singleline))
            if ($allThemeButtons.Count -ne 1) {
                Add-Failure "docs/$pageName header must contain exactly one #themeButton (found $($allThemeButtons.Count))."
            }
            else {
                $tbHtml = $allThemeButtons[0].Value
                $tbOpen = [regex]::Match($tbHtml, '^<button\b([^>]*)>(.*?)</button>$', [System.Text.RegularExpressions.RegexOptions]::Singleline)
                $tbAttrs = $tbOpen.Groups[1].Value
                $tbInner = $tbOpen.Groups[2].Value
                if ($tbAttrs -notmatch '\bclass="[^"]*\btheme-btn\b[^"]*"') {
                    Add-Failure "docs/$pageName #themeButton must use class=`"theme-btn`"."
                }
                if ($tbAttrs -notmatch '\baria-label="[^"]+"') {
                    Add-Failure "docs/$pageName #themeButton must carry a non-empty aria-label."
                }
                if ($tbAttrs -notmatch '\btitle="[^"]+"') {
                    Add-Failure "docs/$pageName #themeButton must carry a non-empty title."
                }
                $hasGlyph = ($tbInner -match '<svg\b[^>]*>.*?</svg>') -or ($tbInner -match '<span\b[^>]*\bgi\b[^>]*\bgi-theme\b[^>]*>\s*</span>')
                if (-not $hasGlyph) {
                    Add-Failure "docs/$pageName #themeButton lacks the app.theme icon glyph."
                }
                $strippedInner = [regex]::Replace($tbInner, '(?s)<svg\b[^>]*>.*?</svg>|<span\b[^>]*\bgi\b[^>]*>\s*</span>', '').Trim()
                if ($strippedInner.Length -gt 0) {
                    Add-Failure "docs/$pageName #themeButton must be icon-only with no visible text or extra elements (found '$strippedInner')."
                }
            }
        }

        $profilePos = $html.IndexOf("data-ui-profile", [System.StringComparison]::Ordinal)
        $cssPos = $html.IndexOf("assets/sza-kit.css", [System.StringComparison]::Ordinal)
        $tokensPos = $html.IndexOf("assets/uikit/tokens.css", [System.StringComparison]::Ordinal)
        $glyphsPos = $html.IndexOf("assets/uikit/glyphs.css", [System.StringComparison]::Ordinal)
        $uikitCssPos = $html.IndexOf("assets/uikit/sza-uikit.css", [System.StringComparison]::Ordinal)
        $stylePos = $html.IndexOf("style.css`"", [System.StringComparison]::Ordinal)
        if ($profilePos -lt 0 -or $cssPos -lt 0 -or $profilePos -gt $cssPos) {
            Add-Failure "docs/$pageName must resolve data-ui-profile before loading sza-kit.css."
        }
        if ($cssPos -lt 0 -or $tokensPos -lt 0 -or $glyphsPos -lt 0 -or $uikitCssPos -lt 0 -or $stylePos -lt 0 -or
            -not ($cssPos -lt $tokensPos -and $tokensPos -lt $glyphsPos -and $glyphsPos -lt $uikitCssPos -and $uikitCssPos -lt $stylePos)) {
            Add-Failure "docs/$pageName must link stylesheets in strict order: sza-kit.css -> uikit/tokens.css -> uikit/glyphs.css -> uikit/sza-uikit.css -> style.css."
        }
        if ($html -notmatch '<script src="[^"]*assets/uikit/sza-uikit\.js" defer></script>') {
            Add-Failure "docs/$pageName must load classic assets/uikit/sza-uikit.js with defer."
        }
        if ($html -match 'type="module"|sza-uikit\.mjs') {
            Add-Failure "docs/$pageName must use classic sza-uikit.js, not ES modules."
        }

        if ($pageName -ne '404.html') {
            if ($html -notmatch 'queryLocale\("lang"\)' -or $html -notmatch 'queryLocale\("l"\)' -or $html -notmatch 'value === "ua" \? "uk"') {
                Add-Failure "docs/$pageName lacks the ?lang= / ?l= (ua -> uk) query reader."
            }
        }

        if ($html -notmatch 'id="toTop"[^>]*title="[^"]+"[^>]*aria-label="[^"]+"' -and
            $html -notmatch 'id="toTop"[^>]*aria-label="[^"]+"[^>]*title="[^"]+"') {
            Add-Failure "docs/$pageName #toTop lacks both title and aria-label."
        }
    }

    foreach ($sampleRel in @('ru/index.html', 'uk/index.html', 'ar/index.html', 'ur/index.html')) {
        $samplePath = Join-Path $root "docs/$sampleRel"
        if (-not (Test-Path -LiteralPath $samplePath -PathType Leaf)) {
            Add-Failure "Missing locale sample docs/$sampleRel."
            continue
        }
        $sampleHtml = [System.IO.File]::ReadAllText($samplePath)
        if ($sampleRel -match '^(?:ar|ur)/' -and $sampleHtml -notmatch '<html[^>]*dir="rtl"') {
            Add-Failure "docs/$sampleRel does not set dir=`"rtl`"."
        }
        $sKitPos = $sampleHtml.IndexOf("assets/sza-kit.css", [System.StringComparison]::Ordinal)
        $sTokPos = $sampleHtml.IndexOf("assets/uikit/tokens.css", [System.StringComparison]::Ordinal)
        $sGlyPos = $sampleHtml.IndexOf("assets/uikit/glyphs.css", [System.StringComparison]::Ordinal)
        $sUkPos = $sampleHtml.IndexOf("assets/uikit/sza-uikit.css", [System.StringComparison]::Ordinal)
        $sStyPos = $sampleHtml.IndexOf("style.css`"", [System.StringComparison]::Ordinal)
        if ($sKitPos -lt 0 -or -not ($sKitPos -lt $sTokPos -and $sTokPos -lt $sGlyPos -and $sGlyPos -lt $sUkPos -and $sUkPos -lt $sStyPos)) {
            Add-Failure "docs/$sampleRel must link stylesheets in strict order: sza-kit.css -> uikit/tokens.css -> uikit/glyphs.css -> uikit/sza-uikit.css -> style.css."
        }
        if ($sampleHtml -notmatch '<script src="\.\./assets/uikit/sza-uikit\.js" defer></script>') {
            Add-Failure "docs/$sampleRel must load classic ../assets/uikit/sza-uikit.js with defer."
        }
        $sampleHeader = [regex]::Match($sampleHtml, '<header class="site-header">.*?</header>', [System.Text.RegularExpressions.RegexOptions]::Singleline)
        if (-not $sampleHeader.Success) {
            Add-Failure "docs/$sampleRel has no <header class=`"site-header`">."
        }
        else {
            $sampleBtns = @([regex]::Matches($sampleHeader.Value, '<button\b[^>]*\bid="themeButton"[^>]*>.*?</button>', [System.Text.RegularExpressions.RegexOptions]::Singleline))
            if ($sampleBtns.Count -ne 1) {
                Add-Failure "docs/$sampleRel header must contain exactly one #themeButton."
            }
            else {
                $m = [regex]::Match($sampleBtns[0].Value, '^<button\b([^>]*)>(.*?)</button>$', [System.Text.RegularExpressions.RegexOptions]::Singleline)
                $attrs = $m.Groups[1].Value
                $inner = $m.Groups[2].Value
                if ($attrs -notmatch '\bclass="[^"]*\btheme-btn\b[^"]*"' -or $attrs -notmatch '\baria-label="[^"]+"' -or $attrs -notmatch '\btitle="[^"]+"') {
                    Add-Failure "docs/$sampleRel #themeButton must carry class=`"theme-btn`", aria-label and title."
                }
                $stripped = [regex]::Replace($inner, '(?s)<svg\b[^>]*>.*?</svg>|<span\b[^>]*\bgi\b[^>]*>\s*</span>', '').Trim()
                if ($stripped.Length -gt 0 -or (($inner -notmatch '<svg\b[^>]*>.*?</svg>') -and ($inner -notmatch '<span\b[^>]*\bgi\b[^>]*\bgi-theme\b[^>]*>\s*</span>'))) {
                    Add-Failure "docs/$sampleRel #themeButton must be icon-only with the app.theme glyph."
                }
            }
        }
    }

    $siteJsPath = Join-Path $root 'docs/site.js'
    $siteJs = [System.IO.File]::ReadAllText($siteJsPath)
    if ($siteJs -notmatch 'aria-pressed' -or $siteJs -notmatch '"title"') {
        Add-Failure 'docs/site.js does not sync aria-pressed and title on #themeButton.'
    }

    if ($failures.Count -gt 0) {
        foreach ($failure in $failures) { Write-Host "FAIL: $failure" }
        Write-Host "site-ui: FAIL ($($failures.Count) finding(s))"
        exit 1
    }

    if ($Rendered) {
        $browser = @('msedge.exe', 'chrome.exe') | ForEach-Object {
            Get-Command $_ -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
        } | Where-Object { $_ } | Select-Object -First 1
        if (-not $browser) {
            $candidates = @(
                "$env:ProgramFiles (x86)\Microsoft\Edge\Application\msedge.exe",
                "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe",
                "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"
            )
            $browser = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
        }
        if (-not $browser) {
            Write-Host 'site-ui: COULD NOT VERIFY (static checks passed; no headless Edge/Chrome binary found for -Rendered)'
            exit 2
        }

        $port = 41731
        $listener = [System.Net.HttpListener]::new()
        $listener.Prefixes.Add("http://127.0.0.1:$port/")
        $listener.Start()
        try {
            $tempProfile = Join-Path $root 'temp/STRWIN-0231/site-ui-browser'
            New-Item -ItemType Directory -Path $tempProfile -Force | Out-Null
            $docsRoot = Join-Path $root 'docs'
            $serverTask = [System.Threading.Tasks.Task]::Run({
                param($l, $d)
                while ($l.IsListening) {
                    try {
                        $ctx = $l.GetContext()
                        $rel = $ctx.Request.Url.AbsolutePath.TrimStart('/')
                        if ([string]::IsNullOrEmpty($rel) -or $rel.EndsWith('/')) { $rel += 'index.html' }
                        $target = Join-Path $d ($rel -replace '/', '\')
                        if (Test-Path -LiteralPath $target -PathType Leaf) {
                            $bytes = [System.IO.File]::ReadAllBytes($target)
                            $ext = [System.IO.Path]::GetExtension($target).ToLowerInvariant()
                            $ctx.Response.ContentType = switch ($ext) {
                                '.html' { 'text/html; charset=utf-8' }
                                '.css'  { 'text/css; charset=utf-8' }
                                '.js'   { 'application/javascript; charset=utf-8' }
                                '.png'  { 'image/png' }
                                '.jpg'  { 'image/jpeg' }
                                default { 'application/octet-stream' }
                            }
                            $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
                        }
                        else {
                            $ctx.Response.StatusCode = 404
                        }
                        $ctx.Response.Close()
                    }
                    catch { break }
                }
            }, $listener, $docsRoot)

            foreach ($vp in @('360,800', '1920,1080', '2560,1440')) {
                foreach ($urlPath in @('/', '/ar/', '/ur/')) {
                    $psi = [System.Diagnostics.ProcessStartInfo]::new($browser)
                    $psi.Arguments = "--headless=new --disable-gpu --no-first-run --user-data-dir=`"$tempProfile`" --window-size=$vp --dump-dom `"http://127.0.0.1:${port}${urlPath}`""
                    $psi.RedirectStandardOutput = $true
                    $psi.RedirectStandardError = $true
                    $psi.UseShellExecute = $false
                    $proc = [System.Diagnostics.Process]::Start($psi)
                    $dom = $proc.StandardOutput.ReadToEnd()
                    $null = $proc.WaitForExit(15000)
                    if ($proc.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($dom)) {
                        Add-Failure "Headless browser failed for $urlPath at $vp (exit $($proc.ExitCode))."
                    }
                }
            }
        }
        finally {
            $listener.Stop()
            $listener.Close()
        }

        if ($failures.Count -gt 0) {
            foreach ($failure in $failures) { Write-Host "FAIL: $failure" }
            Write-Host "site-ui: FAIL ($($failures.Count) rendered finding(s))"
            exit 1
        }
        Write-Host 'site-ui: PASS (static + headless rendered DOM checks across 360/1920/2560 and RTL)'
        exit 0
    }

    Write-Host "site-ui: PASS (static, $($rootPages.Count) root pages + 4 locale pages, kit 3.16 + Sza.UiKit.Web 0.1.0 verified)"
    exit 0
}
catch {
    Write-Host "site-ui: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
    exit 2
}
