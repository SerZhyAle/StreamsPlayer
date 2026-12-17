<#
.SYNOPSIS
    Shared FileDO CLI wrapper with capability probing, friction detection, and native fallbacks.

.DESCRIPTION
    Dot-sourced helper library for StreamsPlayer build, release, packaging, help, site, and store
    scripts (STRWIN-0413, paired with filedo:FILEDO-0312 and canon:CANONR-0463).
    Works under both PowerShell 7 (pwsh) and Windows PowerShell 5.1 (powershell).
    Probes `filedo commands --json` once per process, appends `nohist` only on operations that
    advertise it in `commands --json`, appends `--json`, detects unexpected exit codes or
    JSON/exitCode mismatches with concrete fix hints, and falls back cleanly to native
    PowerShell/.NET operations when `filedo.exe` is absent (e.g., CI runners) or lacks the
    requested operation.
    Set FILEDO_CLI_DISABLE=1 to force native fallback, or FILEDO_CLI_FRICTION_LOG to a JSONL
    path to capture structured friction records.
#>

if (-not (Get-Variable -Name 'FileDoCliProbed' -Scope Script -ErrorAction SilentlyContinue)) {
    $script:FileDoCliProbed = $false
}
if (-not (Get-Variable -Name 'FileDoCliCache' -Scope Script -ErrorAction SilentlyContinue)) {
    $script:FileDoCliCache = $null
}

function Reset-FileDoCliCache {
    $script:FileDoCliCache = $null
    $script:FileDoCliProbed = $false
}

function Write-FileDoFrictionRecord {
    param(
        [Parameter(Mandatory)][string]$Operation,
        [Parameter(Mandatory)][string[]]$Arguments,
        [Parameter(Mandatory)][int]$ExitCode,
        [Parameter(Mandatory)][string]$Friction,
        [string]$FixHint = '',
        [string]$RawTail = ''
    )

    $logPath = $env:FILEDO_CLI_FRICTION_LOG
    if ([string]::IsNullOrWhiteSpace($logPath)) { return }

    try {
        $dir = Split-Path -Parent $logPath
        if ($dir -and -not [IO.Directory]::Exists($dir)) {
            [void][IO.Directory]::CreateDirectory($dir)
        }
        $tail = if ($RawTail.Length -gt 600) { $RawTail.Substring($RawTail.Length - 600) } else { $RawTail }
        $row = [ordered]@{
            timestampUtc = [DateTime]::UtcNow.ToString('o')
            operation    = $Operation
            arguments    = @($Arguments)
            exitCode     = $ExitCode
            friction     = $Friction
            fixHint      = $FixHint
            outputTail   = $tail
        }
        $line = ($row | ConvertTo-Json -Compress -Depth 4) + [Environment]::NewLine
        [IO.File]::AppendAllText($logPath, $line, [Text.UTF8Encoding]::new($false))
    } catch {
        # Never turn friction telemetry into a caller failure.
    }
}

function Get-FileDoFrictionFixHint {
    param(
        [string]$Operation,
        [int]$ExitCode,
        [string]$FrictionText,
        [string]$RawText
    )

    $combined = "$FrictionText $RawText"
    if ($combined -match 'nohist|Expected --name with one non-empty value') {
        return "Accept/ignore 'nohist' across all FileDO command families (query/vd) or filter by 'commands --json' options."
    }
    if ($combined -match 'non-JSON|JSON parse|empty output') {
        return "Ensure 'filedo $Operation --json' emits a single valid JSON object on stdout even on errors."
    }
    if ($combined -match 'ExitCode mismatch') {
        return "Align process exitCode with the JSON payload 'exitCode' field for 'filedo $Operation'."
    }
    if ($ExitCode -eq 10) {
        return "Verify CLI argument order/flags for 'filedo $Operation' against 'filedo commands --json' and consider accepting standard option aliases."
    }
    return "Inspect 'filedo $Operation' failure (exit $ExitCode) and log a FileDO fix ticket if unexpected."
}

function Invoke-FileDoExe {
    # FileDO writes UTF-8, while PowerShell decodes a native program with the console encoding: an OEM console
    # (cp866) would damage every non-ASCII path in the answer.
    param(
        [Parameter(Mandatory)][string]$Exe,
        [Parameter(Mandatory)][string[]]$Arguments
    )
    $saved = $null
    try {
        $saved = [Console]::OutputEncoding
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    } catch {
        $saved = $null
    }
    try {
        & $Exe @Arguments 2>&1
    } finally {
        if ($null -ne $saved) {
            try { [Console]::OutputEncoding = $saved } catch { }
        }
    }
}

