# Windows CI only: actual disposable LocalDB + synthetic archived media. Never runs against a user's DB.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($env:OS -ne 'Windows_NT' -or $env:CI -ne 'true' -or $env:KHATOON_INTEGRATION_TEST -cne 'disposable-ci'){throw 'Only run on explicitly opted-in disposable Windows CI.'}
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'scripts\KhatoonBackup.Common.ps1')
$id=[Guid]::NewGuid().ToString('N')
$db='KhatoonEquipmentDb_BackupCI_'+$id
$server='(localdb)\MSSQLLocalDB'
$root=Join-Path $env:TEMP ('KhatoonBackupCI_'+$id)
$backups=Join-Path $root 'backups'
$media=Join-Path $root 'media'
$backupScript=Join-Path $repo 'scripts\Backup-KhatoonStore.ps1'
$verifyScript=Join-Path $repo 'scripts\Test-KhatoonBackup.ps1'
$fixtureHistory=$script:KhatoonHistory[-1]
$predecessorHistory=$script:KhatoonHistory[10]
$cs="Server=$server;Database=$db;Integrated Security=True;Encrypt=False"
$prior=@{}
foreach($name in @('ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','ConnectionStrings__KhatoonEquipmentDb','Catalog__SeedDemoData','Database__ApplyPendingMigrations','CustomerAuth__Provider')){
    $prior[$name]=[Environment]::GetEnvironmentVariable($name,'Process')
}
function Assert-CI($Condition,[string]$Message){if(!$Condition){throw $Message}}
function Invoke-CIChild([string]$Script,[string[]]$Arguments,[bool]$ExpectSuccess){
    $before=$ErrorActionPreference
    try {
        # Capture diagnostics from disposable fixture script, never live credentials.
        $ErrorActionPreference='Continue'
        $lines=@(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $Script @Arguments 2>&1)
        $code=$LASTEXITCODE
    } finally {$ErrorActionPreference=$before}
    if($ExpectSuccess -and $code -ne 0){$lines | ForEach-Object {Write-Host ([string]$_)};throw 'Expected backup fixture success.'}
    if(!$ExpectSuccess -and $code -eq 0){throw 'Expected backup fixture refusal.'}
    return [pscustomobject]@{Code=$code;Lines=$lines}
}
function Get-CICompleteCount { @((Get-ChildItem -LiteralPath $backups -Directory) | Where-Object {Test-Path -LiteralPath (Join-Path $_.FullName 'COMPLETE') -PathType Leaf}).Count }
function Assert-CIStatus([string]$Status) {
    $s=Get-Content -LiteralPath (Join-Path $backups 'latest-backup-status.json') -Raw | ConvertFrom-Json
    Assert-CI ($s.Status -ceq $Status) 'Latest backup status incorrect.'
    return $s
}
$created=$false
try {
    if(Test-Path -LiteralPath $root){throw 'CI fixture path collision.'}
    New-Item -ItemType Directory -Path $root | Out-Null
    # Provision an actually private ACL, not a bypass for the script's ACL checks.
    $acl=New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true,$false)
    $me=[Security.Principal.WindowsIdentity]::GetCurrent().User
    foreach($sid in @($me,([Security.Principal.SecurityIdentifier]::new('S-1-5-18')),([Security.Principal.SecurityIdentifier]::new('S-1-5-32-544')))){
        $rule=[Security.AccessControl.FileSystemAccessRule]::new($sid,[Security.AccessControl.FileSystemRights]::FullControl,([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit),[Security.AccessControl.PropagationFlags]::None,[Security.AccessControl.AccessControlType]::Allow)
        $acl.AddAccessRule($rule)
    }
    $acl.SetOwner($me)
    Set-Acl -LiteralPath $root -AclObject $acl
    New-Item -ItemType Directory -Path $backups,$media | Out-Null
    # Normalize Windows TEMP aliases before direct fixture helper calls.
    $root=[IO.Path]::GetFullPath($root).TrimEnd('\')
    $backups=Get-KhatoonRoot $backups $true
    $media=Get-KhatoonRoot $media $false
    New-Item -ItemType Directory -Path (Join-Path $media 'videos') | Out-Null
    Assert-KhatoonTarget $server $db -AllowDisposableFixture
    $present=@(Invoke-KhatoonSql $server 'master' $true ("SELECT name FROM sys.databases WHERE name="+(ConvertTo-KhatoonLiteral $db)+";"))
    Assert-CI ($present.Count -eq 0) 'Fixture database already exists.'
    $created=$true
    $env:ASPNETCORE_ENVIRONMENT='Production'
    $env:DOTNET_ENVIRONMENT='Production'
    $env:ConnectionStrings__KhatoonEquipmentDb=$cs
    $env:Catalog__SeedDemoData='false'
    $env:Database__ApplyPendingMigrations='false'
    $env:CustomerAuth__Provider='Disabled'
    Push-Location $repo
    try { & dotnet.exe ef database update $predecessorHistory --project Store --startup-project Store --connection $cs; if($LASTEXITCODE -ne 0){throw 'Disposable migration failed.'} }
    finally {Pop-Location}
    $predecessor=@(Get-KhatoonHistory $server $db $true)
    Assert-CI (($predecessor -join '|') -ceq ($script:KhatoonHistory[0..10] -join '|')) 'Predecessor fixture history differs.'
    $seedSql=@'
INSERT dbo.Categories (Slug,DisplayName,ImageReference,SortOrder,CreatedUtc,ModifiedUtc,IsActive,IsArchived) VALUES ('backup-fixture','CI archived category','aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.webp',1,SYSUTCDATETIME(),SYSUTCDATETIME(),0,1);
INSERT dbo.Brands (Slug,Name,LogoReference,CreatedUtc,ModifiedUtc,IsActive,IsArchived) VALUES ('backup-fixture','CI archived brand','bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb.webp',SYSUTCDATETIME(),SYSUTCDATETIME(),0,1);
DECLARE @brand bigint=SCOPE_IDENTITY();
INSERT dbo.Products (BrandId,Slug,PersianName,IsPublished,CreatedUtc,ModifiedUtc,IsActive,IsArchived) VALUES (@brand,'backup-fixture','CI archived product',0,SYSUTCDATETIME(),SYSUTCDATETIME(),0,1);
DECLARE @prod bigint=SCOPE_IDENTITY();
INSERT dbo.ProductImages (ProductId,FileReference,DerivativeReference,DisplayOrder,IsFeatured,CreatedUtc,ModifiedUtc,IsActive,IsArchived) VALUES (@prod,'cccccccccccccccccccccccccccccccc.webp','cccccccccccccccccccccccccccccccc-thumb.webp',0,1,SYSUTCDATETIME(),SYSUTCDATETIME(),0,1);
INSERT dbo.ProductVideos (ProductId,FileReference,PosterReference,Title,DisplayOrder,DurationSeconds,PixelWidth,PixelHeight,SizeBytes,CreatedUtc,ModifiedUtc,IsActive,IsArchived) VALUES (@prod,'dddddddddddddddddddddddddddddddd.mp4','dddddddddddddddddddddddddddddddd-poster.png','CI archived video',0,1,100,100,32,SYSUTCDATETIME(),SYSUTCDATETIME(),0,1);
UPDATE dbo.StoreBranding SET LogoReference='eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee.webp',ModifiedUtc=SYSUTCDATETIME() WHERE Id=1;
'@
    Invoke-KhatoonSql $server $db $true $seedSql -NonQuery
    $expected=@(
      'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.webp','aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-thumb.webp',
      'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb.webp','bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb-thumb.webp',
      'cccccccccccccccccccccccccccccccc.webp','cccccccccccccccccccccccccccccccc-thumb.webp',
      'videos/dddddddddddddddddddddddddddddddd.mp4','videos/dddddddddddddddddddddddddddddddd-poster.png',
      'eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee.webp','eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee-thumb.webp'
    ) | Sort-Object
    foreach($ref in $expected){[IO.File]::WriteAllBytes((Get-KhatoonFilePath $media $ref),[Text.Encoding]::UTF8.GetBytes('synthetic file '+$ref))}
    Assert-CI ((@(Get-KhatoonMediaReferences $server $db $true) -join '|') -ceq ($expected -join '|')) 'Archive references not complete.'
    $before=@(Invoke-KhatoonSql $server $db $true "SELECT COUNT_BIG(*) AS N FROM dbo.Products;")[0].N
    $backupArgs=@('-SqlInstance',$server,'-Database',$db,'-BackupRoot',$backups,'-MediaRoot',$media,'-AllowDisposableFixture','-ReleaseCommit',('a'*40))
    # Default/latest, wrong explicit and unreviewed transitional histories are refused.
    $null=Invoke-CIChild $backupScript $backupArgs $false
    $null=Invoke-CIChild $backupScript ($backupArgs+@('-ExpectedCurrentMigration',$script:KhatoonHistory[11])) $false
    $null=Invoke-CIChild $backupScript ($backupArgs+@('-ExpectedCurrentMigration',$script:KhatoonHistory[13])) $false
    $null=Invoke-CIChild $backupScript ($backupArgs+@('-ExpectedCurrentMigration','UnknownMigration')) $false
    Assert-CI ((Get-CICompleteCount) -eq 0) 'Wrong prefix produced a verified backup.'
    $old=Invoke-CIChild $backupScript ($backupArgs+@('-ExpectedCurrentMigration',$predecessorHistory)) $true
    $oldBundle=[string]($old.Lines | Where-Object {$_ -is [string] -and (Test-Path -LiteralPath $_ -PathType Container)} | Select-Object -Last 1)
    Assert-CI (![string]::IsNullOrWhiteSpace($oldBundle)) 'Predecessor bundle missing.'
    $oldManifest=Get-Content -LiteralPath (Join-Path $oldBundle 'manifest.json') -Raw | ConvertFrom-Json
    Assert-CI ((@($oldManifest.MigrationHistory) -join '|') -ceq ($predecessor -join '|')) 'Predecessor manifest mismatch.'
    Assert-CI ((@($oldManifest.MediaFiles | ForEach-Object {$_.Reference} | Sort-Object) -join '|') -ceq ($expected -join '|')) 'Predecessor bundle omitted media.'
    $oldVerifyArgs=@('-SqlInstance',$server,'-Database',$db,'-BackupRoot',$backups,'-BundlePath',$oldBundle,'-AllowDisposableFixture')
    $null=Invoke-CIChild $verifyScript $oldVerifyArgs $false
    $null=Invoke-CIChild $verifyScript ($oldVerifyArgs+@('-ExpectedCurrentMigration',$script:KhatoonHistory[11])) $false
    $null=Invoke-CIChild $verifyScript ($oldVerifyArgs+@('-ExpectedCurrentMigration',$predecessorHistory)) $true
    Assert-KhatoonExpectedHistory @(Get-KhatoonHistory $server $db $true) $predecessor
    Assert-CI (@(Invoke-KhatoonSql $server $db $true "SELECT COUNT_BIG(*) AS N FROM dbo.Products;")[0].N -eq $before) 'Predecessor source data changed.'
    Write-Host 'PASS: predecessor 11 migration backup and new independently verified restore with real durable media; explicit wrong/default/unknown boundaries refused.'
    # Advance only our disposable fixture, never downgrade or mutate an existing production DB.
    Push-Location $repo
    try { & dotnet.exe ef database update $fixtureHistory --project Store --startup-project Store --connection $cs; if($LASTEXITCODE -ne 0){throw 'Disposable latest migration failed.'} }
    finally {Pop-Location}
    $hist=@(Get-KhatoonHistory $server $db $true)
    Assert-KhatoonExpectedHistory $hist $script:KhatoonHistory
    Assert-CI ((@(Get-KhatoonMediaReferences $server $db $true) -join '|') -ceq ($expected -join '|')) 'Fixture upgrade changed durable references.'
    $null=Invoke-CIChild $verifyScript ($oldVerifyArgs+@('-ExpectedCurrentMigration',$predecessorHistory)) $true
    $null=Invoke-CIChild $backupScript ($backupArgs+@('-ExpectedCurrentMigration',$predecessorHistory)) $false
    $success=Invoke-CIChild $backupScript $backupArgs $true
    $bundle=[string]($success.Lines | Where-Object {$_ -is [string] -and (Test-Path -LiteralPath $_ -PathType Container)} | Select-Object -Last 1)
    Assert-CI (![string]::IsNullOrWhiteSpace($bundle)) 'Backup success bundle missing.'
    $manifestPath=Join-Path $bundle 'manifest.json'
    $manifest=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    Assert-CI ($manifest.Status -ceq 'Verified' -and $manifest.ReleaseCommit -ceq ('a'*40) -and (@($manifest.MigrationHistory) -join '|') -ceq ($hist -join '|')) 'Backup manifest metadata mismatch.'
    Assert-CI ((@($manifest.MediaFiles | ForEach-Object {$_.Reference} | Sort-Object) -join '|') -ceq ($expected -join '|')) 'Manifest omitted archived/logo/video media.'
    Assert-CI ((Get-Content -LiteralPath (Join-Path $bundle 'COMPLETE') -Raw).Trim() -ceq (Get-KhatoonHash $manifestPath)) 'Completion marker mismatch.'
    $status=Assert-CIStatus 'Verified'
    Assert-CI ($status.BundleName -ceq (Split-Path -Leaf $bundle)) 'Status did not identify completed bundle.'
    $verifyArgs=@('-SqlInstance',$server,'-Database',$db,'-BackupRoot',$backups,'-BundlePath',$bundle,'-AllowDisposableFixture')
    $null=Invoke-CIChild $verifyScript $verifyArgs $true
    Write-Host 'PASS: actual COPY_ONLY checksum backup, fresh restore CHECKDB, exact history and all 10 archived/active durable image, video and logo references.'

    # Hash tampering of a copied media file and exact manifest bytes fails closed.
    $copied=Get-KhatoonFilePath $bundle ('media/'+$expected[0])
    $bytes=[IO.File]::ReadAllBytes($copied);[IO.File]::AppendAllText($copied,'tampered')
    $null=Invoke-CIChild $verifyScript $verifyArgs $false
    [IO.File]::WriteAllBytes($copied,$bytes)
    $bytes=[IO.File]::ReadAllBytes($manifestPath);[IO.File]::AppendAllText($manifestPath,' ')
    $null=Invoke-CIChild $verifyScript $verifyArgs $false
    [IO.File]::WriteAllBytes($manifestPath,$bytes)
    $complete=Join-Path $bundle 'COMPLETE'
    $markerBytes=[IO.File]::ReadAllBytes($complete);[IO.File]::Delete($complete)
    $null=Invoke-CIChild $verifyScript $verifyArgs $false
    [IO.File]::WriteAllBytes($complete,$markerBytes)
    $null=Invoke-CIChild $verifyScript $verifyArgs $true
    Write-Host 'PASS: tampered media, manifest and missing completion rejected; restored original fixture bundle verifies again.'

    # Invalid target/path refused before SQL work, and held mutex blocks concurrent backups.
    $badArgs=@('-SqlInstance',$server,'-Database','KhatoonEquipmentDb','-BackupRoot',$backups,'-MediaRoot',$media,'-AllowDisposableFixture')
    $null=Invoke-CIChild $backupScript $badArgs $false
    $badArgs=@('-SqlInstance',$server,'-Database',$db,'-BackupRoot',$backups,'-MediaRoot',$backups,'-AllowDisposableFixture')
    $null=Invoke-CIChild $backupScript $badArgs $false
    $badArgs=@('-SqlInstance',$server,'-Database',$db,'-BackupRoot','relative-path','-MediaRoot',$media,'-AllowDisposableFixture')
    $null=Invoke-CIChild $backupScript $badArgs $false
    # An otherwise private fixture folder must still not be a release/keyring path.
    $releaseRoot=Join-Path $root 'Releases'
    $keyringRoot=Join-Path $root 'DataProtection'
    New-Item -ItemType Directory -Path $releaseRoot,$keyringRoot | Out-Null
    $badArgs=@('-SqlInstance',$server,'-Database',$db,'-BackupRoot',$releaseRoot,'-MediaRoot',$media,'-AllowDisposableFixture')
    $null=Invoke-CIChild $backupScript $badArgs $false
    $badArgs=@('-SqlInstance',$server,'-Database',$db,'-BackupRoot',$backups,'-MediaRoot',$keyringRoot,'-AllowDisposableFixture')
    $null=Invoke-CIChild $backupScript $badArgs $false
    $badArgs=@('-SqlInstance',$server,'-Database',$db,'-BackupRoot','\\localhost\C$','-MediaRoot',$media,'-AllowDisposableFixture')
    $null=Invoke-CIChild $backupScript $badArgs $false
    $capacityRefused=$false
    try { Assert-KhatoonCapacity $backups ([decimal]::MaxValue / 2) } catch { $capacityRefused=$true }
    Assert-CI $capacityRefused 'Unrealistic insufficient capacity estimate should be rejected.'
    $count=Get-CICompleteCount
    $held=Get-KhatoonMutex $backups
    try {$null=Invoke-CIChild $backupScript $backupArgs $false;$null=Assert-CIStatus 'Verified'}
    finally {Close-KhatoonMutex $held}
    Assert-CI ((Get-CICompleteCount) -eq $count) 'Concurrent attempt produced a completion marker.'
    Write-Host 'PASS: production target, invalid/overlapping/release/keyring/UNC paths, insufficient capacity and concurrent mutex refused without altering successful backup status.'

    # Source missing after capture must never create a verified bundle.
    $missing=Get-KhatoonFilePath $media 'videos/dddddddddddddddddddddddddddddddd-poster.png'
    $bytes=[IO.File]::ReadAllBytes($missing);[IO.File]::Delete($missing)
    try {$null=Invoke-CIChild $backupScript $backupArgs $false}
    finally {[IO.File]::WriteAllBytes($missing,$bytes)}
    Assert-CI ((Get-CICompleteCount) -eq $count) 'Missing reference produced a COMPLETE marker.'
    $failed=Assert-CIStatus 'Failed'
    Assert-CI ($failed.Stage -eq 'MediaCopy' -and $null -eq $failed.BundleName) 'Failure status incorrectly advertised a valid bundle.'
    $null=Invoke-CIChild $verifyScript $verifyArgs $true
    $afterProducts=@(Invoke-KhatoonSql $server $db $true "SELECT COUNT_BIG(*) AS N FROM dbo.Products;")[0].N
    Assert-CI ($afterProducts -eq $before) 'Live disposable product data changed.'
    $liveHist=@(Get-KhatoonHistory $server $db $true)
    Assert-CI (($liveHist -join '|') -ceq ($hist -join '|')) 'Live disposable history changed.'
    $left=@(Invoke-KhatoonSql $server 'master' $true "SELECT name FROM sys.databases WHERE name LIKE 'KhatoonEquipmentDb[_]BackupVerify[_]%';")
    Assert-CI ($left.Count -eq 0) 'Temporary restored database cleanup failed.'
    Write-Host 'PASS: missing referenced archived media failed closed, no complete marker, previous backup remains verifiable, source DB and history unchanged; no restore DB left.'
} finally {
    # Only the freshly named CI database is removed, never a production/default database.
    if($created -and $db -cmatch '^KhatoonEquipmentDb_BackupCI_[a-f0-9]{32}$'){
        $q=ConvertTo-KhatoonIdentifier $db;$literal=ConvertTo-KhatoonLiteral $db
        Invoke-KhatoonSql $server 'master' $true ("IF DB_ID("+$literal+") IS NOT NULL BEGIN ALTER DATABASE "+$q+" SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE "+$q+"; END;") -NonQuery
    }
    foreach($name in $prior.Keys){[Environment]::SetEnvironmentVariable($name,$prior[$name],'Process')}
    # CI fixture files are left in this unique temp directory for runner disposal.
}
