# SPDX-License-Identifier: GPL-3.0-or-later
# Run against the local Studio candidate only. No installation or association changes.
[CmdletBinding()]
param(
    [ValidatePattern('^[a-z0-9][a-z0-9-]{0,63}$')]
    [string[]] $Vehicle = @('ac-ks-audi-sport-quattro-rally', 'formula'),
    [ValidateRange(1, 25)] [int] $WarmRuns = 3
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\artifacts\V1-002')).Path
$bin = Join-Path $root 'bin\OpenDarkLivery.Candidate\Release\net10.0'
$exe = (Get-Item -LiteralPath (Join-Path $bin 'OpenDarkLivery.Candidate.exe')).FullName
$out = Join-Path $root ('mesure-' + [guid]::NewGuid().ToString('N'))
$proof = (New-Item -Path (Join-Path $out 'preuve') -ItemType Directory -Force).FullName
$csv = Join-Path $out 'atelier-v1.csv'
Write-Output $out
foreach ($key in $Vehicle) {
    $durations = @()
    $reference = $null
    for ($i = 0; $i -le $WarmRuns; $i++) {
        $folder = Join-Path $out ([guid]::NewGuid().ToString('N'))
        $start = [Diagnostics.ProcessStartInfo]::new($exe)
        $start.WorkingDirectory = $bin
        $start.UseShellExecute = $false
        foreach ($name in @($start.EnvironmentVariables.Keys)) {
            if ($name -like 'ODL_*') { $start.EnvironmentVariables.Remove($name) }
        }
        $start.EnvironmentVariables['ODL_007C_PROOF'] = $proof
        $start.EnvironmentVariables['ODL_LOAD_PROBE'] = $key
        $start.EnvironmentVariables['ODL_TIMINGS'] = $folder
        $process = [Diagnostics.Process]::Start($start)
        try {
            if (!$process.WaitForExit(90000)) { throw "Atelier sans réponse pour $key. Voir $proof." }
            if ($process.ExitCode -ne 0) { throw "Échec de la qualification de $key. Voir $proof." }
        } finally { $process.Dispose() }
        $file = @(Get-ChildItem -LiteralPath $folder -Filter 'vehicle-*.json')
        if ($file.Count -ne 1) { throw "Mesure incomplète pour $key" }
        $measurement = Get-Content -LiteralPath $file[0].FullName -Raw -Encoding UTF8 | ConvertFrom-Json
        $t = $measurement.offsetsMs
        $d = $measurement.details
        if (!$d.Hash -or $d.Key -ne $key -or $d.Last.digest -ne $d.Hash -or
            $d.Last.gpu.different -ne 0 -or $d.Last.gpu.octets -ne (4 * $d.Size * $d.Size) -or
            $d.Scene.triangles -ne $d.Triangles -or !$t.textureAck -or $t.interactive -lt $t.textureAck) {
            throw "Atelier, géométrie ou pixels non validés pour $key"
        }
        if ($i -eq 0) { $reference = $d.Hash }
        if ($reference -ne $d.Hash) { throw "Pixels différents entre deux ouvertures de $key" }
        if ($i -gt 0) { $durations += $t.interactive }
        [pscustomobject]@{
            version=1; vehicle=$key; run=$i; warm=($i -gt 0); interactiveMs=$t.interactive
            uvReadyMs=$t.uvReady; sceneMs=$t.scene; glbMs=$d.Scene.loadTimes.glbMs
            textureAckMs=$t.textureAck; renderer=$d.Scene.renderer; size=$d.Size
            triangles=$d.Triangles; sha256=$d.Hash; different=$d.Last.gpu.different
            trace=$file[0].Directory.Name
        } | Export-Csv -LiteralPath $csv -NoTypeInformation -Encoding UTF8 -Append
    }
    $sorted = @($durations | Sort-Object)
    $mid = [int][math]::Floor($WarmRuns / 2)
    $median = ($sorted[$mid] + $sorted[$WarmRuns - 1 - $mid]) / 2
    Write-Output ("{0}   {1:N1} ms   n={2}" -f $key, $median, $WarmRuns)
}