function Resolve-FileDoCli {
    if ($env:FILEDO_CLI_DISABLE -eq '1') {
        return $null
    }
    if ($script:FileDoCliProbed) {
        return $script:FileDoCliCache
    }
    $script:FileDoCliProbed = $true

    $candidates = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($env:FILEDO_CLI_EXE)) {
        [void]$candidates.Add($env:FILEDO_CLI_EXE)
    }
    # An extensionless 'filedo' on PATH (a Git Bash shim) opens the "Select an app" dialog and blocks the caller.
    $cmd = Get-Command filedo -CommandType Application -All -ErrorAction SilentlyContinue |
        Where-Object { $env:OS -ne 'Windows_NT' -or [IO.Path]::GetExtension($_.Source) } |
        Select-Object -First 1
    if ($cmd -and $cmd.Source) {
        [void]$candidates.Add($cmd.Source)
    }
    if (-not [string]::IsNullOrWhiteSpace($env:SZA_DELIVERY_ROOT)) {
        [void]$candidates.Add((Join-Path $env:SZA_DELIVERY_ROOT 'filedo.exe'))
    }

    $exe = $null
    foreach ($c in $candidates) {
        if ($c -and (Test-Path -LiteralPath $c -PathType Leaf)) {
            $exe = $c
            break
        }
    }
    if (-not $exe) {
        $script:FileDoCliCache = $null
        return $null
    }

    $ops = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $noHistOps = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $options = @{}
    try {
        $raw = Invoke-FileDoExe -Exe $exe -Arguments @('commands', '--json')
        $code = $LASTEXITCODE
        $text = ($raw | Out-String).Trim()
        if ($code -ne 0 -or -not $text) {
            $friction = "friction on 'commands --json': exit=$code"
            $hint = "Ensure 'filedo commands --json' returns exit 0 and valid JSON."
            Write-Warning "[filedo-cli] $friction | fix: $hint"
            Write-FileDoFrictionRecord -Operation 'commands' -Arguments @('commands', '--json') -ExitCode $code -Friction $friction -FixHint $hint -RawTail $text
            $script:FileDoCliCache = $null
            return $null
        }
        $manifest = $text | ConvertFrom-Json
        if ($manifest.PSObject.Properties['families']) {
            foreach ($fam in @($manifest.families)) {
                foreach ($op in @($fam.operations)) {
                    if ($op -and $op.PSObject.Properties['name'] -and $op.name) {
                        $opName = [string]$op.name
                        [void]$ops.Add($opName)
                        if ($op.PSObject.Properties['options']) {
                            $options[$opName] = [string[]]@($op.options)
                            if (@($op.options) -contains 'nohist') {
                                [void]$noHistOps.Add($opName)
                            }
                        }
                    }
                }
            }
        }
        if ($manifest.PSObject.Properties['commands']) {
            foreach ($c in @($manifest.commands)) {
                if ($c -and $c.PSObject.Properties['name'] -and $c.name) {
                    [void]$ops.Add([string]$c.name)
                }
            }
        }
    } catch {
        $friction = "friction probing '$exe commands --json': $($_.Exception.Message)"
        $hint = "Ensure 'filedo commands --json' outputs valid UTF-8 JSON."
        Write-Warning "[filedo-cli] $friction | fix: $hint"
        Write-FileDoFrictionRecord -Operation 'commands' -Arguments @('commands', '--json') -ExitCode -1 -Friction $friction -FixHint $hint -RawTail $_.Exception.Message
        $script:FileDoCliCache = $null
        return $null
    }

    $script:FileDoCliCache = @{
        Exe       = $exe
        Ops       = $ops
        NoHistOps = $noHistOps
        Options   = $options
    }
    return $script:FileDoCliCache
}

function Test-FileDoCliOption {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Operation,
        [Parameter(Mandatory)][string]$Option
    )
    $cli = Resolve-FileDoCli
    if ($null -eq $cli -or -not $cli.Options.ContainsKey($Operation)) { return $false }
    return ($cli.Options[$Operation] -contains $Option)
}

function Test-FileDoCliOperation {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Name
    )
    $cli = Resolve-FileDoCli
    if ($null -eq $cli) { return $false }
    return $cli.Ops.Contains($Name)
}

