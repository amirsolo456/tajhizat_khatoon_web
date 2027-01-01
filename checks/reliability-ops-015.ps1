# Disposable Windows tests. No IIS or real scheduled task mutation.
$ErrorActionPreference='Stop'
if ($env:KHATOON_INTEGRATION_TEST -cne 'disposable-ci' -or -not $env:RUNNER_TEMP) { throw 'Disposable CI guard required.' }
$repo=Split-Path $PSScriptRoot -Parent
$tools=Join-Path $repo 'scripts'
$files=@('KhatoonBackup.Common.ps1','Backup-KhatoonStore.ps1','Test-KhatoonBackup.ps1','Register-KhatoonBackupTask.ps1','Get-KhatoonBackupStatus.ps1','KhatoonProductionReleaseSafety.ps1','Test-KhatoonProductionPreflight.ps1','Deploy-KhatoonIisRelease.ps1','Test-KhatoonReleaseGuards.ps1','Test-KhatoonLegacyConfigMigration.ps1')
foreach($file in $files) {
    $tokens=$null;$errors=$null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Join-Path $tools $file),[ref]$tokens,[ref]$errors)
    if($errors.Count){throw ('Parser rejected '+$file)}
}
Write-Host 'PASS: ten reviewed Windows operational scripts parse without contacting server.'
function Reject([scriptblock]$Action,[string]$Label) {
    $rejected=$false
    try { & $Action | Out-Null } catch { $rejected=$true }
    if(-not $rejected){throw ('Expected refusal: '+$Label)}
    Write-Host ('PASS: '+$Label)
}
$task=Join-Path $tools 'Register-KhatoonBackupTask.ps1'
Reject { & $task -SqlInstance '.\SQLEXPRESS' -Database 'master' -BackupRoot 'C:\NotUsed' -MediaRoot 'C:\NotUsed' -RunAs 'local\fixture' -LocalTime '02:00' } 'scheduler rejects unrelated database; no task'
Reject { & $task -SqlInstance 'external.example.invalid' -Database 'KhatoonEquipmentDb' -BackupRoot 'C:\NotUsed' -MediaRoot 'C:\NotUsed' -RunAs 'local\fixture' -LocalTime '02:00' } 'scheduler rejects remote SQL; no task'
$root=Join-Path $env:RUNNER_TEMP ('KhatoonStatusCI_'+[guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $root)
$bundleName='KhatoonEquipmentDb_'+[datetime]::UtcNow.ToString('yyyyMMddTHHmmssZ')+'_'+[guid]::NewGuid().ToString('N')
$bundle=Join-Path $root $bundleName
[void](New-Item -ItemType Directory -Path $bundle)
$monitor=Join-Path $tools 'Get-KhatoonBackupStatus.ps1'
$manifest=Join-Path $bundle 'manifest.json'
$marker=Join-Path $bundle 'COMPLETE'
$latest=Join-Path $root 'latest-backup-status.json'
function Status([string]$state,[datetimeoffset]$when) {
    @{SchemaVersion=1; Status=$state; AttemptUtc=$when.ToString('O'); CompletedUtc=$when.ToString('O'); BundleName=$bundleName; Stage='CI'} | ConvertTo-Json | Set-Content -LiteralPath $latest -Encoding UTF8
}
function Monitor([int]$expected,[string]$label) {
    $actual=& powershell.exe -NoProfile -NonInteractive -File $monitor -BackupRoot $root -MaximumAgeHours 26
    if($LASTEXITCODE -ne $expected -or (($actual -join '') -cne $(if($expected -eq 0){'verified-recent'}else{'backup-attention-needed'}))){throw ('Invalid status result: '+$label)}
    Write-Host ('PASS: '+$label)
}
try {
    Monitor 1 'missing backup status fails closed'
    '{"SchemaVersion":1,"Status":"Verified","Fixture":true}' | Set-Content -LiteralPath $manifest -Encoding UTF8
    (Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash | Set-Content -LiteralPath $marker -Encoding ASCII
    Status 'Verified' ([datetimeoffset]::UtcNow)
    Monitor 0 'recent complete manifest passes redacted status'
    Add-Content -LiteralPath $manifest -Value 'tampered'
    Monitor 1 'tampered manifest fails status'
    (Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash | Set-Content -LiteralPath $marker -Encoding ASCII
    Status 'Verified' ([datetimeoffset]::UtcNow.AddHours(-30))
    Monitor 1 'stale completed backup fails status'
    Status 'Failed' ([datetimeoffset]::UtcNow)
    Monitor 1 'latest backup failure signaled without details'
} finally {
    # Only the unique disposable fixture directory created immediately above.
    Remove-Item -LiteralPath $root -Recurse -Force
}
