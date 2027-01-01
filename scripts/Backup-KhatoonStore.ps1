# Windows-only. Requires SQL service and backup principal access to the private root.
# No credentials, connection strings, user secrets, keys, or configuration copied.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$SqlInstance,
    [Parameter(Mandatory=$true)][string]$Database,
    [Parameter(Mandatory=$true)][string]$BackupRoot,
    [Parameter(Mandatory=$true)][string]$MediaRoot,
    [ValidatePattern('^[a-f0-9]{40}$')][string]$ReleaseCommit,
    [ValidateNotNullOrEmpty()][string]$ExpectedCurrentMigration,
    [switch]$AllowDisposableFixture
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'KhatoonBackup.Common.ps1')
$mutex=$null;$attempt=Get-KhatoonUtc;$statusEnabled=$false;$bundleName=$null;$completed=$false
try {
    $expectedHistory=@(Get-KhatoonExpectedHistory $ExpectedCurrentMigration)
    Assert-KhatoonTarget $SqlInstance $Database -AllowDisposableFixture:$AllowDisposableFixture
    $fixture=[bool]$AllowDisposableFixture
    $BackupRoot=Get-KhatoonRoot $BackupRoot $true
    $MediaRoot=Get-KhatoonRoot $MediaRoot $false
    if((Test-KhatoonWithin $BackupRoot $MediaRoot) -or (Test-KhatoonWithin $MediaRoot $BackupRoot)){throw 'Backup and media roots must not overlap.'}
    if($fixture){Assert-KhatoonFixtureRoot $BackupRoot;Assert-KhatoonFixtureRoot $MediaRoot}
    $mutex=Get-KhatoonMutex $BackupRoot
    $statusEnabled=$true
    $script:KhatoonStage='Validation'
    Write-KhatoonStatus $BackupRoot $attempt 'Running' $null $script:KhatoonStage
    $server=Get-KhatoonServer $SqlInstance $fixture
    Assert-KhatoonDatabase $SqlInstance $Database $fixture
    $liveHistory=@(Get-KhatoonHistory $SqlInstance $Database $fixture)
    Assert-KhatoonExpectedHistory $liveHistory $expectedHistory
    $script:KhatoonStage='Capacity'
    # Before backup, reserve space for allocated DB bytes twice: full backup + disposable restore.
    $allocated=Get-KhatoonDatabaseFootprint $SqlInstance $Database $fixture
    Assert-KhatoonCapacity $BackupRoot ($allocated * 2)
    $id=[Guid]::NewGuid().ToString('N')
    $stamp=[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ',[Globalization.CultureInfo]::InvariantCulture)
    $bundleName=$Database+'_'+$stamp+'_'+$id
    $stage=Join-Path $BackupRoot ($bundleName+'.partial')
    $final=Join-Path $BackupRoot $bundleName
    if((Test-Path -LiteralPath $stage) -or (Test-Path -LiteralPath $final)){throw 'Unique backup destination already exists.'}
    New-Item -ItemType Directory -Path $stage -ErrorAction Stop | Out-Null
    Assert-KhatoonPathChain $stage;Assert-KhatoonPrivateAcl $stage
    $mediaDestination=Join-Path $stage 'media'
    New-Item -ItemType Directory -Path $mediaDestination -ErrorAction Stop | Out-Null
    $file=Join-Path $stage 'database.bak'
    $sql=(ConvertTo-KhatoonIdentifier $Database)
    $disk=(ConvertTo-KhatoonLiteral $file)
    $script:KhatoonStage='Backup'
    $backupUtc=Get-KhatoonUtc
    Invoke-KhatoonSql $SqlInstance 'master' $fixture ("BACKUP DATABASE "+$sql+" TO DISK="+$disk+" WITH COPY_ONLY,CHECKSUM;") -NonQuery
    if(!(Test-Path -LiteralPath $file -PathType Leaf)){throw 'Backup file not written.'}
    Assert-KhatoonPathChain $file;Assert-KhatoonPrivateAcl $file
    if((Get-Item -LiteralPath $file).Length -le 0){throw 'Empty SQL backup.'}
    $evidence=Invoke-KhatoonRestoredEvidence $SqlInstance $fixture $BackupRoot $file $Database $server
    Assert-KhatoonExpectedHistory @($evidence.History) $expectedHistory
    if(($evidence.History -join '|') -cne ($liveHistory -join '|')){throw 'Migration history changed during backup.'}
    $script:KhatoonStage='MediaCopy'
    # Derive durable references only from the restored database, never from a later live query.
    $mediaFiles=@(Copy-KhatoonMedia $MediaRoot $mediaDestination @($evidence.References))
    if((@($mediaFiles | ForEach-Object {$_.Reference}) -join '|') -cne (@($evidence.References) -join '|')){throw 'Incomplete durable media copy.'}
    $sqlBackup=[ordered]@{Path='database.bak';Sha256=(Get-KhatoonHash $file);Length=(Get-Item -LiteralPath $file).Length}
    $tag=if([string]::IsNullOrWhiteSpace($ReleaseCommit)){$null}else{$ReleaseCommit}
    $manifest=[ordered]@{
        SchemaVersion=1;Status='Verified';BackupUtc=$backupUtc;VerifiedUtc=(Get-KhatoonUtc)
        Database=$Database;SqlInstance=$SqlInstance;SqlMachine=[string]$server.MachineName;ServerIdentity=[string]$server.ServerName
        ReleaseCommit=$tag;MigrationHistory=@($evidence.History);SqlBackup=$sqlBackup;MediaFiles=$mediaFiles
        Verification=[ordered]@{VerifyOnly=$true;Restore=$true;CheckDb=$true;MigrationHistory=$true;MediaReferences=$true}
    }
    $script:KhatoonStage='CommitBundle'
    $manifestFile=Join-Path $stage 'manifest.json'
    Write-KhatoonNewText $manifestFile ($manifest | ConvertTo-Json -Depth 8)
    Assert-KhatoonPrivateAcl $manifestFile
    $hash=Get-KhatoonHash $manifestFile
    # Same-volume directory rename, then write a temporary marker and rename it.
    # An interruption before the final marker leaves an incomplete, unusable bundle.
    [IO.Directory]::Move($stage,$final)
    $markerTemp=Join-Path $final 'COMPLETE.tmp'
    Write-KhatoonNewText $markerTemp ($hash+[Environment]::NewLine)
    Assert-KhatoonPrivateAcl $markerTemp
    [IO.File]::Move($markerTemp,(Join-Path $final 'COMPLETE'))
    $completed=$true
    $script:KhatoonStage='Complete'
    try {Write-KhatoonStatus $BackupRoot $attempt 'Verified' $bundleName $script:KhatoonStage}
    catch {Write-Warning 'Verified backup completed; latest status marker could not be updated.'}
    # Success output is just the completed local bundle path, no SQL or private fields.
    Write-Output $final
} catch {
    if($statusEnabled -and !$completed){
        try {Write-KhatoonStatus $BackupRoot $attempt 'Failed' $null $script:KhatoonStage}catch{}
    }
    # The explicitly opted-in ephemeral CI fixture has no private production data.
    if($AllowDisposableFixture -and $env:CI -ceq 'true' -and $env:KHATOON_INTEGRATION_TEST -ceq 'disposable-ci' -and $Database -cmatch '^KhatoonEquipmentDb_BackupCI_[A-Za-z0-9]{6,32} backup failed at stage '+$script:KhatoonStage+'. No incomplete bundle may be treated as verified.') -ErrorAction Continue
    exit 1
} finally {
    Close-KhatoonMutex $mutex
}
 -and $SqlInstance -ceq '(localdb)\MSSQLLocalDB') { Write-Warning ('Disposable CI diagnostic: '+$_.Exception.Message+' at line '+$_.InvocationInfo.ScriptLineNumber) }
    Write-Error ('Khatoon backup failed at stage '+$script:KhatoonStage+'. No incomplete bundle may be treated as verified.') -ErrorAction Continue
    exit 1
} finally {
    Close-KhatoonMutex $mutex
}