function Invoke-FileDoJson {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Operation,
        [Parameter(Mandatory)][string[]]$Arguments,
        [int[]]$AllowExitCodes = @(0)
    )
    $cli = Resolve-FileDoCli
    if ($null -eq $cli -or -not $cli.Ops.Contains($Operation)) {
        return [pscustomobject]@{
            Available = $false
            Ok        = $false
            ExitCode  = -1
            Json      = $null
            Raw       = ''
            Friction  = $null
            FixHint   = $null
        }
    }

    $argv = New-Object System.Collections.Generic.List[string]
    foreach ($a in $Arguments) {
        if ($null -ne $a -and $a -ne '') { [void]$argv.Add([string]$a) }
    }
    if ($cli.NoHistOps.Contains($Operation) -and ($argv -notcontains 'nohist') -and ($argv -notcontains 'no_history')) {
        [void]$argv.Add('nohist')
    }
    if ($argv -notcontains '--json') {
        [void]$argv.Add('--json')
    }

    $rawLines = @(Invoke-FileDoExe -Exe $cli.Exe -Arguments $argv.ToArray())
    $exitCode = $LASTEXITCODE
    $rawText = ($rawLines | ForEach-Object { [string]$_ }) -join "`n"
    $lastLine = @($rawLines | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ }) | Select-Object -Last 1

    $parsed = $null
    $parseErr = $null
    if ($lastLine -and $lastLine.StartsWith('{')) {
        try {
            $parsed = $lastLine | ConvertFrom-Json
        } catch {
            $parseErr = $_.Exception.Message
        }
    } elseif ($lastLine) {
        $parseErr = "non-JSON output: $lastLine"
    } else {
        $parseErr = 'empty output'
    }

    $friction = $null
    if ($parseErr) {
        $friction = "JSON parse friction on '$Operation' (exit $exitCode): $parseErr"
    } elseif ($parsed.PSObject.Properties['exitCode'] -and [int]$parsed.exitCode -ne $exitCode) {
        $friction = "ExitCode mismatch on '$Operation': process=$exitCode json=$($parsed.exitCode)"
    } elseif ($AllowExitCodes -notcontains $exitCode) {
        $msg = if ($parsed.PSObject.Properties['message'] -and $parsed.message) { [string]$parsed.message } else { $lastLine }
        $friction = "Command '$Operation' exited $($exitCode): $msg"
    }

    $fixHint = $null
    if ($friction) {
        $fixHint = Get-FileDoFrictionFixHint -Operation $Operation -ExitCode $exitCode -FrictionText $friction -RawText $rawText
        Write-Warning "[filedo-cli] $friction | fix: $fixHint"
        Write-FileDoFrictionRecord -Operation $Operation -Arguments $argv.ToArray() -ExitCode $exitCode -Friction $friction -FixHint $fixHint -RawTail $rawText
    }

    $ok = ($AllowExitCodes -contains $exitCode) -and ($null -ne $parsed)
    return [pscustomobject]@{
        Available = $true
        Ok        = $ok
        ExitCode  = $exitCode
        Json      = $parsed
        Raw       = $rawText
        Friction  = $friction
        FixHint   = $fixHint
    }
}

function ConvertTo-FileDoFullPath([string]$Path) {
    if ([IO.Path]::IsPathRooted($Path)) {
        return [IO.Path]::GetFullPath($Path)
    }
    return [IO.Path]::GetFullPath((Join-Path (Get-Location).Path $Path))
}

function Get-FileDoSha256 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [switch]$Upper
    )
    $full = ConvertTo-FileDoFullPath $Path
    $res = Invoke-FileDoJson -Operation 'hash' -Arguments @('hash', $full)
    if ($res.Available) {
        if (-not $res.Ok -or -not $res.Json.PSObject.Properties['data'] -or -not $res.Json.data -or -not $res.Json.data.PSObject.Properties['hash'] -or -not $res.Json.data.hash) {
            throw "filedo hash failed for '$Path' (exit $($res.ExitCode)): $($res.Friction)"
        }
        $hex = [string]$res.Json.data.hash
        if ($Upper) { return $hex.ToUpperInvariant() }
        return $hex.ToLowerInvariant()
    }
    $hex = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash
    if ($Upper) { return $hex.ToUpperInvariant() }
    return $hex.ToLowerInvariant()
}

