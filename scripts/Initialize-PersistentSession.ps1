[CmdletBinding(SupportsShouldProcess=$true)]
param([switch]$ConfigureAppPool)
$ErrorActionPreference='Stop'
$poolName='KhatoonStore'
$root='C:\Khatoon'
$parent=Join-Path $root 'DataProtection'
$ring=Join-Path $parent 'Production'
$appName='KhatoonEquipment.Store.Production.v1'
$principal=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Use an elevated administrator PowerShell.' }
if (-not (Test-Path -LiteralPath $root -PathType Container)) { throw 'Existing deployment root required.' }
foreach ($path in @('C:\',$root)) {
    if ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked deployment directories are not supported.' }
}
$assembly=Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll'
if (-not (Test-Path -LiteralPath $assembly -PathType Leaf)) { throw 'IIS management assembly missing.' }
Add-Type -Path $assembly
$manager=New-Object Microsoft.Web.Administration.ServerManager
try {
    $pool=$manager.ApplicationPools[$poolName]
    if ($null -eq $pool -or $pool.ProcessModel.IdentityType.ToString() -ne 'ApplicationPoolIdentity') {
        throw 'Expected existing KhatoonStore app pool using ApplicationPoolIdentity.'
    }
    $worker=([Security.Principal.NTAccount]::new("IIS APPPOOL\$poolName")).Translate([Security.Principal.SecurityIdentifier])
    $admins=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid,$null)
    $system=[Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::LocalSystemSid,$null)
    $allowed=@($worker.Value,$admins.Value,$system.Value)
    function Test-DedicatedAcl([string]$Path) {
        $item=Get-Item -LiteralPath $Path -Force
        if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Expected ordinary directory.' }
        $acl=Get-Acl -LiteralPath $Path
        if (-not $acl.AreAccessRulesProtected -or $allowed -notcontains $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value) {
            throw 'Unexpected owner or inherited ACL; review manually. Existing keys not changed.'
        }
        foreach ($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])) {
            if ($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow -and $allowed -notcontains $rule.IdentityReference.Value) {
                throw 'Unexpected Windows identity in ACL; review manually. Existing keys not changed.'
            }
        }
    }
    function New-DedicatedDirectory([string]$Path,[Security.AccessControl.FileSystemRights]$WorkerRights) {
        if (Test-Path -LiteralPath $Path) { Test-DedicatedAcl $Path; return }
        if (-not $PSCmdlet.ShouldProcess($Path,'Create restricted persistent key directory')) { return }
        [void](New-Item -ItemType Directory -Path $Path)
        $acl=[Security.AccessControl.DirectorySecurity]::new()
        $acl.SetOwner($admins)
        $acl.SetAccessRuleProtection($true,$false)
        $inherit=[Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'
        $propagate=[Security.AccessControl.PropagationFlags]::None
        foreach ($sid in @($admins,$system)) {
            $rule=[Security.AccessControl.FileSystemAccessRule]::new($sid,[Security.AccessControl.FileSystemRights]::FullControl,$inherit,$propagate,[Security.AccessControl.AccessControlType]::Allow)
            $acl.AddAccessRule($rule)
        }
        $rule=[Security.AccessControl.FileSystemAccessRule]::new($worker,$WorkerRights,$inherit,$propagate,[Security.AccessControl.AccessControlType]::Allow)
        $acl.AddAccessRule($rule)
        Set-Acl -LiteralPath $Path -AclObject $acl
        Test-DedicatedAcl $Path
    }
    New-DedicatedDirectory $parent ([Security.AccessControl.FileSystemRights]::ReadAndExecute)
    New-DedicatedDirectory $ring ([Security.AccessControl.FileSystemRights]::Modify)
    if (-not (Test-Path -LiteralPath $ring -PathType Container)) { return }
    if ($ConfigureAppPool) {
        # Inspect only the two non-secret settings; preserve credentials and other settings.
        $collection=$pool.GetChildElement('environmentVariables').GetCollection()
        $desired=[ordered]@{'DataProtection__KeyRingPath'=$ring;'DataProtection__ApplicationName'=$appName}
        foreach ($key in $desired.Keys) {
            $existing=@($collection | Where-Object { $_['name'] -eq $key })
            if ($existing.Count -gt 1 -or ($existing.Count -eq 1 -and $existing[0]['value'] -cne $desired[$key])) {
                throw 'Conflicting persistent-session IIS setting. No settings committed; review manually.'
            }
            if ($existing.Count -eq 0) {
                $element=$collection.CreateElement('add')
                $element['name']=$key; $element['value']=$desired[$key]
                $collection.Add($element)
            }
        }
        if ($PSCmdlet.ShouldProcess($poolName,'Commit two persistent-session app pool settings (may recycle worker)')) {
            $manager.CommitChanges()
            Write-Host 'Persistent-session IIS settings committed. Verify new release startup and one test login.'
        }
    }
    else { Write-Host 'Dedicated key storage prepared. No IIS settings or release paths changed.' }
}
finally { $manager.Dispose() }
