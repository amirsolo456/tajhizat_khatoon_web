# Registers only after explicit approval. It never starts a task or embeds a password.
[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [Parameter(Mandatory)][string]$SqlInstance,
    [Parameter(Mandatory)][string]$Database,
    [Parameter(Mandatory)][string]$BackupRoot,
    [Parameter(Mandatory)][string]$MediaRoot,
    [Parameter(Mandatory)][string]$RunAs,
    [Parameter(Mandatory)][ValidatePattern('^(?:[01][0-9]|2[0-3]):[0-5][0-9]$')][string]$LocalTime,
    [switch]$Register
)
$ErrorActionPreference='Stop'
# Reject unsafe command-line arguments and only permit the reviewed local production target.
if ($Database -cne 'KhatoonEquipmentDb' -or $SqlInstance -notmatch '^\.(?:\\[A-Za-z0-9_]{1,16})?$') { throw 'Expected explicit local SQL instance and Khatoon production database.' }
function Assert-OrdinaryDirectory([string]$Value) {
    if ($Value -notmatch '^[A-Za-z]:\\[^"]+$' -or $Value -match '[\x00-\x1f]' -or $Value.Trim() -cne $Value) { throw 'Expected explicit absolute local directory.' }
    $full=[IO.Path]::GetFullPath($Value)
    if ($full.TrimEnd('\') -ne $Value.TrimEnd('\')) { throw 'Directory must be canonical.' }
    $current=Get-Item -LiteralPath $full -Force
    if (-not $current.PSIsContainer) { throw 'Directory missing.' }
    if ($current.FullName -match '(?i)[\\/](wwwroot|releases|DataProtection)(?:[\\/]|$)') { throw 'Persistent storage must be outside release and web roots.' }
    if (([IO.DriveInfo]::new([IO.Path]::GetPathRoot($full))).DriveType -ne [IO.DriveType]::Fixed) { throw 'Use an existing fixed local drive.' }
    while ($null -ne $current) {
        if ($current.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked storage is not supported.' }
        $current=$current.Parent
    }
    return $full.TrimEnd('\')
}
$backup=Assert-OrdinaryDirectory $BackupRoot
$media=Assert-OrdinaryDirectory $MediaRoot
if ($backup.Equals($media,[StringComparison]::OrdinalIgnoreCase) -or $backup.StartsWith($media+'\',[StringComparison]::OrdinalIgnoreCase) -or $media.StartsWith($backup+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Backup and media roots must be isolated.' }
$entry=Join-Path $PSScriptRoot 'Backup-KhatoonStore.ps1'
if (-not (Test-Path -LiteralPath $entry -PathType Leaf) -or $entry.Contains('"')) { throw 'Backup script missing or invalid.' }
if ($RunAs -notmatch '^[A-Za-z0-9_.-]+\\[A-Za-z0-9_.$-]+$') { throw 'Choose an explicit dedicated Windows backup account (DOMAIN\account).' }
try {
    $sid=([Security.Principal.NTAccount]::new($RunAs)).Translate([Security.Principal.SecurityIdentifier])
    $adminSid=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid,$null)
    $systemSid=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::LocalSystemSid,$null)
    if ($sid -eq $adminSid -or $sid -eq $systemSid -or $RunAs -match '(?i)\\(?:Administrator|Administrators|SYSTEM|LocalService|NetworkService)$') { throw 'Choose a dedicated backup account, not a built-in administrator/service.' }
} catch { throw 'Dedicated Windows backup account could not be validated.' }
$taskName='KhatoonStore-VerifiedBackup'
if (Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue) { throw 'A task already exists; review it manually rather than overwrite.' }
if (-not $Register) {
    Write-Host 'Plan only. Daily verified backup, server local time; one instance, two retries, run missed schedule. No task created or started.'
    return
}
# Run only from a reviewed, stable tools directory outside releases and media.
if ($PSScriptRoot -ine 'C:\\Khatoon\\Maintenance') { throw 'Copy reviewed scripts to C:\\Khatoon\\Maintenance with restricted write permissions before registration.' }
[void](Assert-OrdinaryDirectory $PSScriptRoot)
foreach ($protected in @('C:\\Khatoon',$PSScriptRoot,$entry,(Join-Path $PSScriptRoot 'KhatoonBackup.Common.ps1'))) {
    if (-not (Test-Path -LiteralPath $protected)) { throw 'Required protected maintenance file or parent missing.' }
    $item=Get-Item -LiteralPath $protected -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked maintenance scripts are not supported.' }
    $acl=Get-Acl -LiteralPath $protected
    $trusted=@($adminSid.Value,$systemSid.Value)
    if ($trusted -notcontains $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value) { throw 'Maintenance script owner must be Administrators or SYSTEM.' }
    $write=[Security.AccessControl.FileSystemRights]'WriteData,AppendData,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership'
    foreach($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])) {
        if($rule.AccessControlType -eq 'Allow' -and ($rule.FileSystemRights -band $write) -and $trusted -notcontains $rule.IdentityReference.Value) { throw 'Unexpected write access to maintenance code.' }
    }
}
# S4U uses no stored password; the account must be granted local batch-logon,
# local SQL integrated backup/restore and directory access in the approved preflight.
# It cannot use remote shares or EFS. Verify an actual local run after registration.
$time=[datetime]::Today.Add([timespan]::ParseExact($LocalTime,'hh\:mm',[cultureinfo]::InvariantCulture))
$exe=Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$arguments='-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "'+$entry+'" -SqlInstance "'+$SqlInstance+'" -Database "'+$Database+'" -BackupRoot "'+$backup+'" -MediaRoot "'+$media+'"'
$action=New-ScheduledTaskAction -Execute $exe -Argument $arguments -WorkingDirectory $PSScriptRoot
$trigger=New-ScheduledTaskTrigger -Daily -At $time
$settings=New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -StartWhenAvailable -ExecutionTimeLimit ([timespan]::FromHours(4)) -RestartCount 2 -RestartInterval ([timespan]::FromMinutes(15))
$principal=New-ScheduledTaskPrincipal -UserId $RunAs -LogonType S4U -RunLevel Limited
if ($PSCmdlet.ShouldProcess($taskName,'Register approved daily local backup task')) {
    Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Description 'Khatoon verified local database and media backup; no automatic deletion' | Out-Null
    Write-Host 'Daily backup task registered but not started. Verify an actual first run under the dedicated account and monitor LastTaskResult.'
}
