$ErrorActionPreference='Stop'
if($env:CI -cne 'true' -or $env:KHATOON_EVIDENCE_FIXTURE -cne 'synthetic-only'){throw 'Disposable CI only'}
$root=Join-Path $env:RUNNER_TEMP ('KhatoonEvidenceCI-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $root
try {
 $helper=Join-Path $PSScriptRoot 'KhatoonProductionReleaseSafety.compact.ps1'
 $t=$null;$e=$null;$null=[System.Management.Automation.Language.Parser]::ParseFile($helper,[ref]$t,[ref]$e)
 if($e.Count){throw 'Windows parser failed'}
 . $helper
 $script:KhatoonRoot=$root
 $releases=Join-Path $root 'Releases';$commit='f6c6151f575c8124c136fa673f7fbcc07c4dd21a';$release=Join-Path $releases $commit;$app=Join-Path $release 'app'
 $null=New-Item -ItemType Directory -Path $app -Force
 foreach($file in @('Store.dll','Store.deps.json','Store.runtimeconfig.json','web.config','appsettings.json')){[IO.File]::WriteAllText((Join-Path $app $file),'synthetic '+$file)}
 [IO.File]::WriteAllText((Join-Path $release 'BUILD_COMMIT.txt'),$commit)
 [IO.File]::WriteAllLines((Join-Path $release 'MIGRATION_HISTORY.txt'),[string[]]$script:KhatoonExpectedHistory)
 $history=@(Get-Content -LiteralPath (Join-Path $release 'MIGRATION_HISTORY.txt'))
 if($history.Count -ne 24){throw 'Expected decorated history'}
 # Explicit extra ETS payload proves casts do not carry the object graph.
 $history[0]=Add-Member -InputObject $history[0] -MemberType NoteProperty -Name SyntheticLargeMetadata -Value ('x'*100000) -PassThru
 $old=@{MigrationHistory=@($history)}|ConvertTo-Json -Depth 6
 if([Text.Encoding]::UTF8.GetByteCount($old) -le 65536){throw 'Expected old serializer to retain extended metadata'}
 Write-Host ('PASS reproduced old oversized metadata bytes='+[Text.Encoding]::UTF8.GetByteCount($old))
 Write-KhatoonReleaseEvidence $release $commit $history ('A'*64) '123456'
 $marker=Join-Path $release 'DEPLOYMENT-VERIFIED.json';$size=(Get-Item -LiteralPath $marker).Length
 if($size -gt 65536 -or $size -lt 100){throw 'Corrected marker size invalid'}
 $parsed=Get-Content -LiteralPath $marker -Raw -Encoding UTF8|ConvertFrom-Json
 if(@($parsed.MigrationHistory).Count -ne 24 -or @($parsed.MigrationHistory|Where-Object {$_ -isnot [string]}).Count -ne 0){throw 'Marker history nonprimitive'}
 if(!(Test-KhatoonPreviousCompatibility $app $script:KhatoonExpectedHistory)){throw 'Actual compatibility helper rejected corrected marker'}
 Write-Host ('PASS corrected primitive marker bytes='+$size+' and actual compatible prior guard')
 # Tamper a synthetic file and ensure compatibility remains fail closed.
 Add-Content -LiteralPath (Join-Path $app 'Store.dll') -Value 'tampered'
 if(Test-KhatoonPreviousCompatibility $app $script:KhatoonExpectedHistory){throw 'Tampered file accepted'}
 Write-Host 'PASS previous compatibility still rejects changed executable bytes'
}finally{if($root.StartsWith($env:RUNNER_TEMP+'\KhatoonEvidenceCI-',[StringComparison]::OrdinalIgnoreCase)){Remove-Item -LiteralPath $root -Recurse -Force}}
exit 0
