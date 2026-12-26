# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param(
    [string]$Destination = (Join-Path $env:LOCALAPPDATA 'Programs\OpenDarkLivery'),
    [string]$Profil,
    [switch]$SansRaccourci,
    [switch]$Desinstaller
)
$ErrorActionPreference='Stop'
if(-not [Environment]::Is64BitOperatingSystem){throw 'Windows 64 bits est nécessaire.'}
$root=[IO.Path]::GetFullPath($Destination).TrimEnd('\')
if($root -eq [IO.Path]::GetPathRoot($root).TrimEnd('\')){throw 'Choisissez un dossier propre à OpenDarkLivery.'}
function AssertPhysicalAncestors([string]$path){
    $cursor=$path
    while($cursor -and $cursor.Length -gt 3){
        if((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Lien non autorisé dans la destination : $cursor"}
        $cursor=[IO.Path]::GetDirectoryName($cursor)
    }
}
AssertPhysicalAncestors $root
$receipt=Join-Path $root 'odl-installation.json'
$desktop=[Environment]::GetFolderPath('Desktop')
$shortcutPath=Join-Path $desktop 'OpenDarkLivery.lnk'
if($Desinstaller){
    if(-not (Test-Path -LiteralPath $receipt)){throw 'Manifeste ODL absent ; aucune suppression.'}
    $state=Get-Content -LiteralPath $receipt -Raw|ConvertFrom-Json
    if($state.product -ne 'OpenDarkLivery' -or $state.root -ne $root){throw 'Manifeste incompatible.'}
    foreach($row in $state.files){
        $file=[IO.Path]::GetFullPath((Join-Path $root $row.path))
        if(-not $file.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Chemin hors installation.'}
        AssertPhysicalAncestors $file
        if((Test-Path -LiteralPath $file -PathType Leaf) -and (Get-FileHash -LiteralPath $file).Hash -eq $row.sha256){Remove-Item -LiteralPath $file -Force}
    }
    if(-not $SansRaccourci -and (Test-Path -LiteralPath $shortcutPath)){
        $shell=New-Object -ComObject WScript.Shell
        $link=$shell.CreateShortcut($shortcutPath)
        $expected=Join-Path $root ("Versions\"+$state.version+'\OpenDarkLivery.Candidate.exe')
        if($link.TargetPath -eq $expected){
            if($state.shortcutBackup -and (Test-Path -LiteralPath $state.shortcutBackup)){
                $oldLink=$shell.CreateShortcut($state.shortcutBackup)
                if(Test-Path -LiteralPath $oldLink.TargetPath){Copy-Item -LiteralPath $state.shortcutBackup -Destination $shortcutPath -Force}
            } elseif(-not $state.shortcutExisted){Remove-Item -LiteralPath $shortcutPath}
        }
    }
    Write-Output 'Fichiers applicatifs inchangés retirés. Profil, données et versions précédentes conservés. Raccourci antérieur restauré si sa cible existe.'
    return
}
$manifest=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'payload-manifest.json') -Raw|ConvertFrom-Json
if($manifest.product -ne 'OpenDarkLivery' -or $manifest.architecture -ne 'win-x64'){throw 'Paquet incompatible.'}
$version=$manifest.version
if($version -notmatch '^[0-9A-Za-z.+-]+$'){throw 'Version invalide.'}
$target=Join-Path $root ("Versions\"+$version)
if(Test-Path -LiteralPath $target){throw 'Cette version existe déjà. Elle est conservée ; aucune réinstallation automatique.'}
$dotnet=Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
if(-not (Test-Path -LiteralPath $dotnet) -or -not ((& $dotnet --list-runtimes) -match '^Microsoft.NETCore.App 10\.')){throw 'Installez le runtime Microsoft .NET 10 x64 avant OpenDarkLivery.'}
$ws=New-Object -ComObject WScript.Shell
if(-not $Profil -and (Test-Path -LiteralPath $shortcutPath)){
    $previous=$ws.CreateShortcut($shortcutPath)
    if($previous.Arguments -match '--candidate-state\s+"([^"]+)"'){$Profil=$Matches[1]}
}
if(-not $Profil){$Profil=Join-Path $env:LOCALAPPDATA 'OpenDarkLivery\Profil'}
$Profil=[IO.Path]::GetFullPath($Profil)
if($Profil.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase) -or $Profil -eq $root){throw "Le profil doit être extérieur à l'installation."}
$checked=@(foreach($row in $manifest.files){
    $from=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot (Join-Path 'Application' $row.path)))
    $sourceRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'Application'))
    $to=[IO.Path]::GetFullPath((Join-Path $target $row.path))
    if(-not $from.StartsWith($sourceRoot+'\',[StringComparison]::OrdinalIgnoreCase) -or -not $to.StartsWith($target+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Chemin de paquet invalide.'}
    AssertPhysicalAncestors $from
    if((Get-FileHash -LiteralPath $from).Hash -ne $row.sha256){throw "Fichier altéré : $($row.path)"}
    @{source=$from;target=$to;relative=(Join-Path ("Versions\"+$version) $row.path);sha256=$row.sha256}
})
foreach($row in $checked){
    New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($row.target)) -Force|Out-Null
    Copy-Item -LiteralPath $row.source -Destination $row.target
}
New-Item -ItemType Directory -Path $Profil -Force|Out-Null
if(Test-Path -LiteralPath $receipt){Copy-Item -LiteralPath $receipt -Destination (Join-Path $root ('odl-installation-before-'+[Guid]::NewGuid().ToString('N')+'.json'))}
$shortcutExisted=Test-Path -LiteralPath $shortcutPath
$shortcutBackup=if(-not $SansRaccourci -and $shortcutExisted){Join-Path $root ('OpenDarkLivery-before-'+[Guid]::NewGuid().ToString('N')+'.lnk')}else{$null}
@{product='OpenDarkLivery';root=$root;version=$version;profile=$Profil;shortcutExisted=$shortcutExisted;shortcutBackup=$shortcutBackup;files=@($checked|ForEach-Object{@{path=$_.relative;sha256=$_.sha256}})}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $receipt -Encoding UTF8
if(-not $SansRaccourci){
    if($shortcutBackup){Copy-Item -LiteralPath $shortcutPath -Destination $shortcutBackup}
    $shortcut=$ws.CreateShortcut($shortcutPath)
    $shortcut.TargetPath=Join-Path $target 'OpenDarkLivery.Candidate.exe'
    $shortcut.Arguments='--no-desktop-extension --candidate-state "'+$Profil+'"'
    $shortcut.WorkingDirectory=$target
    $shortcut.IconLocation=$shortcut.TargetPath+',0'
    $shortcut.Save()
}
Write-Output "OpenDarkLivery $version installé. Les anciennes versions sont conservées jusqu’à validation utilisateur."
