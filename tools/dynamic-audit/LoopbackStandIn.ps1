#requires -Version 7.0
<#
.SYNOPSIS
  Deterministic loopback HTTP stand-in for STRWIN-0219 Phases 1-4.
.DESCRIPTION
  Serves synthetic audio MP3, HLS video playlist + TS segment, STREAM-BANK catalog ZIP + artwork set,
  XMLTV schedule, FastMediaSorter broadcast descriptor/stream, and fault-injection endpoints on 127.0.0.1.
  Uses System.Net.Sockets.TcpListener so no http.sys URL ACL registration is required.
  Exit codes (CHECK-VERDICT): 0 pass, 1 fail, 2 could not verify.
#>
[CmdletBinding()]
param(
    [int] $Port = 0,
    [switch] $SelfCheck,
    [switch] $Serve,
    [string] $ReadyFile = '',
    [string] $StopFile = '',
    [int] $DurationSeconds = 0,
    [string] $WorkDir = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$fileDoHelper = Join-Path $root 'scripts\FileDoCli.ps1'
if (Test-Path -LiteralPath $fileDoHelper -PathType Leaf) { . $fileDoHelper }
$swTotal = [System.Diagnostics.Stopwatch]::StartNew()

if ([string]::IsNullOrWhiteSpace($WorkDir)) {
    $WorkDir = Join-Path $root 'temp\STRWIN-0219\standin'
}
$resolvedWork = [System.IO.Path]::GetFullPath($WorkDir)
$allowedBase = [System.IO.Path]::GetFullPath((Join-Path $root 'temp\STRWIN-0219'))
if (-not $resolvedWork.StartsWith($allowedBase, [StringComparison]::OrdinalIgnoreCase)) {
    Write-Host "dynamic-audit-loopback-standin: COULD NOT VERIFY (WorkDir must stay under temp\STRWIN-0219: $resolvedWork)"
    exit 2
}

function New-SyntheticPayloads {
    param(
        [Parameter(Mandatory)] [string] $Directory,
        [Parameter(Mandatory)] [int] $ListenPort
    )

    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) {
        New-Item -ItemType Directory -Path $Directory -Force | Out-Null
    }

    # 1. Valid MPEG-1 Layer III 44.1 kHz 128 kbps silent frame (0xFF 0xFB 0x90 0x00 + 413 zero bytes = 417 bytes), x16.
    $mp3Frame = New-Object byte[] 417
    $mp3Frame[0] = 0xFF
    $mp3Frame[1] = 0xFB
    $mp3Frame[2] = 0x90
    $mp3Frame[3] = 0x00
    $mp3Ms = [System.IO.MemoryStream]::new()
    for ($i = 0; $i -lt 16; $i++) { $mp3Ms.Write($mp3Frame, 0, $mp3Frame.Length) }
    $mp3Bytes = $mp3Ms.ToArray()
    $mp3Ms.Dispose()

    # 2. Valid HLS playlist + minimal 188-byte MPEG-TS packets (0x47 sync byte).
    $tsPacket = New-Object byte[] (188 * 4)
    for ($p = 0; $p -lt 4; $p++) {
        $off = $p * 188
        $tsPacket[$off] = 0x47
        $tsPacket[$off + 1] = 0x40
        $tsPacket[$off + 2] = 0x00
        $tsPacket[$off + 3] = [byte](0x10 -bor $p)
    }
    $m3u8Text = @(
        '#EXTM3U'
        '#EXT-X-VERSION:3'
        '#EXT-X-TARGETDURATION:4'
        '#EXT-X-MEDIA-SEQUENCE:0'
        '#EXTINF:4.000,'
        '/video/seg0.ts'
        '#EXT-X-ENDLIST'
    ) -join "`n"
    $m3u8Bytes = [System.Text.Encoding]::UTF8.GetBytes($m3u8Text + "`n")

    # 3. Synthetic STREAM-BANK catalog ZIP + 1x1 PNG atlas + artwork manifest/coords/tiles.
    # Valid 1x1 transparent PNG bytes.
    $png1x1 = [byte[]]@(
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82
    )

    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $baseUrl = "http://127.0.0.1:$ListenPort"
    $csvText = @(
        'name,url,category,language,country,media_type,favicon_index,is_adult,description'
        "`"Loopback Radio One`",`"$baseUrl/radio.mp3`",`"Music`",`"en`",`"US`",`"audio`",0,false,`"Synthetic audio stream`""
        "`"Loopback Video HLS`",`"$baseUrl/video/index.m3u8`",`"News`",`"en`",`"US`",`"video`",0,false,`"Synthetic HLS stream`""
    ) -join "`n"

    $zipMs = [System.IO.MemoryStream]::new()
    $zip = [System.IO.Compression.ZipArchive]::new($zipMs, [System.IO.Compression.ZipArchiveMode]::Create, $true)
    $csvEntry = $zip.CreateEntry('streams.csv')
    $sw = [System.IO.StreamWriter]::new($csvEntry.Open(), [System.Text.UTF8Encoding]::new($false))
    $sw.Write($csvText + "`n")
    $sw.Dispose()
    $pngEntry = $zip.CreateEntry('favicon-atlas.png')
    $ps = $pngEntry.Open()
    $ps.Write($png1x1, 0, $png1x1.Length)
    $ps.Dispose()
    $zip.Dispose()
    $catalogZipBytes = $zipMs.ToArray()
    $zipMs.Dispose()

    $tilesMs = [System.IO.MemoryStream]::new()
    $tZip = [System.IO.Compression.ZipArchive]::new($tilesMs, [System.IO.Compression.ZipArchiveMode]::Create, $true)
    $slotEntry = $tZip.CreateEntry('0.png')
    $ss = $slotEntry.Open()
    $ss.Write($png1x1, 0, $png1x1.Length)
    $ss.Dispose()
    $tZip.Dispose()
    $tilesZipBytes = $tilesMs.ToArray()
    $tilesMs.Dispose()

    $coordsJson = [System.Text.Encoding]::UTF8.GetBytes('{"slots":{"0":{"x":0,"y":0}}}')
    $manifestJson = [System.Text.Encoding]::UTF8.GetBytes('{"stamp":"standin-20261203","files":{"channel-preview-coords.json":{"size":29},"channel-preview-tiles.zip":{"size":' + $tilesZipBytes.Length + '}}}')

    # 4. Valid XMLTV schedule.
    $startStamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddHHmmss') + ' +0000'
    $endStamp = (Get-Date).ToUniversalTime().AddHours(2).ToString('yyyyMMddHHmmss') + ' +0000'
    $xmltv = @"
<?xml version="1.0" encoding="utf-8"?>
<tv generator-info-name="StreamsPlayer-DynamicAudit-StandIn">
  <channel id="loopback.radio.1">
    <display-name>Loopback Radio One</display-name>
  </channel>
  <programme start="$startStamp" stop="$endStamp" channel="loopback.radio.1">
    <title lang="en">Synthetic Broadcast Window</title>
    <desc lang="en">Deterministic stand-in schedule item.</desc>
  </programme>
</tv>
"@
    $xmltvBytes = [System.Text.Encoding]::UTF8.GetBytes($xmltv)

    # 5. Valid FastMediaSorter broadcast descriptor JSON.
    $bcastObj = [ordered]@{
        schemaVersion = 1
        broadcastId   = '00000000-0000-4000-8000-000000000219'
        title         = 'Loopback Stand-In Broadcast'
        mode          = 'AUDIO_ONLY'
        streamUrl     = "$baseUrl/broadcast/stream"
        hostName      = '127.0.0.1'
        port          = $ListenPort
    }
    $bcastBytes = [System.Text.Encoding]::UTF8.GetBytes(($bcastObj | ConvertTo-Json -Compress))

    # Write witness files so callers can also inspect paths on disk.
    [System.IO.File]::WriteAllBytes((Join-Path $Directory 'radio.mp3'), $mp3Bytes)
    [System.IO.File]::WriteAllBytes((Join-Path $Directory 'catalog.zip'), $catalogZipBytes)
    [System.IO.File]::WriteAllBytes((Join-Path $Directory 'schedule.xml'), $xmltvBytes)
    [System.IO.File]::WriteAllBytes((Join-Path $Directory 'live.fmsbcast'), $bcastBytes)

    return @{
        '/radio.mp3'                          = @{ status = 200; contentType = 'audio/mpeg'; bytes = $mp3Bytes }
        '/video/index.m3u8'                   = @{ status = 200; contentType = 'application/vnd.apple.mpegurl'; bytes = $m3u8Bytes }
        '/video/seg0.ts'                      = @{ status = 200; contentType = 'video/mp2t'; bytes = $tsPacket }
        '/bank/catalog.zip'                   = @{ status = 200; contentType = 'application/zip'; bytes = $catalogZipBytes }
        '/bank/artwork-manifest.json'         = @{ status = 200; contentType = 'application/json'; bytes = $manifestJson }
        '/bank/channel-preview-coords.json'   = @{ status = 200; contentType = 'application/json'; bytes = $coordsJson }
        '/bank/channel-preview-tiles.zip'     = @{ status = 200; contentType = 'application/zip'; bytes = $tilesZipBytes }
        '/epg/schedule.xml'                   = @{ status = 200; contentType = 'application/xml'; bytes = $xmltvBytes }
        '/broadcast/live.fmsbcast'            = @{ status = 200; contentType = 'application/json'; bytes = $bcastBytes }
        '/broadcast/stream'                   = @{ status = 200; contentType = 'audio/mpeg'; bytes = $mp3Bytes }
        '/broadcast/full'                     = @{ status = 429; contentType = 'text/plain; charset=utf-8'; bytes = ([System.Text.Encoding]::UTF8.GetBytes('Four listener limit reached')) }
        '/bank/404.zip'                       = @{ status = 404; contentType = 'text/plain; charset=utf-8'; bytes = ([System.Text.Encoding]::UTF8.GetBytes('Not Found')) }
        '/slow/radio.mp3'                     = @{ status = 200; contentType = 'audio/mpeg'; bytes = $mp3Bytes; delayMs = 250 }
    }
}

