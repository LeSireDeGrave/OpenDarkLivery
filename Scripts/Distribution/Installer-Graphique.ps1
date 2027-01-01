# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Destination,[string]$Payload,[string]$TestRoot,[switch]$Desinstaller)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($Destination).TrimEnd('\')
$statePath=Join-Path $root 'odl-shortcuts.json'
$shell=New-Object -ComObject WScript.Shell
if($Desinstaller){
    & (Join-Path $PSScriptRoot 'Installer-Distribution.ps1') -Destination $root -SansRaccourci -Desinstaller
    if(Test-Path -LiteralPath $statePath){
        $state=Get-Content -LiteralPath $statePath -Raw|ConvertFrom-Json
        foreach($row in $state.shortcuts){
            if(Test-Path -LiteralPath $row.path){
                $link=$shell.CreateShortcut($row.path)
                if($link.TargetPath -eq $state.target){
                    if($row.backup -and (Test-Path -LiteralPath $row.backup)){
                        $prior=$shell.CreateShortcut($row.backup)
                        if(Test-Path -LiteralPath $prior.TargetPath){Copy-Item -LiteralPath $row.backup -Destination $row.path -Force}
                    }elseif(-not $row.existed){Remove-Item -LiteralPath $row.path}
                }
            }
        }
    }
    exit 0
}
if(-not $Payload){throw 'Paquet absent.'}
$desktop=[Environment]::GetFolderPath('Desktop')
$menu=Join-Path ([Environment]::GetFolderPath('Programs')) 'OpenDarkLivery'
$profile=Join-Path $env:LOCALAPPDATA 'OpenDarkLivery\Profil'
if($TestRoot){
    $test=[IO.Path]::GetFullPath($TestRoot).TrimEnd('\')
    if(-not $root.StartsWith($test+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Installation témoin hors du dossier isolé.'}
    $desktop=Join-Path $test 'Raccourcis\Bureau'
    $menu=Join-Path $test 'Raccourcis\Demarrer'
    $profile=Join-Path $test 'Profil'
}elseif(Test-Path -LiteralPath (Join-Path $desktop 'OpenDarkLivery.lnk')){
    $prior=$shell.CreateShortcut((Join-Path $desktop 'OpenDarkLivery.lnk'))
    if($prior.Arguments -match '--candidate-state\s+"([^"]+)"'){$profile=$Matches[1]}
}
& (Join-Path $Payload 'Installer-Distribution.ps1') -Destination $root -Profil $profile -SansRaccourci
$receipt=Get-Content -LiteralPath (Join-Path $root 'odl-installation.json') -Raw|ConvertFrom-Json
$target=Join-Path $root ('Versions\'+$receipt.version+'\OpenDarkLivery.Candidate.exe')
$links=@()
foreach($folder in @($desktop,$menu)){
    New-Item -ItemType Directory -Path $folder -Force|Out-Null
    $path=Join-Path $folder 'OpenDarkLivery.lnk'
    $existed=Test-Path -LiteralPath $path
    $backup=$null
    if($existed){
        $backup=Join-Path $root ('raccourci-anterieur-'+[Guid]::NewGuid().ToString('N')+'.lnk')
        Copy-Item -LiteralPath $path -Destination $backup
    }
    $links+=@{path=$path;existed=$existed;backup=$backup}
    # Enregistrer avant la modification pour conserver le retour arrière.
    @{target=$target;profile=$profile;shortcuts=$links}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $statePath -Encoding UTF8
    $link=$shell.CreateShortcut($path)
    $link.TargetPath=$target
    $link.Arguments='--no-desktop-extension --candidate-state "'+$profile+'"'
    $link.WorkingDirectory=Split-Path -Parent $target
    $link.IconLocation=(Join-Path $root 'OpenDarkLivery.ico')+',0'
    $link.Description='OpenDarkLivery — Le Sire de Grave'
    $link.Save()
}
Write-Output 'Installation terminée. Profil et anciennes versions conservés.'
