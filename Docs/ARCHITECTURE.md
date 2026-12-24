# Operational Commander: Planetfall â€” Architecture & Folder Logic

Unity RTS: mil-sim meets SupCom/Total Annihilation. Units on a 3D map damage
each other, buildings extract resources and build units, techs/doctrines
modify units. Entry point is a load dashboard with Campaign and Skirmish.

## Deterministic simulation foundation

The v0.2.0 simulation code lives in `Assets/_Project/Scripts/Sim/`. The
pure C# core advances in 100 ms steps. Unit positions use integer centimeters,
heightfield imports use signed decimeters, and Unity maps simulation X/Y/Z to
Unity x/z/y. The Unity presenter reads snapshots and interpolates between steps.
Gameplay scenes submit orders to Simulation.Step. UnitSnapshot supplies
positions, facing, team, health and transport state. TerrainSnapshots exposes
surface samples, revisioned features and bounded Sim rays to Unity. MapData
supplies authored paint during setup. The [feature ledger](../../docs-rts/Agent/FEATURES.md)
tracks verification.

Run the shared fixtures and reference workload from this repository root.

```powershell
dotnet run --project Tools/Sim/Sim.csproj -c Release
dotnet run --project Tools/Sim/Sim.csproj -c Release -- benchmark 80 100000
```

With Unity 6000.7.1f1, run `Sim.Tests.DeterminismChecks.Verify` through
`-executeMethod` in batch mode. To exercise the Windows Mono player, run
`Sim.Tests.VerificationBuild.BuildWindows` through the same option, then
launch `Build/SimVerification/SimVerification.exe -batchmode -nographics`.
The Unity editor generates the temporary verification scene.

### Tick timing log

In a scene with `ScenarioBootstrap`, enable **Development → Log Tick Timings** in the Inspector before Play to capture the opening tick, or toggle it during Play to capture an interval. The Editor or a Development Build writes one CSV row per simulation tick to `Application.persistentDataPath/TickTimings` and prints the path once. Rows include the Unity frame number so successive catch-up ticks in the same frame are easy to match. Disabling the checkbox or leaving Play closes the file.

The top-level columns split the measured tick into before-tick work (including pose capture), the simulation step, presentation callbacks, and scenario callbacks. Simulation details include command processing, setup, unit actions, rider sync, air contacts and warheads, direct shot resolution, damage cleanup, and indirect tracking, impacts, and firing. `direct_targeting_ms` is part of `unit_actions_ms`. `propelled_targeting_ms` spans `unit_actions_ms` and `indirect_fire_ms`. The visual detail columns are part of `presentation_ms`, and `death_processing_ms` is part of `after_tick_ms` and includes the destruction messages written by the scenario. Use the detail columns to explain their parent times. Per-frame rendering and timing CSV writes run outside the measured tick.

### Indirect damage

The gameplay checkpoint uses schema `0x47504C02`. Saves from the previous gameplay schema are rejected because the new blast and fragment bases cannot be recovered from the former profiles. Non-gameplay checkpoints retain their existing schema. Mounted and in-flight settings store the two bases in milli-HP and rebuild the prepared equations on load.

`Simulation.IndirectWeapons` delivers an impact to `ExplosionScene`. The scene gathers units and registered building boxes, evaluates all damage against the same geometry, then applies health changes in stable order. `RegisterGameplayBuilding` binds health and armor to a collision box before the first tick. Plain ray boxes remain indestructible cover. The building construction and presentation systems are separate future work. See [explosive gameplay](explosives_v0.2.0.md).

## Folder logic (why this shape)

From the Unity repository root, the sibling Obsidian vault is at `../docs-rts/`.
Its `Agent/` folder contains the active project plans and decision records. See
`../AGENTS.md` for the reading order and update workflow.

- `Data/` holds the DESIGN as Unity ScriptableObjects (stats, costs, techs).
  Code in `Scripts/Runtime/` only OPERATES on that data. Balance tweaks never
  touch code â€” same split BAR uses with `gamedata/` + `units/` + `weapons/`.
