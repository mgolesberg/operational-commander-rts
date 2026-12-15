# FEATURES

> Numbered features promoted by the human. Newest additions appear first, regardless of status. New requests go in the [unverified backlog](BACKLOG_UNVERIFIED.md). Release assignments live in the [roadmap](ROADMAP.md).
> Version labels for historical closures use the proposed repository baseline.


## F-035: Groundburst damage and blast armor proposal

- **Status:** Done (verified)
- **2026-12-13 evidence:** Groundburst_damage_1000.xlsx refreshed using ResolveMhp for 300 clear scenarios (100,000 trials each, seed 1234) and 1,000 infantry rolls per profile (seed 6842). All 15 profiles passed groundproposal. simdamage verified 25% at 5 m and the 9 HP cutoff at 10 m.
- **2026-12-14 verification:** Release groundproposal passed all 15 assets and 60 means at seed 1234 with 100,000 trials per row. The clear tank result was 163.076 HP before the cap, above 162 HP. The separate unit update supplies the current buggy armor values.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Compare all 15 ground rows and four units under the unified equations without changing direct armor.
- **Steps:** [x] Propose whole HP inputs independent of crater geometry. [x] Validate seeded outcomes.
- **Acceptance:** Run `dotnet run --project Tools/Sim/Sim.csproj -c Release -- groundproposal` from Unity root. Use the [proposal fixtures, thresholds and results](../../operational-commander-rts/Docs/explosives_v0.2.0.md). Require at least 162 HP mean damage before the health cap for the clear 155 mm tank case.
- **Notes:** 2026-12-12 seed 1234, 100,000 trials per row. All 60 means passed. The 155 mm, 227 mm and 250 lb contact means increase in that order across all four units. Tank depletion rates were 39.8%, 57.1% and 75.6%. Bomb scaling and matched blast checks passed. 2026-12-13 applied the accepted damage and armor values to the cards, assets and scene builder. The gate compares the table to every asset.
## F-034: Unified explosive damage

