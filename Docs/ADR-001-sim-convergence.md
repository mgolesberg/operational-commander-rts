# ADR-001: Converge all simulation decisions onto Sim.Core (PARTIALLY IMPLEMENTED)

Status: Partial. Live orders, movement, direct fire, and ballistic indirect fire advance in Sim.Core at 10 Hz. Live gameplay checkpoints cover combat and movement state on Sim terrain. Playback uses the same base heightfield and, where configured, the same authored movement paint and speed table. Live presentation reads Sim terrain samples, positions, hitboxes, and HP. The OrdersDriver split is implemented. Scene regeneration, Play Mode validation, and the remaining Phase 4 cleanup are open.

### Implementation update 2026-12-12

D-082 supersedes the historical unbound paths below. All five standalone
PowerShell harnesses use Tools/Sim. UnitCommands, TrenchRat and gameplay
Armor scenarios submit commands to registered worlds. Armor geometry,
BlastProbe, SimResolve and BalanceMatrix sample Sim terrain. The balance
fixture retains reference arithmetic and compares bounded and direct Sim
rays on separate worlds. Its existing 300 s threshold still fails one cell.

MapView, the minimap, camera and GroundPoint consume TerrainSnapshots.
Paint supplies material tags only at the view boundary. Sim supplies
elevation, revision, patches and picking. UnitSnapshot carries team,
current and maximum health, position and transport flags. A view without
a registered world fails on its first LateUpdate. Each firing lane has
its own seeded gameplay world. A killed target leaves the registry and
its lane stops firing. The spawn snapshot retains its maximum health.

## Context

Two simulation paths exist side by side. Sim.Core (fixed 10 Hz tick,
int32-cm positions, seeded RNG, checkpointed state) owns terrain
construction revisions, regional publication, spatial indexing, unit
motion, group orders, and flow fields. The Runtime path owns orders
(`OrderBook`), movement steering (`MoveToward`), firing solutions
(`DirectFire` ballistics, armor, penetration, `ExplosionExposure`,
`IndirectBattery` solver), tracers (`FiredShot`), health, riders, and
criticals. `OrdersDriver` builds Sim-native heightfields for every scenario,
constructs the Runtime path, marches `GroundPoint` for input, and
syncs GameObjects. Unity renders on top of the Runtime path, not
Sim.Core.

D-081 already directs OrderBook movement and steering onto the Sim.Core
model. This proposal extends that direction to its conclusion: every
simulation decision (orders, movement, firing) resolves inside Sim.Core,
and Unity becomes a pure view over Sim snapshots. It supersedes the
dual-path arrangement built under D-080, F-019, and F-022.

## Proposed decision

Adopt Sim.Core as the single authority in four gated phases. Each phase
lands only with its parity gate green on seed 1234 and twin-run hashes
equal; sim-vs-legacy deltas are recorded characterization, not a
transfer gate (twin gate deleted 2026-12-10). `OrdersDriver` shrinks to
input plus view-sync and is then deleted; `CompositeTerrain` is deleted
once Sim.Core terrain is the only store; the OrderQueue scene is rebuilt
on the Sim world last, after the headless path is fully green.

## Interface sketch

Sim.Core already exposes the world boundary the view needs:
`Simulation` constructed with capacity, dimensions, seed, unit types,
and terrain; per-tick `Step` consuming `Sim.Protocol.Command` batches;
`ComputeStateHash` and `FindFirstDifference` for lockstep; snapshot
reads for positions, health, and terrain. The Unity adapter (`Sim.Unity`
per F-018) posts commands and publishes read-only snapshots.

Three additions are required, each a named open question below:

1. Single-unit orders. `GroupMove` exists; `Move`, `AttackMove`,
   `Chase`, `AttackGround`, `HoldFire`, and transport board/unload need
   Sim.Core command equivalents, or `OrderBook` remains permanently as a
   thin translator (rejected: translators preserve the dual path).
2. Firing solutions. Ballistics, armor, penetration, blast sampling,
   and the indirect solver move into Sim.Core behind the existing
   `IShotOcclusion` / `IExplosionTerrain` shapes, operating on Sim
   integer terrain. Per-shot records (`FiredShot` with `weaponId`
   included) become Sim.Core tick output for tracers.
