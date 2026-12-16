#requires -Version 7.0
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$fixture = Join-Path $root ('temp/SP-0232/store-listing-' + [guid]::NewGuid().ToString('N'))
$deck = Join-Path $fixture 'deck'
New-Item -ItemType Directory -Force -Path $deck | Out-Null
$utf8 = [System.Text.UTF8Encoding]::new($false)
$builder = Join-Path $PSScriptRoot 'build-store-listing-csv.ps1'
$failures = [System.Collections.Generic.List[string]]::new()
$run = 0

function Check([bool] $Condition, [string] $Name) {
    $script:run++
    if (-not $Condition) { $script:failures.Add($Name); Write-Host "FAIL: $Name" }
}
function Write-Terms([int] $WordsInLastTerm = 3) {
    $terms = @(1..6 | ForEach-Object { "term$_ two three" })
    $terms += if ($WordsInLastTerm -eq 3) { 'last two three' } else { 'last two three four' }
    [System.IO.File]::WriteAllText((Join-Path $deck 'search-terms.txt'), ($terms -join "`n"), $utf8)
}
function Write-Export([string] $Name, [switch] $Bom, [switch] $RetainedOverflow) {
    $lines = @('"Field","ID","Type","default","en-us"',
        '"Description","","Text","",""', '"ShortDescription","","Text","",""')
    $lines += @(1..7 | ForEach-Object {
        $value = if ($RetainedOverflow) { "old$_ two three four" } else { '' }
        '"SearchTerm{0}","","Text","","{1}"' -f $_, $value
    })
    # An unfamiliar row and column value must survive a no-change run too.
    $lines += '"FutureField","future-id","Text","untouched","unknown value"'
    $path = Join-Path $fixture $Name
    [System.IO.File]::WriteAllText($path, ($lines -join "`r`n"), [System.Text.UTF8Encoding]::new([bool] $Bom))
    return $path
}
function Invoke-Builder([string[]] $Arguments) {
    $output = & pwsh -NoProfile -File $builder @Arguments 2>&1 | Out-String
    return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $output }
}

[System.IO.File]::WriteAllText((Join-Path $deck 'en-us.txt'), "@@Description`nDescription.`n@@ShortDescription`nShort.`n", $utf8)
[System.IO.File]::WriteAllText((Join-Path $deck 'forbidden-terms.txt'), '# no forbidden terms in fixture', $utf8)
Write-Terms
$export = Write-Export 'plain.csv'
$out = Join-Path $fixture 'result.csv'

foreach ($bom in $false, $true) {
    $source = Write-Export "roundtrip-$bom.csv" -Bom:$bom
    $result = Invoke-Builder @('-Export', $source, '-Out', $out, '-FillNothing')
    Check ($result.ExitCode -eq 0) "round trip succeeds (BOM=$bom)"
    $outBytes = [System.IO.File]::ReadAllBytes($out)
    Check (-not ($outBytes.Length -ge 3 -and $outBytes[0] -eq 239 -and $outBytes[1] -eq 187 -and $outBytes[2] -eq 191)) "round trip writes no BOM (BOM=$bom)"
    $expectedText = [System.IO.File]::ReadAllText($source).TrimStart([char] 0xFEFF).Replace("`r`n", "`n").Replace("`r", "`n")
    $actualText = [System.IO.File]::ReadAllText($out).Replace("`r`n", "`n").Replace("`r", "`n")
    Check ($expectedText -eq $actualText) "round trip matches after BOM/line-break normalisation (BOM=$bom)"
}

$arguments = @('-Export', $export, '-Out', $out, '-DeckDirectory', $deck, '-AllowMissingLanguages', '-TermsOnly')
$result = Invoke-Builder $arguments
Check ($result.ExitCode -eq 0) 'exactly 21 words accepted'
$bytes = [System.IO.File]::ReadAllBytes($out)
Check (-not ($bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191)) 'new import has no BOM'
Check (-not ([System.IO.File]::ReadAllText($out) -match '(?<!\r)\n')) 'new import has no bare LF'

Write-Terms -WordsInLastTerm 4
[System.IO.File]::WriteAllText($out, 'keep existing output', $utf8)
$result = Invoke-Builder $arguments
Check ($result.ExitCode -ne 0 -and $result.Output -match 'en-us: search terms contain 22 words') 'overflow names language and count'
Check ([System.IO.File]::ReadAllText($out) -eq 'keep existing output') 'overflow preserves output'