- **2026-12-13 revision:** Require >95% above 10 HP at L, 50% ±0.5 percentage points above 4 HP at C and <25% above 9 HP at C. Release simdamage, groundproposal and BlastProbe passed. Seed 1234, 100,000 trials per profile, clear 0.5 m², no modifiers or blast. All 13 fragmenting profiles passed. [Results](../../operational-commander-rts/Docs/explosives_v0.2.0.md#measured-gameplay-outcomes) supersede the previous inclusive 4 HP check.

- **Status:** Done (verified)
- **2026-12-14 verification:** Release simdamage, simfire, simresolve, groundproposal and BlastProbe passed. On the reference i5-9400, 32 GiB, .NET 7 Release, benchmark-barrage 1000 gate measured flat, mixed and obstructed p95 of 4.857, 5.241 and 5.395 ms with zero warmed bytes per batch. Seed 1234, 10 km, 50,000 units, 50 bursts averaging 100 targets, 100 warm-ups and 1,000 timed batches per layout. Unity evidence is the 2026-12-13 Play Mode pass.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Use one explosive resolver for units and buildings, with separate fragmentation and blast calculations and shared tank frontal protection.
- **Steps:** [x] Record [the design](../../operational-commander-rts/Docs/explosives_v0.2.0.md). [x] Implement and test pure equations with synthetic inputs. [x] Update template and definitions. [x] Replace profiles and integrate nine-ray exposure. [x] Verify headless gameplay. [x] Measure the 50 x 100 barrage gate and both larger stress cases. [x] Verify Unity Play Mode.
- **Evidence (2026-12-12):** `dotnet run --project Tools/Sim/Sim.csproj -c Release -- simdamage` passed. With seed 1234 and 100,000 trials per distance, the exposed reference target exceeded 10 HP at L in 95,944 trials, reached 4 HP at C in 50,079 and took fragmentation at 4C in 221. Early rejection skipped 99,779 at 4C without losing a hit. Synthetic exposure checks included shared frontal reduction and blast-only damage. Default Release Sim, simfire, simresolve and BlastProbe passed on existing gameplay.
- **Acceptance:** Follow section 7 of the linked design for fixtures, thresholds, commands and integration checks. Require seeded optimized and exhaustive damage parity, including blast-only frontal protection.
- **Notes:** D-083. See the [integration checks and benchmark](../../operational-commander-rts/Docs/ExplosionVerification.md). Unity Play Mode subsequently passed the 25,360 milli-HP ground fixture on 2026-12-13. No release assigned.

## F-033: ADR-001 snapshot presentation

- **Status:** Implemented. Automated checks passed 2026-12-12. Verified in Unity.
- **2026-12-14 verification:** Snapshot and picking checks passed. Minimap position and HP display verified by the owner.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Use Sim snapshots for MapView, minimap, health bars, selection and GroundPoint.
- **Steps:** [x] Remove paint-only rendering and local HP. [x] Bind standalone unit views and route picks to Sim. [x] Inspect visual output.
- **Acceptance:** Run `dotnet run --project Tools/Sim -c Release` on seed 1234. A 1 m hull must replace a flat sample despite 7 m paint and a downward ray from 4 m must hit at 3 m within 1 mm. Require 7500 to 6500 milli-HP with maximum 10000 unchanged. Run `OCP.Editor.TerrainLaneSceneValidation.RunGameplay` in Unity. Displace one view 20 m and require the original Sim hitbox to be picked. In OrderQueue check a selected unit after a move and damage, requiring the minimap marker within one marker width of the projected position and the bar fraction within 0.01 of Sim HP divided by maximum HP.
- **Notes:** Headless and Unity 6000.6.11f1 automated checks passed. The interactive visual check is outstanding.

## F-032: ADR-001 standalone harness worlds

- **Status:** Done. Human decided to ignore the browning on tank timeframe for now.
- **2026-12-14 verification:** Release regressions matched all 35 cells across terrain paths and failed only the 709.0 s Browning frontal tank cell. simresolve reported zero body flips and 1 mm worst sweep difference. RunGameplay was blocked at Editor startup.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Bind every standalone gameplay and terrain harness to a Sim world.
- **Steps:** [x] Use the Sim project for all five entry points. [x] Use Sim terrain for reference queries. [x] Run the firing lanes through fixed gameplay ticks.
- **Acceptance:** Run the five Tools subdirectory Run.ps1 scripts and `dotnet run --project Tools/Sim -c Release -- regressions`. Require zero failing scenarios and identical outputs for 35 balance cells with direct and bounded Sim terrain, each below 300 s. Run `simresolve` on seed 1234 for 2000 rays with zero body flips and at most 2 mm difference. Unity RunGameplay must register both units in each of four lanes, observe shots on all lanes and at least one target health decrease.
- **Notes:** On 2026-12-12 all comparisons agreed, simresolve measured 1 mm maximum sweep difference and all four lanes dealt damage. BalanceMatrix reported the existing 349.8 s Browning frontal tank cell. No stat or gate edits.

## F-031: Retire legacy gameplay movement

- **Status:** Done (verified)
- **2026-12-14 verification:** Road, queue, portal restore and invalidation passed. Move followed by queued PriorityMove verified by the owner.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Remove the legacy movement driver from Simulation.GameplayUnits.cs while preserving gameplay orders.
- **Steps:** Share Sim steering, horizontal integration and regional route fields. Keep gameplay queue ownership. Remove the legacy field, driver, overlap pass and OrderBook wrapper.
- **Acceptance:** Run `dotnet run --project Tools/Sim -c Release` from the Unity root. On the seed 1234 single-vehicle road course require 100.01 m X on tick one from 100 m facing east (0.0001 m tolerance), queued arrival within ArrivalM and zero centimeter drift for ten idle ticks. Require concurrent detours and construction invalidation to pass. In the seed 1234 two-unit portal fixture, command one unit across a blocked tile boundary and restore after the first movement tick. Require zero blocked positions, identical centimeter positions for 400 ticks, arrival within 2 m and equal final hashes. In the Order Queue scene submit Move then queued PriorityMove to an unobstructed destination and verify both legs execute in sequence and the final queue is empty.
- **Notes:** Headless acceptance passed. Source search found no old driver calls. Release unitcommands, phase1, trenchrat, armor and simfire passed. Sim.Core and Sim.Tests compiled against Unity 6000.6.11f1 references. The combined regressions matched all 35 reference cells but failed the standalone balance threshold for Browning vs frontal tank (349.8 s, limit <300 s). No stats changed. Portal searches run synchronously and large-map cost is unmeasured. 2026-12-12 OrderBook deletion (D-082): public order mutators are Simulation-internal, Phase1Parity is deleted, and every headless harness (UnitCommands, TrenchRat, Armor, SimFire) issues Commands through Simulation.Step via the shared GameplaySim fixture (QuickestKill added to IGameplayOrderView). Re-baselined deltas: 1/30 s timings to 0.1 s ticks, cm-quantization tolerance on sub-cm gates, HoldFire-first setup silencing, spawn-before-first-tick ordering, chase-on-interior now Invalid instead of drop-to-Idle. Only remaining regressions failure is the same Browning balance cell.

## F-030: Simulation weapon authority and replay

- **2026-12-14 scene coverage.** Release combat-scenes passed the six- and eight-infantry ambushes on tick 152 with seed 1234. The [six-infantry scene](BACKLOG_UNVERIFIED.md#six-infantry-ambush-scene) remains unnumbered pending Play Mode verification.

- **2026-12-14 ambush regression.** Scene builders load shared unit and weapon assets directly. Release Sim combat-scenes checks the Pulse Rifle asset and the seeded opening volley. The Unity validator also checks the assigned rifle and emitted shot damage. Play Mode pending.

- **Balance verification (2026-12-14):** Tools/BalanceMatrix/Run.ps1 now exercises the Sim fixed-point shot pipeline. Five centered shots at 300 m with seed 1234 verified 2 and 14 HP flat deductions, 50-90% frontal reduction within 1 milli-HP and zero minimum damage. Both terrain paths agreed across all 35 cells (200 infantry or 400 gun trials per cell). Only Browning vs frontal Iron Curtain exceeded the 300 s limit at 709.0 s. Play Mode remains pending.

- **Status:** Done (verified)
- **2026-12-14 verification:** Direct and indirect fire and gameplay replay passed. Tracers and ballistic presentation verified by the owner.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Advance live weapon control in Sim.Core with integer decision math and restore its state through checkpoints and replay.
- **Steps:**
  - [x] Build integer direct shots and clip them against Sim terrain before body traversal.
  - [x] Move ballistic indirect forecast, ammo, cadence, RNG, in-flight rounds, and impacts into Simulation.Step.
  - [x] Include live weapon configuration, mutable state, and combat memory in gameplay checkpoint hashing and restore.
  - [x] Verify the default headless suite, direct parity, firing parity, and the Unity assembly boundary.
  - [x] Verify tracer and ballistic presentation in the generated Unity scenes.
- **Acceptance:** Run `dotnet run --project Tools/Sim/Sim.csproj -c Release`. In the seed 1234 direct fixture, fire five shots at a unit 50 m away, then place a ray-blocking berm and fire five more. Require unchanged target HP during the blocked shots and a tracer distance within 19–30 m. In the indirect fixture, issue Attack Ground at 100 m with zero dispersion and two rounds at a 300 ms cadence. Require launches at ticks 1 and 4, no damage ahead of arrival, two impacts and no ammo remaining. Run the seed 1234 gameplay replay for 660 ticks. At tick 600 require two rounds in flight and one round still in the mortar. Continuous verification and a seek from that checkpoint must reproduce the final hash, three impacts, zero ammo and the exact target HP. Protocol replay must retain its golden hash.
- **Notes:** Legacy raster-map adapters support standalone probes. Restoring a live world with authored paint or a terrain speed table requires the same content supplied at recording. The diagnostic firing-range and explosives demos keep their scripted presentation clocks. The full headless regression suite still reports the existing Browning Pulsar frontal-tank balance failure at 349.8 seconds.

## F-029: Simulation live position registry

- **Status:** Done (verified)
- **2026-12-14 verification:** Native positions, elevation and stable IDs passed. Unity presentation of live positions verified by the owner.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Store live unit positions in Simulation's centimeter slots and use the Simulation spatial index for live proximity queries.
- **Steps:**
  - [x] Store horizontal coordinates and base elevation in Simulation slots and carry sub-centimeter horizontal displacement between ticks.
  - [x] Read live positions through the gameplay view, Simulation snapshots, and combat queries.
  - [x] Verify command-path movement, elevation, and stable unit identity after removal.
  - [x] Verify presentation in Unity Play Mode.
- **Acceptance:** Run `dotnet run --project Tools/Sim/Sim.csproj -c Release`. In the seed 1234 flat 400 m course, move from x=100 m and brake after two ticks. Require exact native x coordinates of 10,001, 10,004, 10,007 and 10,012 cm at the checked ticks. Reverse from the same start and require zero visible displacement on the first tick and 2 cm after two. On shallow water, require 1 cm after two ticks and 10 cm per tick at cruise. Spawn infantry at (100.004, 100.006) m and require its snapshot at (10,000, 10,001, 0) cm. Raise terrain beneath it and require 10 cm elevation after one tick and 50 cm after five, with the gameplay view matching. Remove unit 0 from the three-unit command fixture and require the spatial query around unit 2 to return ID 2 even after its dense slot changes.
- **Notes:** Gameplay steering and view reads still use meters and radians at their interfaces. Gameplay checkpoint serialization remains pending.

## F-028: Simulation flank and crest memory

- **Status:** Done (verified)
- **2026-12-14 verification:** The default Release suite passed the seeded memory boundaries and isolation checks. Both simdirect and simfire passed. Presentation is tracked separately under F-030 and F-033.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Own per-unit flank and crest history in Simulation and share it across grounding, target scoring, and direct impacts.
- **Steps:**
  - [x] Initialize both histories by gameplay unit ID in Simulation.
  - [x] Preserve the existing time windows, crest threshold, and hit multipliers.
  - [x] Run memory boundary and firing parity checks.
- **Acceptance:** In the default `dotnet run --project Tools/Sim/Sim.csproj -c Release` suite, start with two registered vehicles and one infantry unit with empty histories. Record perpendicular hits 10 seconds apart. Require exact 1,000 and 1,500 per-mille results for the hit pair, expiration beyond 10 seconds, and no shared history or infantry bonus. Feed one unit heights of 20, 18, 23.99 and 24 m. Require crest activation at exactly 6 m of climb from the low, expiration at exactly 10 seconds, refresh on a subsequent 6 m climb, and reset on registration. Run `simdirect` and `simfire` through the same project for damage and target-selection parity.
- **Notes:** Gameplay-world checkpoints remain outside this transfer. The full regression suite reproduces the existing Browning Pulsar frontal-tank threshold failure.

## F-027: Simulation gameplay movement

The [Simulation live position registry](#f-029-simulation-live-position-registry) records the current centimeter-resolution acceptance. The positions below describe the pre-migration float fixture.

- **Status:** Done (verified)
- **2026-12-14 verification:** Movement and detours passed. Queued legs and large maps verified by the owner.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Advance gameplay movement in Simulation with the unit's authored acceleration, braking, turning, reverse travel, and terrain modifiers.
- **Steps:**
  - [x] Use the Simulation gameplay movement state directly for every gameplay order and remove the duplicate position mirror.
  - [x] Supply authored movement paint for Orders Demo, Crucible, and Gettysburg.
  - [x] Check movement through the normal Simulation command path.
  - [x] Check the Order Queue and large-map scenes in Unity Play Mode.
- **Acceptance:** Run `dotnet run --project Tools/Sim/Sim.csproj` from the Unity project root. At seed 1234, issue Move and Stop through `Simulation.Step` on a flat 400 m map. A wheeled unit at x=100 with 2 m/s² acceleration and 1 m/s² braking must move to x=100.01 and 100.04 m in the first two 0.1 s ticks and stop at 100.12 m, within 0.0001 m. A 90-degree pivot at 1 rad/s must turn 0.1 rad on the first tick with zero translation. A short reverse order must move 0.005 m on the first tick and preserve hull facing. The same wheeled unit in shallow water must travel 0.0025 m on the first tick and reach 1 m/s at steady state. In the generated Order Queue scene, complete queued legs and finish Idle with an empty queue. In each generated large-map scene, issue a 100 m Move and require at least 30 m travel within the existing 120-second check budget.
- **Notes:** The existing Simulation gameplay motion model supplies the movement dynamics. Large maps retain their authored terrain paint, use direct steering when the terrain route is clear, and compute a flow field for obstructed routes. In a headless open-route test on an Intel Core i5-9400, 1,024 wheeled units on a flat 10 km map ran 40 ticks with half starting in a shallow-water strip. The first tick took 15.11 ms and subsequent ticks averaged 1.36 ms, below the 100 ms Simulation tick interval. All positions agreed with the expected clear-ground and water travel within 0.01 m. The separate protocol movement model retains its existing replay and checkpoint behavior.

## F-026: Mandatory Simulation firing

- **Status:** Done (verified)
- **2026-12-14 verification:** Firing and resistance checks passed. Direct attacks, damage and tracers verified by the owner.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Use fixed-point shot aim, traversal, and damage for every Simulation gameplay unit.
- **Steps:**
  - [x] Initialize firing with gameplay state and remove the bind, unbind, and fallback paths.
  - [x] Move float shot implementations into headless reference tools and update standalone gameplay gates to use the compiled Simulation.
  - [x] Verify firing and tracers in Unity Play Mode.
- **Acceptance:** Run the default Sim suite and `simaim`, `simresolve`, `simdirect`, and `simfire` with `Tools/Sim/Sim.csproj`. At seed 1234, require live-fire twins to agree for 600 ticks and the weapon resistance fixture to lose exactly 9,000 milli-HP less for a matching weapon. In the live terrain fixture require five shots to damage a clear target and the next five to deal zero damage after inserting a berm. In the Unity command scene, issue a direct attack and verify both target damage and a tracer ending at the appropriate hit or terrain contact.
- **Notes:** Sim.Core compiled without the reference sources. Headless firing and edited-terrain checks passed. The float balance reference retains its existing Browning Pulsar threshold failure.


## F-025: Int32 gameplay health and damage

- **Status:** Done (verified)
- **2026-12-14 verification:** Int32 bounds passed. Serialized values and displayed HP loss verified by the owner.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Store gameplay HP and damage values as signed 32-bit milli-HP and subtract applied damage at that width.
- **Steps:**
  - [x] Narrow gameplay stores, spawn arguments, weapon definitions, and resolved-hit outputs.
  - [x] Keep wide fixed-point intermediates and cap resolved damage at the Int32 maximum.
  - [x] Run boundary checks, combat regressions, and the balance matrix.
  - [x] Verify existing Unity assets and in-scene HP updates in the Editor.
- **Acceptance:**
  - Run `dotnet run --project Tools/Sim/Sim.csproj`. In the seeded gameplay fixture, spawn a target with Int32 maximum current health, apply 1 milli-HP through the gameplay explosion entry point, and require exactly Int32 maximum minus 1. Apply Int32 maximum damage next and require zero health and a dead target.
  - Run the same project with `-- simdirect`. With the maximum representable damage roll, Int32 maximum base damage, 1.25× elevation, and 1.5× flank, require resolved damage capped at Int32 maximum. Ordinary seeded direct and explosive damage must pass `simdirect`, `simfire`, and `simdamage`.
  - In the generated command and explosives scenes, verify that existing serialized weapon and unit definitions read their existing values in milli-HP and that live landed HP loss matches the resolved damage within 1 milli-HP before the float presentation conversion.
- **Notes:** Headless checks passed on 2026-12-10. The balance matrix reproduced all 35 mean kill times in [Direct weapon damage calculation](#direct-weapon-damage-calculation), including the previously reported Browning Pulsar threshold failure. The command demo's high-health target uses Int32 maximum as its starting override.


## F-024: Simulation target selection and accuracy

- **Status:** Done (verified)
- **2026-12-14 verification:** Targeting and spread checks passed. Idle and Chase targeting verified by the owner.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Keep direct-fire target selection and authored accuracy calibration in Simulation. Pass authored weapon and mount values through the Unity adapter.
- **Steps:**
  - [x] Consolidate automatic target eligibility in the Simulation targeting code.
  - [x] Calibrate stationary spread and moving spread increase at simulation spawn.
  - [x] Verify target choices and seeded shot directions in headless tests.
  - [x] Verify the scene through Unity Play Mode.
- **Acceptance:**
  - Run `dotnet run --project Tools/Sim/Sim.csproj` from the Unity project root. At seed 1234, with a close ally, an enemy infantry target 40 m north, and an enemy vehicle 60 m east, require one shot per case through `Simulation.Step`. The north or east direction component must exceed 0.99 for the expected target. Check nearest enemy, vehicle preference, infantry fallback with the vehicle 101 m away and a 100 m weapon range, and an explicit Chase command overriding the vehicle preference. In two additional fresh runs, require identical shot directions between 34% authored accuracy and the equivalent pre-calibrated spread.
  - Run `dotnet run --project Tools/Sim/Sim.csproj -- regressions`. In the moving mount fixture, require component-wise equality for the first seeded shot with 100% stationary accuracy and 40% moving reduction versus the equivalent pre-calibrated spread. Require stationary shots to ignore the moving penalty.
  - In the generated command card scene, check an idle direct-fire mount preferring a vehicle and then issue Chase against enemy infantry. Verify one eligible target is engaged per shot and compare one stationary and one moving shot against the seeded headless behavior for equivalent spawn settings.
- **Notes:** Headless targeting, moving spread, `simaim`, and `simfire` passed on 2026-12-10. The full regression still reports the existing Browning Pulsar balance failure. Standalone PowerShell UnitCommands compilation reports a missing SimTerrainQueries reference. Unity gameplay runs the Sim-managed calibration and firing path. No authored stats changed.
## F-023: Instantaneous Simulation ray

- **Status:** Done (verified)
- **2026-12-14 verification:** Release benchmark-rays on the reference i5-9400, 32 GiB, .NET 7, seed 1234, 10 km, 10,000 units and 10,000 warmed queries per layout matched the scan with zero indexed allocations. Indexed vs scan p95 was 151.50 vs 1190.10 microseconds sparse and 110.60 vs 1187.30 clustered.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Return the first contact or map-exit point for a ray aimed through a point in space, with the terminating object kind and stable ID.
- **Steps:**
  - [x] Clip the ray to map boundaries and query the Simulation terrain and object indexes.
  - [x] Return IDs from both Simulation unit registries and provide an indexed box hook for future buildings.
  - [x] Compare indexed results against brute force and run the gameplay regressions.
- **Acceptance:** Run the default Sim suite from the Unity project root with `dotnet run --project Tools/Sim/Sim.csproj -c Release`. In flat, edited-terrain, synthetic building, and live unit fixtures, verify the exact centimeter endpoint and ID. Use seed 1234 for 10,000 indexed queries against a full scan and require identical results. Run the same command with `-- benchmark-rays` on sparse and clustered 10 km maps with 10,000 units and 10,000 warmed queries per layout. Require exact full-scan agreement, zero warmed allocations on the flat-terrain path, and lower indexed p95 in both layouts.
- **Notes:** Verified headless 2026-12-10. Default and gameplay regression suites passed. On Intel Family 6 Model 158, sparse indexed p95 was 158.80 us versus 1196.40 us for full scan, with 7.54 candidates per ray and 11.05 ms to build the index. Clustered indexed p95 was 86.90 us versus 1190.40 us for full scan, with 6.44 candidates per ray and 6.40 ms to build the index. Both warmed indexed runs allocated zero bytes. Flat terrain exercises elevation rejection. Detailed terrain crossing and live tracker refresh were covered for correctness, with separate performance measurements pending. Building gameplay remains future work.

## F-022: Sim regression revalidation — Done (verified)

- 2026-12-14 Renamed the scene to InfAmbushScene and restored the original eight infantry on the southwest arc. Release Sim combat-scenes passed with seed 1234 and eight shots on release. Unity Play Mode pending.
- 2026-12-13 Updated infambushtest to eight infantry on the same southwest arc. Unity Play Mode and Release Sim combat-scenes passed with seed 1234. All eight fired at 15.2 s while the tank continued east. No further implementation pending for this change.


- **2026-12-13 scene checks.** Unity 6000.6.11f1 Play Mode passed the single ground impact, Test_Groundbursts and infambushtest. Release Sim now includes the shared combat scene plan, impact checkpoint and synchronized Idle checks. The two scene requests remain unnumbered. [Evidence](../../operational-commander-rts/Docs/ExplosionVerification.md#combat-test-scenes).


- **2026-12-13 regression follow-up.** BlastProbe now checks the unified gameplay fixtures before the historical comparisons. Seed 1234 Attack Ground, partial cover, directional armor, building damage and checkpoint continuation passed headlessly. The recorded Browning frontal cell remains above 300 s. [Integration evidence](../../operational-commander-rts/Docs/ExplosionVerification.md). The unified damage request remains unnumbered.


- **2026-12-12 harness and presentation follow-up.** The five standalone scripts now run with Sim terrain. UnitCommands, TrenchRat, Armor, BlastProbe and simresolve passed. All 35 balance results match across two Sim query paths. Browning against frontal tank armor still takes 349.8 s against the under-300 s gate. The seed 1234 snapshot checks passed terrain revision, picking, HP and immutable previous values. Unity 6000.6.11f1 passed 32 terrain lanes and restart, selection with the view displaced 20 m from the Sim hitbox, all four firing lanes and five queued OrderQueue moves. Manual visual parity remains pending.

- **2026-12-12 scene follow-up.** Retired both Explosives demo scenes and MapTestDriver. Test_Map is terrain only. BlastProbe passed with its cover fixture. In `dotnet run --project Tools/Sim -c Release` (seed 1234), all 32 one-kilometer lanes accepted gameplay Move, stopped within 2 m and repeated arrival ticks and final hash on restart. A 60 m mixed lane finished strictly between road and rough controls. Unity 6000.6.11f1 `OCP.Editor.TerrainLaneSceneValidation.RunGameplay` passed all 32 lanes twice with views within 1 mm of Sim positions. Buggy road, rough and water times were 30.9, 47.0 and 117.0 s. The separate asset check in `Run` remains blocked by infantry mesh width (0.54 m versus 1 m).

- **2026-12-12 movement follow-up.** Gameplay uses shared Sim steering. The seed 1234 fixtures passed queued stopping, blocked routes and 400 ticks of checkpoint replay across a region boundary. See [Retire legacy gameplay movement](#f-031-retire-legacy-gameplay-movement) for the remaining Unity check and separate balance failure.

- **OrdersDriver split follow-up (2026-12-11).** The bootstrap retains the script GUID and scenario configuration. The fixed-step runner, snapshot presentation, and scenario scripts now have separate owners. The headless Sim suite passed. A seed 1234, one-unit runner smoke check on flat ground submitted Move and queued Priority Move, required zero ticks for a 50 ms frame and two ticks after another 160 ms, then queued Stop from the tick callback. At ticks 2 and 3 the runner and direct Step state hashes matched exactly. Unity 6000.6.11f1 assemblies compiled. The Order Queue scene Play Mode gate remains pending.

- **2026-12-10 update:** Added exact Int32 milli-HP damage boundary checks through the gameplay API. The default Sim suite and the direct and explosive damage suites passed. See [Int32 gameplay health and damage](#f-025-int32-gameplay-health-and-damage).

- **2026-12-14 verification:** The 2026-12-08 closure records the original run. Current regressions fail only the Browning frontal tank cell at 709.0 s. F-032 tracks the outstanding gate.
- **Completed:** 2026-12-08
- **Version:** v0.2.0
- **Goal:** Prove the new Sim preserves shipped gameplay by porting the existing headless harnesses and keeping them green.
- **Steps:**
  - [x] Port UnitCommands, TrenchRat, Armor, BlastProbe, and BalanceMatrix to run against Sim.Core/Sim.Content through Sim.Runner.
  - [x] Revalidate direct weapon hit boxes: three-dimension boxes per unit with seeded shots resolving against boxes.
  - [x] Revalidate explosives damage: lethal/casualty anchors, armor behavior, and cover ordering.
  - [x] Revalidate terrain speed modifiers: 155 class-by-terrain cases plus map-scene timing.
  - [x] Revalidate trench behavior: Hide/Idle sit and fire-from-trench checks.
  - [x] Revalidate unit controllability: order scenarios covering queue, Hold Fire, arrival, and override edges.
  - [x] Port the map lane speed scenes (Map Test Scene road/rough timing, Terrain Speed Test Scene lanes) to the Sim.Unity adapter and rerun their timing readouts.
  - [x] Delete all legacy unity scenes which are not part of these validations.
- **Acceptance:** All six gates green on seed 1234: UnitCommands, TrenchRat (22/22 or ported equivalent), Armor, BlastProbe, all 35 BalanceMatrix cells, and map lane timings within approved tolerances. Any intentionally changed behavior is recorded with its approving decision, not silently absorbed.
- **Notes:** Planned for v0.2.0. Added per owner request 2026-12-07 (D-072).
- **Evidence:** The existing Windows PowerShell UnitCommands, TrenchRat, Armor, BlastProbe, and BalanceMatrix suites passed on OCP.Runtime. The matrix reported 35 finite cells. This is the legacy baseline for the port.
- **Scene verification:** Unity 6000.6.11f1 regenerated 16 test scenes and verified 89 saved 3D unit views. The Map Test and Terrain Speed Test use Sim.Runner fixed ticks and interpolated Sim.Unity poses. The 60 m road and rough lanes arrived at 3.80 s and 4.70 s, within 0.15 s of the updated 30 Hz reference at 3.70 s and 4.57 s. All 32 one-kilometer runs completed twice at identical ticks, with buggy road, rough, and water results of 30.90 s, 47.00 s, and 117.00 s.
- **Headless verification:** Run Tools/Sim/Sim.csproj with the regressions argument. All five original suites passed. On flat authoritative Sim terrain, all 35 matrix cells and four seeded armor configurations matched the reference resolver. The new box test matched 1,024 seeded rays across the four dimensions (0.0001 m hit-distance tolerance). Five hundred matched bursts per case confirmed damage ordering for open, shallow, deep, and armored exposure using the Sim terrain adapter.
- **Remaining:** Authority migration complete for all five harnesses (OrderBook ray resolvers and blast exposure sampling now bind Sim terrain mirrors; standalone Run.ps1 scripts keep the legacy MapData-sampling baselines green). Open threads: Unity PlayMode re-verification of the seven kept scenes needs an Editor session; order-queue logic itself stays in OrderBook (the system under test), with Sim-native orders covered separately under F-017.
- **Sim authority evidence (2026-12-08):** New `OrderAuthorityChecks` prove Sim-side controllability on seed 1234: a group order arrives inside the 200 cm radius, a follow-up order arrives in turn, a mid-order direct velocity overrides steering for that member only, a mid-order removal drops the member while the rest arrive, and a twin run replays identically. `GroupOrderChecks` proves Sim-authority trench traversal: a 5-member group crosses a depressed trench with every member below datum. The regressions entry point runs all five migrated suites plus the new checks: UnitCommands, TrenchRat (22/22), Armor, BlastProbe, and all 35 BalanceMatrix cells pass, and the matrix matches the card-sync table above exactly.
- **Sim migration evidence (2026-12-08):** New `Tools/Sim/SimTerrainAuthority.cs` (Sim.exe-only) mirrors any legacy height grid into authoritative Sim terrain: one skirted patch per connected non-zero region, sign-aware vertex sharing so flat floors and plateaus extend to shared edges, BlocksRays|BlocksVision flags, seed-1234 1 km worlds, loud failure on rejection. `CommandSim`/`TrenchSim` accept an optional `IDirectRayResolver` (default keeps the compatibility resolver); RegressionChecks passes `OccludedDirectRayResolver` over mirrored Sim terrain for every ray the harnesses fire. BlastProbe threads an `IExplosionTerrain` mirror through its shadow, body-exposure, and cover-scene checks; pure-math checks (anchors, frag lottery, ballistics solver, ground-burst profiles, demo aim) are unchanged shared authority. Two model notes: cross-facing blast equality uses a 0.001 tolerance because identical ray sets summed in different face order differ by 5e-8 in float (gameplay granularity is ~0.1); degenerate rays that start buried or drop vertically into a 1-cell trench resolve against Sim interpolation (overhead 1.0 m, along-trench 1.5 m, both below the 2 m full-shadow floor) instead of the legacy flat-cell exact zero.
- **Scene mapping (2026-12-08):** All 16 Test_*.unity scenes map 1:1 to TestSceneBuilder outputs with no orphaned files and no code references outside the builder. Deleted the 9 legacy scenes plus metas (BuggyVsInfantry, CommandCard, Controls, MarineLines, MortarRange, Orders, Transport, UnitPresentation, Vehicles). Kept the 7 gate scenes (OrderQueue, TrenchRat, Explosives, ExplosionCover, FiringRange, Map, TerrainSpeed). All deleted scenes regenerate from the OCP menu (Build All Test Scenes); kept scenes were not touched.
- **Menu cleanup (2026-12-08):** the 9 legacy builders and their OCP menu entries are now removed from `TestSceneBuilder` (Build All builds only the 7 gate scenes; the shared order-scene helper is OrderQueue-only), and the orphaned `MortarRangeValidation` and `SimpleBob` scripts plus their metas are deleted. Deleted scenes no longer regenerate from the menu; the 9 legacy .unity files stay deleted.
- **OrderBook deletion evidence (2026-12-12, D-082):** the unbound GameplayUnits path is gone (public mutators Simulation-internal, `Phase1Parity` deleted) and every headless harness issues Commands through Simulation.Step via the shared `GameplaySim` fixture. Default suite, unitcommands, trenchrat, armor, and simfire green on seed 1234; combined regressions pass everything except the pre-existing Browning-vs-frontal-tank balance cell (349.8 s vs <300 s). Recorded re-baseline deltas: 1/30 s timings to 0.1 s ticks (road/rough lane arrival 37/46 ticks, cannon traverse first fire exactly 3.00 s, protection 7.61/8.61 unchanged), cm-quantization tolerance on sub-cm gates (cruise over 10 ticks, launch 0.005 m), HoldFire-first setup silencing with spawn-before-first-tick ordering, 30-tick trench-hold settle before the measured Hide window, chase-on-interior now Invalid with order retained, flank bombardment 22 ticks for the same one-shot memory, and seat-angle-independent aim evaluated at the rider's own x. `CheckSimArmor` compares Simulation twins; `QuickestKill` is a read on `IGameplayOrderView`.
- **Card sync:** D-078 records the authored changes. The new 34.7 m/s buggy cap implies an 8.601 m stop at the 70 m/s² braking rate and passes the kinematic check within 0.01 m.

**Fresh BalanceMatrix after the card sync**

Mean seconds to kill at 300 m (mean shots). All 35 cells passed.

| Shooter | Buggy | Buggy flanked | Tank frontal | Tank side | Tank side flanked |
|---|---:|---:|---:|---:|---:|
| inf4     |      0.0 (3.0) |      0.0 (2.7) |    29.9 (62.3) |    10.0 (22.6) |     9.7 (22.0) |
| inf6     |      0.0 (3.3) |      0.0 (3.0) |    22.3 (70.5) |     7.2 (25.1) |     6.0 (21.5) |
| inf8     |      0.0 (3.4) |      0.0 (2.9) |    16.0 (68.5) |     5.1 (25.3) |     4.2 (21.6) |
| browning |      3.6 (5.8) |      2.3 (4.1) |  128.1 (171.8) |    72.9 (98.2) |    68.6 (92.5) |
| asteroid |      1.9 (2.9) |      1.2 (2.2) |    58.1 (59.1) |    18.0 (19.0) |    13.0 (14.0) |
| midcan  |      1.3 (1.4) |      0.4 (1.1) |    42.2 (15.1) |     11.6 (4.9) |      7.4 (3.5) |
| tnkcannon|      0.0 (1.0) |      0.0 (1.0) |     37.7 (5.7) |      9.3 (2.2) |      4.2 (1.5) |

## F-021: Sim scale and optimization — Done (verified)

- **2026-12-14 verification:** See [the six fresh measurements](../simulation/04_Budgets_Roadmap.md#release-validation-2026-12-14). Reference tick budgets passed. The owner accepted the stress snapshot overrun.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Replace the section-04 estimates with measured budgets and revise targets before adding complexity.
- **Steps:**
  - [x] Benchmark 50,000 units at all map sizes and 100,000 at 80 km, plus repeated terrain edits; measure cold load separately.
  - [x] Profile allocations per tick, peak memory, tick percentiles, and recording overhead at 0.1–1 Hz snapshots.
  - [x] Publish the measured table with CPU, RAM, Unity and backend versions, build mode, map seed, and unit density; revise the 04 budgets.
- **Acceptance:** p95 below 50 ms and p99 below 100 ms per tick at reference loads, or explicitly revised targets with recorded justification.
- **Notes:** Planned for v0.2.0.
- **Evidence:** Tools/Sim measured movement, spatial refresh, large-area queries and construction on the reference desktop. The indexed 80 km case with 100,000 units measured 22.794 ms p95 and 27.910 ms p99 after caching bucket memberships. See [the measured baseline](../simulation/04_Budgets_Roadmap.md#measured-core-baseline).
- **Integrated evidence (2026-12-08):** New `benchmark-groups <km> <units> [warmup]` mode measures the integrated tick (group search/steering, movement, index, 4 km query, 64 occlusion rays, 1 Hz snapshots, construction, controller refreshes) on the reference desktop (i5-9400, .NET 7 Release, seed 1234). Reference loads pass p95: 34.8 ms (20 km), 33.7 ms (40 km), 42.0 ms (80 km) at 50,000 units with edits in the window. Stress (100,000 units on 80 km) measures p95 70.6 ms with edits and 55.6 ms without. p99 passes only off edit-adjacent ticks (36.1 ms at 20 km/50k, 65.3 ms at 80 km/100k); edit ticks spike to seconds. Controller cost measures 0.44–0.87 ms per 1k units at scale (1.81 ms small case). Steady group movement (2 km, 2,000 units, 24 ready routes) measures p50/p95/p99 0.6/1.3/10.7 ms. See [the integrated baseline](../simulation/04_Budgets_Roadmap.md#integrated-group-navigation-baseline) for the full table, allocation profile, bottlenecks, and revised budgets.
- **Earlier measurements (2026-12-09):** All three remediation follow-ups are implemented and measured (see evidence 2026-12-09); reference p95 holds except 80 km/50k at 54–68 ms across two runs, stress p95 holds at 86.6 ms. Open follow-ups: share full route search for identical windows, parallelize field builds.
- **Remediation evidence (2026-12-09):** Reference desktop, .NET 7 Release, seed 1234, same `benchmark-groups` workload as 04. With edits in the window: 20 km/50k p50/p95/p99 25.8/37.4/50.8 ms at 2.5 MB/tick; 40 km/50k 26.7/39.3/53.9 ms; 80 km/50k 34–39/54–68/62–113 ms at 4.2 MB/tick across two runs; 80 km/100k 73.7/86.6/118.4 ms at 6.4 MB/tick. No-edit ticks: 20 km/50k 23.0/28.2/46.6 ms; 80 km/100k 69.2/86.3/113.0 ms. Steady 2 km/2000 with 5000 warmup ticks: 24 of 33 routes ready, 0.73/1.18/3.31 ms. Controller 0.76–1.68 ms per 1k units everywhere (budget 2). Recording p95 2.5–2.9 ms at reference loads, 5.7 ms for the 1.6 MB stress snapshot (budget 5). Pre-remediation comparison: 20 km p99 1094.5 ms → 50.8 ms with edits; allocation 21.6 → 2.5 MB/tick; old p95 figures measured frozen groups. Twin-run determinism holds across edit schedules; all six regression gates green; no weapon/unit stat changes (no balance gate). See the post-remediation table in 04.

**Human decisions**

- Accept the snapshot overrun for this stress case? **Yes.** On 2026-12-14 the owner accepted the 6.016 ms snapshot p95 against the 5 ms target for the 80 km, 100,000-unit stress case. The general target remains unchanged.

- **Decided (D-070):** the reference desktop is the current dev PC, with CPU, RAM, Unity/backend versions, and build mode recorded alongside every benchmark run.
- **Decided (D-071):** no fixed throughput number yet. Ticket 7 measures controller cost per thousand units first and sets the target from data.

## F-020: Sim replay and lockstep — Done (verified)

- **Completed:** 2026-12-07
- **Version:** v0.2.0
- **Goal:** Record, verify, and replay matches deterministically across headless and client runs.
- **Steps:**
  - [x] Record match headers with content hashes plus canonical per-tick commands and checkpoints every 600 ticks.
  - [x] Exchange state hashes, stop on mismatch, and dump the first divergent component.
  - [x] Implement seek by loading the nearest checkpoint and replaying commands; pause on missing batches with canonical ordering and duplicate rejection.
- **Acceptance:** Identical command streams produce identical hashes across headless and client runs and across supported backends. Seek lands on the same state as continuous execution.
- **Notes:** Planned for v0.2.0.
- **Evidence:** With seed 1234, a 630-tick command recording verified continuously and sought to ticks 50, 599, 600 and 630 with matching hashes. An altered spawn was detected at tick 50. The .NET 7 executable and Unity 6000.6.11f1 Windows Mono player both produced SHA-256 0877DC4304E0F1F1643AFBBB08BCAB3FE24F6F9B9B0229E376B54D23071651F8 at tick 630. Lockstep fixture tested explicit empty batches, pause, duplicates, tick window, and stopping on hash divergence with a unit-position diagnostic.
- **Evidence:** A separate terrain fixture recorded a trench placement and navigation publication, restored the same hash, and recovered the grounded unit at −100 cm. Two lockstep peers accepted the same construction batches in reverse arrival order and produced equal state hashes.
- **Live gameplay checkpoint evidence (2026-12-11).** Run `dotnet run --project Tools/Sim/Sim.csproj -c Release`. On the seed 1234 three-unit fixture, checkpoint an active Attack Move with Attack Ground and Chase queued. Require exact order payloads, FIFO order and state hash after restore. Board the adjacent carrier and checkpoint again. Require the restored carrier to accept Unload and match the uninterrupted state hash. In the 660-tick gameplay replay, seek to tick 600 with an active Chase, queued Priority Move and two rounds in flight, and require exact order payloads and final state equality. Unity Play Mode is pending.

**Human decisions**

- **Decided (D-069):** provisional lockstep with commands generated identically on every peer. D-003 stays open for the multiplayer milestone; authoritative server comes much later.

## F-019: Sim laser and gameplay integration — Done (verified)

- **2026-12-11 weapons follow-up:** Live direct fire dispatches integer rays and clips against Sim terrain. Ballistic indirect ammo, cadence, RNG and flight state now advance in Simulation and survive a seed 1234 gameplay replay seek. Headless parity and Unity assembly compilation passed. See [Simulation weapon authority and replay](#f-030-simulation-weapon-authority-and-replay).

- **2026-12-11 follow-up:** Simulation now owns both combat histories. The headless memory boundary checks and `simdirect` and `simfire` parity passed. See [Simulation flank and crest memory](#f-028-simulation-flank-and-crest-memory).
- **Unity compile verification (2026-12-11):** Compiled `Sim.Core` and `Sim.Tests` separately using the Unity 6000.6.11f1 Editor response files after adding test assembly access to the internal combat and ray fixtures. Play Mode remains pending.

- **2026-12-10 update:** Fixed-point aim and direct-hit resolution are mandatory. The float implementations remain in the headless reference tools. See [Mandatory Simulation firing](#f-026-mandatory-simulation-firing).

- **Completed:** 2026-12-07
- **Version:** v0.2.0
- **Goal:** Preserve current direct-fire behavior behind a generic ray and occlusion interface.
- **Steps:**
  - [x] Inspect the existing laser-to-hitbox source and record its behavior in regression tests before adapting it.
  - [x] Keep it behind generic game-ray and visibility interfaces against authoritative geometry with material flags for blocks-movement, blocks-vision, and blocks-rays.
  - [x] Use three-dimension boxes for hitboxes and keep movement footprint separate from hitbox and visual model.
- **Acceptance:** Seeded regression suite matches current DirectFire outcomes. Synthetic unobstructed, obstructed, boundary, and edited-surface cases resolve per the agreed obstruction rules (D-076 for live stepped-terrain blocking, D-077 for Sim ray/visibility materials). The terrain-blocking behavior change is covered by those approving decisions; no other gameplay rule changes.
- **Notes:** Planned for v0.2.0. Rule changes only with approval (granted in D-076 and D-077).
- **Evidence:** The live OrderBook resolver and firing range use rectangular hitboxes. The seeded Armor fixture confirmed a corner hit on a raised box, independent width and length boundaries, grid overflow coverage, and identical brute/grid results for five rays. UnitCommands, TrenchRat, Armor, BlastProbe and all 35 BalanceMatrix cells passed.
- **Terrain evidence:** On seed 1234, Armor verifies a 3 m ridge clips both brute-force and grid direct paths at 2.5 m, including a target behind the ridge. Vision and direct fire both leave an exact 3 m tangent clear, and a below-datum vertical ray hits the local trench floor after 2 m. In live OrderBook, a 12 m ridge absorbed five shots over 10 seconds with zero target damage. Lowering it permitted damage during the next five shots without rebuilding the map.
- **Sim verification:** Headless .NET tested exact ray entry against the fixed-diagonal terrain, an extreme segment clipped to map bounds, a ridge tangent, a half-open feature boundary, and a construction cut that replaces a base ridge. Movement, ray, and visibility masks distinguished separately flagged surfaces. Ground contact returned surface ID zero with a positive hit result.
- **Live verification:** In Unity 6000.6.11f1 batch and the generated Windows Mono development player, the seed-1234 OrderBook fixture used the Sim terrain adapter and axis-aligned rectangular bodies. Five shots over 10 seconds damaged the target at 50 m. After placing a 12 m ray-blocking berm in the Sim world, the next five did zero additional damage and the visibility query stayed clear. All five existing gameplay harnesses, including 35 balance cells, passed.
- **Integration:** OrdersDriver accepts an authoritative Sim terrain binding before initialization. Scene and gameplay migration complete 2026-12-09: OrderBook/IndirectBattery/Vision/GroundPoint/MapView/Minimap, painters, scenes, and drivers all read CompositeTerrain through ITerrainQueries; the OrderBook default resolver is terrain-occluded whenever the bound map implements IShotOcclusion (explicit harness resolvers unchanged).
- **Live-path evidence (2026-12-09):** New Terrain gate scenario I proves FirstBlocker/TerrainObstruction/Vision parity raster-vs-store (25 checks on trench/wall fixtures, incl. buried starts, vertical rays, zero limits, tangent grazing, capped exposure, and same-column/out-of-map sight). Full Sim suite, all six standalone gates (UnitCommands, TrenchRat, Armor, Blast, BalanceMatrix table unchanged, Terrain), and Sim.exe regressions green on seed 1234 with golden hashes unchanged; no weapon/unit stat changes (no balance gate). Unity batch/PlayMode verification still needs an Editor session.

**Human decisions**

- **Decided (D-075):** Use rectangular hitboxes and accept the shape-driven shot outcome changes. The implementation starts with axis-aligned boxes.

**BalanceMatrix on 2026-12-07**

Mean seconds to kill at 300 m (mean shots). The gate ran 200 trials per infantry cell and 400 per single-weapon cell.

| Shooter | Buggy | Buggy flanked | Tank frontal | Tank side | Tank side flanked |
|---|---:|---:|---:|---:|---:|
| inf4     |      0.2 (3.3) |      0.1 (3.0) |    32.1 (66.7) |    10.9 (24.3) |    10.6 (23.7) |
| inf6     |      0.0 (3.5) |      0.0 (3.3) |    24.0 (75.4) |     7.8 (26.9) |     6.6 (23.3) |
| inf8     |      0.0 (3.7) |      0.0 (3.3) |    17.3 (73.8) |     5.7 (27.0) |     4.7 (23.2) |
| browning |      4.2 (6.6) |      2.8 (4.7) |  141.5 (189.7) |   80.7 (108.7) |   75.8 (102.1) |
| asteroid |      2.3 (3.3) |      1.5 (2.5) |    62.9 (63.9) |    19.5 (20.5) |    14.7 (15.7) |
| midcan  |      1.7 (1.6) |      0.7 (1.2) |    44.6 (15.9) |     12.6 (5.2) |      8.3 (3.8) |
| tnkcannon|      0.4 (1.0) |      0.4 (1.1) |     39.4 (5.9) |      9.8 (2.2) |      4.7 (1.6) |

## F-018: Sim dynamic features and Unity presentation — Done (verified)

- **Live snapshot integration (2026-12-11).** Live MapView chunks and the minimap sample Sim heights and feature revisions with authored paint for appearance. Minimap markers and box selection project committed unit positions. Click selection uses bounded Sim hitboxes, health bars and the selected-unit panel read current and maximum Sim HP, and GroundPoint uses the Sim terrain ray. In `dotnet run --project Tools/Sim/Sim.csproj -c Release`, the seed 1234 three-unit fixture verifies picking unit zero from outside the map and above the ray ceiling, rejects a pick past camera range, excludes the boarded passenger, and requires a vertical ground hit at exactly 700 m and a miss outside playable bounds. Unity 6000.6.11f1 assemblies compile. Scene regeneration and Play Mode checks are pending.

- **2026-12-10 update:** Simulation now calibrates authored stationary and moving direct-fire accuracy at spawn. Seeded checks cover the existing target selection rules through `Simulation.Step`. Follow-up verification is tracked in [Simulation target selection and accuracy](#f-024-simulation-target-selection-and-accuracy).

- **Completed:** 2026-12-07
- **Version:** v0.2.0
- **Goal:** Apply construction edits at tick boundaries and present authoritative state in Unity without letting rendering affect the sim.
- **Steps:**
  - [x] Implement versioned construction transactions with surface and graph revisioning; mark affected connections unavailable until republished.
  - [x] Build the Unity adapter: read-only snapshots, centimeters-to-meters mapping, interpolated presentation, camera-relative rendering.
  - [x] Verify all gameplay queries run against authoritative state regardless of camera position or render chunks.
- **Acceptance:** No stale traversability after an edit. Visual and authoritative surfaces agree. Headless and client runs of the same commands produce identical hashes.
- **Notes:** Planned for v0.2.0.

**Human decisions**

- **Decided (D-068):** construction-only first pass. Features are placed non-overlapping, validation rejects overlaps, and one surface owns each X/Y. Destruction and crater semantics stay deferred.
- **Evidence:** On the seed-1234 fixture, overlap rejected the entire batch, accepted construction advanced the revision, and an outdated navigation publication failed. A grounded unit approaching the edit waited for the new revision and could not skip an edited blocker. A second unit starting 45 m away continued moving while that revision was pending. Unity checked camera-relative interpolation and surface coordinates to within 0.001 m.
- **Regional verification:** The seed-1234 three-tile fixture placed a 10 × 10 m obstacle on the center/east seam. Both affected regions became unavailable, the old center route rejected movement, and the in-progress east field was discarded. The west route took its next step using the same cached field before publication. Checkpoint restoration reproduced the regional revisions. Only the current revision published, and fields for the new center revision and unchanged west revision coexisted.
- **Unity verification:** The generated fixture built two 1 km meshes on non-flat terrain, then placed a 5 × 5 m trench across the seam. Raycasts against the actual mesh triangles matched four authoritative elevation probes within 0.011 m, including the cutout and unaffected ground. Moving the render origin and disabling the tile objects preserved the surface query and the headless/client state-hash match. Headless .NET 7, Unity 6000.6.11f1 batch, and the generated Windows Mono development player passed.
- **Integration:** Sim.Unity exposes binding and refresh for camera-selected tiles. The legacy gameplay and lane scene migration is tracked under F-019 and F-022.
- **Fixed-point evidence (2026-12-09, Q1 firing foundation):** new `Sim.Core/SimBallistics.cs` (integer Step/TimeToImpact, Q30 drag, exact ISqrt) with `Sim.exe fixedball` parity vs float Ballistics: mortar and grenade impacts exact, flat 150/120 impact gap 9 mm / 0.3 ms, per-step worst 0.216 mm over 200 steps, integer twin exact. Q20 drag conversion was measured first and rejected (+0.07 percent sustained bias, 0.77 m over 24 s). SolveLaunch and the damage equation stay float until the solver slice. Full Sim suite, fixedball, regressions, phase1, simbacked, and all standalone gates green with golden hashes unchanged.
- **Damage evidence (2026-12-09, Q1 Phase 3):** new `Sim.Core/SimExplosiveDamage.cs` (exact `SimXorShift` port, Q30 `SimFixed` log/exp/pow, tan-free skyline test, full `SimDamage` entry-point mirrors) with `Sim.exe simdamage` parity vs float: casualty anchor exact (5.000), all five ground-burst anchors lethal-guaranteed with identical casualty fractions, 155mm rolled mean 12.53 and front-armor mean 8.21 identical on both sides, twin repeatable. Gate caught a halved atanh denominator and a Components wiring bug. Full Sim suite, fixedball, simdamage, regressions, phase1, simbacked, and all standalone gates green with golden hashes unchanged.
- **Solver evidence (2026-12-09, Q1 Phase 3):** integer `SimBallistics.SolveLaunch` (microdegree angles, hardcoded CORDIC sin/cos in Q30, exact integer azimuth, same bracket-plus-bisection structure) with `fixedball` solver parity on mortar, grenade, 155, and 227 lanes: integer miss matches float to the millimeter (mortar both 0.016 m), solver gap 0.000 m, twin repeatable. Damage port (Pow/Log/Exp/Atan2, XorShift stream) remains. Full Sim suite, fixedball, regressions, phase1, simbacked, Terrain, UnitCommands, TrenchRat, Armor, BlastProbe green with golden hashes unchanged.
- **Live-fire evidence (2026-12-09, Q1 Phase 3):** new `UnitOrders.SimFireBackend.cs` wires Sim aim/resolve/finish into the OrderBook firing path behind `BindSimFire(seed)` (opt-in; hooks vanish without it): per-shot Sim aim at build, Sim traversal/finish at resolve, Sim flank memories, exact float occlusion clip on occluding maps, dirt-clipped ranges inherited. `Sim.exe simfire` twins a bound book against a legacy book on seed 1234: sustained 600-tick lane (4 shooters, armored/flanked/riding targets, 100+ hits) with identical kills/positions/fired counts and HP within 0.001, plus a lethal lane (crit crossing, burning, wreck, ejection) with identical kill tick. Two port bugs caught: a um/mm unit mix in SimShot origins (miss-everything) and a mm/m conversion slip in logged distances. One shared-numerics fix: half-up rounding on FinishShotMhp narrowing steps (truncation biased damage down ~0.5 mhp/shot, visible as linear HP drift; now a symmetric walk). Documented limits: logged fired distances agree within 5 mm (corner-transition entry faces on grazing rays; damage has no falloff), accuracy-tail and epsilon-gate classes from the unit gates carry over. Full Sim suite, all parity gates (phase1, simbacked, fixedball, simdamage, simdirect, simaim, simresolve, simfire, regressions), Terrain, UnitCommands, TrenchRat, Armor, BlastProbe, and BalanceMatrix (35 cells) green with golden hashes unchanged; no stat changes.
- **Traversal evidence (2026-12-09, Q1 Phase 3):** new `Sim.Core/SimDirectResolve.cs` fixed-point port of the `DirectFire` ray traversal (slab body test, shot limit, CSR grid build, Amanatides & Woo DDA walk, brute/grid cost picker) in millimeters with Q30 directions, with `Sim.exe simresolve` twin-run parity on seed 1234: 12 scripted shots (level/vertical/miss/buried/sky-clip/excluded/range-clipped/diagonal/tall/inside-body/infinite-range) pick identical bodies with worst distance gap 583 um; 2000-shot randomized sweep over 12 bodies: zero body flips float-vs-int and brute-vs-grid on both sides, worst distance gap 1 mm, stream rolls exact; 40x600 picker batch agrees through the grid path within 2 mm; integer twin repeatable. Terrain occlusion stays Runtime (null in the gate; datum + sky only). Full Sim suite, all parity gates (phase1, simbacked, fixedball, simdamage, simdirect, simaim, simresolve, regressions), Terrain, UnitCommands, TrenchRat, Armor, BlastProbe, and BalanceMatrix (35 cells) green with golden hashes unchanged; no stat changes.
- **Aim evidence (2026-12-09, Q1 Phase 3):** new `Sim.Core/SimDirectAim.cs` fixed-point port of `DirectAim` (Q30 Acklam sigma calibration, integer Box-Muller dispersion with CORDIC sin/cos and Q30 log, shared um/mm unit normalizer, aim direction) with `Sim.exe simaim` twin-run parity on seed 1234: sigma within 1e-6 for designer accuracies (Pulse Rifle 0.284: 5.9e-7; edge rails exact), dispersion means ~0.001 mm with worst 0.056 mm over 16k shots across level/elevated/steep/500 m geometries, normalize gaps ≤ 6.9e-8, end-to-end mean gap 0.0004 mm, integer twin repeatable. Documented limits: sigma tail (acc > 0.5) asserts 5e-5 (Acklam D-cancellation + final-division quantization; aim impact ≤ 5 um), acc = 0.999999 report-only (Q30 vs float32 input quantization), exact-60-degree-style sub-micron offsets take the degenerate default. Two port bugs caught by the gate: a 15-bit-low SqrtQ30 wide path (3e-5) fixed by one Newton step, and shared DivQ30's >>5 shortcut (~1e-5 on small quotients) bypassed locally via an exact reciprocal quotient; shared DivQ30 left untouched after a revert. Full Sim suite, all parity gates (phase1, simbacked, fixedball, simdamage, simdirect, simaim, regressions), Terrain, UnitCommands, TrenchRat, Armor, BlastProbe, and BalanceMatrix (35 cells) green with golden hashes unchanged; no stat changes.
- **Direct-fire evidence (2026-12-09, Q1 Phase 3):** new `Sim.Core/SimDirectFire.cs` fixed-point decision core (per-shot hit/penetration/armor rolls with exact `SimXorShift` stream, frontal arc via integer victim-to-muzzle dot vs Q30 cos60, elevation per-mille with crest gating, 10 s flank memory with 60-degree flank rule, clamp-then-slew turret traverse with elevation limits) with `Sim.exe simdirect` twin-run parity vs `Runtime/Combat/DirectFire` on seed 1234: FinishShot rolled means agree within 0.002 across six cases (no-armor, flat, frontal 2.407, rear, high-ground, crested) with zero penetration flips; frontal grid 0/70 off-boundary flips (exact-60-degree flips are float sqrt/div rounding, documented); boundary pen/floor flips 1 each at the epsilon gate; flanking multipliers exact every step; traverse tracks within 18.4 udeg yaw / 9.9 udeg pitch over 40 slews with zero align flips. Gate caught two harness bugs, not port bugs: a mismatched traverse epsilon literal (35000 microdegrees vs 0.035 rad) and a mislabeled radian-to-microdegree print. Aim-dispersion Gaussian and full grid-traversal Resolve stay Runtime for a later slice. Full Sim suite, all parity gates (phase1, simbacked, fixedball, simdamage, simdirect, regressions), Terrain, UnitCommands, TrenchRat, Armor, BlastProbe, and BalanceMatrix (35 cells) green with golden hashes unchanged; no stat changes.

## F-017: Sim spatial index and group movement — Done (verified)

- **Live position evidence (2026-12-11):** Gameplay uses Simulation's integer centimeter slots and spatial index. The seed 1234 command fixture verified sub-centimeter displacement carry, native snapshot agreement, vertical movement after construction, and correct unit IDs after dense-slot removal. Unity assemblies compiled separately. Play Mode remains pending. See [Simulation live position registry](#f-029-simulation-live-position-registry).

- **Live gameplay flow evidence (2026-12-11):** In `dotnet run --project Tools/Sim/Sim.csproj -c Release`, two units on a 120 m map at seed 1234 received Move and Priority Move toward separate cells behind an impassable wall. Both stayed out of blocked cells and arrived within 2 m in 450 ticks. Two runs matched positions and yaw exactly each tick. In a third run, construction after the first tick sealed the passage, invalidated the cached directions, and held the first unit at its pre-edit position for the following 30 ticks. Unity Play Mode remains pending.

- **2026-12-14 verification:** The default Release suite reran the seeded spatial and routing fixtures recorded below, including 100 starts through the permitted seam. Window limits and destination overlap remain the accepted D-079 scope.
- **Completed:** 2026-12-14
- **Version:** v0.2.0
- **Goal:** Replace per-pair scans with bucket and regional indexes plus shared route and flow-field caches on deterministic schedules.
- **Steps:**
  - [x] Implement sparse unit buckets and a coarse regional index with canonical result ordering and deduplication of multi-bucket objects.
  - [x] Implement 10 m coarse cost cells with 1 km region portals and a shared flow-field cache keyed by region, exit, movement profile, and terrain revision, with bounded stable eviction.
  - [x] Schedule field generation with deterministic work quotas; expose candidate counts and backlog metrics.
- **Acceptance:** Synthetic query results match a brute-force reference on dispersed and concentrated layouts. A massed group traverses a narrow passage and a tile seam without using a blocked transition. Cache invalidation fires on terrain revision.
- **Notes:** Planned for v0.2.0.
- **Evidence:** Against brute force, the sparse index returned the same sorted IDs for 200 queries in each of two 1,000-object layouts with seed 1234. The query suite covered movement, removal and multi-bucket extents. A Simulation.Step fixture verified the same query path after spawn, movement, and removal. A 100-start local flow fixture traversed the single open passage, honored a 17-operation work quota, and verified revision invalidation and bounded eviction. Sim.Content loaded the authored CSV and passed all 155 profile/class cost comparisons.
- **Regional evidence:** The seed-1234 fixture starts 100 members at distinct 10 m cells in one region. With at most three route-search examinations and 17 field-work operations per call, all members arrive within 1,000 steering calls through the only permitted seam, with exactly 100 crossings and observed congestion. Closing the seam rejects a replacement route and invalidates the old one. A separate two-tile fixture reads the authored terrain costs, applies a locomotion-specific permission, and rejects the edge after construction intersects the segment between cell centers. Run Tools/Sim/Sim.csproj or Unity batch verification.
- **Group-order evidence (2026-12-08):** `GroupMove` commands carry (unit, destination, group nonce, profile) through the canonical order path; orders are immutable and retargeting mints a new group id. Simulation.Step runs route search (quota 3) and field builds (quota 17) per tick, then steers members by setting velocities toward reserved cells with frozen tick-start occupancy shared across groups. A 20-member group traverses the single open seam through the normal tick with every crossing inside the permitted rows; two groups of 10 share the seam with no shared travelling cell in any tick. A mid-order closure holds members while unpublished, then rebuilds to Unreachable and holds. A mid-search checkpoint with the same navigation binding restores the identical hash and continues identically for 1,000 ticks. A 5-member group crosses a depressed trench and every member dips below datum. Direct-velocity and remove commands override group steering for the named unit. Golden hashes unchanged (group state serializes only when bound). Run Tools/Sim/Sim.csproj with no arguments.
- **Scope:** Portal definitions, profile transition rules, and per-profile speeds are provided by the map caller at bind time; portal enumeration covers the origin–destination window plus one region, so wider detours report Unreachable. Arrived members pile onto the destination with no collision model. By design per D-079; the pacing remediations are implemented and measured, see below.
- **Pacing evidence (2026-12-09):** Implemented the three 04 remediation follow-ups in Sim.Core: one shared `PortalIndex` per (window, profile, revision) instead of a per-group enumeration copy; staggered rebuilds at 32 per tick in stable group order; field-build quota raised 17 → 128 with per-build entry-cost memoization. Searching routes go stale only when a window region revision moves past the route revision, so distant edits no longer restart every search (window check memoized per route per revision; per-member `Follow` reuses it). New `GroupPacingChecks` on seed 1234 prove field-content invariance across quotas, index sharing with revision clearing, distant-edit immunity, the 32-per-tick stagger in stable order, and twin-run hash equality across an edit schedule. Golden hashes unchanged; all six regression gates green; no weapon/unit stat changes (no balance gate). Full numbers under F-021.
- **Direct-move evidence (2026-12-09, ADR-001 Phase 2 slice):** new `CommandKind.DirectMove` steers one unit straight at its destination every tick with the group speed rule and 2 m arrival radius (no portal search, field build, or claim-waiting; blocked ground holds via the same CanTraverse gate; zero SetVelocity cancels). Checkpointed in a trailing section, schema stays 1, worlds without direct orders keep byte-identical checkpoints. `Sim.exe phase1` direct case: 50 m arrival OrderBook tick 49 vs Sim tick 46, plus twin determinism and a mid-move checkpoint round-trip; full suite and all standalone gates green with golden hashes unchanged.
- **Sim queue evidence (2026-12-09, OrderBook-deletion step; owner decided Q1 fixed-point firing, Q2 OrderBook-dies-now):** `CommandKind.QueueDirectMove` appends legs behind the live direct order and drives immediately when idle; arrival pops the next leg without stopping; SetVelocity-zero/Remove clear order plus queue; legs serialize in the trailing direct section. `Sim.exe simbacked` queue case vs the book shift-queue (seed 1234): same completion, max divergence 2.50 m, final gaps ≤1.00 m, full drain, nonempty-queue checkpoint round-trip passes. Full Sim suite, phase1, simbacked, Terrain, UnitCommands, TrenchRat, Armor, BlastProbe green with golden hashes unchanged.
- **Sim-backed Move evidence (2026-12-09, ADR-001 cutover slice):** `OrderBook.BindSimWorld` (opt-in, default off) executes plain Move orders as Sim.Core DirectMove: Tick-start mirror sync with sequential id prediction plus verification, per-tick command synthesis, Sim-to-tracker position copy with facing, book-side arrival inside 2 m. Stop cancels, re-target re-issues, queue pops drive the next leg with a one-tick gap; riders, deaths, and non-Move orders fall back to legacy. New `Sim.exe simbacked` gate (move + mid-drive re-target + stop + 3-leg queue, seed 1234): both sides finish Idle with empty queues, max divergence 1.50 m, final gaps 1.00 m, backend twin run bitwise identical. Backend isolated in `UnitOrders.SimBackend.cs` behind vanishing partial-method hooks so the standalone gates compile the untouched legacy path. Full Sim suite, phase1, simbacked, Terrain, UnitCommands, TrenchRat, Armor, BlastProbe green with golden hashes unchanged.
- **Gameplay phase state evidence (2026-12-09, ADR-001 Phase 2):** Simulation allocates the phase buffers, tracer output, and float resolver random streams and passes them to its dedicated gameplay phases. Sim authority, regressions, and simfire parity passed.
- **Gameplay phase evidence (2026-12-09, ADR-001 Phase 2):** Simulation implements tick preparation, per-unit advancement, separation, rider sync, combat resolution, and damage/death cleanup. The headless Sim authority and regression suites passed. The standalone PowerShell UnitCommands compile is blocked by its missing SimTerrainQueries dependency.
- **Live gameplay tick evidence (2026-12-09, ADR-001 Phase 2):** Simulation.Step sequences the live gameplay tick. The seed 1234 order-authority fixture verifies fixed tick advancement through the live entry point. Headless authority and regression suites passed.
- **Hide, transport, and order dispatch evidence (2026-12-09, ADR-001 Phase 2):** Simulation-owned state now selects per-order behavior, resolves Hide destinations, assigns Board orders, and owns seat occupancy and unload transitions. The seed 1234 live authority fixture and full headless regressions passed. OrderBook still provides the underlying per-order operations.
- **Order transition evidence (2026-12-09, ADR-001 Phase 2):** The live command path applies ordinary order changes directly to Simulation-owned state, which also advances queued legs at completion. The seed 1234 authority fixture and headless regression suite passed. Hide, transport, and per-tick behavior still use OrderBook.
- **Live order state evidence (2026-12-09, ADR-001 Phase 2):** Simulation allocates active orders and queues and reads them directly through its gameplay view. The seed 1234 live command fixture covers mixed queue order, boarding override, and Stop clearing the shared state. Headless regressions passed.
- **Live command dispatch evidence (2026-12-09, ADR-001 Phase 2):** Simulation validates and dispatches live commands. The seed 1234 authority fixture and headless regressions passed. The fixture covers canonical ordering, ownership, mixed queues, transport, Sim-backed movement, and Stop. OrderBook still owns live transitions and state.
- **Sim-backed PriorityMove + flank-commander evidence (2026-12-09, ADR-001 convergence):** `OrderBook.BindSimWorld` now also drives PriorityMove orders as Sim.Core DirectMove (new `SimDrivesOrder` gate in the backend; `FireAll` still runs every tick while Sim owns the position). `SimWouldFlankHook` now marks handled when bound, so commander `QuickestKill` reads the Sim flank memories instead of silently falling back to legacy. New `Sim.exe simbacked` priority case (seed 1234, armed mover vs unkillable sponge, 150 m drive): both sides finish Idle, max divergence 1.00 m, final gap 1.00 m, identical 40/40 shot counts proving guns fire while Sim drives, Sim orders drain. `Sim.exe simfire` flank twin fixed and green: query platforms S3/S4 now hold HoldFire during setup (their idle auto-fire had recorded extra bearings onto V, flanking every query); null/flanked/control picks now W/V/W on both books, and the temporary `DebugFlankMap` probe is deleted. Full Sim suite, all parity gates, Terrain, UnitCommands, TrenchRat, Armor, BlastProbe, BalanceMatrix (35 cells, table unchanged) green with twin hashes equal; no stat changes.

**Human decisions**

- **Decided (D-066):** the initial set is the Terrain.md categories and speed matrix plus the section-02 feature table. Locomotion classes apply in navigation only; terrain creation stays class-agnostic.
- **Decided (D-067):** reference loads are the section-04 proposals (12,500 / 25,000 / 50,000 units, plus 50,000 on every map and 100,000 on the largest). Ticket 7 revises them after measurement.

## F-016: Sim base terrain — Done (verified)

- **Completed:** 2026-12-07
- **Version:** v0.2.0
- **Goal:** Load tiled heightfield terrain and sparse features under one interpolation rule with seamless boundaries.
- **Steps:**
  - [x] Implement 5 m sample spacing, 1 km tiles, int16 decimeter heights, and a single integer interpolation convention (fixed diagonal).
  - [x] Share identical samples across tile boundaries; memory-map or share immutable base data between matches.
  - [x] Implement the feature record schema (ID, type, revision, bounds, offsets, surfaces, ownership) with versioned terrain edits applied at tick boundaries.
- **Acceptance:** Boundary samples are identical across shared tiles. A unit transitions between base terrain and a detailed surface without position discontinuity at a valid connection. Seam tests run on synthetic fixtures with seed 1234.
- **Notes:** Planned for v0.2.0.
- **Evidence:** With seed 1234 on a 2 × 2 tile fixture, 402 shared sample comparisons matched exactly; 800 seam-adjacent height probes stayed within 4 cm per 1 cm step across the seeded rugged fixture. A grounded unit crossed from x = 499 cm to x = 500 cm at zero elevation change, then followed the detailed surface to −200 cm. The construction test verified packed feature offsets and checkpoint restoration. Run Tools/Sim/Sim.csproj or the generated Sim verification player.

## F-015: Sim core scaffold — Done (verified)

- **Completed:** 2026-12-07
- **Version:** v0.2.0
- **Goal:** Stand up the pure-C# deterministic core: assemblies, integer types, fixed tick, PRNG, canonical serialization.
- **Steps:**
  - [x] Create Sim.Core (no UnityEngine, PhysX, Time, or Unity random), Sim.Content, Sim.Runner, Sim.Protocol, Sim.Unity, and Sim.Tests. Pin Unity 6000.6.11f1 and the scripting backend.
  - [x] Implement the 01 numeric contract: int32-cm positions, int16-dm elevations, uint16-turn orientations, uint64 ticks at 10 Hz, SoA component layout with stable IDs.
  - [x] Implement the tick pipeline skeleton with canonical command ordering and a single Step() path shared by headless and client runs.
  - [x] Add the specified integer PRNG with test vectors and per-subsystem streams; explicit little-endian serialization with schema versions.
- **Acceptance:** Sim.Runner executes a fixed command stream twice headlessly with identical state hashes. Overflow, saturation, and rounding tests pass and golden vectors are recorded in Sim.Tests.
- **Notes:** Planned for v0.2.0. Single-threaded; no gameplay behavior yet.
- **Evidence:** The seed-1234 two-tick fixture produced SHA-256 535264534A52700D3722F0DF6797AABAC4A34AA35E90BD2B9BF38B3C6F00CCF0 for both command orderings. Checks cover PCG32 reference vectors, negative floor division, checked elevation import, signed residuals, movement saturation, duplicate rejection, stable IDs and checkpoint round-trip. Run Tools/Sim/Sim.csproj or the generated Unity 6000.6.11f1 Windows Mono player.

## F-014: Infantry riding in or on vehicles — Done

- **2026-12-10 update:** Removed direct-hit damage to interior passengers and the penetration flag. Interior damage from hull hits is deferred. Seed 1234 passed 256 damaging hull shots and 256 fully armored shots with both seated passengers at full health in each fixture. The 600-tick simfire comparison also verified both firing paths damage the hull while leaving interior passengers at full health.
- **Completed:** 2026-12-08
- **Version:** v0.1.1
- **Goal:** Let infantry board friendly vehicles, ride without firing, and dismount on command.
- **Steps:**
  - [x] Read exterior capacity from the unit definitions and support interior seats in a test fixture.
  - [x] Implement approach, boarding, mounted poses, firing suppression, and unloading.
  - [x] Implement and verify seated hitboxes, secondary hull damage, and emergency dismount damage.
  - [X] Run the transport scene and live blast exposure check in Unity Play Mode.
- **Acceptance:**
  - Run `Tools/UnitCommands/Run.ps1` on the flat 400 × 400 m fixture at 30 Hz with seed 1234 and one run per scenario. Order three infantry onto a friendly vehicle with one interior and one exterior seat. Within 540 ticks, require exactly two riders with the first passenger inside. Enemy carriers, non-infantry riders, and invalid targets must reject the order. The overflow infantry must remain on foot.
  - In the same fixture, order the riders to fire and the carrier to move 25 m. After 180 ticks, require the vehicle to travel at least 15 m, the interior rider to follow hull center within 0.01 m on X, the exterior rider to follow the deck height within 0.01 m, and zero shots. An unload must release both seats and a second unload must be a no-op. A lethal vehicle hit after reboarding must dismount the survivor by the end of the next tick and subtract 2.5 HP from the 10 HP infantry.
  - In the seeded direct-fire fixture, a chase targeting the interior rider must end within one tick with zero shots. One aligned, zero-spread shot at the exterior rider on the 3 m deck must aim at 3.5 m within 0.01 m, kill the rider, and damage the hull. In the first fixture, a resolved 2 HP blast must remove exactly 2 HP from the exterior rider and zero HP from the interior rider.
  - In the same command suite, test two occupied interior seats and 256 shots per lane at seed 1234. With 0 flat armor require positive hull damage on every shot. With 50 flat armor require zero hull damage. In both lanes, require both interior riders to remain inside at exactly 10,000 milli-HP for the full fixture. Run the Sim project with the regressions argument.
  - In Unity, use `OCP → Build Transport Scene` and enter Play Mode. Box-select six friendly infantry, then right-click the south buggy at (137, 192). Require four riders visible on its deck and two infantry left on foot. Select the buggy and order it 20 m away on open ground. Verify all four travel with it. With the buggy selected, press U and require all four to return to the ground. Right-click the north buggy at (137, 208) with three or more infantry selected. Require two to disappear from the map while aboard and reappear on pressing U.
- **Notes:** Headless acceptance passed with seed 1234, including exterior/interior hit handling and evacuation. TrenchRat, Armor, and BlastProbe passed. Door positions are approximated by passable cells around the hull. Riders retain a live position and facing for future vision integration. The north buggy has two interior seats only in the transport scene; fielded vehicles have zero. Unity Play Mode is pending because the Editor executable was unavailable in this environment. Owner closed this ticket on 2026-12-08 with its Unity Play Mode checks deferred; those checks are recorded as deferred, not verified.
- **Damage:** Exterior riders have a seated hitbox 1 m wide and 1 m high. A direct hit on a rider also resolves against the hull using the same damage roll and the hull's own modifiers. Exterior riders take full blast exposure at their position. Direct hull hits leave interior passengers at their current health. Destroyed-hull exits cost each surviving rider 25% of maximum HP.

- **Verification on 2026-12-06:** Seed 1234 passed boarding, follow poses, unload, blast exposure and 256-shot damage lanes (35 + 34 penetrating rider hits, zero on chip damage). Mouse orders, rider visibility and live blast remain pending.


## F-013: StarCraft II-style starter HUD — Done
- **Completed:** 2026-12-08
- **Version:** v0.1.1
- **Goal:** Give selected units a compact RTS command strip with mouse controls, visible hotkeys, and order descriptions.
- **Steps:**
  - [x] Add icon boxes for Attack Move, Stop, Priority Move, Hold Fire, and Attack Ground in A, S, D, F, G order. Add Quiet Move on double-tap F and place the HUD-only Hide button beside it. Display Unload when a transport is selected.
  - [x] Route HUD and keyboard actions through OrderInput and reserve HUD pointer interactions for the UI.
  - [x] Use the bottom fifth for a left minimap with camera footprint, center selection roster, and right command grid.
  - [X] Verify command clicks, tooltips, and the minimap footprint interactively in Unity Play Mode.
- **Acceptance:** In `OCP → Build Order Queue Scene`, select one friendly unit and invoke each of the five core commands once by button and once by hotkey. Require matching order or targeting state for all five pairs. Double-tap F within 0.30 s and verify it arms the same Quiet Move targeting mode as the Quiet Move box. During targeting, click a second HUD control and verify no world order is issued by that HUD click. With no friendly unit selected, all five core buttons are disabled, including after selecting only the opposing unit.
- **Notes:** Uses an original OCP command-strip layout. The four headless regression suites passed. HUD behavior remains pending Unity Play Mode verification. Owner closed this ticket on 2026-12-08 with its Unity Play Mode checks deferred; those checks are recorded as deferred, not verified.

- **Verification on 2026-12-06:** Order simulation regressions passed. Button and hotkey parity, pointer handling and disabled states remain pending.

- **Bottom HUD verification:** Unity Play Mode checks passed for the bottom-fifth bounds, selected roster, enemy-only command gating, remapped hotkey lookup, the six order actions, transport command visibility, and minimap terrain data. Visual and direct pointer-interaction checks remain open.

## F-012: Friendly unit colors — Done
- **Completed:** 2026-12-08
- **Version:** v0.1.1
- **Goal:** Make friendly units recognizable in combat through team color.
- **Steps:**
  - [x] Display cyan solid markers for the player side and orange split markers for the opposition, using the simulation's side and configured player side.
  - [X] Verify the markers in the mixed-team Orders scene and settle the allied-team palette.
- **Acceptance:** In `OCP → Build Orders Scene`, inspect one infantry unit and one vehicle from each side against the terrain. At close and tactical zoom, check each of the four units before and after selection and a 180-degree camera rotation. All observations must show the correct marker color and pattern, the selected unit must also retain its selection marker, and marker geometry must not intercept selection.
- **Notes:** The current two-side fixture uses team-relative markers. Unity Play Mode verification is pending. Owner closed this ticket on 2026-12-08 with its Unity Play Mode checks deferred; those checks are recorded as deferred, not verified.

**Human decisions**

- Should allied teams share the player's friendly color or have separate colors? **Answer (2026-12-06):** Separate colors per player, including allies (D-055).

- **Verification on 2026-12-06:** Separate colors per player, including allies (D-055). Marker appearance and selection at both zoom levels and distinct colors in a fixture with more than two players remain pending.

## F-011: Prototype textured 3D shapes for units — Done
- **Completed:** 2026-12-08
- **Version:** v0.1.1
- **Goal:** Evaluate existing unit textures on simple 3D infantry and vehicle shapes, including separately articulated mounts and team-color strips on every hull and infantry face.
- **Steps:**
  - [x] Add the generated comparison scene for infantry, Pulsar Buggies, Iron Curtain Tanks, and Self-Propelled Medium Mortar carriers. Use blue strips on player hulls and infantry and red strips on opposing hulls and infantry, stainless steel on vehicle hulls and mounts, and authored unit dimensions.
  - [x] Build separate tank turret, buggy rear gun, and mortar mount pivots. Showcase independent movement in the comparison scene and synchronize the optional Orders views with existing aim state.
  - [x] Add camera presets, screenshot capture, and equal-count mean and p95 frame timing.
  - [X] Capture and review the views and the timing in Unity Play Mode.
- **Acceptance:** Generate `OCP → Build Unit Presentation Scene` and enter Play Mode. At both the 48 m close and 115 m tactical presets, save one side-by-side screenshot. Check four silhouettes, blue and red strips on every hull and infantry face, plain stainless gun assemblies, and an unobstructed buggy cannon on a single hull, selection, and all three vehicle mounts moving independently while the hulls stay stationary. Run the timing comparison with the camera fixed and 16 units active per mode. Require 120 frame samples after 30 warm-up frames for each mode, mean and p95 timings recorded with resolution, VSync, and hardware, and zero runtime errors.
- **Orders acceptance:** In the generated Orders and Mortar Range scenes, exercise target orders from two bearings. The buggy gun and tank cannon should follow their independently rotating mounts, and the mortar should face its in-range order target at fixed visual elevation. Check 3D team colors against the participating sides.
- **Notes:** Hull and mount each use one mesh renderer. Team-strip material sections are used on hulls and infantry. The buggy uses one body box and one cannon box. Timing measures whole-frame duration. With seed 1234 and the hull held at zero yaw, the tank cannon at 30°/s fired at both targets placed 90° off the hull at 2.93 s, within the 2° aim tolerance. Unity Play Mode screenshots and frame measurements are pending. Owner closed this ticket on 2026-12-08 with its Unity Play Mode checks deferred; those checks are recorded as deferred, not verified.

- **Verification on 2026-12-06:** Tank cannon fired at both 90-degree targets in 2.93 s with a stationary hull. Enabling the built-in Screen Capture module fixed compilation. Screenshots, mount visuals and frame statistics remain pending.
- **Prototype art verification:** Unity batch verification checked all four 3D unit models. Combined neutral-pose bounds matched the authored width, height and length, body meshes had team-color strips, weapon meshes had one stainless material, and the single-box buggy hull left its cannon exposed.

- **Vehicle dimension verification:** Unity verified the Iron Curtain hull at 7 m long, 3 m wide, and 2 m tall with a 3 m forward cannon overhang. The Pulsar Buggy is 6 m long, 3 m wide, and 2 m tall. Model and collider checks passed, as did all 35 BalanceMatrix cells.

## F-010: Visible unit health bars — Done
- **Completed:** 2026-12-08
- **Version:** v0.1.1
- **Goal:** Show live health above units on the map and for every selected unit in a bottom-center HUD panel.
- **Steps:**
  - [x] Anchor camera-facing map bars above unit bounds and keep a minimum width at tactical zoom. Show selected units in all health-bar modes.
  - [x] Show a portrait where available, unit name, current and maximum HP, and a health bar per selected unit. Scroll larger selections and keep interactions inside the HUD.
  - [X] Verify map placement, selection, damage updates, and roster scrolling in Unity Play Mode.
- **Headless acceptance:** `Tools/UnitCommands/Run.ps1` checks all 24 combinations of health-bar mode, injury, hover and selection, including full-health selections. Require exact outputs for four health-fill cases and four values at the color thresholds.
- **Unity acceptance:** In `OCP → Build Order Queue Scene`, start with no selection and select one healthy infantry unit, then add vehicles and infantry until the selection exceeds the visible roster. Require a map bar above every selected unit and exactly one matching HUD card per living selected unit throughout the scrollable roster. Check final zoom and steep camera pitch, then scroll the roster and verify selection and order queues remain intact. In the Orders scene, select a damaged unit and verify its HUD HP matches the sim and its bar fill matches the map bar within one screen pixel at the current bar width. Clear selection and confirm the roster empties. Repeat the full-health selection in each preference mode.
- **Evidence:** UnitCommands passed 63 checks, including visibility, fill, and threshold checks. TrenchRat, Armor, and BlastProbe passed. Unity Play Mode is pending because the Editor was unavailable.

- **Verification on 2026-12-06:** All 24 visibility combinations, four fill cases and four color thresholds passed. Map placement, roster scrolling and damage synchronization remain pending.

- **Notes:** Owner closed this ticket on 2026-12-08 with its Unity Play Mode checks deferred; those checks are recorded as deferred, not verified.


## F-009: Acceleration and deceleration — Done

- **2026-12-10 update:** All gameplay orders use the authored acceleration and braking model through `Simulation.Step`. The [Simulation gameplay movement request](#f-027-simulation-gameplay-movement) records the new command-path evidence.
- **Completed:** 2026-12-08
- **Version:** v0.1.1
- **Goal:** Ramp forward and reverse speed using authored acceleration, and brake at a separate authored rate. Infantry stops within one pace (1 m) from sprint speed.
- **Steps:**
  - [x] Document independent braking and terrain-scaled acceleration in the unit and terrain notes.
  - [x] Wire authored forward and reverse acceleration and braking through the spawn and order simulation paths.
  - [X] Verify player Move, Stop, and reverse orders in Unity Play Mode.
- **Headless acceptance:** Run `Tools/UnitCommands/Run.ps1` with seed 1234 and 1/30 s ticks. Give four isolated probes a Move on flat ground, accelerate to the shipped maximum (3.34 m/s for the infantry sprint bound), then issue Stop. Require measured travel within 0.01 m of the braking formula and at most 1 m, 6 m, 4.25 m, and 5 m for infantry, buggy, tank, and carrier respectively. For a wheeled probe, verify the 0.64 acceleration multiplier within 0.00001 m of first-tick travel, smooth braking into a lower terrain cap within 0.0001 m of expected travel, and zero crossing before reverse. Require the reverse Move to finish within the normal arrival radius.
- **Unity acceptance:** In an OCP-generated order scene, use player Move and Stop on flat terrain. Check that sprinting infantry stops within 1 m, the vehicle Move orders finish within the normal arrival radius, and a short rearward carrier order brakes before reversing. Require zero runtime errors.
- **Evidence:** The headless probes stopped at 0.697 m, 5.600 m, 3.970 m, and 4.594 m respectively. The terrain transition and reverse checks passed. TrenchRat, Armor, BlastProbe, and all 35 BalanceMatrix cells passed. Unity Play Mode remains pending because the Editor executable was unavailable.

- **Verification on 2026-12-06:** Infantry, buggy, tank and carrier stopped in 0.697, 5.600, 3.970 and 4.594 m. Terrain acceleration, braking into rough ground and reverse passed. Player Move, Stop and reverse remain pending.

- **Notes:** Owner closed this ticket on 2026-12-08 with its Unity Play Mode checks deferred; those checks are recorded as deferred, not verified.

## F-008: Terrain speed modifiers — Done (verified)

- **2026-12-10 update:** Orders Demo, Crucible, and Gettysburg provide authored movement profiles to the Simulation terrain adapter. Simulation now applies these through the same gameplay movement model as the other scenarios.
- **Completed:** 2026-12-06
- **Version:** v0.1.1
- **Goal:** The class × terrain speed matrix from the note works end to end in the sim.
- **Steps:**
  - [x] Encode terrain, vegetation, soil, and moisture in each map cell.
  - [x] Document the 31 terrain profiles and five locomotion classes in the terrain note. Propose applying the same multiplier to acceleration in F-009.
  - [x] Put the authored values in TerrainSpeed.csv and apply them at the current MapData cell through EffSpeed.
  - [x] Add the two timed Move orders to the OCP map test scene builder.
  - [x] Verify the generated map scene's road and rough timing readout in Unity Play Mode.
- **Headless acceptance:** `Tools/UnitCommands/Run.ps1` uses seed 1234 and 155 one-unit Move cases on uniform 30 × 30 maps. After one 1/30 s tick, measured speed fractions must match the chart within 0.0001. A 5 m step must stop before a one-cell deep-water barrier and pass once the crossed cell becomes shallow water. On the shared map preset, wheeled probes using the shipped buggy's movement values must complete each 60 m lane within 0.15 s of the time predicted from its speed cap, acceleration, braking and arrival distance.
- **Unity acceptance:** Run OCP → Build Map Test Scene and enter Play Mode. The two identical buggies begin on flat 60 m road and rough lanes. Require both to reach Idle without runtime errors and the road and rough readouts to be within 0.15 s of 3.73 s and 4.83 s respectively.
- **Evidence:** The retuned matrix caps passable speed loss at 75%. UnitCommands printed all 155 measured cells with maximum error 7.749 × 10⁻⁷. With F-009 acceleration and braking, the road and rough probes arrived at ticks 112 and 145. Water boundary checks, TrenchRat, Armor, BlastProbe, and the 35-cell BalanceMatrix passed.

- **Verification on 2026-12-06:** All 155 speed factors matched within 0.0000007749 and the water-boundary cases passed. In the generated Unity 6000.6.11f1 Map Test Scene, both buggies reached Idle. Road took 3.72 s and rough took 4.82 s, both within 0.15 s. No map runtime error was observed. Unity logged a separate editor search indexing exception.

- **Expanded terrain test:** Added OCP > Build Terrain Speed Test Scene. Four prototype unit designs run in parallel on eight 1 km terrain lanes. Unity Play Mode verified all 32 arrivals twice, including restart. The buggy took 37.30 s on road, 57.30 s on rough ground, and 144.10 s in shallow water.

## F-007: Movement types (locomotion classes) — Done
- **Completed:** 2026-12-08
- **Version:** v0.1.1
- **Goal:** Every unit has a locomotion class — leg, track, wheeled, walker, hover — that drives how it moves.
- **Steps:**
  - [x] Mirror the five movement classes from the unit template on `UnitDef` and pass the class through `OrdersDriver` to the order simulation.
  - [x] Assign every shipped definition. Infantry uses leg, Pulsar Buggy uses wheeled, and Iron Curtain Tank and Self-Propelled Medium Mortar use track.
  - [ ] Verify the shipped assets and player Move orders in Unity Play Mode.
- **Acceptance:** All four shipped unit assets and their scene seeders explicitly assign the expected class. In `Tools/UnitCommands/Run.ps1`, seed 1234, seven one-unit cases start on level ground. Raise their terrain by 3 m and advance one 1/30 s tick. Leg units rise 1/30 m and track, wheeled, walker and hover units follow terrain to 3 m, within 0.0001 m. Explicit classes override combat domain and unspecified legacy infantry retain leg movement.
- **Unity acceptance:** In OCP-generated test scenes with the shipped definitions, verify all four Inspector assignments, issue a Move order to each unit on flat ground, and require each to reach within the normal order arrival radius and return to Idle with zero runtime errors.
- **Notes:** On 2026-12-06, all four serialized assignments and their scene-seeder and driver wiring passed static checks. UnitCommands passed 45 checks, TrenchRat passed 22, Armor passed 7, and BalanceMatrix passed 35 cells. Unity Play Mode is pending because the Editor executable was unavailable. Walker and hover have no assigned units. Terrain speed modifiers are F-008. Owner closed this ticket on 2026-12-08 with its Unity Play Mode checks deferred; those checks are recorded as deferred, not verified.

- **Verification on 2026-12-06:** All four shipped definitions and scene seeders have the expected locomotion classes. All seven seeded terrain-rise cases passed. Inspector and player Move checks remain pending.

## F-006: Forward-facing Browning for the mortar carrier — Done (verified)
- **Completed:** 2026-12-05
- **Version:** v0.1.1
- **Goal:** Deliver or validate forward-facing Browning for the mortar carrier.
- **Steps:**
  - [x] Fit the front Browning mount and verify the muzzle position and traverse limit.
- **Acceptance verified:** UnitCommands verified the front muzzle and no firing outside the 30-degree total traverse. Unity mortar-range validation passed.
- **Notes:** Mounted with a 30-degree total traverse per D-042. Completion version awaits a release.

## F-005: Validation tests for basic unit commands — Done (verified)
- **Completed:** 2026-12-05
- **Version:** v0.1.1
- **Goal:** Maintained headless coverage for every order in `Units/Unit Orders.md`.
- **Steps:**
  - [x] Establish `Tools/UnitCommands` with queue and Hold Fire coverage.
  - [x] One scenario per order (Move, PriorityMove, AttackMove, Chase, AttackGround, Hide, Idle) plus edges: arrival radius, attack-move resume margin, chase on target death, attack-ground override
  - [x] Run alongside the TrenchRat gate
- **Acceptance verified:** UnitCommands passed 33 checks covering all seven requested orders, Hold Fire, queue behavior, arrival radius, Attack Move resume hysteresis, Chase target death, and Attack Ground override. TrenchRat passed 22 checks.
- **Notes:** Unity EditMode/PlayMode stay empty (no runner wired); headless is the maintained route.

## F-004: Basic explosives — Done (verified)
- **Completed:** 2026-12-05
- **Version:** v0.1.0
- **Goal:** Unguided projectiles alpha implementation matching `Weapons, Propelled.md`.
- **Steps:**
  - [x] Design explosives damage calculation for the variety of projectile types. Include air burst vs ground impact.
  - [x] Implement overpressure area damage with protection for units around corners and apply each unit's `blastArmor` flat reduction
  - [x] Design ballistics flight of unguided projectiles.
  - [x] Fill `ocp-rts-notes/_templates_obsidian/Propelled Weapon.md` (ballistic/guided/gliding, seeker timing, casualty radius)
  - [x] Mirror the template 1:1 in `PropelledWeaponDef.cs`
  - [x] Add airburst vs impact triggered settings to units and techs.
  - [x] Check user's approximate balance notes about explosive power.
  - [x] Demonstrate in a test scene (SPG firing on grouped targets)
  - [x] Replace staged cover with height-grid shadows in the explosives demo and verify depth, fragment blocking, overhead clearance, and crater bypass in BlastProbe.
  - [x] Sample partial body exposure in the demo and verify exposed infantry, partial vehicle cover, and front-only tank armor in BlastProbe.
  - [x] Add the Explosion Cover scene generator with six controlled lanes and headless comparison checks.
  - [x] Generate and run both explosive scenes in Unity. Repeat from **OCP → Validate Explosion Scenes**.
  - [x] Add 15 calibrated ground-burst cards and game assets. Verify fragment armor, radius anchors, and tank mission kills.
  - [x] Demonstrate power-curve elliptical CEP, moving-target lead, distinct mortar arcs, and correction once per observed volley (D-039).
  - [x] Wire bounded spatial candidate selection and shadowing into player-directed ballistic fire.
  - [x] Connect live ballistic fire to unit and ground orders, per-mount inventory, and the 95% aiming contour. Verify in Test_MortarRange.
  - [x] Balance gate: update `ProbeMatrix.cs`, rerun `Run.ps1`, report the fresh table
- **Acceptance verified:** Attack Ground and Attack Unit each launched and resolved one mortar round, leaving 46 of 48 rounds. The 95% contour calculation, rapid-to-sustained cadence, cover comparisons, BlastProbe and direct balance gate passed.
- **Notes:** ARCHITECTURE.md: fill the note FIRST, then the def. Equation and flight live in separate files (`ExplosiveDamage.cs` vs `Ballistics.cs`). Blast + stochastic frag (Poisson lottery, ~30% at casualty); cover is directional skyline blocking (trench 15deg, airburst defeats it), crater overrides. Anchors armor-aware (D-029). The scripted explosives demo remains available. `Test_MortarRange.unity` exercises live `OrderBook` attack orders.

## F-003: Armor model (flat two-number) — Done (verified)

- **2026-12-10 update:** Direct hits now clamp to zero. The [direct weapon damage calculation request](BACKLOG_UNVERIFIED.md#direct-weapon-damage-calculation) records current behavior and balance evidence. The original acceptance results below describe the earlier implementation.
- **Completed:** 2026-12-05
- **Version:** v0.1.0
- [x] Draft a four-unit, five-weapon durability and damage pass with seeded matchup results.
- [x] Adopt the revised durability, direct damage and accuracy values. Preserve the existing note and asset fire intervals.
- [x] Prototype the infantry base ability against Pulse Rifle hits. Verify weapon identity and lethal rolls in UnitCommands.
- [x] Split direct weapon data from per-slot mounts. Wire the buggy autocannon and independent tank secondary, and verify traverse and depression in UnitCommands.
- [x] Apply per-mount moving accuracy and firing speed penalties in live direct-fire orders, verified in UnitCommands.
- [x] Split the Obsidian direct weapon damage and mount templates and link both from unit weapon slots.
- [x] Standardize direct weapon accuracy at 500 m for a 1 × 1 m target and preserve the Pulse Rifle's existing spread.
- **Goal:** Two flat armor numbers per unit (`directArmor`, `blastArmor`), AoE-style subtract-with-1-chip; directional armor stays tanks-only via `frontal_armor`.
- **Steps:**
  - [x] Answer "Is there armor?" in `Unit Design.md` (two numbers, tank exception, no upgrades, later list)
  - [x] Add `directArmor`/`blastArmor` to `UnitDef`, plumb through `SpawnArgs`/`OrderBook`/`OrdersDriver` (defaults 0)
  - [x] Apply flat subtraction in `DirectFire.FinishShot`; tank frontal percentage rolls on top, front arc only
  - [x] New `Tools/Armor` headless gate green (7/7: exact subtraction, chip floor, frontal stacks)
  - [x] Balance gate rerun green (35 cells finite) with the fresh table reported
- [x] Verify live explosive armor. Ground-burst fragments use direct armor, and overpressure uses blast armor.
- **Acceptance verified:** Armor and the direct balance gate passed. UnitCommands verified Pulse Rifle infantry protection and lethal rolls. BlastProbe and the live mortar test verified explosive damage.
- **Notes:** Revisit trigger (D-027): replace the math if tuning can't fix wrong outcomes — never silently stack hacks.

## F-002: Map controls (SC2 style) — Done (verified)
- **Completed:** 2026-12-05
- **Version:** v0.1.0
- **Goal:** SC2 camera fluency on the 10km map: go where you mean, fast, without touching unit orders.
- **Steps:**
  - [x] Audit `RtsCamera` against the SC2 baseline (pan/zoom/rotate already shipped per `ControlsHelp`)
  - [x] Implement camera location bookmarks (set/recall) and jump-to-selection
  - [x] Verify feel from close-up to full-map (pan speed stays distance-scaled)
- **Acceptance:** Bookmarks set and recall; selection jump works; close-up to full-map feel stays constant.
- **Notes:** Non-goal: minimap click-to-move (separate UI feature, stays unscoped). Help toggle is F12 (D-025; F1-F4 are bookmarks). 2026-12-14 ControlsHelp now starts hidden in existing and newly generated scenes. An isolated C# check with Unity stubs passed initial visibility, F12 toggling and Close. Play Mode unverified.

## F-001: Unit controls (SC2 style) — Done (verified)
- **Completed:** 2026-12-05
- **Version:** v0.1.0
- **Goal:** SC2 order issuance: today's right-click/A/M/S/H/G plus shift-queueing.
- **Steps:**
  - [x] Record the SC2 map (`Idle` ≅ Hold Position, `S` ≅ Stop are already shipped per `ControlsHelp`)
  - [x] Implement shift-queued Move/AttackMove/AttackGround in `OrderInput` with Escape/right-click cancel
  - [x] Verify queued orders execute in sequence in a test scene
- **Acceptance:** Queued orders run in sequence; cancel clears the queue.
- **Notes:** Non-goal: patrol (M5 parking lot in STRATEGY.md).

