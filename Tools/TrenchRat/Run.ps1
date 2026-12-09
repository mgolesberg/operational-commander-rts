# Headless trench-rat behavior checks (see VerifyTrenchRat.cs).
# Same CodeDom trick as Tools/BalanceMatrix: pure-C# sim sources plus
# the shared MathF shim. Exits 1 on any FAIL.
# If the temp dir is not writable, set $env:OCP_PROBE_TEMP to a writable dir.
param()
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent (Split-Path -Parent $here)
if ($env:OCP_PROBE_TEMP) { $env:TEMP = $env:TMP = $env:OCP_PROBE_TEMP }
$files = @(
    "$root/Tools/BalanceMatrix/Shim.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/MapData.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/ITerrainQueries.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/TerrainSpeedTable.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/UnitTracker.cs",
    "$root/Assets/_Project/Scripts/Runtime/Map/FlowField.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/DirectFire.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/DirectAim.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/Flanking.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/CrestMemory.cs",
    "$root/Assets/_Project/Scripts/Runtime/Simulation/UnitOrders.cs",
    "$here/VerifyTrenchRat.cs"
)
$body = $files | ForEach-Object { (Get-Content $_) -notmatch '^\s*using\s' }
$src = "using System;`nusing System.Collections.Generic;`n" + ($body -join "`n")
Add-Type -TypeDefinition $src -Language CSharp
$fails = [OCP.TrenchRatVerify]::Run()
if ($fails -gt 0) { exit 1 }
