[CmdletBinding()]
param([string]$Development=$(if ($env:OdlArtifactsRoot) { $env:OdlArtifactsRoot } else { [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\artifacts')) }),[switch]$Basculer)
$ErrorActionPreference='Stop'
$work=Join-Path $Development 'qualification\StudioRC1'
$install=Join-Path (Split-Path $Development) 'Installations\1.0.0-rc.1'
$source=Join-Path $work 'art\bin\OpenDarkLivery.Candidate\Release\net10.0'
$desktop=[Environment]::GetFolderPath('DesktopDirectory')
$link=Join-Path $desktop 'OpenDarkLivery.lnk'
$original=Join-Path $work 'OpenDarkLivery-avant-RC.lnk'
$profile=Join-Path $install 'Profil'
$release=Join-Path $install 'Application'
$stateReceipt=Join-Path $install 'profil-source.txt'
$shell=New-Object -ComObject WScript.Shell
function Read-TestCount([string]$File,[int]$Minimum) {
    $result=[xml](Get-Content -LiteralPath $File -Raw)
    $count=$result.TestRun.ResultSummary.Counters
    if (!$count -or [int]$count.passed -lt $Minimum -or [int]$count.total -ne [int]$count.passed) {
        throw "Résultat critique incomplet $File"
    }
}
Read-TestCount "$work/tests/non-regression.trx" 568
Read-TestCount "$work/tests/complements.trx" 9
if ((Get-Content "$work/banc/progression.txt" -Encoding UTF8 -Tail 1) -ne 'Fin OK') {
    throw 'Recette Avalonia incomplète.'
}
$scene=Get-Content "$work/banc/mesures.json" -Raw |ConvertFrom-Json
foreach($car in 'zhonghua','formula'){
    $item=$scene.$car
    if (!$item.undo -or !$item.rebuild -or $item.checks.different -ne 0 -or $item.export.protectedChanged -ne 0) {
        throw "Contrôle de projection incomplet $car"
    }
}
if (!$scene.peugeot2D -or !$scene.onglet.sameWindow) {throw 'Atelier 2D et fermeture des onglets à vérifier.'}
foreach($proof in 'portabilite-zhonghua','portabilite-formula','registre'){
    if ((Get-Content "$work/$proof/progression.txt" -Encoding UTF8 -Tail 1) -ne 'Fin OK') {
        throw "Recette incomplète $proof"
    }
}
if (!$Basculer) {
    if (Test-Path -LiteralPath $install) {throw "Dossier d'installation déjà présent $install"}
    $current=$shell.CreateShortcut($link)
    if ($current.Arguments -notmatch '^--candidate-state "([^"]+)"$') {throw 'Profil actuel non identifié.'}
    $state=$Matches[1]
    if (!(Test-Path -LiteralPath $state -PathType Container)) {throw 'Profil actuel introuvable.'}
    if (Get-Process 'OpenDarkLivery.Candidate' -ErrorAction SilentlyContinue) {throw 'Fermez les ateliers actifs avant la copie du profil.'}
    if (!(Test-Path -LiteralPath $original)) { Copy-Item -LiteralPath $link -Destination $original }
    if ((Get-FileHash $link).Hash -ne (Get-FileHash $original).Hash) {throw 'Le raccourci a changé depuis sa sauvegarde.'}
    New-Item -ItemType Directory -Path $install | Out-Null
    robocopy.exe $source $release /E /XJ /R:0 /W:0 /XD vehicles /XF formula-recette-design.png /NFL /NDL /NJH /NJS
    if ($LASTEXITCODE -ge 8) {throw 'Copie de la RC incomplète.'}
    robocopy.exe $state $profile /E /XJ /R:0 /W:0 /NFL /NDL /NJH /NJS
    if ($LASTEXITCODE -ge 8) {throw 'Copie du profil incomplète.'}
    foreach($f in Get-ChildItem -LiteralPath $state -Recurse -File) {
        $relative=$f.FullName.Substring($state.Length).TrimStart('\')
        $copy=Join-Path $profile $relative
        if (!(Test-Path -LiteralPath $copy) -or (Get-FileHash $f.FullName).Hash -ne (Get-FileHash $copy).Hash) {
            throw "Copie du profil différente $relative"
        }
    }
    Set-Content -LiteralPath $stateReceipt -Value $state -Encoding UTF8
    Write-Output $release
    exit 0
}
if (!(Test-Path -LiteralPath "$work/installee/mesures.json")) {throw 'Recette de la RC installée absente.'}
if ((Get-Content "$work/installee/progression.txt" -Encoding UTF8 -Tail 1) -ne 'Fin OK') {throw 'Recette installée en échec.'}
if (!(Test-Path -LiteralPath $stateReceipt)) {throw 'Profil RC non vérifié.'}
if ((Get-FileHash $link).Hash -ne (Get-FileHash $original).Hash) {throw 'Raccourci actuel différent de la sauvegarde.'}
$shortcut=$shell.CreateShortcut($link)
$shortcut.TargetPath=Join-Path $release 'OpenDarkLivery.Candidate.exe'
$shortcut.Arguments='--no-desktop-extension --candidate-state "'+$profile+'"'
$shortcut.WorkingDirectory=$release
$shortcut.IconLocation=$shortcut.TargetPath+',0'
$shortcut.Description='OpenDarkLivery 1.0.0-rc.1'
$shortcut.Save()
$verified=$shell.CreateShortcut($link)
if ($verified.TargetPath -ne $shortcut.TargetPath -or $verified.Arguments -ne $shortcut.Arguments) {throw 'Raccourci RC non confirmé.'}
$verified | Select-Object TargetPath, Arguments, WorkingDirectory