3. Presentation reads. `MapView`, minimap, health bars, selection, and
   `GroundPoint` read Sim snapshots instead of `ITerrainQueries`. The
   read boundary exposes terrain samples and unit snapshots.

## Phases and gates

- Phase 1, movement and steering (D-081 as written). Replace
  `MoveToward` and grounded transition with Sim.Core unit motion.
  Gate: cruise velocities agree within 0.5 m/s on flat and rough
  fixtures; arrival, braking, and separation deltas below are
  recorded characterization (no longer a transfer gate); twin-run
  hashes equal; checkpointed continuation equal.
- Phase 1 evidence (2026-12-09, seed 1234, `Sim.exe phase1`). Flat
  400 m cruise at 10 m/s: OrderBook x=450.00, Sim x=451.50, max
  per-tick gap 1.50 m (first-tick accel ramp plus int/float
  rounding; tracks then run parallel). 50 m arrival: OrderBook tick
  49 stopping at 99.50, Sim tick 130 stopping at 100.50 -- the Sim
  side pays ~79 ticks of field search before moving, and the two
  arrival boxes differ (2 m radius vs 2 m box). Rough cruise:
  OrderBook x=414.05 vs Sim x=451.50, a 37.45 m gap, because
  OrderBook scales speed by terrain while Sim.Core profile speeds
  are constant. Sim arrival schedule is twin-deterministic.
- Phase 1 decisions, recorded 2026-12-09: terrain-scaled speed, 2 m
  radius arrival, cut over despite search latency. Implemented in
  Sim.Core: group steering scales profile speed by the terrain
  factor under the member (blocked ground holds); arrival confirms
  inside a 2 m radius. Re-measured: flat cruise 10.00 vs 10.00 m/s,
  rough cruise 9.10 vs 9.10 m/s (offset is the accepted search
  latency); 50 m arrival unchanged at OrderBook tick 49 vs Sim tick
  130. Braking: OrderBook sheds speed from 1.00 m out, Sim holds
  full speed to the arrival radius and stops (instant stop is a
  known cutover gap; decel curves stay with OrderBook until the
  live path moves). Separation: min pairwise distance 1.82 m
  OrderBook vs 2.12 m Sim, both pairs arrive (tick 101 vs 189, Sim
  later on search latency plus claim waiting). Full Sim suite, all
  six standalone gates, and the Terrain gate stay green with golden
  hashes unchanged. Remaining cutover work (OrdersDriver on Sim.Core
  motion, OrderQueue scene rebuild) needs a Unity session and is
  tracked as the next slice, not started here: no Unity editor is
  installed on this machine (project needs 6000.6.11f1), so the
  scene rebuild cannot be validated here.
