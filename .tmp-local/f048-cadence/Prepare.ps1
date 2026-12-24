$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$core = '../../Assets/_Project/Scripts/Sim/Core'

function Edit-Source([string]$name, [hashtable]$changes) {
    $source = (Get-Content -LiteralPath "$core/$name" -Raw).Replace("`r`n", "`n")
    foreach ($marker in $changes.Keys) {
        if (!$source.Contains($marker)) { throw "Missing benchmark marker in $name" }
        $source = $source.Replace($marker, $changes[$marker])
    }
    Set-Content -LiteralPath $name -Value $source -Encoding UTF8
}

$direct = 'bool EvaluationDue(int id, int slot, int primary) => slot == primary ||'
Edit-Source 'Simulation.GameplayUnits.cs' @{
    $direct = "#if EVERY_TICK`n            bool EvaluationDue(int id, int slot, int primary) => true;`n#else`n            $direct"
    '(((long)airWorld.Tick + id * 31L + slot) & 3) == 0;' = "(((long)airWorld.Tick + id * 31L + slot) & 3) == 0;`n#endif"
}

$indirectGate = @'
                        if (!ready && (explicitOrder || slot != units.PrimarySlot(id) &&
                            (((long)world.Tick + id * 31L + slot) & 3) != 0)) continue;
'@
$indirectAcquire = 'private int AcquireTarget(int id, TrackedUnit shooter, int slot, IndirectWeaponSettings settings, bool explicitAttackMove)'
Edit-Source 'Simulation.IndirectWeapons.cs' @{
    $indirectGate.Replace("`r`n", "`n") = "#if EVERY_TICK`n                        if (!ready && explicitOrder) continue;`n#else`n$($indirectGate.Replace("`r`n", "`n"))`n#endif"
    "$indirectAcquire`n            {" = "$indirectAcquire`n            {`n#if COUNT_EVALUATIONS`n                global::Program.PropelledEvaluations++;`n#endif"
}

$select = 'bool SelectDirect(int id, int s, TrackedUnit shooter, bool hull, out int target)'
$building = 'bool AimAtBuilding(int id, int slot, TrackedUnit shooter, Occluder building, bool hull, out WeaponPoint aim)'
$unit = 'bool AimAtUnit(int id, int slot, TrackedUnit shooter, TrackedUnit other, bool hull, out WeaponPoint aim, WeaponPoint? from = null)'
Edit-Source 'Simulation.GameplayTargeting.cs' @{
    "$select`n            {" = "$select`n            {`n#if COUNT_EVALUATIONS`n                global::Program.DirectEvaluations++;`n#endif"
    "$building`n            {" = "$building`n            {`n#if COUNT_EVALUATIONS`n                global::Program.DirectCandidates++;`n#endif"
    "$unit`n            {" = "$unit`n            {`n#if COUNT_EVALUATIONS`n                global::Program.DirectCandidates++;`n#endif"
}
