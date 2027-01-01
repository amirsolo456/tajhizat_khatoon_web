# Pure reviewed 24 -> 25 boundaries. No SQL/IIS changes at dot-source.
function Assert-KhatoonSchema25Boundary($Before,$After,[string]$PriorPath,[string]$VerifiedPriorCommit) {
    $target=@($script:KhatoonExpectedHistory)
    if($target.Count -ne 25 -or $target[23] -cne '20270101150000_AddMinimumOrderQuantity' -or
       $target[24] -cne '20270101160000_AddStockPurchaseReceipts'){Stop-KhatoonSafety 'This helper is limited to exact 24-to-25 migration.'}
    Assert-KhatoonHistory $Before @($target[0..23])
    Assert-KhatoonHistory $After $target
    if($VerifiedPriorCommit -cnotmatch '^[a-fA-F0-9]{40}$' -or $PriorPath -ine ('C:\Khatoon\Releases\'+$VerifiedPriorCommit.ToLowerInvariant()+'\app')){
        Stop-KhatoonSafety 'Prior verified release commit and path must agree exactly.'
    }
}
function Assert-KhatoonSchema25Approval([bool]$Apply,[bool]$Acknowledge,[string]$Confirmation) {
    if($Apply -and (-not $Acknowledge -or $Confirmation -cne 'MIGRATE-24-TO-25')){Stop-KhatoonSafety 'Explicit schema migration and no compatible old binary acknowledgement required.'}
}
function Assert-KhatoonSchema25Shape($Before,$After) {
    if($null -eq $Before -or $null -eq $After -or $After.Counts.Count -ne ($Before.Counts.Count+2)){Stop-KhatoonSafety 'Unexpected table inventory change.'}
    foreach($name in $Before.Counts.Keys){
        if(-not $After.Counts.ContainsKey($name) -or $After.Counts[$name] -ne $Before.Counts[$name]){Stop-KhatoonSafety 'Unexpected existing-table row-count change.'}
    }
    foreach($table in @('[dbo].[StockPurchaseReceipts]','[dbo].[StockPurchaseReceiptLines]')){
        if(-not $After.Counts.ContainsKey($table) -or $After.Counts[$table] -ne 0){Stop-KhatoonSafety 'New purchase receipt tables must start empty.'}
    }
    if((@($Before.References|Sort-Object)-join '|') -cne (@($After.References|Sort-Object)-join '|')){Stop-KhatoonSafety 'Durable media references changed.'}
    if($Before.MinimumPolicyHash -cne $After.MinimumPolicyHash -or $After.MinimumPolicyHash -notmatch '^[A-Fa-f0-9]{64}$'){Stop-KhatoonSafety 'Existing minimum-order policy changed.'}
    if($After.StockSchemaVerified -isnot [bool] -or -not $After.StockSchemaVerified){Stop-KhatoonSafety 'Purchase receipt schema, FK, triggers or role not verified.'}
}
function Test-KhatoonSchema25MayRestartPrior([bool]$SqlAttempted,[bool]$PathOld,[bool]$StoppedAndDrained,[bool]$HistoryVerified,[bool]$PriorVerified,[bool]$ConfigUnchanged) {
    return (-not $SqlAttempted -and $PathOld -and $StoppedAndDrained -and $HistoryVerified -and $PriorVerified -and $ConfigUnchanged)
}
