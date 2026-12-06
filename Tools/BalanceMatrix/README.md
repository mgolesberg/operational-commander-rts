# Balance matrix (standing test)

Mean seconds-to-kill for 7 shooters x 5 targets, simulated through the
real combat sources (dispersed aim + ray resolve + frontal armor +
flanking). Rerun + report EVERY time weapon/unit stats or combat
mechanics change.

## Run

From Windows PowerShell 5.1 (its built-in C# compiler does the build):

```powershell
operational-commander-rts/Tools/BalanceMatrix/Run.ps1
```

No Unity needed. If the temp dir is not writable, point
`$env:OCP_PROBE_TEMP` at a writable dir first.

## What it measures

All cells at 300m, deterministic (fixed seeds, hashed per trial,
culture-invariant formatting): same stats = byte-identical table.

- Shooters: 4/6/8 dispersed riflemen (volley fire), single Pulsar /
  Asteroid Belt / Medium / Tank cannon.
- Targets: buggy (40HP), buggy flanked, tank frontal armor (200HP,
  50-90%), tank side, tank side flanked.
- Infantry disperse in a full circle (buggy columns), the frontal 100
  degree arc, or the 70-170 degree side arc. "Flanked" columns pre-seed
  one memory entry so the x1.5 is live from the first shot; plain
  columns let it emerge.
- Cell = mean seconds (mean shots) to kill; volleys stop at the
  killing shot, so no overkill padding. Smoke assert: every cell
  finite (< 300s). Return-fire versions come later.

## When stats change

1. Update the stat block at the top of `ProbeMatrix.cs` (it mirrors
   `ocp-rts-notes/Weapons` + unit healths + armor range).
2. Rerun this script, report the new table.
3. The combat sources must stay C# 5 compatible (this harness compiles
   them with PowerShell's compiler; it fails loudly otherwise).
