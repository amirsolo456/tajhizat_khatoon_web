# Explicit LocalDB social links migration. Default: backup and restored rehearsal only.
[CmdletBinding()]
param([switch]$ApplyToMain)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Upgrade-LocalMain007.ps1') -TargetPhase '009Social' -ApplyToMain:$ApplyToMain
