#requires -Version 7.0
<#
.SYNOPSIS
  Deterministic synthetic D2-D4 fixture generator for STRWIN-0219 Phase 3 & Phase 4.
.DESCRIPTION
  Reads exact compiled cap constants from StreamsPlayer.Core.dll (never hardcoded from prose)
  and generates near-cap/over-cap M3U playlists, multi-MB fields, pathological Unicode/RTL/control-char
  titles, oversize PNG atlas, truncated ZIP, oversize XMLTV, oversize .fmsbcast, and non-PNG fixtures.
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [string] $OutDir = '',
    [string] $CoreAssemblyPath = '',
    [switch] $CleanupAfter
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'tools\InterfaceLanguages.ps1')
$fileDoHelper = Join-Path $root 'scripts\FileDoCli.ps1'
if (Test-Path -LiteralPath $fileDoHelper -PathType Leaf) { . $fileDoHelper }

$swTotal = [System.Diagnostics.Stopwatch]::StartNew()

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $root 'temp\STRWIN-0219\inputs'
}
$resolvedOut = if ([System.IO.Path]::IsPathRooted($OutDir)) {
    [System.IO.Path]::GetFullPath($OutDir)
} else {
    [System.IO.Path]::GetFullPath((Join-Path $root $OutDir))
}
$allowedBase = [System.IO.Path]::GetFullPath((Join-Path $root 'temp\STRWIN-0219'))
if (-not $resolvedOut.StartsWith($allowedBase, [StringComparison]::OrdinalIgnoreCase)) {
    Write-Host "dynamic-audit-synthetic-inputs: COULD NOT VERIFY (OutDir must stay under temp\STRWIN-0219: $resolvedOut)"
    exit 2
}

