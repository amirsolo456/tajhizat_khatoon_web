# Redacted monitor only: never copy or delete backups, never contact external services.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupRoot,
    [Parameter(Mandatory)][ValidateRange(1,168)][int]$MaximumAgeHours
)
$ErrorActionPreference='Stop'
try {
    if ($BackupRoot -notmatch '^[A-Za-z]:\\[^"]+$' -or $BackupRoot.Trim() -cne $BackupRoot -or $BackupRoot -match '[\x00-\x1f]') { throw 'Invalid root.' }
    $full=[IO.Path]::GetFullPath($BackupRoot)
    if ($full.TrimEnd('\') -ne $BackupRoot.TrimEnd('\')) { throw 'Invalid root.' }
    $root=Get-Item -LiteralPath $full -Force
    if (-not $root.PSIsContainer -or $root.FullName -match '(?i)[\\/](wwwroot|releases|DataProtection)(?:[\\/]|$)') { throw 'Invalid root.' }
    for($current=$root;$null -ne $current;$current=$current.Parent){if($current.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked root.'}}
    function Read-SmallFile([string]$Path,[long]$MaximumBytes) {
        $file=Get-Item -LiteralPath $Path -Force
        if($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $file.Length -gt $MaximumBytes){throw 'Invalid status file.'}
        return [IO.File]::ReadAllText($file.FullName)
    }
    $status=Read-SmallFile (Join-Path $full 'latest-backup-status.json') 16384 | ConvertFrom-Json
    if($status.SchemaVersion -ne 1 -or $status.Status -cne 'Verified'){throw 'Latest backup not verified.'}
    $name=[string]$status.BundleName
    if($name -notmatch '^KhatoonEquipmentDb_\d{8}T\d{6}Z_[a-f0-9]{32}$'){throw 'Invalid bundle identifier.'}
    $completed=if($status.CompletedUtc -is [datetime]){[datetimeoffset]$status.CompletedUtc}else{[datetimeoffset]::Parse([string]$status.CompletedUtc,[cultureinfo]::InvariantCulture)}
    $age=[datetimeoffset]::UtcNow-$completed.ToUniversalTime()
    if($age.TotalSeconds -lt -300 -or $age.TotalHours -gt $MaximumAgeHours){throw 'Backup is stale.'}
    $bundle=Get-Item -LiteralPath (Join-Path $full $name) -Force
    if(-not $bundle.PSIsContainer -or ($bundle.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Invalid bundle.'}
    $marker=(Read-SmallFile (Join-Path $bundle.FullName 'COMPLETE') 256).Trim()
    $manifest=Join-Path $bundle.FullName 'manifest.json'
    $manifestItem=Get-Item -LiteralPath $manifest -Force
    if($manifestItem.PSIsContainer -or ($manifestItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $marker -cnotmatch '^[A-F0-9]{64}$' -or (Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash -cne $marker){throw 'Invalid completed manifest.'}
    Write-Output 'verified-recent'
    exit 0
} catch {
    Write-Output 'backup-attention-needed'
    exit 1
}
