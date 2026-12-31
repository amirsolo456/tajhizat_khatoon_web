# Explicit local-only display name migration. Defaults to fresh restored rehearsal, never applies to main without switch.
[CmdletBinding()]
param([switch]$ApplyToMain)
$ErrorActionPreference='Stop'
$scoped=@('ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','Catalog__SeedDemoData','Database__ApplyPendingMigrations','CustomerAuth__Provider','ConnectionStrings__KhatoonEquipmentDb')
$prior=@{}
foreach($name in $scoped){$prior[$name]=[Environment]::GetEnvironmentVariable($name,'Process')}
try {
    & (Join-Path $PSScriptRoot 'Upgrade-LocalMain007.ps1') -TargetPhase '010DisplayName' -ApplyToMain:$ApplyToMain
} finally {
    foreach($name in $scoped){[Environment]::SetEnvironmentVariable($name,$prior[$name],'Process')}
}
