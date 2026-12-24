# Explosive gameplay verification

2026-12-13. [Design and accepted data](explosives_v0.2.0.md). Run commands from the Unity project root.

## Gameplay checks

| Gate | Result |
|---|---|
| `dotnet run --project Tools/Sim/Sim.csproj -c Release` | Passed. Attack Ground reached a building whose center was beyond the search radius. A checkpoint with two rounds in flight continued deterministically. |
| `simdamage` | Passed. Seed 1234, 100,000 clear reference rolls. 95,944 exceeded 10 HP at L, 50,182 exceeded 4 HP at C, 251 hits at 4C, zero at 5C. |
| `groundproposal` | Passed. All 15 live damage definitions and four unit armor sets match the table. All 60 clear contact means passed with 100,000 draws each, seed 1234. |
| `simfire`, `simresolve`, `unitcommands`, `trenchrat`, `armor` and `fixedball` | Passed direct-fire, order, terrain, armor and flight regressions. |
| `powershell.exe -File Tools/BlastProbe/Run.ps1` | Passed unified checks and historical comparisons. The retired profile code lives only under Tools/Sim/Legacy. |

For a named mode append `-- simdamage` or the corresponding mode to the first command.

A separate static check matched lethal and casualty radii, both damage fields and burst height across all 15 ground cards, serialized assets and editor factories. The inherited damagePerHit field records the sum of both bases in milli-HP for display. The live resolver uses the separate bases.

The [headless integration fixture](../Tools/Sim/ExplosionGameplayChecks.cs) uses a 400 m flat world, seed 1234, one friendly target at the ordered point, one round and zero spread. The target kneels before impact. The ground order caused exactly one 25,360 milli-HP loss. A separate headless height check caused one 29,677 milli-HP loss. Both match the equations. Other fixtures check 125 view directions, overlap merging, a terrain crossing, six partial-cover facing and component combinations, roof equality and one centimeter above, building destruction, reversed exhaustive hash parity, checkpoint round trips and rejection of the prior schema.

## Unity

2026-12-13. The initial batch attempt exited 198 during licensing. The subsequent Unity 6000.6.11f1 run passed in Play Mode and logged `EXPLOSION PLAY MODE PASS damageMhp=25360`. Automated checks ran with graphics disabled. No manual visual observations were made.

### Combat test scenes

Use **OCP > Build Combat Test Scenes** to regenerate all three local scenes in `Assets/_Project/Scenes`. The repository ignores generated scenes. Open any scene and press Play. All use seed 1234.

- `Test_Groundbursts.unity` schedules a grenade, 81 mm mortar, 155 mm shell and 500 lb bomb at 4, 11, 18 and 25 seconds. Each site has fresh infantry, buggies, mortar carriers and tanks at 5, 15, 30 and 60 m from the center. The panel shows remaining HP. Select 1 through 4 to revisit sites or follow impacts automatically. These controlled bursts enter the simulation impact queue without a delivery unit.
- `InfAmbushScene.unity` starts an undamaged tank at (100, 240) on Quiet Move toward (370, 240). Eight infantry hold fire on a southwest arc about 100 m from (225, 240). Crossing x = 225 queues Idle for the tank and Chase against it for each infantry unit. Seed 1234 passed headlessly with eight shots on release, continued eastward movement and no pre-trigger damage or firing. On 2026-12-14 the headless fixture read the shared rifle, infantry and tank assets and isolated the opening volley by disabling tank return fire. All eight shots carried 29,000 milli-HP on tick 152 and the tank lost 115,555 milli-HP. A temporary comparison changing only the base damage to 19,000 yielded 40,865 milli-HP lost. With the earlier six positions the corresponding losses were 92,115 and 32,829 milli-HP. These are headless measurements. The Unity check separately verifies the equipped asset, shot damage and positive HP loss.
- `InfAmbushScene6.unity` uses the earlier six positions on the same arc. Keep the filename because it selects the formation. Regenerate with **OCP > Build InfAmbushScene6**. The headless opening volley at tick 152 deals 92,115 milli-HP. Run `OCP.Editor.CombatSceneValidation.AmbushSix` for Play Mode.

The Play Mode entry points `OCP.Editor.CombatSceneValidation.Range` and `OCP.Editor.CombatSceneValidation.Ambush` previously passed with the eight-infantry fixture. Play Mode verification after restoring the formation is pending. Headless `dotnet run --project Tools/Sim/Sim.csproj -c Release -- combat-scenes` passed target spacing, damage isolation, checkpoint continuation, quiet approach and release timing.

### Single ground impact

Run the ground-only check with a licensed editor from PowerShell.

~~~powershell
& 'D:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe' -batchmode -nographics -projectPath $PWD.Path -executeMethod OCP.Editor.ExplosionValidation.Run -logFile -
~~~

Expect `EXPLOSION PLAY MODE PASS damageMhp=25360`. The fixture clones the authored ground asset and zeroes spread. It checks one impact, one health change and one flash at the ground point. The scene and validator scan found no remaining elevated burst checks.

## Barrage performance

Intel Core i5-9400, Windows, Release .NET 7, single-threaded explosion processing, 10 km square and 50,000 units, seed 1234. Each layout uses 100 warm-up batches and 1,000 timed batches. The flat heightfield has no walls, walls at five of ten impact sites, or walls at all ten. These layouts exercise unit and building cover. Uneven terrain traversal is outside these timing results. Simultaneous explosions reuse sites. Timings exclude unrelated tick work and Unity rendering.