- Phase 2, orders. Single-unit and transport orders become Sim.Core
  commands; `OrderBook` deleted. Gate: UnitCommands and TrenchRat
  harnesses run unmodified against Sim.Core and pass; twin-run hashes
  equal across an edit schedule. All gameplay order entry points and
  rules now live in the engine-free Sim.Core assembly. The existing API
  still exposes OrderBook to Unity, and Simulation.Step commands and
  checkpoints still cover the narrower lockstep order model.
  Simulation.Step accepts Hold Fire and Chase. Chase tracks an enemy
  unit by ID, holds at the supplied distance, and ends on target removal.
  Hold Fire clears pending movement. These orders participate in state
  hashes, checkpoint restore, and replay, including alongside another
  unit's Move queue. The Unity bridge mirrors Hold Fire when a Sim world
  is bound. Chase combat and the remaining gameplay order variants
  still use OrderBook.
  Headless Shift-Chase and Shift-Move can now share one sequence in
  Simulation.Step. Move arrival advances to Chase, target removal advances
  Chase to the next leg, and Stop clears the sequence. Mixed queues
  participate in checkpoints, state hashes, and replay. Unity input and
  scenario scripts now submit all order variants through Simulation.Step.
  The live gameplay mode runs the existing OrderBook rules on the same
  fixed tick as the movement backend. Simulation creates and owns the
  gameplay engine, tracker, flow field, and movement type bindings.
  Unity reads through the gameplay view. The gameplay checkpoint
  representation and indirect authority are recorded in the live
  weapons update below.
  Live flow update (2026-12-11). Simulation gameplay movement shares
  four reusable 10 m destination fields with deterministic FIFO eviction.
  Construction invalidates the fields and sampled terrain. A source
  outside a partial flood triggers a rebuild. Diagonal directions
  respect blocked corners. Seed 1234 headless command checks cover two
  concurrent obstacle detours and a construction edit that closes the
  route. Unity Play Mode remains pending.
  Status 2026-12-09: the single-unit
  `DirectMove` command landed headless (same speed rule and 2 m arrival
  radius as group steering, no portal search; checkpointed in its own
  trailing section, schema still 1). `Sim.exe phase1` direct case:
  OrderBook tick 49 vs Sim tick 46 on the 50 m fixture, twin-hash and
  mid-move checkpoint round-trip pass; all suites green with golden
  hashes unchanged. Cutover slice landed the same day: opt-in
  `GameplayUnits.BindSimWorld` runs plain Move orders on the Sim backend
  (Stop/re-target/queue preserved, rest legacy); the `Sim.exe simbacked`
  twin-run gate passed (max divergence 1.50 m, final gaps 1.00 m,
  deterministic) before its deletion on 2026-12-10; backend isolated in
  `UnitOrders.SimBackend.cs` so the standalone gates still verify the
  legacy path. Owner decisions
  2026-12-09: Q1 fixed-point ballistics in Sim.Core, Q2 OrderBook dies
  now (firing stays in Runtime meanwhile), Q3 deletion deferred until
  firing converges. Deletion step landed the same day: Sim-owned Move
  queues (`QueueDirectMove`: append, drive-when-idle, pop-without-
  stopping, cancel clears all, legs checkpointed); the `simbacked` queue
  case passed (max divergence 2.50 m, nonempty-queue round-trip green)
  before the gate's deletion on 2026-12-10.
  The OrderQueue bridge now submits consecutive Move and Priority Move
  legs to Sim.Core and reads back queue progress. Stop cancels Sim
  steering and its pending legs before the next movement step. Mixed
  queues hand off at the first legacy order and resume Sim steering
  on the next supported movement leg. The seed 1234 headless gate
  exercises that handoff, append, and Stop.
  AttackMove, AttackGround, and Board routed 2026-12-10: bound
  backends march AttackMove approaches as Sim direct legs with
  legacy-mirrored hold/resume acquisition, drive AttackGround
  approaches as a single Sim leg with the legacy point-fire trigger,
  and track live hulls for Board approaches; facing, firing, seating,
  and completion stay legacy, and arrival drains legs without
  finishing for AttackGround/Board. Hide (stance), Idle (engage in
  place), and Unload (immediate) need no Sim movement and stay as-is;
  input mappings (right-click rules, U unload) already exist.
  Hide routed 2026-12-10: fixed trench-bottom destination marches as
  Sim direct legs with arrival draining but no finish (Hide persists;
  TrackStance kneels on stillness from either driver). Every UnitOrder
  value now has a Sim path or needs none (Idle: no movement;
  HoldFire: Sim tactical no-op; Unload: immediate). Legacy movement
  code remains for unbound runs; deleting it requires binding every
  standalone harness and re-baselining their exact-tick assertions.
  Validation needs a Unity session (no working compiler or gates in
  the edit shell).
  Chase routed 2026-12-10: bound `GameplayUnits` submit an active
  gameplay Chase as a Sim tactical Chase against the target's mirror
  (hold distance mirrors `ChaseAct`, movement only); facing and firing
  stay legacy, rejected or lost chases fall back to the legacy
  integrator, and all Tools/Sim standalone fixtures now construct
  `GameplayUnits` directly (`OrderBook` subclass untouched, no Unity
  references). Validation needs a Unity session (no working compiler
  or gates in the edit shell).
  Firing foundation landed the same day: integer Step/TimeToImpact in
  `Sim.Core/SimBallistics.cs` (Q30 drag, exact ISqrt); `fixedball`
  parity is green (flat-trajectory impact gap 9 mm, per-step worst
  0.216 mm). Integer SolveLaunch landed next: microdegree angles,
  hardcoded CORDIC sin/cos, same bracket-plus-bisection structure;
  solver parity matches float to the millimeter on mortar, grenade,
  155, and 227 lanes. Fixed-point damage landed next:
  `Sim.Core/SimExplosiveDamage.cs` (exact XorShift port, Q30 log/exp/
  pow, full entry-point mirrors); `simdamage` parity is green
  (identical anchors, fractions, and rolled means). The direct-fire
  resolver port remains. Unit health reimplemented 2026-12-10: the
  `GameplayUnits` HP store, `DirectHit` damage, application, kill/wreck
  odds, and burn-down run in integer milli-HP end to end (half-up
  narrowing at legacy float edges); views convert back at the
  boundary. No checkpoint schema change (HP was never checkpointed).
