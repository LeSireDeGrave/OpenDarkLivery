# SPDX-License-Identifier: GPL-3.0-or-later
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$state=Get-Content -LiteralPath (Join-Path $Destination 'odl-shortcuts.json') -Raw|ConvertFrom-Json
Start-Process -FilePath $state.target -WorkingDirectory (Split-Path -Parent $state.target) -ArgumentList ('--no-desktop-extension --candidate-state "'+$state.profile+'"')