function Get-FileDoDirSha256Map {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [switch]$Upper
    )
    $full = ConvertTo-FileDoFullPath $Path
    $map = New-Object System.Collections.Hashtable ([System.StringComparer]::OrdinalIgnoreCase)
    if (-not (Test-Path -LiteralPath $full -PathType Container)) {
        return $map
    }

    $res = Invoke-FileDoJson -Operation 'hash' -Arguments @('hash', $full)
    if ($res.Available) {
        if (-not $res.Ok -or -not $res.Json.PSObject.Properties['data'] -or -not $res.Json.data) {
            throw "filedo hash failed for folder '$Path' (exit $($res.ExitCode)): $($res.Friction)"
        }
        $entries = if ($res.Json.data.PSObject.Properties['files']) { @($res.Json.data.files) } else { @() }
        foreach ($entry in $entries) {
            if (-not $entry -or -not $entry.PSObject.Properties['path'] -or -not $entry.PSObject.Properties['hash']) { continue }
            if (-not $entry.path -or -not $entry.hash) { continue }
            $rel = ([string]$entry.path) -replace '\\', '/'
            $hex = [string]$entry.hash
            $hex = if ($Upper) { $hex.ToUpperInvariant() } else { $hex.ToLowerInvariant() }
            $map[$rel] = $hex
            $abs = [IO.Path]::GetFullPath((Join-Path $full ($rel -replace '/', '\')))
            $map[$abs] = $hex
        }
        return $map
    }

    $basePrefix = $full.TrimEnd('\', '/') + '\'
    foreach ($f in @(Get-ChildItem -LiteralPath $full -Recurse -File)) {
        $rel = if ($f.FullName.StartsWith($basePrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            $f.FullName.Substring($basePrefix.Length) -replace '\\', '/'
        } else {
            $f.Name
        }
        $hex = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash
        $hex = if ($Upper) { $hex.ToUpperInvariant() } else { $hex.ToLowerInvariant() }
        $map[$rel] = $hex
        $map[$f.FullName] = $hex
    }
    return $map
}

function Copy-FileDoItem {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Destination,
        [switch]$Replace,
        [switch]$Permanent
    )
    $srcFull = ConvertTo-FileDoFullPath $Source
    $dstFull = ConvertTo-FileDoFullPath $Destination

    if (Test-FileDoCliOperation 'copy') {
        $srcIsDir = Test-Path -LiteralPath $srcFull -PathType Container
        if ($srcIsDir) {
            if (-not (Test-Path -LiteralPath $dstFull -PathType Container)) {
                [void][IO.Directory]::CreateDirectory($dstFull)
            }
        } else {
            $dstParent = if (Test-Path -LiteralPath $dstFull -PathType Container) { $dstFull } else { Split-Path -Parent $dstFull }
            if ($dstParent -and -not (Test-Path -LiteralPath $dstParent -PathType Container)) {
                [void][IO.Directory]::CreateDirectory($dstParent)
            }
        }

        $argsList = New-Object System.Collections.Generic.List[string]
        [void]$argsList.Add('copy')
        [void]$argsList.Add($srcFull)
        [void]$argsList.Add($dstFull)
        if ($Replace) { [void]$argsList.Add('replace') }
        if ($Permanent) { [void]$argsList.Add('--permanent') }
        $allow = if ($Replace) { @(0) } else { @(0, 2) }
        $res = Invoke-FileDoJson -Operation 'copy' -Arguments $argsList.ToArray() -AllowExitCodes $allow
        if (-not $res.Ok) {
            throw "filedo copy failed '$Source' -> '$Destination' (exit $($res.ExitCode)): $($res.Friction)"
        }
        return
    }

    if (Test-Path -LiteralPath $srcFull -PathType Container) {
        if (-not (Test-Path -LiteralPath $dstFull -PathType Container)) {
            [void][IO.Directory]::CreateDirectory($dstFull)
        }
        foreach ($child in @(Get-ChildItem -LiteralPath $srcFull -Force)) {
            Copy-Item -LiteralPath $child.FullName -Destination $dstFull -Recurse -Force:$Replace
        }
    } else {
        $dstParent = if (Test-Path -LiteralPath $dstFull -PathType Container) { $dstFull } else { Split-Path -Parent $dstFull }
        if ($dstParent -and -not (Test-Path -LiteralPath $dstParent -PathType Container)) {
            [void][IO.Directory]::CreateDirectory($dstParent)
        }
        Copy-Item -LiteralPath $srcFull -Destination $dstFull -Force:$Replace
    }
}

function Move-FileDoItem {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Destination,
        [switch]$Replace,
        [switch]$Permanent
    )
    $srcFull = ConvertTo-FileDoFullPath $Source
    $dstFull = ConvertTo-FileDoFullPath $Destination

    $dstParent = Split-Path -Parent $dstFull
    if ($dstParent -and -not (Test-Path -LiteralPath $dstParent -PathType Container)) {
        [void][IO.Directory]::CreateDirectory($dstParent)
    }

    if (Test-FileDoCliOperation 'move') {
        $argsList = New-Object System.Collections.Generic.List[string]
        [void]$argsList.Add('move')
        [void]$argsList.Add($srcFull)
        [void]$argsList.Add($dstFull)
        [void]$argsList.Add('--yes')
        if ($Replace) { [void]$argsList.Add('--replace') }
        if ($Permanent) {
            [void]$argsList.Add('--permanent')
            if (Test-FileDoCliOption -Operation 'move' -Option '--no-undo') {
                [void]$argsList.Add('--no-undo')
            }
        }
        $res = Invoke-FileDoJson -Operation 'move' -Arguments $argsList.ToArray() -AllowExitCodes @(0)
        if (-not $res.Ok) {
            throw "filedo move failed '$Source' -> '$Destination' (exit $($res.ExitCode)): $($res.Friction)"
        }
        return
    }

    Move-Item -LiteralPath $srcFull -Destination $dstFull -Force:$Replace
}

function Remove-FileDoItem {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [switch]$Permanent,
        [switch]$IgnoreErrors
    )
    $full = ConvertTo-FileDoFullPath $Path
    if (-not (Test-Path -LiteralPath $full)) {
        return
    }

    if (Test-FileDoCliOperation 'delete') {
        $argsList = New-Object System.Collections.Generic.List[string]
        [void]$argsList.Add('delete')
        [void]$argsList.Add($full)
        [void]$argsList.Add('--yes')
        if ($Permanent) { [void]$argsList.Add('--permanent') }
        $res = Invoke-FileDoJson -Operation 'delete' -Arguments $argsList.ToArray() -AllowExitCodes @(0, 11)
        if ($res.Ok -and -not (Test-Path -LiteralPath $full)) {
            return
        }
        if ($res.ExitCode -eq 11 -and -not (Test-Path -LiteralPath $full)) {
            return
        }
        if ($IgnoreErrors) {
            Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction SilentlyContinue
            return
        }
        throw "filedo delete failed for '$Path' (exit $($res.ExitCode)): $($res.Friction)"
    }

    if ($IgnoreErrors) {
        Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction SilentlyContinue
    } else {
        Remove-Item -LiteralPath $full -Recurse -Force
    }
}

function Get-FileDoProcesses {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Name
    )
    $exeName = if ($Name.EndsWith('.exe', [System.StringComparison]::OrdinalIgnoreCase)) { $Name } else { "$Name.exe" }
    $res = Invoke-FileDoJson -Operation 'query processes' -Arguments @('query', 'processes', '--name', $exeName)
    if ($res.Available -and $res.Ok -and $res.Json.PSObject.Properties['data'] -and $res.Json.data -and $res.Json.data.PSObject.Properties['processes']) {
        return @($res.Json.data.processes)
    }
    $short = [IO.Path]::GetFileNameWithoutExtension($Name)
    return @(Get-Process -Name $short -ErrorAction SilentlyContinue | ForEach-Object {
        $pPath = try { $_.Path } catch { $null }
        [pscustomobject]@{ pid = $_.Id; name = "$($_.ProcessName).exe"; path = $pPath }
    })
}