- Gameplay movement update (2026-12-10). The gameplay phase advances the unit tracker directly using the authored acceleration, braking, turning, reverse travel and terrain speed model. The movement mirror, mirror IDs and queue copy-back were removed. Orders Demo and both large-map scenarios supply movement paint to SimTerrainQueries. The independent protocol movement and group routing suites retain their checkpoint and replay schema.
- Live position update (2026-12-11). Gameplay units use the Simulation slot arrays for integer centimeter positions and elevations. Horizontal motion uses the same fixed-point axis accumulator as protocol motion. Gameplay proximities use the sparse spatial index, and snapshots and ray queries read the committed coordinates. Steering retains its authored dynamics.
- Gameplay firing update (2026-12-10). Every gameplay unit uses the fixed-point aim, traversal and damage path from initialization. Float shot algorithms are built only into the headless comparison tools.
- Gameplay combat memory update (2026-12-11). Simulation initializes flank and crest history by gameplay unit ID. Grounding records crest history, and targeting and direct-fire resolution share the same histories.
- Live weapons update (2026-12-11). Direct fire builds fixed-point inputs for targeting, mounts, dispersion, muzzle and hitbox geometry, terrain clipping, and damage. Sim terrain clips the shot before resolving bodies. Ballistic indirect forecast, ammo, cadence, correction, flight, exposure, and impact damage advance in `Simulation.Step`. Unity converts authored values and reads forecast, ammo, and tracer or shell events. Gameplay checkpoints use a separate format discriminator and restore gun settings and timers, RNG streams, combat memories, and in-flight rounds. Protocol checkpoint bytes remain compatible. On seed 1234, continuous replay and seek from tick 600 matched the final hash after three indirect launches and impacts. The native direct-fire fixture verified five clear shots and five berm-blocked shots. Play Mode remains pending.
- Phase 3, firing. Ballistics, armor, blast, and indirect solver move
  into Sim.Core. Gate: Armor, BlastProbe, and BalanceMatrix suites
  pass against Sim.Core with the existing 35-cell table; buried,
  vertical, and tangent degenerates from Terrain scenario I stay exact.
  The live indirect battery now calls the fixed-point solver and samples
  blast and fragment exposure in Sim.Core. It uses integer terrain rays
  when Sim terrain is bound, with a query adapter for legacy maps.
  Seed 1234 checks cover lead, CEP, flight duration, 256 scatter draws,
  partial infantry cover, and frontal-only vehicle exposure. The
  MortarRange Play Mode check confirms launch, impact, and target damage.
  The live weapons update above records the subsequent transfer of
  ammo, cadence, correction history, and in-flight rounds.
