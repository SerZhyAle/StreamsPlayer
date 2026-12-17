#requires -Version 7.0
# Ticket lookup helpers of scripts/Invoke-NightlyCheck.ps1 (dot-sourced by it).

function Resolve-SpecDraftScript([string] $ExplicitPath) {
    if ($ExplicitPath) {
        if (Test-Path -LiteralPath $ExplicitPath -PathType Leaf) { return [IO.Path]::GetFullPath($ExplicitPath) }
        return $null
    }
    $candidates = [System.Collections.Generic.List[string]]::new()
    if ($env:SZA_HARNESS_ROOT) {
        $candidates.Add((Join-Path $env:SZA_HARNESS_ROOT 'portfolio/spec-draft.ps1'))
    }
    if ($env:CLAUDE_PLUGIN_ROOT) {
        $candidates.Add((Join-Path $env:CLAUDE_PLUGIN_ROOT 'tools/harness/portfolio/spec-draft.ps1'))
    }
    $userHome = [Environment]::GetFolderPath('UserProfile')
    $portfolioRegistry = Join-Path $userHome '.sza/portfolio/registry.json'
    if (Test-Path -LiteralPath $portfolioRegistry -PathType Leaf) {
        try {
            $reg = Get-Content -LiteralPath $portfolioRegistry -Raw -Encoding utf8 | ConvertFrom-Json
            $projects = if ($reg.PSObject.Properties['projects']) { @($reg.projects) } else { @() }
            foreach ($p in $projects) {
                if ($p.PSObject.Properties['key'] -and $p.key -eq 'canon' -and $p.PSObject.Properties['path'] -and $p.path) {
                    $candidates.Add((Join-Path ([string]$p.path) 'tools/harness/portfolio/spec-draft.ps1'))
                }
            }
        }
        catch { }
    }
    $cache = Join-Path $userHome '.claude/plugins/cache/sza-unified-rules/sza'
    if (Test-Path -LiteralPath $cache -PathType Container) {
        $newestFirst = Get-ChildItem -LiteralPath $cache -Directory | Sort-Object -Descending -Property {
            $parsed = $null
            if ([version]::TryParse($_.Name, [ref]$parsed)) { $parsed } else { [version]'0.0' }
        }
        foreach ($dir in $newestFirst) {
            $candidates.Add((Join-Path $dir.FullName 'tools/harness/portfolio/spec-draft.ps1'))
        }
    }
    return $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}

function Find-DuplicateNightlyTicket([string] $RepoRoot, [string] $Signature, [string] $CommitSha) {
    $planDir = Join-Path $RepoRoot 'PLAN'
    $ledgerPaths = @(
        (Join-Path $planDir 'spec-catalog.jsonl'),
        (Join-Path $planDir 'spec-catalog-archive.jsonl')
    ) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }

    $closedSameCommit = $null
    foreach ($ledgerPath in $ledgerPaths) {
        $lines = @([IO.File]::ReadAllLines($ledgerPath) | Where-Object { $_.Trim() })
        foreach ($line in $lines) {
            try { $row = $line | ConvertFrom-Json -ErrorAction Stop }
            catch { continue }
            $id = if ($row.PSObject.Properties['id']) { [string]$row.id } else { '' }
            $status = if ($row.PSObject.Properties['status']) { [string]$row.status } else { '' }
            if (-not $id) { continue }

            $specPath = $null
            if ($row.PSObject.Properties['file'] -and $row.file) {
                $candidate = Join-Path $RepoRoot ([string]$row.file)
                if (Test-Path -LiteralPath $candidate -PathType Leaf) { $specPath = $candidate }
            }
            if (-not $specPath -and (Test-Path -LiteralPath $planDir -PathType Container)) {
                $found = Get-ChildItem -LiteralPath $planDir -Filter "${id}_*.md" -File -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
                if ($found) { $specPath = $found.FullName }
            }
            if (-not $specPath) { continue }

            $content = [IO.File]::ReadAllText($specPath)
            if ($content.IndexOf("Nightly signature: $Signature", [StringComparison]::OrdinalIgnoreCase) -lt 0) {
                continue
            }

            $isClosed = $status -in @('Verified', 'Archived')
            if (-not $isClosed) {
                return [pscustomobject]@{ Action = 'deduplicated-open'; TicketId = $id }
            }
            if ($CommitSha -and $CommitSha -ne 'unknown' -and
                $content.IndexOf("Commit: $CommitSha", [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $closedSameCommit = $id
            }
        }
    }
    if ($closedSameCommit) {
        return [pscustomobject]@{ Action = 'deduplicated-closed-same-commit'; TicketId = $closedSameCommit }
    }
    return $null
}
