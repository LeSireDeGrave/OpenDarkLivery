# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Candidate,
    [Parameter(Mandatory)][string]$Application,
    [Parameter(Mandatory)][string]$VehicleStore,
    [string]$Recovery,
    [switch]$RequireQualification
)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $Candidate).Path
$active = (Resolve-Path -LiteralPath $Application).Path
$store = [IO.Path]::GetFullPath($VehicleStore)
$exe = 'OpenDarkLivery.Candidate.exe'
if ((Split-Path $active -Leaf) -ne 'Application' -or !(Test-Path "$active\$exe") -or
    ((Get-Item $active).Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Invalid ODL application path'}
foreach ($dir in $active,$source) {
    if ($store.StartsWith("$dir\",[StringComparison]::OrdinalIgnoreCase) -or $store -eq $dir -or
        $dir.StartsWith("$store\",[StringComparison]::OrdinalIgnoreCase)) {throw 'Use a separate external vehicle store'}
}
if ((Test-Path $store) -and ((Get-Item $store).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Specify the physical vehicle store'
}
if ((Get-Item "$source\Avalonia.Base.dll").VersionInfo.ProductVersion -notlike '12.2.2*') {throw 'Expected Avalonia 12.2.2'}
$stamp = Get-Date -Format 'yyyyMMdd-HHmmssfff'
$stage = "$active.stage-$stamp"
$backup = "$active.pre-$stamp"
$roots = @($active)
if ($Recovery) {$roots += (Resolve-Path -LiteralPath $Recovery).Path}
function Copy-OdlTree([string]$From,[string]$To,[string[]]$Options) {
    & robocopy.exe $From $To /E /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS /NP @Options | Out-Null
    if ($LASTEXITCODE -ge 8) {throw "Copy failed ($LASTEXITCODE) $From"}
}
function Assert-OdlClosed {
    if (Get-Process OpenDarkLivery.Candidate -ErrorAction SilentlyContinue | Where-Object Path -eq "$active\$exe") {
        throw 'Close ODL after saving work before deployment'
    }
}
Assert-OdlClosed
New-Item -ItemType Directory -Path $stage | Out-Null
Copy-OdlTree $source $stage @('/XD',"$source\Parc-local\vehicles","$source\Parc-local\vehicles-jonction-sauvegardee")
# Recover missing runtime data only. Never overlay the previous application or its framework.
foreach ($root in $roots) {
    foreach ($part in 'Engine\resources\app','Parc-local','Notices','qualification') {
        if (Test-Path "$root\$part") {
            Copy-OdlTree "$root\$part" "$stage\$part" @('/XC','/XN','/XO','/XF','Avalonia*.dll','/XD','vehicles','vehicles-jonction-sauvegardee')
        }
    }
}
foreach ($root in ($roots + $source | Select-Object -Unique)) {
    $cars = "$root\Parc-local\vehicles"
    $item = Get-Item -LiteralPath $cars -ErrorAction SilentlyContinue
    if (!$item) {
        if (Get-ChildItem "$root\Parc-local" -Force -ErrorAction SilentlyContinue | Where-Object Name -eq 'vehicles') {
            throw "Inaccessible vehicle store $cars"
        }
        continue
    }
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        if (!$item.Target -or !(Test-Path $item.Target[0])) {throw "Broken vehicle link $cars"}
        $cars = $item.Target[0]
    }
    if ($cars -ne $store) {
        if ($store.StartsWith("$cars\",[StringComparison]::OrdinalIgnoreCase)) {throw 'Nested vehicle store'}
        Copy-OdlTree $cars $store @('/XC','/XN','/XO','/XF','Avalonia*.dll')
        foreach ($file in Get-ChildItem -LiteralPath $cars -File -Recurse) {
            $dest = $store + $file.FullName.Substring($cars.Length)
            if ((Get-Item -LiteralPath $dest).Length -ne $file.Length) {throw "Vehicle resource conflict $dest"}
        }
    }
}
if (!(Test-Path $store -PathType Container)) {throw 'Vehicle store unavailable'}
if (!(Get-ChildItem $store -Directory | Select-Object -First 1)) {throw 'Empty vehicle store'}
New-Item -ItemType Junction -Path "$stage\Parc-local\vehicles" -Target $store | Out-Null
$required = @($exe,'Avalonia.Skia.dll','Parc-local\profiles.json','Engine\resources\app\catalogue.json','Parc-local\vehicles',
              'Engine\resources\app\python\python.exe','Engine\resources\app\worker.py')
if ($RequireQualification) {$required += 'qualification\capture.py'}
foreach ($file in $required) {if (!(Test-Path "$stage\$file")) {throw "Missing $file"}}
Assert-OdlClosed
Move-Item -LiteralPath $active -Destination $backup
try {Move-Item -LiteralPath $stage -Destination $active}
catch {Move-Item -LiteralPath $backup -Destination $active; throw}
Write-Output "Installed $active | Backup $backup"
$global:LASTEXITCODE = 0