The final focused run used `dotnet run --project Tools/Sim/Sim.csproj -c Release -- benchmark-barrage 1000 gate` while a separate stress run was active. All three layouts met the proposed p95 below 10 ms and zero warmed allocations at 50 explosions averaging 100 targets. Counts are means per batch. Timings are milliseconds. Tests count box intersections.

| Layout | Bursts | Targets per burst | Median | p95 | p99 | Rejected | Rays | Tests | Bytes |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| flat | 50 | 100 | 4.527 | 7.016 | 11.344 | 4419 | 1941 | 2682 | 0.0 |
| mixed | 50 | 100 | 5.058 | 8.331 | 11.794 | 4419 | 2703 | 3821 | 0.0 |
| obstructed | 50 | 100 | 5.428 | 8.193 | 15.006 | 4419 | 3461 | 5200 | 0.0 |

### Full run

The full `benchmark-barrage` sweep started before the final changes to posture handling and query padding. These stationary fixtures have no kneeling units, riders or damageable buildings. The focused results above include those code changes. Other verification processes ran during parts of the sweep. Measurements describe this machine and workload.

| Layout | Bursts | Targets per burst | Median | p95 | p99 | Rejected | Rays | Tests | Bytes |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| flat | 50 | 100 | 4.099 | 4.473 | 5.533 | 4419 | 1941 | 2682 | 0.0 |
| flat | 1 | 50 | 0.032 | 0.043 | 0.055 | 44 | 7 | 9 | 0.0 |
| flat | 1 | 500 | 0.811 | 1.087 | 1.550 | 441 | 446 | 1294 | 0.0 |
| flat | 10 | 100 | 0.821 | 0.959 | 1.075 | 884 | 387 | 535 | 0.0 |
| mixed | 50 | 100 | 4.603 | 5.092 | 6.272 | 4419 | 2703 | 3821 | 0.0 |
| mixed | 1 | 50 | 0.037 | 0.056 | 0.063 | 44 | 19 | 22 | 0.0 |
| mixed | 1 | 500 | 0.806 | 0.943 | 1.225 | 441 | 465 | 1422 | 0.0 |
| mixed | 10 | 100 | 0.920 | 1.438 | 2.426 | 884 | 540 | 762 | 0.0 |
| obstructed | 50 | 100 | 5.201 | 7.895 | 11.459 | 4419 | 3461 | 5200 | 0.0 |
| obstructed | 1 | 50 | 0.044 | 0.064 | 0.091 | 44 | 29 | 34 | 0.0 |
| obstructed | 1 | 500 | 0.826 | 0.975 | 1.246 | 441 | 478 | 1542 | 0.0 |
| obstructed | 10 | 100 | 1.010 | 1.104 | 1.354 | 884 | 691 | 1037 | 0.0 |

### Stress cases

At 50 x 500 and 100 x 1,000, processing exceeded the regular 10 ms budget in every layout. The flat 50 x 500 run also recorded a small allocation averaged across the batches. These cases have no separate acceptance threshold.

| Layout | Bursts | Targets per burst | Median | p95 | p99 | Rejected | Rays | Tests | Bytes |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| flat | 50 | 500 | 40.352 | 65.597 | 94.111 | 22102 | 22256 | 64522 | 0.2 |
| flat | 100 | 1000 | 236.701 | 338.263 | 436.240 | 88385 | 99940 | 535234 | 0.0 |
| mixed | 50 | 500 | 43.888 | 70.658 | 96.615 | 22102 | 23204 | 70897 | 0.0 |
| mixed | 100 | 1000 | 241.452 | 368.299 | 480.669 | 88385 | 101153 | 560492 | 0.0 |
| obstructed | 50 | 500 | 42.829 | 60.587 | 96.084 | 22102 | 23825 | 76901 | 0.0 |
| obstructed | 100 | 1000 | 235.101 | 259.803 | 299.154 | 88385 | 102637 | 585797 | 0.0 |

## Standing BalanceMatrix

`powershell.exe -File Tools/BalanceMatrix/Run.ps1` returned 1 on 2026-12-13. The only failure was the previously recorded Browning frontal tank result at 349.8 seconds against a strict under-300 second threshold. No direct-fire tuning changed. Cells give mean seconds and mean shots at 300 m.

| shooter | buggy | buggyFlanked | tankFrontal | tankSide | tankSideFl |
|---|---:|---:|---:|---:|---:|
| inf4 | 0.0 (3.0) | 0.0 (2.7) | 36.3 (75.1) | 10.6 (23.7) | 10.3 (23.1) |
| inf6 | 0.0 (3.3) | 0.0 (3.0) | 27.0 (84.6) | 7.6 (26.4) | 6.3 (22.6) |
| inf8 | 0.0 (3.4) | 0.0 (2.9) | 19.5 (82.4) | 5.5 (26.5) | 4.5 (22.5) |
| browning | 3.6 (5.8) | 2.3 (4.1) | 349.8 (467.5) | 105.4 (141.5) | 100.5 (135.1) |
| asteroid | 1.9 (2.9) | 1.2 (2.2) | 61.4 (62.4) | 18.2 (19.2) | 13.3 (14.3) |
| midcan | 1.3 (1.4) | 0.4 (1.1) | 42.2 (15.1) | 11.6 (4.9) | 7.4 (3.5) |
| tnkcannon | 0.0 (1.0) | 0.0 (1.0) | 37.7 (5.7) | 9.3 (2.2) | 4.2 (1.5) |
