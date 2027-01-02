# Disposable guard tests only. Never imports WebAdministration, contacts SQL,
# launches Store, touches C:\Khatoon or calls production IIS.
$ErrorActionPreference='Stop'
if($env:KHATOON_INTEGRATION_TEST -cne 'disposable-ci'){throw 'Disposable CI guard tests only.'}
. (Join-Path $PSScriptRoot 'KhatoonProductionReleaseSafety.ps1')
Add-Type -AssemblyName System.IO.Compression -ErrorAction Stop
$root=Join-Path ([IO.Path]::GetTempPath()) ('KhatoonReleaseGuards_'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $root
$commit='0123456789abcdef0123456789abcdef01234567'
$history=@($script:KhatoonExpectedHistory)
function Reject([string]$Label,[scriptblock]$Action) {
    $rejected=$false
    try{& $Action}catch{
        if(-not $_.Exception.Message.StartsWith('Khatoon safety: ',[StringComparison]::Ordinal)){throw}
        $rejected=$true
    }
    if(-not $rejected){throw "Expected guarded refusal: $Label"}
}
function WriteUtf8([string]$Path,[string]$Text) {
    [IO.File]::WriteAllText($Path,$Text,[Text.UTF8Encoding]::new($false))
}
function MockZip([string]$Name,[string]$Extra,[int]$Attributes=0,[switch]$WrongMarker,[switch]$OmitHistory) {
    $zip=Join-Path $root ($Name+'.zip')
    $stream=[IO.File]::Open($zip,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{
        $a=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
        try{
            $files=[ordered]@{
                'BUILD_COMMIT.txt'=$(if($WrongMarker){'ffffffffffffffffffffffffffffffffffffffff'}else{$commit})
                'app/Store.dll'='synthetic fixture only'
                'app/Store.deps.json'='{}'
                'app/Store.runtimeconfig.json'='{}'
                'app/web.config'='<configuration/>'
                'app/appsettings.json'='{}'
                'app/wwwroot/theme.css'='/* synthetic fixture only */'
            }
            if(-not $OmitHistory){$files['MIGRATION_HISTORY.txt']=$history -join [char]10}
            foreach($key in $files.Keys){
                $e=$a.CreateEntry($key)
                $w=[IO.StreamWriter]::new($e.Open(),[Text.UTF8Encoding]::new($false))
                try{$w.Write([string]$files[$key])}finally{$w.Dispose()}
            }
            if($Extra){
                $e=$a.CreateEntry($Extra)
                if($Attributes){$e.ExternalAttributes=$Attributes}
                $w=[IO.StreamWriter]::new($e.Open(),[Text.UTF8Encoding]::new($false))
                try{$w.Write('synthetic unsafe fixture')}finally{$w.Dispose()}
            }
        }finally{$a.Dispose()}
    }finally{$stream.Dispose()}
    return $zip
}
try{
    # Synthetic object shapes only: never query or stop actual IIS in CI.
    if((Get-KhatoonPoolWorkerCount ([pscustomobject]@{WorkerProcesses=@()})) -ne 0){throw 'Expected zero readable workers.'}
    if((Get-KhatoonPoolWorkerCount ([pscustomobject]@{WorkerProcesses=@(1,2)})) -ne 2){throw 'Expected two readable workers.'}
    Reject 'null worker collection' { $null=Get-KhatoonPoolWorkerCount ([pscustomobject]@{WorkerProcesses=$null}) }
    Reject 'invalid worker count' { $null=Get-KhatoonPoolWorkerCount ([pscustomobject]@{WorkerProcesses=[pscustomobject]@{Count='0'}}) }
    $unreadable=[pscustomobject]@{}
    $unreadable | Add-Member -MemberType ScriptProperty -Name WorkerProcesses -Value {throw 'fixture unavailable'}
    Reject 'unreadable IIS worker collection' { $null=Get-KhatoonPoolWorkerCount $unreadable }
    if(-not (Test-KhatoonStoppedState ([pscustomobject]@{Site='Stopped';Pool='Stopped';Workers=0}))){throw 'Expected stopped and zero workers.'}
    if(Test-KhatoonStoppedState ([pscustomobject]@{Site='Stopped';Pool='Stopped';Workers=1})){throw 'Stopped state with outstanding worker must not be accepted.'}
    if(Test-KhatoonStoppedState ([pscustomobject]@{Site='Started';Pool='Stopped';Workers=0})){throw 'Both states must be stopped.'}
    Reject 'stopped state with missing worker evidence' { $null=Test-KhatoonStoppedState ([pscustomobject]@{Site='Stopped';Pool='Stopped'}) }
    Reject 'stopped state with invalid worker evidence' { $null=Test-KhatoonStoppedState ([pscustomobject]@{Site='Stopped';Pool='Stopped';Workers=-1}) }
    Write-Host 'PASS: IIS stop guard requires both stopped states and a readable actual zero worker count; unavailable/nonzero evidence cannot authorize a switch or restart.'
    # Mock the documented Microsoft.Web.Administration API chain without IIS.
    $section=[pscustomobject]@{Entries=@(@{name='ApplicationInitializationModule'})}
    $section | Add-Member ScriptMethod GetCollection {return ,$this.Entries}
    $config=[pscustomobject]@{Section=$section}
    $config | Add-Member ScriptMethod GetSection {param($path) if($path -cne 'system.webServer/globalModules'){throw 'wrong section'};return $this.Section}
    $manager=[pscustomobject]@{Config=$config}
    $manager | Add-Member ScriptMethod GetApplicationHostConfiguration {return $this.Config}
    $pool=[pscustomobject]@{StartMode='AlwaysRunning'}
    $application=[pscustomobject]@{PreloadEnabled=$true}
    if(-not (Test-KhatoonWarmStartup $manager $pool $application)){throw 'Expected warm startup with installed native module.'}
    $section.Entries=@(@{name='OtherModule'})
    if(Test-KhatoonWarmStartup $manager $pool $application){throw 'Missing module was accepted.'}
    $section.Entries=@(@{name='ApplicationInitializationModule'})
    $application.PreloadEnabled=$false
    if(Test-KhatoonWarmStartup $manager $pool $application){throw 'Missing preload was accepted.'}
    $application.PreloadEnabled=$true
    $pool.StartMode='OnDemand'
    if(Test-KhatoonWarmStartup $manager $pool $application){throw 'OnDemand pool was accepted.'}
    $pool.StartMode='AlwaysRunning'
    $unreadable=[pscustomobject]@{}
    $unreadable | Add-Member ScriptMethod GetApplicationHostConfiguration {throw 'fixture unavailable'}
    if(Test-KhatoonWarmStartup $unreadable $pool $application){throw 'Unreadable server config was accepted.'}
    Write-Host 'PASS: warm-start native module, preload and pool mode verified; missing or unreadable configuration fails closed.'
    if(-not (Test-KhatoonSqlSourceMatch 'lpc:.\SQLEXPRESS' '.\SQLEXPRESS')){throw 'Expected exact local shared-memory equivalent.'}
    if(-not (Test-KhatoonSqlSourceMatch '.\SQLEXPRESS' '.\SQLEXPRESS')){throw 'Expected exact data source.'}
    foreach($bad in @('lpc:remote\SQLEXPRESS','lpc:localhost\SQLEXPRESS','lpc:.\Other','tcp:.\SQLEXPRESS','lpc:.\SQLEXPRESS,1433')){
        if(Test-KhatoonSqlSourceMatch $bad '.\SQLEXPRESS'){throw 'Unexpected SQL alias accepted.'}
    }
    Write-Host 'PASS: preserve exact shared-memory SQL source; only explicit same local named-instance prefix equivalent.'
    # Synthetic archived settings: both historical and new selector are accepted
    # exclusively under the same disabled-package gates; no arbitrary provider.
    $appFixture=Join-Path $root 'app-settings-fixture'
    $null=New-Item -ItemType Directory -Path $appFixture
    $appSettings=@{Storefront=@{IndexingEnabled=$false;CanonicalOrigin=''};CustomerAuth=@{Provider='Disabled'};Orders=@{EnableRehearsal=$false};Catalog=@{SeedDemoData=$false}
        Payments=@{EnableNewCheckout=$false;EnableReconciliation=$false;ActivationConfirmed=$false;CallbackLoggingReviewed=$false;Provider='Zibal';Zibal=@{Mode='Disabled'};Zarinpal=@{Mode='Disabled'}}}
    function Write-AppFixture { WriteUtf8 (Join-Path $appFixture 'appsettings.json') ($appSettings|ConvertTo-Json -Depth 8) }
    Write-AppFixture; Assert-KhatoonAppSettings $appFixture
    $appSettings.Payments.Provider='Zarinpal';Write-AppFixture;Assert-KhatoonAppSettings $appFixture
    $appSettings.Payments.Provider='Other';Write-AppFixture;Reject 'unknown provider' {Assert-KhatoonAppSettings $appFixture}
    $appSettings.Payments.Provider='Zibal';$appSettings.Payments.EnableNewCheckout=$true;Write-AppFixture;Reject 'active checkout in artifact' {Assert-KhatoonAppSettings $appFixture}
    $appSettings.Payments.EnableNewCheckout=$false;$appSettings.Payments.Zibal.Mode='Live';Write-AppFixture;Reject 'live provider mode in artifact' {Assert-KhatoonAppSettings $appFixture}
    $appSettings.Payments.Zibal.Mode='Disabled';$appSettings.Payments.Zibal.Merchants=@{};Write-AppFixture;Reject 'merchant binding in artifact' {Assert-KhatoonAppSettings $appFixture}
    Write-Host 'PASS: new disabled Zibal selector and historical disabled Zarinpal selector; live gates, live mode, unknown selectors and embedded merchant configuration rejected.'
    # Synthetic payment config only: no production credentials, IIS or SQL.
    function ToMockPool($Map) {
        return @($Map.GetEnumerator() | ForEach-Object {@{name=[string]$_.Key;value=[string]$_.Value}})
    }
    $fakeMerchant='synthetic_zibal_merchant_only'
    $sha=[Security.Cryptography.SHA256]::Create()
    try{$hash=$sha.ComputeHash([Text.Encoding]::UTF8.GetBytes('Khatoon.Zibal.Live.Merchant.v1|'+$fakeMerchant))}
    finally{$sha.Dispose()}
    $version=([Guid]::new([byte[]]$hash[0..15])).ToString('D')
    $merchantName='Payments__Zibal__Merchants__'+$version+'__MerchantId'
    $payment=@{
        'Payments__EnableNewCheckout'='false';'Payments__EnableReconciliation'='true'
        'Payments__ActivationConfirmed'='true';'Payments__CallbackLoggingReviewed'='true'
        'Payments__PublicCheckoutApproved'='false';'Payments__Provider'='Zibal'
        'Payments__Zarinpal__Mode'='Disabled';'Payments__Zibal__Mode'='Live'
        'Payments__Zibal__CallbackOrigin'='https://ariadamkhatoon.com'
        'Payments__Zibal__CurrentVersion'=$version
        'Payments__Integrity__SigningKey'=[Convert]::ToBase64String([byte[]](1..32))
        'Payments__Integrity__ApprovedPricingDigest'=('A'*64)
        'Payments__Pilot__CustomerId'='1';'Payments__Pilot__VariantId'='10'
        'Payments__Pilot__DeliveryMethodId'='1'
        'Payments__Pilot__ProductSlug'='khatoon-payment-test-'+('a'*32)
    }
    $payment[$merchantName]=$fakeMerchant
    $poolFixture=@(ToMockPool $payment)
    $snapshot=Get-KhatoonProtectedZibalSnapshot $poolFixture @{}
    if($snapshot.Version -cne $version -or [string]::IsNullOrWhiteSpace($snapshot.Fingerprint)){throw 'Expected synthetic reconciliation configuration.'}
    $defaultPayment=@{'Payments__EnableNewCheckout'='false';'Payments__EnableReconciliation'='false';'Payments__ActivationConfirmed'='false'
        'Payments__CallbackLoggingReviewed'='false';'Payments__Zarinpal__Mode'='Disabled';'Payments__Zibal__Mode'='Disabled';'Payments__Provider'='Zarinpal'}
    Assert-KhatoonInactivePaymentSettings (ToMockPool $defaultPayment)
    Reject 'legacy default still refuses active protected payments' { Assert-KhatoonInactivePaymentSettings $poolFixture }
    foreach($change in @(
        @{Key='Payments__EnableNewCheckout';Value='true'},
        @{Key='Payments__EnableReconciliation';Value='false'},
        @{Key='Payments__PublicCheckoutApproved';Value='true'},
        @{Key='Payments__Zarinpal__Mode';Value='Live'},
        @{Key='Payments__CallbackLoggingReviewed';Value='false'},
        @{Key='Payments__Pilot__CustomerId';Value='0'},
        @{Key='Payments__Integrity__SigningKey';Value=[Convert]::ToBase64String([byte[]]::new(32))},
        @{Key=$merchantName;Value='synthetic_other_merchant_never_used'})){
        $bad=$payment.Clone();$bad[$change.Key]=$change.Value
        Reject 'unsafe reconciliation configuration' {$null=Get-KhatoonProtectedZibalSnapshot (ToMockPool $bad) @{}}
    }
    $bad=$payment.Clone();$bad.Remove('Payments__PublicCheckoutApproved')
    Reject 'missing explicit public-checkout gate' {$null=Get-KhatoonProtectedZibalSnapshot (ToMockPool $bad) @{}}
    $bad=$payment.Clone();$bad['Payments__Unexpected']='false'
    Reject 'unreviewed configuration key' {$null=Get-KhatoonProtectedZibalSnapshot (ToMockPool $bad) @{}}
    Reject 'duplicate payment setting' {$null=Get-KhatoonProtectedZibalSnapshot ($poolFixture+@(@{name='payments__enablenewcheckout';value='false'})) @{}}
    Reject 'machine payment override' {$null=Get-KhatoonProtectedZibalSnapshot $poolFixture @{'Payments__EnableNewCheckout'='false'}}
    Reject 'prefixed machine payment override' {$null=Get-KhatoonProtectedZibalSnapshot $poolFixture @{'DOTNET_Payments:EnableNewCheckout'='false'}}
    $poolCfg=[pscustomobject]@{Entries=$poolFixture}
    $poolCfg | Add-Member ScriptMethod GetCollection {return ,$this.Entries}
    $mockPool=[pscustomobject]@{Config=$poolCfg}
    $mockPool | Add-Member ScriptMethod GetChildElement {param($key) if($key -cne 'environmentVariables'){throw 'wrong mock collection'};return $this.Config}
    $mockSite=[pscustomobject]@{LogFile=[pscustomobject]@{LogExtFileFlags='Date, Time, UriStem'};TraceFailedRequestsLogging=[pscustomobject]@{Enabled=$false}}
    $reviewed=Get-KhatoonReviewedZibalSnapshot $mockPool $mockSite
    Assert-KhatoonZibalSnapshotUnchanged $reviewed (Get-KhatoonReviewedZibalSnapshot $mockPool $mockSite)
    $mockSite.LogFile.LogExtFileFlags='Date, Time, UriStem, UriQuery'
    Reject 'callback query logging' {$null=Get-KhatoonReviewedZibalSnapshot $mockPool $mockSite}
    $mockSite.LogFile.LogExtFileFlags='Date, Time, UriStem, Referer'
    Reject 'reference logging' {$null=Get-KhatoonReviewedZibalSnapshot $mockPool $mockSite}
    $mockSite.LogFile.LogExtFileFlags='Date, Time, UriStem'
    $mockSite.TraceFailedRequestsLogging.Enabled=$true
    Reject 'failed request tracing' {$null=Get-KhatoonReviewedZibalSnapshot $mockPool $mockSite}
    $mockSite.TraceFailedRequestsLogging.Enabled=$false
    $changed=$payment.Clone()
    $changed['Payments__Integrity__SigningKey']=[Convert]::ToBase64String([byte[]](2..33))
    $poolCfg.Entries=@(ToMockPool $changed)
    $rotated=Get-KhatoonReviewedZibalSnapshot $mockPool $mockSite
    Reject 'protected signing key changed in staging' {Assert-KhatoonZibalSnapshotUnchanged $reviewed $rotated}
    $poolCfg.Entries=$poolFixture
    $original=[pscustomobject]@{PaymentSnapshot=$reviewed;SqlIdentity=[pscustomobject]@{LiveAttemptCount=[long]1}}
    $observed=[pscustomobject]@{PaymentSnapshot=$reviewed;SqlIdentity=[pscustomobject]@{LiveAttemptCount=[long]1}}
    Assert-KhatoonReconciliationStateUnchanged $original $observed
    $observed.SqlIdentity.LiveAttemptCount=[long]2
    Reject 'new live attempt during maintenance' {Assert-KhatoonReconciliationStateUnchanged $original $observed}
    Write-Host 'PASS: explicit private Zibal reconciliation-only configuration and immutable configuration fingerprint; default denial, initiation/public gate, merchant binding, key changes, logging, duplicates, unknown settings and machine overrides guarded.'
    $valid=MockZip 'valid' ''
    $opened=Open-KhatoonVerifiedArchive $valid (Get-KhatoonHash $valid) $commit
    try{Assert-KhatoonHistory $opened.History $history}finally{$opened.Archive.Dispose();$opened.Stream.Dispose()}
    Reject 'wrong independent SHA' { $null=Open-KhatoonVerifiedArchive $valid ('0'*64) $commit }
    Reject 'wrong commit' { $null=Open-KhatoonVerifiedArchive $valid (Get-KhatoonHash $valid) ('f'*40) }
    $wrong=MockZip 'wrong-marker' '' -WrongMarker
    Reject 'wrong internal marker' { $null=Open-KhatoonVerifiedArchive $wrong (Get-KhatoonHash $wrong) $commit }
    $missing=MockZip 'missing-history' '' -OmitHistory
    Reject 'missing migration marker' { $null=Open-KhatoonVerifiedArchive $missing (Get-KhatoonHash $missing) $commit }
    $badPaths=@('../other','app/../outside','/absolute','C:/outside','app/file:stream','app/file.','app/CON.txt','app/STORE.dll','app/media/private.webp','app/private.pfx','app/appsettings.Production.json','app/secrets.json')
    for($i=0;$i -lt $badPaths.Count;$i++){
        $bad=MockZip ('bad'+$i) $badPaths[$i]
        Reject 'ZIP path/case/secret rejection' { $null=Open-KhatoonVerifiedArchive $bad (Get-KhatoonHash $bad) $commit }
    }
    $link=MockZip 'link' 'app/linked-file' -1610612736
    Reject 'symlink archive entry' { $null=Open-KhatoonVerifiedArchive $link (Get-KhatoonHash $link) $commit }
    Reject 'unsorted history' { $null=Read-KhatoonHistoryText (($history[1],$history[0])+@($history[2..($history.Count-1)]) -join [char]10) }
    Reject 'duplicate history' { $null=Read-KhatoonHistoryText (($history+@($history[-1])) -join [char]10) }
    Reject 'mismatched history' { Assert-KhatoonHistory @($history[0..($history.Count-2)]) $history }

    $bundle=Join-Path $root 'MockVerifiedBundle'
    $null=New-Item -ItemType Directory -Path (Join-Path $bundle 'media') -Force
    $backupPath=Join-Path $bundle 'database.bak'
    $mediaPath=Join-Path $bundle 'media/demo.webp'
    WriteUtf8 $backupPath 'synthetic hash fixture; not a database'
    WriteUtf8 $mediaPath 'synthetic media fixture'
    $m=[ordered]@{
        SchemaVersion=1;Status='Verified';BackupUtc=[DateTime]::UtcNow.AddMinutes(-2).ToString('o')
        VerifiedUtc=[DateTime]::UtcNow.AddMinutes(-1).ToString('o');Database='KhatoonEquipmentDb'
        SqlInstance='localhost';SqlMachine='CI';ServerIdentity='CI\TEST';MigrationHistory=$history
        ReleaseCommit=$commit
        SqlBackup=[ordered]@{Path='database.bak';Sha256=(Get-KhatoonHash $backupPath);Length=(Get-Item -LiteralPath $backupPath).Length}
        MediaFiles=@([ordered]@{Path='media/demo.webp';Reference='demo.webp';Sha256=(Get-KhatoonHash $mediaPath);Length=(Get-Item -LiteralPath $mediaPath).Length})
        Verification=[ordered]@{VerifyOnly=$true;Restore=$true;CheckDb=$true;MigrationHistory=$true;MediaReferences=$true}
    }
    $id=[pscustomobject]@{Machine='CI';Server='CI\TEST'}
    function SaveMockManifest {
        $manifest=Join-Path $bundle 'manifest.json'
        WriteUtf8 $manifest ($m | ConvertTo-Json -Depth 8)
        WriteUtf8 (Join-Path $bundle 'COMPLETE') (Get-KhatoonHash $manifest)
    }
    SaveMockManifest
    Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24
    Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 1 -MinimumBackupUtc ([DateTimeOffset]::UtcNow.AddMinutes(-3))
    Reject 'backup older than existing payment evidence' {Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 1 -MinimumBackupUtc ([DateTimeOffset]::UtcNow.AddMinutes(-1))}
    Reject 'backup assigned to another commit' { Assert-KhatoonBackup $bundle ('f'*40) 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    Reject 'backup assigned to another SQL identity' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' ([pscustomobject]@{Machine='OTHER';Server='OTHER\TEST'}) $history 24 }
    WriteUtf8 $mediaPath 'tampered synthetic bytes'
    Reject 'backup media tampering' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    WriteUtf8 $mediaPath 'synthetic media fixture'
    $m.Verification.CheckDb=$false;SaveMockManifest
    Reject 'incomplete restored-copy verification' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    $m.Verification.CheckDb=$true
    $m.BackupUtc=[DateTime]::UtcNow.AddDays(-2).ToString('o');SaveMockManifest
    Reject 'stale backup' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    $m.BackupUtc=[DateTime]::UtcNow.AddMinutes(-2).ToString('o');SaveMockManifest
    WriteUtf8 (Join-Path $bundle 'COMPLETE') ('0'*64)
    Reject 'invalid backup completion marker' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    # New schema upgrade guards are pure, and never invoke production IIS or SQL.
    . (Join-Path $PSScriptRoot 'KhatoonSchemaUpgrade24.Common.ps1')
    $schema25History=@($script:KhatoonExpectedHistory)
    $script:KhatoonExpectedHistory=@($schema25History[0..23])
    $historical24=@($script:KhatoonExpectedHistory)
    $prior23=@($historical24[0..22])
    $known23='C:\Khatoon\Releases\6cf38122a25742ad7dcc475611a4fcef1437b222\app'
    Assert-KhatoonSchema24Boundary $prior23 $historical24 $known23
    Reject 'schema upgrade refuses non-23 predecessor' {Assert-KhatoonSchema24Boundary @($prior23[0..21]) $historical24 $known23}
    Reject 'schema upgrade refuses target differing from exact 24' {Assert-KhatoonSchema24Boundary $prior23 $prior23 $known23}
    Reject 'schema upgrade refuses unreviewed prior path' {Assert-KhatoonSchema24Boundary $prior23 $historical24 'C:\Khatoon\Releases\unknown\app'}
    Assert-KhatoonSchema24Approval $false $false ''
    Assert-KhatoonSchema24Approval $true $true 'MIGRATE-23-TO-24'
    Reject 'schema apply refuses unacknowledged incompatible old binaries' {Assert-KhatoonSchema24Approval $true $false 'MIGRATE-23-TO-24'}
    Reject 'schema apply refuses missing confirmation after rehearsal' {Assert-KhatoonSchema24Approval $true $true ''}
    $shapeBefore=[pscustomobject]@{Counts=@{'[dbo].[Products]'=9;'[dbo].[PaymentAttempts]'=1};References=@('demo.webp');MinimumDefaultsVerified=$false}
    $shapeAfter=[pscustomobject]@{Counts=@{'[dbo].[Products]'=9;'[dbo].[PaymentAttempts]'=1};References=@('demo.webp');MinimumDefaultsVerified=$true}
    Assert-KhatoonSchema24Shape $shapeBefore $shapeAfter
    $shapeAfter.Counts['[dbo].[PaymentAttempts]']=0
    Reject 'schema upgrade refuses lost payment rows' {Assert-KhatoonSchema24Shape $shapeBefore $shapeAfter}
    $shapeAfter.Counts['[dbo].[PaymentAttempts]']=1;$shapeAfter.References=@()
    Reject 'schema upgrade refuses lost media references' {Assert-KhatoonSchema24Shape $shapeBefore $shapeAfter}
    $shapeAfter.References=@('demo.webp');$shapeAfter.MinimumDefaultsVerified=$false
    Reject 'schema upgrade refuses missing minimum-order defaults' {Assert-KhatoonSchema24Shape $shapeBefore $shapeAfter}
    if(-not (Test-KhatoonSchema24MayRestartPrior $false $true $true $true $true $true)){throw 'Pre-SQL recovery should be allowed with all proofs.'}
    if(Test-KhatoonSchema24MayRestartPrior $true $true $true $true $true $true){throw 'Old binary must never restart after SQL attempt.'}
    if(Test-KhatoonSchema24MayRestartPrior $false $true $false $true $true $true){throw 'Recovery must refuse nonzero or unknown workers.'}
    if(Test-KhatoonSchema24MayRestartPrior $false $true $true $true $true $false){throw 'Recovery must refuse changed protected config.'}
    $tokens=$null;$errors=$null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Deploy-KhatoonSchemaUpgrade24.ps1'),[ref]$tokens,[ref]$errors)
    if($errors.Count -ne 0){throw 'Schema upgrade wrapper parser failed.'}
    Write-Host 'PASS: exact 23-to-24 boundary, reviewed prior paths, explicit no-compatible-rollback approval, preserved counts/media/defaults and fail-closed post-SQL recovery.'
    $script:KhatoonExpectedHistory=$schema25History
    . (Join-Path $PSScriptRoot 'KhatoonSchemaUpgrade25.Common.ps1')
    $knownCommit='a'*40;$known24='C:\Khatoon\Releases\'+$knownCommit+'\app'
    Assert-KhatoonSchema25Boundary $historical24 $schema25History $known24 $knownCommit
    Reject '25 refuses wrong predecessor' {Assert-KhatoonSchema25Boundary $prior23 $schema25History $known24 $knownCommit}
    Reject '25 refuses wrong candidate chain' {Assert-KhatoonSchema25Boundary $historical24 $historical24 $known24 $knownCommit}
    Reject '25 refuses prior path and commit mismatch' {Assert-KhatoonSchema25Boundary $historical24 $schema25History $known24 ('b'*40)}
    Assert-KhatoonSchema25Approval $false $false ''
    Assert-KhatoonSchema25Approval $true $true 'MIGRATE-24-TO-25'
    Reject '25 refuses missing interactive acknowledgement' {Assert-KhatoonSchema25Approval $true $true ''}
    $before25=[pscustomobject]@{ Counts=@{'[dbo].[Products]'=9;'[dbo].[PaymentAttempts]'=1};References=@('demo.webp');MinimumPolicyHash=('a'*64);StockSchemaVerified=$false }
    $after25=[pscustomobject]@{ Counts=@{'[dbo].[Products]'=9;'[dbo].[PaymentAttempts]'=1;'[dbo].[StockPurchaseReceipts]'=0;'[dbo].[StockPurchaseReceiptLines]'=0};References=@('demo.webp');MinimumPolicyHash=('a'*64);StockSchemaVerified=$true }
    Assert-KhatoonSchema25Shape $before25 $after25
    $after25.Counts['[dbo].[StockPurchaseReceipts]']=1
    Reject '25 refuses backfilled receipts' {Assert-KhatoonSchema25Shape $before25 $after25}
    $after25.Counts['[dbo].[StockPurchaseReceipts]']=0;$after25.MinimumPolicyHash='b'*64
    Reject '25 refuses changed existing minimum policy' {Assert-KhatoonSchema25Shape $before25 $after25}
    if(Test-KhatoonSchema25MayRestartPrior $true $true $true $true $true $true){throw 'Old binary must never restart after SQL attempt.'}
    if(-not (Test-KhatoonSchema25MayRestartPrior $false $true $true $true $true $true)){throw 'Pre-SQL recovery requires all proofs.'}
    $tokens=$null;$errors=$null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Deploy-KhatoonSchemaUpgrade25.ps1'),[ref]$tokens,[ref]$errors)
    if($errors.Count -ne 0){throw 'Schema25 upgrade wrapper parser failed.'}
    Write-Host 'PASS: exact 24-to-25 boundary, independent prior commit, no old binary after an SQL attempt, immutable prior rows/media/policy and empty receipt shape.'
    # PS 5.1 Get-Content decorates strings with provider metadata. Exercise the
    # actual evidence writer and compatibility reader on a disposable release.
    $evidenceRoot=Join-Path $root 'EvidenceFixture'
    $oldKhatoonRoot=$script:KhatoonRoot
    try {
        $script:KhatoonRoot=$evidenceRoot
        foreach($fixtureHistory in @(@{Rows=$historical24;Count=24},@{Rows=$schema25History;Count=25})){
            $count=$fixtureHistory.Count
            $fixtureCommit=if($count -eq 24){'c'*40}else{'d'*40}
            $fixtureRelease=Join-Path (Join-Path $evidenceRoot 'Releases') $fixtureCommit
            $fixtureApp=Join-Path $fixtureRelease 'app'
            $null=New-Item -ItemType Directory -Path $fixtureApp -Force
            foreach($f in @('Store.dll','Store.deps.json','Store.runtimeconfig.json','web.config','appsettings.json')){
                WriteUtf8 (Join-Path $fixtureApp $f) ('synthetic '+$f)
            }
            WriteUtf8 (Join-Path $fixtureRelease 'BUILD_COMMIT.txt') $fixtureCommit
            WriteUtf8 (Join-Path $fixtureRelease 'MIGRATION_HISTORY.txt') ($fixtureHistory.Rows -join [char]10)
            $decorated=@(Get-Content -LiteralPath (Join-Path $fixtureRelease 'MIGRATION_HISTORY.txt'))
            if($decorated.Count -ne $count){throw 'Wrong disposable history fixture length.'}
            $decorated[0]=Add-Member -InputObject $decorated[0] -MemberType NoteProperty -Name SyntheticLargeMetadata -Value ('x'*100000) -PassThru
            if($count -eq 25){
                $old=@{MigrationHistory=@($decorated[0])}|ConvertTo-Json -Depth 6
                if([Text.Encoding]::UTF8.GetByteCount($old) -le 65536){throw 'Expected legacy serializer to retain extended metadata.'}
            }
            Write-KhatoonReleaseEvidence $fixtureRelease $fixtureCommit $decorated ('A'*64) '123456'
            $marker=Join-Path $fixtureRelease 'DEPLOYMENT-VERIFIED.json'
            $size=(Get-Item -LiteralPath $marker).Length
            if($size -gt 65536 -or $size -lt 100){throw 'Corrected marker size invalid.'}
            $parsed=Get-Content -LiteralPath $marker -Raw -Encoding UTF8|ConvertFrom-Json
            if(@($parsed.MigrationHistory).Count -ne $count -or @($parsed.MigrationHistory|Where-Object {$_ -isnot [string]}).Count -ne 0){throw 'Marker history nonprimitive.'}
            if(!(Test-KhatoonPreviousCompatibility $fixtureApp $fixtureHistory.Rows)){throw 'Actual compatibility helper rejected corrected marker.'}
            Add-Content -LiteralPath (Join-Path $fixtureApp 'Store.dll') -Value 'tampered'
            if(Test-KhatoonPreviousCompatibility $fixtureApp $fixtureHistory.Rows){throw 'Tampered file accepted.'}
            Write-Host ('PASS: decorated '+$count+'-migration compact evidence ('+$size+' bytes), corrupt executable rejected.')
        }
    }finally{$script:KhatoonRoot=$oldKhatoonRoot}
    Write-Host 'PASS: disposable application ZIP/CI digest/history, unsafe ZIP members, matching fresh backup completion/identity/history, missing verification, stale backup and tampered media guards. No IIS, SQL, provider or production filesystem touched.'
}finally{
    if((Split-Path -Leaf $root) -match '^KhatoonReleaseGuards_[0-9a-f]{32}$' -and (Test-Path -LiteralPath $root)){
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
