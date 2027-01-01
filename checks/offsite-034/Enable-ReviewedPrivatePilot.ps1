# Dry-run by default; no gateway transaction. Do not execute -Apply until complete
# business V3 policy reviewed independently, real destination/backup prerequisites accepted,
# owner explicitly confirms the 1000 Toman private purchase, and Windows parser reviewed.
[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][string]$SafetyHelper,
 [Parameter(Mandatory=$true)][string]$BackupHelper,
 [ValidatePattern('^[A-F0-9]{64}$')][string]$ApprovedV3Digest,
 [switch]$Apply
)
$ErrorActionPreference='Stop'
$root='C:\Khatoon\Releases\f6c6151f575c8124c136fa673f7fbcc07c4dd21a\app'
$siteName='KhatoonPublic';$gate='Payments__EnableNewCheckout';$digestName='Payments__Integrity__ApprovedPricingDigest'
$stage='Prerequisites';$stopped=$false;$original=$null;$expected=$null
if((Get-FileHash -LiteralPath $SafetyHelper -Algorithm SHA256).Hash -cne '1AF7D15A7EC1E57CD11312099EC15E92E9B9A7D886AB44ED7AB7AB816D22F935' -or
   (Get-FileHash -LiteralPath $BackupHelper -Algorithm SHA256).Hash -cne '9E36FBC470A91C6A109E911F5BE96F0FDA35383289017F152C615B5FAEE39754'){throw 'Use exact unmodified f6 reviewed helpers'}
