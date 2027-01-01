# Prepare only one encrypted local transport file. No network transfer, key generation,
# recovery, database mutation, or deletion of any source backup.
[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][string]$BackupRoot,
 [Parameter(Mandatory=$true)][string]$BundlePath,
 [Parameter(Mandatory=$true)][string]$ExportRoot,
 [Parameter(Mandatory=$true)][string]$ExactBackupHelper,
 [Parameter(Mandatory=$true)][string]$AgeExe,
 [Parameter(Mandatory=$true)][string]$AgeInspectExe,
 [Parameter(Mandatory=$true)][string]$RecipientFile,
 [Parameter(Mandatory=$true)][ValidatePattern('^[A-F0-9]{64}$')][string]$ApprovedRecipientFileSha256
)
$ErrorActionPreference='Stop'
$stage='Prerequisites';$mutex=$null;$process=$null;$tarProcess=$null;$listFile=$null;$held=[Collections.Generic.List[IO.FileStream]]::new()
try {
 if((Get-FileHash -LiteralPath $ExactBackupHelper -Algorithm SHA256).Hash -cne '9E36FBC470A91C6A109E911F5BE96F0FDA35383289017F152C615B5FAEE39754'){throw 'Exact reviewed backup helper required'}
 . $ExactBackupHelper
 foreach($file in @($AgeExe,$AgeInspectExe,$RecipientFile)){
   if($file -notmatch '^[A-Za-z]:\\' -or $file.Substring(2).Contains(':') -or $file -match '(^|\\)\.\.?($|\\)|[\x00-\x1f*?"<>|]' -or !(Test-Path -LiteralPath $file -PathType Leaf)){throw 'Ordinary absolute local files required'}
   Assert-KhatoonPathChain $file; $null=Get-KhatoonFixedDrive $file
 }
 if((Get-KhatoonHash $AgeExe) -cne '9524968F96E3295FF5366C722AA60270E6833F3E4F6886660558FBA34FC377A7' -or (Get-KhatoonHash $AgeInspectExe) -cne '729E5DD4E04D785E51A9CD72F383478479252163CFCCB0ABBF600362A0630BA0'){throw 'Verified age v1.4.0 Windows binaries required'}
 if((Get-Item -LiteralPath $RecipientFile).Length -gt 8192 -or (Get-KhatoonHash $RecipientFile) -cne $ApprovedRecipientFileSha256){throw 'Recipient file differs from independent owner approval'}
 $recipient=[IO.File]::ReadAllText($RecipientFile).Trim()
 if($recipient -cnotmatch '^age1pq1[023456789acdefghjklmnpqrstuvwxyz]{1000,4000}$'){throw 'Only one native post-quantum public age recipient is accepted'}
 $BackupRoot=Get-KhatoonRoot $BackupRoot $true
 $bundle=Get-KhatoonRoot $BundlePath $true
 $outRoot=Get-KhatoonRoot $ExportRoot $true
 if((Test-KhatoonWithin $BackupRoot $outRoot) -or (Test-KhatoonWithin $outRoot $BackupRoot)){throw 'Private export and backup roots must remain disjoint'}
 if(!([IO.Path]::GetDirectoryName($bundle)).Equals($BackupRoot,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path -Leaf $bundle) -cnotmatch '^KhatoonEquipmentDb_\d{8}T\d{6}Z_[a-f0-9]{32}$'){throw 'Expected complete named backup directly below private root'}
 $mutex=Get-KhatoonMutex $BackupRoot
 $stage='VerifyExistingBundle'
 $server=Get-KhatoonServer '.\SQLEXPRESS' $false
 $manifest=Read-KhatoonManifest $bundle '.\SQLEXPRESS' 'KhatoonEquipmentDb' $server
 Assert-KhatoonExpectedHistory @($manifest.MigrationHistory) @(Get-KhatoonExpectedHistory $null)
 # This validates all portable files and completion evidence; it does not touch the live database.
 # Run Test-KhatoonBackup.ps1 separately against the chosen bundle beforehand to establish a fresh independent restore.
 $entries=@([pscustomobject]@{Path='manifest.json';Sha256=(Get-KhatoonHash (Join-Path $bundle 'manifest.json'))},
   [pscustomobject]@{Path='COMPLETE';Sha256=(Get-KhatoonHash (Join-Path $bundle 'COMPLETE'))},
   $manifest.SqlBackup)+@($manifest.MediaFiles)
 $bytes=[decimal]0
 foreach($entry in $entries){$bytes+=(Get-Item -LiteralPath (Get-KhatoonFilePath $bundle ([string]$entry.Path))).Length}
 Assert-KhatoonCapacity $outRoot ($bytes+64MB)
 $name=(Split-Path -Leaf $bundle)+'_'+[Guid]::NewGuid().ToString('N')+'.tar.age'
 $final=Join-Path $outRoot $name;$partial=$final+'.partial'
 if((Test-Path -LiteralPath $partial) -or (Test-Path -LiteralPath $final)){throw 'Unique output collision'}
 $stage='EncryptStream'
 $tarExe=Join-Path $env:SystemRoot 'System32\tar.exe'
 if(!(Test-Path -LiteralPath $tarExe -PathType Leaf)){throw 'Windows system tar unavailable'}
 Assert-KhatoonPathChain $tarExe
 if($entries.Count -gt 2000){throw 'Too many input files for reviewed held-handle export'}
 $names=[Collections.Generic.List[string]]::new()
 foreach($entry in $entries){
   $relative=[string]$entry.Path
   if($relative -cnotmatch '^(?:manifest\.json|COMPLETE|database\.bak|media/(?:[a-f0-9]{32}(?:-thumb)?\.webp|videos/[a-f0-9]{32}(?:\.mp4|-poster\.png)))$'){throw 'Unexpected portable input filename'}
   $source=Get-KhatoonFilePath $bundle $relative
   Assert-KhatoonPathChain $source;Assert-KhatoonPrivateAcl $source
   $sourceStream=[IO.File]::Open($source,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
   $held.Add($sourceStream)
   $sha=[Security.Cryptography.SHA256]::Create()
   try{$actual=[BitConverter]::ToString($sha.ComputeHash($sourceStream)).Replace('-','')}finally{$sha.Dispose()}
   if($actual -cne [string]$entry.Sha256){throw 'Source digest changed'}
   $names.Add($relative)
 }
 $psi=[Diagnostics.ProcessStartInfo]::new()
 $psi.FileName=$AgeExe
 # Recipient is public, never the owner's private identity. No shell is invoked.
 $psi.Arguments='-r '+$recipient+' -o "'+$partial+'"'
 $psi.UseShellExecute=$false;$psi.CreateNoWindow=$true
 $psi.RedirectStandardInput=$true;$psi.RedirectStandardError=$true
 $psi.EnvironmentVariables['AGE_PQC_REQUIRED']='YES'
 $process=[Diagnostics.Process]::Start($psi)
 if($null -eq $process){throw 'Encryption process did not start'}
 $stderr=$process.StandardError.ReadToEndAsync()
 # Windows .NET Framework ZipArchive requires seeking at teardown. Use trusted
 # system bsdtar as a binary producer instead; no plaintext archive is created.
 $tpsi=[Diagnostics.ProcessStartInfo]::new()
 # Windows bsdtar's -T - stdin mode is unreliable; provide a private
 # ASCII metadata-only filename list (never plaintext backup data).
 $listFile=$partial+'.names'
 $listing=[Text.Encoding]::ASCII.GetBytes(($names -join "`n")+"`n")
 $listStream=[IO.File]::Open($listFile,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
 try{$listStream.Write($listing,0,$listing.Length);$listStream.Flush($true)}finally{$listStream.Dispose()}
 Assert-KhatoonPathChain $listFile;Assert-KhatoonPrivateAcl $listFile
 $tpsi.FileName=$tarExe;$tpsi.Arguments='-cf - -C "'+$bundle+'" -T "'+$listFile+'"'
 $tpsi.UseShellExecute=$false;$tpsi.CreateNoWindow=$true
 $tpsi.RedirectStandardInput=$false;$tpsi.RedirectStandardOutput=$true;$tpsi.RedirectStandardError=$true
 $tarProcess=[Diagnostics.Process]::Start($tpsi)
 if($null -eq $tarProcess){throw 'Archive process did not start'}
 $tarError=$tarProcess.StandardError.ReadToEndAsync()
 $tarProcess.StandardOutput.BaseStream.CopyTo($process.StandardInput.BaseStream)
 $process.StandardInput.BaseStream.Close()
 if(!$tarProcess.WaitForExit(600000) -or !$process.WaitForExit(600000)){throw 'Archive/encryption timeout'}
 $null=$tarError.GetAwaiter().GetResult();$null=$stderr.GetAwaiter().GetResult()
 if($tarProcess.ExitCode -ne 0 -or $process.ExitCode -ne 0){throw 'Archive/encryption failed'}
 $tarProcess.Dispose();$tarProcess=$null
 [IO.File]::Delete($listFile);$listFile=$null
 $process.Dispose();$process=$null
 Assert-KhatoonPathChain $partial;Assert-KhatoonPrivateAcl $partial
 if((Get-Item -LiteralPath $partial).Length -le 0){throw 'Encrypted transport empty'}
 $stage='VerifyCipherAndSource'
 $inspection=@(& $AgeInspectExe --json $partial 2>&1)
 if($LASTEXITCODE -ne 0){throw 'Ciphertext inspection failed'}
 $shape=($inspection -join "`n") | ConvertFrom-Json
 if($shape.version -cne 'age-encryption.org/v1' -or $shape.postquantum -cne 'yes' -or @($shape.stanza_types).Count -ne 1 -or $shape.stanza_types[0] -cne 'mlkem768x25519'){throw 'Unexpected encryption format'}
 $null=Read-KhatoonManifest $bundle '.\SQLEXPRESS' 'KhatoonEquipmentDb' $server
 $digest=Get-KhatoonHash $partial
 [IO.File]::Move($partial,$final)
 if((Get-KhatoonHash $final) -cne $digest){throw 'Encrypted transport digest changed'}
 Write-Output ([pscustomobject]@{Status='LocalEncryptedCopyOnly';Path=$final;Sha256=$digest;Bytes=(Get-Item -LiteralPath $final).Length;RecipientFileSha256=$ApprovedRecipientFileSha256;SourceManifestSha256=[string]$entries[0].Sha256})
 Write-Host 'NOT an offsite or restore success: transfer ciphertext only to independently approved destination, verify hash and authenticate/decrypt on a separate owner-controlled device with the private identity.'
} catch {
 Write-Error ('Offsite preparation stopped at '+$stage+'. Source backup retained; any partial encrypted output must not be used. No secret values printed.') -ErrorAction Continue
 exit 1
} finally {
 foreach($h in $held){try{$h.Dispose()}catch{}}
 if($null -ne $tarProcess){try{if(!$tarProcess.HasExited){$tarProcess.Kill();$tarProcess.WaitForExit()}}catch{};try{$tarProcess.Dispose()}catch{}}
 if($null -ne $process){try{if(!$process.HasExited){$process.Kill();$process.WaitForExit()}}catch{};try{$process.Dispose()}catch{}}
 if($null -ne $listFile){try{[IO.File]::Delete($listFile)}catch{}}
 if($null -ne $mutex){Close-KhatoonMutex $mutex}
}