function Get-FileDoProcessPath {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][int]$ProcessId
    )
    # FileDO 2612161400 executes --pid cleanly despite omitting it from commands --json (FILEDO-0390/FILEDO-0392);
    # allow exit 10 so older builds fall back smoothly to Get-Process.
    $res = Invoke-FileDoJson -Operation 'query processes' -Arguments @('query', 'processes', '--pid', [string]$ProcessId) -AllowExitCodes @(0, 10)
    if ($res.Available -and $res.Ok -and $res.ExitCode -eq 0 -and $res.Json.PSObject.Properties['data'] -and $res.Json.data -and $res.Json.data.PSObject.Properties['processes']) {
        $first = @($res.Json.data.processes) | Select-Object -First 1
        if ($first -and $first.PSObject.Properties['path'] -and -not [string]::IsNullOrWhiteSpace([string]$first.path)) {
            return [string]$first.path
        }
    }
    try {
        $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if ($p) { return $p.Path }
    } catch { }
    return $null
}

function Sync-FileDoMirror {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Destination,
        [switch]$Permanent,
        [switch]$Verify
    )
    $srcFull = ConvertTo-FileDoFullPath $Source
    $dstFull = ConvertTo-FileDoFullPath $Destination
    if (-not (Test-Path -LiteralPath $dstFull -PathType Container)) {
        [void][IO.Directory]::CreateDirectory($dstFull)
    }

    if (Test-FileDoCliOperation 'mirror') {
        $argsList = New-Object System.Collections.Generic.List[string]
        [void]$argsList.Add('mirror')
        [void]$argsList.Add($srcFull)
        [void]$argsList.Add('to')
        [void]$argsList.Add($dstFull)
        [void]$argsList.Add('--prune')
        [void]$argsList.Add('--yes')
        if ($Permanent) { [void]$argsList.Add('--permanent') }
        if ($Verify) { [void]$argsList.Add('--verify') }
        $res = Invoke-FileDoJson -Operation 'mirror' -Arguments $argsList.ToArray() -AllowExitCodes @(0)
        if ($res.Ok) {
            return
        }
        if ($res.ExitCode -ne 12) {
            throw "filedo mirror failed '$Source' -> '$Destination' (exit $($res.ExitCode)): $($res.Friction)"
        }
        # Exit 12 is protected-target refusal (e.g., FileDO's own install directory): fall back to native robocopy.
    }

    & robocopy $srcFull $dstFull /MIR /R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "robocopy failed (exit $LASTEXITCODE) mirroring '$Source' -> '$Destination'."
    }
    $global:LASTEXITCODE = 0
}

function Test-FileDoProcessRunning {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Name
    )
    return (@(Get-FileDoProcesses -Name $Name).Count -gt 0)
}

