[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$SafetyHelper,[switch]$ExportPolicy)
$ErrorActionPreference='Stop'
$root='C:\Khatoon\Releases\f6c6151f575c8124c136fa673f7fbcc07c4dd21a\app'
if(-not (Test-Path -LiteralPath (Join-Path $root 'Store.dll') -PathType Leaf)){throw 'Exact released Store.dll is missing'}
# Dot-source ONLY the previously checked maintenance helper from this exact release.
if((Get-FileHash -LiteralPath $SafetyHelper -Algorithm SHA256).Hash -cne '1AF7D15A7EC1E57CD11312099EC15E92E9B9A7D886AB44ED7AB7AB816D22F935'){throw 'Use the unmodified exact maintenance helper only'}
. $SafetyHelper
$m=Get-KhatoonIisManager
$prior=@{}
try {
 $site=$m.Sites['KhatoonPublic'];$pool=$m.ApplicationPools['KhatoonStore']
 if($site.State.ToString() -ne 'Started' -or $pool.State.ToString() -ne 'Started' -or $site.Applications['/'].VirtualDirectories['/'].PhysicalPath -cne $root){throw 'Expected site/pool/path is not active'}
 $col=$pool.GetChildElement('environmentVariables').GetCollection()
 $null=Get-KhatoonReviewedZibalSnapshot $pool $site
 Write-Host 'PASS: existing protected Zibal setup matches guarded private pilot; initiation false/reconciliation true, keys/version/logging checked without displaying values.'
 $connection=Get-KhatoonPoolValue $col 'ConnectionStrings__KhatoonEquipmentDb' -Required
 if($ExportPolicy){
   foreach($key in @('ConnectionStrings__KhatoonEquipmentDb','ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT')){
     $prior[$key]=[Environment]::GetEnvironmentVariable($key,'Process')
   }
   [Environment]::SetEnvironmentVariable('ConnectionStrings__KhatoonEquipmentDb',$connection,'Process')
   [Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT','Production','Process')
   [Environment]::SetEnvironmentVariable('DOTNET_ENVIRONMENT','Production','Process')
   Push-Location $root
   try {
     $output=@(& dotnet.exe '.\Store.dll' '--review-payment-prices' 2>&1)
     if($LASTEXITCODE -ne 0){throw 'Read-only price export failed; inspect privately without printing secret values'}
     $json=@($output | Where-Object {$_ -is [string] -and $_.StartsWith('{"Version":3,')})
     $digest=@($output | Where-Object {$_ -is [string] -and $_ -cmatch '^APPROVED_PRICING_DIGEST=[0-9A-F]{64}$'})
     if($json.Count -ne 1 -or $digest.Count -ne 1){throw 'Unexpected read-only Version3 price export'}
     $json[0];$digest[0]
   }finally{Pop-Location}
   Write-Host 'REVIEW ONLY: Version3 price digest emitted for independent business review; not approved or saved.'
 }
}finally{
 foreach($key in $prior.Keys){[Environment]::SetEnvironmentVariable($key,$prior[$key],'Process')}
 $connection=$null;$m.Dispose()
}
$queries=@'
SET NOCOUNT ON;
SELECT COUNT(*) AS MigrationCount, MAX(MigrationId) AS LastMigration FROM dbo.__EFMigrationsHistory;
SELECT Mode,State,ApplicationOutcome,ReviewReason,AmountIrr,
       CASE WHEN Authority IS NULL THEN 0 ELSE 1 END AS HasAuthority,
       CASE WHEN Reference IS NULL THEN 0 ELSE 1 END AS HasReference,
       COUNT(*) AS AttemptCount
FROM dbo.PaymentAttempts WHERE Mode IN (2,3)
GROUP BY Mode,State,ApplicationOutcome,ReviewReason,AmountIrr,
     CASE WHEN Authority IS NULL THEN 0 ELSE 1 END,
     CASE WHEN Reference IS NULL THEN 0 ELSE 1 END;
SELECT p.PersianName,p.MinimumOrderQuantity,v.RetailPriceIrr,
       COALESCE(SUM(CASE WHEN i.IsActive=1 AND i.IsArchived=0 AND w.IsActive=1 AND w.IsArchived=0 THEN i.OnHandQuantity-i.ReservedQuantity ELSE 0 END),0) AS AvailableStockUnits
FROM dbo.Products p INNER JOIN dbo.ProductVariants v ON v.ProductId=p.Id
LEFT JOIN dbo.InventoryBalances i ON i.ProductVariantId=v.Id
LEFT JOIN dbo.Warehouses w ON w.Id=i.WarehouseId
WHERE p.IsPublished=1 AND p.IsActive=1 AND p.IsArchived=0 AND v.IsActive=1 AND v.IsArchived=0 AND v.RetailPriceIrr>0
AND EXISTS (SELECT 1 FROM dbo.ProductCategories pc JOIN dbo.Categories c ON c.Id=pc.CategoryId WHERE pc.ProductId=p.Id AND c.IsActive=1 AND c.IsArchived=0)
GROUP BY p.PersianName,p.MinimumOrderQuantity,v.Id,v.RetailPriceIrr
ORDER BY p.PersianName,v.Id;
SELECT Name,Kind,FeeIrr,ZeroFeeConfirmed,Nationwide,IsEnabled FROM dbo.DeliveryMethods ORDER BY SortOrder,Id;
'@
& sqlcmd.exe -S '.\SQLEXPRESS' -E -C -b -d KhatoonEquipmentDb -Q $queries
if($LASTEXITCODE -ne 0){throw 'Read-only SQL checks failed'}
foreach($path in @('/','/health/ready','/admin')){
  $code=& curl.exe --resolve ariadamkhatoon.com:443:127.0.0.1 --noproxy '*' --silent --show-error --max-time 15 --output NUL --write-out '%{http_code}' ('https://ariadamkhatoon.com'+$path)
  if($LASTEXITCODE -ne 0 -or ($path -eq '/admin' -and $code -notin @('302','303','401','403')) -or ($path -ne '/admin' -and $code -ne '200')){throw 'Store HTTPS health or anonymous admin guard failed'}
  Write-Host "$path HTTP $code" 
}
# TLS only: GET public gateway origin, no payment route, merchant, authority, reference or identity.
& curl.exe --noproxy '*' --silent --show-error --max-time 20 --output NUL --write-out "Zibal TLS origin HTTP %{http_code}`n" 'https://gateway.zibal.ir/'
if($LASTEXITCODE -ne 0){Write-Warning 'Strict Zibal transport failed; do not activate checkout. Diagnose DNS/CA CRL/OCSP and network path before retrying.'}else{Write-Host 'PASS: strict curl TLS origin transport (not a payment or merchant test).'}
