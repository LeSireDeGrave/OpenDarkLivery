# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DevelopmentRoot,
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('Endurance','Rallye','GT','tests')][string[]]$Cases = @('Endurance','Rallye','GT','tests')
)
$ErrorActionPreference = 'Stop'
$previous = Join-Path $DevelopmentRoot 'qualification\ODL-PERFORMANCE-CLONES-001'
$runtime = Split-Path (Get-Content "$previous\installation.json" -Raw | ConvertFrom-Json).Path
$files = Import-Csv "$previous\versions.csv"
if ($files.Count -ne 102) { throw 'Manifeste inattendu' }
foreach ($file in $files) {
    if ((Get-FileHash -LiteralPath (Join-Path $runtime $file.File)).Hash -ne $file.Candidate) {
        throw "Écart de version sur $($file.File)"
    }
}
$inputFiles = @{
    Endurance = 'psd-2d\Porsche-47-Equipe-Horizon.odl'
    Rallye = 'ODL-Recette-306.odl'
    GT = 'garage\Porsche-Cup-Kunos-UV.odl'
    tests = 'psd-2d\Porsche-47-Equipe-Horizon.odl'
}
if (Test-Path -LiteralPath $Output) { throw 'Le dossier de sortie doit être neuf.' }
$Output = (New-Item -ItemType Directory -Path $Output).FullName
$dotnetRoot = Split-Path (Get-Command dotnet.exe).Source
$compiler = Join-Path $dotnetRoot 'sdk\10.0.400\Roslyn\bincore\csc.dll'
$refs = Get-ChildItem "$dotnetRoot\packs\Microsoft.NETCore.App.Ref\10.0.11\ref\net10.0" -Filter '*.dll'
$refs += Get-ChildItem -LiteralPath $runtime -Filter '*.dll' | Where-Object Name -NotMatch '^System\.'
$arguments = $refs | ForEach-Object { "/reference:" + $_.FullName }
$sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs').FullName
$test = Join-Path $Output 'OpenDarkLivery.Candidate.Tests.dll'
$oldPath = $env:PATH
try {
    dotnet $compiler -nologo -nullable:enable -target:exe -optimize+ "-out:$test" $arguments $sources
    if ($LASTEXITCODE) { throw 'Compilation du banc impossible' }
    $env:PATH = "$runtime\runtimes\win-x64\native;$runtime;$oldPath"
    foreach ($case in $Cases) {
        $source = Join-Path "$previous\recettes" $inputFiles[$case]
        dotnet exec --runtimeconfig "$runtime\OpenDarkLivery.Candidate.runtimeconfig.json" $test $runtime $Output $case $source |
            Tee-Object -FilePath "$Output\$case.log"
        if ($LASTEXITCODE) { throw "Échec de $case" }
    }
} finally {
    $env:PATH = $oldPath
    if (Test-Path -LiteralPath $test) { Remove-Item -LiteralPath $test }
}