function New-FileDoZip {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Destination,
        [switch]$IncludeRoot
    )
    $srcFull = ConvertTo-FileDoFullPath $Source
    $dstFull = ConvertTo-FileDoFullPath $Destination
    $dstParent = Split-Path -Parent $dstFull
    if ($dstParent -and -not (Test-Path -LiteralPath $dstParent -PathType Container)) {
        [void][IO.Directory]::CreateDirectory($dstParent)
    }
    if (Test-Path -LiteralPath $dstFull) {
        Remove-FileDoItem -Path $dstFull -Permanent
    }

    $supportsIncludeRoot = Test-FileDoCliOption -Operation 'backup' -Option '--include-root'
    if ((Test-Path -LiteralPath $srcFull -PathType Container) -and $dstFull.EndsWith('.zip', [System.StringComparison]::OrdinalIgnoreCase) -and (Test-FileDoCliOperation 'backup') -and (-not $IncludeRoot -or $supportsIncludeRoot)) {
        $argsList = New-Object System.Collections.Generic.List[string]
        [void]$argsList.Add('backup')
        [void]$argsList.Add($srcFull)
        [void]$argsList.Add('to')
        [void]$argsList.Add($dstFull)
        [void]$argsList.Add('y')
        if ($IncludeRoot) { [void]$argsList.Add('--include-root') }
        $res = Invoke-FileDoJson -Operation 'backup' -Arguments $argsList.ToArray()
        if ($res.Ok -and (Test-Path -LiteralPath $dstFull -PathType Leaf)) {
            return
        }
        throw "filedo backup failed '$Source' -> '$Destination' (exit $($res.ExitCode)): $($res.Friction)"
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $srcFull -PathType Container) {
        [System.IO.Compression.ZipFile]::CreateFromDirectory(
            $srcFull,
            $dstFull,
            [System.IO.Compression.CompressionLevel]::Optimal,
            [bool]$IncludeRoot
        )
    } else {
        Compress-Archive -LiteralPath $srcFull -DestinationPath $dstFull -Force
    }
}

function Get-FileDoZipEntry {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    $full = ConvertTo-FileDoFullPath $Path
    if (Test-FileDoCliOperation 'archive list') {
        $res = Invoke-FileDoJson -Operation 'archive list' -Arguments @('archive', 'list', $full) -AllowExitCodes @(0, 11)
        if (-not $res.Ok -or $res.ExitCode -ne 0) {
            $why = if ($res.Json -and $res.Json.PSObject.Properties['message']) { [string]$res.Json.message } else { [string]$res.Friction }
            throw "filedo archive list failed for '$Path' (exit $($res.ExitCode)): $why"
        }
        $entries = if ($res.Json.PSObject.Properties['data'] -and $res.Json.data -and $res.Json.data.PSObject.Properties['entries']) { @($res.Json.data.entries) } else { @() }
        foreach ($e in $entries) {
            if ($e) {
                [pscustomobject]@{
                    Name   = [string]$e.path
                    Length = [long]$e.uncompressedSize
                    IsDir  = [bool]($e.PSObject.Properties['dir'] -and $e.dir)
                }
            }
        }
        return
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($full)
    try {
        foreach ($e in $zip.Entries) {
            [pscustomobject]@{
                Name   = $e.FullName
                Length = [long]$e.Length
                IsDir  = $e.FullName.EndsWith('/')
            }
        }
    } finally {
        $zip.Dispose()
    }
}

function Get-FileDoZipEntryText {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Entry,
        [switch]$IgnoreCase,
        [object[]]$Listed
    )
    $full = ConvertTo-FileDoFullPath $Path
    $want = $Entry -replace '\\', '/'
    $matching = {
        param($name)
        $norm = ([string]$name) -replace '\\', '/'
        if ($IgnoreCase) { $norm -ieq $want } else { $norm -ceq $want }
    }
    if ((Test-FileDoCliOperation 'archive list') -and (Test-FileDoCliOperation 'archive extract')) {
        # Listed first: `archive extract` exits 10 for both missing entry and bad argument (FILEDO-0391).
        if (-not $PSBoundParameters.ContainsKey('Listed')) { $Listed = @(Get-FileDoZipEntry -Path $full) }
        $stored = @($Listed | Where-Object { & $matching $_.Name } | ForEach-Object { $_.Name }) | Select-Object -First 1
        if (-not $stored) { return $null }
        $tmp = Join-Path ([IO.Path]::GetTempPath()) ('sp-zip-entry-' + [guid]::NewGuid().ToString('N'))
        try {
            $res = Invoke-FileDoJson -Operation 'archive extract' -Arguments @('archive', 'extract', $full, '--entry', $stored, '--out', $tmp)
            if (-not $res.Ok) {
                throw "filedo archive extract failed for '$Entry' in '$Path' (exit $($res.ExitCode)): $($res.Friction)"
            }
            return [IO.File]::ReadAllText($tmp)
        } finally {
            if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) }
        }
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($full)
    try {
        $found = @($zip.Entries | Where-Object { & $matching $_.FullName }) | Select-Object -First 1
        if (-not $found) { return $null }
        $reader = [IO.StreamReader]::new($found.Open(), [Text.Encoding]::UTF8, $true)
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally {
        $zip.Dispose()
    }
}

