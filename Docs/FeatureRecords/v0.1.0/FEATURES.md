# FEATURES

> Numbered features promoted by the human. Completed work appears newest first, followed by in-progress and unworked tickets. New requests go in [BACKLOG.md](BACKLOG.md).
> Version labels for historical closures use the proposed repository baseline.

## F-003: Basic explosives — Done (verified)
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

## F-007: Armor model (flat two-number) — Done (verified)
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
- **Notes:** Non-goal: minimap click-to-move (separate UI feature, stays unscoped). Help toggle is F12 (D-025; F1-F4 are bookmarks).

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

## F-006: Validation tests for basic unit commands — In progress
- **Completed:** Pending
- **Version:** Pending
- **Goal:** Maintained headless coverage for every order in `Units/Unit Orders.md`.
- **Steps:**
  - [x] Establish `Tools/UnitCommands` with queue and Hold Fire coverage.
  - [ ] One scenario per order (Move, PriorityMove, AttackMove, Chase, AttackGround, Hide, Idle) plus edges: arrival radius, attack-move resume margin, chase on target death, attack-ground override
  - [ ] Run alongside the TrenchRat gate
- **Acceptance:** Harness green, all seven orders covered.
- **Notes:** Unity EditMode/PlayMode stay empty (no runner wired); headless is the maintained route.

## F-004: Movement types (locomotion classes) — Not started
- **Completed:** Pending
- **Version:** Pending
- **Goal:** Every unit has a locomotion class — leg, track, wheeled, walker, hover — that drives how it moves.
- **Steps:**
  - [ ] Document the five classes in the note FIRST (what each class means: which terrains it can enter, how it turns/climbs)
  - [ ] Mirror 1:1 as a locomotion field on `UnitDef` (plus per-class base params only if the note calls for them)
  - [ ] Assign a class to every shipped def (Infantry → leg, PulsarBuggy → wheeled, IronCurtainTank → track; walker/hover stay unassigned until a unit needs them)
  - [ ] Sim reads the class for movement decisions (entry permission at minimum)
- **Acceptance:** Every shipped def carries a class; movement code branches on class, never on unit name.
- **Notes:** Feeds F-005's speed matrix; walker/hover are data-ready with no units yet.

## F-005: Terrain speed modifiers — Not started
- **Completed:** Pending
- **Version:** Pending
- **Goal:** The class × terrain speed matrix from the note works end to end in the sim.
- **Steps:**
  - [ ] Document the matrix in the note FIRST (Open/Road/Rough/VegLight/VegThick × leg/track/wheeled/walker/hover; Impassable stays blocked)
  - [ ] Store it as game data (per `Unit Design.md` hidden-stats rule), never hardcoded in movement code
  - [ ] Apply in `EffSpeed` via `MapData` lookup at the unit's cell
  - [ ] Demonstrate road-vs-rough timing in the map test scene
- **Acceptance:** Measured speeds match the matrix for each class × terrain pair.
- **Notes:** ProbeMatrix inputs are lethality-only, so no balance-gate run; see F-004 for the class taxonomy.
- **Related scene work (done, batch-verified):** Open, road, rough and vegetation looks are wired into test scenes (D-038), including both rough vegetation overlaps. The locomotion speed matrix is still pending.
