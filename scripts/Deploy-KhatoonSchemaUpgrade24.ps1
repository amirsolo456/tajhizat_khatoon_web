# Explicit reviewed live schema transition, separate from the same-schema app-only helper.
# Windows PowerShell 5.1. No credential output, provider activation, DNS, SMS or automatic restore.
[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param(
    [Parameter(Mandatory=$true)][string]$ExpectedPhysicalPath,
    [Parameter(Mandatory=$true)][string]$ArchivePath,
    [Parameter(Mandatory=$true)][string]$ExpectedArchiveSha256,
    [Parameter(Mandatory=$true)][string]$MaintenanceArchivePath,
    [Parameter(Mandatory=$true)][string]$ExpectedMaintenanceSha256,
    [Parameter(Mandatory=$true)][string]$VerifiedCommit,
    [Parameter(Mandatory=$true)][ValidatePattern('^[0-9]{1,20}$')][string]$VerifiedCiRunId,
    [switch]$ConfirmCiSucceeded,
    [switch]$AcknowledgeNoCompatibleRollback,
    [switch]$Apply
)
$ErrorActionPreference='Stop'
$siteName='KhatoonPublic';$sqlInstance='.\SQLEXPRESS';$sqlService='MSSQL$SQLEXPRESS'
$dbName='KhatoonEquipmentDb';$backupRoot='C:\KhatoonData\VerifiedBackups';$mediaRoot='C:\KhatoonData\CatalogMedia'
$oldMigration='20270101140000_AddPaymentReceiptIntegrity';$newMigration='20270101150000_AddMinimumOrderQuantity'
$healthIp='127.0.0.1';$maintenanceStream=$null;$verifiedArchive=$null;$mutex=$null;$held=$false
$maintenanceStarted=$false;$sqlAttempted=$false;$sourceBundle=$null;$finalBundle=$null;$previous=$null;$candidatePath=$null;$liveLogDir=$null
$schemaPhase='Validate artifacts'
try {
    if($PSVersionTable.PSEdition -ne 'Desktop'){throw 'Windows PowerShell 5.1 required.'}
    $admin=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if(-not $admin.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Elevated PowerShell required.'}
    if(-not $ConfirmCiSucceeded -or $VerifiedCommit -notmatch '^[a-fA-F0-9]{40}$' -or
       $ExpectedArchiveSha256 -notmatch '^[a-fA-F0-9]{64}$' -or $ExpectedMaintenanceSha256 -notmatch '^[a-fA-F0-9]{64}$'){throw 'Independent exact CI commit and both artifact digests required.'}
    if($Apply -and -not $AcknowledgeNoCompatibleRollback){throw 'Explicit acknowledgement of no compatible app-only rollback required.'}
    foreach($path in @($ArchivePath,$MaintenanceArchivePath)){
        if($path -notmatch '^[A-Za-z]:\\' -or $path -match '(^|\\)\.\.?($|\\)' -or $path.Substring(2).Contains(':')){throw 'Use explicit ordinary local archive paths.'}
    }
    $commit=$VerifiedCommit.ToLowerInvariant()
    $stage=Join-Path $env:USERPROFILE ('KhatoonStage-schema24-'+[Guid]::NewGuid().ToString('N'))
    if(Test-Path -LiteralPath $stage){throw 'Unique maintenance staging collision.'}
    # Hold the ZIP open without write/delete sharing while validating/extracting.
    $maintenanceStream=[IO.File]::Open($MaintenanceArchivePath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    $hasher=[Security.Cryptography.SHA256]::Create()
    try{$hash=[BitConverter]::ToString($hasher.ComputeHash($maintenanceStream)).Replace('-','')}finally{$hasher.Dispose()}
    if($hash -cne $ExpectedMaintenanceSha256.ToUpperInvariant()){throw 'Maintenance archive digest mismatch.'}
    Expand-Archive -LiteralPath $MaintenanceArchivePath -DestinationPath $stage
    $manifestPath=Join-Path $stage 'SHA256SUMS.txt'
    $manifestLines=@(Get-Content -LiteralPath $manifestPath -Encoding UTF8)
    if($manifestLines.Count -lt 24 -or $manifestLines.Count -gt 40 -or @(Get-ChildItem -LiteralPath $stage -File -Recurse -Force).Count -ne ($manifestLines.Count+1)){throw 'Unexpected maintenance file inventory.'}
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($record in $manifestLines){
        if($record -notmatch '^([0-9a-f]{64})  ([A-Za-z0-9_./-]+)$'){throw 'Invalid maintenance manifest.'}
        $hash=$Matches[1];$relative=$Matches[2]
        if($relative.StartsWith('/') -or ($relative.Split('/') | Where-Object {$_ -in @('.','..','')})){throw 'Unsafe maintenance member.'}
        if(-not $seen.Add($relative)){throw 'Duplicate maintenance member.'}
        $full=[IO.Path]::GetFullPath((Join-Path $stage $relative))
        if(-not $full.StartsWith($stage+'\',[StringComparison]::OrdinalIgnoreCase) -or
           (Get-Item -LiteralPath $full -Force).Attributes -band [IO.FileAttributes]::ReparsePoint -or
           (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash -ine $hash){throw 'Maintenance file digest or path mismatch.'}
    }
    foreach($required in @('BUILD_COMMIT.txt','MIGRATION_HISTORY.txt','EXPECTED_PREDECESSOR_23_HISTORY.txt','MIGRATION_23_TO_24.sql',
        'scripts/Backup-KhatoonStore.ps1','scripts/Test-KhatoonBackup.ps1','scripts/KhatoonBackup.Common.ps1',
        'scripts/KhatoonProductionReleaseSafety.ps1','scripts/KhatoonSchemaUpgrade24.Common.ps1','scripts/Deploy-KhatoonSchemaUpgrade24.ps1')){
        if(-not $seen.Contains($required)){throw 'Required reviewed maintenance member absent.'}
    }
    if((Get-Content -LiteralPath (Join-Path $stage 'BUILD_COMMIT.txt') -Raw).Trim() -cne $commit){throw 'Maintenance commit marker mismatch.'}
    $scripts=Join-Path $stage 'scripts'
    $helper=Join-Path $scripts 'KhatoonProductionReleaseSafety.ps1'
    # Known MWA compatibility: actual bool preloadEnabled attribute when the PowerShell property is absent.
    Add-Type -Path "$env:windir\System32\inetsrv\Microsoft.Web.Administration.dll"
    $m=New-Object Microsoft.Web.Administration.ServerManager
    try{
        $a=$m.Sites[$siteName].Applications['/']
        $property=$a.PSObject.Properties['PreloadEnabled']
        if($null -eq $property -or $null -eq $property.Value){
            if($a.GetAttributeValue('preloadEnabled') -isnot [bool] -or -not $a.GetAttributeValue('preloadEnabled')){throw 'Actual IIS preload attribute is not enabled.'}
            $originalText=[IO.File]::ReadAllText($helper)
            $find='$Application.PreloadEnabled';$replacement='$Application.GetAttributeValue(''preloadEnabled'')'
            if([regex]::Matches($originalText,[regex]::Escape($find)).Count -ne 2){throw 'Unexpected verified warm-start accessor.'}
            $adapted=$originalText.Replace($find,$replacement)
            [IO.File]::WriteAllText($helper,$adapted,[Text.UTF8Encoding]::new($false))
            if([IO.File]::ReadAllText($helper) -cne $adapted){throw 'Adapted accessor verification failed.'}
        }
    }finally{$m.Dispose()}
    Get-ChildItem -LiteralPath $scripts -Filter '*.ps1' -File | ForEach-Object {
        $tokens=$null;$errors=$null
        [void][System.Management.Automation.Language.Parser]::ParseFile($_.FullName,[ref]$tokens,[ref]$errors)
        if($errors.Count){throw 'Maintenance script parser error.'}
        Unblock-File -LiteralPath $_.FullName
    }
    . $helper
    . (Join-Path $scripts 'KhatoonSchemaUpgrade24.Common.ps1')
    $verifiedArchive=Open-KhatoonVerifiedArchive $ArchivePath $ExpectedArchiveSha256 $commit
    $beforeHistory=@(Get-Content -LiteralPath (Join-Path $stage 'EXPECTED_PREDECESSOR_23_HISTORY.txt'))
    $afterHistory=@(Get-Content -LiteralPath (Join-Path $stage 'MIGRATION_HISTORY.txt'))
    Assert-KhatoonSchema24Boundary $beforeHistory $afterHistory $ExpectedPhysicalPath
    Assert-KhatoonHistory $verifiedArchive.History $afterHistory
    $migration=Join-Path $stage 'MIGRATION_23_TO_24.sql'
    $migrationHash=Get-KhatoonHash $migration
    # Reviewed exact EF 10.0.16 Windows artifact: add int NOT NULL DEFAULT 1,
    # add positive check constraint, append only the 24th migration history row.
    if($migrationHash -cne '1D7FBC5E2A67AE9895AF162ED01D4C120B4E37339A617DFD71A93B92DD28C75A'){Stop-KhatoonSafety 'Exact reviewed 23-to-24 migration SQL digest differs.'}
    $migrationText=[IO.File]::ReadAllText($migration)
    if($migrationText -match '(?im)^\s*(USE\s|:\w|!!)' -or -not $migrationText.Contains($newMigration)){throw 'Unexpected SQL database directive or history target.'}
    $sqlcmd=(Get-Command sqlcmd.exe -CommandType Application -ErrorAction Stop).Source
    $null=Get-Command curl.exe -CommandType Application -ErrorAction Stop
    Assert-KhatoonLocalHealthIp $healthIp
    $previous=Get-KhatoonPreflight $siteName $ExpectedPhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $beforeHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    if(-not $previous.WarmStartupReady -or $previous.SiteState -ne 'Started' -or $previous.PoolState -ne 'Started' -or
       -not (Test-KhatoonPreviousCompatibility $previous.PhysicalPath $beforeHistory) -or
       -not (Test-KhatoonHttps $healthIp -RequireReady)){Stop-KhatoonSafety 'Exact previous healthy 23-migration release is not proven.'}
    $priorCommit=Split-Path -Leaf ([IO.Path]::GetDirectoryName($previous.PhysicalPath))
    $priorEvidence=Read-KhatoonBoundedJson (Join-Path ([IO.Path]::GetDirectoryName($previous.PhysicalPath)) 'DEPLOYMENT-VERIFIED.json') 65536
    $knownArchive=@{'971e18d393d6040d322cac6c7e3d704f2dc20ac9'='83BA1B5B614EC97B5B88746A677A252CBAA2539C1D106E7F9F22A0458E54D97A';
      '6cf38122a25742ad7dcc475611a4fcef1437b222'='D1F7699D5FD32BC7886289A005876C78C57C0933D8A702D08C00C285F0823F72'}
    if([string]$priorEvidence.ArchiveSha256 -ine $knownArchive[$priorCommit]){Stop-KhatoonSafety 'Previous reviewed CI archive evidence differs.'}
    function Get-PoolFingerprint {
        $mgr=Get-KhatoonIisManager
        try{
            $collection=$mgr.ApplicationPools[$script:KhatoonPool].GetChildElement('environmentVariables').GetCollection()
            $pairs=@(foreach($item in $collection){[pscustomobject]@{Name=[string]$item['name'];Value=[string]$item['value']}})
            $payload=ConvertTo-Json -InputObject @($pairs|Sort-Object Name) -Compress -Depth 3
            $h=[Security.Cryptography.SHA256]::Create()
            try{return [BitConverter]::ToString($h.ComputeHash([Text.Encoding]::UTF8.GetBytes($payload))).Replace('-','')}finally{$h.Dispose()}
        }finally{$mgr.Dispose()}
    }
    $poolFingerprint=Get-PoolFingerprint
    function Assert-OriginalPreserved($state) {
        Assert-KhatoonReconciliationStateUnchanged $previous $state
        if($state.SqlIdentity.Server -ine $previous.SqlIdentity.Server -or $state.SqlIdentity.Machine -ine $previous.SqlIdentity.Machine -or $state.SqlIdentity.Service -cne $sqlService -or
           (Get-PoolFingerprint) -cne $poolFingerprint -or -not $state.WarmStartupReady){Stop-KhatoonSafety 'SQL identity, protected pool settings or warm startup changed.'}
    }
    function New-VerifiedBundle([string]$tag,[string]$expectedMigration) {
        $out=@(& powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File (Join-Path $scripts 'Backup-KhatoonStore.ps1') -SqlInstance $sqlInstance -Database $dbName -BackupRoot $backupRoot -MediaRoot $mediaRoot -ReleaseCommit $tag -ExpectedCurrentMigration $expectedMigration)
        if($LASTEXITCODE -ne 0 -or $out.Count -ne 1){Stop-KhatoonSafety 'Fresh backup failed or returned unexpected output.'}
        $bundle=[IO.Path]::GetFullPath([string]$out[0])
        if([IO.Path]::GetDirectoryName($bundle) -ine $backupRoot -or (Split-Path -Leaf $bundle) -cnotmatch '^KhatoonEquipmentDb_\d{8}T\d{6}Z_[a-f0-9]{32}$'){Stop-KhatoonSafety 'Unexpected verified bundle path.'}
        & powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File (Join-Path $scripts 'Test-KhatoonBackup.ps1') -SqlInstance $sqlInstance -Database $dbName -BackupRoot $backupRoot -BundlePath $bundle -ExpectedCurrentMigration $expectedMigration | Out-Host
        if($LASTEXITCODE -ne 0){Stop-KhatoonSafety 'Independent fresh backup restore verification failed.'}
        return $bundle
    }
    # Backup helper names overlap the release helper; load only in a local function scope.
    function Read-DatabaseShape([string]$database,[switch]$After) {
        . (Join-Path $scripts 'KhatoonBackup.Common.ps1')
        if($database -cne $dbName -and $database -cnotmatch '^KhatoonEquipmentDb_BackupVerify_[a-f0-9]{32}$'){throw 'Unexpected database shape target.'}
        Assert-KhatoonDatabase $sqlInstance $database $false
        $counts=@{}
        $tables=@(Invoke-KhatoonSql $sqlInstance $database $false "SELECT s.name SchemaName,t.name TableName FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.is_ms_shipped=0 AND t.name<>N'__EFMigrationsHistory' ORDER BY s.name,t.name;")
        foreach($table in $tables){
            $qualified=(ConvertTo-KhatoonIdentifier ([string]$table.SchemaName))+'.'+(ConvertTo-KhatoonIdentifier ([string]$table.TableName))
            $result=@(Invoke-KhatoonSql $sqlInstance $database $false "SELECT COUNT_BIG(*) N FROM $qualified;")
            if($result.Count -ne 1){throw 'Table count missing.'}
            $counts[$qualified]=[long]$result[0].N
        }
        $minimum=$false
        if($After){
            $result=@(Invoke-KhatoonSql $sqlInstance $database $false "SELECT CASE WHEN EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.Products') AND name=N'MinimumOrderQuantity' AND TYPE_NAME(system_type_id)=N'int' AND is_nullable=0 AND default_object_id<>0) AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.Products') AND name=N'CK_Products_MinimumOrderQuantity' AND is_disabled=0 AND is_not_trusted=0) AND NOT EXISTS(SELECT 1 FROM dbo.Products WHERE MinimumOrderQuantity<>1) THEN 1 ELSE 0 END Valid;")
            $minimum=$result.Count -eq 1 -and $result[0].Valid -eq 1
            $q=ConvertTo-KhatoonIdentifier $database
            if(@(Invoke-KhatoonSql $sqlInstance $database $false ("DBCC CHECKDB ("+$q+") WITH NO_INFOMSGS,ALL_ERRORMSGS,TABLERESULTS;")).Count -ne 0){throw 'Database integrity findings.'}
        }
        return [pscustomobject]@{Counts=$counts;References=@(Get-KhatoonMediaReferences $sqlInstance $database $false);MinimumDefaultsVerified=[bool]$minimum}
    }
    function Invoke-ReviewedMigration([string]$database,[string]$logPath) {
        if((Get-KhatoonHash $migration) -cne $migrationHash){Stop-KhatoonSafety 'Migration file changed.'}
        if($database -cne $dbName -and $database -cnotmatch '^KhatoonEquipmentDb_BackupVerify_[a-f0-9]{32}$'){Stop-KhatoonSafety 'Unsafe migration database target.'}
        if($database -ceq $dbName){
            if(-not $Apply -or -not $sqlAttempted -or -not (Test-KhatoonStoppedState (Get-KhatoonIisState $siteName))){Stop-KhatoonSafety 'Live SQL requires explicit stopped maintenance.'}
            $identity=Get-KhatoonSqlIdentity $sqlInstance $dbName -TrustLocalSqlCertificate -ExpectedZibalMerchantVersion $previous.PaymentSnapshot.Version
            Assert-KhatoonHistory $identity.History $beforeHistory
            if($identity.Server -ine $previous.SqlIdentity.Server -or $identity.Machine -ine $previous.SqlIdentity.Machine -or
                $identity.LiveAttemptCount -ne $previous.SqlIdentity.LiveAttemptCount -or (Get-PoolFingerprint) -cne $poolFingerprint){Stop-KhatoonSafety 'Protected live write boundary changed immediately before SQL.'}
        }
        & $sqlcmd -S $sqlInstance -E -C -I -b -V 11 -d $database -i $migration -o $logPath
        if($LASTEXITCODE -ne 0){Stop-KhatoonSafety 'Reviewed SQL did not complete successfully. Retain protected log; do not retry blindly.'}
    }
    function Rehearse-VerifiedBundle([string]$bundle) {
        . (Join-Path $scripts 'KhatoonBackup.Common.ps1')
        Assert-KhatoonTarget $sqlInstance $dbName
        $private=Get-KhatoonRoot $backupRoot $true
        $server=Get-KhatoonServer $sqlInstance $false
        $manifest=Read-KhatoonManifest $bundle $sqlInstance $dbName $server
        Assert-KhatoonExpectedHistory @($manifest.MigrationHistory) $beforeHistory
        $bak=Join-Path $bundle 'database.bak';Test-KhatoonBackupHeader $sqlInstance $false $bak $dbName $server
        $disk=ConvertTo-KhatoonLiteral $bak
        $list=@(Invoke-KhatoonSql $sqlInstance 'master' $false ("RESTORE FILELISTONLY FROM DISK="+$disk+" WITH FILE=1;"))
        if($list.Count -lt 2 -or @($list|Where-Object {$_.Type -notin @('D','L')}).Count -gt 0 -or @($list|Where-Object {$_.Type -eq 'D'}).Count -lt 1 -or @($list|Where-Object {$_.Type -eq 'L'}).Count -lt 1){throw 'Unsupported restore layout.'}
        $bytes=[decimal]0;foreach($r in $list){if($null -eq $r.Size -or [decimal]$r.Size -le 0){throw 'Invalid restore allocation.'};$bytes+=[decimal]$r.Size}
        Assert-KhatoonCapacity $private $bytes
        $id=[Guid]::NewGuid().ToString('N');$copy='KhatoonEquipmentDb_BackupVerify_'+$id
        $dir=Join-Path $private ('schema24_rehearsal_'+$id);$safe=ConvertTo-KhatoonLiteral $copy;$q=ConvertTo-KhatoonIdentifier $copy
        if($copy -ceq $dbName -or @(Invoke-KhatoonSql $sqlInstance 'master' $false "SELECT name FROM sys.databases WHERE name=$safe;").Count -ne 0 -or (Test-Path -LiteralPath $dir)){throw 'Unsafe or existing rehearsal target.'}
        New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null
        Assert-KhatoonPathChain $dir;Assert-KhatoonPrivateAcl $dir
        $moves=@();$expectedPaths=@();$i=0
        foreach($r in $list){
            $i++;$ext=if($r.Type -eq 'L'){'.ldf'}elseif($i -eq 1){'.mdf'}else{'.ndf'}
            $path=Join-Path $dir ('file_'+$i+$ext);$expectedPaths+=$path
            $moves+='MOVE '+(ConvertTo-KhatoonLiteral ([string]$r.LogicalName))+' TO '+(ConvertTo-KhatoonLiteral $path)
        }
        Invoke-KhatoonSql $sqlInstance 'master' $false ("RESTORE DATABASE "+$q+" FROM DISK="+$disk+" WITH FILE=1,CHECKSUM,RECOVERY,"+($moves -join ',')+';') -NonQuery
        Assert-KhatoonDatabase $sqlInstance $copy $false
        $owned=@(Invoke-KhatoonSql $sqlInstance 'master' $false "SELECT mf.physical_name FROM sys.master_files mf JOIN sys.databases d ON d.database_id=mf.database_id WHERE d.name=$safe;")
        if($owned.Count -ne $expectedPaths.Count){throw 'Rehearsal ownership not proven.'}
        foreach($r in $owned){if($expectedPaths -inotcontains [IO.Path]::GetFullPath([string]$r.physical_name)){throw 'Rehearsal ownership not proven.'}}
        Assert-KhatoonExpectedHistory @(Get-KhatoonHistory $sqlInstance $copy $false) $beforeHistory
        $before=Read-DatabaseShape $copy
        if((@($before.References|Sort-Object)-join '|') -cne (@($manifest.MediaFiles|ForEach-Object {[string]$_.Reference}|Sort-Object)-join '|')){throw 'Rehearsal references differ from backup.'}
        Invoke-ReviewedMigration $copy (Join-Path $dir 'migration.log')
        Assert-KhatoonExpectedHistory @(Get-KhatoonHistory $sqlInstance $copy $false) $afterHistory
        Assert-KhatoonSchema24Shape $before (Read-DatabaseShape $copy -After)
        Write-Host ('PASS: exact independently restored 23-to-24 rehearsal, default values, row counts, media and CHECKDB. Retained: '+$dir)
    }
    $schemaPhase='Predecessor backup and rehearsal'
    $rehearsalBundle=New-VerifiedBundle $priorCommit $oldMigration
    Assert-KhatoonBackup $rehearsalBundle $priorCommit $sqlInstance $dbName $previous.SqlIdentity $beforeHistory 1 -MinimumBackupUtc $previous.SqlIdentity.LatestLiveAttemptUtc
    Rehearse-VerifiedBundle $rehearsalBundle
    $again=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $beforeHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $again
    if(-not $Apply){Write-Host 'REHEARSAL ONLY: no original database migration or IIS change. Apply requires separate explicit approval.';return}
    $confirmation=Read-Host 'Successful rehearsal. No compatible old-schema app rollback. Type MIGRATE-23-TO-24 to approve the maintenance and migration'
    Assert-KhatoonSchema24Approval ([bool]$Apply) ([bool]$AcknowledgeNoCompatibleRollback) $confirmation
    if(-not $PSCmdlet.ShouldProcess('KhatoonPublic isolated website and KhatoonEquipmentDb','Apply reviewed exact 23-to-24 schema migration and verified release')){return}
    $mutex=[Threading.Mutex]::new($false,'Global\KhatoonProductionIisRelease')
    try{$held=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$held=$true;throw 'Previous release operation ended unexpectedly; inspect before retrying.'}
    if(-not $held){throw 'Another release is already running.'}
    $schemaPhase='Stage and validate exact application before maintenance'
    $releases=Assert-KhatoonOrdinaryPath 'C:\Khatoon\Releases';Assert-KhatoonReleaseAcl $releases
    $release=Join-Path $releases $commit;$candidatePath=Join-Path $release 'app'
    if(Test-Path -LiteralPath $release){Stop-KhatoonSafety 'Target release already exists; no overwrite or reuse.'}
    foreach($path in @($previous.PhysicalPath,$mediaRoot,$previous.RingPath,$backupRoot,$ArchivePath,$MaintenanceArchivePath)){Assert-KhatoonSeparate $release $path}
    [long]$expanded=0;foreach($entry in $verifiedArchive.Archive.Entries){$expanded+=$entry.Length}
    if([IO.DriveInfo]::new([IO.Path]::GetPathRoot($release)).AvailableFreeSpace -lt ($expanded+104857600)){Stop-KhatoonSafety 'Insufficient release staging capacity.'}
    New-KhatoonReleaseDirectory $release
    Expand-KhatoonVerifiedArchive $verifiedArchive.Archive $release
    Assert-KhatoonAppSettings $candidatePath
    Assert-KhatoonWebConfigCompatible (Read-KhatoonWebXml (Join-Path $previous.PhysicalPath 'web.config')) (Read-KhatoonWebXml (Join-Path $candidatePath 'web.config'))
    $runtime=Read-KhatoonBoundedJson (Join-Path $candidatePath 'Store.runtimeconfig.json') 1048576
    if($runtime.runtimeOptions.tfm -cne 'net10.0'){Stop-KhatoonSafety 'Unexpected candidate runtime.'}
    $again=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $beforeHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $again
    if($again.SiteState -ne 'Started' -or $again.PoolState -ne 'Started' -or -not (Test-KhatoonPreviousCompatibility $previous.PhysicalPath $beforeHistory) -or -not (Test-KhatoonHttps $healthIp -RequireReady)){Stop-KhatoonSafety 'Previous release changed during staging.'}
    $schemaPhase='Stop isolated site and verify zero workers'
    $maintenanceStarted=$true;Stop-KhatoonIis $siteName
    $stopped=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $beforeHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $stopped
    if(-not (Test-KhatoonStoppedState (Get-KhatoonIisState $siteName))){Stop-KhatoonSafety 'Stopped write boundary unavailable.'}
    $beforeLive=Read-DatabaseShape $dbName
    $schemaPhase='Fresh stopped predecessor backup and independent restore'
    $sourceBundle=New-VerifiedBundle $priorCommit $oldMigration
    Assert-KhatoonBackup $sourceBundle $priorCommit $sqlInstance $dbName $stopped.SqlIdentity $beforeHistory 1 -MinimumBackupUtc $stopped.SqlIdentity.LatestLiveAttemptUtc
    $stopped=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $beforeHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $stopped
    if(-not (Test-KhatoonStoppedState (Get-KhatoonIisState $siteName))){Stop-KhatoonSafety 'Stopped write boundary changed.'}
    # Diagnostics must not add files to or alter an independently verified completed backup.
    $liveLogDir=& {
        . (Join-Path $scripts 'KhatoonBackup.Common.ps1')
        $private=Get-KhatoonRoot $backupRoot $true
        $dir=Join-Path $private ('schema24_live_'+[Guid]::NewGuid().ToString('N'))
        if(Test-Path -LiteralPath $dir){throw 'Private live diagnostics path collision.'}
        New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null
        Assert-KhatoonPathChain $dir;Assert-KhatoonPrivateAcl $dir
        return $dir
    }
    $schemaPhase='Explicit exact predecessor-to-target SQL'
    $sqlAttempted=$true
    Invoke-ReviewedMigration $dbName (Join-Path $liveLogDir 'migration-23-to-24.log')
    $target=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $afterHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $target
    Assert-KhatoonSchema24Shape $beforeLive (Read-DatabaseShape $dbName -After)
    $schemaPhase='Fresh target-tagged verified backup before path switch'
    $finalBundle=New-VerifiedBundle $commit $newMigration
    Assert-KhatoonBackup $finalBundle $commit $sqlInstance $dbName $target.SqlIdentity $afterHistory 1 -MinimumBackupUtc $target.SqlIdentity.LatestLiveAttemptUtc
    $target=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $afterHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $target
    if(-not (Test-KhatoonStoppedState (Get-KhatoonIisState $siteName))){Stop-KhatoonSafety 'Stopped boundary changed before path switch.'}
    $schemaPhase='Switch reviewed candidate path while stopped'
    Set-KhatoonIisPath $siteName $previous.PhysicalPath $candidatePath $previous.PaymentSnapshot
    $candidate=Get-KhatoonPreflight $siteName $candidatePath $mediaRoot $sqlInstance $sqlService $dbName $afterHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $candidate
    $schemaPhase='Start target and verify actual HTTPS/readiness/admin'
    Restore-KhatoonIisStates $siteName 'Started' 'Started'
    if(-not (Test-KhatoonHttps $healthIp -RequireReady)){Stop-KhatoonSafety 'Target HTTPS, readiness or anonymous admin guard failed.'}
    $final=Get-KhatoonPreflight $siteName $candidatePath $mediaRoot $sqlInstance $sqlService $dbName $afterHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $final
    if($final.SiteState -ne 'Started' -or $final.PoolState -ne 'Started'){Stop-KhatoonSafety 'Target IIS states not healthy.'}
    Write-KhatoonReleaseEvidence $release $commit $afterHistory $ExpectedArchiveSha256 $VerifiedCiRunId
    Write-Host 'SUCCESS: exact 24-migration release healthy; existing Zibal reconciliation preserved, new payment initiation remains disabled, backups independently verified.'
    Write-Host ('Predecessor backup: '+$sourceBundle);Write-Host ('Target backup: '+$finalBundle)
}catch{
    # Never expose SQL/merchant/configuration errors or automatically restore a database.
    if($maintenanceStarted -and $null -ne $previous){
        try{
            $state=Get-KhatoonIisState $siteName
            if((Test-KhatoonSamePath $state.Path $previous.PhysicalPath) -or
                ($null -ne $candidatePath -and (Test-KhatoonSamePath $state.Path $candidatePath))){
                Stop-KhatoonIis $siteName
                if(-not $sqlAttempted){
                    $old=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $beforeHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
                    Assert-OriginalPreserved $old
                    $state=Get-KhatoonIisState $siteName
                    if(Test-KhatoonSchema24MayRestartPrior $sqlAttempted (Test-KhatoonSamePath $state.Path $previous.PhysicalPath) (Test-KhatoonStoppedState $state) $true (Test-KhatoonPreviousCompatibility $previous.PhysicalPath $beforeHistory) $true){
                        Restore-KhatoonIisStates $siteName 'Started' 'Started'
                        if(-not (Test-KhatoonHttps $healthIp -RequireReady)){Stop-KhatoonIis $siteName;throw 'Old recovery did not regain readiness.'}
                        Write-Warning 'SQL was never attempted; original verified 23-migration application regained readiness.'
                    }
                }else{Write-Warning 'SQL was attempted. Site/pool remain stopped for manual maintenance; NEVER restart old app or restore blindly.'}
            }else{Write-Warning 'Unexpected third-party IIS path change; no automatic mutation attempted.'}
        }catch{Write-Warning 'Automatic recovery refused; verify IIS and SQL manually. No database restoration attempted.'}
    }
    if($sourceBundle){Write-Host ('Protected predecessor backup: '+$sourceBundle)}
    if($finalBundle){Write-Host ('Protected target backup: '+$finalBundle)}
    if($liveLogDir){Write-Host ('Protected migration diagnostics: '+$liveLogDir)}
    throw ('Khatoon schema upgrade stopped during: '+$schemaPhase+'. Preserve evidence and inspect; no blind retry.')
}finally{
    if($null -ne $verifiedArchive){$verifiedArchive.Archive.Dispose();$verifiedArchive.Stream.Dispose()}
    if($null -ne $maintenanceStream){$maintenanceStream.Dispose()}
    if($null -ne $mutex){if($held){$mutex.ReleaseMutex()};$mutex.Dispose()}
}
