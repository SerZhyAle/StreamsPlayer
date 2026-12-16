<#
    SP-0034: the shipped interface languages, for PowerShell tooling.

    There is exactly one declaration of the language list - StreamsPlayer.Core's InterfaceLanguages
    registry (src/StreamsPlayer.Core/InterfaceLanguages.cs). This file does not restate it; it loads
    the built Core assembly and reads it, so the site generator, the Store listing builder and the
    screenshot pipeline all derive from the same source the application uses. Adding a fourteenth
    language means editing the registry and nothing else.

    The endonyms come from the shipped English dictionary (Localization.en.xaml, the Language* keys),
    which is the other place they already exist. Nothing here holds a copy of either.

    Dot-source it:
        . "$PSScriptRoot/../InterfaceLanguages.ps1"
        $languages = Get-InterfaceLanguages
#>

# Deliberately no Set-StrictMode here: this file is dot-sourced, so a mode set at its top level would
# silently change the calling script's rules. Each consuming script sets its own.

function Get-RepositoryRoot {
    return (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
}

function Resolve-CoreAssemblyPath {
    <#
        SP-0133: which built StreamsPlayer.Core.dll a tool reads. Pinned, it is that configuration's build or
        nothing. Unpinned, it is the most recently written of the Release and Debug builds - a fixed
        Release-first order read a stale Release build over the Debug build made a minute ago, so a registry
        edit the developer had just compiled was silently absent from what the tool produced.
    #>
    [CmdletBinding()]
    param(
        [ValidateSet('Release', 'Debug')] [string] $Configuration,
        # Optional path to a pushed StreamsPlayer.Core.dll or folder containing it (stage runs).
        [string] $AssemblyPath = '',
        # What the caller reads the assembly for; it only shapes the error.
        [string] $Purpose = 'The value is read from the built assembly'
    )

    $root = Get-RepositoryRoot
    if (-not [string]::IsNullOrWhiteSpace($AssemblyPath)) {
        $candidatePath = if ([System.IO.Path]::IsPathRooted($AssemblyPath)) { $AssemblyPath } else { Join-Path $root $AssemblyPath }
        if (Test-Path -LiteralPath $candidatePath -PathType Container) {
            $candidatePath = Join-Path $candidatePath 'StreamsPlayer.Core.dll'
        }
        if (-not (Test-Path -LiteralPath $candidatePath -PathType Leaf)) {
            throw "StreamsPlayer.Core.dll not found at '$candidatePath'. $Purpose"
        }
        $resolvedPath = (Resolve-Path -LiteralPath $candidatePath).ProviderPath
        Write-Verbose "StreamsPlayer.Core: $resolvedPath"
        return $resolvedPath
    }

    $configurations = if ($Configuration) { @($Configuration) } else { @('Release', 'Debug') }
    $found = @(foreach ($candidate in $configurations) {
        $path = Join-Path $root "src/StreamsPlayer.Core/bin/$candidate/net10.0/StreamsPlayer.Core.dll"
        if (Test-Path -LiteralPath $path) { Get-Item -LiteralPath $path }
    })

    if ($found.Count -eq 0) {
        throw "StreamsPlayer.Core.dll not found under src/StreamsPlayer.Core/bin ($($configurations -join ', ')). " +
              "$Purpose, so build first: dotnet build StreamsPlayer.sln -c Release"
    }

    $chosen = $found | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    Write-Verbose "StreamsPlayer.Core: $($chosen.FullName) ($($chosen.LastWriteTime))"
    return $chosen.FullName
}

function Get-InterfaceLanguages {
    [CmdletBinding()]
    param(
        # Which build of StreamsPlayer.Core to read. Unpinned, the most recently built one (SP-0133).
        [ValidateSet('Release', 'Debug')] [string] $Configuration,
        # Optional path to a pushed StreamsPlayer.Core.dll or folder containing it (stage runs).
        [string] $CoreAssemblyPath = '',
        # Optional folder holding Localization.*.xaml when running without src/StreamsPlayer.App (stage runs).
        [string] $DictionariesDirectory = '',
        # Skip reading Localization.en.xaml endonyms when only language/locale codes are needed.
        [switch] $NoEndonyms
    )

    $root = Get-RepositoryRoot
    $pinned = @{}
    if ($Configuration) { $pinned['Configuration'] = $Configuration }
    if (-not [string]::IsNullOrWhiteSpace($CoreAssemblyPath)) { $pinned['AssemblyPath'] = $CoreAssemblyPath }
    $assemblyPath = Resolve-CoreAssemblyPath @pinned `
        -Purpose 'The language registry is read from the built assembly'

    # Load from bytes rather than LoadFrom: LoadFrom locks the file, and a later dotnet build in the
    # same session would fail with the assembly still held open.
    $assembly = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($assemblyPath))
    $registry = $assembly.GetType('StreamsPlayer.Core.InterfaceLanguages', $true)
    $entries = $registry.GetProperty('All').GetValue($null)

    if (-not $entries -or $entries.Count -eq 0) {
        throw "InterfaceLanguages.All is empty in $assemblyPath - the registry did not load."
    }

    $endonyms = if ($NoEndonyms) { $null } else { Get-LanguageEndonym -Root $root -DictionariesDirectory $DictionariesDirectory }

    $result = foreach ($entry in $entries) {
        $member = [string] $entry.Language
        $endonym = ''
        if (-not $NoEndonyms) {
            if (-not $endonyms.ContainsKey($member)) {
                throw "Localization.en.xaml has no Language$member key, so $member has no endonym. " +
                      'Add the key to every dictionary; the parity gate expects it too.'
            }
            $endonym = $endonyms[$member]
        }

        [pscustomobject]@{
            Language       = $member
            DictionaryCode = [string] $entry.DictionaryCode
            CultureCode    = [string] $entry.CultureCode
            ListingCode    = [string] $entry.ListingCode
            RightToLeft    = [bool] $entry.RightToLeft
            Endonym        = $endonym
        }
    }

    return @($result)
}

function Get-LanguageEndonym {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $Root,
        [string] $DictionariesDirectory = ''
    )

    $dictDir = if ([string]::IsNullOrWhiteSpace($DictionariesDirectory)) {
        Join-Path $Root 'src/StreamsPlayer.App'
    } elseif ([System.IO.Path]::IsPathRooted($DictionariesDirectory)) {
        $DictionariesDirectory
    } else {
        Join-Path $Root $DictionariesDirectory
    }
    $dictionary = Join-Path $dictDir 'Localization.en.xaml'
    if (-not (Test-Path -LiteralPath $dictionary)) {
        throw "English dictionary not found: $dictionary"
    }

    $endonyms = @{}
    $xml = [xml] (Get-Content -LiteralPath $dictionary -Raw -Encoding utf8)
    foreach ($node in $xml.DocumentElement.ChildNodes) {
        if ($node.NodeType -ne 'Element') { continue }
        $key = $node.GetAttribute('Key', 'http://schemas.microsoft.com/winfx/2006/xaml')
        # Language, LanguageFilterName and LanguagePickerName are ordinary strings, not endonyms; only
        # Language<EnumMember> keys are, and Get-InterfaceLanguages asks for exactly those.
        if ($key -like 'Language?*') { $endonyms[$key.Substring(8)] = $node.InnerText }
    }

    return $endonyms
}