$import = Join-Path $fixture 'import'
New-Item -ItemType Directory -Path $import | Out-Null
$sentinel = Join-Path $import 'keep.txt'
[System.IO.File]::WriteAllText($sentinel, 'keep staging', $utf8)
$result = Invoke-Builder ($arguments + @('-ImportFolder', $import))
Check ($result.ExitCode -ne 0 -and [System.IO.File]::ReadAllText($sentinel) -eq 'keep staging') 'overflow leaves staging untouched'

Write-Terms
$retained = Write-Export 'retained.csv' -RetainedOverflow
$result = Invoke-Builder @('-Export', $retained, '-Out', $out, '-DeckDirectory', $deck, '-AllowMissingLanguages', '-TermsOnly')
Check ($result.ExitCode -ne 0 -and $result.Output -match 'en-us: search terms contain 28 words') 'retained nonempty cells are counted'
Check ([System.IO.File]::ReadAllText($out) -eq 'keep existing output') 'merged overflow writes nothing'
$result = Invoke-Builder @('-Export', $retained, '-Out', $out, '-DeckDirectory', $deck, '-AllowMissingLanguages', '-TermsOnly', '-ReplaceCopy')
Check ($result.ExitCode -eq 0) 'explicit replacement of retained overflow succeeds with 21 words'

$foreign = Join-Path $fixture 'foreign-language.csv'
$foreignRows = Import-Csv -LiteralPath $export
foreach ($row in $foreignRows) {
    $value = if ($row.Field -match '^SearchTerm[1-7]$') { 'foreign two three four' } else { 'untouched' }
    $row | Add-Member -NotePropertyName 'ja-jp' -NotePropertyValue $value
}
$foreignRows | Export-Csv -LiteralPath $foreign -NoTypeInformation -Encoding utf8
[System.IO.File]::WriteAllText($out, 'keep foreign output', $utf8)
$result = Invoke-Builder @('-Export', $foreign, '-Out', $out, '-DeckDirectory', $deck, '-AllowMissingLanguages', '-TermsOnly')
Check ($result.ExitCode -ne 0 -and $result.Output -match 'ja-jp: search terms contain 28 words') 'retained unshipped language cells are validated too'
Check ([System.IO.File]::ReadAllText($out) -eq 'keep foreign output') 'foreign-column overflow writes nothing'

# SP-0282, WINDOWS-STORE rule 8 and rung 2: the writer refuses an output the rule forbids and writes nothing. A BOM and an open
# cell cannot be reached through the builder's command line, so the dialect function is called directly; the bare line feed
# is also driven through a no-change round trip of an export that holds one.
. (Join-Path $PSScriptRoot 'ListingCsvDialect.ps1')
function Get-Refusal([string] $Content) {
    try { Assert-ListingCsvDialect -Content $Content; return $null }
    catch { return $_.Exception.Message }
}
$crlf = "`r`n"
$dialectOk = '"a","b"' + $crlf + '"1","two' + $crlf + 'lines"'
$bom = [string] [char] 0xFEFF
Check ($null -eq (Get-Refusal $dialectOk)) 'dialect: CRLF between records and inside a cell is accepted'
Check ((Get-Refusal ($bom + $dialectOk)) -match 'starts with a BOM \(none was asked for\)') 'dialect: a BOM nobody asked for is refused'
Check ((Get-Refusal ('"a","b"' + "`n" + '"1","2"')) -match 'a bare line feed in record 1') 'dialect: a bare LF between records is refused and names the record'
Check ((Get-Refusal ('"a","b"' + $crlf + '"x' + "`n" + 'y","2"')) -match 'a bare line feed in record 2') 'dialect: a bare LF inside a quoted cell is refused'
Check ((Get-Refusal ('"a","b"' + $crlf + '"1","2"' + "`n")) -match 'a bare line feed') 'dialect: one bare LF closing the last row is refused (the 2026-08-07 failure)'
Check ((Get-Refusal ('"a","b"' + "`r" + '"1","2"')) -match 'a bare carriage return in record 1') 'dialect: a bare CR is refused'
Check ((Get-Refusal ('"a","b"' + $crlf + '"1","2')) -match 'the last quoted cell is left open') 'dialect: an open last cell is refused'
Check ((Get-Refusal ('"a","b"' + $crlf + '"1","2"' + $crlf)) -match 'ends with a line break') 'dialect: a trailing line break is refused'
Check ((Get-Refusal "") -eq $null) 'dialect: an empty text has nothing to refuse'

