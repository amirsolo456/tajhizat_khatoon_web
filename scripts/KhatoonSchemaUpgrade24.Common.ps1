# Pure, disposable-testable guards for the single reviewed schema upgrade.
# Requires KhatoonProductionReleaseSafety.ps1 to have been dot-sourced; no operations run here.
function Assert-KhatoonSchema24Boundary($Before,$After,[string]$PriorPath) {
    $target=@($script:KhatoonExpectedHistory)
    if($target.Count -ne 24 -or $target[22] -cne '20270101140000_AddPaymentReceiptIntegrity' -or
       $target[23] -cne '20270101150000_AddMinimumOrderQuantity'){Stop-KhatoonSafety 'This helper is limited to the exact reviewed 23-to-24 migration.'}
    Assert-KhatoonHistory $Before @($target[0..22])
    Assert-KhatoonHistory $After $target
    $known=@('C:\Khatoon\Releases\971e18d393d6040d322cac6c7e3d704f2dc20ac9\app',
             'C:\Khatoon\Releases\6cf38122a25742ad7dcc475611a4fcef1437b222\app')
    if($known -inotcontains $PriorPath){Stop-KhatoonSafety 'Prior release is outside the independently reviewed 23-migration allowlist.'}
}
function Assert-KhatoonSchema24Approval([bool]$Apply,[bool]$Acknowledge,[string]$Confirmation) {
    if($Apply -and (-not $Acknowledge -or $Confirmation -cne 'MIGRATE-23-TO-24')){
        Stop-KhatoonSafety 'Explicit schema migration and no compatible app rollback acknowledgement required after rehearsal.'
    }
}
function Assert-KhatoonSchema24Shape($Before,$After) {
    if($null -eq $Before -or $null -eq $After -or $Before.Counts.Count -ne $After.Counts.Count){Stop-KhatoonSafety 'Unexpected table inventory change.'}
    foreach($name in $Before.Counts.Keys){
        if(-not $After.Counts.ContainsKey($name) -or $After.Counts[$name] -ne $Before.Counts[$name]){Stop-KhatoonSafety 'Unexpected existing-table row-count change.'}
    }
    if((@($Before.References|Sort-Object)-join '|') -cne (@($After.References|Sort-Object)-join '|')){Stop-KhatoonSafety 'Durable media references changed.'}
    if($After.MinimumDefaultsVerified -isnot [bool] -or -not $After.MinimumDefaultsVerified){Stop-KhatoonSafety 'Minimum-order default or constraint verification failed.'}
}
function Test-KhatoonSchema24MayRestartPrior([bool]$SqlAttempted,[bool]$PathOld,[bool]$StoppedAndDrained,[bool]$HistoryVerified,[bool]$PriorVerified,[bool]$ConfigUnchanged) {
    # Never restart an older binary after even attempting SQL, irrespective of the reported history.
    return (-not $SqlAttempted -and $PathOld -and $StoppedAndDrained -and $HistoryVerified -and $PriorVerified -and $ConfigUnchanged)
}
