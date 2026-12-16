<#
.SYNOPSIS
  Write the per-submission "What's new" into the ReleaseNotes row of a Partner Center listing export.

.DESCRIPTION
  Thin entry point over build-store-listing-csv.ps1 -ReleaseNotesOnly. Reads the Partner Center
  listing export, verifies every shipped interface language from tools/InterfaceLanguages.ps1 is
  present, fills ReleaseNotes for all thirteen shipped languages (authored en-us, ru, and uk plus
  any per-language <version>.<code>.txt files, falling back to en-us for the rest), enforces the
  1500-character CRLF-normalised limit and Assert-ListingCsvDialect (UTF-8 without BOM, CRLF
  everywhere, no trailing newline), and writes the Partner Center import CSV.

  Output defaults to publishing/msix/dist/store-listing-import.csv.

.EXAMPLE
  # Partner Center -> Store listings -> Export listing, then:
  pwsh -NoProfile -File tools/store/write-release-notes.ps1 `
    -Export ~/Downloads/listingData-9NBTD5SXB8TB-<id>.csv -Version 26.0806.2225

  Reads publishing/msix/listing/release-notes/<version>.<code>.txt and writes
  publishing/msix/dist/store-listing-import.csv.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Export,
    # Picks up publishing/msix/listing/release-notes/<Version>.<code>.txt for shipped languages.
    [string] $Version,
    [string] $Out,
    [string] $ReleaseNotesDirectory,
    [string] $NotesEn,
    [string] $NotesRu,
    [string] $NotesUk,
    [switch] $AllowMissingLanguages
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$forward = @{
    Export           = $Export
    ReleaseNotesOnly = $true
}
if ($Version) { $forward['ReleaseNotesVersion'] = $Version }
if ($Out) { $forward['Out'] = $Out }
if ($ReleaseNotesDirectory) { $forward['ReleaseNotesDirectory'] = $ReleaseNotesDirectory }
if ($NotesEn) { $forward['NotesEn'] = $NotesEn }
if ($NotesRu) { $forward['NotesRu'] = $NotesRu }
if ($NotesUk) { $forward['NotesUk'] = $NotesUk }
if ($AllowMissingLanguages) { $forward['AllowMissingLanguages'] = $true }

& (Join-Path $PSScriptRoot 'build-store-listing-csv.ps1') @forward
exit $LASTEXITCODE
