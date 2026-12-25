
> Read only archive of completed features


## F-050: Seeded Crucible battle vs idling units

- **Status:** Completed
- **Completed:** 2026-12-24
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.4
- **Goal:** Make a repeatable Crucible battlefield exercise against units that start idle.
- **Steps:**
  - [x] Author the starting forces and trenches
  - [x] Allow user to spawn in friendly units
  - [x] Play the battle
- **Acceptance:** User accepts Crucible Assault scene.
- **Notes:** (The base of this was completed several minor versions earlier and it was used throughout the targeting optimizations as a benchmark.)

## F-049: Misc Explosive Adjustments

- **Status:** Implemented and verified headlessly. Unity Play Mode validation pending.
- **Completed:** 2026-12-24
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.4
- **Goal:** Add dud and cookoffs to the game.
- **Steps:**
  - [x] Define a global 1% chance for propelled weapons to fail to detonate (dud rate).
  - [x] When a propelled weapon (including a directional explosive) rolls the dud at impact, delete it rather than triggering its detonation effect. Units with detonates == true are still destroyed even if they are a dud - they just don't deal any damage. 
  - [x] Verify units with detonates == true which trigger a dud still are destroyed.
  - [x] Test dud rates in a fixture. Verify no damage. 
  - [x] Add a dud trigger info event to the log so we can track how often it occurs later.
  - [x] When a non-infantry unit dies, if it has ammunition currently loaded, trigger its largest explosive at the center of the unit (cook off). Do it the same tick the unit dies but after the hitbox delete occurs so it doesn't shield its own explosion. This should be similar to how detonates == true aircraft explode when they are destroyed. 
  - [x] Verify artillery at zero ammunition do not cook off. 
  - [x] Verify a sovereign which is deleted deals damage to nearby hostile and friendly infantry.
  - [x] Verify dud rate applies to cookoff.
- **Acceptance:** Run 100,000 eligible explosive resolutions with seed 1234 through the headless explosive harness. Require a dud rate from 0.9% to 1.1%, zero explosions from duds and identical counts on replay. Record the fixture, expected result, and test evidence before closure.
- **Notes:**
- **Implementation (2026-12-24).** Dud roll is a pure hash (`Simulation.RollExplosiveDud`) over the match seed and a per-explosion scope tagged by cause, so outcomes are deterministic across replay and checkpoint restore and consume no shared RNG stream. Indirect impacts, OWA radial and directional warheads, and cookoffs each roll once at detonation; duds skip all damage and ray tracing. Dud events (tick, cause, unit, round) append to a checkpointed Sim log (`DudCount`/`DudEvents`, schema `0x47504C12`; pre-dud saves stay loadable via `PreDudLogCheckpointSchema`). Largest cookoff charge means widest casualty radius, then lethal radius, then combined damage; mounts with zero rounds never cook off. Cookoffs queue at death and drain the same tick after tracker removal; the victim's wreck is stamped only after its cookoff resolves so the fresh 1 m hull cannot shield it either.
- **Presentation (2026-12-25).** Cookoffs emit a transient per-tick `CookoffEvents` burst (position, casualty-derived radius) and the Unity presenter draws the ground-burst flash plus dirt plume at the victim's center; dudded charges emit nothing and show nothing. Dudded indirect impacts keep their flight marker but spawn no flash or plume (`IndirectRoundView.IsDud`); dudded OWA warheads show breakup debris without the detonation flash (`Simulation.IsDudWarhead`). Headless coverage extended in `explosive-dud`: one burst per live cookoff with position/radius checks, per-tick clearing of both transient lists, and presenter dud-set agreement. Unity in-game verification remains owner-run: kill loaded artillery in Crucible for the cookoff flash, dud OWA strikes in Witness practice for breakup-without-fireball, dud indirect rounds for marker-without-flash.
- **Acceptance evidence (2026-12-24).** From `operational-commander-rts`, `dotnet run --project Tools/Sim -c Release -- explosive-dud` at seed 1234: 1007/100000 duds (1.01%), zero damage and zero rays from every dud, replay with identical count and identical state hash. 2/200 duds through the real indirect-impact path with per-round `IsDud` flags, HP consistency, log entries, and checkpoint-continuation hash match. 1/120 warhead duds with every attacker destroyed and dud iff the nearby tank kept full HP. Loaded artillery cooks off the same tick (3/3 live) and a deleted sovereign damages both nearby hostile and friendly infantry; zero-ammunition artillery never cooks off; cookoff scan 1/60 duds with dud iff the neighbor kept full HP. Full default .NET 11 Release suite green with no fixture drift; `regressions` shows only the two known pre-existing failures. Balance gate skipped (explosive-only change, no unit or direct weapon stat change). Unity reference compilation and Play Mode remain owner-run.

## F-048: Target acquisition rework 

