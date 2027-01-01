# Windows PowerShell 5.1 compatible backup and restore support.
# Dot-sourced by the two public entry points. Never target a remote SQL host.
Set-StrictMode -Version Latest
$script:KhatoonStage = 'Validation'
$script:KhatoonFileEncoding = New-Object System.Text.UTF8Encoding($false)
$script:KhatoonHistory = @(
    '202603010001_InitialCatalog','202603240001_AddAdminIdentity','20261230124917_ReconcileCatalogSchema',
    '20261230181300_AddProductVideos','20261230190500_AddCustomerPhoneAuth','20261230203500_AddShoppingCart',
    '20261231113000_AddCustomerAddresses','20261231120000_AddOrderReservations','20261231123500_AddOrderStatusHistory',
    '20261231132000_AddStoreBranding','20261231174500_AddStoreSocialLinks','20270101010000_AddCustomerDisplayName',
    '20270101020000_AddProductReviews','20270101030000_AddPaymentAttempts','20270101040000_AddPaymentApplicationEvidence',
    '20270101050000_AddDeliveryMethods','20270101060000_AddOrderDeliverySnapshots','20270101070000_AddLivePaymentReviewEvidence',
    '20270101100000_AddPublicInformationPages','20270101110000_AddPaymentInquiryEvidence',
    '20270101120000_AddOrderFulfillmentEvents','20270101130000_AddZibalPaymentMode','20270101140000_AddPaymentReceiptIntegrity','20270101150000_AddMinimumOrderQuantity','20270101160000_AddStockPurchaseReceipts'
)
function Get-KhatoonUtc { [DateTimeOffset]::UtcNow.ToString('o',[Globalization.CultureInfo]::InvariantCulture) }
function Get-KhatoonTextHash([string]$Text) {
    $sha=[Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text))).Replace('-','') }
    finally { $sha.Dispose() }
}
function Get-KhatoonHash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256 -ErrorAction Stop).Hash.ToUpperInvariant() }
function Test-KhatoonWithin([string]$Root,[string]$Path) {
    $r=[IO.Path]::GetFullPath($Root).TrimEnd('\'); $p=[IO.Path]::GetFullPath($Path).TrimEnd('\')
    $p.Equals($r,[StringComparison]::OrdinalIgnoreCase) -or $p.StartsWith($r+'\',[StringComparison]::OrdinalIgnoreCase)
}
function Assert-KhatoonPathChain([string]$Path) {
    $next=$Path
    while ($next) {
        $item=Get-Item -LiteralPath $next -Force -ErrorAction Stop
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Reparse points are forbidden.' }
        $parent=[IO.Path]::GetDirectoryName($next)
        if (!$parent -or $parent -eq $next) { break }
        $next=$parent
    }
}
function Assert-KhatoonPrivateAcl([string]$Path) {
    $acl=Get-Acl -LiteralPath $Path -ErrorAction Stop
    $broad=@('S-1-1-0','S-1-5-7','S-1-5-11','S-1-5-4','S-1-5-32-545','S-1-5-32-546')
    $dataRights=[int][Security.AccessControl.FileSystemRights]::ReadData -bor [int][Security.AccessControl.FileSystemRights]::WriteData -bor [int][Security.AccessControl.FileSystemRights]::AppendData -bor [int][Security.AccessControl.FileSystemRights]::Delete -bor [int][Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles -bor [int][Security.AccessControl.FileSystemRights]::ChangePermissions -bor [int][Security.AccessControl.FileSystemRights]::TakeOwnership
    foreach($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])) {
        $sid=$rule.IdentityReference.Value
        if ($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow -and
            ($broad -contains $sid -or $sid -match '^S-1-5-21-(\d+-){2}\d+-(513|515)$') -and
            (([int]$rule.FileSystemRights -band $dataRights) -ne 0)) { throw 'Broad principal has content access to private backup path.' }
    }
}
function Get-KhatoonFixedDrive([string]$Path) {
    $root=[IO.Path]::GetPathRoot([IO.Path]::GetFullPath($Path))
    if([string]::IsNullOrWhiteSpace($root) -or $root -notmatch '^[A-Za-z]:\\$'){throw 'Absolute local drive required.'}
    $drive=[IO.DriveInfo]::new($root)
    if($drive.DriveType -ne [IO.DriveType]::Fixed -or !$drive.IsReady){throw 'Backup/media paths require a ready fixed local drive, not mapped, removable or network media.'}
    return $drive
}
function Assert-KhatoonCapacity([string]$Path,[decimal]$RequiredBytes) {
    if($RequiredBytes -lt 0){throw 'Invalid capacity estimate.'}
    $drive=Get-KhatoonFixedDrive $Path
    # Reserve conservative headroom; SQL service quotas or competing writes can
    # still reduce space later, so failures remain fail-closed.
    $margin=[decimal]67108864
    $tenPercent=[decimal]::Ceiling($RequiredBytes / 10)
    if($tenPercent -gt $margin){$margin=$tenPercent}
    if([decimal]$drive.AvailableFreeSpace -lt ($RequiredBytes+$margin)){throw 'Insufficient private fixed-drive capacity for verified backup/restore.'}
}
function Get-KhatoonRoot([string]$Path,[bool]$Private) {
    if ($env:OS -ne 'Windows_NT') { throw 'Windows only.' }
    if ($Path -notmatch '^[A-Za-z]:\\' -or $Path.Substring(2).Contains(':') -or $Path -match '(^|[\\/])\.\.?([\\/]|$)' -or $Path -match '[\x00-\x1f*?"<>|]' -or $Path.Contains('/')) { throw 'Absolute local disk path required.' }
    $full=[IO.Path]::GetFullPath($Path).TrimEnd('\')
    if ($full.Length -le 3 -or $full -match '(?i)(^|\\)(wwwroot|inetpub|public_html|htdocs|releases|dataprotection|\.git)(\\|$)' -or $full -match '([. ]\\|[. ]$)') { throw 'Unsafe root path.' }
    $null=Get-KhatoonFixedDrive $full
    if (!(Test-Path -LiteralPath $full -PathType Container)) { throw 'Root must be provisioned first.' }
    Assert-KhatoonPathChain $full
    $checkout=[IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
    if ((Test-KhatoonWithin $PSScriptRoot $full) -or (((Test-Path -LiteralPath (Join-Path $checkout '.git')) -or (Test-Path -LiteralPath (Join-Path $checkout 'Store\Store.csproj'))) -and (Test-KhatoonWithin $checkout $full))) { throw 'Do not store data under application/repository.' }
    if ($Private) { Assert-KhatoonPrivateAcl $full }
    return $full
}
function Assert-KhatoonFixtureRoot([string]$Root) {
    $temp=[IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')
    if (!(Test-KhatoonWithin $temp $Root) -or $Root -notmatch '(?i)\\KhatoonBackupCI_[a-z0-9]{6,32}(\\|$)') { throw 'Fixture must use a dedicated temporary test directory.' }
}
function Assert-KhatoonTarget([string]$SqlInstance,[string]$Database,[switch]$AllowDisposableFixture) {
    if ($AllowDisposableFixture) {
        if ($SqlInstance -cne '(localdb)\MSSQLLocalDB' -or $Database -cnotmatch '^KhatoonEquipmentDb_BackupCI_[a-zA-Z0-9]{6,32}$') { throw 'Disposable mode requires constrained LocalDB and fixture database name.' }
    } else {
        $machine=[regex]::Escape($env:COMPUTERNAME)
        if ($Database -cne 'KhatoonEquipmentDb' -or $SqlInstance -notmatch ('^(?:\.|localhost|'+$machine+')(?:\\[A-Za-z0-9_]{1,32})?$')) { throw 'Production requires the exact Khatoon database and an explicit same-machine SQL instance.' }
    }
}
function New-KhatoonSql([string]$SqlInstance,[string]$Database,[bool]$Fixture) {
    $builder=New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $builder['Data Source']=$SqlInstance
    $builder['Initial Catalog']=$Database
    $builder['Integrated Security']=$true
    $builder['Encrypt']=!$Fixture
    # Production SQL is restricted to this machine and independently checked below.
    # This local transport exception does not modify the storefront's TLS configuration.
    $builder['TrustServerCertificate']=!$Fixture
    $builder['Connect Timeout']=15
    $builder['Pooling']=$false
    $builder['Application Name']='KhatoonBackupVerification'
    # Use the actual CLR ConnectionString getter rather than IDictionary dot adaptation.
    return [System.Data.SqlClient.SqlConnection]::new($builder.get_ConnectionString())
}
function Invoke-KhatoonSql([string]$SqlInstance,[string]$Database,[bool]$Fixture,[string]$Sql,[switch]$NonQuery) {
    $connection=New-KhatoonSql $SqlInstance $Database $Fixture
    $command=$null; $reader=$null
    try {
        $connection.Open()
        $command=$connection.CreateCommand()
        $command.CommandTimeout=7200
        $command.CommandText=$Sql
        if ($NonQuery) { [void]$command.ExecuteNonQuery(); return }
        $reader=$command.ExecuteReader()
        do {
            while($reader.Read()) {
                $values=[ordered]@{}
                for($i=0;$i -lt $reader.FieldCount;$i++) {
                    $v=$reader.GetValue($i)
                    if ($v -is [DBNull]) { $v=$null }
                    $values[$reader.GetName($i)]=$v
                }
                [pscustomobject]$values
            }
        } while($reader.NextResult())
    } finally {
        if($null -ne $reader){$reader.Dispose()}
        if($null -ne $command){$command.Dispose()}
        $connection.Dispose()
    }
}
function ConvertTo-KhatoonLiteral([string]$Text) { "N'"+$Text.Replace("'","''")+"'" }
function ConvertTo-KhatoonIdentifier([string]$Text) { '['+$Text.Replace(']',']]')+']' }
function Get-KhatoonServer([string]$SqlInstance,[bool]$Fixture) {
    $r=@(Invoke-KhatoonSql $SqlInstance 'master' $Fixture "SELECT CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')) AS MachineName, CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')) AS ServerName, CONVERT(int,SERVERPROPERTY('IsLocalDB')) AS IsLocalDB;")
    if ($r.Count -ne 1 -or [string]::IsNullOrWhiteSpace([string]$r[0].MachineName) -or [string]::IsNullOrWhiteSpace([string]$r[0].ServerName) -or !([string]$r[0].MachineName).Equals($env:COMPUTERNAME,[StringComparison]::OrdinalIgnoreCase) -or ([bool]$r[0].IsLocalDB -ne $Fixture)) { throw 'SQL host identity mismatch.' }
    return $r[0]
}
function Assert-KhatoonDatabase([string]$SqlInstance,[string]$Database,[bool]$Fixture) {
    $safe=ConvertTo-KhatoonLiteral $Database
    $r=@(Invoke-KhatoonSql $SqlInstance 'master' $Fixture "SELECT name,state_desc FROM sys.databases WHERE name=$safe;")
    if ($r.Count -ne 1 -or $r[0].name -cne $Database -or $r[0].state_desc -ne 'ONLINE') { throw 'Exact online database not found.' }
}
function Get-KhatoonDatabaseFootprint([string]$SqlInstance,[string]$Database,[bool]$Fixture) {
    # Allocated data/log bytes, not any customer-table content.
    $rows=@(Invoke-KhatoonSql $SqlInstance $Database $Fixture "SELECT SUM(CONVERT(bigint,[size])*8192) AS AllocatedBytes,SUM(CASE WHEN [type] NOT IN (0,1) THEN 1 ELSE 0 END) AS UnsupportedFiles FROM sys.database_files;")
    if($rows.Count -ne 1 -or $null -eq $rows[0].AllocatedBytes -or [decimal]$rows[0].AllocatedBytes -le 0 -or [int]$rows[0].UnsupportedFiles -ne 0){throw 'Unsupported source database file layout.'}
    return [decimal]$rows[0].AllocatedBytes
}
# Only explicit reviewed boundaries; default release/scheduled backups require the full chain.
function Get-KhatoonExpectedHistory([string]$ExpectedCurrentMigration) {
    $last=$script:KhatoonHistory.Count-1
    if($ExpectedCurrentMigration -ne ''){
        $last=-1
        for($i=0;$i -lt $script:KhatoonHistory.Count;$i++){
            if($script:KhatoonHistory[$i] -ceq $ExpectedCurrentMigration){$last=$i;break}
        }
        if(($last+1) -notin @(11,12,13,15,16,17,18,19,20,21,22,23,24,25)){throw 'Expected migration is not an explicitly reviewed boundary.'}
    }
    return @($script:KhatoonHistory[0..$last])
}
function Assert-KhatoonExpectedHistory([string[]]$Actual,[string[]]$Expected) {
    if(($Actual -join '|') -cne ($Expected -join '|')){throw 'History differs from the explicit reviewed migration boundary.'}
}
function Get-KhatoonHistory([string]$SqlInstance,[string]$Database,[bool]$Fixture) {
    $h=@(Invoke-KhatoonSql $SqlInstance $Database $Fixture 'SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;' | ForEach-Object {[string]$_.MigrationId})
    if ($h.Count -lt 11 -or $h.Count -gt $script:KhatoonHistory.Count -or $h.Count -eq 14 -or ($h -join '|') -cne ($script:KhatoonHistory[0..($h.Count-1)] -join '|')) { throw 'Unreviewed or incomplete migration chain.' }
    return $h
}
function Get-KhatoonMediaReferences([string]$SqlInstance,[string]$Database,[bool]$Fixture) {
    # Never filter active/published flags: archived data may still need recovery.
    $rows=@(Invoke-KhatoonSql $SqlInstance $Database $Fixture @'
SELECT 'image' AS Kind,FileReference AS Ref FROM dbo.ProductImages
UNION ALL SELECT 'optionalimage',DerivativeReference FROM dbo.ProductImages WHERE DerivativeReference IS NOT NULL
UNION ALL SELECT 'meta',ImageReference FROM dbo.Categories WHERE ImageReference IS NOT NULL
UNION ALL SELECT 'meta',LogoReference FROM dbo.Brands WHERE LogoReference IS NOT NULL
UNION ALL SELECT 'video',FileReference FROM dbo.ProductVideos
UNION ALL SELECT 'poster',PosterReference FROM dbo.ProductVideos
UNION ALL SELECT 'branding',LogoReference FROM dbo.StoreBranding;
'@)
    $set=[System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($row in $rows) {
        $ref=[string]$row.Ref
        # The one bundled default is code, not a durable mutable media file.
        if ($row.Kind -eq 'branding' -and $ref -ceq '/images/branding/khatoon-logo.webp') { continue }
        switch ($row.Kind) {
            { $_ -in @('image','optionalimage','meta','branding') } {
                if ($ref -cnotmatch '^[a-f0-9]{32}(-thumb)?\.webp$') { throw 'Unrecognized image reference in database.' }
                [void]$set.Add($ref)
                if ($row.Kind -in @('meta','branding') -and $ref -cmatch '^[a-f0-9]{32}\.webp$') { [void]$set.Add($ref.Replace('.webp','-thumb.webp')) }
                break
            }
            'video' { if ($ref -cnotmatch '^[a-f0-9]{32}\.mp4$') { throw 'Unrecognized video reference.' }; [void]$set.Add('videos/'+$ref); break }
            'poster' { if ($ref -cnotmatch '^[a-f0-9]{32}-poster\.png$') { throw 'Unrecognized video poster reference.' }; [void]$set.Add('videos/'+$ref); break }
            default { throw 'Unrecognized durable media kind.' }
        }
    }
    return @($set | Sort-Object)
}
function Assert-KhatoonReference([string]$Reference) {
    if ($Reference -cnotmatch '^(?:[a-f0-9]{32}(?:-thumb)?\.webp|videos/[a-f0-9]{32}(?:\.mp4|-poster\.png))$') { throw 'Unsafe media reference.' }
}
function Get-KhatoonFilePath([string]$Root,[string]$Relative) {
    $Root=[IO.Path]::GetFullPath($Root).TrimEnd('\')
    $candidate=[IO.Path]::GetFullPath((Join-Path $Root ($Relative.Replace('/','\'))))
    if (!(Test-KhatoonWithin $Root $candidate) -or $candidate -eq $Root) { throw 'Unsafe relative file path.' }
    return $candidate
}
function Copy-KhatoonMedia([string]$SourceRoot,[string]$DestinationRoot,[string[]]$References) {
    # Plan capacity from the restored database's immutable refs before copying.
    $required=[decimal]0
    foreach($ref in $References) {
        Assert-KhatoonReference $ref
        $candidate=Get-KhatoonFilePath $SourceRoot $ref
        if(!(Test-Path -LiteralPath $candidate -PathType Leaf)){throw 'Referenced media missing.'}
        Assert-KhatoonPathChain $candidate
        $length=(Get-Item -LiteralPath $candidate).Length
        if($length -le 0){throw 'Referenced media file is empty.'}
        $required += [decimal]$length
    }
    Assert-KhatoonCapacity $DestinationRoot $required
    foreach($ref in $References) {
        Assert-KhatoonReference $ref
        $source=Get-KhatoonFilePath $SourceRoot $ref
        if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Referenced media missing.' }
        Assert-KhatoonPathChain $source
        $dest=Get-KhatoonFilePath $DestinationRoot $ref
        $destParent=Split-Path -Parent $dest
        if (!(Test-Path -LiteralPath $destParent -PathType Container)) { New-Item -ItemType Directory -Path $destParent -ErrorAction Stop | Out-Null }
        Assert-KhatoonPathChain $destParent
        $input=$null; $output=$null; $sha=$null
        try {
            $input=[IO.FileStream]::new($source,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
            if ($input.Length -le 0) { throw 'Referenced media file is empty.' }
            $length=$input.Length
            $sha=[Security.Cryptography.SHA256]::Create()
            $hash=[BitConverter]::ToString($sha.ComputeHash($input)).Replace('-','')
            $input.Position=0
            $output=[IO.FileStream]::new($dest,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
            $input.CopyTo($output)
            $output.Flush($true)
            $output.Dispose(); $output=$null
            if ((Get-Item -LiteralPath $dest).Length -ne $length -or (Get-KhatoonHash $dest) -cne $hash) { throw 'Media hash mismatch.' }
            Assert-KhatoonPrivateAcl $dest
            [pscustomobject]@{Path=('media/'+$ref);Reference=$ref;Sha256=$hash;Length=$length}
        } finally {
            if($null -ne $output){$output.Dispose()}
            if($null -ne $input){$input.Dispose()}
            if($null -ne $sha){$sha.Dispose()}
        }
    }
}
function Get-KhatoonMutex([string]$BackupRoot) {
    $name='Global\KhatoonBackup_'+(Get-KhatoonTextHash ($BackupRoot.ToLowerInvariant()))
    $m=[Threading.Mutex]::new($false,$name)
    $acquired=$false
    try { try {$acquired=$m.WaitOne(0)} catch [Threading.AbandonedMutexException] {$acquired=$true}; if(!$acquired){throw 'Backup or restore verification already active.'}; return $m }
    catch {$m.Dispose(); throw}
}
function Close-KhatoonMutex($Mutex) {
    if ($null -ne $Mutex) { try {$Mutex.ReleaseMutex()} finally {$Mutex.Dispose()} }
}
function Write-KhatoonNewText([string]$Path,[string]$Text) {
    $stream=[IO.FileStream]::new($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try { $bytes=$script:KhatoonFileEncoding.GetBytes($Text); $stream.Write($bytes,0,$bytes.Length); $stream.Flush($true) }
    finally { $stream.Dispose() }
}
function Write-KhatoonStatus([string]$BackupRoot,[string]$AttemptUtc,[string]$Status,[AllowNull()][string]$BundleName,[string]$Stage) {
    $p=Join-Path $BackupRoot 'latest-backup-status.json'
    $tmp=Join-Path $BackupRoot ('status_'+[Guid]::NewGuid().ToString('N')+'.tmp')
    $completed=if($Status -eq 'Running'){$null}else{Get-KhatoonUtc}
    $name=if([string]::IsNullOrWhiteSpace($BundleName)){$null}else{$BundleName}
    $o=[ordered]@{SchemaVersion=1;Status=$Status;AttemptUtc=$AttemptUtc;CompletedUtc=$completed;BundleName=$name;Stage=$Stage}
    Write-KhatoonNewText $tmp ($o | ConvertTo-Json -Compress)
    if(Test-Path -LiteralPath $p){Assert-KhatoonPathChain $p; [IO.File]::Replace($tmp,$p,[NullString]::Value)}
    else {[IO.File]::Move($tmp,$p)}
}
function Test-KhatoonBackupHeader([string]$SqlInstance,[bool]$Fixture,[string]$File,[string]$Database,$Server) {
    $p=ConvertTo-KhatoonLiteral $File
    Invoke-KhatoonSql $SqlInstance 'master' $Fixture ("RESTORE VERIFYONLY FROM DISK="+$p+" WITH FILE=1,CHECKSUM;") -NonQuery
    $h=@(Invoke-KhatoonSql $SqlInstance 'master' $Fixture ("RESTORE HEADERONLY FROM DISK="+$p+";"))
    if($h.Count -ne 1 -or $h[0].DatabaseName -cne $Database -or [int]$h[0].Position -ne 1 -or [int]$h[0].BackupType -ne 1 -or ![bool]$h[0].HasBackupChecksums -or ![bool]$h[0].IsCopyOnly -or !([string]$h[0].MachineName).Equals([string]$Server.MachineName,[StringComparison]::OrdinalIgnoreCase) -or !([string]$h[0].ServerName).Equals([string]$Server.ServerName,[StringComparison]::OrdinalIgnoreCase)) {throw 'Unexpected backup header.'}
}
# Verify and restore exactly one unique copy. Cleanup only the database created here,
# never a caller database or a pre-existing restore database. No WITH REPLACE.
function Invoke-KhatoonRestoredEvidence([string]$SqlInstance,[bool]$Fixture,[string]$BackupRoot,[string]$File,[string]$Database,$Server) {
    $script:KhatoonStage='VerifyOnly'
    Test-KhatoonBackupHeader $SqlInstance $Fixture $File $Database $Server
    $p=ConvertTo-KhatoonLiteral $File
    $list=@(Invoke-KhatoonSql $SqlInstance 'master' $Fixture ("RESTORE FILELISTONLY FROM DISK="+$p+" WITH FILE=1;"))
    if($list.Count -lt 2 -or @($list | Where-Object {$_.Type -notin @('D','L')}).Count -gt 0 -or @($list | Where-Object {$_.Type -eq 'D'}).Count -lt 1 -or @($list | Where-Object {$_.Type -eq 'L'}).Count -lt 1) {throw 'Unsupported restore file layout.'}
    # FILELISTONLY Size is the restore allocation in bytes, unlike compressed backup length.
    $restoreBytes=[decimal]0
    foreach($fileRow in $list){
        if($null -eq $fileRow.Size -or [decimal]$fileRow.Size -le 0){throw 'Invalid restore file capacity evidence.'}
        $restoreBytes += [decimal]$fileRow.Size
    }
    Assert-KhatoonCapacity $BackupRoot $restoreBytes
    $id=[Guid]::NewGuid().ToString('N')
    $verify='KhatoonEquipmentDb_BackupVerify_'+$id
    $scratch=Join-Path $BackupRoot ('verify_'+$id)
    $safe=ConvertTo-KhatoonLiteral $verify
    $q=ConvertTo-KhatoonIdentifier $verify
    $found=@(Invoke-KhatoonSql $SqlInstance 'master' $Fixture "SELECT name FROM sys.databases WHERE name=$safe;")
    if($found.Count -ne 0 -or (Test-Path -LiteralPath $scratch)){throw 'Restore target collision.'}
    New-Item -ItemType Directory -Path $scratch -ErrorAction Stop | Out-Null
    Assert-KhatoonPathChain $scratch; Assert-KhatoonPrivateAcl $scratch
    $moves=@();$expectedPaths=@();$i=0
    foreach($fileRow in $list){
        $i++
        $ext=if($fileRow.Type -eq 'L'){'.ldf'}elseif($i -eq 1){'.mdf'}else{'.ndf'}
        $destination=Join-Path $scratch ('file_'+$i+$ext)
        $expectedPaths+=$destination
        $moves+='MOVE '+(ConvertTo-KhatoonLiteral ([string]$fileRow.LogicalName))+' TO '+(ConvertTo-KhatoonLiteral $destination)
    }
    $script:KhatoonStage='Restore'
    try {
        Invoke-KhatoonSql $SqlInstance 'master' $Fixture ("RESTORE DATABASE "+$q+" FROM DISK="+$p+" WITH FILE=1,CHECKSUM,RECOVERY,"+($moves -join ',')+';') -NonQuery
        Assert-KhatoonDatabase $SqlInstance $verify $Fixture
        $script:KhatoonStage='CheckDb'
        # Reader consumes all resultsets; with NO_INFOMSGS any returned row or SQL error fails closed.
        $check=@(Invoke-KhatoonSql $SqlInstance $verify $Fixture ("DBCC CHECKDB ("+$q+") WITH NO_INFOMSGS,ALL_ERRORMSGS,TABLERESULTS;"))
        if($check.Count -ne 0){throw 'DBCC returned integrity findings.'}
        $script:KhatoonStage='RestoredReferences'
        $history=@(Get-KhatoonHistory $SqlInstance $verify $Fixture)
        $refs=@(Get-KhatoonMediaReferences $SqlInstance $verify $Fixture)
        return [pscustomobject]@{History=$history;References=$refs;VerifyOnly=$true;Restore=$true;CheckDb=$true}
    } finally {
        # Verify unique restore name and all file destinations before deleting this disposable copy.
        if ($verify -cnotmatch '^KhatoonEquipmentDb_BackupVerify_[a-f0-9]{32}$' -or $verify -ieq $Database) {throw 'Refusing restore cleanup.'}
        $owned=@(Invoke-KhatoonSql $SqlInstance 'master' $Fixture "SELECT mf.physical_name FROM sys.master_files mf JOIN sys.databases d ON d.database_id=mf.database_id WHERE d.name=$safe;")
        if($owned.Count -gt 0){
            foreach($f in $owned){if(!($expectedPaths -icontains [IO.Path]::GetFullPath([string]$f.physical_name))){throw 'Restore ownership not proven; no database dropped.'}}
            Invoke-KhatoonSql $SqlInstance 'master' $Fixture ("ALTER DATABASE "+$q+" SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE "+$q+";") -NonQuery
        } else {
            $left=@(Invoke-KhatoonSql $SqlInstance 'master' $Fixture "SELECT name FROM sys.databases WHERE name=$safe;")
            if($left.Count -gt 0){throw 'Restore has no verifiable file ownership; no database dropped.'}
        }
        # Never recursively remove directories; failed SQL artifacts remain for inspection.
        if(@(Get-ChildItem -LiteralPath $scratch -Force).Count -eq 0){[IO.Directory]::Delete($scratch,$false)}
    }
}
function Assert-KhatoonFileEvidence([string]$Root,$Entry,[string]$Relative) {
    if($Entry.Path -cne $Relative -or [string]$Entry.Sha256 -cnotmatch '^[A-F0-9]{64}$' -or [long]$Entry.Length -le 0){throw 'Invalid file evidence.'}
    $file=Get-KhatoonFilePath $Root $Relative
    if(!(Test-Path -LiteralPath $file -PathType Leaf)){throw 'Backup file missing.'}
    Assert-KhatoonPathChain $file; Assert-KhatoonPrivateAcl $file
    if((Get-Item -LiteralPath $file).Length -ne [long]$Entry.Length -or (Get-KhatoonHash $file) -cne $Entry.Sha256){throw 'Backup file hash mismatch.'}
}
function Read-KhatoonManifest([string]$Bundle,[string]$SqlInstance,[string]$Database,$Server) {
    $manifestPath=Join-Path $Bundle 'manifest.json';$completePath=Join-Path $Bundle 'COMPLETE'
    if(!(Test-Path -LiteralPath $manifestPath -PathType Leaf) -or !(Test-Path -LiteralPath $completePath -PathType Leaf)){throw 'Backup is incomplete.'}
    Assert-KhatoonPathChain $manifestPath;Assert-KhatoonPathChain $completePath;Assert-KhatoonPrivateAcl $manifestPath;Assert-KhatoonPrivateAcl $completePath
    if((Get-Item -LiteralPath $manifestPath).Length -gt 100MB -or (Get-Item -LiteralPath $completePath).Length -gt 70){throw 'Invalid manifest size.'}
    $marker=[IO.File]::ReadAllText($completePath).Trim()
    if($marker -cnotmatch '^[A-F0-9]{64}$' -or $marker -cne (Get-KhatoonHash $manifestPath)){throw 'Manifest checksum mismatch.'}
    $m=[IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
    if($m.SchemaVersion -ne 1 -or $m.Status -cne 'Verified' -or $m.Database -cne $Database -or !([string]$m.SqlInstance).Equals($SqlInstance,[StringComparison]::OrdinalIgnoreCase) -or !([string]$m.SqlMachine).Equals([string]$Server.MachineName,[StringComparison]::OrdinalIgnoreCase) -or !([string]$m.ServerIdentity).Equals([string]$Server.ServerName,[StringComparison]::OrdinalIgnoreCase)){throw 'Manifest identity mismatch.'}
    $backupTime=[DateTimeOffset]::ParseExact([string]$m.BackupUtc,'o',[Globalization.CultureInfo]::InvariantCulture)
    $verifiedTime=[DateTimeOffset]::ParseExact([string]$m.VerifiedUtc,'o',[Globalization.CultureInfo]::InvariantCulture)
    if($backupTime.Offset -ne [TimeSpan]::Zero -or $verifiedTime.Offset -ne [TimeSpan]::Zero -or $verifiedTime -lt $backupTime -or $verifiedTime -gt [DateTimeOffset]::UtcNow.AddMinutes(5)){throw 'Invalid manifest timestamps.'}
    if($null -ne $m.ReleaseCommit -and [string]$m.ReleaseCommit -cnotmatch '^[a-f0-9]{40}$'){throw 'Invalid release identifier.'}
    foreach($field in @('VerifyOnly','Restore','CheckDb','MigrationHistory','MediaReferences')){if($m.Verification.$field -isnot [bool] -or !$m.Verification.$field){throw 'Incomplete verification evidence.'}}
    $history=@($m.MigrationHistory)
    if($history.Count -lt 11 -or $history.Count -gt $script:KhatoonHistory.Count -or $history.Count -eq 14 -or ($history -join '|') -cne ($script:KhatoonHistory[0..($history.Count-1)] -join '|')){throw 'Unreviewed manifest history.'}
    Assert-KhatoonFileEvidence $Bundle $m.SqlBackup 'database.bak'
    $expected=[System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($p in @('database.bak','manifest.json','COMPLETE')){[void]$expected.Add($p)}
    $refs=[System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($entry in @($m.MediaFiles)){
        $ref=[string]$entry.Reference;Assert-KhatoonReference $ref
        if(!$refs.Add($ref) -or !$expected.Add('media/'+$ref)){throw 'Duplicate manifest reference.'}
        Assert-KhatoonFileEvidence $Bundle $entry ('media/'+$ref)
    }
    # Walk explicitly; do not recurse through links or accept extra portable files.
    $queue=[System.Collections.Generic.Queue[string]]::new();$queue.Enqueue($Bundle)
    while($queue.Count -gt 0){
        $directory=$queue.Dequeue()
        foreach($item in Get-ChildItem -LiteralPath $directory -Force){
            if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Unexpected bundle link.'}
            Assert-KhatoonPrivateAcl $item.FullName
            if($item.PSIsContainer){
                $rel=$item.FullName.Substring($Bundle.Length+1).Replace('\','/')
                if($rel -cnotin @('media','media/videos')){throw 'Unexpected bundle directory.'}
                $queue.Enqueue($item.FullName)
            } else {
                $rel=$item.FullName.Substring($Bundle.Length+1).Replace('\','/')
                if(!$expected.Remove($rel)){throw 'Unexpected bundle file.'}
            }
        }
    }
    if($expected.Count -ne 0){throw 'Missing bundle evidence.'}
    return $m
}
