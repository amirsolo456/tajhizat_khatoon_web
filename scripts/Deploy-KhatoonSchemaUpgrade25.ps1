# Explicit reviewed live schema transition, separate from the same-schema app-only helper.
# Windows PowerShell 5.1. No credential output, provider activation, DNS, SMS or automatic restore.
[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param(
    [Parameter(Mandatory=$true)][string]$ExpectedPhysicalPath,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$VerifiedPriorCommit,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedPriorArchiveSha256,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedMigrationSha256,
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
$oldMigration='20270101150000_AddMinimumOrderQuantity';$newMigration='20270101160000_AddStockPurchaseReceipts'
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
    $stage=Join-Path $env:USERPROFILE ('KhatoonStage-schema25-'+[Guid]::NewGuid().ToString('N'))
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
    foreach($required in @('BUILD_COMMIT.txt','MIGRATION_HISTORY.txt','EXPECTED_PREDECESSOR_24_HISTORY.txt','MIGRATION_24_TO_25.sql',
        'scripts/Backup-KhatoonStore.ps1','scripts/Test-KhatoonBackup.ps1','scripts/KhatoonBackup.Common.ps1',
        'scripts/KhatoonProductionReleaseSafety.ps1','scripts/KhatoonSchemaUpgrade25.Common.ps1','scripts/Deploy-KhatoonSchemaUpgrade25.ps1')){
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
    . (Join-Path $scripts 'KhatoonSchemaUpgrade25.Common.ps1')
    $verifiedArchive=Open-KhatoonVerifiedArchive $ArchivePath $ExpectedArchiveSha256 $commit
    $beforeHistory=@(Get-Content -LiteralPath (Join-Path $stage 'EXPECTED_PREDECESSOR_24_HISTORY.txt'))
    $afterHistory=@(Get-Content -LiteralPath (Join-Path $stage 'MIGRATION_HISTORY.txt'))
    Assert-KhatoonSchema25Boundary $beforeHistory $afterHistory $ExpectedPhysicalPath $VerifiedPriorCommit
    Assert-KhatoonHistory $verifiedArchive.History $afterHistory
    $migration=Join-Path $stage 'MIGRATION_24_TO_25.sql'
    $migrationHash=Get-KhatoonHash $migration
    # Exact SQL digest must be independently obtained from the successful CI artifact.
    # The maintenance archive and every manifest entry were also already checked.
    if($migrationHash -cne $ExpectedMigrationSha256.ToUpperInvariant()){Stop-KhatoonSafety 'Reviewed 24-to-25 SQL digest differs.'}
    $migrationText=[IO.File]::ReadAllText($migration)
    if($migrationText -match '(?im)^\s*(USE\s|:\w|!!)' -or -not $migrationText.Contains($newMigration)){throw 'Unexpected SQL database directive or history target.'}
    $sqlcmd=(Get-Command sqlcmd.exe -CommandType Application -ErrorAction Stop).Source
    $null=Get-Command curl.exe -CommandType Application -ErrorAction Stop
    Assert-KhatoonLocalHealthIp $healthIp
    $previous=Get-KhatoonPreflight $siteName $ExpectedPhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $beforeHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    if(-not $previous.WarmStartupReady -or $previous.SiteState -ne 'Started' -or $previous.PoolState -ne 'Started' -or
       -not (Test-KhatoonPreviousCompatibility $previous.PhysicalPath $beforeHistory) -or
       -not (Test-KhatoonHttps $healthIp -RequireReady)){Stop-KhatoonSafety 'Exact previous healthy 24-migration release is not proven.'}
    $priorCommit=Split-Path -Leaf ([IO.Path]::GetDirectoryName($previous.PhysicalPath))
    $priorEvidence=Read-KhatoonBoundedJson (Join-Path ([IO.Path]::GetDirectoryName($previous.PhysicalPath)) 'DEPLOYMENT-VERIFIED.json') 65536
    if($priorCommit -cne $VerifiedPriorCommit.ToLowerInvariant() -or [string]$priorEvidence.ArchiveSha256 -ine $ExpectedPriorArchiveSha256){Stop-KhatoonSafety 'Previous independently verified CI archive evidence differs.'}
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
    # Existing pool connection identifies the existing login only: never print its value.
    function Get-ExistingAppLogin {
        $mgr=Get-KhatoonIisManager
        try{
            $pool=$mgr.ApplicationPools[$script:KhatoonPool]
            if($pool.ProcessModel.IdentityType.ToString() -cne 'ApplicationPoolIdentity'){Stop-KhatoonSafety 'Unexpected IIS identity.'}
            $collection=$pool.GetChildElement('environmentVariables').GetCollection()
            $protected=Get-KhatoonPoolValue $collection 'ConnectionStrings__KhatoonEquipmentDb' -Required
            $builder=[System.Data.SqlClient.SqlConnectionStringBuilder]::new($protected)
            if(-not (Test-KhatoonSqlSourceMatch ([string]$builder['Data Source']) $sqlInstance) -or $builder['Initial Catalog'] -cne $dbName){Stop-KhatoonSafety 'Protected SQL target changed.'}
            $login=if($builder.IntegratedSecurity){'IIS APPPOOL\'+$script:KhatoonPool}else{[string]$builder.UserID}
            if([string]::IsNullOrWhiteSpace($login) -or $login.Length -gt 128 -or $login -match '[\x00-\x1f]'){Stop-KhatoonSafety 'Exact application SQL login unavailable.'}
            return $login
        }finally{$mgr.Dispose()}
    }
    $appLogin=Get-ExistingAppLogin
    function Assert-StockSqlPrincipal([string]$database,[switch]$Bind,[switch]$After) {
        if($database -cne $dbName -and $database -cnotmatch '^KhatoonEquipmentDb_BackupVerify_[a-f0-9]{32}$'){Stop-KhatoonSafety 'Unsafe SQL role target.'}
        if($Bind -and -not $After){Stop-KhatoonSafety 'Role may only be bound after exact migration.'}
        if($database -ceq $dbName -and $Bind -and (-not $Apply -or -not $sqlAttempted -or -not (Test-KhatoonStoppedState (Get-KhatoonIisState $siteName)))){Stop-KhatoonSafety 'Live role assignment requires explicit approved stopped migration.'}
        if((Get-ExistingAppLogin) -cne $appLogin -or (Get-PoolFingerprint) -cne $poolFingerprint){Stop-KhatoonSafety 'Protected application identity changed.'}
        $cs=[System.Data.SqlClient.SqlConnectionStringBuilder]::new()
        $cs['Data Source']=$sqlInstance;$cs['Initial Catalog']=$database;$cs['Integrated Security']=$true;$cs['Encrypt']=$true;$cs['TrustServerCertificate']=$true
        $connection=[System.Data.SqlClient.SqlConnection]::new($cs.ToString())
        try{
            $connection.Open()
            $command=$connection.CreateCommand();$command.CommandTimeout=20
            $null=$command.Parameters.Add('@login',[Data.SqlDbType]::NVarChar,128);$command.Parameters['@login'].Value=$appLogin
            $null=$command.Parameters.Add('@bind',[Data.SqlDbType]::Bit);$command.Parameters['@bind'].Value=[bool]$Bind
            $null=$command.Parameters.Add('@after',[Data.SqlDbType]::Bit);$command.Parameters['@after'].Value=[bool]$After
            $command.CommandText=@'
SET NOCOUNT ON; SET XACT_ABORT ON;
DECLARE @sid varbinary(85),@user sysname,@role int,@sql nvarchar(max),@valid bit=0;
SELECT @sid=sid FROM sys.server_principals WHERE name=@login AND type IN('S','U') AND is_disabled=0;
IF @sid IS NULL OR @sid=SUSER_SID(N'sa') THROW 51100,'No exact enabled application login.',1;
IF (SELECT COUNT(*) FROM sys.database_principals WHERE sid=@sid AND type IN('S','U') AND principal_id>4)<>1
    THROW 51100,'No unique mapped non-system application user.',1;
SELECT @user=name FROM sys.database_principals WHERE sid=@sid AND type IN('S','U') AND principal_id>4;
IF EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND owner_sid=@sid) THROW 51100,'Application cannot own database.',1;
SET @sql=N'EXECUTE AS LOGIN='+QUOTENAME(@login,CHAR(39))+N';
BEGIN TRY
IF USER_NAME()<>@expected OR COALESCE(IS_SRVROLEMEMBER(N''sysadmin''),-1)<>0 OR COALESCE(IS_SRVROLEMEMBER(N''securityadmin''),-1)<>0
 OR COALESCE(IS_SRVROLEMEMBER(N''serveradmin''),-1)<>0 OR COALESCE(IS_SRVROLEMEMBER(N''setupadmin''),-1)<>0 OR COALESCE(IS_SRVROLEMEMBER(N''dbcreator''),-1)<>0
 OR COALESCE(IS_SRVROLEMEMBER(N''processadmin''),-1)<>0 OR COALESCE(IS_SRVROLEMEMBER(N''diskadmin''),-1)<>0 OR COALESCE(IS_SRVROLEMEMBER(N''bulkadmin''),-1)<>0
 OR COALESCE(HAS_PERMS_BY_NAME(NULL,NULL,N''CONTROL SERVER''),-1)<>0 OR COALESCE(HAS_PERMS_BY_NAME(NULL,NULL,N''ALTER ANY LOGIN''),-1)<>0
 OR COALESCE(IS_MEMBER(N''db_owner''),-1)<>0 OR COALESCE(IS_MEMBER(N''db_ddladmin''),-1)<>0 OR COALESCE(IS_MEMBER(N''db_securityadmin''),-1)<>0
 OR COALESCE(HAS_PERMS_BY_NAME(DB_NAME(),N''DATABASE'',N''CONTROL''),-1)<>0
 OR COALESCE(HAS_PERMS_BY_NAME(DB_NAME(),N''DATABASE'',N''ALTER ANY ROLE''),-1)<>0
 OR COALESCE(HAS_PERMS_BY_NAME(DB_NAME(),N''DATABASE'',N''ALTER ANY USER''),-1)<>0
 OR COALESCE(HAS_PERMS_BY_NAME(N''dbo'',N''SCHEMA'',N''ALTER''),-1)<>0
 OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.InventoryBalances'',N''OBJECT'',N''SELECT''),-1)<>1
 OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.InventoryBalances'',N''OBJECT'',N''UPDATE''),-1)<>1
 THROW 51100,''Application identity too privileged or not mapped.'',1;
SET @ok=1; REVERT;
END TRY BEGIN CATCH REVERT; THROW; END CATCH;';
EXEC sys.sp_executesql @sql,N'@expected sysname,@ok bit OUTPUT',@user,@valid OUTPUT;
IF @valid<>1 THROW 51100,'Application identity verification failed.',1;
IF @after=1
BEGIN
    SET @role=DATABASE_PRINCIPAL_ID(N'KhatoonStockReceiptPosters');
    IF @role IS NULL THROW 51100,'Reviewed stock receipt role missing.',1;
    IF EXISTS(SELECT 1 FROM sys.database_role_members WHERE role_principal_id=@role AND member_principal_id<>DATABASE_PRINCIPAL_ID(@user))
       THROW 51100,'Unexpected stock receipt role member.',1;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF @bind=1 AND NOT EXISTS(SELECT 1 FROM sys.database_role_members WHERE role_principal_id=@role AND member_principal_id=DATABASE_PRINCIPAL_ID(@user))
        BEGIN
           SET @sql=N'ALTER ROLE [KhatoonStockReceiptPosters] ADD MEMBER '+QUOTENAME(@user)+N';';
           EXEC sys.sp_executesql @sql;
        END;
        IF (SELECT COUNT(*) FROM sys.database_role_members WHERE role_principal_id=@role AND member_principal_id=DATABASE_PRINCIPAL_ID(@user))<>1
           THROW 51100,'Exact application user role membership not proven.',1;
        SET @sql=N'EXECUTE AS LOGIN='+QUOTENAME(@login,CHAR(39))+N';
        BEGIN TRY
        IF USER_NAME()<>@expected OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.PostStockPurchaseReceipt'',N''OBJECT'',N''EXECUTE''),-1)<>1
            OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.StockPurchaseReceiptInput'',N''TYPE'',N''EXECUTE''),-1)<>1
            OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.StockPurchaseReceiptInput'',N''TYPE'',N''REFERENCES''),-1)<>1
            OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.StockPurchaseReceipts'',N''OBJECT'',N''INSERT''),-1)<>0
            OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.StockPurchaseReceipts'',N''OBJECT'',N''UPDATE''),-1)<>0
            OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.StockPurchaseReceipts'',N''OBJECT'',N''DELETE''),-1)<>0
            OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.StockPurchaseReceiptLines'',N''OBJECT'',N''INSERT''),-1)<>0
            OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.StockPurchaseReceiptLines'',N''OBJECT'',N''UPDATE''),-1)<>0
            OR COALESCE(HAS_PERMS_BY_NAME(N''dbo.StockPurchaseReceiptLines'',N''OBJECT'',N''DELETE''),-1)<>0
            THROW 51100,''Receipt role access outside review.'',1;
        REVERT; END TRY BEGIN CATCH REVERT; THROW; END CATCH;';
        EXEC sys.sp_executesql @sql,N'@expected sysname',@user;
        COMMIT TRANSACTION;
    END TRY BEGIN CATCH IF XACT_STATE()<>0 ROLLBACK TRANSACTION; THROW; END CATCH;