function Expand-FileDoZipEntry {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Entry,
        [Parameter(Mandatory)][string]$Destination,
        [switch]$IgnoreCase,
        [switch]$Replace,
        [object[]]$Listed
    )
    $full = ConvertTo-FileDoFullPath $Path
    $dstFull = ConvertTo-FileDoFullPath $Destination
    $want = $Entry -replace '\\', '/'
    $matching = {
        param($name)
        $norm = ([string]$name) -replace '\\', '/'
        if ($IgnoreCase) { $norm -ieq $want } else { $norm -ceq $want }
    }
    $dstParent = Split-Path -Parent $dstFull
    if ($dstParent -and -not (Test-Path -LiteralPath $dstParent -PathType Container)) {
        [void][IO.Directory]::CreateDirectory($dstParent)
    }

    if ((Test-FileDoCliOperation 'archive list') -and (Test-FileDoCliOperation 'archive extract')) {
        if (-not $PSBoundParameters.ContainsKey('Listed')) { $Listed = @(Get-FileDoZipEntry -Path $full) }
        $stored = @($Listed | Where-Object { & $matching $_.Name } | ForEach-Object { $_.Name }) | Select-Object -First 1
        if (-not $stored) { return $false }
        $argsList = New-Object System.Collections.Generic.List[string]
        [void]$argsList.Add('archive')
        [void]$argsList.Add('extract')
        [void]$argsList.Add($full)
        [void]$argsList.Add('--entry')
        [void]$argsList.Add($stored)
        [void]$argsList.Add('--out')
        [void]$argsList.Add($dstFull)
        if ($Replace) { [void]$argsList.Add('--replace') }
        $res = Invoke-FileDoJson -Operation 'archive extract' -Arguments $argsList.ToArray()
        if (-not $res.Ok) {
            throw "filedo archive extract failed for '$Entry' in '$Path' (exit $($res.ExitCode)): $($res.Friction)"
        }
        return $true
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($full)
    try {
        $found = @($zip.Entries | Where-Object { & $matching $_.FullName }) | Select-Object -First 1
        if (-not $found) { return $false }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($found, $dstFull, [bool]$Replace)
        return $true
    } finally {
        $zip.Dispose()
    }
}

function Get-FileDoSubdirectories {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    $full = ConvertTo-FileDoFullPath $Path
    if (-not (Test-Path -LiteralPath $full -PathType Container)) {
        return @()
    }
    if ((Test-FileDoCliOperation 'list') -and (Test-FileDoCliOption -Operation 'list' -Option '--dirs')) {
        $res = Invoke-FileDoJson -Operation 'list' -Arguments @('list', $full, '--dirs', '--depth', '1')
        if (-not $res.Ok) {
            throw "filedo list --dirs failed for '$Path' (exit $($res.ExitCode)): $($res.Friction)"
        }
        $entries = if ($res.Json.PSObject.Properties['data'] -and $res.Json.data -and $res.Json.data.PSObject.Properties['entries']) { @($res.Json.data.entries) } else { @() }
        return @($entries | Where-Object { $_ } | ForEach-Object {
            [pscustomobject]@{
                Name     = [string]$_.name
                FullName = [IO.Path]::GetFullPath((Join-Path $full ([string]$_.path)))
            }
        })
    }
    return @(Get-ChildItem -LiteralPath $full -Directory -ErrorAction SilentlyContinue | ForEach-Object {
        [pscustomobject]@{
            Name     = $_.Name
            FullName = $_.FullName
        }
    })
}

function Wait-FileDoPid {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][int]$ProcessId,
        [string]$Timeout = '10s'
    )
    # `filedo wait --pid` returns exit 11 when the process already exited before waiting starts.
    $res = Invoke-FileDoJson -Operation 'wait' -Arguments @('wait', '--pid', [string]$ProcessId, '--timeout', $Timeout) -AllowExitCodes @(0, 2, 11)
    if ($res.Available) {
        return ($res.ExitCode -eq 0 -or $res.ExitCode -eq 11)
    }
    try {
        $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if (-not $p) { return $true }
        $ms = 10000
        if ($Timeout -match '^(\d+)s$') { $ms = [int]$Matches[1] * 1000 }
        elseif ($Timeout -match '^(\d+)ms$') { $ms = [int]$Matches[1] }
        return $p.WaitForExit($ms)
    } catch {
        return $true
    }
}

function Wait-FileDoPath {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][ValidateSet('exists', 'absent', 'stable', 'unlocked')][string]$Condition,
        [string]$Timeout = '10s'
    )
    $full = ConvertTo-FileDoFullPath $Path
    $res = Invoke-FileDoJson -Operation 'wait' -Arguments @('wait', $full, "--$Condition", '--timeout', $Timeout) -AllowExitCodes @(0, 2)
    if ($res.Available) {
        return ($res.ExitCode -eq 0)
    }
    $ms = 10000
    if ($Timeout -match '^(\d+)s$') { $ms = [int]$Matches[1] * 1000 }
    elseif ($Timeout -match '^(\d+)ms$') { $ms = [int]$Matches[1] }
    $deadline = [datetime]::UtcNow.AddMilliseconds($ms)
    while ([datetime]::UtcNow -lt $deadline) {
        $exists = Test-Path -LiteralPath $full
        if ($Condition -eq 'exists' -and $exists) { return $true }
        if ($Condition -eq 'absent' -and -not $exists) { return $true }
        Start-Sleep -Milliseconds 100
    }
    return $false
}

