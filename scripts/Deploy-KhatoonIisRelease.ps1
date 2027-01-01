[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param(
    [Parameter(Mandatory=$true)][string]$SiteName,
    [Parameter(Mandatory=$true)][string]$ExpectedPhysicalPath,
    [Parameter(Mandatory=$true)][string]$MediaPath,
    [Parameter(Mandatory=$true)][string]$SqlInstance,
    [Parameter(Mandatory=$true)][string]$SqlServiceName,
    [string]$Database='KhatoonEquipmentDb',
    [Parameter(Mandatory=$true)][string]$ArchivePath,
    [Parameter(Mandatory=$true)][string]$ExpectedArchiveSha256,
    [Parameter(Mandatory=$true)][string]$VerifiedCommit,
    [Parameter(Mandatory=$true)][ValidatePattern('^[0-9]{1,20}$')][string]$VerifiedCiRunId,
    [Parameter(Mandatory=$true)][string]$BackupBundlePath,
    [ValidateRange(1,24)][int]$MaximumBackupAgeHours=24,
    [string]$HealthIp='127.0.0.1',
    [switch]$TrustLocalSqlCertificate,
    [switch]$ConfirmCiSucceeded,
    [switch]$AcknowledgeNoCompatibleRollback,
    [switch]$PreserveZibalReconciliation,
    [switch]$Apply
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'KhatoonProductionReleaseSafety.ps1')
$verifiedArchive=$null
$original=$null
$newPath=$null
$maintenanceStarted=$false
$priorCompatible=$false
$releaseMutex=$null
$mutexHeld=$false
try{
    if($PSVersionTable.PSEdition -ne 'Desktop'){Stop-KhatoonSafety 'Use Windows PowerShell 5.1 for the IIS release helper.'}
    Assert-KhatoonSha $VerifiedCommit 40;Assert-KhatoonSha $ExpectedArchiveSha256
    if(-not $ConfirmCiSucceeded){Stop-KhatoonSafety 'Independently verify the exact successful CI run, its commit and archive SHA before attesting with -ConfirmCiSucceeded.'}
    $commit=$VerifiedCommit.ToLowerInvariant()
    $verifiedArchive=Open-KhatoonVerifiedArchive $ArchivePath $ExpectedArchiveSha256 $commit
    $history=@($verifiedArchive.History)
    if($PreserveZibalReconciliation){
        Assert-KhatoonHistory $history $script:KhatoonExpectedHistory
        $MaximumBackupAgeHours=1
    }
    Assert-KhatoonLocalHealthIp $HealthIp
    $null=Get-Command curl.exe -CommandType Application -ErrorAction Stop
    $original=Get-KhatoonPreflight $SiteName $ExpectedPhysicalPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation:$PreserveZibalReconciliation
    if($original.SiteState -eq 'Started' -and $original.PoolState -ne 'Started'){
        Stop-KhatoonSafety 'Existing site is started while its app pool is stopped. Review this inconsistent state manually.'
    }
    $releases=Get-KhatoonFullPath (Join-Path $script:KhatoonRoot 'Releases')
    $null=Assert-KhatoonOrdinaryPath $releases -AllowMissing
    if(Test-Path -LiteralPath $releases){Assert-KhatoonReleaseAcl $releases}
    $release=Get-KhatoonFullPath (Join-Path $releases $commit)
    $newPath=Get-KhatoonFullPath (Join-Path $release 'app')
    $backup=Assert-KhatoonOrdinaryPath $BackupBundlePath
    $archive=Assert-KhatoonOrdinaryPath $ArchivePath -Leaf
    Assert-KhatoonSeparate $newPath $original.PhysicalPath
    Assert-KhatoonSeparate $releases $original.MediaPath
    Assert-KhatoonSeparate $releases $original.RingPath
    Assert-KhatoonSeparate $backup $original.PhysicalPath
    Assert-KhatoonSeparate $backup $original.MediaPath
    Assert-KhatoonSeparate $backup $original.RingPath
    Assert-KhatoonSeparate $backup $releases
    Assert-KhatoonSeparate $archive $release
    Assert-KhatoonSeparate $archive $original.PhysicalPath
    Assert-KhatoonSeparate $archive $original.MediaPath
    Assert-KhatoonSeparate $archive $original.RingPath
    if(Test-Path -LiteralPath $release){Stop-KhatoonSafety 'Commit release directory already exists. Never overwrite, wipe or silently reuse staging.'}
    Assert-KhatoonBackup $backup $commit $SqlInstance $Database $original.SqlIdentity $history $MaximumBackupAgeHours -MinimumBackupUtc $original.SqlIdentity.LatestLiveAttemptUtc
    $priorCompatible=Test-KhatoonPreviousCompatibility $original.PhysicalPath $history
    if($PreserveZibalReconciliation){
        if($AcknowledgeNoCompatibleRollback -or -not $priorCompatible){Stop-KhatoonSafety 'Reconciliation-preserving release requires a verified compatible rollback with no exception.'}
        if($original.SiteState -ne 'Started' -or $original.PoolState -ne 'Started' -or -not (Test-KhatoonHttps $HealthIp -RequireReady)){
            Stop-KhatoonSafety 'Reconciliation-preserving release requires the current healthy running application.'
        }
        Write-Host 'PASS: initiation disabled; reconciliation, historical Zibal binding and protected pilot configuration reviewed for preservation.'
    }
    if($original.SiteState -eq 'Started' -and $original.PoolState -eq 'Started'){
        if(-not (Test-KhatoonHttps $HealthIp)){Stop-KhatoonSafety 'Existing canonical HTTPS baseline is unhealthy; resolve it before switching.'}
    }
    [long]$expanded=0
    foreach($entry in $verifiedArchive.Archive.Entries){$expanded+=$entry.Length}
    $drive=[IO.DriveInfo]::new([IO.Path]::GetPathRoot($release))
    if($drive.AvailableFreeSpace -lt ($expanded+104857600)){Stop-KhatoonSafety 'Insufficient free disk capacity for isolated release staging.'}
    Write-Host 'PASS: independently attested CI archive digest and full commit/migration marker, isolated IIS configuration, matching live SQL history, fresh restored-copy backup evidence and all referenced backup file hashes.'
    if($priorCompatible){Write-Host 'Previous controlled release has matching migration and integrity evidence for app-path-only rollback.'}
    else{Write-Warning 'Previous release lacks compatible verified evidence. Automatic rollback to its path is forbidden; failure can require continued maintenance.'}
    if(-not $Apply){
        Write-Host 'DRY RUN ONLY: no extraction, service changes, application path switch, SQL migration, provider invocation or configuration write.'
        return
    }
    if(-not $original.WarmStartupReady){Stop-KhatoonSafety 'IIS warm-start settings are not reviewed/ready; apply is refused until AlwaysRunning, preload and Application Initialization are confirmed separately.'}
    if(-not $priorCompatible -and -not $AcknowledgeNoCompatibleRollback){
        Stop-KhatoonSafety 'Explicit -AcknowledgeNoCompatibleRollback required when the previous app-only rollback cannot be proven.'
    }
    if(-not $PSCmdlet.ShouldProcess('Reviewed isolated Khatoon website','Stage exact CI release, stop website and pool, switch application path and verify startup')){return}
    # Serialize explicit applications before any filesystem or IIS mutation.
    $releaseMutex=[Threading.Mutex]::new($false,'Global\KhatoonProductionIisRelease')
    try{$mutexHeld=$releaseMutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$mutexHeld=$true;Stop-KhatoonSafety 'Previous release operation ended unexpectedly; inspect IIS and staging before retrying.'}
    if(-not $mutexHeld){Stop-KhatoonSafety 'Another explicit Khatoon production release is already running.'}
    if(-not (Test-Path -LiteralPath $releases)){New-KhatoonReleaseDirectory $releases}
    else{Assert-KhatoonReleaseAcl $releases}
    New-KhatoonReleaseDirectory $release
    Expand-KhatoonVerifiedArchive $verifiedArchive.Archive $release
    # Candidate must be a plain framework-dependent app package. No copying old
    # web.config, production secrets, media, machine keys or database data.
    Assert-KhatoonAppSettings $newPath
    Assert-KhatoonWebConfigCompatible (Read-KhatoonWebXml (Join-Path $original.PhysicalPath 'web.config')) (Read-KhatoonWebXml (Join-Path $newPath 'web.config'))
    $runtime=Read-KhatoonBoundedJson (Join-Path $newPath 'Store.runtimeconfig.json') 1048576
    if($runtime.runtimeOptions.tfm -cne 'net10.0'){Stop-KhatoonSafety 'Candidate runtime target is not the reviewed .NET 10 application.'}
    # Re-check all critical live state after extraction and before any shutdown.
    $again=Get-KhatoonPreflight $SiteName $ExpectedPhysicalPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation:$PreserveZibalReconciliation
    if(-not $again.WarmStartupReady -or $again.SiteState -ne $original.SiteState -or $again.PoolState -ne $original.PoolState -or
       $again.SqlIdentity.Server -ine $original.SqlIdentity.Server -or $again.SqlIdentity.Machine -ine $original.SqlIdentity.Machine){
        Stop-KhatoonSafety 'Original service state or SQL identity changed during staging.'
    }
    if($PreserveZibalReconciliation){Assert-KhatoonReconciliationStateUnchanged $original $again}
    Assert-KhatoonBackup $backup $commit $SqlInstance $Database $again.SqlIdentity $history $MaximumBackupAgeHours -MinimumBackupUtc $again.SqlIdentity.LatestLiveAttemptUtc
    $maintenanceStarted=$true
    Stop-KhatoonIis $SiteName
    # No migration while stopped: verify exact history again after full stop.
    $stoppedSql=Get-KhatoonSqlIdentity $SqlInstance $Database -TrustLocalSqlCertificate:$TrustLocalSqlCertificate
    if($stoppedSql.Server -ine $original.SqlIdentity.Server -or $stoppedSql.Machine -ine $original.SqlIdentity.Machine){Stop-KhatoonSafety 'SQL identity changed after shutdown.'}
    Assert-KhatoonHistory $stoppedSql.History $history
    if($PreserveZibalReconciliation){
        $stopped=Get-KhatoonPreflight $SiteName $original.PhysicalPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation
        Assert-KhatoonReconciliationStateUnchanged $original $stopped
        Set-KhatoonIisPath $SiteName $original.PhysicalPath $newPath $original.PaymentSnapshot
        $candidate=Get-KhatoonPreflight $SiteName $newPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation
        Assert-KhatoonReconciliationStateUnchanged $original $candidate
    }else{
        Set-KhatoonIisPath $SiteName $original.PhysicalPath $newPath
    }
    Restore-KhatoonIisStates $SiteName $original.SiteState $original.PoolState
    if($original.SiteState -eq 'Started' -and $original.PoolState -eq 'Started'){
        if(-not (Test-KhatoonHttps $HealthIp -RequireReady)){Stop-KhatoonSafety 'New release generic readiness or canonical HTTPS/admin guard failed.'}
        $finalSql=Get-KhatoonSqlIdentity $SqlInstance $Database -TrustLocalSqlCertificate:$TrustLocalSqlCertificate
        if($finalSql.Server -ine $original.SqlIdentity.Server -or $finalSql.Machine -ine $original.SqlIdentity.Machine){Stop-KhatoonSafety 'SQL identity changed during startup.'}
        Assert-KhatoonHistory $finalSql.History $history
        $running=Get-KhatoonIisState $SiteName
        if($running.Site -ne 'Started' -or $running.Pool -ne 'Started' -or -not (Test-KhatoonSamePath $running.Path $newPath)){
            Stop-KhatoonSafety 'Final website/pool/path verification failed.'
        }
        if($PreserveZibalReconciliation){
            $final=Get-KhatoonPreflight $SiteName $newPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation
            Assert-KhatoonReconciliationStateUnchanged $original $final
            Write-Host 'PASS: existing reconciliation, disabled initiation, historical merchant version, callback logging and protected configuration unchanged.'
        }
        Write-KhatoonReleaseEvidence $release $commit $history $ExpectedArchiveSha256 $VerifiedCiRunId
        Write-Host 'PASS: versioned application switched; generic readiness and canonical HTTPS/admin guard passed; exact SQL history rechecked.'
    }else{
        Write-Host 'NOTICE: application path switched but prior stopped state preserved. Runtime health is intentionally unverified; no compatible-rollback marker written.'
    }
    Write-Host 'No automatic migration, data restore, provider call, payment activation, key reset, DNS/TLS change or credential copy was performed.'
}catch{
    $failure=Get-KhatoonSafeError $_
    # Never restore a database. Restore only a previously verified compatible app
    # path when the observed state and exact live history still match this release.
    if($maintenanceStarted -and $null -ne $original){
        try{
            $observed=Get-KhatoonIisState $SiteName
            if(Test-KhatoonSamePath $observed.Path $original.PhysicalPath){
                # The path never changed (or an already-started rollback restored
                # it). If a new schema appears, remain stopped rather than guessing.
                Stop-KhatoonIis $SiteName
                $live=Get-KhatoonSqlIdentity $SqlInstance $Database -TrustLocalSqlCertificate:$TrustLocalSqlCertificate
                if($live.Server -ine $original.SqlIdentity.Server -or $live.Machine -ine $original.SqlIdentity.Machine){Stop-KhatoonSafety 'SQL identity changed.'}
                Assert-KhatoonHistory $live.History $history
                if($original.SiteState -eq 'Stopped' -and $original.PoolState -eq 'Stopped'){
                    Write-Warning 'Original site and pool were stopped and remain stopped; no old application restarted.'
                }else{
                    if(-not $priorCompatible -or -not (Test-KhatoonPreviousCompatibility $original.PhysicalPath $history)){
                        Stop-KhatoonSafety 'The old application is not proven compatible with the current exact SQL schema; do not restart it.'
                    }
                    if($PreserveZibalReconciliation){
                        $recovery=Get-KhatoonPreflight $SiteName $original.PhysicalPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation
                        Assert-KhatoonReconciliationStateUnchanged $original $recovery
                    }
                    Restore-KhatoonIisStates $SiteName $original.SiteState $original.PoolState
                    if($PreserveZibalReconciliation){
                        $restored=Get-KhatoonPreflight $SiteName $original.PhysicalPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation
                        Assert-KhatoonReconciliationStateUnchanged $original $restored
                        if(-not (Test-KhatoonHttps $HealthIp -RequireReady)){Stop-KhatoonSafety 'Original reconciliation-capable app did not regain readiness.'}
                    }
                    Write-Warning 'Release did not change the original application path; proven compatible original site and pool states restored.'
                }
            }elseif(Test-KhatoonSamePath $observed.Path $newPath){
                Stop-KhatoonIis $SiteName
                $live=Get-KhatoonSqlIdentity $SqlInstance $Database -TrustLocalSqlCertificate:$TrustLocalSqlCertificate
                if($live.Server -ine $original.SqlIdentity.Server -or $live.Machine -ine $original.SqlIdentity.Machine){Stop-KhatoonSafety 'SQL identity changed.'}
                Assert-KhatoonHistory $live.History $history
                if(-not $priorCompatible -or -not (Test-KhatoonPreviousCompatibility $original.PhysicalPath $history)){
                    Stop-KhatoonSafety 'Prior release schema compatibility or integrity is not proven.'
                }
                if($PreserveZibalReconciliation){
                    $recovery=Get-KhatoonPreflight $SiteName $newPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation
                    Assert-KhatoonReconciliationStateUnchanged $original $recovery
                    Set-KhatoonIisPath $SiteName $newPath $original.PhysicalPath $original.PaymentSnapshot
                    $rollback=Get-KhatoonPreflight $SiteName $original.PhysicalPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation
                    Assert-KhatoonReconciliationStateUnchanged $original $rollback
                }else{Set-KhatoonIisPath $SiteName $newPath $original.PhysicalPath}
                Restore-KhatoonIisStates $SiteName $original.SiteState $original.PoolState
                if($original.SiteState -eq 'Started' -and $original.PoolState -eq 'Started' -and -not (Test-KhatoonHttps $HealthIp)){
                    Stop-KhatoonIis $SiteName
                    Stop-KhatoonSafety 'Previous compatible release did not recover its canonical HTTPS baseline.'
                }
                if($PreserveZibalReconciliation){
                    $restored=Get-KhatoonPreflight $SiteName $original.PhysicalPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate -PreserveZibalReconciliation
                    Assert-KhatoonReconciliationStateUnchanged $original $restored
                    if(-not (Test-KhatoonHttps $HealthIp -RequireReady)){Stop-KhatoonSafety 'Previous reconciliation-capable app did not regain readiness.'}
                }
                Write-Warning 'Previous compatible application path and original states restored. Database was not restored.'
            }else{
                Stop-KhatoonSafety 'Unexpected application path observed; do not overwrite a concurrent operator change.'
            }
        }catch{
            try{
                $observedAgain=Get-KhatoonIisState $SiteName
                if((Test-KhatoonSamePath $observedAgain.Path $newPath) -or (Test-KhatoonSamePath $observedAgain.Path $original.PhysicalPath)){
                    Stop-KhatoonIis $SiteName
                    Write-Warning 'Automatic recovery refused or failed. Reviewed website and pool confirmed stopped for maintenance. No database restore.'
                }else{Write-Warning 'Unexpected third-party IIS path change; no further automatic mutation. Inspect manually immediately.'}
            }catch{Write-Warning 'Could not verify the maintenance stop; inspect IIS immediately. No database restore or further path switch attempted.'}
        }
    }
    throw $failure
}finally{
    if($null -ne $verifiedArchive){$verifiedArchive.Archive.Dispose();$verifiedArchive.Stream.Dispose()}
    if($null -ne $releaseMutex){if($mutexHeld){$releaseMutex.ReleaseMutex()};$releaseMutex.Dispose()}
}
