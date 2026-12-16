#requires -Version 7.0
<#
.SYNOPSIS
    Deterministic loopback HTTP stand-in for tools/stage-walk with /guarded/ header enforcement.

.DESCRIPTION
    Serves generated media fixtures (guide.xml, stand.m3u8, radio.mp3, video.ts) on 127.0.0.1
    using System.Net.Sockets.TcpListener (no http.sys URL ACL required) with concurrent request
    handling and JSONL request logging. Paths under /guarded/ return 403 Forbidden unless both
    the expected User-Agent prefix and Referer header arrive.

    Exit codes (CHECK-VERDICT): 0 PASS, 1 FAIL, 2 COULD NOT VERIFY.
    Last stdout line: stage-walk-server: PASS|FAIL|COULD NOT VERIFY (..)
#>
[CmdletBinding()]
param(
    [int] $Port = 0,
    [string] $MediaDirectory = '',
    [string] $LogPath = '',
    [string] $UserAgentPrefix = 'SpStand/',
    [string] $ExpectedRefererPath = '/portal',
    [string] $ReadyFile = '',
    [string] $StopFile = '',
    [int] $DurationSeconds = 0,
    [ValidateSet('Auto', 'PureSynthetic', 'Ffmpeg')]
    [string] $MediaMode = 'Auto',
    [switch] $Serve,
    [switch] $SelfCheck
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'StageWalkMedia.ps1')

