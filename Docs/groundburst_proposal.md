# Groundburst gameplay proposal · 2026-12-12

**Proposal only.** All proposed damage and armor values are whole HP. The 15 [chart entries](../../docs-rts/Weapons/Propelled/_Explosives%20Real%20Life%20Comparison%20Chart.md) use the [unified equations](explosives_v0.2.0.md) and existing game radii. Unit health and direct armor stay fixed. Crater size plays no role. No live stats have changed.

## Proposed damage

| Game asset | max_blast_damage | max_frag_damage |
|---|---:|---:|
| Grenade | 1 | 20 |
| Mortar60mmGround | 1 | 22 |
| Mortar81mmGround | 3 | 24 |
| Mortar120mmGround | 6 | 28 |
| Shell105mmGround | 7 | 28 |
| Shell155mmGround | 165 | 36 |
| Rocket122mmGround | 15 | 26 |
| Rocket227mmGround | 200 | 32 |
| Rocket300mmGround | 500 | 36 |
| Bomb250lbGround | 250 | 32 |
| Bomb500lbGround | 500 | 36 |
| Bomb1000lbGround | 1000 | 40 |
| Bomb2000lbGround | 2000 | 44 |
| Warhead50kg | 250 | 0 |
| Warhead100kg | 268 | 0 |

## Armor and gameplay targets

| Unit asset | Health HP | Direct armor unchanged | Proposed blast armor | Current blast armor |
|---|---:|---:|---:|---:|
| Infantry | 10 | 0 | 0 | 0 |
| PulsarBuggy | 48 | 4 | 5 | 4 |
| SelfPropelledMediumMortar | 82 | 7 | 10 | 10 |
| IronCurtainTank | 180 | 14 | 24 | 40 |

- Keep 165 blast and 36 frag for the 155 mm entry. Set the 227 mm entry to 200 blast and the 250 lb bomb to 250 blast. Check the ordering of combined mean damage before the health cap against each unit at clear contact. Keep all previous fragment and armor proposals.
- Five blast armor blocks all blast rolls from the three lightest rows. Ten blocks the 120 mm blast rolls. The tank's 24 blocks the 122 mm blast rolls. Against 14 direct armor, a full-strength fragment base of 28 breaks even at the lowest roll. Lower bases can be fully absorbed.
- The 155 mm target is at least 90% of 180 HP, or **162 HP on average before the health cap**. With clear samples at zero distance, no frontal protection and no elevation bonus, both components exceed armor on every roll. A blast base of 164 lands exactly on the continuous target. Use 165 for one HP of margin against discrete draws and truncation. Expected damage is (165 − 24) + (36 − 14) = **163 HP**.
- Double blast with each doubling of bomb weight. Fragmentation rises by four per step. The 300 mm rocket matches both components of the 500 lb bomb at contact. Existing radii still differ.
- Match the 50 kg warhead to the 250 lb bomb on blast alone. It has no fragmentation. The unchanged 100 kg warhead has 268 blast, only 18 higher. The remaining rows retain their rounded baseline.

## Verification

From the Unity root run `dotnet run --project Tools/Sim/Sim.csproj -c Release -- groundproposal`. With seed 1234 and 100,000 trials per row, verify all 60 open zero-distance means against the integral of each randomized component after armor. Tolerance is 0.5% of summed bases plus two milli-HP. Require over 95% at the lethal anchor and 50% ±0.5 percentage points at the casualty anchor on the exposed fragmentation reference fixture. Require zero fragmentation for both exceptions.

### Measured gameplay outcomes

All 60 mean checks and the fragmentation checks passed. For the 155 mm tank fixture, the simulated mean was 163.076 HP before the cap. Mean actual loss was 149.700 HP (83.2%) because overkill is discarded. The 90% criterion applies to resolved damage as in the previous proposal.

The table gives mean damage before the health cap in HP and the probability of depleting a full tank health bar. These measured results use zero distance, clear exposure, no frontal protection and no elevation bonus. They exclude delivery accuracy.

| Asset | Infantry | Buggy | Carrier | Tank | Tank depleted |
|---|---:|---:|---:|---:|---:|
| Grenade | 21.0 | 16.0 | 13.0 | 6.4 | 0% |
| Mortar60mmGround | 23.0 | 18.0 | 15.0 | 8.2 | 0% |
| Mortar81mmGround | 27.0 | 20.0 | 17.0 | 10.1 | 0% |
| Mortar120mmGround | 34.0 | 25.4 | 21.0 | 14.0 | 0% |
| Shell105mmGround | 35.0 | 26.2 | 21.1 | 14.0 | 0% |
| Shell155mmGround | 201.1 | 192.1 | 184.1 | 163.1 | 39.8% |
| Rocket122mmGround | 41.0 | 32.0 | 24.3 | 12.1 | 0% |
| Rocket227mmGround | 232.1 | 223.1 | 215.1 | 194.1 | 57.1% |
| Rocket300mmGround | 536.1 | 527.1 | 519.1 | 498.1 | 100% |
| Bomb250lbGround | 282.1 | 273.1 | 265.1 | 244.1 | 75.6% |
| Bomb500lbGround | 536.1 | 527.1 | 519.1 | 498.1 | 100% |
| Bomb1000lbGround | 1040.2 | 1031.2 | 1023.2 | 1002.2 | 100% |
| Bomb2000lbGround | 2044.3 | 2035.3 | 2027.3 | 2006.3 | 100% |
| Warhead50kg | 250.0 | 245.0 | 240.0 | 226.0 | 68.3% |
| Warhead100kg | 268.0 | 263.0 | 258.0 | 244.0 | 73.9% |

### Standing BalanceMatrix · 2026-12-12

Windows PowerShell `Tools/BalanceMatrix/Run.ps1` on unchanged direct-fire stats. Mean seconds (mean shots) at 300 m. One existing failure, Browning versus frontal tank, exceeds the required time of under 300 seconds.

| Shooter | Buggy | Flanked buggy | Frontal tank | Tank side | Flanked tank side |
|---|---:|---:|---:|---:|---:|
| inf4 | 0.0 (3.0) | 0.0 (2.7) | 36.3 (75.1) | 10.6 (23.7) | 10.3 (23.1) |
| inf6 | 0.0 (3.3) | 0.0 (3.0) | 27.0 (84.6) | 7.6 (26.4) | 6.3 (22.6) |
| inf8 | 0.0 (3.4) | 0.0 (2.9) | 19.5 (82.4) | 5.5 (26.5) | 4.5 (22.5) |
| browning | 3.6 (5.8) | 2.3 (4.1) | **349.8 (467.5)** | 105.4 (141.5) | 100.5 (135.1) |
| asteroid | 1.9 (2.9) | 1.2 (2.2) | 61.4 (62.4) | 18.2 (19.2) | 13.3 (14.3) |
| midcan | 1.3 (1.4) | 0.4 (1.1) | 42.2 (15.1) | 11.6 (4.9) | 7.4 (3.5) |
| tnkcannon | 0.0 (1.0) | 0.0 (1.0) | 37.7 (5.7) | 9.3 (2.2) | 4.2 (1.5) |
