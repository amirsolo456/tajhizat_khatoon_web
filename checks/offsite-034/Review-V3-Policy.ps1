[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$SafetyHelper)
$ErrorActionPreference='Stop'
$root='C:\Khatoon\Releases\f6c6151f575c8124c136fa673f7fbcc07c4dd21a\app'
if((Get-FileHash -LiteralPath $SafetyHelper -Algorithm SHA256).Hash -cne '1AF7D15A7EC1E57CD11312099EC15E92E9B9A7D886AB44ED7AB7AB816D22F935'){throw 'Exact reviewed helper required'}
. $SafetyHelper
$prior=@{};$m=Get-KhatoonIisManager
try {
 $site=$m.Sites['KhatoonPublic'];$pool=$m.ApplicationPools['KhatoonStore']
 if($site.State.ToString() -ne 'Started' -or $pool.State.ToString() -ne 'Started' -or $site.Applications['/'].VirtualDirectories['/'].PhysicalPath -cne $root){throw 'Exact live release required'}
 $null=Get-KhatoonReviewedZibalSnapshot $pool $site
 $col=$pool.GetChildElement('environmentVariables').GetCollection()
 $connection=Get-KhatoonPoolValue $col 'ConnectionStrings__KhatoonEquipmentDb' -Required
 foreach($key in @('ConnectionStrings__KhatoonEquipmentDb','ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT')){$prior[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}
 [Environment]::SetEnvironmentVariable('ConnectionStrings__KhatoonEquipmentDb',$connection,'Process')
 [Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT','Production','Process')
 [Environment]::SetEnvironmentVariable('DOTNET_ENVIRONMENT','Production','Process')
 Push-Location $root
 try{$output=@(& dotnet.exe '.\Store.dll' '--review-payment-prices' 2>&1);if($LASTEXITCODE -ne 0){throw 'Price export failed; do not print raw errors'}}finally{Pop-Location}
 $json=@($output | Where-Object {$_ -is [string] -and $_.StartsWith('{"Version":3,')})
 $digest=@($output | Where-Object {$_ -is [string] -and $_ -cmatch '^APPROVED_PRICING_DIGEST=[0-9A-F]{64}$'})
 if($json.Count -ne 1 -or $digest.Count -ne 1){throw 'Expected exact V3 policy not returned'}
 $doc=$json[0] | ConvertFrom-Json
 if($doc.Version -ne 3 -or $doc.PricingRule -cne 'LastEffectiveTierContinues;MinimumOrderUnitReference'){throw 'Unexpected pricing rule'}
 Write-Host 'REVIEW ONLY: non-customer business catalog. All prices shown in Toman; raw integer IRR also listed.'
 foreach($product in @($doc.Products)){
   Write-Host ('Product: '+$product.PersianName+' | '+$product.Slug+' | MOQ='+$product.MinimumOrderQuantity+' | Published='+$product.IsPublished+' Active='+$product.IsActive+' Archived='+$product.IsArchived)
   foreach($variant in @($doc.Variants | Where-Object ProductId -eq $product.Id)){
     Write-Host ('  Variant: '+$variant.Sku+' | Model='+$variant.Model+' Color='+$variant.Color+' Capacity='+$variant.Capacity+' Power='+$variant.Power+' Size='+$variant.Size+' | Retail Toman='+([decimal]$variant.RetailPriceIrr/10)+' IRR='+$variant.RetailPriceIrr+' | Active='+$variant.IsActive+' Archived='+$variant.IsArchived)
     foreach($tier in @($doc.Tiers | Where-Object ProductVariantId -eq $variant.Id)){
       $max=if($null -eq $tier.MaximumQuantity){'unbounded'}else{[string]$tier.MaximumQuantity}
       Write-Host ('    Tier: '+$tier.MinimumQuantity+'..'+$max+' | Toman='+([decimal]$tier.PriceIrr/10)+' IRR='+$tier.PriceIrr+' | From='+$tier.ValidFromUtc+' To='+$tier.ValidToUtc+' Active='+$tier.IsActive+' Archived='+$tier.IsArchived)
     }
     foreach($attribute in @($doc.Attributes | Where-Object ProductVariantId -eq $variant.Id)){
       Write-Host ('    Attribute: '+$attribute.DefinitionName+'='+$attribute.Value+' | Active='+$attribute.DefinitionActive+'/'+$attribute.IsActive+' Archived='+$attribute.DefinitionArchived+'/'+$attribute.IsArchived)
     }
   }
 }
 foreach($method in @($doc.Methods)){
   $fee=if($null -eq $method.FeeIrr){'manual'}else{([decimal]$method.FeeIrr/10).ToString()+' Toman / '+$method.FeeIrr+' IRR'}
   Write-Host ('Delivery: '+$method.Name+' | Kind='+$method.Kind+' Fee='+$fee+' ZeroConfirmed='+$method.ZeroFeeConfirmed+' Nationwide='+$method.Nationwide+' Enabled='+$method.IsEnabled+' | Instructions='+$method.Instructions)
   foreach($coverage in @($doc.Coverage | Where-Object DeliveryMethodId -eq $method.Id)){Write-Host ('  Coverage: '+$coverage.ProvinceKey+'/'+$coverage.CityKey)}
 }
 $digest[0].Replace('APPROVED_PRICING_DIGEST=','CANDIDATE_V3_DIGEST=')
 Write-Host 'Candidate only: independently compare complete policy against business records, do not automatically approve. No checkout or config changed.'
}finally{
 foreach($key in $prior.Keys){[Environment]::SetEnvironmentVariable($key,$prior[$key],'Process')}
 $connection=$null;$m.Dispose()
}
