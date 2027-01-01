[CmdletBinding()]
param(
    [string]$Development = $(if ($env:OdlArtifactsRoot) { $env:OdlArtifactsRoot } else { [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\artifacts')) }),
    [string]$Output,
    [string]$LocalStudioInputs,
    [string]$StudioSdk,
    [string]$Python,
    [string]$Gcc = 'C:\msys64\ucrt64\bin\gcc.exe',
    [switch]$ReferenceInstallee,
    [string]$InstallApplication,
    [string]$VehicleStore
)
$ErrorActionPreference = 'Stop'
if (!$Output) {$Output = Join-Path $Development 'qualification\StudioRC1-Reconstruction'}
$historical = Join-Path $Development 'qualification\Integration007C'
if (!$LocalStudioInputs) {$LocalStudioInputs = Join-Path $historical 'art\bin\OpenDarkLivery.Candidate\Integration007C\net10.0'}
if (!$StudioSdk) {$StudioSdk = Join-Path $historical 'sdk\WebView2'}
if (!$Python) {$Python = Join-Path $LocalStudioInputs 'Engine\resources\app\python\python.exe'}
$env:OdlArtifactsRoot = Join-Path $Output 'art'
$env:DOTNET_CLI_HOME = Join-Path $Development 'cli'
$env:TEMP = Join-Path $Development 'tmp'
$env:TMP = $env:TEMP
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$opts = @("-p:StudioSdk=$StudioSdk", "-p:OdlStudioRuntime=$Output/runtime",
    "-p:RestorePackagesPath=$Development/packages", '-p:NuGetAudit=false', '-p:UsedAvaloniaProducts=')
$stage = @($LocalStudioInputs, "$Output/runtime", '--gcc', $Gcc)
if ($ReferenceInstallee) {
    $metadata = Get-Content -LiteralPath "$PSScriptRoot/../Preparation/ODG-Reprise/StudioProduct/Runtime/manifest.json" -Raw | ConvertFrom-Json
    $stage += '--exact'
    $opts += "-p:SourceRevisionId=$($metadata.referenceSourceRevision)"
}
$test = 'Qualification/V1-2D/qualification.csproj'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    & $Python -I -B "$PSScriptRoot/StudioRuntime.py" @stage
    if ($LASTEXITCODE) {throw 'Préparation locale du runtime Studio impossible.'}
    dotnet restore $test @opts --locked-mode --source "$Development/packages"
    if ($LASTEXITCODE) {throw 'Restauration impossible.'}
    dotnet build $test @opts -c Release --no-restore
    if ($LASTEXITCODE) {throw 'Compilation impossible.'}
    if ($InstallApplication) {
        if (!$VehicleStore) {throw 'Specify -VehicleStore for deployment.'}
        $candidate = Join-Path $env:OdlArtifactsRoot 'bin/OpenDarkLivery.Candidate/Release/net10.0'
        & "$PSScriptRoot/Install-OdlStudio.ps1" -Candidate $candidate -Application $InstallApplication -VehicleStore $VehicleStore -RequireQualification
    }
}
finally {Pop-Location}
