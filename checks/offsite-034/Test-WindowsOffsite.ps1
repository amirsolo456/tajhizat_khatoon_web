$ErrorActionPreference='Stop'
if($env:CI -cne 'true' -or $env:KHATOON_OFFSITE_TEST -cne 'synthetic-only'){throw 'Disposable CI only'}
foreach($p in Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.ps1'){
 $tokens=$null;$errors=$null
 $null=[System.Management.Automation.Language.Parser]::ParseFile($p.FullName,[ref]$tokens,[ref]$errors)
 if($errors.Count){throw ('Windows parser failed: '+$p.Name)}
 Write-Host ('PASS Windows PowerShell parser: '+$p.Name)
}
$root=Join-Path $env:RUNNER_TEMP ('KhatoonOffsiteCI-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $root
$process=$null;$tarProcess=$null;$listFile=$null;$held=[Collections.Generic.List[IO.FileStream]]::new()
try {
 $download=Join-Path $root 'age.zip'
 Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/FiloSottile/age/releases/download/v1.4.0/age-v1.4.0-windows-amd64.zip' -OutFile $download
 if((Get-FileHash $download).Hash -cne '127128B0B996B289F83515CF623665C720260CBFBB3546FBF5954E5F50B7B45F'){throw 'Official age ZIP hash mismatch'}
 Expand-Archive -LiteralPath $download -DestinationPath $root
 $AgeExe=Join-Path $root 'age\age.exe';$Inspect=Join-Path $root 'age\age-inspect.exe';$keygen=Join-Path $root 'age\age-keygen.exe'
 foreach($p in @($AgeExe,$Inspect,$keygen)){Unblock-File -LiteralPath $p}
 if((Get-FileHash $AgeExe).Hash -cne '9524968F96E3295FF5366C722AA60270E6833F3E4F6886660558FBA34FC377A7' -or (Get-FileHash $Inspect).Hash -cne '729E5DD4E04D785E51A9CD72F383478479252163CFCCB0ABBF600362A0630BA0' -or (Get-FileHash $keygen).Hash -cne '79A2C0A7BE8146525A883CE1E2614289F158BC33607E4D5D7F9B4CAD6056EF43'){throw 'Official age binaries mismatch'}
 $key=Join-Path $root 'synthetic-key.txt';& $keygen -o $key
 if($LASTEXITCODE -ne 0){throw 'Synthetic keygen failed'}
 $recipient=[string](& $keygen -y $key)
 if($LASTEXITCODE -ne 0 -or $recipient -cnotmatch '^age1pq1[023456789acdefghjklmnpqrstuvwxyz]{1000,4000}$'){throw 'PQ key invalid'}
 $bundle=Join-Path $root 'synthetic';$outRoot=Join-Path $root 'cipher-only';$null=New-Item -ItemType Directory $bundle,$outRoot,(Join-Path $bundle 'media')
 [IO.File]::WriteAllText((Join-Path $bundle 'database.bak'),'Synthetic only - no customer data')
 [IO.File]::WriteAllText((Join-Path $bundle 'media\0123456789abcdef0123456789abcdef.webp'),'Synthetic media')
 [IO.File]::WriteAllText((Join-Path $bundle 'manifest.json'),'{}')
 [IO.File]::WriteAllText((Join-Path $bundle 'COMPLETE'),'Synthetic verification marker')
 $entries=@(Get-ChildItem -LiteralPath $bundle -File -Recurse | ForEach-Object {[pscustomobject]@{Path=$_.FullName.Substring($bundle.Length+1).Replace('\','/');Sha256=(Get-FileHash $_.FullName).Hash}})
 # Use actual encryption implementation, extracted solely from checked-in operator wrapper.
 # Production helper path/SQL/ACL guards are not bypassed in the wrapper itself.
 $source=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'New-KhatoonEncryptedOffsiteCopy.ps1'));$start=$source.IndexOf(' $tarExe=Join-Path');$end=$source.IndexOf(' $process.Dispose();$process=$null',$start)
 if($start -lt 0 -or $end -le $start){throw 'Exact tested source block unavailable'}
 $block=[scriptblock]::Create($source.Substring($start,$end-$start+' $process.Dispose();$process=$null'.Length))
 function Get-KhatoonFilePath($r,$rel){$p=[IO.Path]::GetFullPath((Join-Path $r $rel));if(!$p.StartsWith($r+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Fixture escape'};return $p}
 function Assert-KhatoonPathChain($p){if((Get-Item -LiteralPath $p).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Fixture reparse'}}
 function Assert-KhatoonPrivateAcl($p){if(-not $p.StartsWith($bundle+'\',[StringComparison]::OrdinalIgnoreCase) -and $p -cne ($partial+'.names')){throw 'Fixture path mismatch'}}
 Add-Type -AssemblyName System.IO.Compression
 Add-Type -AssemblyName System.IO.Compression.FileSystem
 $partial=Join-Path $outRoot 'synthetic.tar.age.partial';. $block
 if(@(Get-ChildItem $outRoot -Force).Count -ne 1 -or !(Test-Path -LiteralPath $partial)){throw 'Unexpected plaintext output'}
 $format=((& $Inspect --json $partial) -join "`n")|ConvertFrom-Json
 if($LASTEXITCODE -ne 0 -or $format.postquantum -cne 'yes' -or $format.stanza_types[0] -cne 'mlkem768x25519'){throw 'Unexpected PQ cipher'}
 $restore=Join-Path $root 'verified-restore.tar';& $AgeExe -d -i $key -o $restore $partial
 if($LASTEXITCODE -ne 0){throw 'Synthetic decrypt failed'}
 $restoredRoot=Join-Path $root 'restored';$null=New-Item -ItemType Directory $restoredRoot
 $tar=Join-Path $env:SystemRoot 'System32\tar.exe'
 & $tar -xf $restore -C $restoredRoot
 if($LASTEXITCODE -ne 0){throw 'Synthetic restore tar extraction failed'}
 $restoredFiles=@(Get-ChildItem -LiteralPath $restoredRoot -File -Recurse)
 if($restoredFiles.Count -ne $entries.Count){throw 'TAR entry count'}
 foreach($entry in $entries){$f=Join-Path $restoredRoot $entry.Path;if(!(Test-Path -LiteralPath $f -PathType Leaf) -or (Get-FileHash $f).Hash -cne $entry.Sha256){throw 'Entry hash mismatch'}}
 Write-Host 'PASS actual Windows wrapper encryption block: trusted system tar through age stdin, only ciphertext on source, authenticated restore matches every entry'
 $bad=Join-Path $root 'corrupt.age';$bits=[IO.File]::ReadAllBytes($partial);$bits[$bits.Length-20]=$bits[$bits.Length-20] -bxor 1;[IO.File]::WriteAllBytes($bad,$bits)
 $old=$ErrorActionPreference;$ErrorActionPreference='Continue';try{& $AgeExe -d -i $key -o (Join-Path $root 'rejected.zip') $bad 2>$null;$exit=$LASTEXITCODE}finally{$ErrorActionPreference=$old}
 if($exit -eq 0){throw 'Tampered ciphertext accepted'};Write-Host 'PASS tampered ciphertext refused'
 # Exercise public wrapper prerequisite guards with synthetic inputs; no SQL or provider connection.
 foreach($script in @('New-KhatoonEncryptedOffsiteCopy.ps1','Review-V3-Policy.ps1','Enable-ReviewedPrivatePilot.ps1','ReadOnly-PostDeployPayment.ps1')){
  $path=Join-Path $PSScriptRoot $script
  if($script -eq 'New-KhatoonEncryptedOffsiteCopy.ps1'){$arguments=@('-BackupRoot',$bundle,'-BundlePath',$bundle,'-ExportRoot',$outRoot,'-ExactBackupHelper',(Join-Path $bundle 'manifest.json'),'-AgeExe',$AgeExe,'-AgeInspectExe',$Inspect,'-RecipientFile',$key,'-ApprovedRecipientFileSha256',('0'*64))}
  else{$arguments=@('-SafetyHelper',(Join-Path $bundle 'manifest.json'));if($script -eq 'Enable-ReviewedPrivatePilot.ps1'){$arguments+=@('-BackupHelper',(Join-Path $bundle 'manifest.json'))}}
  $old=$ErrorActionPreference;$ErrorActionPreference='Continue';try{& powershell.exe -NoProfile -File $path @arguments 2>$null | Out-Null;$exit=$LASTEXITCODE}finally{$ErrorActionPreference=$old}
  if($exit -eq 0){throw ('Unsafe prerequisite accepted: '+$script)}
  Write-Host ('PASS bad reviewed-helper guard: '+$script)
 }
}catch{
 if($null -ne $tarProcess -and $tarProcess.HasExited){Write-Host ('Synthetic tar exit=' + $tarProcess.ExitCode);try{$msg=$tarError.GetAwaiter().GetResult();Write-Host ('Synthetic tar category=' + $(if($msg -match 'No such file'){ 'Missing path' }elseif($msg -match 'Permission denied'){ 'Access denied' }else{'Other error'}))}catch{}}
 if($null -ne $process -and $process.HasExited){Write-Host ('Synthetic age exit=' + $process.ExitCode);try{Write-Host ('Synthetic age stderr=' + $stderr.GetAwaiter().GetResult())}catch{}}
 Write-Host ('Synthetic failure exact type=' + $_.Exception.GetType().FullName + ' line=' + $_.InvocationInfo.ScriptLineNumber + ' message=' + $_.Exception.Message)
 throw
}finally{
 foreach($h in $held){try{$h.Dispose()}catch{}}
 if($null -ne $tarProcess){try{if(!$tarProcess.HasExited){$tarProcess.Kill();$tarProcess.WaitForExit()}}catch{};try{$tarProcess.Dispose()}catch{}}
 if($null -ne $process){try{if(!$process.HasExited){$process.Kill();$process.WaitForExit()}}catch{};try{$process.Dispose()}catch{}}
 if($null -ne $listFile){try{[IO.File]::Delete($listFile)}catch{}}
 if($root.StartsWith($env:RUNNER_TEMP+'\KhatoonOffsiteCI-',[StringComparison]::OrdinalIgnoreCase)){Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue}
}