try {
    $coreArgs = @{ Purpose = 'Read compiled cap constants from StreamsPlayer.Core' }
    if (-not [string]::IsNullOrWhiteSpace($CoreAssemblyPath)) {
        $coreArgs['AssemblyPath'] = $CoreAssemblyPath
    }
    $corePath = Resolve-CoreAssemblyPath @coreArgs
    $coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($corePath))

    $readConst = {
        param([string] $TypeName, [string] $FieldName)
        $t = $coreAsm.GetType($TypeName, $true)
        $f = $t.GetField($FieldName, [System.Reflection.BindingFlags]'Public,Static,FlattenHierarchy')
        if ($null -eq $f) { throw "Missing constant $TypeName.$FieldName in $corePath" }
        return $f.GetValue($null)
    }

    $maxM3uEntries = [int](& $readConst 'StreamsPlayer.Core.M3uPlaylistParser' 'MaximumNewEntries')
    $maxFieldLen = [int](& $readConst 'StreamsPlayer.Core.M3uPlaylistParser' 'MaximumFieldLength')
    $maxAtlasBytes = [int64](& $readConst 'StreamsPlayer.Core.StreamBankReader' 'MaximumAtlasBytes')
    $maxArchiveBytes = [int64](& $readConst 'StreamsPlayer.Core.StreamCatalogService' 'MaximumArchiveBytes')
    $maxBcastBytes = [int](& $readConst 'StreamsPlayer.Core.FastMediaSorterBroadcastDescriptor' 'MaximumPayloadBytes')
    $maxXmltvDownloadBytes = [int64](& $readConst 'StreamsPlayer.Core.TvScheduleLimits' 'MaximumDownloadBytes')
    $maxXmltvDecompBytes = [int64](& $readConst 'StreamsPlayer.Core.TvScheduleLimits' 'MaximumDecompressedBytes')

    if (Test-Path -LiteralPath $resolvedOut) {
        if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
            Remove-FileDoItem -Path $resolvedOut -Permanent
        } else {
            Remove-Item -LiteralPath $resolvedOut -Recurse -Force -ErrorAction Stop
        }
    }
    New-Item -ItemType Directory -Path $resolvedOut -Force | Out-Null

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)

    $writeM3uCount = {
        param([string] $Path, [int] $Count)
        $sw = [System.IO.StreamWriter]::new($Path, $false, $utf8NoBom, 65536)
        try {
            $sw.WriteLine('#EXTM3U')
            for ($i = 1; $i -le $Count; $i++) {
                $sw.Write('#EXTINF:-1,Synthetic Channel ')
                $sw.WriteLine($i)
                $sw.Write('http://127.0.0.1:9/stream/')
                $sw.WriteLine($i)
            }
        }
        finally {
            $sw.Dispose()
        }
    }

    # 1. d2-near-cap.m3u (MaximumNewEntries - 1)
    $pNear = Join-Path $resolvedOut 'd2-near-cap.m3u'
    & $writeM3uCount $pNear ($maxM3uEntries - 1)

    # 2. d2-over-cap.m3u (MaximumNewEntries + 5)
    $pOver = Join-Path $resolvedOut 'd2-over-cap.m3u'
    & $writeM3uCount $pOver ($maxM3uEntries + 5)

    # 3. d2-multi-mb-field.m3u (single ~4 MiB title field well past MaximumFieldLength)
    $pMultiMb = Join-Path $resolvedOut 'd2-multi-mb-field.m3u'
    $hugeField = [string]::new([char]'A', 4 * 1024 * 1024)
    $swMb = [System.IO.StreamWriter]::new($pMultiMb, $false, $utf8NoBom, 65536)
    try {
        $swMb.WriteLine('#EXTM3U')
        $swMb.Write('#EXTINF:-1,')
        $swMb.WriteLine($hugeField)
        $swMb.WriteLine('http://127.0.0.1:9/stream/multimb')
    }
    finally {
        $swMb.Dispose()
    }

    # 4. d3-pathological.m3u (8 KiB title, Arabic/Urdu RTL, multi-codepoint emoji, CJK/Cyrillic/Greek, C0 control chars)
    $pPatho = Join-Path $resolvedOut 'd3-pathological.m3u'
    $longTitle = [string]::new([char]'T', 8192)
    $rtlTitle = ([char]0x0627).ToString() + ([char]0x0644).ToString() + ([char]0x0639).ToString() + ([char]0x0631).ToString() + ([char]0x0628).ToString() + ' ' + ([char]0x0627).ToString() + ([char]0x0631).ToString() + ([char]0x062F).ToString() + ([char]0x0648).ToString()
    $emojiTitle = ([char]::ConvertFromUtf32(0x1F4FB)) + ([char]::ConvertFromUtf32(0x1F3B5)) + ' Family ' + ([char]::ConvertFromUtf32(0x1F468)) + ([char]0x200D) + ([char]::ConvertFromUtf32(0x1F469)) + ([char]0x200D) + ([char]::ConvertFromUtf32(0x1F467))
    $multiScript = 'Kyiv ' + ([char]0x041A) + ([char]0x0438) + ([char]0x0457) + ([char]0x0432) + ' ' + ([char]0x0391) + ([char]0x03B8) + ([char]0x03AE) + ([char]0x03BD) + ([char]0x03B1) + ' ' + ([char]0x6771) + ([char]0x4EAC)
    $ctrlTitle = "Ctrl" + ([char]0x0001) + ([char]0x0007) + ([char]0x001B) + "End"
    $pathoLines = @(
        '#EXTM3U'
        "#EXTINF:-1,$longTitle"
        'http://127.0.0.1:9/stream/long'
        "#EXTINF:-1,$rtlTitle"
        'http://127.0.0.1:9/stream/rtl'
        "#EXTINF:-1,$emojiTitle"
        'http://127.0.0.1:9/stream/emoji'
        "#EXTINF:-1,$multiScript"
        'http://127.0.0.1:9/stream/multiscript'
        "#EXTINF:-1,$ctrlTitle"
        'http://127.0.0.1:9/stream/ctrl'
    )
    [System.IO.File]::WriteAllLines($pPatho, $pathoLines, $utf8NoBom)

    # 5. d4-oversize-atlas.png (PNG signature + sparse/zero extension past MaximumAtlasBytes)
    $pAtlas = Join-Path $resolvedOut 'd4-oversize-atlas.png'
    $pngSig = [byte[]]@(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
    $fsAtlas = [System.IO.FileStream]::new($pAtlas, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    try {
        $fsAtlas.Write($pngSig, 0, $pngSig.Length)
        $fsAtlas.SetLength($maxAtlasBytes + 4096)
    }
    finally {
        $fsAtlas.Dispose()
    }

    # 6. d4-truncated.zip (256-byte truncated ZIP header)
    $pTruncZip = Join-Path $resolvedOut 'd4-truncated.zip'
    $truncBytes = New-Object byte[] 256
    $truncBytes[0] = 0x50; $truncBytes[1] = 0x4B; $truncBytes[2] = 0x03; $truncBytes[3] = 0x04
    [System.IO.File]::WriteAllBytes($pTruncZip, $truncBytes)

    # 7. d4-oversize-xmltv.xml (valid <tv> wrapper padded past TvScheduleLimits.MaximumDownloadBytes)
    $pXmltv = Join-Path $resolvedOut 'd4-oversize-xmltv.xml'
    $fsXml = [System.IO.FileStream]::new($pXmltv, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None, 65536)
    try {
        $head = $utf8NoBom.GetBytes("<?xml version=`"1.0`" encoding=`"utf-8`"?><tv><!-- ")
        $tail = $utf8NoBom.GetBytes(" --></tv>`n")
        $chunk = New-Object byte[] 65536
        [System.Array]::Fill($chunk, [byte]0x20)
        $fsXml.Write($head, 0, $head.Length)
        $targetBytes = $maxXmltvDownloadBytes + 4096
        while ($fsXml.Position + $tail.Length -lt $targetBytes) {
            $fsXml.Write($chunk, 0, $chunk.Length)
        }
        $fsXml.Write($tail, 0, $tail.Length)
    }
    finally {
        $fsXml.Dispose()
    }

    # 8. d4-oversize.fmsbcast (valid JSON past FastMediaSorterBroadcastDescriptor.MaximumPayloadBytes)
    $pBcast = Join-Path $resolvedOut 'd4-oversize.fmsbcast'
    $padLen = $maxBcastBytes + 2048
    $bcastObj = [ordered]@{
        schemaVersion = 1
        broadcastId   = '00000000-0000-4000-8000-000000000219'
        title         = [string]::new([char]'B', $padLen)
        mode          = 'AUDIO_ONLY'
        streamUrl     = 'http://127.0.0.1:9/broadcast/stream'
    }
    [System.IO.File]::WriteAllText($pBcast, ($bcastObj | ConvertTo-Json -Compress), $utf8NoBom)

    # 9. d4-not-a-png.png (plain ASCII with .png extension)
    $pNotPng = Join-Path $resolvedOut 'd4-not-a-png.png'
    [System.IO.File]::WriteAllText($pNotPng, 'NOT_A_PNG_STREAM_BANK_FIXTURE_STRWIN_0219', $utf8NoBom)

    $fixtureFiles = @($pNear, $pOver, $pMultiMb, $pPatho, $pAtlas, $pTruncZip, $pXmltv, $pBcast, $pNotPng)
    $items = @(foreach ($fp in $fixtureFiles) {
        $fi = Get-Item -LiteralPath $fp
        [ordered]@{
            name  = $fi.Name
            bytes = $fi.Length
        }
    })

    $manifest = [ordered]@{
        generatedUtc = [DateTimeOffset]::UtcNow.ToString('o')
        coreAssembly = $corePath
        constants    = [ordered]@{
            m3uMaximumNewEntries       = $maxM3uEntries
            m3uMaximumFieldLength      = $maxFieldLen
            streamBankMaxAtlasBytes    = $maxAtlasBytes
            catalogMaxArchiveBytes     = $maxArchiveBytes
            broadcastMaxPayloadBytes   = $maxBcastBytes
            tvScheduleMaxDownloadBytes = $maxXmltvDownloadBytes
            tvScheduleMaxDecompBytes   = $maxXmltvDecompBytes
        }
        fixtures     = $items
    }
    $manifestPath = Join-Path $resolvedOut 'fixtures-manifest.json'
    $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $manifestPath -Encoding utf8NoBOM

    # Verify expected size/cap assertions before optional cleanup.
    $failures = [System.Collections.Generic.List[string]]::new()
    if ((Get-Item -LiteralPath $pAtlas).Length -le $maxAtlasBytes) { $failures.Add('d4-oversize-atlas.png did not exceed MaximumAtlasBytes') }
    if ((Get-Item -LiteralPath $pXmltv).Length -le $maxXmltvDownloadBytes) { $failures.Add('d4-oversize-xmltv.xml did not exceed MaximumDownloadBytes') }
    if ((Get-Item -LiteralPath $pBcast).Length -le $maxBcastBytes) { $failures.Add('d4-oversize.fmsbcast did not exceed MaximumPayloadBytes') }
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { $failures.Add('fixtures-manifest.json missing') }

    $swTotal.Stop()
    $sec = [Math]::Round($swTotal.Elapsed.TotalSeconds, 2)
    if ($failures.Count -gt 0) {
        Write-Host "dynamic-audit-synthetic-inputs: FAIL ($($failures -join '; '); $sec s)"
        exit 1
    }

    Write-Host "dynamic-audit-synthetic-inputs: PASS ($($items.Count) fixtures, caps from Core verified; $sec s)"
    exit 0
}
catch {
    Write-Host "dynamic-audit-synthetic-inputs: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
    exit 2
}
finally {
    if ($CleanupAfter -and (Test-Path -LiteralPath $resolvedOut)) {
        if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
            Remove-FileDoItem -Path $resolvedOut -Permanent -IgnoreErrors
        } else {
            Remove-Item -LiteralPath $resolvedOut -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}
