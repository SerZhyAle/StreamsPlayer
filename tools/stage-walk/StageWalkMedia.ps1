#requires -Version 7.0
<#
.SYNOPSIS
    Deterministic synthetic media, XMLTV schedule, and M3U8 fixture generator for tools/stage-walk.

.DESCRIPTION
    Dot-sourced by StandInServer.ps1, Invoke-StageWalk.ps1, and Test-StageWalk.ps1.
    Produces deterministic local test streams and playlist/EPG fixtures with zero mandatory
    external tools (ffmpeg is optional via -MediaMode Ffmpeg).
#>

function New-StageWalkXmlTv {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $OutputPath,
        [datetime] $ReferenceTime = (Get-Date),
        [string] $ChannelId = 'stand.tv',
        [string] $ChannelName = 'Stand TV',
        [int] $ProgrammeCount = 40
    )

    $dir = Split-Path -Parent $OutputPath
    if ($dir -and -not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }

    $fmt = 'yyyyMMddHHmmss zzz'
    $start = $ReferenceTime.AddMinutes(-20)
    $titles = @('Morning News', 'Nature Hour', 'Retro Concert', 'City Stories', 'Night Cinema', 'Sport Review')
    $sb = [System.Text.StringBuilder]::new()
    [void]$sb.AppendLine('<?xml version="1.0" encoding="UTF-8"?>')
    [void]$sb.AppendLine('<tv generator-info-name="StreamsPlayer-StageWalk">')
    [void]$sb.AppendLine("  <channel id=`"$ChannelId`"><display-name>$ChannelName</display-name></channel>")
    for ($i = 0; $i -lt $ProgrammeCount; $i++) {
        $a = ($start.AddMinutes($i * 45).ToString($fmt, [System.Globalization.CultureInfo]::InvariantCulture)) -replace ':(\d\d)$', '$1'
        $b = ($start.AddMinutes(($i + 1) * 45).ToString($fmt, [System.Globalization.CultureInfo]::InvariantCulture)) -replace ':(\d\d)$', '$1'
        $title = $titles[$i % $titles.Count]
        [void]$sb.AppendLine("  <programme start=`"$a`" stop=`"$b`" channel=`"$ChannelId`"><title>$title $($i + 1)</title><desc>Stand programme number $($i + 1).</desc></programme>")
    }
    [void]$sb.AppendLine('</tv>')

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    [System.IO.File]::WriteAllText($OutputPath, $sb.ToString(), $utf8NoBom)
    return $OutputPath
}

function New-StageWalkPlaylist {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $OutputPath,
        [Parameter(Mandatory)] [string] $BaseUrl,
        [string] $UserAgent = 'SpStand/1.0',
        [string] $RefererPath = '/portal',
        [string] $TvChannelId = 'stand.tv',
        [string] $TvChannelName = 'Stand TV',
        [string] $RadioChannelId = 'stand.radio',
        [string] $RadioChannelName = 'Stand Radio'
    )

    $dir = Split-Path -Parent $OutputPath
    if ($dir -and -not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }

    $trimmedBase = $BaseUrl.TrimEnd('/')
    $refPath = if ($RefererPath.StartsWith('/')) { $RefererPath } else { '/' + $RefererPath }
    $lines = @(
        "#EXTM3U x-tvg-url=`"$trimmedBase/guide.xml`""
        "#EXTINF:-1 tvg-id=`"$TvChannelId`" group-title=`"News`",$TvChannelName"
        "#EXTVLCOPT:http-user-agent=$UserAgent"
        "#EXTVLCOPT:http-referrer=$trimmedBase$refPath"
        "$trimmedBase/guarded/video.ts"
        "#EXTINF:-1 tvg-id=`"$RadioChannelId`" group-title=`"Music`",$RadioChannelName"
        "$trimmedBase/radio.mp3"
    )
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    [System.IO.File]::WriteAllText($OutputPath, ($lines -join "`n") + "`n", $utf8NoBom)
    return $OutputPath
}

function New-StageWalkSyntheticMp3 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $OutputPath,
        [int] $FrameCount = 1152
    )

    if ($FrameCount -lt 1) { throw 'FrameCount must be at least 1.' }
    $dir = Split-Path -Parent $OutputPath
    if ($dir -and -not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }

    # Valid MPEG-1 Layer III 44.1 kHz 128 kbps silent frame (417 bytes, ~26.12 ms/frame).
    $frame = [byte[]]::new(417)
    $frame[0] = 0xFF
    $frame[1] = 0xFB
    $frame[2] = 0x90
    $frame[3] = 0x00

    $fs = [System.IO.File]::Create($OutputPath)
    try {
        for ($i = 0; $i -lt $FrameCount; $i++) {
            $fs.Write($frame, 0, $frame.Length)
        }
    }
    finally {
        $fs.Dispose()
    }
    return $OutputPath
}