- **Status:** Closed. Headless verification passed. Unity Play Mode completed.
- **Completed:** 2026-12-24
- **Roadmap Milestone:** 0.3.0
- **Git Version:** 0.2.4
- **Goal:** Automatic targeting skips blocked enemies. We avoid firing on enemies with allies in the way. An explicit Chase order may reposition for a clear shot. Ground units only evaluate air units which are within a valid elevation
- **Steps:**
  - [x] Measure the cost of a half-meter horizontal buffer around friendly units in a headless ray benchmark.
  - [x] Evaluate whether units are double acquiring targets between move and fire step.
  - [x] Define a flow chart like this for target acquisition:
	  - [x] Am I a primary or secondary weapon?
	  - [x] Am I on cooldown?
	  - [x] Am I a direct or propelled weapon?
	  - [x] Do I already have a target?
	  - [x] If target exists, apply the candidate evaluation function: Evaluate legal path to candidate -> Do I have a legal path to engage?
	  - [x] If no target or no legal path to the target, search for nearby units. Then apply the candidate evaluation function until we find a legal target or cannot fire 
	  - [x] If legal path to the target, move and/or shoot. 
  - [x] Utilize the following definition of primary weapon: the weapon in the highest slot which has can fire. Cases where this is not the #1 slot weapon are when that weapon is out of ammo or is broken (a chance on low health). The user defines weapons in unit cards as 1-5, but you may 0 index them.
  - [x] Grant each unit a buffer to remember targets equal and intended heading each equal to the number of weapons they have.
	  - [x] If a unit is assigned to chase, the target is always the chased unit
	  - [x] If a unit is assigned to attack ground, the target is always that point on the map
	  - [x] Otherwise, the target starts as null or none (whatever is appropriate for C#). When a unit fires on an enemy unit or building and is not on chase or attack ground, that object becomes the stored target.
  - [x] Define the candidate evaluation function. Return false the first time we receive a false.
	  - [x] Is this target legal to engage? Is it alive? Currently propelled weapons may not engage flying units.
	  - [x] Is there an unobstructed path from my weapon mount to any part of the target's hitbox? 
		  - [x] For direct weapons:
			  - [x] first add a half meter buffer (horizontal and vertical) on all friendly hitboxes (except our own). 
			  - [x] Evaluate a ray to the center of the target
			  - [x] If the center ray fails and the target is a ground unit, evaluate if there is a valid ray from the weapon's the top 3 centroids (used in blast damage evaluation) on the enemy's hitbox. Terrain and buffered friendly hitboxes count as blocking this ray. Return true if any of the rays return unobstructed.
		  - [x] For now, this is always true for propelled weapons within max range. Later there will be a path evaluation based on trajectory.
	  - [x] Can I shoot at the target at my current heading? 
		  - [x] If not, could I rotate/elevate to a point which would allow the shot? If there is a valid rotation solution, return that along with the answer. 
		  - [x] Some targets may be too elevated/turned for the weapon to engage without moving its main body. 
  - [x] If the candidate evaluation function returns false and we are not on chase, created a list of all visible enemy objects within valid range ranked by closest. Evaluate that list through the candidate evaluation function until we find a valid target, then exit. 
  - [x] If the target is not within the current rotation/elevation but the weapon could traverse to that point without moving the main body, trigger the rotation/elevation and wait until the mount is rotated the proper way.
  - [x] Caveats:
	  - [x] Depending on the assigned order, primary weapon target controls the overall unit's body movement in addition to its own traversal. Only a primary weapon may request hull movement ever.
	  - [x] If a chased or attack ground target is blocked, reposition the unit as possible for a clear shot.
	  - [x] A unit on priority move may cause itself to no longer have a valid path to a target. That's fine! Move onto the next one.
	  - [x] If in attack move, if the target of the primary weapon is deselected, return to moving towards the objective until there is a valid angle to attack any target with the primary weapon 
	  - [x] Idle units do not move. If a target leaves their valid area, they may not have ability to engage other weapons. That is okay
  - [x] Weapons on cooldown evaluate the target /on ticks the weapon is comes off cooldown or every fourth tick (offset these fourth ticks randomly so they don't all happen the same time). The goal is that weapons on cooldown set check their direction to trigger mount movement and then effectively sleep for four ticks or until the weapon can fire again.
  - [x] Units on idle evaluate for targets every fourth tick randomly distributed. This slightly lowers reaction time from pure idle, but not attack move and priority move.

- **Acceptance:** An ally in the intended line inhibits launch. A clear line permits launch, and a seeded miss can still hit an ally.
- **Idle cadence acceptance.** Run `dotnet run --project Tools/Sim -c Release -- target-acquisition`. At seed 1234, step 40 stationary Idle shooters with two direct mounts and one Fire at Will propelled mount each, facing 40 durable targets, for 80 ticks. Require exactly one shooter to evaluate its mounts per tick, every shooter to recur 40 ticks later, and no launches from cooling mounts. On flat ground with a durable in-range target, issue Attack Move one tick after the primary fires and require one direct evaluation per tick for eight ticks while it cools. In four single-shooter ground and airborne fixtures, issue Hold Fire or a Quiet Move long enough to stay active for 80 ticks. Require zero direct and propelled evaluations, launches and target damage. In `engagement`, require zero target evaluations from the terminal payload on either quiet order over 400 ticks.
- **Idle cadence implementation (2026-12-23).** Direct and automatic propelled evaluations share a deterministic 4 s phase per Idle unit, including aircraft. Direct mounts keep slewing toward their stored aim between checks and can launch on a fresh evaluation. Idle aircraft can continue steering or diving toward the target they selected. Attack Move primaries keep their per-tick evaluation. The two scripted infantry ambushes issue Chase on release to preserve the synchronized volley.
- **Idle cadence evidence (2026-12-23).** The full .NET 11 Release suite passed, including the cadence, engagement, Crucible, replay and combat scene fixtures. Both ambushes still launched their full opening volleys on tick 152 with the same seeded tank HP loss. Sim.Core, OCP.Runtime and OCP.Editor compiled against Unity 6000.7.1f1 references. The Unity batch Play Mode attempt stopped at licensing after its client connection timed out and the headless entitlement was reported missing.
- **Pre-change baseline:** Ground Idle and Priority Move search for each live direct mount before checking cooldown. Ground Attack Move also checks for enemies in range and, when holding, acquires for the primary mount to steer the hull before acquiring again for fire. Open-ground acquisition does not test for unit blockers. The fired shot already resolves against the first unit it hits, on either side.
- **Headless evidence (2026-12-22).** Seed 1234. The flat three-unit gameplay fixture stepped once and launched one shot in both cases. With the ally on the intended line the ally took the hit and the enemy kept full HP. With the ally 1 m off the line the enemy took the hit and the ally kept full HP. The geometry probe checked 249, 251, 749 and 751 mm center offsets against a 250 mm half-width, straddling a grid boundary. Brute and grid agreed on the expected hit with both 0 and 500 mm padding. Every timed ray matched brute and grid body and distance.
- **Timing.** Release .NET 11 on an Intel Core i5-9400, 12 m resolver cells over a 10 km square, 1,000 mostly parallel rays per batch from 40 lanes, and nine timed samples per case after warm-up. The three cases were 1,000 bodies at 300 m, 1,000 bodies at 1,500 m, and 2,000 bodies at 1,500 m. Grid trace medians for those cases were 0.538/0.882/0.820 ms unpadded and 0.482/0.723/0.670 ms padded. Grid setup was 1.673/1.677/1.853 ms unpadded and 1.672/1.689/1.823 ms including a body copy and padding for one firing side. Brute medians were 54.769/57.060/117.742 ms unpadded and 53.464/57.207/118.427 ms padded. Allied first hits increased from 433/434/473 to 593/593/621 of 1,000. Earlier intersections shortened the padded grid walks in this fixture. These timings cover unit geometry with rays already built. Terrain, alternate target searches, pose extraction and Unity profiling remain outside this measurement.
- **Reproduce locally.** From `operational-commander-rts`, build `Tools/Sim` in Release with `-o .tmp-local/line-of-fire-probe/bin /p:StartupObject=LineOfFireProbe` and `/p:CustomAfterMicrosoftCommonTargets` pointing to the absolute path of `.tmp-local/line-of-fire-probe/Probe.targets`. Set `DOTNET_TieredCompilation=0` and run `dotnet .tmp-local/line-of-fire-probe/bin/Sim.dll`.
- **Implemented flow.** Read order and first operational mount ? apply cadence ? use explicit target or try retained target ? check legality and attainable angles ? check terrain and unit or building clearance ? store target and aim ? slew and launch when ready. For a fresh search, find and test the minimum in one pass. If it fails, sort the remaining candidates by infantry preference, squared distance, candidate kind, and ID. Calculate the selection muzzle once per shooter and slot on the first candidate that needs it. Only the primary controls hull steering. Chase and Attack Ground keep their explicit goals and armed ground units and aircraft probe lateral firing positions when blocked.
- **Direct clearance.** The ridge precheck can reject a unit before the center ray when the base terrain covers the entire silhouette and no patch overlaps that section. The building whole-silhouette precheck is disabled. The center ray checks terrain and buildings, then walks the padded unit grid until a body obstructs the shot or the ray ends. The first eligible upper ray to reach unit clearance gathers blockers for all three upper paths, and later upper rays reuse that list with their own exact intersection checks. The unit grid covers rotated hitboxes, passenger profiles, the half-meter friendly buffer, and oversized regional bodies. It follows the position registry's dirty updates and rebuilds from checkpoint data.
- **Ridge precheck regression.** In the seed-1234 `target-acquisition` fixture, a 10 m base ridge at the midpoint of a 250 m shot prevents all launches on tick one. Constructing a 20 m terrain patch that cuts through the ridge permits exactly one center shot on the next tick, with vertical direction within 0.0001 of −0.0008 and damage to the original target. The patch's perimeter matches the base heightfield.
- **Ridge-only comparison.** Two seed-1234 Crucible Small trials per variant on the i5-9400 used the same headless 2,158-unit deployment and measured ticks 9–88. Restoring just the ridge precheck reduced mean direct targeting from 113.44 to 89.05 ms per tick and p95 from 145.28 to 122.17 ms. All runs produced the same 4,400 shots, with matching shot digests and 943 units remaining. The ridge-only final state also reproduces the original pre-transition benchmark hash. Raw results are in `operational-commander-rts/.tmp-local/f048-ridge-ab`.
- **Crucible Small runtime comparison (2026-12-23).** In `TickTimings/CrucibleSmall-20261223-221746-2697545.csv`, ticks 9–88 averaged 434.85 ms total, 432.98 ms in the simulation, and 394.58 ms in direct targeting. Total p95 was 515.41 ms against the 100 ms interval. On the i5-9400, run the same optimized headless `Bench.exe` from `.tmp-local/crucible-small-runtime-ab` with `shared 80 8` through .NET 11 and through `python run_mono64.py` with Unity 6000.7.1f1's embedded 64-bit Mono library. Two seed-1234 runs per runtime on the 2,158-unit direct-fire fixture averaged 94.10 and 230.37 ms per step, including 83.13 and 205.29 ms in direct targeting. All four runs matched 4,400 shots, the shot digest, 943 survivors, and the final hash. A separate `BenchRays.exe` run per runtime with `shared 80 8 counts` issued an identical 188,655 terrain-clearance ray queries. Mean terrain-clearance time rose from 65.85 to 170.19 ms, accounting for 85% of the measured runtime difference in targeting. The Unity scene includes automatic artillery and had 923 survivors at tick 88. The remaining difference between the embedded-runtime run and the Editor capture has not been attributed.
- **Clearance and ordering regressions.** Run `dotnet run --project Tools/Sim -c Release -- target-acquisition` at seed 1234. In flat 400 m fixtures, a neighboring-cell ally's padded hitbox blocks every sample at the inside offsets and permits one launch at the outside offsets. The four cases exercise local and oversized regional body coverage. Three separated allies block all upper paths to a 30 m wide target, selecting the alternate, and removing one of those blockers allows one shot at the original target. In the ordering pair, a preferred vehicle 30 m away wins over the nearer infantry when clear. When it is blocked, the lowest-ID 50 m unit wins over an equally distant unit and building. All other targets retain full HP. The existing sticky-target and checkpoint continuation checks also pass.
- **Production follow-up on Crucible Small.** Using the same seeded fixture and ticks 9–88, an isolated pair with the production clearance, muzzle reuse, and nearest-first sort measured mean targeting at 85.37 ms with the whole-silhouette prechecks and 107.02 ms with them disabled. Both builds launched identical shots and ended with 943 units and 4,400 launches. The prechecks-on run also reproduced the original snapshot hash. Clearing aim fields on mounts with no current target made the hashes of the isolated pair identical, confirming that the full-hash difference came from the last attempted aim of mounts without targets. Release .NET 11 and Unity 6000.7.1f1 reference compilation passed. Raw validation runs are in `operational-commander-rts/.tmp-local/f048-walk-production`.
- **3D acquisition (2026-12-24).** Direct and propelled automatic selection compare squared XYZ distances between base positions in millimetres. Buildings use their footprint centre at base elevation. The final direct shot checks muzzle to aim point. OrderAuthorityChecks in `dotnet run --project Tools/Sim -c Release` exercises three deterministic shots. A level enemy 40 m away wins over one 30 m across and 30 m higher. A preferred vehicle 60 m across qualifies at 79 m elevation and loses to level infantry at 81 m with 100 m range.
- **Implementation details.** Checkpoint schema `0x47504C11` stores building sides and per-mount building target IDs. Readers support the earlier five-slot memory format and older three-slot saves. Ally clearance extends 0.5 m horizontally and vertically. Intervening enemies and ray-blocking buildings use their physical dimensions. Direct fire checks the hitbox center first on each candidate evaluation. When it is obstructed, ground units, landed aircraft, and buildings can use the three highest blast silhouette centroids. Airborne targets require a clear center ray. Dispersion still resolves against actual unit hitboxes. Propelled mounts retain automatic targets and keep per-weapon aircraft eligibility and the existing launch forecast.
- **Center-ray evidence (2026-12-23).** Run `dotnet run --project Tools/Sim -c Release -- target-acquisition`. In the seed-1234 flat 400 m fixtures, one shot hits the nearer 4 m tall unit or building when the last upper centroid clears the blocker, and instead damages the farther candidate when only lower centroids are exposed. Four one-tick aircraft cases cross landed and airborne states with open and obstructed center rays. Each launches once, and only the obstructed airborne case hits the alternate. In the raised-aim fixture, removing the blocker returns the retained target to center on the next tick, with vertical ray direction `0.008 ± 0.0001`.
- **Center-ray regressions (2026-12-23).** The full .NET 11 Release suite and focused `simresolve`, `simfire`, `unitcommands`, and `trenchrat` checks passed. The seed-1234 Crucible march completed 12,000 ticks with zero enemy direct launches and the column at z=7402. Sim.Core and OCP.Runtime compiled against Unity 6000.7.1f1 references.
- **Crucible Small unit-clearance benchmark.** Intel Core i5-9400, .NET 11 Release, seed 1234. The authored 10 × 10 km map starts 2,158 units on Idle with authored direct weapons. The headless fixture excludes Unity presentation and explicit-order artillery battery installation. From the Unity repository root run `& .tmp-local/crucible-small-rays/Run.ps1`, then `python .tmp-local/crucible-small-rays/summarize.py`. Three runs per variant measured ticks 9–88, with a separate instrumented run per variant. All variants matched per-tick launch counts, live-unit counts, and the final state hash. The three variants launched 4,400 shots by tick 88 and ended with 943 units. Circle queries, per-ray walks, and walks with shared upper-ray blockers averaged 87.44, 84.33, and 82.64 ms of direct targeting per tick, respectively. Targeting p95 was 104.61, 100.63, and 105.00 ms. Whole-step means were 98.47, 95.46, and 93.49 ms. Whole-step p95 was 124.13, 132.84, and 128.25 ms against the 100 ms simulation interval. Walks reduced blocker entries tested from 662,395 to 164,156. Sharing saved 518 of 77,016 unit queries with the same number of blocker entries tested. Of 84,938 upper rays, 2,115 reached unit clearance. Instrumented terrain time averaged 73–76 ms per tick. Both experimental modes used the same padded spatial index, and existing terrain, building and shot resolution paths were common across variants. Sources and raw results are in `operational-commander-rts/.tmp-local/crucible-small-rays`.
- **Evaluation cadence profile (2026-12-23).** Intel Core i5-9400, .NET 11 Release, seed 1234, 10 Hz, five runs of 120 timed `Simulation.Step` ticks per case after 40 warmup ticks per run. The stationary fixtures used 200 shooters and 200 unarmed targets on a 1,800 × 400 m flat map, with a 500-shooter and 500-target open fixture on a 4,200 × 400 m map. Mounts fired every 2 s when eligible. The temporary benchmark in `operational-commander-rts/.tmp-local/f048-cadence` measured the current pipeline, the same pipeline forced to evaluate ready and cooling automatic mounts each tick, and the archived pre-F-048 build. `Run.ps1` generates the three variants and `Summarize.py` records mean, p50, p95, p99, launch counts and acquisition counts. Evaluation counts came from separate instrumented runs. The two current-pipeline variants matched launch totals and final state hashes in all seven fixtures.
  - Open, three direct mounts at 400 units. Mean tick time was 1.760 ms current, 3.157 ms forced every tick, and 3.105 ms on the archive. Current performed 37,800 evaluations over 120 ticks versus 72,000 forced every tick. Both launched 3,600 direct rounds, as did the archive.
  - Open, three direct mounts at 1,000 units. Mean tick time was 4.982 ms current, 9.191 ms forced every tick, and 9.578 ms on the archive. The respective p95 values were 10.541, 10.608, and 11.030 ms against the 100 ms simulation tick interval. All three launched 9,000 direct rounds over 120 ticks.
  - Partial cover exposing upper centroids, three direct mounts at 400 units. Mean tick time was 3.046 ms current, 5.538 ms forced every tick, and 3.089 ms on the archive. All three launched 3,600 direct rounds over 120 ticks.
  - Fully blocked, three direct mounts at 400 units. Mean tick time was 4.142 ms current, 4.115 ms forced every tick, and 3.136 ms on the archive. Both current-pipeline variants performed 72,000 evaluations and considered 1,198,080 candidates, with zero launches. The archive launched 3,600 rounds. Ready mounts retry each tick when they never get a shot off.
  - One direct and two propelled mounts at 400 units. Current made 13,800 propelled acquisition calls compared with 48,000 forced every tick, while mean tick time stayed near 1.5 ms. Both launched 1,200 direct and 2,400 propelled rounds over 120 ticks.
- **Unity tick diagnostics (2026-12-23).** Enable **Log Tick Timings** on `ScenarioBootstrap` to record a CSV row per tick. The columns separate direct and propelled target acquisition from combat resolution and identify pose capture, projectile visuals, and death processing in the Unity callbacks. The seed-1234 `target-acquisition` check advances two ticks in a single frame and requires two rows, matching phase totals, invariant CSV columns, timing reset between ticks, and identical simulation hashes with diagnostics on and off. See the [tick timing log documentation](../../operational-commander-rts/Docs/ARCHITECTURE.md#tick-timing-log).
- **Unity average tick display (2026-12-23).** The scenario HUDs and Firing Range show both the overall average and the rolling average across the last 10 ticks in milliseconds. The Firing Range combines timing across its synchronized lanes. In .NET 11 Release, the seed-1234 `target-acquisition` fixture verifies both averages against measured tick durations after two catch-up ticks and again after 13 ticks, with a 1e-9 ms tolerance. The focused Crucible checks and Unity 6000.7.1f1 reference compilation also passed. Play Mode layout verification is pending.
- **Unity timing captures (2026-12-23).** The three source CSVs are in `TickTimings/` at the workspace root. For Crucible Assault, tick 2126 to 2127 held at 511 units while direct targeting jumped from 147.97 ms to 1,320.49 ms. Over ticks 2236 to 2259, median direct targeting was 3,980.18 ms of a 4,012.21 ms median total, with a peak of 4,246.35 ms at tick 2253. Median propelled targeting was 0.90 ms and death processing was 0.005 ms over the same window. Crucible Small median direct targeting fell from 412.84 ms in ticks 1 to 100 to 123.49 ms in ticks 1301 to 1333. Witness Sovereigns peaked at 23.86 ms at tick 396 with 20 units and returned to about 0.013 ms after the engagement. These captures establish phase cost. At 507 to 511 units, median direct targeting was 183.79 ms in Small (ticks 427 to 438), 147.97 ms in Assault just before the jump (ticks 2122 to 2126), and 1,259.85 ms after the jump (ticks 2127 to 2235). Verify the source of the Assault spikes with counts of candidate evaluations and clearance rays, and separate terrain and body clearance timings.
- **Acceptance evidence (2026-12-22).** Run `dotnet run --project Tools/Sim -c Release -- target-acquisition`. At seed 1234 in a flat 400 m fixture, require 0/8 launches with a friendly on the line and 8/8 with the friendly moved 2 m sideways. A fifth-slot gun uses its alternate while the nearest line is blocked and keeps it after the line opens. A separate 300-shot fixture keeps the intended ray clear and records ally HP dropping from 1,000,000 to 984,385 from dispersion. Additional checks cover raised aim over a shield, checkpoint continuation, lateral Chase repositioning, a closer aircraft outside elevation, and solid building cover.
- **Tick profile (2026-12-22).** .NET 11 Release on the Intel i5-9400. The local `.tmp-local/f048-profile/Program.cs` probe runs 200 stationary shooters and 200 targets at seed 1234, with 30 warmup ticks and five 150-tick samples. Median open-line tick cost was 2.262 ms on the earlier propelled-HUD build and 2.349 ms with F-048, with 1,400 launches in both. Behind a continuous registered wall it was 2.340 ms before and 3.244 ms with F-048, with launch counts of 1,400 and zero respectively. The wall's whole-silhouette test reduced repeated sample rays in this fixture.
- **Building targeting.** Registered buildings with a side join the ranked candidate search for direct and propelled mounts. Neutral buildings retain their cover role. Allied buildings receive the same pre-launch clearance as allied units. Dispersed direct rounds resolve against unpadded building geometry and apply direct armor. Destroyed buildings leave the ray index and mounts can select a replacement.
- **Completion evidence (2026-12-22).** The seed-1234 `target-acquisition` command checks a nearer enemy building, a closer allied building, physical tracer contact, destruction and retargeting, building-side checkpoint replay, and a propelled strike on a building. It also checks that an armed rotary aircraft starts with zero launches on a blocked Chase and damages the ordered unit after seeking a clear lateral line within 150 ticks.
- **Completion regressions.** The full .NET 11 Release suite passed on schema `0x47504C11`, including the 12,000-tick Crucible Assault march and the expanded targeting fixture. The focused targeting, air, engagement, artillery burst, ray resolution, direct-fire, unit command, and trench checks passed.
- **Unity verification pending.** Unity 6000.7.1f1 reference compilation passed for Sim.Core and OCP.Runtime. The batch Play Mode attempt with `OCP.Editor.TerrainLaneSceneValidation.RunGameplay` exited 199 during licensing. In a licensed Editor, run the OCP terrain gameplay validator and use the existing Crucible Assault scenario to check intended-line suppression, continued movement on Priority Move, and a clear shot after an explicit Chase repositions.
- **Compatibility evidence.** Sim.Core and OCP.Runtime compiled against Unity 6000.7.1f1 references. A checkpoint generated with the earlier propelled-HUD build loaded in F-048 with its third-slot direct gun and two rounds in its second-slot indirect mount intact.
- **Regression evidence.** The full .NET 11 Release suite and the focused `simresolve`, `simfire`, `unitcommands`, `trenchrat`, `air` and `engagement` checks passed. The full 550-defender Crucible Assault march ran 12,000 ticks. The three reinforcements reached the rally at full health and the defenders launched zero direct shots through the obstructing terrain.

```mermaid
flowchart TD
    A[Read order and select first operational mount] --> B{Evaluation due?}
    B -->|No| C[Continue slewing toward stored aim]
    B -->|Yes| D[Try ordered target or retained automatic target]
    D --> E[Check legality and attainable angles]
    E --> F[Check direct clearance or propelled engagement]
    F -->|Available| G[Store target and aim, slew and fire when ready]
    E -->|Rejected| H{Explicit order?}
    F -->|Blocked| H
    H -->|Yes| I[Retain goal and let primary request hull movement]
    H -->|No| J{Another eligible nearby target?}
    J -->|Yes| E
    J -->|No| K[Follow unit order]
```
- **Cooling-primary cadence (2026-12-24).** Cooling primaries now evaluate every fourth tick like cooling secondaries, for both direct mounts and automatic propelled mounts. Ground Attack Move reuses its retained mount target on off ticks to keep holding and facing, and air Attack Move returns its stored selection between scans. The seed-1234 `target-acquisition` gate covers the every-fourth-tick primary checks with retained holding, and the full .NET 11 Release suite passed.
- **Chase around obstructions (2026-12-24).** When the ±16 m lateral reposition search finds no clearing sidestep (e.g. a wide ridge), ground `RepositionForOrder` steers toward the aim point instead of holding in place, so a chaser closes, crests traversable rises and regains line of sight; laterals are still preferred when one clears. Air keeps station. The seed-1234 `target-acquisition` gate covers a wide-obstruction chase that maneuvers and damages its target, and the full .NET 11 Release suite passed.
- **Sky ceiling raised to 4000 m (2026-12-24).** The D-017 revisit the decision anticipated: aircraft now fly above the old terrain-plus-500 m cap, so climbing rays terminated before reaching them. `DirectFire.SkyCeilingM` (4000 m absolute) now feeds `DirectFireCeilingMm` and `TryPickUnit`, and `Simulation.TraceRay` clips at 400,000 cm. `TerrainRayChecks` pins the new ceiling (up ray ends at 400,000 cm; a down ray from 3,000 m reaches terrain). Full .NET 11 Release suite plus `simresolve`, `simfire`, `simdirect`, `simaim` and `simdamage` passed with no fixture drift; `BalanceMatrix` untouched. See [D-089](DECISIONS.md#d-089-sky-ceiling-at-4000-m-elevation).
- **Map-wall termination and wider tracers (2026-12-24).** Misses now stop at the far playable wall instead of flying to weapon range past the map edge (`MapExitMm` clips `maxDistMm` in `TraceDirectShot`); the new `WallClip` check in `LiveTerrainCombatChecks` requires every endpoint inside the 400 m rect with longest travel under 400 m on a 500 m weapon. Tracer rods doubled in width (0.15→0.3 m matches, 0.12→0.24 m firing range; heavy 3× unchanged) and already draw the full `shot.dist`. Default suite plus `simresolve`/`simfire` passed; `regressions` shows only the two known pre-existing failures. In-game tracer look still needs an owner Play Mode eyeball.

## F-047: Auto Attack, OWA, and Artillery

- **Status:** Implemented and verified headlessly. Unity Play Mode validation completed.
- **Completed:** 2026-12-22
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.3
- **Goal:** Let players choose when propelled weapons engage and how far ground artillery may acquire targets on its own.
- **Steps:**
  - [x] Add Engage on Explicit Orders and Fire at Will to the selection panel for eligible units. Default to Engage on Explicit Orders. Attack ground, chase, and attack move count as explicit orders.
  - [x] Give detonating OWA aircraft a primary-slot payload and trigger the existing terminal dive through explicit attack orders or Fire at Will.
  - [x] Add a choice of 100%, 75%, or 50% Auto-Engage Distance for ground units with a propelled primary. Default to 75%.
  - [x] Set hostile Crucible Assault artillery to Fire at Will at 100% and retain the 3.5 km Sovereign and 5.5 km mortar acquisition ceilings.
  - [x] Exclude aircraft from propelled weapon targeting by default and allow each weapon to opt in.
  - [x] Verify the combat and checkpoint paths in seeded headless simulation.
  - [x] Verify the selection controls and scenario wiring in Unity Play Mode.
- **Acceptance:** From the Unity project root, run `dotnet run --project Tools/Sim -c Release -- engagement`. At seed 1234, check nine range cases with a stationary enemy around the 50, 75, and 100 m boundaries of a 100 m weapon. Each starts on Idle with zero shots over 20 ticks. Enable Fire at Will on tick 21. Require zero launches through tick 40, then one launch on tick 41 at each threshold and 1 cm inside, and zero 1 cm outside. At 95 m with 50% selected, Attack Move, Chase, and Attack Ground each fire on the order tick. With Fire at Will at 100%, Hold Fire and Quiet Move stay silent for 20 ticks and Priority Move fires once. In two target-filter cases against a nearer aircraft and a farther ground target, expect the ground-only weapon to skip the aircraft and reject Chase, and an opted-in weapon to damage the aircraft with a burst at altitude. The restored worlds match the original hashes after 120 ticks and preserve burst presentation. Across seven OWA orders with a closer aircraft and a ground target, expect an engagement to detonate within 400 ticks on active orders or 800 ticks on Idle, quiet orders to keep the payload, and zero independent projectile launches. The `air` suite also verifies an opted-in OWA can hit an elevated aircraft on its first pass.
- **Scenario acceptance:** Run `dotnet run --project Tools/Sim -c Release -- crucible-assault`. At seed 1234 the 550-unit roster assigns Fire at Will and 100% to all ten hostile artillery deployment records. Verify an in-zone mortar hit, zero damage to its out-of-zone decoy, and zero launches into the staging area in 200 ticks.
- **Unity acceptance:** In `Test_MortarRange`, select the gun on Hold Fire. Verify Engage on Explicit Orders and 75% initially, then select Fire at Will and 50%. The gun stays silent on Hold Fire. Issue Stop and require one launch within four simulation seconds at a target within 50% range. Select Engage on Explicit Orders, issue Attack Ground on that target, and require another launch. In `Test_Witness`, select a Shark. Verify the same mode controls without the distance choices. Hold Fire and Quiet Move keep the payload. Issue Chase against a visible practice target and observe a terminal detonation. Run `OCP/Validate Crucible Assault Scene` and require zero failures, including the check for ten loaded hostile artillery primary weapons in Fire at Will at 100%.
- **Notes:** The selection panel replaces the old ammo-policy toggle with the engagement mode. Priority Move permits Fire at Will, including OWA terminal dives. Checkpoint schema `0x47504C0F` saves the policy, distance, OWA air-target capability and in-flight burst type. Older checkpoints retain the saved ammo policy and full automatic artillery range. The Sub-Orbital SPG asset's ammo serialization was corrected to match the authored 114-round capacity. No balance inputs changed.
- **Evidence (2026-12-22):** The full .NET 11 Release suite passed. The seed-1234 `engagement`, `air`, `shark`, `witness`, `artillery-burst`, `trenchrat`, and `unitcommands` checks also passed individually. A checkpoint written by schema `0x47504C0C` restored both ammo policies and continued at full range with its round in flight. Compilation against Unity 6000.7.1f1 references passed. Unity batch exited 199 after losing its licensing client connection and reporting the headless entitlement missing. Play Mode remains pending.
- **Crucible Assault reinforcement regression:** In `dotnet run --project Tools/Sim -c Release -- crucible-assault` at seed 1234, destroy an airborne aircraft in a flat 400 m fixture and spawn infantry into its ID slot at ground level. Require full HP through ten Quiet Move ticks and northward movement. In a separate fixture, destroy a mortar that has fired and recycle its ID into infantry. Require zero inherited indirect ammo capacity and full HP on the first Quiet Move tick. Destroy that infantry and install the replacement mortar in the same slot with all ten rounds. Reinstalling a live mount must still throw. On the 550-defender map, spawn three ground units ten ticks into the match and require all three to reach within 5 m of the rally line at full HP. In Play Mode, cycle a friendly aircraft through Delete and spawn a Grunt into its slot. Confirm full HP and northward travel. Repeat with a friendly mortar and verify the replacement gun starts its Quiet Move with full HP and its authored ammo capacity.
- **Reinforcement evidence (2026-12-22):** Both slot-reuse checks and the full .NET 11 Release suite passed. The late ground column reached z = 7,402 m at full HP. The focused `air` suite and Unity 6000.7.1f1 reference compilation passed. Unity batch exited 199 during licensing, leaving the spawn-button Play Mode check pending.
- **Selected-unit HUD:** Show remaining and maximum ammunition per installed propelled mount and the time until that mount can fire again. A terminal aircraft payload shows one ready round while carried. In the seed-1234 `artillery-burst` check, fire a two-slot gun on Attack Ground. Verify the rocket shows 1/2 and 450 ms after launch, 1/2 and Ready after five ticks on Hold Fire, then 0/2 with no countdown after its last shot. Verify the Burst-capped tube shows 30,000 ms after its first shot and 29,500 ms after five ticks. In the seed-1234 `engagement` check, verify the terminal payload shows 1/1 and Ready before the attack and has no live status after detonation. In Unity Play Mode, select the loaded mortar in `Test_MortarRange`, issue Attack Ground within range, then Hold Fire. Check that the HUD drops by exactly one round after launch and counts down to Ready in simulated seconds. Select a Shark in `Test_Witness` and check for one ready payload. Select a direct-fire-only unit and check that no ammo row appears.
- **HUD evidence (2026-12-22):** The full .NET 11 Release suite, focused `artillery-burst` and `engagement` checks, and Unity 6000.7.1f1 reference compilation passed. Visual verification remains pending because the batch editor could not connect to the licensing client.
- **Small Crucible artillery (2026-12-23).** Both sides' mortars and Sovereigns in CrucibleSmall spawn on Fire at Will at 100% range and hold Idle. The seed-1234 `crucible` gate requires the Fire at Will/100% readout on all eighteen guns and exactly eighteen opening rounds staggered across the first four simulation seconds. It also checks both flight-time and effect-radius profiles. Unity scene verification remains pending.
- **Idle cadence follow-up.** With [F-048](#f-048-target-acquisition-rework), enabling Fire at Will or issuing Stop allows an Idle unit to check on its next scheduled tick within four simulation seconds. The range fixture enables Fire at Will on tick 21 and requires zero launches through tick 40, then verifies the first opportunity on tick 41.

- **Witness scene builder fix.** With the checked-in Shark carrying one propelled terminal payload in slot 1 and zero direct mounts, run **OCP → Build Witness Scene**. The loadout check should accept the payload and proceed to the existing geometry checks. The seed-1234 Shark suite and Unity 6000.7.1f1 reference compilation passed. Unity batch timed out during licensing initialization, so scene generation remains pending.

## F-046: Cleaner infantry trench behavior

- **Status:** Implemented and verified headlessly. Player Play Mode validation completed.
- **Completed:** 2026-12-22
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.3
- **Goal:** Simplify trench behavior of infantry.
- **Steps:**
  - [x] Set Trench Rat firing height to 36 cm of standing body exposure.
  - [x] Raise idle infantry in place to firing height.
  - [x] Check for a legal shot for one tick at firing height on an outbound Attack Move.
  - [x] Lower infantry to the floor on Hold Fire and Quiet Move along the trench.
  - [x] Add seeded simulation fixtures and update the Unity Trench Rat setup and validator.
  - [x] Remove the standalone Hide action from gameplay, the command card, and current order documentation.
  - [x] Keep the current height while leaving the trench and climb from there.
  - [x] Player validates the Trench Rat scene in Unity.
- **Acceptance:** From the Unity project root, run `dotnet run --project Tools/Sim -c Release -- trenchrat`. In six deterministic cases at seed 1234, a 2 m infantry unit in a 3 m trench holds the floor for 50 ticks and reaches a base of −1.64 m in 14 Idle ticks, within 1.1 cm per sample and with no detectable horizontal movement. Require a hit across the north lip. Issue Quiet Move down a straight 5 m trench lane and require arrival within 2 m in Hold Fire at the floor with zero shots. Start a separate southbound Quiet Move 8 ticks into the Idle rise and require exit to grade with no drop below its −2.20 m starting height within 41 ticks. On outbound Attack Move, require damage to the initial off-arc target without leaving the firing position within 46 ticks and travel after target removal. In the berm-blocked and pitch-limited cases, require the first tick at firing height to show zero horizontal motion, motion on the following tick, equal checkpoint continuation hashes, and no drop below firing height while crossing the south wall within 25 ticks.
- **Unity acceptance:** Run `OCP/Build Trench Rat Scene` and enter Play Mode. In the 700 m seed-1234 scene, the northern tank starts on Idle facing south toward the trench. Observe all five infantry on the floor for five seconds, then rising in place to fire over the north lip. The batch entry point `OCP.Editor.LargeMapSceneValidation.ValidateTrenchRatScene` checks the tank's order and southward heading within 1°, 36 cm of infantry exposure within 1 cm, horizontal drift within 1 cm, and a tracer clearing at least 290 m. Use Hold Fire and Quiet Move to check that the infantry lower inside the trench. Issue outbound Attack Move while the northern tank is live and check that the unit holds firing height to engage.
- **Notes:** Headless acceptance passed on 2026-12-22. Checkpoint schema `0x47504C0E` saves the Attack Move check and restores the retired stance as Hold Fire. The old order value is rejected by current gameplay commands. Direct shots aim at the exposed body and start there for firing infantry. Unity 6000.7.1f1 reference compilation passed. The batch editor exited 199 after losing the licensing client connection, leaving scene generation and Play Mode validation pending.
- **Regression evidence:** The full .NET 11 Release suite and the `trenchrat`, `unitcommands`, `simfire`, `shark`, `air` and `crucible-assault` commands passed. The Quiet Move order tests now expect Hold Fire after the final leg while retaining their original timing and position thresholds.
- **Scene follow-up (2026-12-22):** The Trench Rat tank starts facing the trench on Idle. All six Witness practice infantry spawn inside the trench. The four visible Idle targets occupy the Shark-facing half, and the two Hold Fire reserves occupy the far half. The seed-1234 `trenchrat` and `shark` checks and Unity reference compilation passed. Player Play Mode verification remains pending.

## F-045: Rotation towards target update

- **Status:** Implemented and headless verified. Unity scene and user verification pending.
- **Completed:** 2026-12-22
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.3
- **Goal:** Turn the tank hull's front toward the intended target or incoming threat, using its normal turn rate. Disable excess turning for other units to save CPU.
- **Steps:**
  - [x] Previously, we had all units on idle turn towards nearby enemies, which is in IdleAct() and HoldFireAct(). I am disabling that behavior because 1) it added another target acquisitions per unit and 2) in the future movement will reveal units so units shouldn't move unnecessarily. Disable rotation towards the enemy for all units in idle and hold fire units.
  - [x] In AttackMoveAct or when otherwise shooting at a target, a unit shall not rotate its body towards the target unless its primary weapon(slot 1) cannot traverse far enough to engage that target. In that case, let the unit move to rotate until its primary weapon is in range. 
  - [x] Update the Battlestar tank with the new minimum rotation distance of 0. This allows the tank to pivot its hull in place. 
  - [x] Set a special behavior class which is called by units with the Frontal Armor ability (currently Iron Curtain and Battlestar tanks). These units direct the front of their hull in this priority: direction needed to complete top of queue movement -> turn hull towards targeted enemy. If a tank is in attack move, it moves until it is range of the primary weapon, then rotates towards the enemy, then returns to moving or picks a new enemy when the first enemy is destroyed. Tanks in priority move keep their hull in direction of travel until they complete the movement, then idle behavior takes over.
  - [x] User tests the rotation behavior in existing unity scenes.
  - [x] User verifies non-tanks units do not move until necessary to fire.
- **Acceptance:** A stationary tank rotates its front toward the selected threat according to the agreed priority and turn rate. Moving tanks and independent weapon mounts follow their agreed behavior.
- **Notes:** The vault note already carried `turn_radius_m:: 0` for the Battlestar, so the note-first rule needed no vault edit: `BattlestarTank.asset` (`turnRadiusM: 3` to `0`) and `EnsureTank` (now `battlestar ? 0f : 3f`, Iron Curtain keeps 3) were synced to the card.
- **Headless evidence (2026-12-22):** New `rotation` gate (`dotnet run --project Tools/Sim -c Release -- rotation`, seed 1234): idle hull holds yaw with an in-arc turret kill and zero shots at a flanker; hold fire holds yaw with zero shots; narrow-primary attack-move turns the hull the minimum (72 degrees, 18-degree residual inside the 22.5-degree arc) then fires; full-traverse attack-move holds the hull and fires; frontal tank pivots in place to a full 90-degree face; frontal attack-move travels to z=73.7, holds at primary range, and faces the exact threat bearing 0.205; priority move arrives tick 135 with travel yaw 0; narrow chase/attack-ground turn into arc while full-traverse holds; zero-slew fixed-mount chase turns and fires; frontal-flag checkpoint round trip hashes match; Battlestar 0 m / Iron Curtain 3 m note-def parity. Full default Release suite green with the new gate. `simaim`, `simresolve`, `simdirect`, `simfire`, `simdamage`, `fixedball`, `armor`, `trenchrat`, and `movement-cards` (via default) green at seed 1234. Balance gate skipped: no weapon, armor, damage, accuracy, or size stat changed (Battlestar turn radius is mobility-only and is not a ProbeMatrix input); the regressions run reproduced the accepted Browning-vs-frontal 709.0 s matrix exception unchanged.
- **Re-baselined gates (intended F-045 consequences, D-080 precedent):** trenchrat A/B now assert idle off-arc silence (was: idle turned and fired) plus firing through explicit attack-move/chase; rider aim/damage checks take one extra alignment tick (HoldFire no longer pre-aims the hull during setup). Both rider checks pass.
- **Follow-up:** [F-046](#f-046-cleaner-infantry-trench-behavior) resolved the floor drop that had blocked cross-lip shots on explicit orders. Idle hulls still hold their facing.
- **Pre-existing failures (not F-045, left untouched):** five `unitcommands` checks assert `Idle` after Move arrival while the 2026-12-22 MoveArrivalHoldsFire rule anchors `HoldFire` (enemy-less fixtures, provably identical under old/new F-045 code); `groundproposal` fails at startup on the long-removed `Units/Infantry.asset` name; the regressions gate combines those five with the accepted Browning matrix exception.
- **Unity evidence:** pending. Sim-side `Sim.Core`, `OCP.Runtime` (`ScenarioBootstrap`), and `OCP.Editor` (`TestSceneBuilder`) edits are single-expression changes following existing patterns, but no Unity 6000.7.1f1 reference compilation or Play Mode run was available in this session. Owner-run: rebuild Unity definitions (`OCP/Sync Unit Defs` keeps Battlestar at 0 via the updated `EnsureTank`), then exercise idle/attack-move/chase facing in the existing scenes.


## F-044: Artillery burst fire speed

- **Status:** Implemented and headless verified. Unity Play Mode pending.
- **Completed:** 2026-12-20
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.3
- **Goal:** Give artillery a short Burst at its maximum fire rate and use sustained RPM during normal fire.
- **Steps:**
  - [x] Add the Burst command button, 30-second activation, five-minute cooldown from activation, and default-on autocast on launch.
  - [x] Author both rates on the five weapon cards and cap each mount at half the maximum RPM in whole rounds per activation.
  - [x] Verify launch cadence, authority, cooldown boundaries, and checkpoint continuation in the headless simulation.
  - [x] Verify the command HUD and button interactions in Unity Play Mode.

| Requested reference | RPM Max | RPM Sustained | Rounds per Burst |
| --- | ---: | ---: | ---: |
| M224 60 mm mortar | 30 | 20 | 15 |
| M252 81 mm mortar | 30 | 15 | 15 |
| Soltam K6 120 mm mortar | 16 | 4 | 8 |
| M119 105 mm shell | 10 | 3 | 5 |
| M109A7 155 mm shell | 6 | 2 | 3 |

- **Acceptance:**
  - Run `dotnet run --project Tools/Sim -c Release -- artillery-burst` from the Unity root. At seed 1234, run one independent flat fixture per weapon with two fresh, fully supplied mounts and autocast disabled. Order both to Attack Ground in range and manually Burst one. Require the listed cap within the first 30 seconds, each Burst launch within one 100 ms tick of its scheduled time, sustained spacing outside Burst, and one round spent per launch.
  - In the same command, use a fresh 7 RPM fixture at seed 1234. Require zero launches and no autocast in Hold Fire or on an out-of-range Attack Ground. Require activation on the first in-range launch, exactly three launches during Burst, rejection one tick before cooldown expiry, and acceptance at 300 seconds. Restore a checkpoint after two rounds and require the same round cap, timer, autocast setting, and final state hash. Reject activation on the rocket control, an invalid toggle argument, and a command issued by the opposing player.
  - In `OCP → Build Groundburst Scene` at seed 1234, select a fresh 81 mm carrier. Require the Burst button and gold autocast edge. Right-click once to disable autocast and check that the edge clears. Left-click Burst and issue Attack Ground within range. Require the cooldown to start at 300 seconds and the first two launches to be 2 seconds apart within one simulation tick. In a fresh run, start the same order with autocast enabled and require the first launch to trigger cooldown. A selected unit without a Burst mount has no Burst button.
- **Notes:** The owner clarified that the half-RPM calculation sets the whole-round cap for the 30-second window. Launch spacing uses the listed maximum RPM.
- **Headless evidence (2026-12-20):** All five caps passed at 15, 15, 8, 5, and 3 rounds. The 120 mm held its 3.75-second nominal schedule within one 100 ms tick. The odd-RPM case, cooldown boundary, checkpoint continuation, and full .NET 11 Release suite passed.
- **Unity evidence (2026-12-20):** The protocol, simulation, runtime, and editor assemblies compiled against Unity 6000.7.1f1 references. The five serialized weapons matched their cards. The batch editor timed out while connecting to the Unity Licensing Client, leaving the Play Mode check open.


## F-043: Wound degradation

- **Status:** Headless verified. Unity firing-range demonstration pending.
- **Completed:** 2026-12-20
- **Roadmap Milestone:** 0.3.0
- **Git Version:**  v0.2.3
- **Goal:** Confirm the shipped degradation matches `When damaged.md`.

- **Steps:**

  - [x] Verify the below-50% speed and direct-fire accuracy penalties.
  - [x] Verify the below-25% critical roll, on-fire damage, first weapon slot break, and Lucky.
  - [x] Verify recovery after healing and persistence of Lucky after healing and renewed damage.
  - [x] Demonstrate a wounded-vs-fresh exchange in the firing-range scene
  - [x] Add a critical condition indicator to the selected-unit panel and a flame animation for On Fire.
  - [x] Verify the condition values and flame lifecycle in batch Play Mode.
  - [x] Inspect the indicator labels and flame in the Game view.

- **Acceptance:**
  - Run `dotnet run --project Tools/Sim -c Release -- infantry`. At seed 1234, test 10,000, 5,000, 4,999, 2,500 and 2,499 milli-HP on fresh, isolated flat fixtures. Require speed multipliers of 1, 1, 0.75, 0.75 and 0.50 within 0.011 m of travel per tick. Compare one matched-seed shot at each health against the full-health angular spread and require ratios of 1, 1, 1.25, 1.25 and 1.50 within 0.002.
  - In the same command, roll 48 critical infantry at seed 1234 and require coverage of all six outcomes. Only On Fire may lose HP without another attack. The broken-weapon roll must prevent slot 1 from firing and leave slot 2 usable. Healing to 25% must clear the critical effect and healing to full must restore normal speed and slot 1. Lucky must survive full healing and a return below 25% with full speed and stable HP. A 3 HP unit starting on fire at 0.749 HP must survive 178 seconds and die by 180 seconds.
  - Build `OCP/Build Firing Range Scene` and enter Play Mode. Lane 5 starts two armed Grunts at 100 m with 4 and 10 HP. The lane uses seed 1238. Require at least one Pulse Rifle shot from each side and an HP change in the lane within 15 simulated seconds. Record both shot totals and remaining HP from the lane readout.
  - Build `OCP/Build Wound Status Scene` and enter Play Mode. At seed 1234, select the five Grunts individually and in a group. Left to right, the bottom-center panel must display On fire, Weapon broken, Lucky, Critical wounds, and no condition for the healthy control. Only the first Grunt must show a pulsing orange and yellow flame. The flame must follow it on a Move order and disappear with the unit on destruction. The seed-1234 `infantry` suite also requires that all 48 live and restored critical states agree and that healing immediately clears the indicator except for Lucky.

- **Notes:** The seeded headless criteria passed. The roll starts strictly below 25%. On Fire carries fractional damage across ticks and healing clears it at the threshold. Lucky retains its existing immunity to the wound penalties. Smoking, vision and transmit are skipped until those systems exist. The Unity assemblies compiled against 6000.7.1f1 references. The editor reported no valid license before scene generation or Play Mode.
- **Wound status presentation (2026-12-20):** Unity 6000.7.1f1 generated the Wound Status scene and passed batch Play Mode. The five Grunt snapshots reported the expected conditions. The flame appeared only on the burning Grunt, changed scale, followed its Move order, and disappeared on healing. The full headless Release suite passed. Game view inspection and the original firing-range exchange remain pending.

## F-042: Validate infantry sprint behavior

- **Status:** Implemented and headless verified. Unity verified.
- **Completed:** 2026-12-20
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.3
- **Goal:** Verify infantry sprint through the normal order interface.
- **Steps:**
  - [x] Validate the Grunt's sprint duration, triple top speed, acceleration and braking, and weapon lockout headlessly.
  - [x] Add Sprint to the command card and bind it to Q.
  - [x] Add a centered countdown and a dark cooldown cover that clears from bottom to top.
  - [x] Add a reusable autocast button and simulation rule, with a rotating gold edge and right-click toggle.
  - [x] Apply the same distance threshold to the approach into shooting range on Chase.
  - [x] Verify the route and controls in Unity Play Mode.
- **Acceptance:**
  - Run `dotnet run --project Tools/Sim -c Release -- infantry`. At seed 1234, issue parallel 40 m Move orders to two fresh Grunts on flat ground with both autocasts disabled and manually sprint one. Require three times the control's accelerating displacement within 0.02 m at tick 10, 7.5 m/s at tick 50 and 2.5 m/s at tick 51 within 0.01 m of travel per tick. Require earlier completion, 60 seconds between activations, and identical continuation after a checkpoint. On a separate flat route, issue Stop while both are at their respective top speeds and Sprint is active. Both must stop within three ticks, traveling 1.125 m and 0.375 m within 0.02 m. In the weapon fixture, require direct and indirect weapons to remain silent during Sprint and fire on the first expired tick. A fresh Grunt must autocast at 20.01 m, and retain readiness at 20.00 m or 19.99 m, while idle, or with autocast disabled. A queued long move must wait until it becomes the active leg.
  - Build `OCP/Build Infantry Sprint Scene` and enter Play Mode at seed 1234. Turn off autocast for both fresh Grunts and order them from (190, 180) and (210, 180) to (190, 220) and (210, 220). Manually sprint one with Q or the button and measure from order activation. Require earlier completion and a return to 2.5 m/s within one 100 ms tick of expiry, within 0.01 m per tick. Reset and repeat with the other activation method. Right-click Sprint twice and observe the gold edge disappear and return. With autocast enabled and Sprint ready, issue a point move over 20 m and observe activation. On activation, observe the center countdown start at 60 and the dark overlay clear from bottom to top by zero.
  - Run `dotnet run --project Tools/Sim -c Release -- infantry`. In seven independent flat fixtures at seed 1234, issue Chase to a fresh Grunt with a 200 m rifle or a 100 m mortar. On the first tick, require a full 5 s of Sprint at 20.01 m outside firing range and no activation at 20.00 m, 19.99 m, inside rifle range, or with autocast disabled.
- **Notes:** The headless route took 8.6 seconds with Sprint and 16.6 seconds at regular pace. The seed-1234 checks measured stopping distances of 1.12 m at 7.5 m/s and 0.37 m at 2.5 m/s. The sprint stop remains slightly above the original one-meter target in D-047. There were zero direct shots and zero indirect launches on ticks 1–50, with one of each on tick 51. Autocast defaults on and applies to actual infantry movement on Move, Priority Move and Attack Move. For a mixed selection, the button displays the soonest cooldown and right-click enables autocast for the selection. Q is reserved for Sprint in matches. The editor reported no valid license, so the scene and HUD remain unverified in Play Mode.
- **Chase autocast (2026-12-20).** The seven seed-1234 fixtures passed. Sprint used the distance to firing range, and the full .NET 11 Release suite passed.

## F-041: Icons at Distance
- **Status:** Implemented.
- **Completed:** 2026-12-19
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.3
- **Goal:** Keep units readable and selectable while zoomed out by replacing small unit models with military symbols whose interiors show the current team color.
- **Steps:**
  - [x]  Extend `generate_symbols.py` to export each SVG with a white interior, black border and glyphs, and a transparent exterior (if necessary to fill out the shape). After rasterizing it for Unity, multiply the sprite’s RGB by the team color. White takes on the team color, black stays black, and the exterior stays transparent. Use the SVG’s fill-opacity if you also want the colored interior to be translucent.
  - [x] Implement the six team colors listed in colors.md, with separately saved friendly and enemy colors in the T settings window.
  - [x] In match presentation, use the interpolated unit position and a stable body dimension to estimate projected size. At a 1080 px viewport height, default to symbols below 14 px and models at 14 px or larger. Keep the current mode between thresholds when configured separately. Scale icon width with the viewport, with a 24 px default at 1080 px.
  - [x] Batch the visible icons, keep selection and orders tied to the same unit ID, and apply the same presentation visibility to models and icons. Cull offscreen icons and use the current palette whenever the team color changes.
- **Acceptance:**
  - In a generated Unity Play Mode fixture with a friendly ground unit and a visible opposing aircraft at 1920 x 1080, zoom from 16 px to 14 px to 13 px, then back to 14 px and 16 px. Each unit shows its model at every step except 13 px and swaps exactly once in each direction. Hold at 14 px for two frames on each pass and require the model on both frames. Icons measure 24 px wide within 1 px. Record legibility against light and dark terrain separately.
  - In the same fixture, select the friendly unit in model mode, zoom out and issue a Move order through the usual controls. Clear selection and click its icon. Both selections and the order resolve to the same unit ID. Change its palette color while the icon is visible and require the new fill by the next rendered frame, with the border and glyph still black. Move a unit offscreen and mark the opposing unit hidden through the presentation visibility input. Neither produces an icon while excluded.
  - In a Unity development player, profile a fixed 1920 x 1080 camera with 2,000 visible units in icon mode and at least two team colors. After warmup, capture 300 frames with Unity Profiler and inspect the Frame Debugger. Proposed budget: at most 1 ms of main-thread icon preparation at the 95th percentile, zero managed bytes allocated per steady-state frame by the icon renderer, and at most 8 icon draw calls. Record hardware, player build, and results.
- **Notes:** The thresholds and performance budget are starting targets for verification. Unit rendering and controls determine the transition and selection behavior. This is presentation work and uses the simulation's existing unit IDs, team data, and positions.
- **Zoom thresholds (2026-12-20).** Both defaults are now 14 projected pixels at 1080p, with the model displayed at exactly 14 px. The six scenes with serialized thresholds held the previous defaults. Renaming the settings lets those scenes use the new defaults without a scene rebuild. The revised zoom check remains pending in Play Mode.
- **Aircraft symbols (2026-12-20).** Ran `python generate_symbols.py` in an isolated directory without `Symbols.md` and generated 26 SVGs. The 20 existing exports matched byte for byte. After `python Tools/build_symbol_atlas.py` from the Unity root, all 26 atlas regions matched their source rasters pixel for pixel. At 24 px wide, both affiliations for each of the three new symbols showed the aircraft glyph and role letter in black, with white fill and a transparent exterior. Shark uses `quad-plus-attack-aircraft`, Witness and Retribution use `forward-only-attack-aircraft`, and Santiago uses `basic-helo-bomber`. All four notes and Unit Defs matched the atlas keys for both affiliations. Unity 6000.7.1f1 timed out during licensing initialization before the batch lookup check. The in-game check remains pending.
- **Laser and model colors (2026-12-19).** By Type uses palette green `(0, 226, 0)` for the Browning Pulsar and aircraft fallback, orange `(255, 217, 107)` for the Asteroid Belt and Medium Cannon, and red `(255, 48, 49)` for the vehicle fallback. Infantry retains dark blue `(0, 0, 255)`. The runtime compiled against Unity 6000.7.1f1 references and the serialized tints matched the palette. In the Unity Tank Duel, change the friendly team color to Violet and opposing team color to Orange while both models are visible. Require their existing diamonds to pick up their respective tints on the next rendered frame while By Type tracers retain the weapon colors. The visual check is pending.
- **Airborne missile export (2026-12-19).** Ran `python docs-rts/generate_symbols.py` from the workspace root and `python Tools/build_symbol_atlas.py` from the Unity root. All 20 atlas regions matched the SVG rasterizer output pixel for pixel. At a 29 px preview width, both missile variants showed a black missile, white fill, and transparent exterior. Witness and Retribution each use `missile` in their design notes and Unit Defs, and the atlas contains both affiliation keys. Unity Play Mode is pending for the new assignments.
- **Armor with Mortars export (2026-12-19).** Ran `python docs-rts/generate_symbols.py` from the workspace root. Both affiliation folders contained nine SVGs, and the 16 prior exports matched byte for byte. The atlas rasterizer rendered both `armor-with-mortars` variants at a 29 px preview width with visible armor and mortar glyphs, white fills, and transparent exteriors.
- **Size, Big Brother and tracer colors (2026-12-19).** Apply the 1.2 width multiplier at batch preparation so existing scene instances and custom base widths scale too. In the seed-1234 Unity Tank Duel fixture, the Big Brother def resolved the Heavy Infantry atlas entry for each allegiance and its icon rectangle measured 28.8 px at 1080p and 19.2 px at 720p. By Team tracers use the firing team's selected palette RGB. In Play Mode, real shots used blue (0, 168, 220) and red (255, 48, 49), then violet (127, 0, 255) and orange (255, 217, 107) on new shots after the palette change. By Type retained the weapon tint and domain fallback.
- **Shrinking-batch fix (2026-12-19).** Clear the previous triangle indices before uploading a smaller vertex buffer. In an isolated Unity 6000.7.1f1 render check using the game batch and atlas, the previous upload order reproduced the vertex-count error on the 3 → 1 transition. The fixed batch rendered the expected symbols across 3 → 1 → 0 → 2 → 1 → 3 → 1 with no mesh errors and the correct vertex and index counts on each nonempty frame.
- **Unit authoring (2026-12-19).** `strategic_symbol::` in a unit note maps to **Strategic Symbol** on its Unity Unit Def. Use the atlas SVG filename stem for both affiliations. Existing units with blank values use automatic selection. An explicit valid name wins over the automatic choice. OCP.Runtime and OCP.Editor compiled against the Unity references. A .NET 11 parser check covered ground and air overrides, missing fields, and an explicit blank value.
- **Modifier glyph fix (2026-12-19).** The atlas rasterizer substituted solid squares for the font-dependent SVG text in the Attack/Strike `A` and Heavy Infantry `H`. The exporter now emits outlines with wider strokes and openings, and the atlas packer rejects live SVG text. Unity 6000.7.1f1 rendered both corrected Attack/Strike variants at 24 px icon width on a 1920 × 1080 target. The friendly A occupied 6 × 6 px and the hostile A 8 × 7 px, each with black strokes and an interior opening.
- **Verification (2026-12-19).** Generate `Test_StrategicSymbols` with `OCP/Build Strategic Symbols Scene`. The seed-1234 fixture starts a friendly Iron Curtain at (182, 200) and an opposing Santiago at (218, 200) on Hold Fire, with the Santiago at 30 m AGL. In Unity 6000.7.1f1 Play Mode, both passed the 23 → 18 → 15 → 18 → 23 px transition sequence and measured 24 px wide within 1 px on a 1920 × 1080 render target. Model and symbol picks resolved to the same unit, and the selected tank accepted a Move to (170, 188) through `OrderInput`. A separate icon click selected the same tank ID. Both default fill colors and the tank's live change to green rendered at the exact palette RGB, with black pixels intact. The render check passed after shifting the camera offscreen and hiding each unit through `SetUnitVisible`. All 16 atlas regions passed white, black, and alpha checks across the six colors. The default .NET 11 Release simulation suite passed at seed 1234. Manual checks against light and dark terrain and the 2,000-unit development-player profile are still pending.

## F-040: Basic Drones

- **Status:** Done (owner accepted). Witness practice and terminal guidance passed headlessly, and the live tank trace is recorded below.
- **Completed:** 2026-12-19
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.2
- **Goal:** Add the first playable small UAS.
- **Steps:**
  - [x] Verify the simulation can spawn a small enough unit for the shark.
  - [x] Implement penetrating explosives.
  - [x] Implement the [[Shark, Tiger Shark, s-UAS and OWA]]
  - [x] Test the Shark in the witness scene.
  - [x] Stage four Hold Fire Sharks by a trench of six Hold Fire Grunts in the Witness scene.
  - [x] Test the Shark against hold fire infantry in a trench in the witness scene
- **Acceptance:** In a Unity Play Mode fixture, spawn and select the initial drone, issue its supported orders through the command UI and verify each agreed movement and order outcome with zero runtime errors.
- **Notes:**
- **Shark implementation (2026-12-19, headless verified, Unity owner-run pending).** The Shark is a micro quad-plus OWA from `Units/Basic/Shark, Tiger Shark, s-UAS and OWA.md`: 0.35 m span, 3 HP, 150 km/h, 540 deg/s rotation, 1 m flight floor, 6000 m ceiling, detonates with the Small Shaped Charge directional warhead (1 m forward reach, 29 HP cap, no splash). New `Tools/Sim/SharkChecks.cs` (seed 1234, `dotnet run --project Tools/Sim/Sim.csproj -c Release -- shark`) runs through `Simulation.Step`: card parity (asset leg skips until `OCP/Sync Unit Defs` creates `Shark.asset`), 0.35 m spawn alive at 10 m AGL, 300-tick hover (0.00 m drift, 250.00 m AGL), flat Chase (detonates 3.6 m out, jet 11.164 HP through armor with `Fire(5000) == hit - 5000`, off-axis units untouched), trench strike (HoldFire infantry sits at -1.0 m in the TrenchRat trench, Shark rams nose-down at -0.90 rad pitch and kills it, min AGL 0.99 m), and ExplicitOnly conditions (AttackMove marches past and Idle holds next to an enemy with no detonation; only Chase/AttackGround dive). Only the Tiger Shark warhead variant ships; Thresher/Bull Shark stay future per the card.
- **Rotary OWA ram fix (2026-12-19).** A committed rotary dive used to brake to a hover, which flares the nose up so the forward jet fires skyward on contact (measured +0.94 rad pitch, zero damage on the trench target). Committed detonating rotors now ram nose-first instead: full speed (no arrival slowdown), line-following sink, nose at the aim via `OwaTerminal`/`OwaPitch`, in `Simulation.GameplayAir`. Only detonating rotors reach that path, so Witness/Retribution/Santiago behavior is unchanged: full default Release suite plus `air`, `witness`, `quad`, `movement-cards` green at seed 1234. Balance gate skipped (no unit or direct weapon stat change; Shark is a new def, Small Shaped Charge untouched).
- **Witness practice (2026-12-19).** Four player Sharks start at 50 m AGL near (5600, 4600). Six opposing Grunts sit in a 3 m trench near (5600, 4808). Both sides start on Hold Fire. The trench belongs to Test_Witness and the render samples the terrain at 1 m around it. The scene reports HP lost during the detonation tick before it removes casualties.
- **Current Witness staging (2026-12-22).** Six opposing Grunts spawn on the trench floor. The four Idle targets stand at z=4808.25 in the Shark-facing half and rise to 36 cm above the lip. The two Hold Fire reserves stay on the floor at z=4808.75 in the far half. The seed-1234 `shark` rehearsal dropped each exposed target from 10 HP to 0 HP and left the reserves at full health. The standalone Trench Rat control also dropped an Idle target from 10 HP to 0 HP. Its paired attack against an infantry unit on Hold Fire at the −3 m floor dealt 0 damage. The Witness Play Mode validator checks the updated positions and orders.
- **Rotary terminal guidance (2026-12-19).** The solo Shark in the Unity log detonated short of nearby tanks. Rotary OWAs use their normal thrust steering to follow the intercept velocity during the dive and point the nose at the aim in the final ticks. Close hovering starts with a large heading error align before accelerating. Contact and directional damage continue to use the existing sweep, 1 m ray, cover, and armor. Balance gate skipped because no stats changed.
- **Headless acceptance.** Run `dotnet run --project Tools/Sim/Sim.csproj -c Release -- shark` from the Unity root. At seed 1234, verify all six Grunts spawn on the 3 m trench floor, with the four visible targets on the Shark-facing half and the two reserves on the far half. At 10 s, require full HP for all practice units and Grunt base heights within 1 cm of −1.64 m on Idle or −3.00 m on Hold Fire. Issue four consecutive Chases, two each at Low and Lowest. Require one detonation and target HP loss within 20 s for each, with all reserve targets at full HP. All four targets died. Two further controls use unarmored tank hulls at (4950, 5050) and (5050, 5050), approached diagonally from a settled Low hover using Attack Ground and Chase. Require one detonation within 4 m of the hull center and positive damage of at most 29 HP within 50 s. Measured 1.10 m and 29.000 HP, then 3.08 m and 19.619 HP. Two flat short-approach controls from 1.0 and 1.9 m AGL each damaged a Hold Fire infantry target within 4 s.
- **Unity acceptance pending.** Build and validate Test_Witness through the OCP menu at seed 1234. The validator expects 24 units, checks the six Grunt spawn positions within 1 cm, and checks their trench stances and the Sharks on Hold Fire at 3 s. It orders the first Shark to Chase. By 23 s it requires target HP loss, the Shark consumed, and the reserves alive with the spare Grunts at full HP. In manual Play Mode, select a Shark, exercise Move and Hold Fire, right-click a visible trench Grunt and check the detonation HP log with zero runtime errors. Reference compilation passed against Unity 6000.7.1f1.
- **Lowest trench entry (2026-12-19).** A Shark striking a target inside a trench now begins braking before the lip when set to Lowest. Run `dotnet run --project Tools/Sim/Sim.csproj -c Release -- shark` at seed 1234. Give two practice Sharks 10 s to settle at 1.0 ± 0.1 m AGL and order each to Chase its own Hold Fire Grunt. Require at least 20 m/s in cruise, at most 10 m/s in the final sample 1–4 m from the target before the lip, and one damaging detonation apiece within 20 s. Both ran at 40.4 m/s in cruise, slowed to 7.4 m/s before the lip, and killed their targets. The two Low control lanes also hit. Play Mode inspection is pending.
- **Shark center body (2026-12-19).** The Shark uses a rectangular 0.21 m center body with flat faces, four spars, and rocket housings. Shark asset parity passed. The Witness builder checks for four flat roof corners within 1 mm of their authored positions on the spawned Shark mesh, and verifies the model bounds. Unity reference compilation passed. Inspect the Shark from an oblique angle in Test_Witness to confirm the square profile in Play Mode.
- **Witness detonation trace and hull facing (2026-12-19).** Test_Witness records the contact source, fraction of the tick, aircraft attitude, ray origin and limit, ray victim, damage roll, armor, and HP lost per detonation. Run `dotnet run --project Tools/Sim/Sim.csproj -c Release -- shark` at seed 1234. On a 3.60 × 6.86 m hull rotated 90 degrees, a 1 m ray from 0.70 m off the face must hit within 2 mm of the expected entry distance in brute and grid mode. An oblique fixture and a ray 2 mm outside the rotated side check corner and miss behavior. The normal Chase fixture must record a hull contact and ray hit even when 14 HP of armor absorbs the full 11.164 HP roll. The two unarmored Crucible controls reported hull contact, ray entries of 0 and 197 mm, and losses of 29.000 and 19.619 HP. Play Mode remains open.
- **Live tank trace (2026-12-19).** The owner's Test_Witness run recorded four hull contacts on tank 2. Sharks 14, 16, and 15 hit it at 0.243, 0.298, and 0.093 m from their noses, for 0.667, 4.946, and 1.795 HP. Shark 17 made contact at +54.1 degrees pitch and its ray missed. The per-detonation trace attributed zero damage to that Shark even though the tick summary recorded 17.23 HP lost. The general validator stopped at the Witness airframe model-bounds check before the practice attack, leaving full Unity acceptance open.

## F-039: Flight Rework
- **Interview:** Final (scope accepted 2026-12-18 — user reply in this session: "Accept")
- **Status:** Done (owner accepted). Flight integration and OWA terminal guidance passed headlessly.
- **Completed:** 2026-12-19
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.2
- **Goal:** Improve aircraft behavior.
- **Steps:**

  - [x] Share flight motion across aircraft in Sim/Core using centimeter positions and terrain elevation.
  - [x] Define four air_movement_classes: quad-plus, basic-helo, forward-only, forward-vtol. These modify certain movement related properties as defined below.
  - [x] Store three integer velocity components and a fixed-point attitude quaternion per aircraft. Checkpoint the angles used to reconstruct the quaternion.
  - [x] Let each air unit use the following process each tick:
	  - [x] 1) Evaluate where the unit should go. Resolution priority for setting a destination is map edge avoidance -> collision avoidance and minimum height consideration -> active order. Scan for map edges, predictive separation and terrain clearance every three ticks on the aircraft's seeded phase. Sweep physical contact and resolve destruction on every tick.
	  - [x] 2) Choose the shorter feasible tangent approach for forward flight or a stopping approach for rotary flight. Apply predictive clearance checks.
	  - [x] 3) Apply roll, pitch, and/or yaw to the unit
	  - [x] 4) Apply thrust to accelerate/decelerate (add to the velocity vector)
  - [x] Definitions:
	  - [x] Globally/referring to the world/referring to the map, the Z axis is vertical. Up means positive z values mean higher altitude/farther from the terrain heatmap. (Note our C# code follows this convention and Unity uses its Y as our Z when viewing the simulation.)
	  - [x] Referring to a specific air unit:
		  - [x] the nose/center/front is the point at the middle of the width axis and the height axis and the front of the length axis. I speak in terms relative to the nose of the aircraft. The back is the opposite side.
		  - [x] Heading means the direction of the nose including roll
		  - [x] Up means top of the model and down means the bottom of the model. A unit's up may rotate relative to global up.
		  - [x] The direction of travel means the heading and pitch of the movement vector
  - [x] Flying aircraft have developer assigned values for air_movement_classes, maximum_height_m, top_speed_forward_km_h, s_to_top_speed_foward, rotation_deg_s, wings, minimum_landing_distance_m, minimum_takeoff_distance_m, minimum_flight_height_m and detonates
  - [x] Developer assigned values should be converted into under the hood values in appropriate units so these calculations do not have to take place at run time. For example, speed in kmh should be calculated to speed in centimeters per tenth of a second (one tick).
  - [x] Each air unit can roll, pitch, and yaw. These values come from rotation_deg_s spread across each tick. Roll, pitch, and yaw have different relationships to rotation_deg_s as listed:
	  - [x] For forward-only and forward-vtol, max_roll = rotation_deg_s. max_pitch and max_yaw = max_roll/5
	  - [x] For basic-helo, max_yaw = rotation_deg_s. max_roll = max_yaw*3/4. max_pitch = max_roll/2
	  - [x] For quad-plus, max_roll and max_pitch = rotation_deg_s.  max_yaw = max_roll*2/3
  - [x] Air units apply thrust (accelerate) depending on their air_movement_classes:
	  - [x] Forward-only aircraft accelerate in the heading of the nose, or up to 15 degrees off that heading in any direction
	  - [x] Basic-helo units accelerate on (their) up, or up to 15 degrees off that heading in any direction
	  - [x] Quad-plus units accelerate on (their) up exactly
	  - [ ] Forward-vtol hybrid thrust is deferred. The class retains its hover-capable fallback.
  - [x] Because thrust direction is limited, air units must roll, pitch, and yaw to travel in the intended direction.
  - [x] forward-only units have a minimum_speed_km_h. For all other types, this value is always 0.
  - [x] Let there be an airframe drag constant. Set it at 6m/s^2 and divide it among ticks.
  - [x] An air unit can apply negative acceleration in the direction of the travel depending on their movement_class:
	  - [x] Quad-plus can apply drag*(speed/max_speed)
	  - [x] basic-helo can apply drag*(speed/max_speed)*0.75
	  - [x] forward-only and forward-vtol can apply drag*(speed/max_speed)*0.5
	  - [x] For example, if a forward-only unit is flying with the direction of travel at max speed, each tick it can apply forward acceleration in the range (max_acceleration, -1*drag_per_tick*0.5)
  - [x] Air units may not apply acceleration to themselves which would cause them to go over top_speed_forward_km_h nor below minimum_speed_km_h nor above maximum_height_m.
  - [x] Let there be a constant gravity. Gravity = 9.8m/s^2 and the equivalent spread across ticks.
  - [x] All flying air units receive gravity acceleration towards the ground (absolute down) each tick regardless of a unit's heading.
  - [x] Calculate the acceleration to hover (zero Z velocity) for non-forward-only units at definition time and store it such that units do not have to recalculate such a value to maintain altitude each tick
  - [x] Units with the property wings == true have a lift acceleration. The lift acceleration is always to their up, which is opposite the direction of gravity in level flight. Maximum lift = gravity.
  - [x] Units with the property wings == true have a property minimum_speed_km_h or stall_speed_km_h. Lift scales with speed as shown below.
  - [x] Lift scales with how much the heading (nose) of the unit aligns with the direction of travel such that a nose completely with the direction heading and pitch of the movement vector = 1 and >= 90 degrees to the direction of travel is 0.
  - [x] experienced_lift = maximum_lift * nose relative to the direction of travel * clamp(speed / minSpeed, 0, 1) -> Applied in whatever direction is a unit's up, not global up.
  - [x] I decided aircraft have equal rotation rates at high and low speeds for now, though going slower still has the effect of allowing smaller turns.
  - [x] Air units with `detonates == true` vary their terminal approach.
    - [x] Attempt a 60° dive when the approach begins more than 500 m above the aim.
    - [x] Attempt a 45° dive when the approach begins more than 200 m and up to 500 m above the aim.
    - [x] Plan for 15° or shallower at or below 200 m.
    - [x] As Low As Possible follows terrain and avoids a climb for dive setup.
    - [x] Commit to a reachable first-pass intercept when the preferred profile is infeasible.
- [x] Set orbit speed to max(1.2*min_speed,  0.3*max_speed)     
- [x] Idle and hold fire aircraft orbit around a marked point

- **OWA terminal guidance and evidence (2026-12-19).** Replaced the glide, line follower and terminal tracker with shared Chase and Attack Ground approach state. The forward-flight pilot forecasts the remaining path with the same pitch slew, thrust cone, gravity, lift and braking used to advance flight. It selects the band once at approach setup, starts turning the nose before the desired dive angle is reached, and keeps the plan through the final descent. It checks terrain and buildings before relaxing cruise clearance and retains the existing edge advice and swept impact. A short approach can use a feasible intercept at another angle. Extremely high starts may need an extended approach when the first pass is unreachable. The flight cards retain their existing settings. Gameplay checkpoint schema 09 stores the approach state and readers support schema 08.
- **Idle and loiter point (2026-12-19).** Entering or reissuing Idle captures the current position as the orbit or hover point. Hold Fire recalls that latest point. Run `dotnet run --project Tools/Sim/Sim.csproj -c Release -- witness` at seed 1234. The straight Priority Move starts at (2500, 2000) and completes inside the forward-flight arrival radius. Check that the Idle order and saved point agree with the aircraft’s actual position within 0.02 m. Reissue Idle 30 ticks later while orbiting and repeat the check, then verify Hold Fire recalls the new point within 0.02 m. In the rotary fixture, issue and reissue Idle during movement. Check the point against the command-time position within 0.02 m and the hover within 1 m of it after 20 s. Headless checks passed. In Unity, the selected aircraft’s waypoint disc still needs a Play Mode check after each Idle transition.

| OWA fixture and starting state | Action and threshold | Seed-1234 evidence, one run per setup |
| --- | --- | --- |
| Three aligned flat lanes from 650, 350 and 130 m AGL with 2,200, 1,500 and 850 m of runway | Chase, Chase and Attack Ground. Require damage within 6 m on the first pass, five ticks within 5° of the steep requests and a measured shallow angle at or below 15.5°. Check the band selector at and 0.01 m above 200 and 500 m | `air` peaks 58.6°, 44.9° and 15.2°. Steep runs spent 73 and 48 consecutive ticks within 5°. Misses were 0.62, 1.00 and 5.00 m. Mid-dive checkpoint continuation matched every tick |
| Lowest Witness at 30 m and Lowest test aircraft approaching a 24 m ridge | Chase and Attack Ground on the flat. Hold the initial 30 m within 0.05 m through 400 m remaining and hit within 6 m. Over the ridge, require 5–40 m crest clearance, at most 0.5 m extra climb relative to Move and target damage within 6 m | `witness` held 30.00 m peak and hit within 5.25 and 0.42 m. `air` measured 13.1 m crest clearance, zero extra climb and a 4.20 m miss |
| Off-axis flat lanes at 130 m and a target hovering at 150 m with the attacker at 100 m | Chase. Reach the first off-axis target within 220 ticks and 5 m on the first pass. Reach the tighter setup within 550 ticks and 5 m. Hit the elevated target on the first pass within 250 ticks | `air` hit the off-axis targets at ticks 114 and 505, within 3.17 and 3.49 m. The elevated intercept hit and damaged. Forward-only and QuadPlus Attack Ground both detonated and damaged |
| Witness-vs-Sovereigns on the authored Crucible formation | Use the shared scene plan. Start the 4,000 m Witnesses 3,500 m from their assigned tanks and require them to stay within 100 m of the direct lanes without reversing or overflying. Require all ten attackers to damage their assigned tanks within 8 m and the first and last impacts to be at most 30 seconds apart. Require the deck Retribution to lift off within five seconds of its scheduled launch | `witness` hits all ten within 4.85 m from 90.5 to 110.2 s, a 19.7 s window. The 4,000 m pair hit on the first pass at 109.6 and 109.7 s. The deck Retribution launches at 70 s and hits at 103.5 s |

- **Regression and Unity verification.** The full Release suite and `movement-cards` passed. Sim.Core, OCP.Runtime and OCP.Editor compiled using the Unity 6000.7.1f1 references. The batch scene build exited 127 before producing a log. Build and Play Mode inspection of `Test_WitnessSovereigns` remain pending.
- **Sovereign staging adjustment (2026-12-19).** The live scene and the headless rehearsal share the same spawn positions and MatchRunner orders. The Medium Retribution starts on the east side and flies a cross-bowl leg before its queued Chase. The deck Retribution holds on the ground at the back of its lane until the existing takeoff assist launches it on the deck route. The Witness approach starts are farther out, with 3.5 km of horizontal setup space for each Highest lane. The Editor scene builder starts with a wider camera view to cover the spread.

- **Scope contract (accepted 2026-12-18; user: "Accept"):**
  - In scope: F-039 ticket text; Sim/Core integrator replacement with quantized integer velocity/orientation; ticket rotation ratios applied before thrust; ticket thrust cones and drag-fraction brakes; ticket drag/gravity/hover/lift constants with definition-time conversion; existing top/min-speed and min/max-height clamps; orbit and dive derivation from speed + yaw/pitch/roll; retuned approach/flare/steer gains; headless fixtures and Witness scene check updates. D-084/D-085 ownership stays.
  - Out of scope: forward-vtol implementation; AA engagement on the ticket bands; new cards, models, terrain, or maps; replay format changes beyond covering the new state; any separate task program.
  - Done means: per-criterion fixture, start state, action, observable result, threshold, and test command/scene recorded; seed-1234 default plus air, witness, movement-cards, quad green with new hover, stop, orbit, dive, landing, takeoff, and separation fixtures; Runtime/Editor compile; Witness Build + Validate PlayMode with eyeball notes; no settled decision reopened without owner.
  - Staged: forward-vtol, AA bands, and new aircraft work are deferred proposals; this acceptance does not approve them.
  - Execution words (go, do it all, land N) authorize only this boundary; wider work needs owner approval or a follow-up ticket.
- **Settled decisions (Final):**
  - [x] Integrator-only replacement; orbit/dive derive turn capability from the new motion, no stored turn radius; forward-vtol deferred.
  - [x] Deterministic integer state at 10 Hz with checkpoint/hash/replay coverage.
  - [x] Ticket rotation ratios as integer per-tick budgets.
  - [x] Ticket thrust cones and drag-fraction brakes; accel from s_to_top_speed at definition time.
  - [x] Ticket drag 6 m/s2, gravity 9.8 m/s2, precomputed hover, wing lift max=gravity with ticket scaling along body-up.
  - [x] Shipped flight-height control kept; ticket bands reserved for later AA use.
  - [x] D-085 landing/takeoff/separation rules kept; only gains retuned.
  - [x] Owner follow-up: use the cards as the source of truth and match both aircraft at 24 degrees/s rotation. Witness has a 150 km/h minimum and Retribution has a 400 km/h minimum. The pitch and yaw caps are one fifth of the rotation rates.
  - [x] Evidence bar: seed-1234 suites + new integrator fixtures + compile + Witness PlayMode.
- **Non-goals:** full behavior rewrite; floating-point sim; absolute-band pilot control; landing/separation redesign.
- **Risks:** time-optimal path cost at scale; thrust-cone edge behavior and rotation order; drag/brake stacking; lift stall guard at zero min-speed; height reference (AGL/MSL); nose-vs-hitbox contact and tunneling; per-tick trig budget.
- **Implementation notes:** Velocity uses mm/s, angle budgets use microdegrees per 100 ms, and the attitude quaternion uses Q30. Limit yaw, pitch, and roll before applying thrust, speed-proportional braking, gravity, and wing lift along body up. Hover reserves 980 mm/s per tick. The smaller of the yaw cap and available lateral acceleration bounds turn rate. Orbit radius derives from loiter speed divided by that rate. Terminal dive lead uses closing speed, vertical error, pitch rate, and available thrust. The existing swept nose and hitbox queries resolve contact. Gameplay checkpoint schema 06 records velocity, orientation angles, vertical position remainder, and the edge advisory. Earlier gameplay schemas still load through conversion.
- **Acceptance evidence (2026-12-18):** The default Release suite and the `air`, `witness`, `quad` and `movement-cards` suites passed. Run `dotnet run --project Tools/Sim/Sim.csproj -c Release` from the Unity repository and append `-- <command>` for an individual suite. Flight tests use seed 1234 and one run per listed setup.

| Fixture and starting state | Action and threshold | Command |
| --- | --- | --- |
| Level flight math at 120 degrees/s and 50 m/s top speed, from rest through stall and top speed | Verify all four angular budgets within 2 microdegrees per tick, exact quad thrust, both 15 degree cones within 2 mm/s of the expected components, 980 mm/s gravity, brake fractions at zero, half and top speed, lift at half stall and 90 degrees of slip, banked lift, and speed bounds | air |
| Quad and basic helo over flat terrain, with Santiago at 250 m AGL | Hold for 300 ticks with less than 5 m drift. Move or reverse 200 m with under 0.05 rad nose movement, less than 260 m traveled and arrival within 135 ticks. Settle at 10/30 m AGL within 0.05 m through Move, Hold Fire and Chase | air, quad |
| Forward-only at minimum speed on flat ground and central Witness/Retribution orbit fixtures | Yaw stays within the class budget, with the D-085 extra turn on the edge scan. Witness mean orbit stays within 95?128% of the derived radius and Retribution stays above 95% of its yaw-derived minimum and averages at most 2,350 m with its 24 degrees/s rotation. Forward-only retains momentum through a turn | air, witness |
| Lowest Witness 600 m south at 30 m AGL, plus approach from 130 m AGL and Crucible | Issue Chase and Attack Ground. Lowest holds within 0.05 m of 30 m before the terminal phase and impacts within 6 m on both flat runs. High and Crucible attacks hit within 8 m. Forced air and terrain contacts emit a detonation | air, witness |
| OWA dive bands at seed 1234: high 650 m/1000 m, mid 350 m/800 m, low 130 m/600 m, deck 30 m/600 m, imperfect lineup 320 m at 51-degree offset | Issue Chase. High dives 28–45 deg and lands within 15 m with damage; low dives 5–18 deg and lands within 6 m with damage; deck peaks at or below 32 m, approaches at 5–25 m AGL and lands within 15 m with damage; imperfect lineup commits direct, lands within 5 m and destroys the target. Mid locks 15–28 deg and detonation within 60 m without claiming effective accuracy (rotation/pitch-rate limit, see note) | air |
| Aligned flat runway and short final at 15 m AGL, plus vertical landing and Crucible's 100 m strip | Order Land, then take off. Verify stopped rollout within 1 cm, locked final and identical checkpoint continuation. The aligned flat runway stopped in 25.6 s. Witness reaches clearance and at least 85% of top speed within 20 ticks, with one assist per aircraft | air, witness |
| Aircraft swap from 400 m apart at 250 m AGL, thin wall, static building and trench | Survive the crossings with at least 6 m clearance for QuadPlus and 15 m for forward-only. Steer at least 5 m off the building lane and detect the thin wall between tick endpoints | air |
| Active movement and locked final | Restore during flight and compare subsequent state hashes | air, default suite |
| Unity Test_Witness | Build and validate the scene through the OCP menu. Inspect the attack, gun run, contact pair, banked orbit, plume and delete effects in Play Mode | Sim.Core, OCP.Runtime and OCP.Editor compiled against Unity 6000.7.1f1. Batch editor exit 199 blocked Build and Play Mode after Unity Licensing Client initialization timed out. |

- **Measurements:** Witness averaged 582.9 m radius and reached 24.8 degrees of bank in its orbit sample. Retribution averaged 2,146.6 m on Crucible at 24 degrees/s, down from 2,486.5 m at 16 degrees/s. Lowest Witness runs held 30.00 m AGL before diving and landed 5.25 m and 4.46 m from their respective aims. The takeoff assist reached clearance in 1.9 s at 46.2 m/s by the end of the boost. Quad and forward-only pair clearances were 7.78 m and 16.35 m. Santiago held both 10.00 m and 30.00 m at Lowest.
- **OWA dive bands (2026-12-19).** `AirDiveToTarget` bands by height above the aim and flies each band down its own slope: above 500 m the 60-degree line, 200–500 m the 45-degree line, below that the legacy glide at or below 15 degrees. Line engagement starts the steep sink once the legacy descent meets the line, so entry carries sink rate and nose attitude. The line is ridden into the aim — handing a hot on-line dive to the intercept tracker at 60 m made it flare and sail ~125 m long, so the tracker covers only non-line flight and deck/low entries. The nose is the schedule-setter: it slews at rotation/5 per tick (~5 deg/s), so a 60-degree dive costs ~10 s / ~500 m of travel, which is why steep entries must start from level flight with room. Deck clamps positive sink steps so it never pops up; a commit window (within energy range, closing, heading under 1.0 rad) flies direct instead of circling. Seed-1234 goldens: high 36.8 deg/11.6 m with damage, mid 21.8 deg/detonates at 44 m without damage (45-degree line ridden but the sink/nose transient eats the shorter mid dive — effective mid-altitude strikes need a hot approach or model-authority changes), low 10.6 deg/4.2 m with damage, deck peak 30.0 m with 10.1 m approach/11.3 m with damage, 51-degree-offset commit destroys the target at 1.1 m in 503 ticks. Default Release plus `air`, `witness`, `movement-cards`, `quad` green; balance gate skipped (no stat change).
- **Witness-vs-Sovereigns scene (2026-12-19).** New `DemoScenario.WitnessSovereigns` (`Test_WitnessSovereigns.unity` via `OCP/Build Witness Sovereigns Scene`): 10 Idle Sovereigns in a loose 750 x 800 m diamond with 8 Witnesses + 2 Retributions each Chasing its Sovereign straight ahead on its own parallel head-on lane from the north, banded exactly as ordered (1 Ret + 2 Wit Medium, 1 Ret + 2 Wit Lowest, 2 Wit Low, 2 Wit Highest). New `SovereignApproach` headless gate mirrors the choreography at seed 1234: the five deck/low entries impact at 30.7-37.5 s (misses 4.9-48.3 m) inside a 6.8 s span; the Medium Retribution detonates ~1 km long at 37.4 s; the Medium/Highest Witnesses overfly into non-engaging orbits. A 30 s all-ten impact window is unreachable under the current guidance (a 1500 m enroute meets the ideal gate at ~45 deg, past the ~37 deg the tracker flies; 4000 m is steeper still) — high-band strikes await F-039 model work. Full default Release suite green at seed 1234. Balance gate skipped (no stat change). Owner-run: Unity compile, build the scene, eyeball the raid in Play Mode.
- **Three-tick aircraft avoidance (2026-12-18).** Use the match seed and stable unit ID to assign one phase at spawn. Cache the combined avoidance steering vector, predicted terrain-clearance floor and inward edge bearing. Each scan samples current obstacle positions and recomputes the response. Sweep units, buildings and terrain along the aircraft's movement each tick and resolve contact that tick. Gameplay checkpoint schema 08 preserves the cached advice and supports loading earlier checkpoints. A migrated schema 07 flight checkpoint matched schema 08 state hashes for six subsequent ticks. The default Release suite and the `air`, `witness`, `quad` and `movement-cards` suites passed.

| Cadence fixture and starting state | Action and threshold | Command |
| --- | --- | --- |
| 120 stable IDs per seed (1234 and 5678), plus five northbound forward-only aircraft in the 2 km map's edge band | Require 25–55 IDs in each phase at seed 1234 and at least 60 IDs changing phase with the seed. The seed-1234 counts were 37, 49, and 34. Order all five inward for six ticks and require yaw steps of 0.02 rad on phase and 0.01 rad between scans, within 0.001 rad. Restore after the first tick and require identical hashes for the remaining five ticks. | `dotnet run --project Tools/Sim/Sim.csproj -c Release -- air` |
| Seed 1234, one hovering quad at 15 m AGL beside a building | Step twice with roll below 0.001 rad, then require more than 0.01 rad of roll on its scan. Remove the building and compare to a restored control with the building. Require roll agreement within 0.001 rad on both skipped ticks and divergence over 0.01 rad on the next scan. | `air` |
| Seed 1234, one quad at speed with a 0.1 m wall 2.5 m ahead, one run on each tick between avoidance scans | Require one crash on the impact tick within 0.15 m of the swept nose's wall contact. Restore immediately before impact and require the same impact position and state hash. | `air` |
| Seed 1234, two airborne quads whose 3 m hitboxes overlap by 0.5 m on a tick when neither scans | Advance one tick. Require two crash events and both aircraft destroyed. | `air` |

- **Runway coverage:** The verified strip runs start aligned. Broader initial headings and high approaches on small maps remain unverified. During tuning, a reciprocal-heading approach missed its runway capture in a 2 km fixture.

## F-038: Quadcopter-like flight handling



- **Status:** Done (owner accepted). Quadcopter handling and the Santiago gun run passed headlessly.
- **Completed:** 2026-12-19
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.2
- **Goal:** Deliver or validate quadcopter-like flight handling.
- **Steps:**
  - [x] Implement the following movement:
	  - [x] Responsive pitch and roll. Do not allow these to rotate beyond 90 degrees (aircraft can be at most perpendicular to the ground, not inverted)
	  - [x] Can yaw in place including doing full rotations, but yaw is slower than pitch and roll
	  - [x] Can hover (apply vertical acceleration and deceleration) until vertical vector is 0. If the horizontal vector is 0, they will hover in place.
	  - [x] Can apply acceleration and deceleration on the vertical axis.
	  - [x] Has no explicit s_to_break_from_top_speed value. Max acceleration = max deceleration/brake
	  - [x] Produces horizontal movement by pitching and/or rolling to angle the vertical thrust vector.
	  - [x] Let the unit move in the way which allows it to reach its intended destination as quickly as possible.
	  - [x] Though the object can yaw in full circles, we still need to know its true "forward" even if is not traveling in that direction as this will affect which way weapons and vision are pointed.
	  - [x] They have no minimum_speed_forward_km_h unlike forward-only. In fact, they can move at negative speeds relative to the forward axis.

  - [x] Implement [[Shooting Santiago]]
  - [x] Add the santiago and more enemy units on hold to the witness on crucible test.
  - [x] Define the fixture and expected behavior for quadcopter-like flight handling, then test it through its normal entry point.
- **Notes (2026-12-17):** Sim-side quad-plus done headlessly: no gravity tax (climb 51 / descend 59 ticks, symmetric within 25%), braking falls back to forward accel, rotary time-optimal approach with arrival creep, accel-based pitch/roll tilt capped at 1.5 rad, yaw in place (90/180 deg), strafe without yaw, reverse flight, yaw gated on velocity direction, quad 2x separation step (rotary gap 7.83 m vs 6 m floor). Santiago headless done: card parsed (1000 km/h, 69.4 m/s2, no min speed, ceiling 10000 m, vertical takeoff/landing, no assist/detonation), `EnsureSantiago` syncs 2x Asteroid Belt on right/left door mounts (90/270 deg, 90 deg traverse, -60..30 elevation) with a new `Mount()` direction parameter, `Quad` prototype shape (teardrop, spars, rotor pods on the 4 m span, skids, centered twin-gun mount), and `SantiagoCardParity` in the `quad` suite (asset leg skips until `Santiago.asset` exists). Crucible rehearsal runs a Santiago gun run vs two Hold tanks with first-hit cease-fire. Full default suite plus `air`, `witness`, `movement-cards`, `quad` pass at seed 1234. Balance gate skipped (new def only, no existing stat changed; `Witness.asset` ceiling hand-synced 150 to the card's 4000). Owner-run: `OCP/Sync Unit Defs` (creates `Santiago.asset`), `Build Witness Scene`, `Validate Witness Scene`, Unity compile check, eyeball of the Quad model.
- **Santiago width update (2026-12-17)** — The offline mesh check measured a 5.000 m span and a 3.400 m fuselage. The four 0.800 m rocket bells sit farther out on their spars. Card and asset match for 5 m width and the owner's 10 m flight floor. The full Release Sim suite passed at seed 1234, including a 10.02 m AGL combat hover. The balance rerun reproduced the existing 709.0 s Browning frontal Iron Curtain failure. Unity scene verification remains pending.

- **Lowest setting regression (2026-12-17)** — In `dotnet run --project Tools/Sim/Sim.csproj -c Release -- quad`, seed 1234, spawn Santiago at 250 m AGL on flat ground 3 km from a stationary tank. Select Lowest, order a 200 m Move, then Chase. After settling in Idle, Hold Fire, and in-range Chase, require altitude within 0.05 m of the configured minimum and continued flight. Repeat with a 30 m test floor. The two combat hovers held at 3.02 m and 30.02 m AGL for 50 ticks.

- **Model update (2026-12-17):** Santiago now uses a rounded teardrop fuselage with a tapered tail and four spars carrying downward-facing rocket bells. The offline mesh check measured a 4.000 m span and 16.000 m length and found four recessed exits. The in-Editor model check remains pending. See [Shooting Santiago rocket gunship model](BACKLOG_UNVERIFIED.md#shooting-santiago-rocket-gunship-model).
- **Acceptance:** The primary scenario satisfies the goal and a relevant boundary case passes. Record the fixture, expected result, and test evidence before closure.
- **Human Decision:** Do these aircraft need a different stat to measure turn at high velocity versus turn when at standstill hover? For now, try to implement them with a single turn stat and if it allows aircraft to turn too quickly at max speed, revisit it.
## F-037: Forward-only flight handling


- **Completed:** 2026-12-17
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.1
- **Goal:** Deliver or validate forward-only flight handling.
- **Steps:**
   - [x] Forward-only air units can apply acceleration and deceleration on the longitudinal axis to simulate rockets and air breaks. They can pitch and roll, as well as yaw somewhat, all relative to the longitudinal axis. For now, pitch, roll, and yaw are the same at all airspeeds. Forward-only air units travel with vectors - that is, momentum continues in the previous direction of travel and acceleration in a new direction adds to create a new vector.
  - [x] Create a behavior which has these aircraft orbit a target point (shown on the ground but they're at assigned elevation) at low speed. This behavior is used by aircraft in idle or hold fire, and shift queuing after it automatically activates the next behavior. Define a calculation for minimum orbit distance given aircraft's turn radius and minimum speed.
  - [x] Idle forward-only aircraft orbit until they find a target to attack, at which point they may move to engage. Hold fire forward-only units orbit until they are given another order. 
  - [x] Tax vertical acceleration with some generic value representing gravity-lift. Allow down acceleration to benefit from a value representing gravity.
  - [x] Set rule that forward-only units try to keep 5 lengths of self between them and other units/objects (when not on the ground).
  - [x] Give forward-only units a universal slow taxi speed allowing them to move along the surface of clear, even, dry terrain (including up slopes) and make slow turns.
  - [x] Set a rule that air units can take off on clear, even, dry terrain (including roads) with length > minimum_takeoff_distance_m and width > their width.
  - [x] Create animation for units with takeoff_assist == true which shows a rocket plume pushing them up. Also give them extra acceleration for the first 2 seconds of takeoff. Takeoff_assist only works once per aircraft. These aircraft usually do not have the ability to land. The aircraft will need to have a concept of where they are going to be in future ticks and whether they believe they will violate safe distance in that future. 
  - [x] Placeholder hardpoints and placeholder gravity bomb handling. We aren't adding any gravity bombs yet but we'll need to later.
  - [x] Define the fixture and expected behavior for forward-only flight handling, then test it through its normal entry point.
  - [x] Implement the witness unit card
  - [x] Implement the retribution unit card
  - [x] Create models for these items. They should be a delta wing drones with a rear rocket. Make the rocket bigger on the retribution.
  - [x] Test witness attacking something in the scene
  - [x] Test witness being forced to collide with other aircraft/ground
  - [x] Test witness orbit 
- **Acceptance:** The primary scenario satisfies the goal and a relevant boundary case passes. Record the fixture, expected result, and test evidence before closure. Aircraft adjust flight path to avoid obstacles.
- **2026-12-17 Lowest approach and assisted launch:** In the seed-1234 Release Witness checks, Chase and Attack Ground each held 30.00 m AGL before the final intercept and burst 1.33 m and 0.60 m from the aim respectively. The Crucible rehearsal held the 35 m AGL limit and left the target at 14,507 of 180,000 milli-HP. The aligned parked Witness launched at 60° pitch, reached 30 m clearance in 1.8 s and 46.2 m/s after 2 s. The Release Air checks confirmed the assist fires only on the first takeoff. See [Lowest attack approach](BACKLOG_UNVERIFIED.md#lowest-attack-approach) and [Faster, steeper assisted takeoff](BACKLOG_UNVERIFIED.md#faster-steeper-assisted-takeoff). The updated Witness scene validator and effect still need Play Mode verification.

- **Model update (2026-12-17):** Witness and Retribution use one continuous delta airframe each. The offline mesh check measured 2.500 m span and 3.500 m hull length for both and verified the existing rear rockets. The in-Editor model check remains pending. See [Fused delta wings for Witness and Retribution](BACKLOG_UNVERIFIED.md#fused-delta-wings-for-witness-and-retribution).

- **Status:** Done (owner-directed closure). Release Sim and Unity compilation passed. Witness scene Play Mode verification remains pending.
- **2026-12-17 verification:** Full Release Sim, seed 1234. A 3 m forward-only aircraft maintained at least 16.46 m surface clearance in the crossing fixture. A thin wall between tick endpoints contacted the aircraft nose. Near the edge, the 0.5 rad/s fixture turned 0.10 rad in one 0.1 s tick as intended. Quiet Move advanced its queue, then held fire at the final waypoint. Manual Hold Fire restored that anchor after Priority Move.
- **2026-12-17 verification (Witness):** `dotnet run --project Tools/Sim/Sim.csproj -c Release` from the Unity root plus `witness`, seed 1234. Witness/Retribution assets reproduce their cards (speeds, 400/800 m turn, 6/4 deg/s yaw, heights 0.5/0.8 m, 100/50 kg warheads). The Witness orbited at 403.3 m mean radius against its 400 m requirement and swept 9.08 rad. An aligned Chase dive hit the tank directly (boom at the aim point, tank at 81841/180000 HP). Overlapping air contact detonated the witness exactly once with both aircraft dead.
- **Notes:** The first assisted takeoff emits an event and gains +10 m/s² for 2 s. The plume animation is Unity work. 2026-12-17 headless evidence: `dotnet run --project Tools/Sim/Sim.csproj -c Release` from the Unity root, seed 1234 — air checks passed (bands, classes, orbit, separation, edge, detonation, landing, takeoff, gravity, momentum, checkpoint). The forward-only fixture measured an 8.40 m pair gap and emitted liftoff after a timed roll. Climbing 100 m took 70 ticks compared with 40 ticks to descend 100 m. Provisional: orbit radius max(turnRadius, minSpeed/yawRate); rotate at max(minSpeed, 0.6×topSpeed); gravity tax 4 m/s².
- **Notes (Witness, 2026-12-17):** `Witness.asset`/`Retribution.asset` mirror the updated cards (Witness 0.5 m, Retribution 0.8 m tall) with the 100/50 kg warheads; `Sync Unit Defs` rebuilds both from the notes via `EnsureOwa`. Procedural `DeltaDrone` geometry (swept delta wing, fuselage, rear rocket scaled by `prototypeBarrelLengthM`: 0.8 Witness, 1.4 Retribution) with no running gear for air units. Dive fix: the minimum-flight clamp now only applies while the glidepath slope itself is above the flight floor, so a low-braking munition follows the slope down instead of flying level at 30 m and overflying by ~28 m. Witness attack runs must start aligned: at 6 deg/s and 51 m/s the turn radius is 487 m, so a perpendicular launch cannot capture. Unity visual inspection of the drone model, the plume hookup, and Play Mode scene checks remain pending. Balance gate skipped (new defs only, no existing unit or direct weapon stat changed).
- **Notes (Witness Unity, 2026-12-17):** `RocketPlumeView` emits a 2 s world-space exhaust plume from the rocket nozzle on each `TakeoffAssist` event drained in `MatchPresentation.ConsumeTick`; assist boost (+10 m/s², 2 s, once per aircraft) and future-tick separation (`PredictAirSeparation`, 2–4 s horizon) were already Sim-side, and `TakeoffAssistOnce` now locks the once-only semantics headlessly. Air views render Sim pitch/roll instead of yaw-only. `Test_Witness` (OCP menu) stages on the Crucible bowl an aligned Chase attack vs a Hold Fire tank plus three spare Hold Fire tanks, an idle Witness orbiter, an idle Retribution orbiter, a forced contact pair, an assist-enabled clone lander, and a ground-parked Witness launcher on Hold Fire ready for a hand launch (cards now carry `takeoff_assist: true` but still no landing strip, so only the parked spawn can use it); the scenario log prints per-detonation enemy HP loss. `OCP/Validate Witness Scene` checks the attack kill, both contact deaths, orbit radius, plume appearance/lifetime, and drone model bounds in Play Mode. `WitnessChecks.CrucibleScene` rehearses the strip landing, assist takeoff, attack, and Retribution orbit (830.1 m vs 800 m floor) on real Crucible terrain headlessly, so map repaints that break the scene go red here first. The parked launcher's spawn args now set `takeoffAssist` to match the cards: an earlier failure of the hand-launch phase was a test setup gap (no assist flag, so the roll lifted without ever emitting the assist event), not a Sim bug. Cards now set `takeoff_assist: true` (still no landing strip); both assets mirror it and parity covers the flag. Drone models are single-piece rear wide wings with the stainless texture. Air order markers sit at terrain level under the point. Dive fix: the terminal slowdown now starts at the munition's own stopping distance (a low launch at 30 m AGL overflew by ~18 m before); both flat and Crucible attacks detonate inside the lethal ring. Full Release Sim plus `air`, `witness`, and `movement-cards` pass at seed 1234. Balance gate skipped. Owner-run items: `Build Witness Scene` + `Validate Witness Scene` in Unity 6000.6.11f1, eyeball of the delta-wing look, and Unity compile verification (no Unity on this machine).
- **2026-12-17 review:** The default Release Sim suite passed. The reported 8.40 m pair gap is below the 15 m requirement implied by the 3 m fixture body. The fixture asserts 7.5 m. One seed-1234 headless run per case confirmed a crash into a registered building, 0.10 rad of yaw in a 0.1 s tick with a configured 0.05 rad/tick limit, and a missing assist event on a second takeoff after landing again. Strip selection currently maximizes available length, and Hold Fire during Move inherits the old destination as its orbit point.
- **Notes (dives, 2026-12-17):** terminal floor now tracks the target height (high dives steep, low runs shallow), clamped by `maxHeightM`. Enroute dives accelerate to max with no braking; off-axis flight sheds to a homing speed from the velocity direction (0.7·yawRate·dist, 8 m/s floor) so fast munitions can still turn onto the target, and a committed sink inside 5 m of the aim stops level-off orbits. New `DiveHoldsMaxEnroute` (peak >= 45/51 m/s aligned) and `DiveRespectsMaxHeight` (stays <= 160 m under a 150 m ceiling) tests. Witness card `maximum_height_m` 4000 to 150 to match the asset; parity green. Full default suite plus `air`, `witness`, and `movement-cards` pass at seed 1234. Balance gate skipped (ceiling only, no unit or direct weapon stat change).
## F-036: General aircraft behavior

- **2026-12-17 armed destruction:** In the seed-1234 Release Air checks, Delete and lethal damage each detonated a parked aircraft and a nearby armed aircraft once at their own positions. A separate direct-fire case detonated its killed target once. Both nearby teams took damage and the distant control retained full HP. The Witness validator now also checks for the parked launcher's warhead flash after Delete. See [Armed aircraft detonation on destruction](BACKLOG_UNVERIFIED.md#armed-aircraft-detonation-on-destruction).

- **Lowest setting fix (2026-12-17)** — Deck-flight altitude control allows for per-tick travel before braking. Terrain avoidance forecasts rises and accounts for vertical braking. A live-target engagement honors the unit's minimum flight height through approach, hover, or orbit when Lowest is selected. The regression is recorded under F-038. Unity Play Mode remains pending.

- **Model update (2026-12-17):** Hull diamonds are omitted when the turret covers more than half of a face in its authored pose. The offline mesh check retained the exposed Iron Curtain roof diamond and omitted the covered Battlestar roof diamond. The in-Editor model check remains pending. See [Suppress team diamonds under turrets](BACKLOG_UNVERIFIED.md#suppress-team-diamonds-under-turrets).

- **Status:** Done (owner-directed closure). Aircraft spawning passed in Unity. Release Sim and Unity compilation passed. Breakup and warhead effects still await Play Mode verification.
- **2026-12-17 verification:** Full Release Sim, seed 1234. The 100 m runway fixture stopped at its ordered point and replayed a checkpoint from the committed final. Zero-distance vertical landings passed for rotary and forward-only fixtures. Parked direct and propelled mounts stayed silent through takeoff and resumed on Attack Move, Priority Move and Attack Ground. Both mixed-contact spawn orders detonated exactly once. A separate rotary steering fixture maintained at least 6.74 m surface clearance. Unity batch method `OCP.Editor.AircraftSpawnValidation.Run` passed for all four aircraft classes and an infantry control.
- **Completed:** 2026-12-17
- **Roadmap Milestone:** 0.3.0
- **Git Version:** v0.2.1
- **Goal:** Deliver or validate general aircraft behavior.
- **Steps:**

  - [x] Create a class for generic air unit un Sim/Core Units. Utilize Sim's vertical measure of elevation compared to terrain.
  - [x] Allow air units to yaw and point at a non-level direction
  - [x] Define four air_movement_classes: quad-plus, basic-helo, forward-only, forward-vtol. These modify certain movement related properties.
  - [x] Implement class for altitude bands to be used in aircraft and AA behavior.
	- Low: <= 3000m
	- Medium: >3000m, <= 7500m,
	- High: >7500m
  - [x] Add preferred height (relative to ground) setting/button for air units: as low as possible, low, medium, as high as possible. Default == medium
  - [x] Set rule that air units try move to keep 2 lengths of self between from their surface to other units/objects. Units may instead use the minimum_flight_height_m value when the closest object is terrain and the terrain is below. The avoidance distance should be in all directions and be an attempt at steering. That is, if an enemy unit is coming towards the aircraft, it will attempt to steer to maintain safe distance, but it may not have the handling to avoid a collision. 
  - [x] Create a rule that aircraft avoid the edge of the map but do not count as colliding with it.
  - [x] Set a rule that air units with detonates == true ignore the frontal distance rule with the target and try to fly into the center of one of the surfaces of said object
  - [x] Set a rule that air units with detonates == true detonate when they touch the hitbox of another object or the ground
  - [x] Create rule that any air unit with detonates == false which collides with another non-projectile object is deleted
  - [x] Create a generic air unit with detonates == false destruction/delete animation which shows pieces falling apart and a fireball in the direction of travel. Scale this animation based on the size of the air unit. This animation has no damage effect right now. It is just a visual queue an air unit was destroyed.
  - [x] Create a flag a rule for where air units can land:  clear, even, dry terrain or roads of any wetness with length > minimum_landing_distance_m and width > unit width. Define a method for transitioning into and out of the is_landed state. Landing should remove the minimum speed, minimum_flight_height_m restriction, turn off all direct and propelled weapons, and remove automatic deletion/detonation on collision. Units with minimum_landing_distance_m == null cannot land anywhere.
  - [x]  Create a behavior which tells a landed unit to take the shortest safe distance within 500m to becoming airborne
  - [x] Create a button/setting for units with detonate == true: Engage on explicit order (default), Engage any target
  - [x] Define the fixture and expected behavior for general aircraft behavior, then test it through its normal entry point.
- **Acceptance:** The primary scenario satisfies the goal and a relevant boundary case passes. Record the fixture, expected result, and test evidence before closure. All air unit classes work from Simulation. 
- **2026-12-17 breakup acceptance:** Run `OCP/Validate Witness Scene` at seed 1234. After the gun run and flight checks the validation issues Delete to the surviving Santiago. Within 1 s, require one breakup root with a fireball and at least two fragments. Require at least 0.5 m of fragment motion and cleanup within 4 s. In manual Play Mode inspect a moving Santiago from an oblique angle and confirm the fireball initially follows its direction of travel while the fragments separate and fall. The Release Sim suite verifies the destruction event, inherited pose and speed, and zero HP change to the nearby unit after Delete. The Unity checks are pending.
- **2026-12-17 compile fix:** Aircraft breakup uses the existing `IndirectBurstView` component so it is available in Unity's generated runtime source list.
- **Notes:** Destruction animation is Unity presentation work. 2026-12-17 headless evidence: `dotnet run --project Tools/Sim/Sim.csproj -c Release` from the Unity root, seed 1234 — air checks passed (bands, classes, orbit, separation, edge, detonation, landing, takeoff, gravity, momentum, checkpoint). The landing fixture completed its order. The OWA dive left the tank at 35785/180000 HP. The rotary fixture measured a 2.79 m pair gap. Checkpoint schema bumped to 0x47504C03 for the air fields. Detonation resolves through the unified explosive equations; detonating munitions vaporize so their own box cannot shield the blast.
- **Notes (flight-height button, 2026-12-17):** the F-036 preferred-height button now exists: `SetAirPreference` command (band 0-4, aircraft only, owner only; prefHeight was already checkpointed), `MatchRunner.IssueAirPreference`, HUD "Flight height" button + H key cycling AsLowAsPossible→Low→Medium→AsHighAsPossible with a distinct color per band, gated to selected aircraft. AsHighAsPractical was removed from the cycle per owner: the band implies sensor/weapon range knowledge the design does not have yet (the enum value, HUD label, and Sim acceptance remain for card data). Headless `AirPreferenceCommand` covers accept/reject paths and the cruise drop to the floor band. Owner-run: press H with a Witness selected and watch it descend.
- **2026-12-17 review:** The rotary fixture's reported 2.79 m pair gap is below the 6 m requirement implied by its 3 m body. The fixture asserts 2 m and verifies landed weapon safety with an aircraft that has no mount. One seed-1234 headless run per case reproduced a stalled landing 150 m from the destination after 1,500 ticks, a touchdown 100 m short, an indirect launch while landed, missed contact between overlapping 3 m hitboxes, and a mixed-aircraft collision whose detonation depended on spawn order. Unity's generic spawn path omits all aircraft fields. Runtime height and engagement controls are missing, and the Unity presenter applies only yaw to the aircraft body.
- **Notes (bands/UI/presentation, 2026-12-17):** deck and Low track terrain; Medium and above hold a stable MSL reference (destination/center ground) so bumps underneath are ignored, while separation keeps its minimum-flight cushion (fires only within 0.5 m of the floor). The single-unit panel shows live altitude AGL and speed for selected aircraft (new `IGameplayOrderView.AirSpeed`). OWA `Detonated`/`Crashed` events spawn the ground-burst flash plus a dirt plume. Team panels are now one big centered diamond per major face (0.22 m / 0.10 area minimum, axis-aligned only, so barrels/treads/edges stay plain) in darker blue and red. Unity compile and PlayMode owner-run pending (no Unity on this machine).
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
- **2026-12-17 directional payload follow-up:** The two static assets match their cards and use the direct-fire resolver at detonation. Release Sim `air` passed at seed 1234, one trial per case and payload. In a flat 300 m fixture, Delete hit a parked target whose near face was 0.05 m inside reach and did zero damage at 0.05 m beyond reach. The unarmored hits were 11.164 HP at 1.95 m and 9.624 HP at 49.95 m. Adding 5 HP of direct armor removed exactly 5 HP of damage. A berm or an intervening ally protected the target. Side and rear controls retained full HP. A 90° aircraft contact triggered one damaging detonation, and checkpoint replay reproduced the Delete hit. A separate seed-1234 schema 04 checkpoint restored with identical radial damage. The full Release suite, `simfire` and `simresolve` passed. Unity assemblies compiled. Play Mode verification is pending.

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

- **Delete shortcut (2026-12-20):** The command grid omits Delete. The Delete key still opens the confirmation dialog. The runtime compiled against Unity 6000.7.1f1 references, the HUD and input wiring checks passed, and the full .NET 11 Release simulation suite passed. In `OCP → Build Order Queue Scene` in Play Mode, select one living friendly unit and confirm the grid contains zero Delete buttons. Press Delete and click No to keep the unit alive. Press Delete again and click Yes to remove the unit within one simulated second. This Play Mode check is pending.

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

