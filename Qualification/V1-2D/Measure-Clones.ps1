# SPDX-License-Identifier: GPL-3.0-or-later
# Supply two prepared test directories with the same test binary and the
# respective 102 application files. Never overwrite an installed Release.
param(
    [Parameter(Mandatory)][string]$Reference,
    [Parameter(Mandatory)][string]$Candidate,
    [Parameter(Mandatory)][string]$Output,
    [int[]]$Counts = @(128, 1, 0, 16, 32, 64, 256)
)
$ErrorActionPreference = 'Stop'
$test = 'OpenDarkLivery.Candidate.Tests.dll'
if ((Get-FileHash (Join-Path $Reference $test)).Hash -ne (Get-FileHash (Join-Path $Candidate $test)).Hash) {
    throw 'Use the same test assembly for the two runs.'
}
$root = (New-Item -ItemType Directory -Path $Output).FullName
$old = @{}
foreach ($key in 'ODL_CLONE_COUNT','ODL_CLONE_BENCHMARK','ODL_CLONE_CYCLES','ODL_CLONE_CHECK_REUSE') {
    $old[$key] = [Environment]::GetEnvironmentVariable($key)
}
try {
    $env:ODL_CLONE_CHECK_REUSE = $null
    foreach ($n in $Counts) {
        $env:ODL_CLONE_COUNT = "$n"
        $env:ODL_CLONE_CYCLES = if ($n -eq 1) { '1' } else { '0' }
        foreach ($variant in 'Reference','Candidate') {
            $folder = if ($variant -eq 'Reference') { $Reference } else { $Candidate }
            $id = "gpu-$variant-$n"
            $env:ODL_CLONE_BENCHMARK = Join-Path $root $id
            if (Test-Path $env:ODL_CLONE_BENCHMARK) { throw "Duplicate run $id" }
            dotnet vstest (Join-Path $folder $test) --Tests:GuideCloneWindowsBenchmark `
                "--ResultsDirectory:$root" "--Logger:trx;LogFileName=$id.trx"
            if ($LASTEXITCODE) { throw "Failed run $id" }
            $result = Get-Content (Join-Path $env:ODL_CLONE_BENCHMARK 'paliers.json') -Raw | ConvertFrom-Json
            if ($result.clones -ne $n -or $result.frames -ne 100 -or !$result.textureSha256) {
                throw "Incomplete sample $id"
            }
            if ($variant -eq 'Reference') { $expected = $result.textureSha256 }
            elseif ($result.textureSha256 -ne $expected) { throw "Texture mismatch at $n" }
        }
    }
}
finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key, $old[$key]) }
}
