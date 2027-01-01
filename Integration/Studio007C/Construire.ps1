# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([switch]$SansRestauration,[switch]$Recette,[switch]$Tests,[switch]$Verifier,[switch]$Acquisition,[switch]$Complements,[switch]$Portabilite)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$lab=Join-Path (Split-Path $repo) 'OpenDarkLivery Studio 3D Lab'
$dev='E:\OpenDarkLivery\Development'
$base="$dev\qualification\Integration007B\art\bin\OpenDarkLivery.Candidate\Integration007B\net10.0"
$python="$base\Engine\resources\app\python\python.exe"
$work="$dev\qualification\Integration007C"
$out="$work\art\bin\OpenDarkLivery.Candidate\Integration007C\net10.0"
$env:OdlArtifactsRoot="$work\art"
$env:DOTNET_CLI_HOME="$dev\cli"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:TEMP="$dev\tmp"
$env:TMP=$env:TEMP
$target='Qualification\V1-2D\qualification.csproj'
$opts=@("-p:OdlArtifactsRoot=$work/art/","-p:RestorePackagesPath=$dev/packages",
    "-p:RestoreFallbackFolders=$repo/artifacts/odl-bascule-008/restore/packages",
    '-p:NuGetAudit=false','-p:UsedAvaloniaProducts=','-p:Configuration=Integration007C',
    '-p:OdlIntegration007C=true',"-p:StudioSdk=$work/sdk/WebView2",'-p:Optimize=true')