- `Scripts/Runtime/` is grouped by SIMULATION DOMAIN, not by layer. Each
  domain owns one question: Units (what is it), Combat (what hits what),
  Buildings (what makes what), Resources (what it costs), Tech (what modifies
  it), Map (where it is), AI (who orders it), UI/Input (what the player sees
  and clicks).
- `Core/` + `Simulation/` are the only shared foundations: game state,
  event bus, tick loop, save/load. Every other domain talks through these,
  never sideways.
- `Prefabs/` mirrors the three physical things in the world: units,
  buildings, projectiles (+ VFX/UI helpers). `Scenes/` stays tiny: one
  bootstrap, one dashboard, one scene per mode, plus test sandboxes.
- What we borrow from BAR (logical only): units-vs-weapons split, central
  `gamedata`-style defs (our `Data/`), movedefs/armordefs thinking (our
  `Physics/` + `Combat/`).
  What we do NOT copy: Lua widgets/gadgets, Spring engine glue.
  No factions: every unit is available to every player; doctrines and techs
  provide the variety instead.

## Structure map

```mermaid
flowchart TB
    subgraph Entry["Scenes + UI"]
        BOOT[Bootstrap] --> DASH[Load Dashboard]
        DASH --> CAMP[Campaign mode]
        DASH --> SKIRM[Skirmish mode]
    end

    subgraph Found["Scripts/Runtime/Core + Simulation"]
        CORE[Core: GameManager, EventBus, SaveLoad]
        SIM[Simulation: tick, commands, fog of war]
        CORE --- SIM
    end

    subgraph World["World domains"]
        UNITS[Units: health, speed, DPS, range, observability, detection]
        COMBAT[Combat: weapons, damage, armor]
        BLDG[Buildings: extraction, production queue]
        RES[Resources: energy + crystals, upkeep]
        TECH[Tech + Doctrines: stat modifiers]
        MAP[Map: terrain, path grid, spawns]
        AI[AI: skirmish/campaign brains, ML hooks]
        PHYS[Physics + Graphics + Audio + Input]
    end

    subgraph DataLayer["Data (ScriptableObjects)"]
        D[Units, Buildings, Weapons, Techs, Doctrines, Balance]
    end

    Entry --> Found
    Found --> World
    DataLayer -. defines .-> World
    BLDG --> RES
    RES --> UNITS
    TECH -. modifies .-> UNITS
    TECH -. modifies .-> COMBAT
    COMBAT --> UNITS
    MAP --> UNITS
    AI --> UNITS
    AI --> BLDG
    PHYS --> UNITS
```

## Directory tree

```text
Assets/_Project/
  Art/        Models, Textures, Materials, Animations, VFX, Icons
  Audio/      Music, SFX, Voice
  Data/       Units, Buildings, Weapons, Techs, Doctrines, Campaign, Balance
  Prefabs/    Units, Buildings, Projectiles, VFX, UI
  Scenes/     Bootstrap, MainMenu_Dashboard, Campaign, Skirmish, Test_*
  Scripts/
    Runtime/  Core, Simulation, Units, Buildings, Combat, Resources, Tech,
              AI, Map, UI, Graphics, Physics, Audio, Input, Networking
    Editor/   validators, importers, balance tools
  Tests/      EditMode, PlayMode
  Docs/       design notes mirrored from ocp-rts-notes when they stabilize
Docs/         this file + future ADRs
Packages/     Unity package manifests (created by Unity)
ProjectSettings/  Unity project settings (created by Unity)
```

## Conventions

- One ScriptableObject type per `Data/` subfolder; prefabs reference defs,
  never duplicate stats. Shipped defs mirror the Obsidian templates 1:1:
  - `Scripts/Runtime/Units/UnitDef.cs` mirrors `_templates_obsidian/Unit.md`
    (domain, body, movement, sensors, hardpoints, 3 weapon slots, abilities).
  - `Scripts/Runtime/Combat/WeaponDef.cs` is the shared base (name, flavor,
    max/effective range, damage, rate of fire, mount spot).
  - `Scripts/Runtime/Combat/DirectWeaponDef.cs` mirrors
    `Direct Weapon.md` (accuracy, traverse, elevation).
  - `Scripts/Runtime/Combat/PropelledWeaponDef.cs` is a stub: the
    `Propelled Weapon.md` template is still empty, so fill the note first.
  - Reference unit: `Units/Basic/Infantry Base.md` is the only structured
    unit so far (Pulse Rifle + Take Cover / Sprint / Trench Rat). All other
    unit notes are prose stubs.
