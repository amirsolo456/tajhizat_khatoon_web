# Independently verify a completed bundle and recover a disposable, uniquely named SQL copy.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$SqlInstance,
    [Parameter(Mandatory=$true)][string]$Database,
    [Parameter(Mandatory=$true)][string]$BackupRoot,
    [Parameter(Mandatory=$true)][string]$BundlePath,
    [ValidateNotNullOrEmpty()][string]$ExpectedCurrentMigration,
    [switch]$AllowDisposableFixture
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'KhatoonBackup.Common.ps1')
$mutex=$null
try {
    $expectedHistory=@(Get-KhatoonExpectedHistory $ExpectedCurrentMigration)
    Assert-KhatoonTarget $SqlInstance $Database -AllowDisposableFixture:$AllowDisposableFixture
    $fixture=[bool]$AllowDisposableFixture
    $BackupRoot=Get-KhatoonRoot $BackupRoot $true
    $bundle=Get-KhatoonRoot $BundlePath $true
    if($fixture){Assert-KhatoonFixtureRoot $BackupRoot;Assert-KhatoonFixtureRoot $bundle}
    if(!([IO.Path]::GetDirectoryName($bundle)).Equals($BackupRoot,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path -Leaf $bundle) -cnotmatch ('^'+[regex]::Escape($Database)+'_\d{8}T\d{6}Z_[a-f0-9]{32}$')){throw 'Bundle must be a complete named direct child of the specified private root.'}
    $mutex=Get-KhatoonMutex $BackupRoot
    $server=Get-KhatoonServer $SqlInstance $fixture
    $script:KhatoonStage='Manifest'
    $m=Read-KhatoonManifest $bundle $SqlInstance $Database $server
    Assert-KhatoonExpectedHistory @($m.MigrationHistory) $expectedHistory
    $file=Join-Path $bundle 'database.bak'
    # No live production database is opened or restored over; only master and the unique restored copy.
    $evidence=Invoke-KhatoonRestoredEvidence $SqlInstance $fixture $BackupRoot $file $Database $server
    Assert-KhatoonExpectedHistory @($evidence.History) $expectedHistory
    $script:KhatoonStage='RestoredReferences'
    if((@($evidence.History) -join '|') -cne (@($m.MigrationHistory) -join '|')){throw 'Restored history differs from manifest.'}
    $actual=@($evidence.References | Sort-Object)
    $manifestRefs=@($m.MediaFiles | ForEach-Object {[string]$_.Reference} | Sort-Object)
    if(($actual -join '|') -cne ($manifestRefs -join '|')){throw 'Restored references differ from manifest.'}
    # Keep verification read-only; repeat checksum verification after the restore.
    $null=Read-KhatoonManifest $bundle $SqlInstance $Database $server
    Write-Output 'PASS: completed backup, checksums, restored migration history, CHECKDB and all durable references verified.'
} catch {
    # The explicitly opted-in ephemeral CI fixture has no private production data.
    if($AllowDisposableFixture -and $env:CI -ceq 'true' -and $env:KHATOON_INTEGRATION_TEST -ceq 'disposable-ci' -and $Database -cmatch '^KhatoonEquipmentDb_BackupCI_[A-Za-z0-9]{6,32} backup verification failed at stage '+$script:KhatoonStage+'. No bundle or live database was modified.') -ErrorAction Continue
    exit 1
} finally { Close-KhatoonMutex $mutex }
 -and $SqlInstance -ceq '(localdb)\MSSQLLocalDB') { Write-Warning ('Disposable CI diagnostic: '+$_.Exception.Message+' at line '+$_.InvocationInfo.ScriptLineNumber) }
    Write-Error ('Khatoon backup verification failed at stage '+$script:KhatoonStage+'. No bundle or live database was modified.') -ErrorAction Continue
    exit 1
} finally { Close-KhatoonMutex $mutex }
