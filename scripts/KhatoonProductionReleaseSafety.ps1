# Production release guard helpers. Dot-sourcing defines functions only.
# No service, IIS, SQL, file or network changes occur here without an explicit caller.
Set-StrictMode -Version 2.0
$script:KhatoonRoot = 'C:\Khatoon'
$script:KhatoonPool = 'KhatoonStore'
$script:KhatoonKeyRing = 'C:\Khatoon\DataProtection\Production'
$script:KhatoonCanonical = 'https://ariadamkhatoon.com'
$script:KhatoonExpectedHistory = @(
    '202603010001_InitialCatalog','202603240001_AddAdminIdentity','20261230124917_ReconcileCatalogSchema',
    '20261230181300_AddProductVideos','20261230190500_AddCustomerPhoneAuth','20261230203500_AddShoppingCart',
    '20261231113000_AddCustomerAddresses','20261231120000_AddOrderReservations','20261231123500_AddOrderStatusHistory',
    '20261231132000_AddStoreBranding','20261231174500_AddStoreSocialLinks','20270101010000_AddCustomerDisplayName',
    '20270101020000_AddProductReviews','20270101030000_AddPaymentAttempts','20270101040000_AddPaymentApplicationEvidence',
    '20270101050000_AddDeliveryMethods','20270101060000_AddOrderDeliverySnapshots','20270101070000_AddLivePaymentReviewEvidence',
    '20270101100000_AddPublicInformationPages','20270101110000_AddPaymentInquiryEvidence',
    '20270101120000_AddOrderFulfillmentEvents'
)
function Stop-KhatoonSafety([string]$Message) { throw [InvalidOperationException]::new("Khatoon safety: $Message") }
function Get-KhatoonSafeError($Record) {
    $message=[string]$Record.Exception.Message
    if($message.StartsWith('Khatoon safety: ',[StringComparison]::Ordinal)){return $message}
    return 'Khatoon safety: operation failed; inspect protected local diagnostics. No secret values are printed.'
}
function Assert-KhatoonAdmin {
    $p=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if(-not $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){Stop-KhatoonSafety 'Elevated Windows administrator PowerShell required.'}
}
function Get-KhatoonFullPath([string]$Path) {
    if([string]::IsNullOrWhiteSpace($Path) -or $Path -notmatch '^[A-Za-z]:\\' -or
       $Path -match '(^|\\)\.\.?($|\\)' -or $Path.Substring(2).Contains(':') -or $Path.Contains('/')){
        Stop-KhatoonSafety 'Use an explicit absolute local drive path with no traversal, device path or alternate data stream.'
    }
    try{$full=[IO.Path]::GetFullPath($Path)}catch{Stop-KhatoonSafety 'Invalid local path.'}
    if($full.Length -gt 3){$full=$full.TrimEnd('\')}
    return $full
}
function Test-KhatoonUnder([string]$Child,[string]$Parent) {
    $c=Get-KhatoonFullPath $Child;$p=(Get-KhatoonFullPath $Parent).TrimEnd('\')
    return $c.StartsWith($p+'\',[StringComparison]::OrdinalIgnoreCase)
}
function Test-KhatoonSamePath([string]$A,[string]$B) {
    return [string]::Equals((Get-KhatoonFullPath $A),(Get-KhatoonFullPath $B),[StringComparison]::OrdinalIgnoreCase)
}
function Assert-KhatoonOrdinaryPath([string]$Path,[switch]$Leaf,[switch]$AllowMissing) {
    $full=Get-KhatoonFullPath $Path
    if(-not (Test-Path -LiteralPath $full)){
        if(-not $AllowMissing){Stop-KhatoonSafety 'Required local file or directory is missing.'}
    }elseif($Leaf -and -not (Test-Path -LiteralPath $full -PathType Leaf)){Stop-KhatoonSafety 'Expected an ordinary file.'}
    elseif(-not $Leaf -and -not (Test-Path -LiteralPath $full -PathType Container)){Stop-KhatoonSafety 'Expected an ordinary directory.'}
    $cursor=$full
    while($cursor){
        if(Test-Path -LiteralPath $cursor){
            $item=Get-Item -LiteralPath $cursor -Force -ErrorAction Stop
            if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){Stop-KhatoonSafety 'Reparse points and linked paths are unsupported.'}
        }
        $parent=[IO.Path]::GetDirectoryName($cursor)
        if([string]::IsNullOrEmpty($parent) -or $parent -eq $cursor){break}
        $cursor=$parent
    }
    return $full
}
function Assert-KhatoonSeparate([string]$A,[string]$B) {
    if((Test-KhatoonSamePath $A $B) -or (Test-KhatoonUnder $A $B) -or (Test-KhatoonUnder $B $A)){
        Stop-KhatoonSafety 'Release, active application, persistent media/keyring and backup paths must not overlap.'
    }
}
function Assert-KhatoonSha([string]$Sha,[int]$Length=64) {
    if($Sha.Length -ne $Length -or $Sha -notmatch '^[0-9A-Fa-f]+$'){Stop-KhatoonSafety 'Expected a full hexadecimal digest or commit identifier.'}
}
function Get-KhatoonHash([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256 -ErrorAction Stop).Hash.ToUpperInvariant() }
function Assert-KhatoonHistory($Actual,$Expected=$script:KhatoonExpectedHistory) {
    $rows=@($Actual);$want=@($Expected)
    if($rows.Count -ne $want.Count){Stop-KhatoonSafety 'Migration history differs from the exact reviewed release history; no automatic migration.'}
    for($i=0;$i -lt $want.Count;$i++){if([string]$rows[$i] -cne [string]$want[$i]){Stop-KhatoonSafety 'Migration history differs from the exact reviewed release history; no automatic migration.'}}
}
function Assert-KhatoonRelativeEntry([string]$Name) {
    if([string]::IsNullOrWhiteSpace($Name) -or $Name.Length -gt 240 -or $Name.Contains('\') -or $Name.StartsWith('/') -or
       $Name -match '[:<>|"*?]' -or $Name -match '[\x00-\x1f]'){
        Stop-KhatoonSafety 'Unsafe ZIP or manifest relative path.'
    }
    $parts=$Name.TrimEnd('/').Split('/')
    foreach($part in $parts){
        if([string]::IsNullOrEmpty($part) -or $part -in @('.','..') -or $part.EndsWith('.',[StringComparison]::Ordinal) -or
           $part.EndsWith(' ',[StringComparison]::Ordinal) -or $part -match '^(?i:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)'){
            Stop-KhatoonSafety 'Unsafe ZIP or manifest relative path.'
        }
    }
}
function Convert-KhatoonRelativePath([string]$Root,[string]$Name) {
    Assert-KhatoonRelativeEntry $Name
    $candidate=Get-KhatoonFullPath (Join-Path $Root ($Name.TrimEnd('/').Replace('/','\')))
    if(-not (Test-KhatoonUnder $candidate $Root)){Stop-KhatoonSafety 'File is outside the authorized bundle.'}
    return $candidate
}
function Assert-KhatoonContainsOnlySafeArchive($Archive,[string]$Commit) {
    Assert-KhatoonSha $Commit 40
    $seen=[Collections.Generic.Dictionary[string,bool]]::new([StringComparer]::OrdinalIgnoreCase)
    [long]$total=0
    if($Archive.Entries.Count -lt 3 -or $Archive.Entries.Count -gt 20000){Stop-KhatoonSafety 'Unexpected application ZIP entry count.'}
    foreach($entry in $Archive.Entries){
        $name=$entry.FullName
        Assert-KhatoonRelativeEntry $name
        $dir=$name.EndsWith('/')
        $relative=$name.TrimEnd('/')
        if($relative -cnotin @('BUILD_COMMIT.txt','MIGRATION_HISTORY.txt','DEPLOY_FIRST.md','RELIABILITY.md','app') -and -not $relative.StartsWith('app/',[StringComparison]::Ordinal)){
            Stop-KhatoonSafety 'Unexpected application ZIP top-level entry.'
        }
        if($relative -ceq 'app' -and -not $dir){Stop-KhatoonSafety 'Application ZIP root must be a directory.'}
        if($seen.ContainsKey($relative)){Stop-KhatoonSafety 'Duplicate or case-colliding ZIP entry.'}
        $seen.Add($relative,$dir)
        $attributes=[uint32](([int64]$entry.ExternalAttributes) -band [long]4294967295)
        if(($attributes -band 0x400) -ne 0 -or (($attributes -shr 16) -band 0xF000) -eq 0xA000){
            Stop-KhatoonSafety 'Linked or reparse ZIP entry is not allowed.'
        }
        if($entry.Length -gt 268435456 -or $entry.Length -lt 0){Stop-KhatoonSafety 'Unexpectedly large ZIP member.'}
        $total += $entry.Length
        if($total -gt 1073741824){Stop-KhatoonSafety 'Application ZIP exceeds the bounded extraction size.'}
        if(-not $dir){
            $leaf=($relative -split '/')[-1]
            if($leaf -match '(?i)\.(bak|mdf|ldf|pfx|pem|key|user)$' -or $leaf -match '^(?i:secrets\.json|launchsettings\.json|appsettings\..+\.json|app_offline\.htm)$' -or
               $relative -match '^(?i:app/(?:media|CatalogMedia|DataProtection|logs|backup|backups)(?:/|$))'){
                Stop-KhatoonSafety 'ZIP contains mutable data, secrets, or unexpected environment-specific configuration.'
            }
        }
    }
    foreach($key in $seen.Keys){
        $parent=$key
        while(($slash=$parent.LastIndexOf('/')) -ge 0){
            $parent=$parent.Substring(0,$slash)
            if($seen.ContainsKey($parent) -and -not $seen[$parent]){Stop-KhatoonSafety 'ZIP path crosses a file entry.'}
        }
    }
    foreach($required in @('BUILD_COMMIT.txt','MIGRATION_HISTORY.txt','app/Store.dll','app/Store.runtimeconfig.json','app/Store.deps.json','app/web.config','app/appsettings.json','app/wwwroot/theme.css')){
        if(-not $seen.ContainsKey($required) -or $seen[$required]){Stop-KhatoonSafety 'Application ZIP missing a required release member.'}
    }
    # Metadata is tiny and does not contain application/customer data.
    $marker=$Archive.GetEntry('BUILD_COMMIT.txt')
    if($null -eq $marker -or $marker.Length -gt 128){Stop-KhatoonSafety 'Missing exact build commit marker.'}
    $reader=[IO.StreamReader]::new($marker.Open(),[Text.Encoding]::UTF8,$true,1024,$false)
    try{$build=$reader.ReadToEnd().Trim()}finally{$reader.Dispose()}
    if($build.ToLowerInvariant() -cne $Commit.ToLowerInvariant()){Stop-KhatoonSafety 'Build commit marker does not match the independently verified CI commit.'}
}

function Read-KhatoonHistoryText([string]$Text) {
    $rows=@($Text -split '\r?\n' | Where-Object { $_ -ne '' })
    if($rows.Count -lt 11 -or $rows.Count -gt 1000){Stop-KhatoonSafety 'Unexpected CI migration marker length.'}
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $prev=''
    foreach($row in $rows){
        if($row -notmatch '^[0-9]{12,14}_[A-Za-z0-9_]+$' -or -not $seen.Add($row) -or
           ($prev -ne '' -and [string]::CompareOrdinal($prev,$row) -ge 0)){Stop-KhatoonSafety 'CI migration marker is not a unique sorted migration chain.'}
        $prev=$row
    }
    # Reconciliation/initial catalog predecessor is immutable; the remainder is
    # supplied by the independently verified CI package, not guessed on the server.
    Assert-KhatoonHistory @($rows[0..10]) @($script:KhatoonExpectedHistory[0..10])
    return $rows
}
function Open-KhatoonVerifiedArchive([string]$ZipPath,[string]$Sha256,[string]$Commit) {
    Assert-KhatoonSha $Sha256;Assert-KhatoonSha $Commit 40
    $zip=Assert-KhatoonOrdinaryPath $ZipPath -Leaf
    Add-Type -AssemblyName System.IO.Compression -ErrorAction Stop
    $stream=[IO.File]::Open($zip,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try{
        $hasher=[Security.Cryptography.SHA256]::Create()
        try{$hash=[BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-','')}finally{$hasher.Dispose()}
        if($hash -cne $Sha256.ToUpperInvariant()){Stop-KhatoonSafety 'Application archive SHA-256 does not match independently verified CI digest.'}
        $stream.Position=0
        $archive=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Read,$true)
        try{
            Assert-KhatoonContainsOnlySafeArchive $archive $Commit
            $historyEntry=$archive.GetEntry('MIGRATION_HISTORY.txt')
            if($null -eq $historyEntry -or $historyEntry.Length -gt 65536){Stop-KhatoonSafety 'Missing or oversized migration history marker.'}
            $reader=[IO.StreamReader]::new($historyEntry.Open(),[Text.Encoding]::UTF8,$true,1024,$false)
            try{$history=@(Read-KhatoonHistoryText ($reader.ReadToEnd()))}finally{$reader.Dispose()}
            return [pscustomobject]@{Stream=$stream;Archive=$archive;History=$history}
        }catch{$archive.Dispose();throw}
    }catch{$stream.Dispose();throw}
}
function Read-KhatoonBoundedJson([string]$Path,[long]$Maximum=8388608) {
    $file=Assert-KhatoonOrdinaryPath $Path -Leaf
    if((Get-Item -LiteralPath $file).Length -gt $Maximum){Stop-KhatoonSafety 'JSON verification metadata exceeds the configured bound.'}
    try{return Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json -ErrorAction Stop}catch{Stop-KhatoonSafety 'Invalid verification JSON.'}
}
function Get-KhatoonUtc([string]$Value) {
    $date=[DateTimeOffset]::MinValue
    if($Value -notmatch '(Z|\+00:00)$' -or -not [DateTimeOffset]::TryParse($Value,[Globalization.CultureInfo]::InvariantCulture,[Globalization.DateTimeStyles]::None,[ref]$date) -or $date.Offset -ne [TimeSpan]::Zero){
        Stop-KhatoonSafety 'Backup UTC timestamp is invalid.'
    }
    return $date
}
function Assert-KhatoonFileEvidence([string]$Root,$Entry,[string]$ExpectedPath) {
    if([string]$Entry.Path -cne $ExpectedPath){Stop-KhatoonSafety 'Backup manifest contains an unexpected file path.'}
    $full=Assert-KhatoonOrdinaryPath (Convert-KhatoonRelativePath $Root $ExpectedPath) -Leaf
    Assert-KhatoonSha ([string]$Entry.Sha256)
    $length=[long]$Entry.Length
    if($length -lt 0 -or (Get-Item -LiteralPath $full).Length -ne $length -or (Get-KhatoonHash $full) -cne ([string]$Entry.Sha256).ToUpperInvariant()){
        Stop-KhatoonSafety 'Backup file digest or length differs from verified manifest.'
    }
}
function Assert-KhatoonBackup([string]$BundlePath,[string]$Commit,[string]$SqlInstance,[string]$Database,$SqlIdentity,$History,[int]$MaximumAgeHours=24) {
    $root=Assert-KhatoonOrdinaryPath $BundlePath
    if((Split-Path -Leaf $root) -match '(?i)\.partial$'){Stop-KhatoonSafety 'Partial backup bundles are not accepted.'}
    $marker=Assert-KhatoonOrdinaryPath (Join-Path $root 'COMPLETE') -Leaf
    if((Get-Item -LiteralPath $marker).Length -gt 128){Stop-KhatoonSafety 'Invalid backup completion marker.'}
    $markerHash=([string](Get-Content -LiteralPath $marker -Raw -Encoding UTF8)).Trim()
    Assert-KhatoonSha $markerHash
    $manifestPath=Assert-KhatoonOrdinaryPath (Join-Path $root 'manifest.json') -Leaf
    if((Get-KhatoonHash $manifestPath) -cne $markerHash.ToUpperInvariant()){Stop-KhatoonSafety 'Backup completion marker does not authenticate the manifest.'}
    $m=Read-KhatoonBoundedJson $manifestPath 33554432
    if($m.SchemaVersion -ne 1 -or $m.Status -cne 'Verified' -or [string]$m.ReleaseCommit -ine $Commit -or
       [string]$m.SqlInstance -ine $SqlInstance -or [string]$m.Database -cne $Database -or
       [string]$m.SqlMachine -ine [string]$SqlIdentity.Machine -or [string]$m.ServerIdentity -ine [string]$SqlIdentity.Server){
        Stop-KhatoonSafety 'Backup manifest is not a verified match for this exact release, database and SQL instance.'
    }
    Assert-KhatoonHistory $m.MigrationHistory $History
    foreach($value in @($m.Verification.VerifyOnly,$m.Verification.Restore,$m.Verification.CheckDb,$m.Verification.MigrationHistory,$m.Verification.MediaReferences)){
        if($value -isnot [bool] -or -not $value){Stop-KhatoonSafety 'Backup restored-copy verification evidence is incomplete.'}
    }
    $backup=Get-KhatoonUtc ([string]$m.BackupUtc);$verified=Get-KhatoonUtc ([string]$m.VerifiedUtc);$now=[DateTimeOffset]::UtcNow
    if($MaximumAgeHours -lt 1 -or $MaximumAgeHours -gt 24 -or $backup -gt $verified -or $verified -gt $now.AddMinutes(5) -or $backup -lt $now.AddHours(-$MaximumAgeHours)){
        Stop-KhatoonSafety 'Backup is stale or verification timestamps do not match a fresh release rehearsal.'
    }
    Assert-KhatoonFileEvidence $root $m.SqlBackup 'database.bak'
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($entry in @($m.MediaFiles)){
        $ref=[string]$entry.Reference
        Assert-KhatoonRelativeEntry $ref
        if(-not $seen.Add($ref)){Stop-KhatoonSafety 'Duplicate backup media reference.'}
        Assert-KhatoonFileEvidence $root $entry ('media/'+$ref)
    }
}
function Get-KhatoonSqlIdentity([string]$SqlInstance,[string]$Database,[switch]$TrustLocalSqlCertificate) {
    if([string]::IsNullOrWhiteSpace($SqlInstance) -or $SqlInstance -match '(?i)localdb' -or
       $Database -cne 'KhatoonEquipmentDb'){Stop-KhatoonSafety 'Explicit production SQL instance and exact KhatoonEquipmentDb required; LocalDB forbidden.'}
    $serverPart=($SqlInstance -replace '^(?i:tcp:)','').Split('\')[0].Split(',')[0]
    if($serverPart -ine '.' -and $serverPart -ine 'localhost' -and $serverPart -ine '127.0.0.1' -and $serverPart -ine $env:COMPUTERNAME){
        Stop-KhatoonSafety 'SQL release verification is limited to the explicit local SQL instance.'
    }
    $builder=[System.Data.SqlClient.SqlConnectionStringBuilder]::new()
    $builder['Data Source']=$SqlInstance;$builder['Initial Catalog']=$Database;$builder['Integrated Security']=$true
    $builder['Encrypt']=$true;$builder['TrustServerCertificate']=[bool]$TrustLocalSqlCertificate;$builder['Connect Timeout']=8
    $builder['Application Name']='Khatoon read-only production release verification'
    $connection=[System.Data.SqlClient.SqlConnection]::new($builder.ToString())
    try{
        $connection.Open()
        $q=$connection.CreateCommand()
        try{
            $q.CommandTimeout=10
            $q.CommandText="SELECT DB_NAME(),CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')),CONVERT(nvarchar(128),SERVERPROPERTY('Edition')),COALESCE(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'');"
            $reader=$q.ExecuteReader()
            try{
                if(-not $reader.Read()){Stop-KhatoonSafety 'Production SQL identity unavailable.'}
                $name=$reader.GetString(0);$machine=$reader.GetString(1);$server=$reader.GetString(2);$edition=$reader.GetString(3);$instance=$reader.GetString(4)
            }finally{$reader.Dispose()}
            if($name -cne $Database -or $machine -ine $env:COMPUTERNAME -or $edition -match '(?i)Developer|Evaluation'){
                Stop-KhatoonSafety 'Production SQL is not the expected local licensed database. No remote or development SQL release allowed.'
            }
            $q.CommandText='SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;'
            $r=$q.ExecuteReader();$history=[Collections.Generic.List[string]]::new()
            try{while($r.Read()){$history.Add($r.GetString(0))}}finally{$r.Dispose()}
            $service=if([string]::IsNullOrEmpty($instance)){'MSSQLSERVER'}else{'MSSQL$'+$instance}
            return [pscustomobject]@{Machine=$machine;Server=$server;Service=$service;History=@($history.ToArray())}
        }finally{$q.Dispose()}
    }catch{
        $message=Get-KhatoonSafeError $_
        if($message.StartsWith('Khatoon safety: ',[StringComparison]::Ordinal) -and $_.Exception.Message.StartsWith('Khatoon safety: ',[StringComparison]::Ordinal)){throw}
        Stop-KhatoonSafety 'Read-only SQL administrator connection or migration query failed. No credentials or SQL exception details printed.'
    }finally{$connection.Dispose()}
}
function Get-KhatoonIisManager {
    $assembly=Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll'
    if(-not (Test-Path -LiteralPath $assembly -PathType Leaf)){Stop-KhatoonSafety 'IIS management assembly missing.'}
    Add-Type -Path $assembly -ErrorAction Stop
    return New-Object Microsoft.Web.Administration.ServerManager
}
function Assert-KhatoonWindowsService([string]$Name) {
    if($Name -notmatch '^[A-Za-z0-9_$.-]+$'){Stop-KhatoonSafety 'Invalid exact service name.'}
    $s=Get-Service -Name $Name -ErrorAction Stop
    if($s.Name -ine $Name -or $s.Status -ne 'Running' -or $s.StartType -ne 'Automatic'){
        Stop-KhatoonSafety 'Required Windows service is not both running and configured for automatic startup; review service settings manually.'
    }
}
function Get-KhatoonPoolValue($Collection,[string]$Name,[switch]$Required) {
    $matches=@($Collection | Where-Object { [string]$_['name'] -ieq $Name })
    if($matches.Count -gt 1){Stop-KhatoonSafety 'Duplicate protected app-pool environment setting.'}
    $machine=[Environment]::GetEnvironmentVariable($Name,'Machine')
    if($matches.Count -eq 0){$value=$machine}
    else{
        $value=[string]$matches[0]['value']
        if(-not [string]::IsNullOrWhiteSpace($machine) -and $machine -cne $value){Stop-KhatoonSafety 'Conflicting machine and app-pool configuration; review before launch.'}
    }
    if($Required -and [string]::IsNullOrWhiteSpace($value)){Stop-KhatoonSafety 'Required protected production environment setting missing or empty.'}
    return $value
}
function Assert-KhatoonPoolValue($Collection,[string]$Name,[string]$Value,[switch]$Required) {
    $actual=Get-KhatoonPoolValue $Collection $Name -Required:$Required
    if(($null -ne $actual -and $actual -ine $Value) -or ($Required -and $null -eq $actual)){Stop-KhatoonSafety 'Protected production configuration is unsafe or does not match the reviewed setting.'}
}
function Read-KhatoonWebXml([string]$Path) {
    $safe=Assert-KhatoonOrdinaryPath $Path -Leaf
    if((Get-Item -LiteralPath $safe).Length -gt 1048576){Stop-KhatoonSafety 'Unexpectedly large IIS application configuration.'}
    $settings=[Xml.XmlReaderSettings]::new();$settings.DtdProcessing=[Xml.DtdProcessing]::Prohibit;$settings.XmlResolver=$null
    $reader=[Xml.XmlReader]::Create($safe,$settings)
    try{$doc=[Xml.XmlDocument]::new();$doc.XmlResolver=$null;$doc.Load($reader);return ,$doc}finally{$reader.Dispose()}
}
function Assert-KhatoonSimpleWebConfig($Doc) {
    if($Doc.SelectNodes('//environmentVariable|//*[@configSource]').Count -ne 0){
        Stop-KhatoonSafety 'Application-local IIS environment settings or external config source detected; move them securely into reviewed app-pool configuration before release.'
    }
    $asp=$Doc.SelectSingleNode('//aspNetCore')
    if($null -eq $asp -or $asp.GetAttribute('processPath') -ine 'dotnet' -or $asp.GetAttribute('arguments') -notmatch '^(?:\.\\)?Store\.dll$' -or
       $asp.GetAttribute('stdoutLogEnabled') -ine 'false'){
        Stop-KhatoonSafety 'Unexpected app web.config hosting or stdout logging settings.'
    }
}
function Assert-KhatoonAppSettings([string]$ApplicationPath) {
    $settings=Read-KhatoonBoundedJson (Join-Path $ApplicationPath 'appsettings.json') 1048576
    if(Test-Path -LiteralPath (Join-Path $ApplicationPath 'appsettings.Production.json')){
        Stop-KhatoonSafety 'Application-local production settings exist; do not silently discard or copy secrets.'
    }
    $allowed=@('Storefront','CustomerAuth','Orders','Catalog','Payments') 
    foreach($property in $settings.PSObject.Properties){if($allowed -cnotcontains $property.Name){Stop-KhatoonSafety 'Unexpected application-local setting; preserve via explicitly reviewed protected configuration.'}}
    foreach($section in $settings.PSObject.Properties){
        $sectionKeys=switch($section.Name){
            'Storefront' {@('IndexingEnabled','CanonicalOrigin')}
            'CustomerAuth' {@('Provider')}
            'Orders' {@('EnableRehearsal')}
            'Catalog' {@('SeedDemoData')}
            'Payments' {@('EnableNewCheckout','EnableReconciliation','ActivationConfirmed','CallbackLoggingReviewed','Zarinpal')}
        }
        foreach($key in $section.Value.PSObject.Properties){if($sectionKeys -cnotcontains $key.Name){Stop-KhatoonSafety 'Unexpected application-local setting.'}}
    }
    if($settings.Storefront.IndexingEnabled -ne $false -or [string]$settings.Storefront.CanonicalOrigin -ne '' -or
       $settings.CustomerAuth.Provider -cne 'Disabled' -or $settings.Orders.EnableRehearsal -ne $false -or $settings.Catalog.SeedDemoData -ne $false){
        Stop-KhatoonSafety 'Application-local defaults differ from reviewed safe package; use protected IIS configuration instead.'
    }
    if($settings.PSObject.Properties['Payments']){
        $payment=$settings.Payments
        foreach($gate in @('EnableNewCheckout','EnableReconciliation','ActivationConfirmed','CallbackLoggingReviewed')){
            if($payment.PSObject.Properties[$gate] -and ($payment.$gate -isnot [bool] -or $payment.$gate -ne $false)){
                Stop-KhatoonSafety 'Application-local payment gates must remain disabled before separate activation.'
            }
        }
        if($payment.PSObject.Properties['Zarinpal']){
            foreach($key in $payment.Zarinpal.PSObject.Properties){if($key.Name -cne 'Mode'){Stop-KhatoonSafety 'Unexpected application-local payment provider configuration.'}}
            if($payment.Zarinpal.PSObject.Properties['Mode'] -and $payment.Zarinpal.Mode -cne 'Disabled'){Stop-KhatoonSafety 'Application-local payment provider must remain disabled.'}
        }
    }
}
function Assert-KhatoonSsl($Site) {
    $bindings=@($Site.Bindings | Where-Object { $_.Protocol -ieq 'https' -and $_.Host -ieq 'ariadamkhatoon.com' -and $_.BindingInformation -match ':443:ariadamkhatoon\.com$' })
    if($bindings.Count -ne 1){Stop-KhatoonSafety 'Exact canonical HTTPS binding is missing or ambiguous; other domain bindings are untouched.'}
    $b=$bindings[0];$store=[string]$b.CertificateStoreName;$hash=$b.CertificateHash
    if($store -notin @('My','WebHosting') -or $null -eq $hash -or $hash.Length -eq 0){Stop-KhatoonSafety 'Expected an explicit machine-local TLS certificate binding.'}
    $thumb=[BitConverter]::ToString($hash).Replace('-','')
    $certificate=Get-Item -LiteralPath ('Cert:\LocalMachine\'+$store+'\'+$thumb) -ErrorAction Stop
    if(-not $certificate.HasPrivateKey -or $certificate.NotBefore -gt (Get-Date) -or $certificate.NotAfter -le (Get-Date)){
        Stop-KhatoonSafety 'Bound TLS certificate lacks a private key or is outside its validity period.'
    }
    $dns=@($certificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::DnsName,$false))
    if($certificate.PSObject.Properties['DnsNameList']){$dns+=@($certificate.DnsNameList | ForEach-Object {$_.Unicode})}
    if($dns -inotcontains 'ariadamkhatoon.com'){Stop-KhatoonSafety 'TLS certificate does not include the canonical domain.'}
}
# Read the installed native modules from the server configuration; absence or
# unreadability is not evidence that warm startup is configured.
function Test-KhatoonWarmStartup($Manager,$Pool,$Application) {
    try {
        $config=$Manager.GetApplicationHostConfiguration()
        if($null -eq $config){return $false}
        $section=$config.GetSection('system.webServer/globalModules')
        if($null -eq $section){return $false}
        $modules=$section.GetCollection()
        if($null -eq $modules){return $false}
        $installed=@($modules | Where-Object { [string]$_['name'] -ceq 'ApplicationInitializationModule' }).Count -eq 1
        return [bool]($Pool.StartMode.ToString() -ceq 'AlwaysRunning' -and $Application.PreloadEnabled -is [bool] -and $Application.PreloadEnabled -and $installed)
    } catch {return $false}
}
# Only the explicit local named-instance shared-memory prefix is equivalent.
# Get-KhatoonSqlIdentity still independently verifies the actual local server.
function Test-KhatoonSqlSourceMatch([string]$Configured,[string]$Operator) {
    if($Configured -ieq $Operator){return $true}
    if($Operator -notmatch '^\.\\[A-Za-z0-9_]{1,16}[string]$SiteName,[string]$ExpectedPhysicalPath,[string]$MediaPath,[string]$SqlInstance,[string]$SqlServiceName,[string]$Database,$History,[switch]$TrustLocalSqlCertificate) {
    Assert-KhatoonAdmin
    if([string]::IsNullOrWhiteSpace($SiteName) -or $SiteName -match '[\x00-\x1f*?\[\]\\/]'){Stop-KhatoonSafety 'Explicit existing IIS site name required.'}
    $root=Assert-KhatoonOrdinaryPath $script:KhatoonRoot
    $physical=Assert-KhatoonOrdinaryPath $ExpectedPhysicalPath
    $media=Assert-KhatoonOrdinaryPath $MediaPath
    $ring=Assert-KhatoonOrdinaryPath $script:KhatoonKeyRing
    if(-not (Test-KhatoonUnder $physical $root)){Stop-KhatoonSafety 'Current application must be inside the dedicated Khatoon root.'}
    Assert-KhatoonSeparate $physical $media;Assert-KhatoonSeparate $physical $ring;Assert-KhatoonSeparate $media $ring
    $releaseRoot=Get-KhatoonFullPath (Join-Path $root 'Releases')
    Assert-KhatoonSeparate $releaseRoot $media;Assert-KhatoonSeparate $releaseRoot $ring
    Assert-KhatoonWindowsService 'WAS';Assert-KhatoonWindowsService 'W3SVC';Assert-KhatoonWindowsService $SqlServiceName
    $manager=Get-KhatoonIisManager
    try{
        $site=$manager.Sites[$SiteName];$pool=$manager.ApplicationPools[$script:KhatoonPool]
        if($null -eq $site -or $site.Name -cne $SiteName -or $null -eq $pool){Stop-KhatoonSafety 'Expected exact existing IIS site and KhatoonStore pool.'}
        $app=$site.Applications['/']
        if($site.Applications.Count -ne 1 -or $null -eq $app -or $app.ApplicationPoolName -cne $script:KhatoonPool -or $app.VirtualDirectories.Count -ne 1){
            Stop-KhatoonSafety 'Site is not an isolated single-root application; stopping it could affect other applications.'
        }
        $users=0
        foreach($s in $manager.Sites){foreach($a in $s.Applications){if($a.ApplicationPoolName -ieq $script:KhatoonPool){$users++}}}
        if($users -ne 1){Stop-KhatoonSafety 'KhatoonStore pool is shared; do not interrupt unrelated applications.'}
        $vdir=$app.VirtualDirectories['/']
        if($null -eq $vdir -or -not (Test-KhatoonSamePath ([string]$vdir.PhysicalPath) $physical)){Stop-KhatoonSafety 'IIS current application path differs from explicitly reviewed path.'}
        if($pool.ProcessModel.IdentityType.ToString() -ne 'ApplicationPoolIdentity' -or $pool.ManagedRuntimeVersion -ne '' -or
           -not $site.ServerAutoStart -or -not $pool.AutoStart){Stop-KhatoonSafety 'IIS identity, no-managed-runtime or auto-start settings require manual review.'}
        if($site.State.ToString() -notin @('Started','Stopped') -or $pool.State.ToString() -notin @('Started','Stopped')){
            Stop-KhatoonSafety 'IIS is transitioning; wait for stable site and pool states.'
        }
        Assert-KhatoonSsl $site
        $warmReady=Test-KhatoonWarmStartup $manager $pool $app
        if(-not $warmReady){
            Write-Warning 'Warm startup is not fully proven: owner must separately review IIS AlwaysRunning, root application preload and Application Initialization feature. No IIS settings were changed.'
        }
        $collection=$pool.GetChildElement('environmentVariables').GetCollection()
        Assert-KhatoonPoolValue $collection 'ASPNETCORE_ENVIRONMENT' 'Production' -Required
        Assert-KhatoonPoolValue $collection 'DOTNET_ENVIRONMENT' 'Production'
        $machineDotnet=[Environment]::GetEnvironmentVariable('DOTNET_ENVIRONMENT','Machine')
        if(-not [string]::IsNullOrWhiteSpace($machineDotnet) -and $machineDotnet -ine 'Production'){Stop-KhatoonSafety 'Unexpected machine-wide DOTNET_ENVIRONMENT; review before launch.'}
        Assert-KhatoonPoolValue $collection 'Catalog__SeedDemoData' 'false'
        Assert-KhatoonPoolValue $collection 'Database__ApplyPendingMigrations' 'false'
        Assert-KhatoonPoolValue $collection 'Orders__EnableRehearsal' 'false'
        foreach($flag in @('Catalog__SeedDemoData','Database__ApplyPendingMigrations','Orders__EnableRehearsal')){
            $machineFlag=[Environment]::GetEnvironmentVariable($flag,'Machine')
            if(-not [string]::IsNullOrWhiteSpace($machineFlag) -and $machineFlag -ine 'false'){Stop-KhatoonSafety 'Unexpected unsafe machine-wide setting; review manually.'}
        }
        Assert-KhatoonPoolValue $collection 'Storefront__CanonicalOrigin' $script:KhatoonCanonical -Required
        $configuredMedia=Get-KhatoonPoolValue $collection 'Media__StoragePath' -Required
        $configuredRing=Get-KhatoonPoolValue $collection 'DataProtection__KeyRingPath' -Required
        if(-not (Test-KhatoonSamePath $configuredMedia $media) -or -not (Test-KhatoonSamePath $configuredRing $ring)){Stop-KhatoonSafety 'Persistent storage path settings differ from reviewed paths.'}
        Assert-KhatoonPoolValue $collection 'DataProtection__ApplicationName' 'KhatoonEquipment.Store.Production.v1' -Required
        $configuredConnection=Get-KhatoonPoolValue $collection 'ConnectionStrings__KhatoonEquipmentDb' -Required
        try{$appSql=[System.Data.SqlClient.SqlConnectionStringBuilder]::new($configuredConnection)}catch{Stop-KhatoonSafety 'Protected application SQL configuration is invalid.'}
        if(-not (Test-KhatoonSqlSourceMatch ([string]$appSql['Data Source']) $SqlInstance) -or $appSql['Initial Catalog'] -cne $Database){Stop-KhatoonSafety 'Protected app-pool connection targets a different SQL database.'}
        $provider=Get-KhatoonPoolValue $collection 'CustomerAuth__Provider' -Required
        if($provider -cne 'Kavenegar'){Stop-KhatoonSafety 'Existing public Kavenegar provider selection must remain exact.'}
        $otp=Get-KhatoonPoolValue $collection 'CustomerAuth__OtpSecret' -Required
        try{$otpBytes=[Convert]::FromBase64String($otp)}catch{Stop-KhatoonSafety 'Protected OTP secret is not valid base64.'}
        try{if($otpBytes.Length -lt 32){Stop-KhatoonSafety 'Protected OTP secret does not meet the application minimum.'}}finally{[Array]::Clear($otpBytes,0,$otpBytes.Length)}
        $apiKey=Get-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__ApiKey' -Required
        $template=Get-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__Template' -Required
        if($apiKey -cnotmatch '\A[A-Za-z0-9+/_=-]{16,256}\z' -or $template -cnotmatch '\A[A-Za-z0-9-]{1,100}\z'){
            Stop-KhatoonSafety 'Protected Kavenegar key or template does not satisfy the existing adapter format.'
        }
        Assert-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__TemplateApproved' 'true' -Required
        Assert-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__PublicEnabled' 'true' -Required
        $testRecipient=Get-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__TestRecipient'
        if(-not [string]::IsNullOrEmpty($testRecipient)){Stop-KhatoonSafety 'Public Kavenegar must not retain a test-recipient restriction.'}
        Assert-KhatoonPoolValue $collection 'Storefront__IndexingEnabled' 'false'
        $paymentGates=@('Payments__EnableNewCheckout','Payments__EnableReconciliation','Payments__ActivationConfirmed','Payments__CallbackLoggingReviewed')
        foreach($gate in $paymentGates){Assert-KhatoonPoolValue $collection $gate 'false'}
        Assert-KhatoonPoolValue $collection 'Payments__Zarinpal__Mode' 'Disabled'
        # Any additional payment configuration (merchant versions, current
        # version, callback origin, or an unknown future gate) requires a
        # separately reviewed activation. Enumerate names only; never output values.
        $knownPaymentNames=$paymentGates+@('Payments__Zarinpal__Mode')
        $paymentNames=@($collection | ForEach-Object {[string]$_['name']} | Where-Object {$_ -like 'Payments__*'})
        $paymentNames+=@([Environment]::GetEnvironmentVariables('Machine').Keys | Where-Object {[string]$_ -like 'Payments__*'})
        foreach($settingName in $paymentNames){
            if($knownPaymentNames -inotcontains [string]$settingName){Stop-KhatoonSafety 'Unreviewed protected payment configuration exists before activation.'}
        }
        Assert-KhatoonSimpleWebConfig (Read-KhatoonWebXml (Join-Path $physical 'web.config'))
        Assert-KhatoonAppSettings $physical
        # The effective inherited site configuration must not override protected pool variables.
        $effective=$manager.GetWebConfiguration($SiteName).GetSection('system.webServer/aspNetCore').GetChildElement('environmentVariables').GetCollection()
        if($effective.Count -ne 0){Stop-KhatoonSafety 'Effective site-local environment overrides exist; review manually before replacing application files.'}
        $siteState=$site.State.ToString();$poolState=$pool.State.ToString()
        $sql=Get-KhatoonSqlIdentity $SqlInstance $Database -TrustLocalSqlCertificate:$TrustLocalSqlCertificate
        Assert-KhatoonHistory $sql.History $History
        # Only non-secret state is returned to the calling script. Never return pool config.
        return [pscustomobject]@{SiteState=$siteState;PoolState=$poolState;SqlIdentity=$sql;PhysicalPath=$physical;MediaPath=$media;RingPath=$ring;WarmStartupReady=[bool]$warmReady}
    }finally{$manager.Dispose()}
}

function Assert-KhatoonWebConfigCompatible($Current,$Candidate) {
    Assert-KhatoonSimpleWebConfig $Current;Assert-KhatoonSimpleWebConfig $Candidate
    # Site-level IIS settings stay in applicationHost.config. Any app-local
    # rewrite, security, redirect, or other custom section must be reviewed.
    $old=@($Current.SelectNodes('//system.webServer/*') | Where-Object {$_.LocalName -notin @('aspNetCore','handlers')} | ForEach-Object {$_.OuterXml})
    $new=@($Candidate.SelectNodes('//system.webServer/*') | Where-Object {$_.LocalName -notin @('aspNetCore','handlers')} | ForEach-Object {$_.OuterXml})
    if(($old -join [char]10) -cne ($new -join [char]10)){Stop-KhatoonSafety 'Application-local IIS settings differ; review redirect/security configuration before replacing the application.'}
    $oa=$Current.SelectSingleNode('//aspNetCore');$na=$Candidate.SelectSingleNode('//aspNetCore')
    foreach($a in @($oa.Attributes)){
        if($a.LocalName -notin @('processPath','arguments','stdoutLogEnabled','stdoutLogFile') -and $a.Value -cne $na.GetAttribute($a.LocalName)){
            Stop-KhatoonSafety 'Application-local hosting settings differ; review manually.'
        }
    }
}
function Assert-KhatoonReleaseAcl([string]$Path) {
    $full=Assert-KhatoonOrdinaryPath $Path
    $worker=([Security.Principal.NTAccount]::new("IIS APPPOOL\$script:KhatoonPool")).Translate([Security.Principal.SecurityIdentifier])
    $admins=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid,$null)
    $system=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::LocalSystemSid,$null)
    $acl=Get-Acl -LiteralPath $full
    $allowed=@($admins.Value,$system.Value,$worker.Value)
    if(-not $acl.AreAccessRulesProtected -or $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin @($admins.Value,$system.Value)){
        Stop-KhatoonSafety 'Release directory ACL must be protected and administrator/system-owned.'
    }
    $workerCanRead=$false
    $workerForbidden=[Security.AccessControl.FileSystemRights]::WriteData -bor [Security.AccessControl.FileSystemRights]::AppendData -bor [Security.AccessControl.FileSystemRights]::WriteAttributes -bor [Security.AccessControl.FileSystemRights]::WriteExtendedAttributes -bor [Security.AccessControl.FileSystemRights]::Delete -bor [Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles -bor [Security.AccessControl.FileSystemRights]::ChangePermissions -bor [Security.AccessControl.FileSystemRights]::TakeOwnership
    foreach($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){
        if($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow){
            if($rule.IdentityReference.Value -notin $allowed){Stop-KhatoonSafety 'Unexpected identity can access release staging.'}
            if($rule.IdentityReference.Value -eq $worker.Value){
                if($rule.FileSystemRights -band $workerForbidden){Stop-KhatoonSafety 'App worker must not be able to modify release binaries.'}
                if(($rule.FileSystemRights -band [Security.AccessControl.FileSystemRights]::ReadAndExecute) -eq [Security.AccessControl.FileSystemRights]::ReadAndExecute){$workerCanRead=$true}
            }
        }
    }
    if(-not $workerCanRead){Stop-KhatoonSafety 'App worker lacks explicit read/execute access to the release directory.'}
}
function New-KhatoonReleaseDirectory([string]$Path) {
    $full=Assert-KhatoonOrdinaryPath $Path -AllowMissing
    if(Test-Path -LiteralPath $full){Stop-KhatoonSafety 'Versioned release directory already exists; never overwrite it.'}
    $parent=[IO.Path]::GetDirectoryName($full)
    $null=Assert-KhatoonOrdinaryPath $parent
    $worker=([Security.Principal.NTAccount]::new("IIS APPPOOL\$script:KhatoonPool")).Translate([Security.Principal.SecurityIdentifier])
    $admins=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid,$null)
    $system=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::LocalSystemSid,$null)
    $acl=[Security.AccessControl.DirectorySecurity]::new()
    $acl.SetOwner($admins);$acl.SetAccessRuleProtection($true,$false)
    $inherit=[Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'
    $propagate=[Security.AccessControl.PropagationFlags]::None
    foreach($sid in @($admins,$system)){
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,[Security.AccessControl.FileSystemRights]::FullControl,$inherit,$propagate,[Security.AccessControl.AccessControlType]::Allow))
    }
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($worker,[Security.AccessControl.FileSystemRights]::ReadAndExecute,$inherit,$propagate,[Security.AccessControl.AccessControlType]::Allow))
    # Windows PowerShell .NET Framework overload creates with intended ACL.
    $null=[IO.Directory]::CreateDirectory($full,$acl)
    Assert-KhatoonReleaseAcl $full
}
function Expand-KhatoonVerifiedArchive($Archive,[string]$Root) {
    $root=Assert-KhatoonOrdinaryPath $Root
    foreach($entry in $Archive.Entries){
        $dest=Convert-KhatoonRelativePath $root $entry.FullName
        if($entry.FullName.EndsWith('/')){
            $null=Assert-KhatoonOrdinaryPath $dest -AllowMissing
            $null=[IO.Directory]::CreateDirectory($dest)
            $null=Assert-KhatoonOrdinaryPath $dest
            continue
        }
        $parent=[IO.Path]::GetDirectoryName($dest)
        $null=Assert-KhatoonOrdinaryPath $parent -AllowMissing
        $null=[IO.Directory]::CreateDirectory($parent)
        $null=Assert-KhatoonOrdinaryPath $parent
        $source=$entry.Open()
        try{
            $target=[IO.File]::Open($dest,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
            try{$source.CopyTo($target)}finally{$target.Dispose()}
        }finally{$source.Dispose()}
        if((Get-Item -LiteralPath $dest).Length -ne $entry.Length){Stop-KhatoonSafety 'ZIP extraction length mismatch; retained staging directory for inspection.'}
        $null=Assert-KhatoonOrdinaryPath $dest -Leaf
    }
}
# IIS exposes the workers actually associated with this pool. A stopped state
# alone is not proof that the old w3wp has drained. Never infer zero on failure.
function Get-KhatoonPoolWorkerCount($Pool) {
    try {
        if($null -eq $Pool){throw 'Pool unavailable.'}
        $workers=$Pool.WorkerProcesses
        if($null -eq $workers){throw 'Worker collection unavailable.'}
        $count=$workers.Count
        if(($count -isnot [int] -and $count -isnot [long]) -or $count -lt 0 -or $count -gt [int]::MaxValue){throw 'Invalid worker count.'}
        return [int]$count
    } catch {Stop-KhatoonSafety 'Cannot verify actual KhatoonStore worker process count; do not switch or restart.'}
}
function Test-KhatoonStoppedState($State) {
    if($null -eq $State){Stop-KhatoonSafety 'IIS stopped state is unavailable.'}
    if($State.Site -cne 'Stopped' -or $State.Pool -cne 'Stopped'){return $false}
    $property=$State.PSObject.Properties['Workers']
    if($null -eq $property -or (($property.Value -isnot [int]) -and ($property.Value -isnot [long])) -or $property.Value -lt 0){
        Stop-KhatoonSafety 'Worker process count unavailable or invalid; do not switch or restart.'
    }
    return ($property.Value -eq 0)
}
function Get-KhatoonIisState([string]$SiteName) {
    $m=Get-KhatoonIisManager
    try{
        $site=$m.Sites[$SiteName];$pool=$m.ApplicationPools[$script:KhatoonPool]
        if($null -eq $site -or $null -eq $pool){Stop-KhatoonSafety 'Expected IIS site or app pool disappeared.'}
        return [pscustomobject]@{Site=$site.State.ToString();Pool=$pool.State.ToString();Path=[string]$site.Applications['/'].VirtualDirectories['/'].PhysicalPath;Workers=(Get-KhatoonPoolWorkerCount $pool)}
    }finally{$m.Dispose()}
}
function Wait-KhatoonIisState([string]$SiteName,[string]$SiteState,[string]$PoolState,[int]$Seconds=45) {
    $limit=[DateTime]::UtcNow.AddSeconds($Seconds)
    do{
        $state=Get-KhatoonIisState $SiteName
        if($state.Site -eq $SiteState -and $state.Pool -eq $PoolState){
            if($SiteState -ne 'Stopped' -or $PoolState -ne 'Stopped' -or (Test-KhatoonStoppedState $state)){return}
        }
        Start-Sleep -Seconds 1
    }while([DateTime]::UtcNow -lt $limit)
    Stop-KhatoonSafety 'IIS did not reach both expected states and zero workers when stopped within the bounded wait.'
}
function Stop-KhatoonIis([string]$SiteName) {
    Import-Module WebAdministration -ErrorAction Stop
    $s=Get-KhatoonIisState $SiteName
    if($s.Site -ne 'Stopped'){$null=Stop-Website -Name $SiteName -ErrorAction Stop}
    $s=Get-KhatoonIisState $SiteName
    if($s.Pool -ne 'Stopped'){$null=Stop-WebAppPool -Name $script:KhatoonPool -ErrorAction Stop}
    Wait-KhatoonIisState $SiteName 'Stopped' 'Stopped'
}
function Set-KhatoonIisPath([string]$SiteName,[string]$ExpectedOldPath,[string]$NewPath) {
    $candidate=Assert-KhatoonOrdinaryPath $NewPath
    $m=Get-KhatoonIisManager
    try{
        $site=$m.Sites[$SiteName];$pool=$m.ApplicationPools[$script:KhatoonPool]
        if($null -eq $site -or $null -eq $pool -or $site.State.ToString() -ne 'Stopped' -or $pool.State.ToString() -ne 'Stopped' -or (Get-KhatoonPoolWorkerCount $pool) -ne 0){
            Stop-KhatoonSafety 'Both the isolated website and application pool must be stopped with zero workers before path switch.'
        }
        $app=$site.Applications['/'];$vdir=$app.VirtualDirectories['/']
        if($site.Applications.Count -ne 1 -or $app.VirtualDirectories.Count -ne 1 -or $app.ApplicationPoolName -cne $script:KhatoonPool -or -not (Test-KhatoonSamePath ([string]$vdir.PhysicalPath) $ExpectedOldPath)){
            Stop-KhatoonSafety 'IIS application topology or existing physical path changed during release.'
        }
        $users=0
        foreach($s in $m.Sites){foreach($a in $s.Applications){if($a.ApplicationPoolName -ieq $script:KhatoonPool){$users++}}}
        if($users -ne 1){Stop-KhatoonSafety 'IIS pool became shared during release.'}
        if($site.State.ToString() -ne 'Stopped' -or $pool.State.ToString() -ne 'Stopped' -or (Get-KhatoonPoolWorkerCount $pool) -ne 0){Stop-KhatoonSafety 'IIS stopped state or zero worker count changed immediately before path switch.'}
        $vdir.PhysicalPath=$candidate
        $m.CommitChanges()
    }finally{$m.Dispose()}
    $state=Get-KhatoonIisState $SiteName
    if(-not (Test-KhatoonSamePath $state.Path $candidate) -or -not (Test-KhatoonStoppedState $state)){
        Stop-KhatoonSafety 'IIS physical path or stopped-state verification failed.'
    }
}
function Restore-KhatoonIisStates([string]$SiteName,[string]$SiteState,[string]$PoolState) {
    Import-Module WebAdministration -ErrorAction Stop
    $current=Get-KhatoonIisState $SiteName
    if(($SiteState -eq 'Started' -or $PoolState -eq 'Started') -and -not (Test-KhatoonStoppedState $current)){
        Stop-KhatoonSafety 'Both stopped states and a zero worker count must still be verified before restart.'
    }
    if($SiteState -eq 'Stopped' -and $current.Site -ne 'Stopped'){Stop-Website -Name $SiteName -ErrorAction Stop}
    if($PoolState -eq 'Stopped' -and $current.Pool -ne 'Stopped'){$null=Stop-WebAppPool -Name $script:KhatoonPool -ErrorAction Stop}
    if($PoolState -eq 'Started' -and $current.Pool -ne 'Started'){$null=Start-WebAppPool -Name $script:KhatoonPool -ErrorAction Stop}
    if($SiteState -eq 'Started' -and $current.Site -ne 'Started'){$null=Start-Website -Name $SiteName -ErrorAction Stop}
    Wait-KhatoonIisState $SiteName $SiteState $PoolState
}
function Assert-KhatoonLocalHealthIp([string]$HealthIp) {
    $ip=[Net.IPAddress]::None
    if(-not [Net.IPAddress]::TryParse($HealthIp,[ref]$ip) -or $ip.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork){
        Stop-KhatoonSafety 'Use a local IPv4 address for direct SNI health verification.'
    }
    if(-not [Net.IPAddress]::IsLoopback($ip) -and -not (Get-NetIPAddress -IPAddress $HealthIp -AddressFamily IPv4 -ErrorAction SilentlyContinue)){
        Stop-KhatoonSafety 'Health-check address is not assigned locally; no remote health requests.'
    }
}
function Test-KhatoonHttps([string]$HealthIp,[switch]$RequireReady) {
    Assert-KhatoonLocalHealthIp $HealthIp
    $curl=Get-Command curl.exe -CommandType Application -ErrorAction Stop
    $resolve='ariadamkhatoon.com:443:'+ $HealthIp
    $options=@('--resolve',$resolve,'--noproxy','*','--proto','=https','--silent','--max-time','12','--connect-timeout','4','--request','GET')
    for($attempt=0;$attempt -lt 6;$attempt++){
        $ok=$true
        if($RequireReady){
            $output=@(& $curl.Source @options '--write-out' '\n%{http_code}' ($script:KhatoonCanonical+'/health/ready') 2>$null)
            $code=$LASTEXITCODE
            $value=($output -join [char]10).Trim()
            if($code -ne 0 -or ($value -ne ('ready'+[char]10+'200') -and $value -ne 'ready200')){$ok=$false}
        }
        if($ok){
            # Until the owner's separate SEO approval, the live anonymous home
            # and robots file must both retain genuine noindex/disallow.
            $homeOutput=@(& $curl.Source @options '--max-filesize' '4194304' '--write-out' '\n%{http_code}' ($script:KhatoonCanonical+'/') 2>$null)
            $homeExit=$LASTEXITCODE
            if($homeExit -ne 0 -or $homeOutput.Count -lt 2 -or ([string]$homeOutput[-1]).Trim() -ne '200'){$ok=$false}
            else{
                $html=(@($homeOutput[0..($homeOutput.Count-2)]) -join [char]10)
                if($html -notmatch '(?is)<meta\b(?=[^>]*\bname\s*=\s*"robots")(?=[^>]*\bcontent\s*=\s*"[^"]*\bnoindex\b)[^>]*>'){$ok=$false}
            }
            $homeOutput=$null;$html=$null
        }
        if($ok){
            $robots=@(& $curl.Source @options '--max-filesize' '65536' '--write-out' '\n%{http_code}' ($script:KhatoonCanonical+'/robots.txt') 2>$null)
            $robotsExit=$LASTEXITCODE
            if($robotsExit -ne 0 -or $robots.Count -lt 2 -or ([string]$robots[-1]).Trim() -ne '200'){$ok=$false}
            else{
                $rules=(@($robots[0..($robots.Count-2)]) -join [char]10).Trim()
                if($rules -notmatch '\AUser-agent:\s*\*\r?\nDisallow:\s*/\z'){$ok=$false}
            }
            $robots=$null;$rules=$null
        }
        if($ok){
            $status=[string](& $curl.Source @options '--output' 'NUL' '--write-out' '%{http_code}' ($script:KhatoonCanonical+'/admin') 2>$null)
            if($LASTEXITCODE -ne 0 -or @('302','303','401','403') -notcontains $status.Trim()){$ok=$false}
        }
        if($ok){return $true}
        if($attempt -lt 5){Start-Sleep -Seconds 4}
    }
    return $false
}
function Write-KhatoonReleaseEvidence([string]$ReleaseRoot,[string]$Commit,$History,[string]$ArchiveSha256,[string]$CiRunId) {
    $app=Join-Path $ReleaseRoot 'app'
    $files=@('Store.dll','Store.deps.json','Store.runtimeconfig.json','web.config','appsettings.json')
    $hashes=[ordered]@{}
    foreach($f in $files){$hashes[$f]=Get-KhatoonHash (Join-Path $app $f)}
    $evidence=[ordered]@{
        SchemaVersion=1;Status='VerifiedHealthy';Commit=$Commit;ArchiveSha256=$ArchiveSha256;CiRunId=$CiRunId
        CheckedUtc=[DateTime]::UtcNow.ToString('o');MigrationHistory=@($History);AppFileHashes=$hashes
    }
    $path=Join-Path $ReleaseRoot 'DEPLOYMENT-VERIFIED.json'
    $json=$evidence | ConvertTo-Json -Depth 6
    $file=[IO.File]::Open($path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{
        $writer=[IO.StreamWriter]::new($file,[Text.UTF8Encoding]::new($false),1024,$true)
        try{$writer.Write($json);$writer.Flush()}finally{$writer.Dispose()}
    }finally{$file.Dispose()}
}
function Test-KhatoonPreviousCompatibility([string]$PreviousPath,$History) {
    try{
        $root=Get-KhatoonFullPath (Join-Path $script:KhatoonRoot 'Releases')
        $previous=Get-KhatoonFullPath $PreviousPath
        $release=[IO.Path]::GetDirectoryName($previous);$commit=Split-Path -Leaf $release
        if(-not (Test-KhatoonUnder $release $root) -or -not (Test-KhatoonSamePath ([IO.Path]::GetDirectoryName($release)) $root) -or
           (Split-Path -Leaf $previous) -cne 'app'){return $false}
        Assert-KhatoonSha $commit 40
        $null=Assert-KhatoonOrdinaryPath $previous
        $metadata=Read-KhatoonBoundedJson (Join-Path $release 'DEPLOYMENT-VERIFIED.json') 65536
        if($metadata.SchemaVersion -ne 1 -or $metadata.Status -cne 'VerifiedHealthy' -or [string]$metadata.Commit -ine $commit){return $false}
        Assert-KhatoonHistory $metadata.MigrationHistory $History
        $markerFile=Assert-KhatoonOrdinaryPath (Join-Path $release 'MIGRATION_HISTORY.txt') -Leaf
        Assert-KhatoonHistory @(Read-KhatoonHistoryText (Get-Content -LiteralPath $markerFile -Raw -Encoding UTF8)) $History
        $buildFile=Assert-KhatoonOrdinaryPath (Join-Path $release 'BUILD_COMMIT.txt') -Leaf
        if(([string](Get-Content -LiteralPath $buildFile -Raw -Encoding UTF8)).Trim() -ine $commit){return $false}
        foreach($f in @('Store.dll','Store.deps.json','Store.runtimeconfig.json','web.config','appsettings.json')){
            $expected=[string]$metadata.AppFileHashes.PSObject.Properties[$f].Value
            if((Get-KhatoonHash (Assert-KhatoonOrdinaryPath (Join-Path $previous $f) -Leaf)) -cne $expected){return $false}
        }
        return $true
    }catch{return $false}
}
){return $false}
    return ($Configured -ieq ('lpc:'+$Operator))
}
function Get-KhatoonPreflight([string]$SiteName,[string]$ExpectedPhysicalPath,[string]$MediaPath,[string]$SqlInstance,[string]$SqlServiceName,[string]$Database,$History,[switch]$TrustLocalSqlCertificate) {
    Assert-KhatoonAdmin
    if([string]::IsNullOrWhiteSpace($SiteName) -or $SiteName -match '[\x00-\x1f*?\[\]\\/]'){Stop-KhatoonSafety 'Explicit existing IIS site name required.'}
    $root=Assert-KhatoonOrdinaryPath $script:KhatoonRoot
    $physical=Assert-KhatoonOrdinaryPath $ExpectedPhysicalPath
    $media=Assert-KhatoonOrdinaryPath $MediaPath
    $ring=Assert-KhatoonOrdinaryPath $script:KhatoonKeyRing
    if(-not (Test-KhatoonUnder $physical $root)){Stop-KhatoonSafety 'Current application must be inside the dedicated Khatoon root.'}
    Assert-KhatoonSeparate $physical $media;Assert-KhatoonSeparate $physical $ring;Assert-KhatoonSeparate $media $ring
    $releaseRoot=Get-KhatoonFullPath (Join-Path $root 'Releases')
    Assert-KhatoonSeparate $releaseRoot $media;Assert-KhatoonSeparate $releaseRoot $ring
    Assert-KhatoonWindowsService 'WAS';Assert-KhatoonWindowsService 'W3SVC';Assert-KhatoonWindowsService $SqlServiceName
    $manager=Get-KhatoonIisManager
    try{
        $site=$manager.Sites[$SiteName];$pool=$manager.ApplicationPools[$script:KhatoonPool]
        if($null -eq $site -or $site.Name -cne $SiteName -or $null -eq $pool){Stop-KhatoonSafety 'Expected exact existing IIS site and KhatoonStore pool.'}
        $app=$site.Applications['/']
        if($site.Applications.Count -ne 1 -or $null -eq $app -or $app.ApplicationPoolName -cne $script:KhatoonPool -or $app.VirtualDirectories.Count -ne 1){
            Stop-KhatoonSafety 'Site is not an isolated single-root application; stopping it could affect other applications.'
        }
        $users=0
        foreach($s in $manager.Sites){foreach($a in $s.Applications){if($a.ApplicationPoolName -ieq $script:KhatoonPool){$users++}}}
        if($users -ne 1){Stop-KhatoonSafety 'KhatoonStore pool is shared; do not interrupt unrelated applications.'}
        $vdir=$app.VirtualDirectories['/']
        if($null -eq $vdir -or -not (Test-KhatoonSamePath ([string]$vdir.PhysicalPath) $physical)){Stop-KhatoonSafety 'IIS current application path differs from explicitly reviewed path.'}
        if($pool.ProcessModel.IdentityType.ToString() -ne 'ApplicationPoolIdentity' -or $pool.ManagedRuntimeVersion -ne '' -or
           -not $site.ServerAutoStart -or -not $pool.AutoStart){Stop-KhatoonSafety 'IIS identity, no-managed-runtime or auto-start settings require manual review.'}
        if($site.State.ToString() -notin @('Started','Stopped') -or $pool.State.ToString() -notin @('Started','Stopped')){
            Stop-KhatoonSafety 'IIS is transitioning; wait for stable site and pool states.'
        }
        Assert-KhatoonSsl $site
        $warmReady=Test-KhatoonWarmStartup $manager $pool $app
        if(-not $warmReady){
            Write-Warning 'Warm startup is not fully proven: owner must separately review IIS AlwaysRunning, root application preload and Application Initialization feature. No IIS settings were changed.'
        }
        $collection=$pool.GetChildElement('environmentVariables').GetCollection()
        Assert-KhatoonPoolValue $collection 'ASPNETCORE_ENVIRONMENT' 'Production' -Required
        Assert-KhatoonPoolValue $collection 'DOTNET_ENVIRONMENT' 'Production'
        $machineDotnet=[Environment]::GetEnvironmentVariable('DOTNET_ENVIRONMENT','Machine')
        if(-not [string]::IsNullOrWhiteSpace($machineDotnet) -and $machineDotnet -ine 'Production'){Stop-KhatoonSafety 'Unexpected machine-wide DOTNET_ENVIRONMENT; review before launch.'}
        Assert-KhatoonPoolValue $collection 'Catalog__SeedDemoData' 'false'
        Assert-KhatoonPoolValue $collection 'Database__ApplyPendingMigrations' 'false'
        Assert-KhatoonPoolValue $collection 'Orders__EnableRehearsal' 'false'
        foreach($flag in @('Catalog__SeedDemoData','Database__ApplyPendingMigrations','Orders__EnableRehearsal')){
            $machineFlag=[Environment]::GetEnvironmentVariable($flag,'Machine')
            if(-not [string]::IsNullOrWhiteSpace($machineFlag) -and $machineFlag -ine 'false'){Stop-KhatoonSafety 'Unexpected unsafe machine-wide setting; review manually.'}
        }
        Assert-KhatoonPoolValue $collection 'Storefront__CanonicalOrigin' $script:KhatoonCanonical -Required
        $configuredMedia=Get-KhatoonPoolValue $collection 'Media__StoragePath' -Required
        $configuredRing=Get-KhatoonPoolValue $collection 'DataProtection__KeyRingPath' -Required
        if(-not (Test-KhatoonSamePath $configuredMedia $media) -or -not (Test-KhatoonSamePath $configuredRing $ring)){Stop-KhatoonSafety 'Persistent storage path settings differ from reviewed paths.'}
        Assert-KhatoonPoolValue $collection 'DataProtection__ApplicationName' 'KhatoonEquipment.Store.Production.v1' -Required
        $configuredConnection=Get-KhatoonPoolValue $collection 'ConnectionStrings__KhatoonEquipmentDb' -Required
        try{$appSql=[System.Data.SqlClient.SqlConnectionStringBuilder]::new($configuredConnection)}catch{Stop-KhatoonSafety 'Protected application SQL configuration is invalid.'}
        if($appSql['Data Source'] -ine $SqlInstance -or $appSql['Initial Catalog'] -cne $Database){Stop-KhatoonSafety 'Protected app-pool connection targets a different SQL database.'}
        $provider=Get-KhatoonPoolValue $collection 'CustomerAuth__Provider' -Required
        if($provider -cne 'Kavenegar'){Stop-KhatoonSafety 'Existing public Kavenegar provider selection must remain exact.'}
        $otp=Get-KhatoonPoolValue $collection 'CustomerAuth__OtpSecret' -Required
        try{$otpBytes=[Convert]::FromBase64String($otp)}catch{Stop-KhatoonSafety 'Protected OTP secret is not valid base64.'}
        try{if($otpBytes.Length -lt 32){Stop-KhatoonSafety 'Protected OTP secret does not meet the application minimum.'}}finally{[Array]::Clear($otpBytes,0,$otpBytes.Length)}
        $apiKey=Get-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__ApiKey' -Required
        $template=Get-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__Template' -Required
        if($apiKey -cnotmatch '\A[A-Za-z0-9+/_=-]{16,256}\z' -or $template -cnotmatch '\A[A-Za-z0-9-]{1,100}\z'){
            Stop-KhatoonSafety 'Protected Kavenegar key or template does not satisfy the existing adapter format.'
        }
        Assert-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__TemplateApproved' 'true' -Required
        Assert-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__PublicEnabled' 'true' -Required
        $testRecipient=Get-KhatoonPoolValue $collection 'CustomerAuth__Kavenegar__TestRecipient'
        if(-not [string]::IsNullOrEmpty($testRecipient)){Stop-KhatoonSafety 'Public Kavenegar must not retain a test-recipient restriction.'}
        Assert-KhatoonPoolValue $collection 'Storefront__IndexingEnabled' 'false'
        $paymentGates=@('Payments__EnableNewCheckout','Payments__EnableReconciliation','Payments__ActivationConfirmed','Payments__CallbackLoggingReviewed')
        foreach($gate in $paymentGates){Assert-KhatoonPoolValue $collection $gate 'false'}
        Assert-KhatoonPoolValue $collection 'Payments__Zarinpal__Mode' 'Disabled'
        # Any additional payment configuration (merchant versions, current
        # version, callback origin, or an unknown future gate) requires a
        # separately reviewed activation. Enumerate names only; never output values.
        $knownPaymentNames=$paymentGates+@('Payments__Zarinpal__Mode')
        $paymentNames=@($collection | ForEach-Object {[string]$_['name']} | Where-Object {$_ -like 'Payments__*'})
        $paymentNames+=@([Environment]::GetEnvironmentVariables('Machine').Keys | Where-Object {[string]$_ -like 'Payments__*'})
        foreach($settingName in $paymentNames){
            if($knownPaymentNames -inotcontains [string]$settingName){Stop-KhatoonSafety 'Unreviewed protected payment configuration exists before activation.'}
        }
        Assert-KhatoonSimpleWebConfig (Read-KhatoonWebXml (Join-Path $physical 'web.config'))
        Assert-KhatoonAppSettings $physical
        # The effective inherited site configuration must not override protected pool variables.
        $effective=$manager.GetWebConfiguration($SiteName).GetSection('system.webServer/aspNetCore').GetChildElement('environmentVariables').GetCollection()
        if($effective.Count -ne 0){Stop-KhatoonSafety 'Effective site-local environment overrides exist; review manually before replacing application files.'}
        $siteState=$site.State.ToString();$poolState=$pool.State.ToString()
        $sql=Get-KhatoonSqlIdentity $SqlInstance $Database -TrustLocalSqlCertificate:$TrustLocalSqlCertificate
        Assert-KhatoonHistory $sql.History $History
        # Only non-secret state is returned to the calling script. Never return pool config.
        return [pscustomobject]@{SiteState=$siteState;PoolState=$poolState;SqlIdentity=$sql;PhysicalPath=$physical;MediaPath=$media;RingPath=$ring;WarmStartupReady=[bool]$warmReady}
    }finally{$manager.Dispose()}
}

function Assert-KhatoonWebConfigCompatible($Current,$Candidate) {
    Assert-KhatoonSimpleWebConfig $Current;Assert-KhatoonSimpleWebConfig $Candidate
    # Site-level IIS settings stay in applicationHost.config. Any app-local
    # rewrite, security, redirect, or other custom section must be reviewed.
    $old=@($Current.SelectNodes('//system.webServer/*') | Where-Object {$_.LocalName -notin @('aspNetCore','handlers')} | ForEach-Object {$_.OuterXml})
    $new=@($Candidate.SelectNodes('//system.webServer/*') | Where-Object {$_.LocalName -notin @('aspNetCore','handlers')} | ForEach-Object {$_.OuterXml})
    if(($old -join [char]10) -cne ($new -join [char]10)){Stop-KhatoonSafety 'Application-local IIS settings differ; review redirect/security configuration before replacing the application.'}
    $oa=$Current.SelectSingleNode('//aspNetCore');$na=$Candidate.SelectSingleNode('//aspNetCore')
    foreach($a in @($oa.Attributes)){
        if($a.LocalName -notin @('processPath','arguments','stdoutLogEnabled','stdoutLogFile') -and $a.Value -cne $na.GetAttribute($a.LocalName)){
            Stop-KhatoonSafety 'Application-local hosting settings differ; review manually.'
        }
    }
}
function Assert-KhatoonReleaseAcl([string]$Path) {
    $full=Assert-KhatoonOrdinaryPath $Path
    $worker=([Security.Principal.NTAccount]::new("IIS APPPOOL\$script:KhatoonPool")).Translate([Security.Principal.SecurityIdentifier])
    $admins=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid,$null)
    $system=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::LocalSystemSid,$null)
    $acl=Get-Acl -LiteralPath $full
    $allowed=@($admins.Value,$system.Value,$worker.Value)
    if(-not $acl.AreAccessRulesProtected -or $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin @($admins.Value,$system.Value)){
        Stop-KhatoonSafety 'Release directory ACL must be protected and administrator/system-owned.'
    }
    $workerCanRead=$false
    $workerForbidden=[Security.AccessControl.FileSystemRights]::WriteData -bor [Security.AccessControl.FileSystemRights]::AppendData -bor [Security.AccessControl.FileSystemRights]::WriteAttributes -bor [Security.AccessControl.FileSystemRights]::WriteExtendedAttributes -bor [Security.AccessControl.FileSystemRights]::Delete -bor [Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles -bor [Security.AccessControl.FileSystemRights]::ChangePermissions -bor [Security.AccessControl.FileSystemRights]::TakeOwnership
    foreach($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){
        if($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow){
            if($rule.IdentityReference.Value -notin $allowed){Stop-KhatoonSafety 'Unexpected identity can access release staging.'}
            if($rule.IdentityReference.Value -eq $worker.Value){
                if($rule.FileSystemRights -band $workerForbidden){Stop-KhatoonSafety 'App worker must not be able to modify release binaries.'}
                if(($rule.FileSystemRights -band [Security.AccessControl.FileSystemRights]::ReadAndExecute) -eq [Security.AccessControl.FileSystemRights]::ReadAndExecute){$workerCanRead=$true}
            }
        }
    }
    if(-not $workerCanRead){Stop-KhatoonSafety 'App worker lacks explicit read/execute access to the release directory.'}
}
function New-KhatoonReleaseDirectory([string]$Path) {
    $full=Assert-KhatoonOrdinaryPath $Path -AllowMissing
    if(Test-Path -LiteralPath $full){Stop-KhatoonSafety 'Versioned release directory already exists; never overwrite it.'}
    $parent=[IO.Path]::GetDirectoryName($full)
    $null=Assert-KhatoonOrdinaryPath $parent
    $worker=([Security.Principal.NTAccount]::new("IIS APPPOOL\$script:KhatoonPool")).Translate([Security.Principal.SecurityIdentifier])
    $admins=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid,$null)
    $system=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::LocalSystemSid,$null)
    $acl=[Security.AccessControl.DirectorySecurity]::new()
    $acl.SetOwner($admins);$acl.SetAccessRuleProtection($true,$false)
    $inherit=[Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'
    $propagate=[Security.AccessControl.PropagationFlags]::None
    foreach($sid in @($admins,$system)){
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,[Security.AccessControl.FileSystemRights]::FullControl,$inherit,$propagate,[Security.AccessControl.AccessControlType]::Allow))
    }
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($worker,[Security.AccessControl.FileSystemRights]::ReadAndExecute,$inherit,$propagate,[Security.AccessControl.AccessControlType]::Allow))
    # Windows PowerShell .NET Framework overload creates with intended ACL.
    $null=[IO.Directory]::CreateDirectory($full,$acl)
    Assert-KhatoonReleaseAcl $full
}
function Expand-KhatoonVerifiedArchive($Archive,[string]$Root) {
    $root=Assert-KhatoonOrdinaryPath $Root
    foreach($entry in $Archive.Entries){
        $dest=Convert-KhatoonRelativePath $root $entry.FullName
        if($entry.FullName.EndsWith('/')){
            $null=Assert-KhatoonOrdinaryPath $dest -AllowMissing
            $null=[IO.Directory]::CreateDirectory($dest)
            $null=Assert-KhatoonOrdinaryPath $dest
            continue
        }
        $parent=[IO.Path]::GetDirectoryName($dest)
        $null=Assert-KhatoonOrdinaryPath $parent -AllowMissing
        $null=[IO.Directory]::CreateDirectory($parent)
        $null=Assert-KhatoonOrdinaryPath $parent
        $source=$entry.Open()
        try{
            $target=[IO.File]::Open($dest,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
            try{$source.CopyTo($target)}finally{$target.Dispose()}
        }finally{$source.Dispose()}
        if((Get-Item -LiteralPath $dest).Length -ne $entry.Length){Stop-KhatoonSafety 'ZIP extraction length mismatch; retained staging directory for inspection.'}
        $null=Assert-KhatoonOrdinaryPath $dest -Leaf
    }
}
# IIS exposes the workers actually associated with this pool. A stopped state
# alone is not proof that the old w3wp has drained. Never infer zero on failure.
function Get-KhatoonPoolWorkerCount($Pool) {
    try {
        if($null -eq $Pool){throw 'Pool unavailable.'}
        $workers=$Pool.WorkerProcesses
        if($null -eq $workers){throw 'Worker collection unavailable.'}
        $count=$workers.Count
        if(($count -isnot [int] -and $count -isnot [long]) -or $count -lt 0 -or $count -gt [int]::MaxValue){throw 'Invalid worker count.'}
        return [int]$count
    } catch {Stop-KhatoonSafety 'Cannot verify actual KhatoonStore worker process count; do not switch or restart.'}
}
function Test-KhatoonStoppedState($State) {
    if($null -eq $State){Stop-KhatoonSafety 'IIS stopped state is unavailable.'}
    if($State.Site -cne 'Stopped' -or $State.Pool -cne 'Stopped'){return $false}
    $property=$State.PSObject.Properties['Workers']
    if($null -eq $property -or (($property.Value -isnot [int]) -and ($property.Value -isnot [long])) -or $property.Value -lt 0){
        Stop-KhatoonSafety 'Worker process count unavailable or invalid; do not switch or restart.'
    }
    return ($property.Value -eq 0)
}
function Get-KhatoonIisState([string]$SiteName) {
    $m=Get-KhatoonIisManager
    try{
        $site=$m.Sites[$SiteName];$pool=$m.ApplicationPools[$script:KhatoonPool]
        if($null -eq $site -or $null -eq $pool){Stop-KhatoonSafety 'Expected IIS site or app pool disappeared.'}
        return [pscustomobject]@{Site=$site.State.ToString();Pool=$pool.State.ToString();Path=[string]$site.Applications['/'].VirtualDirectories['/'].PhysicalPath;Workers=(Get-KhatoonPoolWorkerCount $pool)}
    }finally{$m.Dispose()}
}
function Wait-KhatoonIisState([string]$SiteName,[string]$SiteState,[string]$PoolState,[int]$Seconds=45) {
    $limit=[DateTime]::UtcNow.AddSeconds($Seconds)
    do{
        $state=Get-KhatoonIisState $SiteName
        if($state.Site -eq $SiteState -and $state.Pool -eq $PoolState){
            if($SiteState -ne 'Stopped' -or $PoolState -ne 'Stopped' -or (Test-KhatoonStoppedState $state)){return}
        }
        Start-Sleep -Seconds 1
    }while([DateTime]::UtcNow -lt $limit)
    Stop-KhatoonSafety 'IIS did not reach both expected states and zero workers when stopped within the bounded wait.'
}
function Stop-KhatoonIis([string]$SiteName) {
    Import-Module WebAdministration -ErrorAction Stop
    $s=Get-KhatoonIisState $SiteName
    if($s.Site -ne 'Stopped'){$null=Stop-Website -Name $SiteName -ErrorAction Stop}
    $s=Get-KhatoonIisState $SiteName
    if($s.Pool -ne 'Stopped'){$null=Stop-WebAppPool -Name $script:KhatoonPool -ErrorAction Stop}
    Wait-KhatoonIisState $SiteName 'Stopped' 'Stopped'
}
function Set-KhatoonIisPath([string]$SiteName,[string]$ExpectedOldPath,[string]$NewPath) {
    $candidate=Assert-KhatoonOrdinaryPath $NewPath
    $m=Get-KhatoonIisManager
    try{
        $site=$m.Sites[$SiteName];$pool=$m.ApplicationPools[$script:KhatoonPool]
        if($null -eq $site -or $null -eq $pool -or $site.State.ToString() -ne 'Stopped' -or $pool.State.ToString() -ne 'Stopped' -or (Get-KhatoonPoolWorkerCount $pool) -ne 0){
            Stop-KhatoonSafety 'Both the isolated website and application pool must be stopped with zero workers before path switch.'
        }
        $app=$site.Applications['/'];$vdir=$app.VirtualDirectories['/']
        if($site.Applications.Count -ne 1 -or $app.VirtualDirectories.Count -ne 1 -or $app.ApplicationPoolName -cne $script:KhatoonPool -or -not (Test-KhatoonSamePath ([string]$vdir.PhysicalPath) $ExpectedOldPath)){
            Stop-KhatoonSafety 'IIS application topology or existing physical path changed during release.'
        }
        $users=0
        foreach($s in $m.Sites){foreach($a in $s.Applications){if($a.ApplicationPoolName -ieq $script:KhatoonPool){$users++}}}
        if($users -ne 1){Stop-KhatoonSafety 'IIS pool became shared during release.'}
        if($site.State.ToString() -ne 'Stopped' -or $pool.State.ToString() -ne 'Stopped' -or (Get-KhatoonPoolWorkerCount $pool) -ne 0){Stop-KhatoonSafety 'IIS stopped state or zero worker count changed immediately before path switch.'}
        $vdir.PhysicalPath=$candidate
        $m.CommitChanges()
    }finally{$m.Dispose()}
    $state=Get-KhatoonIisState $SiteName
    if(-not (Test-KhatoonSamePath $state.Path $candidate) -or -not (Test-KhatoonStoppedState $state)){
        Stop-KhatoonSafety 'IIS physical path or stopped-state verification failed.'
    }
}
function Restore-KhatoonIisStates([string]$SiteName,[string]$SiteState,[string]$PoolState) {
    Import-Module WebAdministration -ErrorAction Stop
    $current=Get-KhatoonIisState $SiteName
    if(($SiteState -eq 'Started' -or $PoolState -eq 'Started') -and -not (Test-KhatoonStoppedState $current)){
        Stop-KhatoonSafety 'Both stopped states and a zero worker count must still be verified before restart.'
    }
    if($SiteState -eq 'Stopped' -and $current.Site -ne 'Stopped'){Stop-Website -Name $SiteName -ErrorAction Stop}
    if($PoolState -eq 'Stopped' -and $current.Pool -ne 'Stopped'){$null=Stop-WebAppPool -Name $script:KhatoonPool -ErrorAction Stop}
    if($PoolState -eq 'Started' -and $current.Pool -ne 'Started'){$null=Start-WebAppPool -Name $script:KhatoonPool -ErrorAction Stop}
    if($SiteState -eq 'Started' -and $current.Site -ne 'Started'){$null=Start-Website -Name $SiteName -ErrorAction Stop}
    Wait-KhatoonIisState $SiteName $SiteState $PoolState
}
function Assert-KhatoonLocalHealthIp([string]$HealthIp) {
    $ip=[Net.IPAddress]::None
    if(-not [Net.IPAddress]::TryParse($HealthIp,[ref]$ip) -or $ip.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork){
        Stop-KhatoonSafety 'Use a local IPv4 address for direct SNI health verification.'
    }
    if(-not [Net.IPAddress]::IsLoopback($ip) -and -not (Get-NetIPAddress -IPAddress $HealthIp -AddressFamily IPv4 -ErrorAction SilentlyContinue)){
        Stop-KhatoonSafety 'Health-check address is not assigned locally; no remote health requests.'
    }
}
function Test-KhatoonHttps([string]$HealthIp,[switch]$RequireReady) {
    Assert-KhatoonLocalHealthIp $HealthIp
    $curl=Get-Command curl.exe -CommandType Application -ErrorAction Stop
    $resolve='ariadamkhatoon.com:443:'+ $HealthIp
    $options=@('--resolve',$resolve,'--noproxy','*','--proto','=https','--silent','--max-time','12','--connect-timeout','4','--request','GET')
    for($attempt=0;$attempt -lt 6;$attempt++){
        $ok=$true
        if($RequireReady){
            $output=@(& $curl.Source @options '--write-out' '\n%{http_code}' ($script:KhatoonCanonical+'/health/ready') 2>$null)
            $code=$LASTEXITCODE
            $value=($output -join [char]10).Trim()
            if($code -ne 0 -or ($value -ne ('ready'+[char]10+'200') -and $value -ne 'ready200')){$ok=$false}
        }
        if($ok){
            # Until the owner's separate SEO approval, the live anonymous home
            # and robots file must both retain genuine noindex/disallow.
            $homeOutput=@(& $curl.Source @options '--max-filesize' '4194304' '--write-out' '\n%{http_code}' ($script:KhatoonCanonical+'/') 2>$null)
            $homeExit=$LASTEXITCODE
            if($homeExit -ne 0 -or $homeOutput.Count -lt 2 -or ([string]$homeOutput[-1]).Trim() -ne '200'){$ok=$false}
            else{
                $html=(@($homeOutput[0..($homeOutput.Count-2)]) -join [char]10)
                if($html -notmatch '(?is)<meta\b(?=[^>]*\bname\s*=\s*"robots")(?=[^>]*\bcontent\s*=\s*"[^"]*\bnoindex\b)[^>]*>'){$ok=$false}
            }
            $homeOutput=$null;$html=$null
        }
        if($ok){
            $robots=@(& $curl.Source @options '--max-filesize' '65536' '--write-out' '\n%{http_code}' ($script:KhatoonCanonical+'/robots.txt') 2>$null)
            $robotsExit=$LASTEXITCODE
            if($robotsExit -ne 0 -or $robots.Count -lt 2 -or ([string]$robots[-1]).Trim() -ne '200'){$ok=$false}
            else{
                $rules=(@($robots[0..($robots.Count-2)]) -join [char]10).Trim()
                if($rules -notmatch '\AUser-agent:\s*\*\r?\nDisallow:\s*/\z'){$ok=$false}
            }
            $robots=$null;$rules=$null
        }
        if($ok){
            $status=[string](& $curl.Source @options '--output' 'NUL' '--write-out' '%{http_code}' ($script:KhatoonCanonical+'/admin') 2>$null)
            if($LASTEXITCODE -ne 0 -or @('302','303','401','403') -notcontains $status.Trim()){$ok=$false}
        }
        if($ok){return $true}
        if($attempt -lt 5){Start-Sleep -Seconds 4}
    }
    return $false
}
function Write-KhatoonReleaseEvidence([string]$ReleaseRoot,[string]$Commit,$History,[string]$ArchiveSha256,[string]$CiRunId) {
    $app=Join-Path $ReleaseRoot 'app'
    $files=@('Store.dll','Store.deps.json','Store.runtimeconfig.json','web.config','appsettings.json')
    $hashes=[ordered]@{}
    foreach($f in $files){$hashes[$f]=Get-KhatoonHash (Join-Path $app $f)}
    $evidence=[ordered]@{
        SchemaVersion=1;Status='VerifiedHealthy';Commit=$Commit;ArchiveSha256=$ArchiveSha256;CiRunId=$CiRunId
        CheckedUtc=[DateTime]::UtcNow.ToString('o');MigrationHistory=@($History);AppFileHashes=$hashes
    }
    $path=Join-Path $ReleaseRoot 'DEPLOYMENT-VERIFIED.json'
    $json=$evidence | ConvertTo-Json -Depth 6
    $file=[IO.File]::Open($path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{
        $writer=[IO.StreamWriter]::new($file,[Text.UTF8Encoding]::new($false),1024,$true)
        try{$writer.Write($json);$writer.Flush()}finally{$writer.Dispose()}
    }finally{$file.Dispose()}
}
function Test-KhatoonPreviousCompatibility([string]$PreviousPath,$History) {
    try{
        $root=Get-KhatoonFullPath (Join-Path $script:KhatoonRoot 'Releases')
        $previous=Get-KhatoonFullPath $PreviousPath
        $release=[IO.Path]::GetDirectoryName($previous);$commit=Split-Path -Leaf $release
        if(-not (Test-KhatoonUnder $release $root) -or -not (Test-KhatoonSamePath ([IO.Path]::GetDirectoryName($release)) $root) -or
           (Split-Path -Leaf $previous) -cne 'app'){return $false}
        Assert-KhatoonSha $commit 40
        $null=Assert-KhatoonOrdinaryPath $previous
        $metadata=Read-KhatoonBoundedJson (Join-Path $release 'DEPLOYMENT-VERIFIED.json') 65536
        if($metadata.SchemaVersion -ne 1 -or $metadata.Status -cne 'VerifiedHealthy' -or [string]$metadata.Commit -ine $commit){return $false}
        Assert-KhatoonHistory $metadata.MigrationHistory $History
        $markerFile=Assert-KhatoonOrdinaryPath (Join-Path $release 'MIGRATION_HISTORY.txt') -Leaf
        Assert-KhatoonHistory @(Read-KhatoonHistoryText (Get-Content -LiteralPath $markerFile -Raw -Encoding UTF8)) $History
        $buildFile=Assert-KhatoonOrdinaryPath (Join-Path $release 'BUILD_COMMIT.txt') -Leaf
        if(([string](Get-Content -LiteralPath $buildFile -Raw -Encoding UTF8)).Trim() -ine $commit){return $false}
        foreach($f in @('Store.dll','Store.deps.json','Store.runtimeconfig.json','web.config','appsettings.json')){
            $expected=[string]$metadata.AppFileHashes.PSObject.Properties[$f].Value
            if((Get-KhatoonHash (Assert-KhatoonOrdinaryPath (Join-Path $previous $f) -Leaf)) -cne $expected){return $false}
        }
        return $true
    }catch{return $false}
}
