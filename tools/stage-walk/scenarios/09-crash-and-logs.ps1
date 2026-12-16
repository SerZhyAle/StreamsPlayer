#requires -Version 7.0
param([Parameter(Mandatory)] [System.Collections.IDictionary] $Context)

$checks = [System.Collections.Generic.List[string]]::new()

$crashes = @(Get-StageWinEventCrashes -Since $Context.runStartTime)
$logErrors = @(Get-StageProfileLogErrors -ProfilesRoot $Context.profilesDir -Pattern 'Unhandled|Fatal')

$checks.Add("Windows Application Event Log crashes (ID 1000/1026): $($crashes.Count)")
$checks.Add("Profile log unhandled/fatal lines: $($logErrors.Count)")

if ($crashes.Count -gt 0 -or $logErrors.Count -gt 0) {
    $detailParts = @()
    if ($crashes.Count -gt 0) { $detailParts += "crashes=$($crashes.Count): $($crashes[0])" }
    if ($logErrors.Count -gt 0) { $detailParts += "logErrors=$($logErrors.Count): $($logErrors[0])" }
    return @{
        status  = 'FAIL'
        details = ($detailParts -join '; ')
        checks  = @($checks)
        shots   = @()
        error   = ($detailParts -join ' | ')
    }
}

return @{
    status  = 'PASS'
    details = 'zero Windows event-log crashes and zero unhandled exceptions in profile logs'
    checks  = @($checks)
    shots   = @()
}
