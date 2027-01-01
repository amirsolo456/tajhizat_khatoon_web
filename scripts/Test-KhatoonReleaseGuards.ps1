# Disposable guard tests only. Never imports WebAdministration, contacts SQL,
# launches Store, touches C:\Khatoon or calls production IIS.
$ErrorActionPreference='Stop'
if($env:KHATOON_INTEGRATION_TEST -cne 'disposable-ci'){throw 'Disposable CI guard tests only.'}
. (Join-Path $PSScriptRoot 'KhatoonProductionReleaseSafety.ps1')
Add-Type -AssemblyName System.IO.Compression -ErrorAction Stop
$root=Join-Path ([IO.Path]::GetTempPath()) ('KhatoonReleaseGuards_'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $root
$commit='0123456789abcdef0123456789abcdef01234567'
$history=@($script:KhatoonExpectedHistory)
function Reject([string]$Label,[scriptblock]$Action) {
    $rejected=$false
    try{& $Action}catch{
        if(-not $_.Exception.Message.StartsWith('Khatoon safety: ',[StringComparison]::Ordinal)){throw}
        $rejected=$true
    }
    if(-not $rejected){throw "Expected guarded refusal: $Label"}
}
function WriteUtf8([string]$Path,[string]$Text) {
    [IO.File]::WriteAllText($Path,$Text,[Text.UTF8Encoding]::new($false))
}
function MockZip([string]$Name,[string]$Extra,[int]$Attributes=0,[switch]$WrongMarker,[switch]$OmitHistory) {
    $zip=Join-Path $root ($Name+'.zip')
    $stream=[IO.File]::Open($zip,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{
        $a=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
        try{
            $files=[ordered]@{
                'BUILD_COMMIT.txt'=$(if($WrongMarker){'ffffffffffffffffffffffffffffffffffffffff'}else{$commit})
                'app/Store.dll'='synthetic fixture only'
                'app/Store.deps.json'='{}'
                'app/Store.runtimeconfig.json'='{}'
                'app/web.config'='<configuration/>'
                'app/appsettings.json'='{}'
                'app/wwwroot/theme.css'='/* synthetic fixture only */'
            }
            if(-not $OmitHistory){$files['MIGRATION_HISTORY.txt']=$history -join [char]10}
            foreach($key in $files.Keys){
                $e=$a.CreateEntry($key)
                $w=[IO.StreamWriter]::new($e.Open(),[Text.UTF8Encoding]::new($false))
                try{$w.Write([string]$files[$key])}finally{$w.Dispose()}
            }
            if($Extra){
                $e=$a.CreateEntry($Extra)
                if($Attributes){$e.ExternalAttributes=$Attributes}
                $w=[IO.StreamWriter]::new($e.Open(),[Text.UTF8Encoding]::new($false))
                try{$w.Write('synthetic unsafe fixture')}finally{$w.Dispose()}
            }
        }finally{$a.Dispose()}
    }finally{$stream.Dispose()}
    return $zip
}
try{
    # Synthetic object shapes only: never query or stop actual IIS in CI.
    if((Get-KhatoonPoolWorkerCount ([pscustomobject]@{WorkerProcesses=@()})) -ne 0){throw 'Expected zero readable workers.'}
    if((Get-KhatoonPoolWorkerCount ([pscustomobject]@{WorkerProcesses=@(1,2)})) -ne 2){throw 'Expected two readable workers.'}
    Reject 'null worker collection' { $null=Get-KhatoonPoolWorkerCount ([pscustomobject]@{WorkerProcesses=$null}) }
    Reject 'invalid worker count' { $null=Get-KhatoonPoolWorkerCount ([pscustomobject]@{WorkerProcesses=[pscustomobject]@{Count='0'}}) }
    $unreadable=[pscustomobject]@{}
    $unreadable | Add-Member -MemberType ScriptProperty -Name WorkerProcesses -Value {throw 'fixture unavailable'}
    Reject 'unreadable IIS worker collection' { $null=Get-KhatoonPoolWorkerCount $unreadable }
    if(-not (Test-KhatoonStoppedState ([pscustomobject]@{Site='Stopped';Pool='Stopped';Workers=0}))){throw 'Expected stopped and zero workers.'}
    if(Test-KhatoonStoppedState ([pscustomobject]@{Site='Stopped';Pool='Stopped';Workers=1})){throw 'Stopped state with outstanding worker must not be accepted.'}
    if(Test-KhatoonStoppedState ([pscustomobject]@{Site='Started';Pool='Stopped';Workers=0})){throw 'Both states must be stopped.'}
    Reject 'stopped state with missing worker evidence' { $null=Test-KhatoonStoppedState ([pscustomobject]@{Site='Stopped';Pool='Stopped'}) }
    Reject 'stopped state with invalid worker evidence' { $null=Test-KhatoonStoppedState ([pscustomobject]@{Site='Stopped';Pool='Stopped';Workers=-1}) }
    Write-Host 'PASS: IIS stop guard requires both stopped states and a readable actual zero worker count; unavailable/nonzero evidence cannot authorize a switch or restart.'
    # Mock the documented Microsoft.Web.Administration API chain without IIS.
    $section=[pscustomobject]@{Entries=@(@{name='ApplicationInitializationModule'})}
    $section | Add-Member ScriptMethod GetCollection {return ,$this.Entries}
    $config=[pscustomobject]@{Section=$section}
    $config | Add-Member ScriptMethod GetSection {param($path) if($path -cne 'system.webServer/globalModules'){throw 'wrong section'};return $this.Section}
    $manager=[pscustomobject]@{Config=$config}
    $manager | Add-Member ScriptMethod GetApplicationHostConfiguration {return $this.Config}
    $pool=[pscustomobject]@{StartMode='AlwaysRunning'}
    $application=[pscustomobject]@{PreloadEnabled=$true}
    if(-not (Test-KhatoonWarmStartup $manager $pool $application)){throw 'Expected warm startup with installed native module.'}
    $section.Entries=@(@{name='OtherModule'})
    if(Test-KhatoonWarmStartup $manager $pool $application){throw 'Missing module was accepted.'}
    $section.Entries=@(@{name='ApplicationInitializationModule'})
    $application.PreloadEnabled=$false
    if(Test-KhatoonWarmStartup $manager $pool $application){throw 'Missing preload was accepted.'}
    $application.PreloadEnabled=$true
    $pool.StartMode='OnDemand'
    if(Test-KhatoonWarmStartup $manager $pool $application){throw 'OnDemand pool was accepted.'}
    $pool.StartMode='AlwaysRunning'
    $unreadable=[pscustomobject]@{}
    $unreadable | Add-Member ScriptMethod GetApplicationHostConfiguration {throw 'fixture unavailable'}
    if(Test-KhatoonWarmStartup $unreadable $pool $application){throw 'Unreadable server config was accepted.'}
    Write-Host 'PASS: warm-start native module, preload and pool mode verified; missing or unreadable configuration fails closed.'
    if(-not (Test-KhatoonSqlSourceMatch 'lpc:.\SQLEXPRESS' '.\SQLEXPRESS')){throw 'Expected exact local shared-memory equivalent.'}
    if(-not (Test-KhatoonSqlSourceMatch '.\SQLEXPRESS' '.\SQLEXPRESS')){throw 'Expected exact data source.'}
    foreach($bad in @('lpc:remote\SQLEXPRESS','lpc:localhost\SQLEXPRESS','lpc:.\Other','tcp:.\SQLEXPRESS','lpc:.\SQLEXPRESS,1433')){
        if(Test-KhatoonSqlSourceMatch $bad '.\SQLEXPRESS'){throw 'Unexpected SQL alias accepted.'}
    }
    Write-Host 'PASS: preserve exact shared-memory SQL source; only explicit same local named-instance prefix equivalent.'
    $valid=MockZip 'valid' ''
    $opened=Open-KhatoonVerifiedArchive $valid (Get-KhatoonHash $valid) $commit
    try{Assert-KhatoonHistory $opened.History $history}finally{$opened.Archive.Dispose();$opened.Stream.Dispose()}
    Reject 'wrong independent SHA' { $null=Open-KhatoonVerifiedArchive $valid ('0'*64) $commit }
    Reject 'wrong commit' { $null=Open-KhatoonVerifiedArchive $valid (Get-KhatoonHash $valid) ('f'*40) }
    $wrong=MockZip 'wrong-marker' '' -WrongMarker
    Reject 'wrong internal marker' { $null=Open-KhatoonVerifiedArchive $wrong (Get-KhatoonHash $wrong) $commit }
    $missing=MockZip 'missing-history' '' -OmitHistory
    Reject 'missing migration marker' { $null=Open-KhatoonVerifiedArchive $missing (Get-KhatoonHash $missing) $commit }
    $badPaths=@('../other','app/../outside','/absolute','C:/outside','app/file:stream','app/file.','app/CON.txt','app/STORE.dll','app/media/private.webp','app/private.pfx','app/appsettings.Production.json','app/secrets.json')
    for($i=0;$i -lt $badPaths.Count;$i++){
        $bad=MockZip ('bad'+$i) $badPaths[$i]
        Reject 'ZIP path/case/secret rejection' { $null=Open-KhatoonVerifiedArchive $bad (Get-KhatoonHash $bad) $commit }
    }
    $link=MockZip 'link' 'app/linked-file' -1610612736
    Reject 'symlink archive entry' { $null=Open-KhatoonVerifiedArchive $link (Get-KhatoonHash $link) $commit }
    Reject 'unsorted history' { $null=Read-KhatoonHistoryText (($history[1],$history[0])+@($history[2..($history.Count-1)]) -join [char]10) }
    Reject 'duplicate history' { $null=Read-KhatoonHistoryText (($history+@($history[-1])) -join [char]10) }
    Reject 'mismatched history' { Assert-KhatoonHistory @($history[0..($history.Count-2)]) $history }

    $bundle=Join-Path $root 'MockVerifiedBundle'
    $null=New-Item -ItemType Directory -Path (Join-Path $bundle 'media') -Force
    $backupPath=Join-Path $bundle 'database.bak'
    $mediaPath=Join-Path $bundle 'media/demo.webp'
    WriteUtf8 $backupPath 'synthetic hash fixture; not a database'
    WriteUtf8 $mediaPath 'synthetic media fixture'
    $m=[ordered]@{
        SchemaVersion=1;Status='Verified';BackupUtc=[DateTime]::UtcNow.AddMinutes(-2).ToString('o')
        VerifiedUtc=[DateTime]::UtcNow.AddMinutes(-1).ToString('o');Database='KhatoonEquipmentDb'
        SqlInstance='localhost';SqlMachine='CI';ServerIdentity='CI\TEST';MigrationHistory=$history
        ReleaseCommit=$commit
        SqlBackup=[ordered]@{Path='database.bak';Sha256=(Get-KhatoonHash $backupPath);Length=(Get-Item -LiteralPath $backupPath).Length}
        MediaFiles=@([ordered]@{Path='media/demo.webp';Reference='demo.webp';Sha256=(Get-KhatoonHash $mediaPath);Length=(Get-Item -LiteralPath $mediaPath).Length})
        Verification=[ordered]@{VerifyOnly=$true;Restore=$true;CheckDb=$true;MigrationHistory=$true;MediaReferences=$true}
    }
    $id=[pscustomobject]@{Machine='CI';Server='CI\TEST'}
    function SaveMockManifest {
        $manifest=Join-Path $bundle 'manifest.json'
        WriteUtf8 $manifest ($m | ConvertTo-Json -Depth 8)
        WriteUtf8 (Join-Path $bundle 'COMPLETE') (Get-KhatoonHash $manifest)
    }
    SaveMockManifest
    Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24
    Reject 'backup assigned to another commit' { Assert-KhatoonBackup $bundle ('f'*40) 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    Reject 'backup assigned to another SQL identity' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' ([pscustomobject]@{Machine='OTHER';Server='OTHER\TEST'}) $history 24 }
    WriteUtf8 $mediaPath 'tampered synthetic bytes'
    Reject 'backup media tampering' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    WriteUtf8 $mediaPath 'synthetic media fixture'
    $m.Verification.CheckDb=$false;SaveMockManifest
    Reject 'incomplete restored-copy verification' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    $m.Verification.CheckDb=$true
    $m.BackupUtc=[DateTime]::UtcNow.AddDays(-2).ToString('o');SaveMockManifest
    Reject 'stale backup' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    $m.BackupUtc=[DateTime]::UtcNow.AddMinutes(-2).ToString('o');SaveMockManifest
    WriteUtf8 (Join-Path $bundle 'COMPLETE') ('0'*64)
    Reject 'invalid backup completion marker' { Assert-KhatoonBackup $bundle $commit 'localhost' 'KhatoonEquipmentDb' $id $history 24 }
    Write-Host 'PASS: disposable application ZIP/CI digest/history, unsafe ZIP members, matching fresh backup completion/identity/history, missing verification, stale backup and tampered media guards. No IIS, SQL, provider or production filesystem touched.'
}finally{
    if((Split-Path -Leaf $root) -match '^KhatoonReleaseGuards_[0-9a-f]{32}$' -and (Test-Path -LiteralPath $root)){
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
