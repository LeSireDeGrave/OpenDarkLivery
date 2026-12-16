[CmdletBinding(SupportsShouldProcess)]
param()
$ErrorActionPreference='Stop'
$backup=Join-Path $PSScriptRoot 'OpenDarkLivery-avant-RC.lnk'
$desktop=[Environment]::GetFolderPath('DesktopDirectory')
$link=Join-Path $desktop 'OpenDarkLivery.lnk'
$shell=New-Object -ComObject WScript.Shell
$expected=$shell.CreateShortcut($backup)
if (!(Test-Path -LiteralPath $backup) -or !(Test-Path -LiteralPath $expected.TargetPath)) {
    throw 'Sauvegarde du raccourci ou ancien lanceur introuvable.'
}
if ($PSCmdlet.ShouldProcess($link,'Restaurer le raccourci OpenDarkLivery sauvegardé')) {
    Copy-Item -LiteralPath $backup -Destination $link -Force
    if ((Get-FileHash $backup).Hash -ne (Get-FileHash $link).Hash) {throw 'Restauration du raccourci non confirmée.'}
}
