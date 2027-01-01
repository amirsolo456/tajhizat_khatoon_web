[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$SiteName,
    [Parameter(Mandatory=$true)][string]$ExpectedPhysicalPath,
    [Parameter(Mandatory=$true)][string]$MediaPath,
    [Parameter(Mandatory=$true)][string]$PrivateBackupRoot,
    [Parameter(Mandatory=$true)][string]$ExpectedHistoryPath,
    [string]$HealthIp='127.0.0.1',
    [switch]$TrustLocalSqlCertificate
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'KhatoonProductionReleaseSafety.ps1')
function Assert-LegacyAcl([string]$Path,[bool]$WorkerAllowed) {
    $admins=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid,$null)
    $system=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::LocalSystemSid,$null)
    $worker=([Security.Principal.NTAccount]::new("IIS APPPOOL\$script:KhatoonPool")).Translate([Security.Principal.SecurityIdentifier])
    $allowed=@($admins.Value,$system.Value)
    if($WorkerAllowed){$allowed+=@($worker.Value)}
    $acl=Get-Acl -LiteralPath $Path
    if($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin @($admins.Value,$system.Value)){
        Stop-KhatoonSafety 'Legacy configuration or private snapshot directory has unexpected owner; review ACL before conversion.'
    }
    if(-not $WorkerAllowed -and -not $acl.AreAccessRulesProtected){Stop-KhatoonSafety 'Private snapshot directory must disable inherited access.'}
    foreach($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){
        if($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow -and $rule.IdentityReference.Value -notin $allowed){
            Stop-KhatoonSafety 'Legacy configuration or private snapshot ACL grants access to an unexpected identity; review privately.'
        }
    }
}
function Read-LegacyPlan([string]$Path,[string]$ExpectedMedia) {
    if((Get-Item -LiteralPath $Path).Length -gt 65536){Stop-KhatoonSafety 'Legacy config exceeds reviewed limit.'}
    $raw=[IO.File]::ReadAllText($Path)
    # Tokenize quoted JSON strings so escaped quotes or colons in values are not mistaken for keys.
    $tokens=[regex]::Matches($raw,'"(?:\\.|[^"\\])*"|[{}\[\]:,]|-?[0-9]+(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?|true|false|null')
    $names=@{}
    for($i=0;$i -lt $tokens.Count-1;$i++){
        if($tokens[$i].Value.StartsWith('"') -and $tokens[$i+1].Value -eq ':'){
            $name=$tokens[$i].Value.Trim('"')
            if($name -cnotmatch '^[A-Za-z_][A-Za-z0-9_]*$' -or $names.ContainsKey($name)){Stop-KhatoonSafety 'Invalid, escaped or duplicate legacy JSON property.'}
            $names[$name]=$true
        }
    }
    try{$json=ConvertFrom-Json -InputObject $raw -ErrorAction Stop}catch{Stop-KhatoonSafety 'Legacy JSON could not be parsed; inspect privately.'}
    $allowed=@('Catalog:SeedDemoData','CustomerAuth:Provider','CustomerAuth:OtpSecret','CustomerAuth:Kavenegar:ApiKey','CustomerAuth:Kavenegar:Template','CustomerAuth:Kavenegar:TemplateApproved','CustomerAuth:Kavenegar:PublicEnabled','CustomerAuth:Kavenegar:TestRecipient','AllowedHosts','Database:ApplyPendingMigrations','Orders:EnableRehearsal','ConnectionStrings:KhatoonEquipmentDb','Storefront:IndexingEnabled','Storefront:CanonicalOrigin','Media:StoragePath','HTTPS_PORT')
    $flat=@{}
    function Walk-Legacy($Object,[string]$Prefix) {
        if($null -eq $Object -or $Object -isnot [pscustomobject]){Stop-KhatoonSafety 'Unexpected legacy JSON structure.'}
        foreach($p in $Object.PSObject.Properties){
            $key=if($Prefix){$Prefix+':'+$p.Name}else{$p.Name}
            if($p.Value -is [pscustomobject]){
                if(-not @($allowed|Where-Object {$_.StartsWith($key+':',[StringComparison]::Ordinal)}).Count){Stop-KhatoonSafety 'Unknown legacy configuration section.'}
                Walk-Legacy $p.Value $key
            }else{
                if($key -cnotin $allowed -or $flat.ContainsKey($key) -or $null -eq $p.Value -or ($p.Value -isnot [string] -and $p.Value -isnot [bool] -and $p.Value -isnot [int] -and $p.Value -isnot [long])){
                    Stop-KhatoonSafety 'Unknown, duplicate or non-scalar legacy configuration key.'
                }
                $flat[$key]=if($p.Value -is [bool]){([string]$p.Value).ToLowerInvariant()}else{[string]$p.Value}
            }
        }
    }
    Walk-Legacy $json ''
    $expected=@{'CustomerAuth:Provider'='Kavenegar';'CustomerAuth:Kavenegar:TemplateApproved'='true';'CustomerAuth:Kavenegar:PublicEnabled'='true';'Storefront:IndexingEnabled'='false';'Storefront:CanonicalOrigin'='https://ariadamkhatoon.com'}
    foreach($key in $expected.Keys){if(-not $flat.ContainsKey($key) -or $flat[$key] -ine $expected[$key]){Stop-KhatoonSafety 'Legacy production OTP or storefront safety gate differs from reviewed state.'}}
    foreach($key in @('Catalog:SeedDemoData','Database:ApplyPendingMigrations','Orders:EnableRehearsal')){
        if($flat.ContainsKey($key) -and $flat[$key] -ine 'false'){Stop-KhatoonSafety 'Legacy test or migration flag is not disabled.'}
        $flat[$key]='false'
    }
    if($flat.ContainsKey('CustomerAuth:Kavenegar:TestRecipient') -and $flat['CustomerAuth:Kavenegar:TestRecipient'] -ne ''){Stop-KhatoonSafety 'Legacy OTP still restricted to test recipient.'}
    $flat['CustomerAuth:Kavenegar:TestRecipient']=''
    if($flat['CustomerAuth:Kavenegar:ApiKey'] -cnotmatch '\A[A-Za-z0-9+/_=-]{16,256}\z' -or $flat['CustomerAuth:Kavenegar:Template'] -cnotmatch '\A[A-Za-z0-9-]{1,100}\z'){Stop-KhatoonSafety 'Legacy approved OTP provider configuration is missing or invalid.'}
    try{$bytes=[Convert]::FromBase64String($flat['CustomerAuth:OtpSecret'])}catch{Stop-KhatoonSafety 'Legacy OTP secret is missing or invalid.'}
    try{if($bytes.Length -lt 32){Stop-KhatoonSafety 'Legacy OTP secret does not meet minimum length.'}}finally{[Array]::Clear($bytes,0,$bytes.Length)}
    try{$sql=[System.Data.SqlClient.SqlConnectionStringBuilder]::new($flat['ConnectionStrings:KhatoonEquipmentDb'])}catch{Stop-KhatoonSafety 'Legacy SQL configuration is invalid.'}
    if($sql['Data Source'] -ine 'lpc:.\SQLEXPRESS' -or $sql['Initial Catalog'] -cne 'KhatoonEquipmentDb'){Stop-KhatoonSafety 'Legacy SQL target differs from reviewed local shared-memory target.'}
    if(-not $flat['Media:StoragePath'] -or -not (Test-KhatoonSamePath $flat['Media:StoragePath'] $ExpectedMedia)){Stop-KhatoonSafety 'Legacy media path differs from reviewed persistent path.'}
    if(-not $flat.ContainsKey('HTTPS_PORT') -or $flat['HTTPS_PORT'] -ne '443'){Stop-KhatoonSafety 'Legacy HTTPS port differs from reviewed port.'}
    if(-not $flat.ContainsKey('AllowedHosts')){Stop-KhatoonSafety 'Legacy AllowedHosts missing.'}
    $hosts=@($flat['AllowedHosts'].Split(';')|ForEach-Object {$_.Trim()})
    $approved=@('ariadamkhatoon.com','www.ariadamkhatoon.com','ariadamkhatoon.ir','www.ariadamkhatoon.ir')
    if($hosts -inotcontains 'ariadamkhatoon.com' -or @($hosts|Where-Object {$approved -inotcontains $_}).Count -or $hosts -contains ''){Stop-KhatoonSafety 'Legacy AllowedHosts must contain canonical host and only reviewed domain aliases; wildcard forbidden.'}
    $plan=@{}
    foreach($key in $flat.Keys){$plan[$key.Replace(':','__')]=$flat[$key]}
    $plan['ASPNETCORE_ENVIRONMENT']='Production'
    $plan['DataProtection__KeyRingPath']=$script:KhatoonKeyRing
    $plan['DataProtection__ApplicationName']='KhatoonEquipment.Store.Production.v1'
    foreach($key in @('Payments__EnableNewCheckout','Payments__EnableReconciliation','Payments__ActivationConfirmed','Payments__CallbackLoggingReviewed')){$plan[$key]='false'}
    $plan['Payments__Zarinpal__Mode']='Disabled'
    return ,$plan
}
$plan=$null
try{
    Assert-KhatoonAdmin
    $physical=Assert-KhatoonOrdinaryPath $ExpectedPhysicalPath
    $media=Assert-KhatoonOrdinaryPath $MediaPath
    $backup=Assert-KhatoonOrdinaryPath $PrivateBackupRoot
    Assert-KhatoonSeparate $backup $physical
    Assert-KhatoonSeparate $backup $media
    Assert-KhatoonSeparate $backup $script:KhatoonKeyRing
    Assert-LegacyAcl $backup $false
    $legacy=Assert-KhatoonOrdinaryPath (Join-Path $physical 'appsettings.Production.json') -Leaf
    Assert-LegacyAcl $legacy $true
    $plan=Read-LegacyPlan $legacy $media
    $web=Read-KhatoonWebXml (Join-Path $physical 'web.config')
    $nodes=@($web.SelectNodes('//environmentVariable'))
    if($nodes.Count -gt 1){Stop-KhatoonSafety 'Unexpected legacy web.config environment overrides.'}
    foreach($node in $nodes){
        if($node.GetAttribute('name') -cne 'ASPNETCORE_ENVIRONMENT' -or $node.GetAttribute('value') -cne 'Production'){Stop-KhatoonSafety 'Unexpected legacy web.config environment override.'}
        $null=$node.ParentNode.RemoveChild($node)
    }
    Assert-KhatoonSimpleWebConfig $web
    $manager=Get-KhatoonIisManager
    try{
        $site=$manager.Sites[$SiteName];$pool=$manager.ApplicationPools[$script:KhatoonPool]
        if($null -eq $site -or $null -eq $pool -or $site.Applications.Count -ne 1 -or $site.Applications['/'].VirtualDirectories.Count -ne 1 -or $site.Applications['/'].ApplicationPoolName -cne $script:KhatoonPool -or -not (Test-KhatoonSamePath $site.Applications['/'].VirtualDirectories['/'].PhysicalPath $physical)){
            Stop-KhatoonSafety 'Legacy IIS site topology differs from reviewed dedicated app.'
        }
        $users=0;foreach($s in $manager.Sites){foreach($a in $s.Applications){if($a.ApplicationPoolName -ieq $script:KhatoonPool){$users++}}}
        if($users -ne 1 -or $pool.ProcessModel.IdentityType.ToString() -ne 'ApplicationPoolIdentity'){Stop-KhatoonSafety 'Unexpected IIS worker identity or shared pool.'}
        Assert-KhatoonSsl $site
        $collection=$pool.GetChildElement('environmentVariables').GetCollection()
        foreach($key in $plan.Keys){
            $existing=Get-KhatoonPoolValue $collection $key
            if($null -ne $existing){
                $same=if($key -in @('CustomerAuth__OtpSecret','CustomerAuth__Kavenegar__ApiKey','CustomerAuth__Kavenegar__Template','ConnectionStrings__KhatoonEquipmentDb')){$existing -ceq $plan[$key]}else{$existing -ieq $plan[$key]}
                if(-not $same){Stop-KhatoonSafety 'Existing app-pool/machine value conflicts with the reviewed migration plan.'}
            }
        }
        $names=@($collection|ForEach-Object {[string]$_['name']})+@([Environment]::GetEnvironmentVariables('Machine').Keys)
        foreach($name in $names){
            if($name -match '^(?i:CustomerAuth__|Payments__|ConnectionStrings__|Storefront__|Database__|Orders__|Catalog__|Media__|DataProtection__)' -and -not $plan.ContainsKey([string]$name)){Stop-KhatoonSafety 'Unexpected protected setting requires separate review.'}
        }
        $effective=$manager.GetWebConfiguration($SiteName).GetSection('system.webServer/aspNetCore').GetChildElement('environmentVariables').GetCollection()
        if($effective.Count -gt 1){Stop-KhatoonSafety 'Unexpected inherited site-local environment overrides.'}
        foreach($setting in $effective){if([string]$setting['name'] -cne 'ASPNETCORE_ENVIRONMENT' -or [string]$setting['value'] -cne 'Production'){Stop-KhatoonSafety 'Unexpected inherited site-local environment override.'}}
        $dotnet=Get-KhatoonPoolValue $collection 'DOTNET_ENVIRONMENT'
        if($null -ne $dotnet -and $dotnet -ine 'Production'){Stop-KhatoonSafety 'Conflicting DOTNET_ENVIRONMENT.'}
    }finally{$manager.Dispose()}
    $historyFile=Assert-KhatoonOrdinaryPath $ExpectedHistoryPath -Leaf
    if((Get-Item -LiteralPath $historyFile).Length -gt 65536){Stop-KhatoonSafety 'Expected migration history marker is oversized.'}
    $history=@(Read-KhatoonHistoryText (Get-Content -LiteralPath $historyFile -Raw -Encoding UTF8))
    # Local-only SQL verification uses equivalent explicit server instance, preserving legacy connection unchanged.
    $identity=Get-KhatoonSqlIdentity '.\SQLEXPRESS' 'KhatoonEquipmentDb' -TrustLocalSqlCertificate:$TrustLocalSqlCertificate
    if($identity.Service -ine 'MSSQL$SQLEXPRESS'){Stop-KhatoonSafety 'Actual SQL service differs from reviewed legacy target.'}
    Assert-KhatoonHistory $identity.History $history
    $state=Get-KhatoonIisState $SiteName
    Assert-KhatoonLocalHealthIp $HealthIp
    if($state.Site -ne 'Started' -or $state.Pool -ne 'Started' -or -not (Test-KhatoonHttps $HealthIp)){Stop-KhatoonSafety 'Legacy baseline HTTPS and anonymous safety checks must pass before any conversion.'}
    Write-Host 'PASS: read-only legacy config schema, existing protected settings, private snapshot ACL, isolated IIS topology, SSL, SQL identity/history and HTTPS baseline.'
    Write-Host 'A separately approved manual conversion is still required. No settings, files, database, service or provider changed.'
}catch{
    throw (Get-KhatoonSafeError $_)
}finally{
    if($null -ne $plan){$plan.Clear()}
}