function Get-FreeLoopbackPort {
    $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $probe.Start()
    $p = ([System.Net.IPEndPoint]$probe.LocalEndpoint).Port
    $probe.Stop()
    return $p
}

function Invoke-StandInServerLoop {
    param(
        [Parameter(Mandatory)] [System.Net.Sockets.TcpListener] $Listener,
        [Parameter(Mandatory)] [hashtable] $Routes,
        [string] $StopFilePath = '',
        [int] $MaxSeconds = 0
    )

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        if ($StopFilePath -and (Test-Path -LiteralPath $StopFilePath)) { break }
        if ($MaxSeconds -gt 0 -and $sw.Elapsed.TotalSeconds -ge $MaxSeconds) { break }

        if (-not $Listener.Pending()) {
            Start-Sleep -Milliseconds 15
            continue
        }

        $client = $null
        try {
            $client = $Listener.AcceptTcpClient()
            $client.ReceiveTimeout = 2000
            $client.SendTimeout = 5000
            $stream = $client.GetStream()
            $reader = [System.IO.StreamReader]::new($stream, [System.Text.Encoding]::ASCII, $false, 1024, $true)
            $reqLine = $reader.ReadLine()
            if ([string]::IsNullOrWhiteSpace($reqLine)) { continue }
            while ($true) {
                $hdr = $reader.ReadLine()
                if ([string]::IsNullOrEmpty($hdr)) { break }
            }

            $parts = $reqLine.Split(' ')
            $method = if ($parts.Length -ge 1) { $parts[0].ToUpperInvariant() } else { 'GET' }
            $rawTarget = if ($parts.Length -ge 2) { $parts[1] } else { '/' }
            $qIdx = $rawTarget.IndexOf('?')
            $path = if ($qIdx -ge 0) { $rawTarget.Substring(0, $qIdx) } else { $rawTarget }

            if ($Routes.ContainsKey($path)) {
                $route = $Routes[$path]
                if ($route.ContainsKey('delayMs') -and [int]$route.delayMs -gt 0) {
                    Start-Sleep -Milliseconds ([int]$route.delayMs)
                }
                $statusCode = [int]$route.status
                $reason = switch ($statusCode) { 200 { 'OK' } 404 { 'Not Found' } 429 { 'Too Many Requests' } default { 'Status' } }
                $body = [byte[]]$route.bytes
                $headerText = "HTTP/1.1 $statusCode $reason`r`nContent-Type: $($route.contentType)`r`nContent-Length: $($body.Length)`r`nConnection: close`r`n`r`n"
                $headerBytes = [System.Text.Encoding]::ASCII.GetBytes($headerText)
                $stream.Write($headerBytes, 0, $headerBytes.Length)
                if ($method -ne 'HEAD' -and $body.Length -gt 0) {
                    $stream.Write($body, 0, $body.Length)
                }
            }
            else {
                $body = [System.Text.Encoding]::UTF8.GetBytes('Not Found')
                $headerText = "HTTP/1.1 404 Not Found`r`nContent-Type: text/plain`r`nContent-Length: $($body.Length)`r`nConnection: close`r`n`r`n"
                $headerBytes = [System.Text.Encoding]::ASCII.GetBytes($headerText)
                $stream.Write($headerBytes, 0, $headerBytes.Length)
                if ($method -ne 'HEAD') { $stream.Write($body, 0, $body.Length) }
            }
            $stream.Flush()
        }
        catch {
            # Ignore transient client disconnect during probe or player teardown.
        }
        finally {
            if ($null -ne $client) { $client.Dispose() }
        }
    }
}