function Confirm-ToolSuccess([string]$Etape) {
    if ($LASTEXITCODE -ne 0) { throw "$Etape ($LASTEXITCODE)" }
}
Push-Location $repo
try {
    if (!(Test-Path -LiteralPath $target)) {throw 'Utiliser le script sous OpenDarkLivery\Integration\Studio007C'}
    if (!$Tests -and !$Recette -and !$Verifier -and !$Acquisition -and !$Complements -and !$Portabilite) {
        $package="$work\sdk\microsoft.web.webview2.1.0.2903.40.nupkg"
        if ((Get-FileHash -LiteralPath $package).Hash -ne 'EF128016DD1E51C59178C827ED5B8AA3322C57AFA8675D930F8109505542AD74') {
            throw 'Paquet Microsoft.Web.WebView2 inattendu'
        }
        if (!(Test-Path -LiteralPath "$work\sdk\WebView2\LICENSE.txt")) {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [System.IO.Compression.ZipFile]::ExtractToDirectory($package,"$work\sdk\WebView2")
        }
        if (!$SansRestauration) {
            dotnet restore $target @opts --locked-mode
            Confirm-ToolSuccess 'Restauration'
        }
        dotnet build $target @opts --no-restore -v:minimal
        Confirm-ToolSuccess 'Compilation'
        & $python -B "$PSScriptRoot\stage.py" $lab $out
        Confirm-ToolSuccess 'Preparation des moteurs et du parc'
        & $python -I -B "$PSScriptRoot\masses.py" "$out\Engine\resources\app"
        Confirm-ToolSuccess 'Fonds des demonstrations'
        Write-Output "$out\OpenDarkLivery.Candidate.exe"
    }
    $env:BASE_A="$dev\qualification\ODL-V1-STABILISATION-001\clone\Oreca 07 PX - Clone lie ajuste.odl"
    $env:BASE_B="$dev\qualification\LMU-Corvette-Z06\ODL-Recette-Corvette-Z06-LMGT3.odl"
    $env:ODL_007_306="$dev\qualification\V1-2D-V6\ODL-Recette-306.odl"
    $name='controle-'+(Get-Date -Format yyyyMMdd-HHmmss)
    if ($Acquisition) {
        $ac='C:\Program Files (x86)\Steam\steamapps\common\assettocorsa'
        $engine="$out\Engine\resources\app"
        $dest="$work\acquisition"
        if (Test-Path -LiteralPath $dest) {$dest="$work\$name-acquisition"}
        foreach ($k in 'zhonghua','formula') {
            $vehicle="$ac\content\cars\snp_zhonghua_zidantou_wangan_spec"
            $profile='zhonghua'
            if ($k -eq 'formula') {$vehicle="$ac\sdk\dev\content\cars\formula_k";$profile='formula-k'}
            & "$engine\python\python.exe" -I -B "$engine\outils\importer_kn5.py" "$engine\outils\profils\$profile.json" $vehicle "$dest\$k"
            Confirm-ToolSuccess "Acquisition $k"
            Get-Content "$dest\$k\import.json" -Raw | ConvertFrom-Json | Select-Object triangles,differences_positions_normales_indices_uv,glb_sha256
        }
    }
    if ($Complements) {
        dotnet build $target @opts --no-restore --no-dependencies "-p:CustomAfterMicrosoftCommonTargets=$PSScriptRoot\Complements.targets" -v:q
        Confirm-ToolSuccess 'Compilation des tests de bibliotheque et de palettes'
        $std="$work\art\bin\qualification\Integration007C\net10.0"
        foreach ($type in 'runtimeconfig','deps') {
            $file="OpenDarkLivery.Candidate.Tests.$type.json"
            Copy-Item -LiteralPath "$std\$file" -Destination "$work\art\complements\$file" -Force
        }
        $env:ODL_REPRISE_OUTPUT_BASE="$work\tests\$name-complements"
        $env:ODL_TEST_OUTPUT=$env:ODL_REPRISE_OUTPUT_BASE
        New-Item -ItemType Directory -Path $env:ODL_TEST_OUTPUT | Out-Null
        dotnet vstest "$work\art\complements\OpenDarkLivery.Candidate.Tests.dll" "/ResultsDirectory:$work\tests" "/Logger:trx;LogFileName=$name-complements.trx" "/Tests:PersonalLibraryTests,PersonalPaletteTests"
        Confirm-ToolSuccess 'Tests de bibliotheque et de palettes'
        [xml]$result=Get-Content "$work\tests\$name-complements.trx" -Raw
        if ([int]$result.TestRun.ResultSummary.Counters.passed -lt 7) {throw 'Tests personnels incomplets'}
    }
    if ($Tests) {
        $env:AC_BEFORE="$base\Parc-local\SkinBase.dds"
        $env:AC_AFTER="$dev\qualification\Integration007B\preuves\formula.dds"
        $env:PMR_CURRENT=(Get-ChildItem "$dev\qualification\ODL-PERFORMANCE-CLONES-001\recettes\PMR1*.zip" | Select-Object -First 1).FullName
        $env:PMR_BEFORE=(Get-ChildItem "$dev\qualification\ODL-PMR-ASSISTANT-INSTALLATION-001B\PMR1*.zip" | Select-Object -First 1).FullName
        $env:ODL_REPRISE_OUTPUT_BASE="$work\tests\$name"
        $env:ODL_TEST_OUTPUT=$env:ODL_REPRISE_OUTPUT_BASE
        New-Item -ItemType Directory -Path $env:ODL_TEST_OUTPUT | Out-Null
        dotnet vstest "$work\art\bin\qualification\Integration007C\net10.0\OpenDarkLivery.Candidate.Tests.dll" "/ResultsDirectory:$work\tests" "/Logger:trx;LogFileName=$name.trx"
        Confirm-ToolSuccess 'Tests natifs'
    }
    if ($Recette) {
        $env:ODL_007C_PROOF="$work\$name"
        try {
            $p=Start-Process -FilePath "$out\OpenDarkLivery.Candidate.exe" -WorkingDirectory $out -PassThru -Wait
            Get-Content "$env:ODL_007C_PROOF\progression.txt" -Encoding UTF8
            if ($p.ExitCode -ne 0) {throw 'Recette invalide'}
        } finally {Remove-Item Env:\ODL_007C_PROOF}
    }
    if ($Portabilite) {
        foreach ($k in 'zhonghua','formula') {
            $fresh="$work\$name-$k"
            New-Item -ItemType Directory -Path "$fresh\transfert" | Out-Null
            $env:ODL_007C_PROOF=$fresh
            $env:ODL_DEMO_OPEN="$fresh\transfert\Projet renomme.odl"
            $env:ODL_DEMO=$k
            $source=if ($k -eq 'zhonghua') {'Z27'}else{'Formula'}
            Copy-Item -LiteralPath "$work\$source\$k.odl" -Destination $env:ODL_DEMO_OPEN
            try {
                $p=Start-Process -FilePath "$out\OpenDarkLivery.Candidate.exe" -WorkingDirectory $out -PassThru -Wait
                if ($p.ExitCode -ne 0) {throw "Portabilite $k"}
            } finally {
                Remove-Item Env:\ODL_007C_PROOF,Env:\ODL_DEMO_OPEN,Env:\ODL_DEMO -ErrorAction SilentlyContinue
            }
        }
    }
    if ($Verifier) {
        & $python -B "$PSScriptRoot\mesure.py" $work
        Confirm-ToolSuccess 'Verification de la livraison'
    }
} finally {Pop-Location}
