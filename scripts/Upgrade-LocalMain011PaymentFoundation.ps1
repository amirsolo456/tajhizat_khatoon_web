# Local-only, additive payment foundation; not gateway activation. Defaults to fresh restored copy.
[CmdletBinding()]
param([switch]$ApplyToMain)
$ErrorActionPreference='Stop'
$scoped=@('ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','Catalog__SeedDemoData','Database__ApplyPendingMigrations','CustomerAuth__Provider','ConnectionStrings__KhatoonEquipmentDb')
$prior=@{}
foreach($name in $scoped){$prior[$name]=[Environment]::GetEnvironmentVariable($name,'Process')}
try {
    & (Join-Path $PSScriptRoot 'Upgrade-LocalMain007.ps1') -TargetPhase '011PaymentFoundation' -ApplyToMain:$ApplyToMain
} finally {
    foreach($name in $scoped){[Environment]::SetEnvironmentVariable($name,$prior[$name],'Process')}
}