function Get-FileDoTextInfo {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [switch]$OnlyMixed,
        [switch]$OnlyIssues
    )
    $full = ConvertTo-FileDoFullPath $Path
    $argsList = New-Object System.Collections.Generic.List[string]
    [void]$argsList.Add('text-info')
    [void]$argsList.Add($full)
    if ($OnlyMixed) { [void]$argsList.Add('--only-mixed') }
    if ($OnlyIssues) { [void]$argsList.Add('--only-issues') }
    $res = Invoke-FileDoJson -Operation 'text-info' -Arguments $argsList.ToArray() -AllowExitCodes @(0)
    if ($res.Available) {
        if (-not $res.Ok) {
            throw "filedo text-info failed for '$Path' (exit $($res.ExitCode)): $($res.Friction)"
        }
        return $res.Json.data
    }

    $items = New-Object System.Collections.Generic.List[object]
    $targets = if (Test-Path -LiteralPath $full -PathType Container) {
        @(Get-ChildItem -LiteralPath $full -Recurse -File)
    } elseif (Test-Path -LiteralPath $full -PathType Leaf) {
        @(Get-Item -LiteralPath $full)
    } else {
        @()
    }
    foreach ($f in $targets) {
        $raw = [IO.File]::ReadAllText($f.FullName)
        $hasCrLf = $raw.Contains("`r`n")
        $hasBareLf = ($raw -replace "`r`n", '').Contains("`n")
        $mixed = ($hasCrLf -and $hasBareLf)
        $eol = if ($mixed) { 'mixed' } elseif ($hasCrLf) { 'crlf' } elseif ($hasBareLf) { 'lf' } else { 'none' }
        if ($OnlyMixed -and -not $mixed) { continue }
        [void]$items.Add([pscustomobject]@{
            path     = $f.FullName
            lineEnd  = $eol
            mixedEol = $mixed
        })
    }
    return [pscustomobject]@{ files = $items.ToArray() }
}

function Invoke-FileDoReplaceText {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string[]]$Path,
        [Parameter(Mandatory)][string]$OldFile,
        [Parameter(Mandatory)][string]$NewFile,
        [string]$Expect = '',
        [switch]$DryRun
    )
    $oldFull = ConvertTo-FileDoFullPath $OldFile
    $newFull = ConvertTo-FileDoFullPath $NewFile

    if (Test-FileDoCliOperation 'replace-text') {
        $argsList = New-Object System.Collections.Generic.List[string]
        [void]$argsList.Add('replace-text')
        foreach ($p in $Path) {
            [void]$argsList.Add((ConvertTo-FileDoFullPath $p))
        }
        [void]$argsList.Add('--old-file')
        [void]$argsList.Add($oldFull)
        [void]$argsList.Add('--new-file')
        [void]$argsList.Add($newFull)
        if (-not [string]::IsNullOrWhiteSpace($Expect)) {
            [void]$argsList.Add('--expect')
            [void]$argsList.Add($Expect)
        }
        if ($DryRun) { [void]$argsList.Add('--dry-run') }
        $res = Invoke-FileDoJson -Operation 'replace-text' -Arguments $argsList.ToArray() -AllowExitCodes @(0)
        if (-not $res.Ok) {
            throw "filedo replace-text failed (exit $($res.ExitCode)): $($res.Friction)"
        }
        return $res.Json.data
    }

    $oldText = [IO.File]::ReadAllText($oldFull)
    $newText = [IO.File]::ReadAllText($newFull)
    $total = 0
    foreach ($p in $Path) {
        $full = ConvertTo-FileDoFullPath $p
        $raw = [IO.File]::ReadAllText($full)
        $idx = 0
        $count = 0
        while (($idx = $raw.IndexOf($oldText, $idx, [System.StringComparison]::Ordinal)) -ge 0) {
            $count++
            $idx += $oldText.Length
        }
        if ($Expect -and $Expect -ne 'all') {
            $want = [int]$Expect
            if ($count -ne $want) {
                throw "replace-text expected $want match(es) in '$p', found $count"
            }
        } elseif ($count -eq 0) {
            throw "replace-text found 0 matches in '$p'"
        }
        $total += $count
        if (-not $DryRun) {
            $updated = $raw.Replace($oldText, $newText)
            [IO.File]::WriteAllText($full, $updated, [Text.UTF8Encoding]::new($false))
        }
    }
    return [pscustomobject]@{ replacements = $total; dryRun = [bool]$DryRun }
}
