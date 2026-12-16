#requires -Version 7.0
<#
.SYNOPSIS
  STRWIN-0353: fast static guard verifying StreamsPlayer consumes Sza.UiKit as a pinned
  versioned NuGet package from the repo-local feed, keeps Core/Cli isolated, and wires
  StreamsPlayerKitHost + KitApp bootstrap additively in App.xaml.cs.

.NOTES
  Exit codes (CHECK-VERDICT):
    0 - PASS
    1 - FAIL
    2 - COULD NOT VERIFY
#>
[CmdletBinding()]
param(
    [string] $Root = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Root)) {
    $Root = Split-Path -Parent $PSScriptRoot
}
$Root = [IO.Path]::GetFullPath($Root)
. (Join-Path $PSScriptRoot 'FileDoCli.ps1')

$PinnedChecksums = @{
    '0.10.0' = @{
        Length = 382339L
        Sha256 = 'A7A027164ECB9D294544AFA22FCAE0C3D584386D05D86388DC85F006F657FAE1'
    }
}

$run = 0
$failures = [System.Collections.Generic.List[string]]::new()

function Check([bool] $Condition, [string] $Name, [string] $Detail) {
    $script:run++
    if (-not $Condition) {
        $script:failures.Add("$Name | $Detail")
    }
}

function Read-RepoText([string] $RelativePath) {
    $full = Join-Path $Root $RelativePath
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        return $null
    }
    return [IO.File]::ReadAllText($full)
}

