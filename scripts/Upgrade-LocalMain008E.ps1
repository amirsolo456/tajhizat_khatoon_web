# Phase 008-E explicit LocalDB promotion entry point. Default: restored rehearsal only.
[CmdletBinding()]
param([switch]$ApplyToMain)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Upgrade-LocalMain007.ps1') -TargetPhase '008E' -ApplyToMain:$ApplyToMain