- Unit stats follow `Unit Design.md`: health, speed, DPS, range,
  observability, detection (+ hidden: acceleration, rotation, terrain
  modifiers, size).
- Resources follow `Resources.md`: energy + crystals, plus upkeep/pop-cap
  decision still open â€” `Scripts/Runtime/Resources/` owns that call.
- No AI-generated art assets (per project README). Code may modify
  animations/textures.
- All art in `Art/Textures/` is stand-in (see its README) and must be
  replaced before any release. Test scenes are generated in-Editor via
  the OCP menu (Build Marine Test Scene makes two 5-marine lines,
  1m gaps, 20m apart), not hand-written YAML.
  Billboards are back-to-back quads (stock transparent shaders cull
  backfaces). The test camera carries `OrbitCamera` (right-drag orbit,
  wheel zoom, middle-drag pan). The test scene uses the original `Marine_sc2.png`
  (dirt backdrop intact); the experimental Clean Marine Background tool
  stays in the OCP menu but its output was rejected.
- Direct weapons use fixed-point Gaussian dispersion in `SimDirectAim`,
  ray traversal in `SimDirectResolve`, and integer milli-HP damage in
  `SimDirectFire`. The authored accuracy calibration uses a 1 mÂ² target
  at 500 m. Traversal selects brute force or a grid by batch size.
- Simulation advances gameplay unit movement with authored acceleration,
  braking, turning, reverse speed, and terrain modifiers. Unity submits
  orders and reads the simulated positions and facing.
- Firing-range test scene (`OCP/Build Firing Range Scene`) pits marines
  against targets at 300/100/500/50m with fire-rate tickers, blue tracers,
  and an on-screen HIT/MISS + damage log with running accuracy. Seed field
  (default 1234) reproduces identical shot sequences; each lane owns its
  RNG stream. Headless 10k-shot checkout: 50m 100%, 100m 99.94%,
  300m 77.03%, 500m 44.72%.
- Command window (`CommandWindow`, toggle C) shows a Wargame-style weapon
  card: base stats plus derived DPS, expected DPS (DPS x accuracy), and
  the 90% hit range for the 1m^2 box (Pulse Rifle: 3.5 / 2.1 / 187m).
  Derived math lives in `WeaponStats` (pure C#, Monte Carlo verified).
  The card shows the marine icon as its portrait; view it in the
  `OCP/Build Command Card Scene` test scene (single marine close-up).
  The command window pages across weapons (< Prev / Next >): Pulse Rifle
  plus the M2 Pulsar (13dmg/0.5s, 0.1 @ 1500m; DPS 26, expected 2.6,
  warthog stand-in portrait) and the Laser Cannon (100dmg/6s, 0.35 @
  1250m; DPS 16.7, expected 5.8, T-72 stand-in portrait).
  Weapon seeders sync assets from the notes on every rebuild.
- Map: `MapData` holds 10000x10000 1m cells (short heights + byte
  terrain, ~286MB, verified 152ms alloc+fill). Rendered as chunk meshes
  with cliff skirts, one submesh per terrain (open tan, impassable black,
  vegetation green, rough brown). Demo in `OCP/Build Map Test Scene`.
- Gameplay orders use Sim steering and fixed-tick horizontal integration.
  Clear segments steer directly. Blocked segments use regional 10 m fields
  and portal routes. Construction invalidates the derived navigation cache.
  Gameplay retains the active order and queue, including arrival and braking.
  No independent overlap push runs after movement.
- Vehicles keep 10s `FlankMemory`: +25% damage per distinct firing
  direction in the 60-120 L-band (cap +100%); 180 crossfire earns
  nothing. Infantry skip flanking. High ground (2m+, tunable): higher
  unit deals x1.25 and takes x0.75 via `ElevationMultiplier`.
- Units carry up to 5 `VisionWindow` arcs, each optionally slaved to a
  weapon slot's traverse. Blockout rigs: cylinder infantry, box buggy
  (note dims), `SimpleBob` idle motion; see the card scene.
