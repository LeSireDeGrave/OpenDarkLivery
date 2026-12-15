# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Runtime,
    [Parameter(Mandatory)][string]$Sha256,
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Peugeot,
    [Parameter(Mandatory)][string]$Porsche,
    [Parameter(Mandatory)][string]$Oreca,
    [ValidateSet('Guards','Retry','Caches','Peugeot','Oreca','Porsche','Clones128','Clones256','Multi','Tabs','Raster8K')]
    [string[]]$Cases=@('Guards','Retry','Caches','Peugeot','Oreca','Porsche','Clones128','Clones256','Multi','Tabs','Raster8K')
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Runtime).Path
$module="$root\OpenDarkLivery.Candidate.dll"
if((Get-FileHash -LiteralPath $module).Hash -ne $Sha256){throw 'Empreinte de la DLL inattendue.'}
if(Test-Path -LiteralPath $Output){throw 'Utiliser un dossier de mesures neuf.'}
foreach($file in $Peugeot,$Porsche,$Oreca){
    if(!(Test-Path -LiteralPath $file -PathType Leaf)){throw $file}
}
$sdk=dotnet --list-sdks | Where-Object {$_ -match '^10\.'} | Select-Object -Last 1
if($sdk -notmatch '^(\S+) \[(.+)\]$'){throw 'SDK .NET 10 introuvable.'}
$csc="$($Matches[2])\$($Matches[1])\Roslyn\bincore\csc.dll"
$pack=Get-ChildItem "$(Split-Path -Parent $Matches[2])\packs\Microsoft.NETCore.App.Ref" -Directory -Filter '10.*' |
    Sort-Object {[version]$_.Name} | Select-Object -Last 1
$refs=Get-ChildItem "$($pack.FullName)\ref\net10.0" -Filter '*.dll'
$refs+=Get-ChildItem $root -Filter '*.dll'|Where-Object Name -NotMatch '^System\.'
$refArgs=$refs|ForEach-Object { "/reference:"+$_.FullName }
$sources=(Get-ChildItem $PSScriptRoot -Filter '*.cs').FullName
$dir=(New-Item -ItemType Directory -Path $Output).FullName
$bench="$dir\OpenDarkLivery.Candidate.Tests.dll"
dotnet $csc -nologo -nullable:enable -target:exe -optimize+ "-out:$bench" $refArgs $sources
if($LASTEXITCODE){throw 'Compilation du banc impossible.'}
$before=$env:PATH
$prior=$env:Q2_SHA
try {
    $env:PATH="$root\runtimes\win-x64\native;$root;$before"
    $env:Q2_SHA=$Sha256.ToUpperInvariant()
    foreach($case in $Cases){
        $inputFile=switch($case){Oreca{$Oreca} Porsche{$Porsche} default{$Peugeot}}
        $log="$dir\$case.log"
        dotnet exec --runtimeconfig "$root\OpenDarkLivery.Candidate.runtimeconfig.json" $bench $root $dir $case $inputFile $Porsche > $log
        if($LASTEXITCODE -or (Get-Content $log -Tail 1) -ne "PASS $case"){throw "Echec $case, voir $log"}
        Get-Content $log -Tail 1
    }
} finally {
    $env:PATH=$before
    $env:Q2_SHA=$prior
}
