# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Development,
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('EVO','Persistence','UX','UI','AC','LMU','Rally','AMS2','PMR','perf1','perf3','perf10','perf32')]
    [string[]]$Cases=@('EVO','Persistence','UX','UI','AC','LMU','Rally','AMS2','PMR','perf1','perf3','perf10','perf32'),
    [string]$AcBody
)
$ErrorActionPreference='Stop'
$dev=(Resolve-Path -LiteralPath $Development).Path
if (Test-Path -LiteralPath $Output) { throw 'Fournir un nouveau dossier de recette.' }
$team=(New-Item -ItemType Directory -Path $Output).FullName
$qa="$dev/qualification/ODL-V1-GRAPHIC-QUALIFICATION-001"
$q="$dev/qualification/ODL-PERFORMANCE-CLONES-001"
$env:TEMP=$env:TMP="$dev/tmp"
$env:DOTNET_CLI_HOME="$dev/cli"
$env:AC_BEFORE=$AcBody
$env:Q2_EVO="$q/recettes/garage/ACE-isole"
$projects=@{AC="$qa/creation/GT/GT.odl"
LMU="$qa/creation/Endurance/Endurance.odl"
Rally="$qa/creation/Rallye/Rallye.odl"
AMS2="$q/recettes/ODL-Recette-AMG.odl"
PMR="$q/recettes/ODL-992-Reperes.odl"
EVO="$qa/creation/GT/GT.odl"
Persistence="$team/EVO/Equipe.odl"
UX="$team/EVO/Equipe.odl"
UI="$qa/creation/GT/GT.odl"}
$runtime="$dev/bin/OpenDarkLivery.Candidate/Release/net10.0"
$env:Q2_SHA=(Get-FileHash "$runtime/OpenDarkLivery.Candidate.dll").Hash
$env:PATH="$runtime\runtimes\win-x64\native;$runtime;$env:PATH"
function Invoke-TeamTest([string]$name,[string]$project){ $ErrorActionPreference='Continue'
dotnet exec --runtimeconfig "$runtime/OpenDarkLivery.Candidate.runtimeconfig.json" "$team/banc/OpenDarkLivery.Candidate.Tests.dll" $runtime $team $name $project *> "$team/$name.log"
Get-Content "$team/$name.log" -Tail 10
if($LASTEXITCODE -or (Select-String -Path "$team/$name.log" -Pattern '^BLOCK ')){throw $name} }

New-Item -ItemType Directory -Force "$team/banc"|Out-Null
$src=$PSScriptRoot
$dotnetRoot = Split-Path -Parent (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
$refs=Get-ChildItem (Join-Path $dotnetRoot 'packs\Microsoft.NETCore.App.Ref\10.0.11\ref\net10.0') -Filter '*.dll'
$refs+=Get-ChildItem $runtime -Filter '*.dll'|Where-Object Name -NotMatch '^System\.'
$refargs=$refs|ForEach-Object { "/reference:"+$_.FullName }
$cs=(Get-ChildItem $src -Filter '*.cs').FullName
dotnet (Join-Path $dotnetRoot 'sdk\10.0.400\Roslyn\bincore\csc.dll') -nologo -nullable:enable -target:exe -optimize+ "-out:$team\banc\OpenDarkLivery.Candidate.Tests.dll" $refargs $cs
if($LASTEXITCODE){throw 'csc'}

foreach($case in $Cases){
    if($case -eq 'AC' -and !$AcBody){throw 'Fournir le DDS de référence Abarth 500.'}
    $project=if($case.StartsWith('perf')){$projects.EVO}else{$projects[$case]}
    Invoke-TeamTest $case $project
}