$lfExport = Join-Path $fixture 'bare-lf.csv'
$lfOut = Join-Path $fixture 'bare-lf-roundtrip.csv'
[System.IO.File]::WriteAllText($lfExport, '"Field","ID","Type","default","en-us"' + $crlf + '"Description","","Text","","line one' + "`n" + 'line two"', $utf8)
$result = Invoke-Builder @('-Export', $lfExport, '-Out', $lfOut, '-FillNothing')
Check ($result.ExitCode -ne 0 -and $result.Output -match 'a bare line feed in record 2') 'a round trip of an export with a bare LF is refused and names the record'
Check (-not (Test-Path -LiteralPath $lfOut)) 'a refused round trip writes nothing'

# STRWIN-0425: 13-language ReleaseNotes ("What's new") generation, per-language override, en-us fallback,
# 1500-char CRLF-normalised limit, missing-language refusal, dialect enforcement, and write-release-notes.ps1 delegation.
. (Join-Path $PSScriptRoot '..\InterfaceLanguages.ps1')
$shippedCodes = @((Get-InterfaceLanguages -NoEndonyms).ListingCode)
Check ($shippedCodes.Count -eq 13) "ReleaseNotes: InterfaceLanguages reports 13 shipped languages (got $($shippedCodes.Count))"

$rnDir = Join-Path $fixture 'release-notes'
New-Item -ItemType Directory -Force -Path $rnDir | Out-Null
$rnVersion = '26.1216.1200'
$extraLang = ($shippedCodes | Where-Object { $_ -notin @('en-us', 'ru', 'uk') } | Select-Object -First 1)
[System.IO.File]::WriteAllText((Join-Path $rnDir "$rnVersion.en-us.txt"), "English $rnVersion`n- Line two`n", $utf8)
[System.IO.File]::WriteAllText((Join-Path $rnDir "$rnVersion.ru.txt"), "Russian $rnVersion`n- Second line`n", $utf8)
[System.IO.File]::WriteAllText((Join-Path $rnDir "$rnVersion.uk.txt"), "Ukrainian $rnVersion`n- Second line`n", $utf8)
[System.IO.File]::WriteAllText((Join-Path $rnDir "$rnVersion.$extraLang.txt"), "Custom $extraLang $rnVersion`n- Local line`n", $utf8)

$allLangExport = Join-Path $fixture 'all-13-langs.csv'
$allHeader = (@('"Field","ID","Type (Type)","default"') + ($shippedCodes | ForEach-Object { '"' + $_ + '"' })) -join ','
$emptyCells = ($shippedCodes | ForEach-Object { '""' }) -join ','
$staleCells = ($shippedCodes | ForEach-Object { '"Old 26.0101.0000"' }) -join ','
$allLines = @(
    $allHeader,
    ('"Description","1","Text","",' + $emptyCells),
    ('"ShortDescription","2","Text","",' + $emptyCells),
    ('"ReleaseNotes","3","Text","",' + $staleCells)
)
[System.IO.File]::WriteAllText($allLangExport, ($allLines -join $crlf), $utf8)

