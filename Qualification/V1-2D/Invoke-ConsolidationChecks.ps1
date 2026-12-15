# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('GraphicQ1','Multidocument','RallyWindows','Dpi')][string]$Case,
    [Parameter(Mandatory)][string]$Runtime,
    [Parameter(Mandatory)][string]$InputPath,
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Sha256
)
$ErrorActionPreference = 'Stop'
$runtimePath = (Resolve-Path -LiteralPath $Runtime).Path
$sourceInput = (Resolve-Path -LiteralPath $InputPath).Path
$module = Join-Path $runtimePath 'OpenDarkLivery.Candidate.dll'
if ((Get-FileHash -LiteralPath $module).Hash -ne $Sha256) { throw 'Empreinte de fabrication inattendue.' }
if (Test-Path -LiteralPath $Output) { throw 'Le dossier de sortie doit être neuf.' }
$dir = (New-Item -ItemType Directory -Path $Output).FullName
$sdk = dotnet --list-sdks | Where-Object { $_ -match '^10\.' } | Select-Object -Last 1
if ($sdk -notmatch '^(\S+) \[(.+)\]$') { throw 'SDK .NET 10 introuvable.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$packs = Join-Path (Split-Path -Parent $Matches[2]) 'packs/Microsoft.NETCore.App.Ref'
$pack = Get-ChildItem $packs -Directory -Filter '10.*' | Sort-Object { [version]$_.Name } | Select-Object -Last 1
$refs = Get-ChildItem "$($pack.FullName)/ref/net10.0" -Filter '*.dll'
$refs += Get-ChildItem $runtimePath -Filter '*.dll' | Where-Object Name -NotMatch '^(System\.|DpiProbe|OpenDarkLivery\.Candidate\.Tests)'
$references = $refs | ForEach-Object { "/reference:$($_.FullName)" }
$sources = (Get-ChildItem (Join-Path $PSScriptRoot $Case) -Filter '*.cs').FullName
$bench = Join-Path $dir 'OpenDarkLivery.Candidate.Tests.dll'
dotnet $compiler -nologo -nullable:enable -target:exe -optimize+ "-out:$bench" $references $sources
if ($LASTEXITCODE) { throw 'Compilation du banc impossible.' }
$previousPath = $env:PATH
$previousHash = $env:Q2_SHA
try {
    $env:Q2_SHA = $Sha256.ToUpperInvariant()
    $env:PATH = "$runtimePath/runtimes/win-x64/native;$runtimePath;$previousPath"
    $argsForCase = switch ($Case) {
        'GraphicQ1' { $runtimePath, $dir, 'tests', $sourceInput }
        'Multidocument' { $runtimePath, $dir, 'atelier', $sourceInput, $sourceInput }
        'RallyWindows' { $runtimePath, $sourceInput, $dir }
        'Dpi' { $dir, $sourceInput }
    }
    if ($Case -eq 'Dpi') {
        # Le banc DPI utilise les bibliothèques de la Release dès son point d'entrée.
        foreach ($ref in (Get-ChildItem $runtimePath -Filter '*.dll' | Where-Object Name -NotMatch '^(DpiProbe|OpenDarkLivery\.Candidate\.Tests)')) {
            Copy-Item -LiteralPath $ref.FullName -Destination $dir
        }
    }
    dotnet exec --runtimeconfig "$runtimePath/OpenDarkLivery.Candidate.runtimeconfig.json" $bench @argsForCase
    if ($LASTEXITCODE) { throw "Échec de la recette $Case." }
} finally {
    $env:Q2_SHA = $previousHash
    $env:PATH = $previousPath
}