function New-StageWalkSyntheticVideoTs {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $OutputPath,
        [ValidateSet('Auto', 'PureSynthetic', 'Ffmpeg')]
        [string] $MediaMode = 'Auto',
        [string] $SeedGzPath = '',
        [switch] $StubPacketsOnly
    )

    $dir = Split-Path -Parent $OutputPath
    if ($dir -and -not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }

    if ([string]::IsNullOrWhiteSpace($SeedGzPath)) {
        $SeedGzPath = Join-Path $PSScriptRoot 'fixtures\video-seed.ts.gz'
    }

    if ($MediaMode -eq 'Ffmpeg') {
        $ffmpeg = Get-Command ffmpeg -ErrorAction SilentlyContinue
        if (-not $ffmpeg) {
            throw 'MediaMode Ffmpeg requested, but ffmpeg was not found on PATH.'
        }
        & $ffmpeg.Source -y -hide_banner -loglevel error `
            -f lavfi -i 'smptebars=s=640x360:r=24:d=45' `
            -c:v libx264 -profile:v baseline -preset ultrafast -tune stillimage -g 48 -crf 35 -pix_fmt yuv420p -an `
            -f mpegts $OutputPath
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $OutputPath -PathType Leaf)) {
            throw "ffmpeg failed to synthesize video.ts (exit $LASTEXITCODE)."
        }
        return $OutputPath
    }

    if (-not $StubPacketsOnly -and (Test-Path -LiteralPath $SeedGzPath -PathType Leaf)) {
        $inStream = [System.IO.File]::OpenRead($SeedGzPath)
        try {
            $gz = [System.IO.Compression.GZipStream]::new($inStream, [System.IO.Compression.CompressionMode]::Decompress)
            try {
                $outStream = [System.IO.File]::Create($OutputPath)
                try {
                    $gz.CopyTo($outStream)
                }
                finally {
                    $outStream.Dispose()
                }
            }
            finally {
                $gz.Dispose()
            }
        }
        finally {
            $inStream.Dispose()
        }
        return $OutputPath
    }

    # Pure-PowerShell fallback: deterministic 188-byte MPEG-TS packets with 0x47 sync bytes.
    $packetCount = 64
    $bytes = [byte[]]::new(188 * $packetCount)
    for ($p = 0; $p -lt $packetCount; $p++) {
        $off = $p * 188
        $bytes[$off] = 0x47
        $bytes[$off + 1] = 0x40
        $bytes[$off + 2] = 0x00
        $bytes[$off + 3] = [byte](0x10 -bor ($p -band 0x0F))
    }
    [System.IO.File]::WriteAllBytes($OutputPath, $bytes)
    return $OutputPath
}

function New-StageWalkFixtures {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $OutputDirectory,
        [Parameter(Mandatory)] [string] $BaseUrl,
        [datetime] $ReferenceTime = (Get-Date),
        [ValidateSet('Auto', 'PureSynthetic', 'Ffmpeg')]
        [string] $MediaMode = 'Auto',
        [int] $AudioFrames = 1152,
        [string] $UserAgent = 'SpStand/1.0',
        [string] $RefererPath = '/portal',
        [string] $SeedGzPath = '',
        [switch] $StubPacketsOnly
    )

    if (-not (Test-Path -LiteralPath $OutputDirectory -PathType Container)) {
        New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    }

    $guidePath = Join-Path $OutputDirectory 'guide.xml'
    $playlistPath = Join-Path $OutputDirectory 'stand.m3u8'
    $radioPath = Join-Path $OutputDirectory 'radio.mp3'
    $videoPath = Join-Path $OutputDirectory 'video.ts'

    [void](New-StageWalkXmlTv -OutputPath $guidePath -ReferenceTime $ReferenceTime)
    [void](New-StageWalkPlaylist -OutputPath $playlistPath -BaseUrl $BaseUrl -UserAgent $UserAgent -RefererPath $RefererPath)
    [void](New-StageWalkSyntheticMp3 -OutputPath $radioPath -FrameCount $AudioFrames)
    [void](New-StageWalkSyntheticVideoTs -OutputPath $videoPath -MediaMode $MediaMode -SeedGzPath $SeedGzPath -StubPacketsOnly:$StubPacketsOnly)

    return [ordered]@{
        directory      = $OutputDirectory
        baseUrl        = $BaseUrl.TrimEnd('/')
        guidePath      = $guidePath
        playlistPath   = $playlistPath
        radioPath      = $radioPath
        videoPath      = $videoPath
        userAgent      = $UserAgent
        refererUrl     = ($BaseUrl.TrimEnd('/') + $(if ($RefererPath.StartsWith('/')) { $RefererPath } else { '/' + $RefererPath }))
        guideBytes     = (Get-Item -LiteralPath $guidePath).Length
        playlistBytes  = (Get-Item -LiteralPath $playlistPath).Length
        radioBytes     = (Get-Item -LiteralPath $radioPath).Length
        videoBytes     = (Get-Item -LiteralPath $videoPath).Length
    }
}