END;
SELECT CONVERT(int,1);
'@
            if($command.ExecuteScalar() -ne 1){Stop-KhatoonSafety 'Application SQL principal verification failed.'}
        }catch{Stop-KhatoonSafety 'Application SQL principal or narrowly scoped receipt role verification failed; no credentials printed.'}
        finally{$connection.Dispose()}
    }

    Assert-StockSqlPrincipal $dbName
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
        $minimum=@(Invoke-KhatoonSql $sqlInstance $database $false "SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT Id,MinimumOrderQuantity FROM dbo.Products ORDER BY Id FOR JSON PATH,INCLUDE_NULL_VALUES)),2) Hash;")
        if($minimum.Count -ne 1 -or [string]$minimum[0].Hash -notmatch '^[A-Fa-f0-9]{64}$'){throw 'Product minimum policy hash unavailable.'}
        $stock=$false
        if($After){
            $result=@(Invoke-KhatoonSql $sqlInstance $database $false @'
SELECT CASE WHEN OBJECT_ID(N'dbo.StockPurchaseReceipts',N'U') IS NOT NULL
 AND OBJECT_ID(N'dbo.StockPurchaseReceiptLines',N'U') IS NOT NULL
 AND OBJECT_ID(N'dbo.PostStockPurchaseReceipt',N'P') IS NOT NULL
 AND OBJECT_ID(N'dbo.StockPurchaseReceiptLineDetails',N'V') IS NOT NULL
 AND TYPE_ID(N'dbo.StockPurchaseReceiptInput') IS NOT NULL
 AND DATABASE_PRINCIPAL_ID(N'KhatoonStockReceiptPosters') IS NOT NULL
 AND (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id IN(OBJECT_ID(N'dbo.StockPurchaseReceipts'),OBJECT_ID(N'dbo.StockPurchaseReceiptLines')) AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)=3
 AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id IN(OBJECT_ID(N'dbo.StockPurchaseReceipts'),OBJECT_ID(N'dbo.StockPurchaseReceiptLines')) AND is_disabled=0 AND is_not_trusted=0)=3
 AND (SELECT COUNT(*) FROM sys.triggers WHERE parent_id IN(OBJECT_ID(N'dbo.StockPurchaseReceipts'),OBJECT_ID(N'dbo.StockPurchaseReceiptLines')) AND is_disabled=0)=3
 AND EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.StockPurchaseReceiptLines') AND name=N'UQ_StockPurchaseReceiptLines_Movement' AND is_unique=1 AND is_disabled=0)
 THEN 1 ELSE 0 END Valid;
'@)
            $stock=$result.Count -eq 1 -and $result[0].Valid -eq 1
            $q=ConvertTo-KhatoonIdentifier $database
            if(@(Invoke-KhatoonSql $sqlInstance $database $false ("DBCC CHECKDB ("+$q+") WITH NO_INFOMSGS,ALL_ERRORMSGS,TABLERESULTS;")).Count -ne 0){throw 'Database integrity findings.'}
        }
        return [pscustomobject]@{Counts=$counts;References=@(Get-KhatoonMediaReferences $sqlInstance $database $false);MinimumPolicyHash=[string]$minimum[0].Hash;StockSchemaVerified=[bool]$stock}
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
        $dir=Join-Path $private ('schema25_rehearsal_'+$id);$safe=ConvertTo-KhatoonLiteral $copy;$q=ConvertTo-KhatoonIdentifier $copy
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
        Assert-KhatoonSchema25Shape $before (Read-DatabaseShape $copy -After)
        Assert-StockSqlPrincipal $copy -After -Bind
        Assert-StockSqlPrincipal $copy -After
        Write-Host ('PASS: exact independently restored 24-to-25 rehearsal, stock schema, unchanged order policy, row counts, media and CHECKDB. Retained: '+$dir)
    }
    $schemaPhase='Predecessor backup and rehearsal'
    $rehearsalBundle=New-VerifiedBundle $priorCommit $oldMigration
    Assert-KhatoonBackup $rehearsalBundle $priorCommit $sqlInstance $dbName $previous.SqlIdentity $beforeHistory 1 -MinimumBackupUtc $previous.SqlIdentity.LatestLiveAttemptUtc
    Rehearse-VerifiedBundle $rehearsalBundle
    $again=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $beforeHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $again
    if(-not $Apply){Write-Host 'REHEARSAL ONLY: no original database migration or IIS change. Apply requires separate explicit approval.';return}
    $confirmation=Read-Host 'Successful rehearsal. No compatible old-schema app rollback and only verified stock SQL role membership. Type MIGRATE-24-TO-25 to approve the maintenance and migration'
    Assert-KhatoonSchema25Approval ([bool]$Apply) ([bool]$AcknowledgeNoCompatibleRollback) $confirmation
    if(-not $PSCmdlet.ShouldProcess('KhatoonPublic isolated website and KhatoonEquipmentDb','Apply reviewed exact 24-to-25 schema migration and verified release')){return}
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
    Assert-StockSqlPrincipal $dbName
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
        $dir=Join-Path $private ('schema25_live_'+[Guid]::NewGuid().ToString('N'))
        if(Test-Path -LiteralPath $dir){throw 'Private live diagnostics path collision.'}
        New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null
        Assert-KhatoonPathChain $dir;Assert-KhatoonPrivateAcl $dir
        return $dir
    }
    $schemaPhase='Explicit exact predecessor-to-target SQL'
    $sqlAttempted=$true
    Invoke-ReviewedMigration $dbName (Join-Path $liveLogDir 'migration-24-to-25.log')
    $target=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $afterHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $target
    Assert-KhatoonSchema25Shape $beforeLive (Read-DatabaseShape $dbName -After)
    $schemaPhase='Bind only existing verified SQL app role'
    Assert-StockSqlPrincipal $dbName -After -Bind
    Assert-StockSqlPrincipal $dbName -After
    $schemaPhase='Fresh target-tagged verified backup before path switch'
    $finalBundle=New-VerifiedBundle $commit $newMigration
    Assert-KhatoonBackup $finalBundle $commit $sqlInstance $dbName $target.SqlIdentity $afterHistory 1 -MinimumBackupUtc $target.SqlIdentity.LatestLiveAttemptUtc
    $target=Get-KhatoonPreflight $siteName $previous.PhysicalPath $mediaRoot $sqlInstance $sqlService $dbName $afterHistory -TrustLocalSqlCertificate -PreserveZibalReconciliation
    Assert-OriginalPreserved $target
    if(-not (Test-KhatoonStoppedState (Get-KhatoonIisState $siteName))){Stop-KhatoonSafety 'Stopped boundary changed before path switch.'}
    Assert-StockSqlPrincipal $dbName -After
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
    Write-Host 'SUCCESS: exact 25-migration release healthy; existing Zibal reconciliation preserved, new payment initiation remains disabled, backups independently verified.'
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
                    if(Test-KhatoonSchema25MayRestartPrior $sqlAttempted (Test-KhatoonSamePath $state.Path $previous.PhysicalPath) (Test-KhatoonStoppedState $state) $true (Test-KhatoonPreviousCompatibility $previous.PhysicalPath $beforeHistory) $true){
                        Restore-KhatoonIisStates $siteName 'Started' 'Started'
                        if(-not (Test-KhatoonHttps $healthIp -RequireReady)){Stop-KhatoonIis $siteName;throw 'Old recovery did not regain readiness.'}
                        Write-Warning 'SQL was never attempted; original verified 24-migration application regained readiness.'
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