if (-not ('StageWalkHttpStandIn' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

public sealed class StageWalkHttpStandIn : IDisposable {
    private readonly TcpListener _listener;
    private readonly string _mediaRootFull;
    private readonly string _logPath;
    private readonly string _uaPrefix;
    private readonly string _expectedReferer127;
    private readonly string _expectedRefererLocalhost;
    private readonly object _logGate = new object();
    private CancellationTokenSource _cts;
    private Task _acceptLoop;

    public int Port { get; private set; }
    public string BaseUrl => "http://127.0.0.1:" + Port;

    public StageWalkHttpStandIn(int port, string mediaRoot, string logPath, string uaPrefix, string refererPath) {
        _mediaRootFull = Path.GetFullPath(mediaRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        _logPath = logPath;
        _uaPrefix = uaPrefix ?? string.Empty;
        string normalizedRef = string.IsNullOrEmpty(refererPath) ? "/portal" : (refererPath.StartsWith("/") ? refererPath : "/" + refererPath);
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _expectedReferer127 = "http://127.0.0.1:" + Port + normalizedRef;
        _expectedRefererLocalhost = "http://localhost:" + Port + normalizedRef;
    }

    public void StartBackground() {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _acceptLoop = Task.Run(async () => {
            while (!token.IsCancellationRequested) {
                try {
                    if (!_listener.Pending()) {
                        await Task.Delay(15, token).ConfigureAwait(false);
                        continue;
                    }
                    var client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    _ = Task.Run(() => HandleClient(client), CancellationToken.None);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (token.IsCancellationRequested) break; }
                catch { }
            }
        });
    }

    public void RunUntilStopped(string stopFile, int maxSeconds) {
        StartBackground();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true) {
            if (!string.IsNullOrWhiteSpace(stopFile) && File.Exists(stopFile)) break;
            if (maxSeconds > 0 && sw.Elapsed.TotalSeconds >= maxSeconds) break;
            Thread.Sleep(50);
        }
        Stop();
    }

    public void Stop() {
        try { _cts?.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        try { _acceptLoop?.Wait(1500); } catch { }
    }

    public void Dispose() {
        Stop();
        _cts?.Dispose();
    }

    private void HandleClient(TcpClient client) {
        using (client) {
            try {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 15000;
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, true)) {
                    var reqLine = reader.ReadLine();
                    if (string.IsNullOrWhiteSpace(reqLine)) return;

                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    while (true) {
                        var line = reader.ReadLine();
                        if (string.IsNullOrEmpty(line)) break;
                        int colon = line.IndexOf(':');
                        if (colon > 0) {
                            string k = line.Substring(0, colon).Trim();
                            string v = line.Substring(colon + 1).Trim();
                            headers[k] = v;
                        }
                    }

                    var parts = reqLine.Split(' ');
                    string method = parts.Length >= 1 ? parts[0].ToUpperInvariant() : "GET";
                    string rawTarget = parts.Length >= 2 ? parts[1] : "/";
                    int qIdx = rawTarget.IndexOf('?');
                    string rawPath = qIdx >= 0 ? rawTarget.Substring(0, qIdx) : rawTarget;
                    string decodedPath = Uri.UnescapeDataString(rawPath);
                    string rel = decodedPath.TrimStart('/');

                    headers.TryGetValue("User-Agent", out string ua);
                    headers.TryGetValue("Referer", out string referer);
                    ua = ua ?? string.Empty;
                    referer = referer ?? string.Empty;

                    int status = 200;
                    if (rel.StartsWith("guarded/", StringComparison.OrdinalIgnoreCase)) {
                        rel = rel.Substring(8);
                        bool uaOk = !string.IsNullOrEmpty(_uaPrefix) && ua.StartsWith(_uaPrefix, StringComparison.Ordinal);
                        bool refOk = string.Equals(referer, _expectedReferer127, StringComparison.Ordinal)
                            || string.Equals(referer, _expectedRefererLocalhost, StringComparison.Ordinal);
                        if (!uaOk || !refOk) {
                            status = 403;
                        }
                    }

                    string candidatePath = null;
                    if (status == 200) {
                        if (string.IsNullOrWhiteSpace(rel) || rel.Contains("..") || rel.Contains("\\")) {
                            status = 403;
                        } else {
                            string full = Path.GetFullPath(Path.Combine(_mediaRootFull, rel));
                            if (!full.StartsWith(_mediaRootFull, StringComparison.OrdinalIgnoreCase)) {
                                status = 403;
                            } else if (!File.Exists(full)) {
                                status = 404;
                            } else {
                                candidatePath = full;
                            }
                        }
                    }

                    long bytesSent = 0;
                    if (status != 200) {
                        string reason = status == 403 ? "Forbidden" : "Not Found";
                        byte[] errBody = Encoding.UTF8.GetBytes(reason);
                        string hdr = "HTTP/1.1 " + status + " " + reason + "\r\n"
                            + "Content-Type: text/plain; charset=utf-8\r\n"
                            + "Content-Length: " + errBody.Length + "\r\n"
                            + "Connection: close\r\n\r\n";
                        byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
                        stream.Write(hdrBytes, 0, hdrBytes.Length);
                        if (method != "HEAD") {
                            stream.Write(errBody, 0, errBody.Length);
                            bytesSent = errBody.Length;
                        }
                        stream.Flush();
                    } else {
                        var fi = new FileInfo(candidatePath);
                        string ct = ResolveContentType(candidatePath);
                        string hdr = "HTTP/1.1 200 OK\r\n"
                            + "Content-Type: " + ct + "\r\n"
                            + "Content-Length: " + fi.Length + "\r\n"
                            + "Accept-Ranges: none\r\n"
                            + "Connection: close\r\n\r\n";
                        byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
                        stream.Write(hdrBytes, 0, hdrBytes.Length);
                        if (method != "HEAD") {
                            using (var fs = File.OpenRead(candidatePath)) {
                                fs.CopyTo(stream);
                                bytesSent = fi.Length;
                            }
                        }
                        stream.Flush();
                    }

                    WriteLog(status, method, rawPath, ua, referer, bytesSent);
                }
            }
            catch {
                // Ignore client disconnects during media player teardown.
            }
        }
    }

    private static string ResolveContentType(string path) {
        if (path.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)) return "video/mp2t";
        if (path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) return "audio/mpeg";
        if (path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return "application/xml; charset=utf-8";
        if (path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase))
            return "application/vnd.apple.mpegurl; charset=utf-8";
        return "application/octet-stream";
    }

    private void WriteLog(int status, string method, string path, string ua, string referer, long bytes) {
        if (string.IsNullOrWhiteSpace(_logPath)) return;
        var entry = new Dictionary<string, object> {
            ["ts"] = DateTime.UtcNow.ToString("O"),
            ["status"] = status,
            ["method"] = method,
            ["path"] = path,
            ["userAgent"] = ua,
            ["referer"] = referer,
            ["bytes"] = bytes
        };
        string line = JsonSerializer.Serialize(entry) + "\n";
        lock (_logGate) {
            File.AppendAllText(_logPath, line, new UTF8Encoding(false));
        }
    }
}
'@
}

function Get-StageWalkServerLogEntries {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return @() }
    $entries = [System.Collections.Generic.List[object]]::new()
    foreach ($line in [System.IO.File]::ReadAllLines($Path)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $entries.Add(($line | ConvertFrom-Json))
    }
    return @($entries)
}