. $SafetyHelper
. $BackupHelper
function Read-PoolMap($Collection){
 $map=@{}
 foreach($entry in $Collection){$n=[string]$entry['name'];if($map.ContainsKey($n)){throw 'Duplicate pool name'};$map.Add($n,[string]$entry['value'])}
 return $map
}
function Same-Map($A,$B){
 if($A.Count -ne $B.Count){return $false}
 foreach($n in $A.Keys){if(!$B.ContainsKey($n) -or $A[$n] -cne $B[$n]){return $false}}
 return $true
}
function Current-Pool([bool]$RequireDisabled){
 $m=Get-KhatoonIisManager
 try{
  $site=$m.Sites[$siteName];$pool=$m.ApplicationPools['KhatoonStore']
  if($null -eq $site -or $null -eq $pool -or $site.Applications.Count -ne 1 -or $site.Applications['/'].ApplicationPoolName -cne 'KhatoonStore' -or $site.Applications['/'].VirtualDirectories['/'].PhysicalPath -cne $root){throw 'Unexpected live path or topology'}
  $users=0;foreach($s in $m.Sites){foreach($a in $s.Applications){if($a.ApplicationPoolName -ieq 'KhatoonStore'){$users++}}};if($users -ne 1){throw 'Shared pool forbidden'}
  $snapshot=$null;if($RequireDisabled){$snapshot=Get-KhatoonReviewedZibalSnapshot $pool $site}
  $flags=$site.LogFile.LogExtFileFlags.ToString()
  if($flags -match 'UriQuery|Referer' -or $site.TraceFailedRequestsLogging.Enabled -ne $false){throw 'Callback logging guard changed'}
  return [pscustomobject]@{Map=(Read-PoolMap ($pool.GetChildElement('environmentVariables').GetCollection()));Snapshot=$snapshot;Site=$site.State.ToString();Pool=$pool.State.ToString();LogFlags=$flags}
 }finally{$m.Dispose()}
}
function Get-V3Digest($PoolMap){
 $prev=@{}
 try{
  foreach($n in @('ConnectionStrings__KhatoonEquipmentDb','ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT')){$prev[$n]=[Environment]::GetEnvironmentVariable($n,'Process')}
  [Environment]::SetEnvironmentVariable('ConnectionStrings__KhatoonEquipmentDb',$PoolMap['ConnectionStrings__KhatoonEquipmentDb'],'Process')
  [Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT','Production','Process');[Environment]::SetEnvironmentVariable('DOTNET_ENVIRONMENT','Production','Process')
  Push-Location $root
  try{$out=@(& dotnet.exe '.\Store.dll' '--review-payment-prices' 2>&1);if($LASTEXITCODE -ne 0){throw 'Price export failed'}}finally{Pop-Location}
  $json=@($out | Where-Object {$_ -is [string] -and $_.StartsWith('{"Version":3,')})
  $digest=@($out | Where-Object {$_ -is [string] -and $_ -cmatch '^APPROVED_PRICING_DIGEST=[0-9A-F]{64}$'})
  if($json.Count -ne 1 -or $digest.Count -ne 1){throw 'Expected V3 policy not returned'}
  return $digest[0].Substring('APPROVED_PRICING_DIGEST='.Length)
 }finally{foreach($n in $prev.Keys){[Environment]::SetEnvironmentVariable($n,$prev[$n],'Process')}}
}
function Assert-PilotSql($map){
 # Confirm the existing private pilot customer equals the independently configured owner
 # mobile (already explicitly confirmed by owner). Never output the phone or IDs.
 $phone=[string]$map['AdminSms__OwnerMobile'];if($phone -cmatch '^09[0-9]{9}$'){$phone='+98'+$phone.Substring(1)}
 if($phone -cnotmatch '^\+989[0-9]{9}$'){throw 'Owner mobile binding missing or unsupported'}
 $cid=[long]$map['Payments__Pilot__CustomerId'];$vid=[long]$map['Payments__Pilot__VariantId'];$mid=[long]$map['Payments__Pilot__DeliveryMethodId'];$slug=[string]$map['Payments__Pilot__ProductSlug']
 $db=New-KhatoonSql '.\SQLEXPRESS' 'KhatoonEquipmentDb' $false
 $cmd=$null;$r=$null
 try{
  $db.Open();$cmd=$db.CreateCommand();$cmd.CommandTimeout=45
  $cmd.CommandText=@'
SET NOCOUNT ON;
IF NOT EXISTS(SELECT 1 FROM dbo.Customers WHERE Id=@cid AND IsActive=1 AND Phone=@phone) THROW 51000,'Owner mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.ProductVariants v JOIN dbo.Products p ON v.ProductId=p.Id WHERE v.Id=@vid AND p.Slug=@slug AND p.MinimumOrderQuantity=1 AND p.IsActive=1 AND p.IsPublished=1 AND p.IsArchived=0 AND v.IsActive=1 AND v.IsArchived=0 AND v.RetailPriceIrr=10000 AND EXISTS(SELECT 1 FROM dbo.ProductCategories pc JOIN dbo.Categories c ON c.Id=pc.CategoryId WHERE pc.ProductId=p.Id AND c.IsActive=1 AND c.IsArchived=0)) THROW 51000,'Pilot SKU mismatch',1;
IF EXISTS(SELECT 1 FROM dbo.PriceTiers WHERE ProductVariantId=@vid AND IsActive=1 AND IsArchived=0) THROW 51000,'Unexpected pilot tier',1;
IF (SELECT COUNT(*) FROM dbo.ProductVariants v JOIN dbo.Products p ON v.ProductId=p.Id WHERE p.Slug=@slug AND v.IsActive=1 AND v.IsArchived=0)<>1 THROW 51000,'Pilot variants mismatch',1;
IF (SELECT COUNT(*) FROM dbo.Products WHERE Slug LIKE 'khatoon-payment-test-%' AND IsArchived=0)<>1 THROW 51000,'Pilot products mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.DeliveryMethods WHERE Id=@mid AND Name LIKE N'% - %' AND Kind=2 AND FeeIrr=0 AND ZeroFeeConfirmed=1 AND Nationwide=1 AND IsEnabled=1) OR (SELECT COUNT(*) FROM dbo.DeliveryMethods WHERE IsEnabled=1)<>1 THROW 51000,'Pilot delivery mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.InventoryBalances i JOIN dbo.Warehouses w ON w.Id=i.WarehouseId WHERE i.ProductVariantId=@vid AND i.IsActive=1 AND i.IsArchived=0 AND w.IsActive=1 AND w.IsArchived=0 AND w.Code LIKE 'PAYMENTTEST-%' AND i.OnHandQuantity=3 AND i.ReservedQuantity>=0 AND i.OnHandQuantity-i.ReservedQuantity BETWEEN 1 AND 3) OR (SELECT COUNT(*) FROM dbo.InventoryBalances WHERE ProductVariantId=@vid AND IsActive=1 AND IsArchived=0)<>1 THROW 51000,'Pilot stock mismatch',1;
IF (SELECT COUNT(*) FROM dbo.PaymentAttempts WHERE Mode IN(2,3))<>1 THROW 51000,'Historical live attempt inventory changed',1;
IF NOT EXISTS(SELECT 1 FROM dbo.PaymentAttempts pa JOIN dbo.Orders o ON o.Id=pa.OrderId JOIN dbo.OrderItems i ON i.OrderId=o.Id JOIN dbo.OrderDeliverySnapshots ds ON ds.OrderId=o.Id WHERE pa.Mode=3 AND pa.AmountIrr=10000 AND pa.State=3 AND pa.ApplicationOutcome=2 AND pa.ReviewReason=1 AND pa.Authority IS NULL AND pa.Reference IS NULL AND pa.RequestIntegrityMac IS NULL AND pa.ReceiptIntegrityMac IS NULL AND pa.MerchantVersion=@merchantVersion AND o.CustomerId=@cid AND o.Status=1 AND o.IsRehearsal=0 AND o.TotalIrr=10000 AND ds.MethodId=@mid AND ds.PayableIrr=10000 AND ds.DeliveryFeeIrr=0 AND i.ProductVariantId=@vid AND i.Quantity=1 AND i.UnitIrr=10000) THROW 51000,'Old quarantined order mismatch',1;
SELECT CAST(i.OnHandQuantity-i.ReservedQuantity AS bigint) AS Available FROM dbo.InventoryBalances i WHERE i.ProductVariantId=@vid AND i.IsActive=1 AND i.IsArchived=0;
SELECT RowVersion FROM dbo.PaymentAttempts WHERE Mode=3;
SELECT Name FROM dbo.DeliveryMethods WHERE Id=@mid;
'@
  [void]$cmd.Parameters.Add('@cid',[Data.SqlDbType]::BigInt);$cmd.Parameters['@cid'].Value=$cid
  [void]$cmd.Parameters.Add('@vid',[Data.SqlDbType]::BigInt);$cmd.Parameters['@vid'].Value=$vid
  [void]$cmd.Parameters.Add('@mid',[Data.SqlDbType]::BigInt);$cmd.Parameters['@mid'].Value=$mid
  [void]$cmd.Parameters.Add('@slug',[Data.SqlDbType]::NVarChar,200);$cmd.Parameters['@slug'].Value=$slug
  [void]$cmd.Parameters.Add('@merchantVersion',[Data.SqlDbType]::UniqueIdentifier);$cmd.Parameters['@merchantVersion'].Value=[Guid]$map['Payments__Zibal__CurrentVersion']
  [void]$cmd.Parameters.Add('@phone',[Data.SqlDbType]::NVarChar,20);$cmd.Parameters['@phone'].Value=$phone
  $r=$cmd.ExecuteReader();if(!$r.Read()){throw 'Stock evidence missing'};$stock=[long]$r.GetValue(0)
  if(!$r.NextResult() -or !$r.Read()){throw 'Historical evidence missing'};$row=[Convert]::ToBase64String([byte[]]$r.GetValue(0))
  if(!$r.NextResult() -or !$r.Read()){throw 'Delivery evidence missing'}
  # Exact Unicode prefix, without embedding a non-ASCII PowerShell source file.
  $prefix=-join (@(0x62a,0x633,0x62a,0x20,0x67e,0x631,0x62f,0x627,0x62e,0x62a,0x20,0x62e,0x627,0x62a,0x648,0x646,0x20,0x2d,0x20) | ForEach-Object {[char]$_})
  if(!([string]$r.GetValue(0)).StartsWith($prefix,[StringComparison]::Ordinal)){throw 'Exact pilot pickup prefix mismatch'}
  return [pscustomobject]@{Available=$stock;HistoricalVersion=$row}
 }finally{if($null -ne $r){$r.Dispose()};if($null -ne $cmd){$cmd.Dispose()};$db.Dispose();$phone=$null}
}
function Commit-Two($Before,$After){
 $m=Get-KhatoonIisManager
 try{
  $site=$m.Sites[$siteName];$pool=$m.ApplicationPools['KhatoonStore'];$col=$pool.GetChildElement('environmentVariables').GetCollection()
  if($site.State.ToString() -ne 'Stopped' -or $pool.State.ToString() -ne 'Stopped' -or (Get-KhatoonPoolWorkerCount $pool) -ne 0 -or $site.Applications['/'].VirtualDirectories['/'].PhysicalPath -cne $root -or !(Same-Map (Read-PoolMap $col) $Before)){throw 'Stopped exact config boundary changed'}
  foreach($n in @($digestName,$gate)){
   $entries=@($col | Where-Object {[string]$_['name'] -ceq $n});if($entries.Count -ne 1){throw 'Expected existing approved setting missing'}
   $entries[0].SetAttributeValue('value',[string]$After[$n])
  }
  $m.CommitChanges()
 }finally{$m.Dispose()}
}
try{
 Assert-KhatoonAdmin
 $state=Current-Pool $true;$original=$state.Map
 if($state.Site -ne 'Started' -or $state.Pool -ne 'Started' -or !(Test-KhatoonHttps '127.0.0.1' -RequireReady)){throw 'Prior website not healthy'}
 $stage='ReadOnlyPaymentEvidence'
 $history=@(Get-KhatoonHistory '.\SQLEXPRESS' 'KhatoonEquipmentDb' $false)
 Assert-KhatoonExpectedHistory $history @(Get-KhatoonExpectedHistory $null)
 $pilot=Assert-PilotSql $original
 $candidate=Get-V3Digest $original
 $status=& curl.exe --noproxy '*' --proto '=https' --silent --show-error --max-time 20 --output NUL --write-out '%{http_code}' 'https://gateway.zibal.ir/'
 if($LASTEXITCODE -ne 0 -or $status -notmatch '^[1-5][0-9]{2}$'){throw 'Strict gateway TLS origin failed'}
 Write-Host ('PASS: exact V3 release, private owner/SKU/10000 IRR/MOQ1/zero pickup; available='+$pilot.Available+'; old unknown attempt unchanged and reconciliation preserved; strict TLS origin HTTP '+$status)
 if(!$Apply){Write-Host ('CANDIDATE_V3_DIGEST='+$candidate);Write-Host 'DRY RUN ONLY: no activation or bank transaction; independent business review required.';return}
 if([string]::IsNullOrWhiteSpace($ApprovedV3Digest) -or $candidate -cne $ApprovedV3Digest){throw 'Independent reviewed complete V3 digest missing or different'}
 if((Read-Host 'After business policy review, type ACTIVATE-PRIVATE-PILOT') -cne 'ACTIVATE-PRIVATE-PILOT'){throw 'Explicit activation acknowledgement missing'}
 $stage='RollbackSnapshot'
 $recovery=Get-KhatoonRoot 'C:\KhatoonData\RecoveryConfig' $true
 $rollback=Join-Path $recovery ('PrivatePilot-'+[Guid]::NewGuid().ToString('N')+'.dpapi')
 Add-Type -AssemblyName System.Security
 $plain=[Text.Encoding]::UTF8.GetBytes((@{Gate=$original[$gate];Digest=$original[$digestName];Release=$root}|ConvertTo-Json -Compress))
 try{
  $protected=[Security.Cryptography.ProtectedData]::Protect($plain,$null,[Security.Cryptography.DataProtectionScope]::LocalMachine)
  $f=[IO.File]::Open($rollback,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
  try{$f.Write($protected,0,$protected.Length);$f.Flush($true)}finally{$f.Dispose()}
  $round=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($rollback),$null,[Security.Cryptography.DataProtectionScope]::LocalMachine)
  try{if([Convert]::ToBase64String($plain) -cne [Convert]::ToBase64String($round)){throw 'Rollback snapshot readback mismatch'}}finally{[Array]::Clear($round,0,$round.Length)}
 }finally{[Array]::Clear($plain,0,$plain.Length)}
 Assert-KhatoonPathChain $rollback;Assert-KhatoonPrivateAcl $rollback
 $stage='StopAndRecheck'
 $stopped=$true;Stop-KhatoonIis $siteName
 $fresh=Current-Pool $true
 if(!(Same-Map $original $fresh.Map) -or $fresh.LogFlags -cne $state.LogFlags){throw 'IIS configuration changed before activation'}
 $still=Assert-PilotSql $original
 if($still.HistoricalVersion -cne $pilot.HistoricalVersion -or (Get-V3Digest $original) -cne $ApprovedV3Digest){throw 'Payment evidence or V3 policy changed'}
 $expected=$original.Clone();$expected[$digestName]=$ApprovedV3Digest;$expected[$gate]='true'
 $stage='CommitActivationLast'
 Commit-Two $original $expected
 $observed=Current-Pool $false;if(!(Same-Map $observed.Map $expected) -or $observed.LogFlags -cne $state.LogFlags){throw 'Protected settings not exactly preserved'}
 Restore-KhatoonIisStates $siteName 'Started' 'Started'
 if(!(Test-KhatoonHttps '127.0.0.1' -RequireReady)){throw 'Post-activation site unhealthy'}
 $observed=Current-Pool $false
 if(!(Same-Map $observed.Map $expected) -or $observed.LogFlags -cne $state.LogFlags -or (Assert-PilotSql $expected).HistoricalVersion -cne $pilot.HistoricalVersion){throw 'Unexpected config or historical evidence change'}
 $stopped=$false
 Write-Host 'PASS: owner-only pilot initiation active; reconciliation and historical evidence unchanged. No bank request was created. Public remains false.'
} catch {
 if($stopped -and $null -ne $original){
  try{
   Stop-KhatoonIis $siteName
   $observed=Current-Pool $false
   if($null -ne $expected -and (Same-Map $observed.Map $expected)){Commit-Two $expected $original}
   elseif(!(Same-Map $observed.Map $original)){throw 'Concurrent config change; manual recovery required'}
   $null=Current-Pool $true
   Restore-KhatoonIisStates $siteName 'Started' 'Started'
   if(!(Test-KhatoonHttps '127.0.0.1' -RequireReady)){throw 'Rollback health failed'}
   Write-Warning 'Prior private pilot initiation disabled and healthy again; no retry.'
  }catch{try{Stop-KhatoonIis $siteName}catch{};Write-Warning 'Rollback not proven; preserve protected snapshot and keep site in maintenance. Manual recovery required.'}
 }
 Write-Error ('Private pilot stopped at '+$stage+'. No provider request, secret values or automatic retry.') -ErrorAction Continue
 exit 1
}
