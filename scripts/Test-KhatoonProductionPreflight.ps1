[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$SiteName,
    [Parameter(Mandatory=$true)][string]$ExpectedPhysicalPath,
    [Parameter(Mandatory=$true)][string]$MediaPath,
    [Parameter(Mandatory=$true)][string]$SqlInstance,
    [Parameter(Mandatory=$true)][string]$SqlServiceName,
    [string]$Database='KhatoonEquipmentDb',
    [Parameter(Mandatory=$true)][string]$ExpectedHistoryPath,
    [string]$HealthIp='127.0.0.1',
    [switch]$TrustLocalSqlCertificate
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'KhatoonProductionReleaseSafety.ps1')
try{
    $historyFile=Assert-KhatoonOrdinaryPath $ExpectedHistoryPath -Leaf
    if((Get-Item -LiteralPath $historyFile).Length -gt 65536){Stop-KhatoonSafety 'Expected migration history marker is oversized.'}
    $history=@(Read-KhatoonHistoryText (Get-Content -LiteralPath $historyFile -Raw -Encoding UTF8))
    Assert-KhatoonLocalHealthIp $HealthIp
    $state=Get-KhatoonPreflight $SiteName $ExpectedPhysicalPath $MediaPath $SqlInstance $SqlServiceName $Database $history -TrustLocalSqlCertificate:$TrustLocalSqlCertificate
    if($state.SiteState -eq 'Started' -and $state.PoolState -eq 'Started'){
        if(-not (Test-KhatoonHttps $HealthIp)){Stop-KhatoonSafety 'Current canonical HTTPS storefront or anonymous admin guard failed.'}
        Write-Host 'PASS: existing storefront HTTPS and anonymous admin guard.'
    }else{Write-Host 'NOTICE: existing website/pool is not both running; startup probes deferred. No service state changed.'}
    Write-Host 'PASS: exact isolated IIS site/pool and path, TLS certificate, automatic Windows services, ASP.NET runtime, protected configuration presence, persistent paths, local SQL identity and exact migration history.'
    Write-Host 'Read-only preflight completed; no settings, files, database, domain, service or provider changed.'
}catch{
    throw (Get-KhatoonSafeError $_)
}