if ($SelfCheck) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $scratch = Join-Path ([System.IO.Path]::GetTempPath()) ('stage-walk-server-' + [guid]::NewGuid().ToString('N'))
    $server = $null
    $http = $null
    try {
        $mediaDir = Join-Path $scratch 'media'
        $logFile = Join-Path $scratch 'server-requests.jsonl'
        New-Item -ItemType Directory -Path $mediaDir -Force | Out-Null

        $server = [StageWalkHttpStandIn]::new($Port, $mediaDir, $logFile, $UserAgentPrefix, $ExpectedRefererPath)
        $base = $server.BaseUrl
        [void](New-StageWalkFixtures -OutputDirectory $mediaDir -BaseUrl $base -MediaMode $MediaMode -AudioFrames 16 -UserAgent ($UserAgentPrefix + '1.0') -RefererPath $ExpectedRefererPath)
        $server.StartBackground()

        $http = [System.Net.Http.HttpClient]::new()
        $http.Timeout = [TimeSpan]::FromSeconds(5)
        $failures = [System.Collections.Generic.List[string]]::new()
        $passed = 0

        # 1. guide.xml -> 200
        $r1 = $http.GetAsync("$base/guide.xml").GetAwaiter().GetResult()
        $b1 = $r1.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        if ([int]$r1.StatusCode -eq 200 -and $b1 -match '<channel id="stand\.tv">') { $passed++ } else { $failures.Add("guide.xml status=$([int]$r1.StatusCode)") }

        # 2. HEAD /guarded/video.ts without headers -> 403
        $req2 = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Head, "$base/guarded/video.ts")
        $r2 = $http.SendAsync($req2).GetAwaiter().GetResult()
        if ([int]$r2.StatusCode -eq 403) { $passed++ } else { $failures.Add("guarded-no-headers status=$([int]$r2.StatusCode)") }

        # 3. GET /guarded/video.ts with UA only (no Referer) -> 403
        $req3 = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, "$base/guarded/video.ts")
        [void]$req3.Headers.TryAddWithoutValidation('User-Agent', ($UserAgentPrefix + '1.0'))
        $r3 = $http.SendAsync($req3).GetAwaiter().GetResult()
        if ([int]$r3.StatusCode -eq 403) { $passed++ } else { $failures.Add("guarded-ua-only status=$([int]$r3.StatusCode)") }

        # 4. GET /guarded/video.ts with valid UA + Referer -> 200 & MPEG-TS sync byte 0x47
        $req4 = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, "$base/guarded/video.ts")
        [void]$req4.Headers.TryAddWithoutValidation('User-Agent', ($UserAgentPrefix + '1.0'))
        [void]$req4.Headers.TryAddWithoutValidation('Referer', "$base$ExpectedRefererPath")
        $r4 = $http.SendAsync($req4).GetAwaiter().GetResult()
        $b4 = $r4.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        if ([int]$r4.StatusCode -eq 200 -and $b4.Length -ge 188 -and $b4[0] -eq 0x47) { $passed++ } else { $failures.Add("guarded-valid status=$([int]$r4.StatusCode) bytes=$($b4.Length)") }

        # 5. GET /radio.mp3 -> 200 & MP3 frame sync 0xFF 0xFB
        $r5 = $http.GetAsync("$base/radio.mp3").GetAwaiter().GetResult()
        $b5 = $r5.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        if ([int]$r5.StatusCode -eq 200 -and $b5.Length -ge 417 -and $b5[0] -eq 0xFF -and $b5[1] -eq 0xFB) { $passed++ } else { $failures.Add("radio.mp3 status=$([int]$r5.StatusCode) bytes=$($b5.Length)") }

        # 6. GET /guarded/video.ts with valid Referer but wrong UA -> 403
        $req6a = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, "$base/guarded/video.ts")
        [void]$req6a.Headers.TryAddWithoutValidation('User-Agent', 'OtherPlayer/1.0')
        [void]$req6a.Headers.TryAddWithoutValidation('Referer', "$base$ExpectedRefererPath")
        $r6a = $http.SendAsync($req6a).GetAwaiter().GetResult()
        if ([int]$r6a.StatusCode -eq 403) { $passed++ } else { $failures.Add("guarded-wrong-ua status=$([int]$r6a.StatusCode)") }

        # 7. GET /missing.ts -> 404
        $r6 = $http.GetAsync("$base/missing.ts").GetAwaiter().GetResult()
        if ([int]$r6.StatusCode -eq 404) { $passed++ } else { $failures.Add("missing.ts status=$([int]$r6.StatusCode)") }

        # 8. Raw TCP path traversal attempt (bypasses HttpClient URI normalization) -> 403
        $tcp = [System.Net.Sockets.TcpClient]::new()
        try {
            $tcp.Connect('127.0.0.1', $server.Port)
            $ts = $tcp.GetStream()
            $rawReq = [System.Text.Encoding]::ASCII.GetBytes("GET /../secret.txt HTTP/1.1`r`nHost: 127.0.0.1`r`nConnection: close`r`n`r`n")
            $ts.Write($rawReq, 0, $rawReq.Length)
            $ts.Flush()
            $sr = [System.IO.StreamReader]::new($ts, [System.Text.Encoding]::ASCII)
            $statusLine = $sr.ReadLine()
            if ($statusLine -match '^HTTP/1\.1 403 ') { $passed++ } else { $failures.Add("path-traversal line=$statusLine") }
        }
        finally { $tcp.Dispose() }

        # 9. Structured JSONL request log recorded all 8 requests
        $logEntries = Get-StageWalkServerLogEntries -Path $logFile
        if ($logEntries.Count -eq 8 -and ($logEntries | Where-Object { $_.path -eq '/guarded/video.ts' -and $_.status -eq 200 }).Count -eq 1) {
            $passed++
        }
        else {
            $failures.Add("log entries=$($logEntries.Count)")
        }

        $sw.Stop()
        $sec = [Math]::Round($sw.Elapsed.TotalSeconds, 2)
        if ($failures.Count -gt 0) {
            Write-Host "stage-walk-server: FAIL ($($failures -join '; '); $sec s)"
            exit 1
        }
        Write-Host "stage-walk-server: PASS ($passed/9 probes on 127.0.0.1:$($server.Port); $sec s)"
        exit 0
    }
    catch {
        Write-Host "stage-walk-server: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
        exit 2
    }
    finally {
        if ($null -ne $http) { $http.Dispose() }
        if ($null -ne $server) { $server.Dispose() }
        if (Test-Path -LiteralPath $scratch) { Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

if ($Serve) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $server = $null
    try {
        if ([string]::IsNullOrWhiteSpace($MediaDirectory)) {
            throw 'MediaDirectory is required when -Serve is specified.'
        }
        New-Item -ItemType Directory -Path $MediaDirectory -Force | Out-Null
        if ($LogPath) {
            $logDir = Split-Path -Parent $LogPath
            if ($logDir -and -not (Test-Path -LiteralPath $logDir)) {
                New-Item -ItemType Directory -Path $logDir -Force | Out-Null
            }
        }

        $server = [StageWalkHttpStandIn]::new($Port, $MediaDirectory, $LogPath, $UserAgentPrefix, $ExpectedRefererPath)
        $base = $server.BaseUrl
        if (-not (Test-Path -LiteralPath (Join-Path $MediaDirectory 'guide.xml') -PathType Leaf)) {
            [void](New-StageWalkFixtures -OutputDirectory $MediaDirectory -BaseUrl $base -MediaMode $MediaMode -UserAgent ($UserAgentPrefix + '1.0') -RefererPath $ExpectedRefererPath)
        }

        if ($ReadyFile) {
            $readyDir = Split-Path -Parent $ReadyFile
            if ($readyDir -and -not (Test-Path -LiteralPath $readyDir)) {
                New-Item -ItemType Directory -Path $readyDir -Force | Out-Null
            }
            $info = [ordered]@{
                port       = $server.Port
                baseUrl    = $base
                mediaDir   = [System.IO.Path]::GetFullPath($MediaDirectory)
                logPath    = $LogPath
                refererUrl = ($base + $(if ($ExpectedRefererPath.StartsWith('/')) { $ExpectedRefererPath } else { '/' + $ExpectedRefererPath }))
                pid        = $PID
            }
            $info | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ReadyFile -Encoding utf8NoBOM
        }

        $server.RunUntilStopped($StopFile, $DurationSeconds)
        $sw.Stop()
        Write-Host "stage-walk-server: PASS (served on 127.0.0.1:$($server.Port); $([Math]::Round($sw.Elapsed.TotalSeconds, 2)) s)"
        exit 0
    }
    catch {
        Write-Host "stage-walk-server: COULD NOT VERIFY ($($_.Exception.Message -replace '\s+', ' '))"
        exit 2
    }
    finally {
        if ($null -ne $server) { $server.Dispose() }
    }
}

Write-Host 'stage-walk-server: COULD NOT VERIFY (specify -SelfCheck or -Serve)'
exit 2
