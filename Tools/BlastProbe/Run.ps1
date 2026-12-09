# Box-damage sim for the explosive schema (see VerifyBlast.cs).
# Same CodeDom trick as Tools/BalanceMatrix: pure-C# combat sources plus
# the shared MathF shim. Exits 1 on any FAIL.
# If the temp dir is not writable, set $env:OCP_PROBE_TEMP to a writable dir.
param()
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent (Split-Path -Parent $here)
if ($env:OCP_PROBE_TEMP) { $env:TEMP = $env:TMP = $env:OCP_PROBE_TEMP }
$files = @(
    "$root/Tools/BalanceMatrix/Shim.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/DirectFire.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/Flanking.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/ExplosiveDamage.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/Ballistics.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/MapData.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/ITerrainQueries.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/MapPresets.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/TiledTerrain.cs",
    "$root/Assets/_Project/Scripts/Runtime/Simulation/ExplosionExposure.cs",
    "$here/VerifyBlast.cs"
)
$body = $files | ForEach-Object { (Get-Content $_) -notmatch '^\s*using\s' }
$src = "using System;`nusing System.Text;`nusing System.Collections.Generic;`n" + ($body -join "`n")
Add-Type -TypeDefinition $src -Language CSharp
$fails = [OCP.BlastProbe]::Run()
if ($fails -gt 0) { exit 1 }
