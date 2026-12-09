# Headless parity checks for the spec-02 terrain store (see VerifyTerrain.cs):
# coarse tiled base + sparse per-cell features behind ITerrainQueries must
# answer exactly like the dense MapData raster on shared fixtures, the
# FlowField must build identical coarse fields on both, and OrderBook must
# steer identically on both. Exits 1 on any FAIL.
# Same CodeDom trick as the other gates: pure-C# sim sources plus
# the shared MathF shim. If the temp dir is not writable, set
# $env:OCP_PROBE_TEMP to a writable dir.
param()
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent (Split-Path -Parent $here)
if ($env:OCP_PROBE_TEMP) { $env:TEMP = $env:TMP = $env:OCP_PROBE_TEMP }
$files = @(
    "$root/Tools/BalanceMatrix/Shim.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/MapData.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/ITerrainQueries.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/TiledTerrain.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/TerrainSpeedTable.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/UnitTracker.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/FlowField.cs",
    "$root/Assets/_Project/Scripts/Runtime/Units/Vision.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/DirectFire.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/DirectAim.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/Flanking.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/CrestMemory.cs",
    "$root/Assets/_Project/Scripts/Runtime/Simulation/UnitOrders.cs",
    "$here/VerifyTerrain.cs"
)
$body = $files | ForEach-Object { (Get-Content $_) -notmatch '^\s*using\s' }
$src = "using System;`nusing System.Collections.Generic;`n" + ($body -join "`n")
Add-Type -TypeDefinition $src -Language CSharp
$fails = [OCP.TerrainVerify]::Run()
if ($fails -gt 0) { exit 1 }
