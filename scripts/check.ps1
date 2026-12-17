<#
    The release-parity gate: Release restore + build, then every check that judges the tree.

      tests         dotnet test over the solution
      docs-quality  scripts/check-docs.ps1 - document registry, coverage, links, style, offline (SP-0140)
      site-sync     tools/site/build-site.ps1 -Check - docs/ matches its copy decks (DOC-INTERNAL-QUALITY rule 4),
                    every held site address resolves (SITE-STRUCTURE rule 8, SP-0193), and the facts the copy states
                    and the pillars of POSITIONING.md agree with their sources (SITE-REPRESENTATION rules 1 to 3, SP-0198)
      help-build    tools/help/build-help.ps1 -Check - docs/help matches the help map, the copy and the dictionaries
                    (CONTEXT-HELP rule 12, the pages are a render target; SP-0230)
      cli-docs      tools/Build-CliDoc.ps1 -Check - docs/CLI.md is what docs/cli-commands.json renders and the manifest carries every
                    member of APP-COMMANDS rule 18 (SP-0276; also in check-fast.ps1)
      cli-docs-test tools/Test-CliDoc.ps1 - the generator and its member gate's own fixtures (SP-0276; also in check-fast.ps1)
      help          scripts/check-help.ps1 - the generated help pages hold CONTEXT-HELP's anatomy, language, no-request
                    and link rules in every authored locale; the windows against the map, the baseline and the anchors
                    are HelpGateTests in `tests` (SP-0230)
      held-addresses-test  tools/site/Test-HeldAddresses.ps1 - the held-address gate's own fixture tests
      site-facts-test      tools/site/Test-SiteFacts.ps1 - the site-facts and positioning gate's own fixture tests
      site-discovery-test  tools/site/Test-SiteDiscovery.ps1 - the structured data, sitemap, robots.txt and search-console
                           verification tags' own fixture tests, then the same questions put to the generated pages in
                           docs/ (footer links to What's new and Support, sitemap entries, one JSON-LD block per page;
                           structure only, never text) (SP-0039)
      release-notes-test   tools/site/Test-ReleaseNotes.ps1 - the release-notes reader and the What's new renderer's own
                           fixture tests, and the repository's notes folder read through them (SP-0039)
      msix-gate     publishing/msix/Test-AssertMsixPackage.ps1 - the Store package read-back refuses what it must (SP-0190)
      msix-identity publishing/msix/Test-MsixIdentity.ps1 - publishing/msix/identity.json agrees with the read-back constants and the identity
                    tables, and the build stops without it (SP-0261; also in check-fast.ps1)
      store-preflight-call-test scripts/Test-StorePreflightCall.ps1 - the release flow's call of the shared read-only Store
                    preflight, against a stub: exit mapping, the manual line, the record, no msstore call of its own
                    (SP-0261 Part 2; also in check-fast.ps1)
      release-ledger-test scripts/Test-ReleaseLedger.ps1 - the release-ledger wrapper, -BestEffort resilience, -CheckRender
                    and channels.json coverage against .sza-canon.json (SP-0292; also in check-fast.ps1)
      msix-manifest publishing/msix/Test-AppxManifest.ps1 - the committed manifest template packs under the Windows SDK's own
                    makeappx, from any tree state (build-msix.ps1 refuses a dirty tree, so it cannot be the
                    first to find a schema error) (SP-0238); COULD NOT VERIFY without the SDK
      existing-release-test scripts/Test-ExistingReleaseState.ps1 - complete publications skip rebuilding;
                            incomplete or invalid asset sets fail closed without replacement (SP-0184)
      audit-verdict-test tools/audit/Test-AuditVerdictGate.ps1 - the audit-verdict writer and gate's own
                            fixture tests; the gate that blocks a release must not be able to regress
                            unobserved (SP-0212 L1)
      audit-tools-test  tools/audit/Test-AuditTools.ps1 - the slicer, fan-out and summary tools' own
                            fixture tests, on the same terms (SP-0212 L1)
      snapshot-check    tools/build-catalog-snapshot.ps1 -Check -Offline - the tracked snapshot within its
                            size ceiling, streams.csv first and non-empty, a usable sourceDate; the
                            structural part only, so the gate stays offline (SP-0212 L2)
      smoke-verdict-test scripts/Test-SmokeVerdictGate.ps1 - the smoke-verdict writer and gate's own
                            fixture tests (SP-0212 L4, L5)
      snapshot-tool-test tools/Test-CatalogSnapshot.ps1 - the snapshot builder's own fixture tests; a
                            snapshot that fails validation never replaces the file it was aimed at
                            (SP-0212 L7)
      demo-check    tools/site/make-demo.ps1 -Check - the demo MP4, GIF and poster are all there, silent, short and within
                    their byte caps, read without ffmpeg (SP-0039); skipped, named above the verdict line and counted
                    on it, while docs/assets/demo holds no demo file, because nothing has been recorded yet
      check-verdict-scripts-test scripts/Test-CheckVerdictScripts.ps1 - the exit code and the last line of the gate
                    scripts that answer in CHECK-VERDICT, on throwaway trees and stubbed children (SP-0239)
      measure-capture-times-test scripts/Test-MeasureCaptureTimes.ps1 - the capture-time measure's fixture tests (SP-0246)
      release-version-test scripts/Test-ReleaseVersion.ps1 - the tag derivation, the MSIX remap and the winget renderer
                    at fixed instants (PACKAGE-VERSIONING rung 2a, SP-0247)
      release-artifact-version-test scripts/Test-ReleaseArtifactVersion.ps1 - the read-back release.yml runs on the exe,
                    the zip and the setup EXE, on a fixture binary built in a throwaway folder (SP-0247)

    Exit codes (CHECK-VERDICT): 0 passed, 1 a check failed, 2 a check could not verify. A child that answers 4
    ("not looked at yet": a lock another run holds) is read as 2, and an exit nothing above anticipated (dotnet
    missing from PATH, ..) as 2 as well. A failed or missing restore or build records FAIL/COULD NOT VERIFY and still
    runs every remaining check (CHECK-VERDICT rule 9), and the last line names the configuration it judged
    (BUILD-EVIDENCE rule 1) and all of the children:
        check: PASS (<configuration>, <n> checks, <m> skipped)
        check: FAIL (<configuration>, <names>[; <m> skipped])
        check: COULD NOT VERIFY (<configuration>, <names>[; <m> skipped])
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'FileDoCli.ps1')
$pwsh = Get-FileDoProcessPath -ProcessId $PID
Push-Location $root
try {
    $results = [ordered]@{}
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    $buildOk = $false
    if ($null -eq $dotnetCmd) {
        Write-Host 'check: restore: COULD NOT VERIFY (dotnet not found on PATH)'
        $results['restore'] = 2
        Write-Host 'check: build: COULD NOT VERIFY (dotnet not found on PATH)'
        $results['build'] = 2
    }
    else {
        & $dotnetCmd.Source restore StreamsPlayer.sln
        $restoreExit = $LASTEXITCODE
        if ($restoreExit -ne 0) {
            Write-Host "check: restore failed (exit $restoreExit)"
            $results['restore'] = $restoreExit
            Write-Host 'check: build: COULD NOT VERIFY (restore failed)'
            $results['build'] = 2
        }
        else {
            & $dotnetCmd.Source build StreamsPlayer.sln -c $Configuration --no-restore
            $buildExit = $LASTEXITCODE
            if ($buildExit -ne 0) {
                Write-Host "check: build failed (exit $buildExit)"
                $results['build'] = $buildExit
            }
            else {
                $buildOk = $true
            }
        }
    }

    if ($buildOk) {
        & $pwsh -NoProfile -File (Join-Path $root 'scripts/test.ps1') -Configuration $Configuration -NoBuild
        $results['tests'] = $LASTEXITCODE
    }
    else {
        Write-Host 'check: tests: COULD NOT VERIFY (build did not succeed)'
        $results['tests'] = 2
    }
    $skipped = [System.Collections.Generic.List[string]]::new()
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-TestResultSummary.ps1')
    $results['test-results-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/check-docs.ps1')
    # The local-only inputs may be absent on a runner and nowhere else: a maintainer's run without them has not judged
    # the candidate, so there it stays "could not verify" and never becomes a PASS with a skip.
    if ($LASTEXITCODE -eq 2 -and $env:GITHUB_ACTIONS -eq 'true' -and -not (Test-Path -LiteralPath (Join-Path $root 'dev/DOCUMENT_REGISTRY.jsonl') -PathType Leaf)) {
        Write-Host 'check: docs-quality skipped - dev/DOCUMENT_REGISTRY.jsonl is local-only'
        $skipped.Add('docs-quality')
    }
    else { $results['docs-quality'] = $LASTEXITCODE }
    & $pwsh -NoProfile -File (Join-Path $root 'tools/Build-CliDoc.ps1') -Check
    $results['cli-docs'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'tools/Test-CliDoc.ps1')
    $results['cli-docs-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'tools/site/build-site.ps1') -Check
    $results['site-sync'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'tools/help/build-help.ps1') -Check
    $results['help-build'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/check-help.ps1')
    $results['help'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'tools/site/Test-HeldAddresses.ps1')
    $results['held-addresses-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'tools/site/Test-SiteFacts.ps1')
    $results['site-facts-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'tools/site/Test-SiteDiscovery.ps1')
    $results['site-discovery-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'tools/site/Test-ReleaseNotes.ps1')
    $results['release-notes-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'publishing/msix/Test-AssertMsixPackage.ps1')
    $results['msix-gate'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'publishing/msix/Test-MsixIdentity.ps1')
    $results['msix-identity'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-StorePreflightCall.ps1')
    $results['store-preflight-call-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-ReleaseLedger.ps1')
    $results['release-ledger-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'publishing/msix/Test-AppxManifest.ps1') -Configuration $Configuration
    $results['msix-manifest'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'tools/store/Test-StoreListing.ps1')
    $results['store-listing-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-ExistingReleaseState.ps1')
    $results['existing-release-test'] = $LASTEXITCODE
    # Release tier since STRWIN-0434: 6.05 s alone on 2026-12-17 (mean of 2), above the 5 s fast-tier cap.
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-ReleaseGate.ps1')
    $results['release-gate-test'] = $LASTEXITCODE
    # The module is tracked for the release gate. Only the maintainer's campaign bundle carries .ps1 files.
    if (Get-ChildItem -LiteralPath (Join-Path $root 'tools/audit') -Filter '*.ps1' -File | Select-Object -First 1) {
        & $pwsh -NoProfile -File (Join-Path $root 'tools/audit/Test-AuditVerdictGate.ps1')
        $results['audit-verdict-test'] = $LASTEXITCODE
        & $pwsh -NoProfile -File (Join-Path $root 'tools/audit/Test-AuditTools.ps1')
        $results['audit-tools-test'] = $LASTEXITCODE
    }
    elseif ($env:GITHUB_ACTIONS -eq 'true') {
        Write-Host 'check: audit-verdict-test and audit-tools-test skipped - audit campaign scripts are local-only'
        $skipped.Add('audit-verdict-test')
        $skipped.Add('audit-tools-test')
    }
    else {
        Write-Host 'check: audit-verdict-test and audit-tools-test: COULD NOT VERIFY (tools/audit holds no campaign script)'
        $results['audit-verdict-test'] = 2
        $results['audit-tools-test'] = 2
    }
    # -Offline on purpose: the freshness comparison needs the network, and this gate stays offline and
    # deterministic so CI can run it. The release checklist runs the full -Check with the comparison.
    & $pwsh -NoProfile -File (Join-Path $root 'tools/build-catalog-snapshot.ps1') -Check -Offline
    $results['snapshot-check'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-SmokeVerdictGate.ps1')
    $results['smoke-verdict-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'tools/Test-CatalogSnapshot.ps1')
    $results['snapshot-tool-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-CheckVerdictScripts.ps1')
    $results['check-verdict-scripts-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-MeasureCaptureTimes.ps1')
    $results['measure-capture-times-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-ReleaseVersion.ps1')
    $results['release-version-test'] = $LASTEXITCODE
    & $pwsh -NoProfile -File (Join-Path $root 'scripts/Test-ReleaseArtifactVersion.ps1')
    $results['release-artifact-version-test'] = $LASTEXITCODE
    # Run once the files exist (SP-0039 6.4). A folder holding only some of the three is a defect and is judged, so the
    # gate keys on "any demo file", not on all of them; the check itself answers 1 for a file of the set that is absent.
    $demoDir = Join-Path $root 'docs/assets/demo'
    if ((Test-Path -LiteralPath $demoDir -PathType Container) -and @(Get-ChildItem -LiteralPath $demoDir -File -Filter 'streamsplayer-demo*').Count -gt 0) {
        & $pwsh -NoProfile -File (Join-Path $root 'tools/site/make-demo.ps1') -Check
        $results['demo-check'] = $LASTEXITCODE
    }
    else { Write-Host 'check: demo-check skipped - docs/assets/demo holds no demo file yet (SP-0039)'; $skipped.Add('demo-check') }

    # CHECK-VERDICT 2.1 and 2.14: a child exit of 4 is "not looked at yet", not a verdict, and an aggregator that does not
    # queue answers it as 2. Every other code but 0 and 2 stays a defect, as before (this gate has no advisory class).
    $failed = @($results.Keys | Where-Object { $results[$_] -notin 0, 2, 4 })
    $unverified = @($results.Keys | Where-Object { $results[$_] -in 2, 4 })
    $skippedNote = if ($skipped.Count) { "; $($skipped.Count) skipped" } else { '' }
    foreach ($name in $results.Keys) { Write-Host ("check: {0} exit {1}" -f $name, $results[$name]) }
    # BUILD-EVIDENCE rule 1: the verdict names the configuration it judged, so a Debug run is never quoted as
    # evidence about Release.
    if ($failed.Count) { Write-Host "check: FAIL ($Configuration, $($failed -join ', ')$skippedNote)"; exit 1 }
    if ($unverified.Count) { Write-Host "check: COULD NOT VERIFY ($Configuration, $($unverified -join ', ')$skippedNote)"; exit 2 }
    Write-Host "check: PASS ($Configuration, $($results.Count) checks, $($skipped.Count) skipped)"
    exit 0
}
catch {
    # An exception nothing above anticipated (dotnet or pwsh missing from PATH, ..): nothing was judged, so the run could not
    # verify - a verdict line and exit 2, not a stack trace and exit 1 (CHECK-VERDICT 2.1, 2.5, 2.11). Every check runs in a
    # child process and answers with an exit code, so no judged result is lost here.
    Write-Host "check: COULD NOT VERIFY ($Configuration, $($_.Exception.Message -replace '\s+', ' '))"
    exit 2
}
finally { Pop-Location }