- Phase 4, view split and deletion. `OrdersDriver` becomes input plus
  `SyncViews` only, then is deleted; `CompositeTerrain`, `MapData`,
  and the Runtime simulation classes are deleted; OrderQueue scene
  rebuilt on the Sim world. Gate: all headless suites green with no
  Runtime simulation sources compiled; Unity batch build clean.
  The Unity split now uses `ScenarioBootstrap` for asset conversion and setup,
  `MatchRunner` for fixed steps and command batching, `MatchPresentation`
  for snapshots and tick events, and `DemoScenarioScript` for scripted orders
  and diagnostics. The bootstrap preserves the original script GUID and
  serialized configuration. The headless suite, runner smoke check, and
  Unity assembly compilation passed. The Play Mode scene gate remains open.
  OrderQueue now initializes a flat Sim heightfield, a unit type table
  from its three unit definitions, and navigation costs from the shared
  terrain speed table. It advances the bound backends through a fixed-step
  accumulator and consumes fired shots after each tick. Batch scene rebuild
  and `OCP.Editor.LargeMapSceneValidation.ValidateOrderQueueScene` passed
  on Unity 6000.6.11f1. All five friendly units completed a Move followed
  by a queued Priority Move, returned to Idle, and retained their Sim
  mirrors. Full Play Mode parity and the Runtime-free headless gate
  remain open.
  OrderQueue shares its terrain surface across movement, OrderBook
  queries, combat rays, minimap, and ground picking. The scene builder
  now renders the same flat terrain the scenario uses at runtime.
  MortarRange and TrenchRat construct Sim patches for their terrain
  features. The TrenchRat harness also passes against the Sim terrain
  adapter. Wrecks use checkpointed Sim patches and follow its
  non-overlapping placement rule.
  Crucible and Gettysburg converted 2026-12-10:
  `MapPresets.CreateSimCrucible/CreateSimGettysburg` sample the
  LargeMapPresets paint into Sim base heightfields with no authored
  fallback; `OrdersDriver` and `BuildLargeMapScene` share the same Sim
  surface. Scene rebuilds and Play Mode move checks need a Unity
  session (validation open); movement profiles read uniform
  full-speed and visuals read flat until Sim carries per-cell
  profiles.
  CompositeTerrain deleted 2026-12-10: OrdersDemo runs on
  `MapPresets.CreateSimOrdersDemo` (same uniform-profile caveat);
  On 2026-12-12 the Explosives and Explosion Cover demos and MapTestDriver
  were retired. Test_Map is a terrain preview. TerrainSpeed uses MapData
  as authored paint on Sim terrain. SpeedLaneCourse registers gameplay
  units and sends one Move per lane through Simulation.Step. Sim.Core
  handles terrain sampling, motion and arrival. Unity reads snapshots.
  BlastProbe retains the cover fixture.

## Ticket impacts

- F-017: group orders already live mostly in Sim.Core; remaining work
  is single-unit order parity under Phase 2.
- F-019: firing behavior moves to Sim.Core under Phase 3; the 35-cell
  balance table is the acceptance anchor and must not be re-baselined
  silently.
- F-021: all 04 budget tables are re-measured on the Sim.Core path in
  Phase 1 and again in Phase 3; reference and stress budgets are
  re-adjudicated, not inherited.
- F-022: regression revalidation repeats per phase; the Sim-mirror
  scaffolding (`SimTerrainShotOcclusion`) is deleted in Phase 4 along
  with the Runtime path it mirrors.
- ROADMAP: v0.2.0 gates stay green throughout; v0.3.0 playable content
  builds on the converged path only after Phase 2.

## Validation (OrderQueue scene)

Headless gates cannot validate presentation. After Phase 4, in Unity:
rebuild the scene from `OCP → Build Order Queue Scene`, confirm mesh,
minimap, selection, every command button and hotkey, tracer colors,
health bars, and trench behavior in Play Mode, then run the same
fixture headless and compare state hashes. This project has no Unity
batch runner in this environment, so validation is manual until the
deferred Unity verification blockers are cleared.

## Risks

- Float determinism. Live weapons use fixed-point decisions. Gameplay
  locomotion and authored adapters still use floating-point inputs, and
  cross-backend gameplay replay needs verification.
- Performance. The 04 budgets were measured on the Runtime path; Sim
  integer terrain and serialized field builds may pace differently at
  50k–100k units. Re-measure, do not assume.
- Checkpoint churn. Sim.Core checkpoint format changes as orders and
  firing state move in; old checkpoints are not migratable.
- Evidence invalidation. Every phase re-baselines golden hashes and
  gate tables; the F-015–F-022 record stays valid only up to the phase
  boundary.

## Open questions for the owner

Decided 2026-12-09: terrain-scaled speed; 2 m radius arrival; cut
over despite search latency (readiness work deferred, tracked in the
parking lot); Q1 fixed-point ballistics in Sim.Core; Q2 `OrderBook`
dies in Phase 2 with firing staying in Runtime meanwhile (both per
owner decisions recorded in the Phase 2 notes above).

Still open:

3. Are old checkpoints and replays disposable at each phase boundary?
4. Who rebuilds and Play-Tests the OrderQueue scene per phase, and on
   what Unity version?