$listenPort = if ($Port -gt 0) { $Port } else { Get-FreeLoopbackPort }
$routes = New-SyntheticPayloads -Directory $resolvedWork -ListenPort $listenPort
$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $listenPort)

if ($SelfCheck) {
    $stopMarker = Join-Path $resolvedWork 'selfcheck.stop'
    if (Test-Path -LiteralPath $stopMarker) {
        if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
            Remove-FileDoItem -Path $stopMarker -Permanent -IgnoreErrors
        } else {
            Remove-Item -LiteralPath $stopMarker -Force -ErrorAction SilentlyContinue
        }
    }

    $ps = $null
    $asyncResult = $null
    try {
        $listener.Start()
        $ps = [powershell]::Create()
        [void]$ps.AddScript({
            param($L, $R, $S)
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            while ($sw.Elapsed.TotalSeconds -lt 10) {
                if (Test-Path -LiteralPath $S) { break }
                if (-not $L.Pending()) { Start-Sleep -Milliseconds 10; continue }
                $client = $null
                try {
                    $client = $L.AcceptTcpClient()
                    $stream = $client.GetStream()
                    $reader = [System.IO.StreamReader]::new($stream, [System.Text.Encoding]::ASCII, $false, 1024, $true)
                    $reqLine = $reader.ReadLine()
                    while ($true) {
                        $hdr = $reader.ReadLine()
                        if ([string]::IsNullOrEmpty($hdr)) { break }
                    }
                    $parts = $reqLine.Split(' ')
                    $path = if ($parts.Length -ge 2) { $parts[1] } else { '/' }
                    $route = if ($R.ContainsKey($path)) { $R[$path] } else { $null }
                    if ($null -ne $route) {
                        $body = [byte[]]$route.bytes
                        $hdrText = "HTTP/1.1 $($route.status) OK`r`nContent-Type: $($route.contentType)`r`nContent-Length: $($body.Length)`r`nConnection: close`r`n`r`n"
                        $hdrBytes = [System.Text.Encoding]::ASCII.GetBytes($hdrText)
                        $stream.Write($hdrBytes, 0, $hdrBytes.Length)
                        $stream.Write($body, 0, $body.Length)
                    }
                    else {
                        $hdrBytes = [System.Text.Encoding]::ASCII.GetBytes("HTTP/1.1 404 Not Found`r`nContent-Length: 0`r`nConnection: close`r`n`r`n")
                        $stream.Write($hdrBytes, 0, $hdrBytes.Length)
                    }
                    $stream.Flush()
                }
                catch { }
                finally { if ($null -ne $client) { $client.Dispose() } }
            }
        }).AddArgument($listener).AddArgument($routes).AddArgument($stopMarker)
        $asyncResult = $ps.BeginInvoke()

        $http = [System.Net.Http.HttpClient]::new()
        $http.Timeout = [TimeSpan]::FromSeconds(3)
        try {
            $base = "http://127.0.0.1:$listenPort"
            $checks = @(
                @{ path = '/radio.mp3'; validate = { param([byte[]]$b) $b.Length -ge 417 -and $b[0] -eq 0xFF -and $b[1] -eq 0xFB } }
                @{ path = '/video/index.m3u8'; validate = { param([byte[]]$b) [System.Text.Encoding]::UTF8.GetString($b).StartsWith('#EXTM3U') } }
                @{ path = '/bank/catalog.zip'; validate = { param([byte[]]$b) $b.Length -gt 22 -and $b[0] -eq 0x50 -and $b[1] -eq 0x4B } }
                @{ path = '/epg/schedule.xml'; validate = { param([byte[]]$b) [System.Text.Encoding]::UTF8.GetString($b) -match '<tv\b' } }
                @{ path = '/broadcast/live.fmsbcast'; validate = { param([byte[]]$b) $j = [System.Text.Encoding]::UTF8.GetString($b) | ConvertFrom-Json; $j.schemaVersion -eq 1 } }
            )
            $passed = 0
            $failures = [System.Collections.Generic.List[string]]::new()
            foreach ($c in $checks) {
                $resp = $http.GetAsync($base + $c.path).GetAwaiter().GetResult()
                $bytes = $resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
                if ([int]$resp.StatusCode -ne 200 -or -not (& $c.validate $bytes)) {
                    $failures.Add("$($c.path) status=$([int]$resp.StatusCode) bytes=$($bytes.Length)")
                }
                else {
                    $passed++
                }
            }
        }
        finally {
            $http.Dispose()
        }

        [System.IO.File]::WriteAllText($stopMarker, 'stop')
        if ($null -ne $asyncResult) { [void]$ps.EndInvoke($asyncResult) }
        $swTotal.Stop()
        $sec = [Math]::Round($swTotal.Elapsed.TotalSeconds, 2)

        if ($failures.Count -gt 0) {
            Write-Host "dynamic-audit-loopback-standin: FAIL ($($failures -join '; '); $sec s)"
            exit 1
        }
        Write-Host "dynamic-audit-loopback-standin: PASS ($passed/5 endpoints on 127.0.0.1:$listenPort; $sec s)"
        exit 0
    }
    catch {
        Write-Host "dynamic-audit-loopback-standin: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
        exit 2
    }
    finally {
        try { [System.IO.File]::WriteAllText($stopMarker, 'stop') } catch { }
        if ($null -ne $ps) { $ps.Dispose() }
        try { $listener.Stop() } catch { }
        if (Test-Path -LiteralPath $resolvedWork) {
            if (Get-Command Remove-FileDoItem -ErrorAction SilentlyContinue) {
                Remove-FileDoItem -Path $resolvedWork -Permanent -IgnoreErrors
            } else {
                Remove-Item -LiteralPath $resolvedWork -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }
}

if ($Serve) {
    try {
        $listener.Start()
        if ($ReadyFile) {
            $readyDir = Split-Path -Parent $ReadyFile
            if ($readyDir -and -not (Test-Path -LiteralPath $readyDir)) {
                New-Item -ItemType Directory -Path $readyDir -Force | Out-Null
            }
            $info = [ordered]@{
                port      = $listenPort
                baseUrl   = "http://127.0.0.1:$listenPort"
                endpoints = @($routes.Keys | Sort-Object)
                pid       = $PID
            }
            $info | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ReadyFile -Encoding utf8NoBOM
        }
        Invoke-StandInServerLoop -Listener $listener -Routes $routes -StopFilePath $StopFile -MaxSeconds $DurationSeconds
        $swTotal.Stop()
        Write-Host "dynamic-audit-loopback-standin: PASS (served on 127.0.0.1:$listenPort; $([Math]::Round($swTotal.Elapsed.TotalSeconds, 2)) s)"
        exit 0
    }
    catch {
        Write-Host "dynamic-audit-loopback-standin: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
        exit 2
    }
    finally {
        try { $listener.Stop() } catch { }
    }
}

Write-Host 'dynamic-audit-loopback-standin: COULD NOT VERIFY (specify -SelfCheck or -Serve)'
exit 2
