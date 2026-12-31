# Explicit LocalDB branding migration. Default: backup and restored rehearsal only.
[CmdletBinding()]
param([switch]$ApplyToMain)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Upgrade-LocalMain007.ps1') -TargetPhase '008Branding' -ApplyToMain:$ApplyToMain
