$ErrorActionPreference = 'Stop'
if ($args.Count -eq 0) {
    throw 'Indiquez une commande dotnet, par exemple restore OpenDarkLivery.slnx --locked-mode.'
}

$developmentRoot = $env:OdlArtifactsRoot
if ([string]::IsNullOrWhiteSpace($developmentRoot)) {
    $developmentRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts'
}
if ($developmentRoot -notmatch '^[A-Za-z]:[/\\]') {
    throw 'OdlArtifactsRoot doit être un chemin Windows absolu.'
}
$developmentRoot = [IO.Path]::GetFullPath($developmentRoot)
$driveRoot = [IO.Path]::GetPathRoot($developmentRoot)
if (!(Test-Path -LiteralPath $driveRoot -PathType Container)) {
    throw "Le volume $driveRoot est indisponible."
}
$env:OdlArtifactsRoot = $developmentRoot

# Run this entry point in a child PowerShell process. These paths apply only to that process
# and its dotnet children.
$env:TEMP = Join-Path $developmentRoot 'tmp'
$env:TMP = $env:TEMP
$env:NUGET_PACKAGES = Join-Path $developmentRoot 'packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $developmentRoot 'nuget-http'
$env:NUGET_SCRATCH = Join-Path $developmentRoot 'nuget-scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $developmentRoot 'nuget-plugins'
$env:DOTNET_CLI_HOME = Join-Path $developmentRoot 'cli'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:MSBUILDDISABLENODEREUSE = '1'
$env:UseSharedCompilation = 'false'
$env:ODL_REPRISE_OUTPUT_BASE = Join-Path $developmentRoot 'qualification'
$env:ODL_TEST_OUTPUT = $env:ODL_REPRISE_OUTPUT_BASE

New-Item -ItemType Directory -Force -Path $env:TEMP, $env:ODL_REPRISE_OUTPUT_BASE | Out-Null
Push-Location -LiteralPath (Join-Path $PSScriptRoot '..')
try {
    & dotnet @args
    $result = $LASTEXITCODE
}
finally {
    Pop-Location
}
exit $result
