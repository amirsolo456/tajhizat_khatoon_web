# Windows PowerShell 5.1 SQL client regression; disposable GitHub runner only.
$ErrorActionPreference='Stop'
if($env:KHATOON_INTEGRATION_TEST -cne 'disposable-ci' -or $PSVersionTable.PSEdition -cne 'Desktop'){throw 'Disposable Windows PowerShell 5.1 only.'}
$wrapper=Join-Path $PSScriptRoot 'Deploy-KhatoonSchemaUpgrade25.ps1'
$tokens=$null;$errors=$null
$ast=[System.Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Production wrapper parser errors.'}
$f=@($ast.FindAll({param($n)$n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq 'Assert-StockSqlPrincipal'},$true))
if($f.Count -ne 1){throw 'Expected exactly one production SQL principal function.'}
$source=$f[0].Extent.Text
$ctor='$cs=[System.Data.SqlClient.SqlConnectionStringBuilder]::new()'
$canonical='$cs[''Data Source'']=$sqlInstance;$cs[''Initial Catalog'']=$database;$cs[''Integrated Security'']=$true;$cs[''Encrypt'']=$true;$cs[''TrustServerCertificate'']=$true'
$legacy='$cs.DataSource=$sqlInstance;$cs.InitialCatalog=$database;$cs.IntegratedSecurity=$true;$cs.Encrypt=$true;$cs.TrustServerCertificate=$true'
if([regex]::Matches($source,[regex]::Escape($ctor)).Count -ne 1 -or [regex]::Matches($source,[regex]::Escape($canonical)).Count -ne 1 -or $source.Contains($legacy)){throw 'Production wrapper does not use exact reviewed canonical SQL keywords.'}
$sqlInstance='(localdb)\MSSQLLocalDB';$database='master'
# Evaluate only the exact production SQL builder lines, not the wrapper or role logic.
. ([scriptblock]::Create($ctor+[Environment]::NewLine+$canonical))
if($cs['Data Source'] -cne $sqlInstance -or $cs['Initial Catalog'] -cne $database -or -not $cs['Integrated Security'] -or -not $cs['Encrypt'] -or -not $cs['TrustServerCertificate']){throw 'Canonical SQL builder did not preserve production settings.'}
Write-Host 'PASS: actual Windows PowerShell 5.1 evaluates all canonical production SQL builder indexers.'
# Reproduce the old syntax if this adapter version routes it to dictionary keys.
try{$legacyBuilder=[System.Data.SqlClient.SqlConnectionStringBuilder]::new();$legacyBuilder.DataSource=$sqlInstance;$legacyBuilder.InitialCatalog=$database;Write-Host 'INFO: this runner accepted legacy property syntax; canonical proof remains valid.'}
catch {$ex=$_.Exception;while($null -ne $ex.InnerException){$ex=$ex.InnerException};if($ex -is [ArgumentException]){Write-Host 'PASS: legacy property syntax reproduced ArgumentException on Windows PowerShell.'}else{Write-Host 'INFO: legacy property syntax rejected by Windows adapter.'}}
# Start isolated LocalDB, never contact any real host. LocalDB uses named pipes;
# this fixture alone uses Encrypt=false, after asserting the real production value.
& sqllocaldb.exe start MSSQLLocalDB
if($LASTEXITCODE -ne 0){throw 'Disposable LocalDB startup failed.'}
$cs['Encrypt']=$false;$cs['Connect Timeout']=10
$connection=[System.Data.SqlClient.SqlConnection]::new($cs.ToString())
try{
 $connection.Open()
 $command=$connection.CreateCommand();$command.CommandTimeout=15
 $command.CommandText="SELECT CONVERT(int,CASE WHEN DB_NAME()=N'master' AND @proof=1 AND SERVERPROPERTY('IsLocalDB')=1 THEN 1 ELSE 0 END);"
 $null=$command.Parameters.Add('@proof',[Data.SqlDbType]::Int);$command.Parameters['@proof'].Value=1
 if($command.ExecuteScalar() -ne 1){throw 'Real Windows LocalDB parameterized read-only query failed.'}
 Write-Host 'PASS: corrected SQL client connects to actual isolated Windows LocalDB and executes a parameterized read-only query.'
}finally{$connection.Dispose()}