$rnOut = Join-Path $fixture 'release-notes-import.csv'
$result = Invoke-Builder @('-Export', $allLangExport, '-Out', $rnOut, '-ReleaseNotesVersion', $rnVersion, '-ReleaseNotesDirectory', $rnDir, '-ReleaseNotesOnly')
Check ($result.ExitCode -eq 0) 'ReleaseNotes: 13-language builder run succeeds'
if (Test-Path -LiteralPath $rnOut) {
    $rnBytes = [System.IO.File]::ReadAllBytes($rnOut)
    Check (-not ($rnBytes.Length -ge 3 -and $rnBytes[0] -eq 239 -and $rnBytes[1] -eq 187 -and $rnBytes[2] -eq 191)) 'ReleaseNotes: output has no BOM'
    $rnText = [System.IO.File]::ReadAllText($rnOut)
    Check ($null -eq (Get-Refusal $rnText)) 'ReleaseNotes: output passes Assert-ListingCsvDialect'
    $parsedRn = Import-Csv -LiteralPath $rnOut | Where-Object { $_.Field -eq 'ReleaseNotes' }
    Check ($parsedRn.'en-us' -eq "English $rnVersion`r`n- Line two") 'ReleaseNotes: en-us cell has CRLF-normalised authored note'
    Check ($parsedRn.'ru' -eq "Russian $rnVersion`r`n- Second line") 'ReleaseNotes: ru cell has CRLF-normalised authored note'
    Check ($parsedRn.'uk' -eq "Ukrainian $rnVersion`r`n- Second line") 'ReleaseNotes: uk cell has CRLF-normalised authored note'
    Check ($parsedRn.$extraLang -eq "Custom $extraLang $rnVersion`r`n- Local line") "ReleaseNotes: $extraLang cell uses its per-language note file"
    $fallbackCodes = @($shippedCodes | Where-Object { $_ -notin @('en-us', 'ru', 'uk', $extraLang) })
    $allFallbacksMatch = @($fallbackCodes | Where-Object { $parsedRn.$_ -ne "English $rnVersion`r`n- Line two" }).Count -eq 0
    Check $allFallbacksMatch "ReleaseNotes: remaining $($fallbackCodes.Count) languages fall back to en-us"
}

$missingLangExport = Join-Path $fixture 'missing-langs.csv'
[System.IO.File]::WriteAllText($missingLangExport, ('"Field","ID","Type (Type)","default","en-us"' + $crlf + '"ReleaseNotes","3","Text","",""'), $utf8)
$missingOut = Join-Path $fixture 'missing-langs-out.csv'
$result = Invoke-Builder @('-Export', $missingLangExport, '-Out', $missingOut, '-ReleaseNotesVersion', $rnVersion, '-ReleaseNotesDirectory', $rnDir, '-ReleaseNotesOnly')
Check ($result.ExitCode -ne 0 -and $result.Output -match 'The export has no column for:') 'ReleaseNotes: missing shipped languages are refused'
Check (-not (Test-Path -LiteralPath $missingOut)) 'ReleaseNotes: missing shipped languages refusal writes nothing'

# 1495 chars with 10 LF newlines = 1505 chars after CRLF normalisation -> must be refused.
$longRnVersion = '26.1216.1201'
$longNote = (('a' * 148) + "`n") * 10 + ('b' * 5)
[System.IO.File]::WriteAllText((Join-Path $rnDir "$longRnVersion.en-us.txt"), $longNote, $utf8)
[System.IO.File]::WriteAllText((Join-Path $rnDir "$longRnVersion.ru.txt"), 'Short ru', $utf8)
[System.IO.File]::WriteAllText((Join-Path $rnDir "$longRnVersion.uk.txt"), 'Short uk', $utf8)
$longOut = Join-Path $fixture 'long-rn-out.csv'
$result = Invoke-Builder @('-Export', $allLangExport, '-Out', $longOut, '-ReleaseNotesVersion', $longRnVersion, '-ReleaseNotesDirectory', $rnDir, '-ReleaseNotesOnly')
Check ($result.ExitCode -ne 0 -and $result.Output -match 'en-us: ReleaseNotes is 1505 characters once CRLF-normalised; Partner Center allows 1500') 'ReleaseNotes: 1500-char CRLF-normalised limit is enforced'
Check (-not (Test-Path -LiteralPath $longOut)) 'ReleaseNotes: 1500-char overflow writes nothing'

$writerScript = Join-Path $PSScriptRoot 'write-release-notes.ps1'
$writerOut = Join-Path $fixture 'writer-import.csv'
$writerOutput = & pwsh -NoProfile -File $writerScript -Export $allLangExport -Version $rnVersion -ReleaseNotesDirectory $rnDir -Out $writerOut 2>&1 | Out-String
Check ($LASTEXITCODE -eq 0) 'write-release-notes.ps1 delegates to builder and succeeds'
if (Test-Path -LiteralPath $writerOut) {
    Check ($null -eq (Get-Refusal ([System.IO.File]::ReadAllText($writerOut)))) 'write-release-notes.ps1 output passes Assert-ListingCsvDialect'
}

if ($failures.Count) { Write-Host "store-listing: FAIL run=$run skipped=0"; exit 1 }
Write-Host "store-listing: PASS run=$run skipped=0"
exit 0