try {
    $requiredAnchors = @(
        'src/StreamsPlayer.App/StreamsPlayer.App.csproj',
        'src/StreamsPlayer.Core/StreamsPlayer.Core.csproj',
        'src/StreamsPlayer.Cli/StreamsPlayer.Cli.csproj',
        '.gitattributes',
        '.gitignore',
        'src/StreamsPlayer.App/App.xaml.cs'
    )
    foreach ($rel in $requiredAnchors) {
        $full = Join-Path $Root $rel
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
            Write-Host "uikit-consumption: COULD NOT VERIFY (missing required input: $rel)"
            exit 2
        }
    }

    $appCsproj = Read-RepoText 'src/StreamsPlayer.App/StreamsPlayer.App.csproj'
    $coreCsproj = Read-RepoText 'src/StreamsPlayer.Core/StreamsPlayer.Core.csproj'
    $cliCsproj = Read-RepoText 'src/StreamsPlayer.Cli/StreamsPlayer.Cli.csproj'
    $gitAttributes = Read-RepoText '.gitattributes'
    $gitIgnore = Read-RepoText '.gitignore'
    $appStartup = Read-RepoText 'src/StreamsPlayer.App/App.xaml.cs'

    # 1. Pinned PackageReference in StreamsPlayer.App.csproj
    $pkgMatch = [regex]::Match($appCsproj, '<PackageReference\s+Include="Sza\.UiKit"\s+Version="([^"]+)"')
    Check $pkgMatch.Success 'app-uikit-package-ref' 'src/StreamsPlayer.App/StreamsPlayer.App.csproj must declare PackageReference Include="Sza.UiKit" Version="..."'
    if ($pkgMatch.Success) {
        $kitVersion = $pkgMatch.Groups[1].Value.Trim()
        $isPinned = ($kitVersion -notmatch '[\*\[\]\(\),]') -and ($kitVersion -match '^\d+\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?$')
        Check $isPinned 'app-uikit-version-pinned' "Sza.UiKit Version '$kitVersion' must be pinned to a concrete semver"
        if ($isPinned) {
            $nupkgRel = "packages/uikit/Sza.UiKit.$kitVersion.nupkg"
            $nupkgFull = Join-Path $Root $nupkgRel
            $nupkgExists = Test-Path -LiteralPath $nupkgFull -PathType Leaf
            Check $nupkgExists 'repo-local-nupkg-exists' "missing $nupkgRel"
            if ($nupkgExists) {
                $len = (Get-Item -LiteralPath $nupkgFull).Length
                Check ($len -gt 0) 'repo-local-nupkg-nonempty' "$nupkgRel is empty"
                $hasPinnedChecksum = $PinnedChecksums.ContainsKey($kitVersion)
                Check $hasPinnedChecksum 'repo-local-nupkg-pinned' "$nupkgRel version '$kitVersion' has no entry in `$PinnedChecksums"
                if ($hasPinnedChecksum) {
                    $expected = $PinnedChecksums[$kitVersion]
                    $actualSha = Get-FileDoSha256 -Path $nupkgFull -Upper
                    Check ($len -eq $expected.Length -and $actualSha -eq $expected.Sha256) 'repo-local-nupkg-checksum' "$nupkgRel expected length=$($expected.Length) sha256=$($expected.Sha256), actual length=$len sha256=$actualSha"
                }
            }
        }
    }

    # 2. .gitattributes and .gitignore
    Check ([regex]::IsMatch($gitAttributes, '(?m)^\*\.nupkg\s+binary\s*$')) 'gitattributes-nupkg-binary' '.gitattributes must declare "*.nupkg binary"'

    $ignoreLines = @($gitIgnore -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') })
    $blocksNupkg = @($ignoreLines | Where-Object { $_ -in @('*.nupkg', 'packages/', '/packages/', 'packages/uikit', 'packages/uikit/', 'packages/uikit/*.nupkg') }).Count -gt 0
    $hasFeedUnignore = @($ignoreLines | Where-Object { $_ -in @('!packages/uikit/*.nupkg', '!packages/uikit/', '!packages/') }).Count -gt 0
    Check ((-not $blocksNupkg) -or $hasFeedUnignore) 'gitignore-allows-uikit-nupkg' '.gitignore excludes packages/uikit/*.nupkg without a negation rule'

    # 3. Additive nuget.config with relative packages\uikit feed and zero P: / FastMediaSorter_Lite
    $nugetConfigText = Read-RepoText 'nuget.config'
    Check ($null -ne $nugetConfigText) 'nuget-config-exists' 'missing repo-root nuget.config'
    if ($null -ne $nugetConfigText) {
        $xmlParsed = $false
        [xml] $nugetXml = $null
        try {
            $nugetXml = [xml] $nugetConfigText
            $xmlParsed = $true
        }
        catch {
            $xmlParsed = $false
        }
        Check $xmlParsed 'nuget-config-valid-xml' 'nuget.config must be well-formed XML'
        if ($xmlParsed) {
            $clearNodes = @($nugetXml.SelectNodes('//packageSources/clear'))
            Check ($clearNodes.Count -eq 0) 'nuget-config-additive' 'nuget.config <packageSources> must not contain <clear/>'
            $sources = @($nugetXml.SelectNodes('//packageSources/add') | ForEach-Object { $_.GetAttribute('value') })
            Check ($sources -contains 'https://api.nuget.org/v3/index.json') 'nuget-config-nuget-org' 'nuget.config must register https://api.nuget.org/v3/index.json'
            Check (($sources -contains 'packages\uikit') -or ($sources -contains 'packages/uikit')) 'nuget-config-local-feed' 'nuget.config must register relative packages\uikit'

            $localSourceNodes = @($nugetXml.SelectNodes('//packageSources/add') | Where-Object { $_.GetAttribute('value') -in @('packages\uikit', 'packages/uikit') })
            $localSourceKey = if ($localSourceNodes.Count -gt 0) { $localSourceNodes[0].GetAttribute('key') } else { '' }
            $nugetOrgNodes = @($nugetXml.SelectNodes('//packageSources/add') | Where-Object { $_.GetAttribute('value') -eq 'https://api.nuget.org/v3/index.json' })
            $nugetOrgKey = if ($nugetOrgNodes.Count -gt 0) { $nugetOrgNodes[0].GetAttribute('key') } else { '' }

            $mappingNode = $nugetXml.SelectSingleNode('//packageSourceMapping')
            Check ($null -ne $mappingNode) 'nuget-config-source-mapping-exists' 'nuget.config must declare <packageSourceMapping> so Sza.* resolves only from the repo-local feed'
            if ($null -ne $mappingNode) {
                $mappedSources = @($mappingNode.SelectNodes('packageSource'))
                $localMappedPatterns = @($mappedSources | Where-Object { $_.GetAttribute('key') -eq $localSourceKey } | ForEach-Object { @($_.SelectNodes('package') | ForEach-Object { $_.GetAttribute('pattern') }) })
                $localMapsUiKit = ($localMappedPatterns -contains 'Sza.*') -or ($localMappedPatterns -contains 'Sza.UiKit')
                Check $localMapsUiKit 'nuget-config-source-mapping-uikit-local' "packageSourceMapping must map Sza.* (or Sza.UiKit) to '$localSourceKey'"

                $foreignUiKitSources = [System.Collections.Generic.List[string]]::new()
                foreach ($ms in $mappedSources) {
                    $msKey = $ms.GetAttribute('key')
                    if ($msKey -eq $localSourceKey) { continue }
                    $patterns = @($ms.SelectNodes('package') | ForEach-Object { $_.GetAttribute('pattern') })
                    foreach ($pat in $patterns) {
                        if ($pat -eq 'Sza.*' -or $pat -eq 'Sza.UiKit' -or $pat -like 'Sza.UiKit*') {
                            $foreignUiKitSources.Add("$msKey($pat)")
                        }
                    }
                }
                Check ($foreignUiKitSources.Count -eq 0) 'nuget-config-source-mapping-no-foreign-uikit' ("Non-local packageSource maps Sza.UiKit: " + ($foreignUiKitSources -join ', '))

                $nugetOrgPatterns = @($mappedSources | Where-Object { $_.GetAttribute('key') -eq $nugetOrgKey } | ForEach-Object { @($_.SelectNodes('package') | ForEach-Object { $_.GetAttribute('pattern') }) })
                Check ($nugetOrgPatterns -contains '*') 'nuget-config-source-mapping-nuget-wildcard' "packageSourceMapping must map '*' to '$nugetOrgKey'"
            }
        }
        Check ($nugetConfigText -notmatch '(?<![A-Za-z])[A-Za-z]:[/\\]' -and $nugetConfigText -notmatch 'FastMediaSorter_Lite') 'nuget-config-no-machine-paths' 'nuget.config must not contain drive letters or FastMediaSorter_Lite paths'
    }

    # 4. Zero ProjectReference to Sza.UiKit or FastMediaSorter_Lite across repo projects/solutions
    $prunedDirs = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($d in @('bin', 'obj', '.git', 'packages', 'temp', 'tmp', 'PLAN', 'dist', 'stage', '.vs')) {
        [void] $prunedDirs.Add($d)
    }
    $stack = [System.Collections.Generic.Stack[string]]::new()
    $stack.Push($Root)
    $projectRefLeaks = [System.Collections.Generic.List[string]]::new()
    while ($stack.Count -gt 0) {
        $dir = $stack.Pop()
        $di = [IO.DirectoryInfo]::new($dir)
        foreach ($entry in $di.EnumerateFileSystemInfos()) {
            $attrs = $entry.Attributes
            if (($attrs -band [IO.FileAttributes]::Directory) -ne 0) {
                if (($attrs -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
                if ($prunedDirs.Contains($entry.Name)) { continue }
                $stack.Push($entry.FullName)
            }
            elseif ($entry.Extension -in '.csproj', '.vbproj', '.sln') {
                $content = [IO.File]::ReadAllText($entry.FullName)
                if ([regex]::IsMatch($content, 'Sza\.UiKit\.(?:vb|cs)proj|FastMediaSorter_Lite', 'IgnoreCase')) {
                    $projectRefLeaks.Add([IO.Path]::GetRelativePath($Root, $entry.FullName).Replace('\', '/'))
                }
            }
        }
    }
    Check ($projectRefLeaks.Count -eq 0) 'zero-uikit-project-reference' ("Project/solution references Sza.UiKit source or FastMediaSorter_Lite: " + ($projectRefLeaks -join ', '))

    # 5. Core and Cli remain Sza.UiKit-free
    $coreCliLeaks = [System.Collections.Generic.List[string]]::new()
    if ([regex]::IsMatch($coreCsproj, 'Sza\.UiKit', 'IgnoreCase')) { $coreCliLeaks.Add('src/StreamsPlayer.Core/StreamsPlayer.Core.csproj') }
    if ([regex]::IsMatch($cliCsproj, 'Sza\.UiKit', 'IgnoreCase')) { $coreCliLeaks.Add('src/StreamsPlayer.Cli/StreamsPlayer.Cli.csproj') }
    foreach ($sub in 'src/StreamsPlayer.Core', 'src/StreamsPlayer.Cli') {
        $subDir = Join-Path $Root $sub
        if (Test-Path -LiteralPath $subDir -PathType Container) {
            foreach ($cs in Get-ChildItem -LiteralPath $subDir -Filter '*.cs' -File) {
                if ([regex]::IsMatch([IO.File]::ReadAllText($cs.FullName), 'Sza\.UiKit', 'IgnoreCase')) {
                    $coreCliLeaks.Add([IO.Path]::GetRelativePath($Root, $cs.FullName).Replace('\', '/'))
                }
            }
        }
    }
    Check ($coreCliLeaks.Count -eq 0) 'core-cli-uikit-free' ("Core/Cli reference Sza.UiKit: " + ($coreCliLeaks -join ', '))

    # 6. Host adapter, bootstrap, and additive App.xaml.cs wiring
    $hostText = Read-RepoText 'src/StreamsPlayer.App/StreamsPlayerKitHost.cs'
    Check ($null -ne $hostText) 'kit-host-exists' 'missing src/StreamsPlayer.App/StreamsPlayerKitHost.cs'
    if ($null -ne $hostText) {
        $implementsAll = ($hostText -match '\bIKitHost\b') -and ($hostText -match '\bIKitPaletteBridge\b') -and ($hostText -match '\bIKitGlyphProvider\b')
        Check $implementsAll 'kit-host-interfaces' 'StreamsPlayerKitHost must implement IKitHost, IKitPaletteBridge, and IKitGlyphProvider'
        $noSvgParseOrClear = ($hostText -notmatch '\bXDocument\b|\bXmlDocument\b|MergedDictionaries\.Clear\s*\(')
        Check $noSvgParseOrClear 'kit-host-no-svg-parse-or-clear' 'StreamsPlayerKitHost must not parse SVG XML or clear MergedDictionaries'
    }

    $bootstrapText = Read-RepoText 'src/StreamsPlayer.App/StreamsPlayerKitBootstrap.cs'
    Check (($null -ne $bootstrapText) -and ($bootstrapText -match 'KitApp\.Ensure\s*\(')) 'kit-bootstrap-ensure' 'StreamsPlayerKitBootstrap.cs must call KitApp.Ensure(...)'

    $drawsIdx = $appStartup.IndexOf('if (DrawsHelpPictures)', [StringComparison]::Ordinal)
    $themeIdx = $appStartup.IndexOf('ThemeService.Initialize();', [StringComparison]::Ordinal)
    $profileIdx = $appStartup.IndexOf('UiProfileService.Initialize(', [StringComparison]::Ordinal)
    $ensureIdx = $appStartup.IndexOf('StreamsPlayerKitBootstrap.Ensure();', [StringComparison]::Ordinal)
    $mainIdx = $appStartup.IndexOf('new MainWindow(', [StringComparison]::Ordinal)
    $orderOk = ($drawsIdx -ge 0) -and ($themeIdx -gt $drawsIdx) -and ($profileIdx -gt $themeIdx) -and ($ensureIdx -gt $profileIdx) -and ($mainIdx -gt $ensureIdx)
    Check $orderOk 'app-startup-additive-order' 'App.xaml.cs must call StreamsPlayerKitBootstrap.Ensure() after DrawsHelpPictures, ThemeService.Initialize(), and UiProfileService.Initialize(...) and before new MainWindow(...)'

    if ($failures.Count -gt 0) {
        foreach ($f in $failures) { Write-Host "FAIL: $f" }
        Write-Host "uikit-consumption: FAIL (run=$run skipped=0; $($failures.Count) finding(s))"
        exit 1
    }

    Write-Host "uikit-consumption: PASS (run=$run skipped=0)"
    exit 0
}
catch {
    if ($failures.Count -gt 0) {
        foreach ($f in $failures) { Write-Host "FAIL: $f" }
        Write-Host "uikit-consumption: FAIL (run=$run skipped=0; $($failures.Count) finding(s))"
        exit 1
    }
    Write-Host "uikit-consumption: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
    exit 2
}
