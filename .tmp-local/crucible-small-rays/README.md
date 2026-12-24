# Crucible Small targeting benchmark

The runner uses the authored 10 km Crucible map, seed 1234, and the standard Crucible Small deployment of 2,158 units starting on Idle. The standalone .NET 11 process uses the authored direct-weapon and body values. It does not instantiate Unity presentation or install the explicit-order artillery batteries. No player orders are issued.

- Current gathers unit blockers with a circle at each sample that gets past terrain and building clearance.
- Walk visits 10 m collision cells along each such sample's ray and stops when a body blocks the shot.
- Shared uses Walk for the center. If an upper ray needs body clearance, it gathers from one conservative envelope covering the upper rays and reuses the list for subsequent upper rays. Each tested ray still performs individual exact intersections.
- Both experimental modes maintain the same padded body index alongside the existing position index. Its upkeep is included in whole-step timings. The benchmark rejects regional-only colliders because the tested roster fits the local grid.
- Terrain, building clearance, prechecks, candidate ordering and the dispersed-shot resolver are common to the three modes.

From the Unity project directory, run `& .tmp-local/crucible-small-rays/Run.ps1`, then `python .tmp-local/crucible-small-rays/summarize.py`. The generator copies two source files into this directory and patches the copies. It leaves the game sources alone. Each trial starts from a fresh seeded match. Three timing trials per variant rotate the execution order. Each discards eight warm-up steps and records the next 80. A separate run per variant counts work and measures terrain and unit clearance with added timers. The summary checks the unit and shot counts on every recorded tick and the final state hash across all runs.

