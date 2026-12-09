# ADR-001: Converge all simulation decisions onto Sim.Core (PROPOSED)

Status: Proposed, awaiting owner approval. No code changes made under this ADR.

## Context

Two simulation paths exist side by side. Sim.Core (fixed 10 Hz tick,
int32-cm positions, seeded RNG, checkpointed state) owns terrain
construction revisions, regional publication, spatial indexing, unit
motion, group orders, and flow fields. The Runtime path owns orders
(`OrderBook`), movement steering (`MoveToward`), firing solutions
(`DirectFire` ballistics, armor, penetration, `ExplosionExposure`,
`IndirectBattery` solver), tracers (`FiredShot`), health, riders, and
criticals. `OrdersDriver` builds a `CompositeTerrain`, constructs the
Runtime path, marches `GroundPoint` for input, and syncs GameObjects.
Unity renders on top of the Runtime path, not Sim.Core.

D-081 already directs OrderBook movement and steering onto the Sim.Core
model. This proposal extends that direction to its conclusion: every
simulation decision (orders, movement, firing) resolves inside Sim.Core,
and Unity becomes a pure view over Sim snapshots. It supersedes the
dual-path arrangement built under D-080, F-019, and F-022.

## Proposed decision

Adopt Sim.Core as the single authority in four gated phases. Each phase
lands only with its parity gate green on seed 1234 and golden hashes
re-baselined with recorded deltas per D-080. `OrdersDriver` shrinks to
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
   contract stays as the view-facing query shape; only the backing
   store changes.

## Phases and gates

- Phase 1, movement and steering (D-081 as written). Replace
  `MoveToward` and grounded transition with Sim.Core unit motion.
  Gate: Sim lane timings vs OrderBook lane timings on identical
  fixtures, zero deltas; checkpointed continuation equal.
- Phase 2, orders. Single-unit and transport orders become Sim.Core
  commands; `OrderBook` deleted. Gate: UnitCommands and TrenchRat
  harnesses run unmodified against Sim.Core and pass; twin-run hashes
  equal across an edit schedule.
- Phase 3, firing. Ballistics, armor, blast, and indirect solver move
  into Sim.Core. Gate: Armor, BlastProbe, and BalanceMatrix suites
  pass against Sim.Core with the existing 35-cell table; buried,
  vertical, and tangent degenerates from Terrain scenario I stay exact.
- Phase 4, view split and deletion. `OrdersDriver` becomes input plus
  `SyncViews` only, then is deleted; `CompositeTerrain`, `MapData`,
  and the Runtime simulation classes are deleted; OrderQueue scene
  rebuilt on the Sim world. Gate: all headless suites green with no
  Runtime simulation sources compiled; Unity batch build clean.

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

- Float determinism. Firing math is float-based; Sim.Core positions are
  int32-cm. Either port ballistics to fixed point or prove float
  determinism across the lockstep boundary before Phase 3.
- Performance. The 04 budgets were measured on the Runtime path; Sim
  integer terrain and serialized field builds may pace differently at
  50k–100k units. Re-measure, do not assume.
- Checkpoint churn. Sim.Core checkpoint format changes as orders and
  firing state move in; old checkpoints are not migratable.
- Evidence invalidation. Every phase re-baselines golden hashes and
  gate tables; the F-015–F-022 record stays valid only up to the phase
  boundary.

## Open questions for the owner

1. Is float ballistics acceptable inside Sim.Core, or must firing go
   fixed point?
2. Does `OrderBook` die in Phase 2, or may a thin command translator
   survive longer?
3. Are old checkpoints and replays disposable at each phase boundary?
4. Who rebuilds and Play-Tests the OrderQueue scene per phase, and on
   what Unity version?
