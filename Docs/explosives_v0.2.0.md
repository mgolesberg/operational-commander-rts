# Explosive damage for v0.2.0

**2026-12-13 · Live indirect damage integrated. Unity Play Mode verification pending.**

Normal indirect orders enter [Simulation.Step](../Assets/_Project/Scripts/Sim/Core/Simulation.IndirectWeapons.cs). At impact the [scene query](../Assets/_Project/Scripts/Sim/Core/Simulation.Explosions.cs) supplies the [equations](../Assets/_Project/Scripts/Sim/Core/ExplosionEquations.cs) with centimeter geometry, nine depths, a front-face mask and a stable target seed. The [headless fixtures](../Tools/Sim/ExplosionGameplayChecks.cs) run under `simdamage`. See [verification](ExplosionVerification.md).

One resolver handles every ground burst and airburst. It evaluates fragmentation and blast independently for each unit or building, then applies one combined health change. A tank that qualifies for frontal protection uses **one reduction roll for both components**, even when fragmentation misses.

This design supersedes the explosive profiles, damage anchors, sampling patterns and crater damage bypass in D-028, D-031 and D-037. Projectile delivery, accuracy, terrain deformation and unrelated direct-fire rules stay separate. The accepted values below are applied to the 15 assets.

## 1. Authoring and preparation

| Field | Authoring | Prepared simulation data |
|---|---|---|
| `game_asset` | Asset reference | Stable identifier |
| `burst_height_m` | Meters above impact surface | Integer centimeters |
| `lethal_radius_m` | Meters | Integer centimeters, $L$ |
| `casualty_radius_m` | Meters | Integer centimeters, $C$ |
| `max_blast_damage` | HP | Integer milli-HP, $B$ in equations expressed in HP |
| `max_frag_damage` | HP | Integer milli-HP, $F$ in equations expressed in HP |

Convert once at load. Prepare the search radius $R=5C$, blast cutoff and reference hit probabilities once per definition. All distance ratios use consistent units. One HP equals 1,000 milli-HP. Use deterministic fixed-point math with wide intermediates and the existing health API's saturation limits.

**Shared tuning defaults** are a 0.96 lethal hit probability, 0.25 weakened damage multiplier with a 6 HP base cap, 0.75 weakening probability at $C$, 500 cm blast distance scale $s$ and 50 cm obstruction half-thickness $h$. Recheck all definitions if they change.

| Condition | Preparation result |
|---|---|
| Negative damage, $C\le0$, $L<0$, $L\ge C$, or $L=0$ with fragmentation enabled | Reject |
| Nominal blast cutoff exceeds $5C$ | Reject and report asset, calculated range, limit and maximum compatible blast damage |
| $F=0$ | Disable fragmentation and identify the asset as blast-only |
| $0<F<20$ HP | Warn that full-strength base damage falls below the lethal design minimum |
| Either outcome is impossible even at full strength, or the calibrated probability is infeasible | Warn and report each achievable probability |
| $B<1$ HP | Disable blast |

Warnings leave definitions usable. Distinguish missing the 20 HP design minimum from mathematical impossibility. Some lower values can still exceed 10 HP on more than 95% of rolls.

## 2. Candidates and shared exposure

The source is a single integer-centimeter point $E=(x,y,z)$ with Z up. Delivery adds burst height once. Query friendly and hostile units and buildings whose hitboxes intersect the search sphere. Preserve transport eligibility and existing exterior rider exposure rules.

Use the closest distance to the occupied oriented hitbox $H$ for both components,

$$
d=\min_{p\in H}\|E-p\|.
$$

Transform the epicenter into box-local coordinates, clamp to the box and measure the displacement. An interior source has zero distance. Include large buildings even when their centers lie outside the search sphere.

For local width $W$, length $J$, height $K$ and unit direction $u$ from box center toward the source, the projected area in square centimeters is

$$
A=JK|u_x|+WK|u_y|+WJ|u_z|.
$$

A front view of a 2 × 2 × 3 m box gives 6 m². At coincident centers use the largest face with a fixed axis tie-break.

1. Project the box orthographically onto a plane perpendicular to $u$. Divide the silhouette into three equal-area bands and each band into three equal-area cells.
2. Map each cell centroid back to the source-facing surface. Retain its face. This keeps all nine points on the silhouette at oblique angles.
3. Trace each segment from $E$ to its sample. Exclude the target. Collect intervals inside terrain, intervening units and buildings. Merge overlapping intervals before measuring the total occupied length $t_i$ in cm. A tangent with zero occupied length is clear.
4. Record the clear fraction $V=N_{\rm clear}/9$ and all nine depths. Use the same pre-explosion state for every target and defer health changes until evaluation finishes.

## 3. Fragmentation

Calibrate against a fully exposed 5,000 cm² target with zero armor, no elevation bonus and no blast contribution. Compare resolved damage before the remaining-health cap. Over 95% must exceed 10 HP at $L$. At $C$, 50% must exceed 4 HP and fewer than 25% may exceed 9 HP. All damage comparisons are strict.

### Strength on a hit

The probability of a weakened hit rises with distance,

$$
q(d)=\begin{cases}
0 & 0\le d\le L\\
\frac34\frac{d-L}{C-L} & L<d\le C\\
\frac34+\frac14\frac{d-C}{R-C} & C<d<R.
\end{cases}
$$

Draw $U_q$ uniformly on $[0,1)$. Set $D=W=\min(0.25F,6)$ HP if $U_q<q(d)$ and $D=F$ otherwise. Apply the independent multiplier $M_f=0.5+U_f$ after this choice. Weakened hits cannot exceed 9 HP on the reference fixture. For $F\ge20$ all full-strength hits exceed 9 HP, so the probability of exceeding 9 HP at $C$ is $P_C/4$.

### Calibrating the reference probabilities

For base damage $D>0$ and threshold $T$, the continuous probability of reaching the threshold after variation is

$$
S(D,T)=\operatorname{clamp}(1.5-T/D,0,1),\qquad S(0,T)=0.
$$

Use the actual discrete Sim draw distribution and milli-HP conversion for preparation. The first passing milli-HP values are 10,001 at $L$ and 4,001 and 9,001 at $C$.

$$
S_f(d,T)=(1-q(d))S(F,T)+q(d)S(W,T).
$$

Set $P_L=0.96$. At $L$, full strength applies to every hit. The 20 HP minimum leaves margin above the required 95% outcome. At $C$, solve for the hit probability needed to reach the 50% outcome,

$$
P_C=\frac{0.5}{S_f(C,4)}.
$$

This permits base hits below 8 HP at casualty range. For a zero denominator use $P_L$ and warn. Otherwise clamp the result to $[0,P_L]$ and warn if clamped. Report predicted outcomes $P_L S_f(L,10)$ and $P_C S_f(C,4)$. Also check the best possible full-strength outcomes $S(F,10)$ and $S(F,4)$ with guaranteed hits for the impossibility warnings.

### Hit roll

$$
p_0(d)=\begin{cases}
1-(1-P_L)(d/L)^2 & 0\le d\le L\\
P_L-(P_L-P_C)\dfrac{d-L}{C-L} & L<d\le C\\
P_C\left(\dfrac{R-d}{R-C}\right)^2\left(\dfrac{C}{d}\right)^2 & C<d<R\\
0 & d\ge R.
\end{cases}
$$

$$
P_{\rm area}=1-(1-p_0(d))^{A/5000},\qquad P_{\rm hit}=V P_{\rm area}.
$$

Zero area gives zero probability. Hit when $U_{\rm hit}<P_{\rm hit}$. A miss contributes zero. On a hit, before frontal protection,

$$
X_f=\max(0,DM_f-A_{\rm DW})M_e,
\qquad M_e=\begin{cases}1.25&E_z>z_{\rm top}\\1&\text{otherwise}.\end{cases}
$$

## 4. Blast

Use a shifted inverse-square distance curve and exponential transmission through each obstruction path. Average transmission after attenuation so that exposed portions retain their contribution.

$$
b(d)=(1+d/s)^{-2},\qquad
T_{\rm cover}=\frac19\sum_{i=1}^{9}2^{-t_i/h}.
$$

Each additional $h$ of cover halves that ray's transmission. All solid obstructions use the same half-thickness.

### Prepared nominal cutoff

For $B\ge1$ HP, solve $B b(d)=1$ with no cover, armor or random multiplier,

$$
R_B=s(\sqrt B-1),\qquad
R_{B,\rm search,cm}=\left\lceil s_{\rm cm}\left(\sqrt{B_{\rm mHP}/1000}-1\right)\right\rceil.
$$

Cache the exact boundary at simulation precision alongside the conservative rounded search bound. Include equality and exclude the rounded excess. At $B=1$ only zero distance qualifies. Never recompute the cutoff during impacts.

Reject $R_B>5C$, equivalently $B>(1+5C/s)^2$ in HP. Equality is valid. A high random roll cannot extend the nominal boundary.

Inside the cutoff use an independent multiplier $M_b=0.5+U_b$. Before frontal protection,

$$
X_b=\max(0,B b(d)T_{\rm cover}M_b-A_{\rm blast}).
$$

Outside the cutoff set $X_b=0$. Retain fractional HP within range. Blast has no hit roll or elevation bonus.

## 5. Tank frontal armor and health

Evaluate frontal eligibility from the nine samples independently of the fragmentation result. The tank must have frontal armor, the source must lie in its existing frontal arc (horizontal facing dot product greater than 0.5), at least one front sample must be clear, and every non-front sample must be obstructed.

For an eligible tank draw one uniform $U_a$ per target per explosion. The existing reduction is $0.5+0.4U_a$. The remaining damage multiplier is $M_a=1-(0.5+0.4U_a)$. Use $M_a=1$ otherwise.

$$
D_f=M_a X_f,\qquad D_b=M_a X_b,\qquad
D_{\rm total}=M_a(X_f+X_b).
$$

Apply the shared multiplier once to the wide accumulated sum, then convert to milli-HP for the authoritative health update. Both components receive the same protection. A blast-only hit still receives protection when eligible. Neither component has minimum chip damage.

## 6. Resolution and performance

Use independent deterministic random streams keyed by explosion, target and draw purpose. Preserve results when enumeration order changes or a calculation is skipped.

~~~text
Query hitboxes intersecting the sphere of radius 5C
For each eligible target in stable ID order
    Compute closest distance and check prepared blast eligibility
    For enabled fragmentation inside 5C, compute area and draw hit roll
    Reject fragmentation if the roll is at least the unobstructed probability
    Skip the target if neither component remains possible
    Sample the shared nine rays and determine frontal eligibility
    Reuse the same hit roll against the visibility-adjusted probability
    On a hit, resolve weakening, variation, direct armor and elevation
    If blast is eligible, resolve attenuation, variation and blast armor
    Queue combined damage with one shared frontal reduction
Apply queued health changes
~~~

For $E$ explosions averaging $N$ eligible targets, exhaustive sampling traces $9EN$ segments. Under uniform ground density, halving the previous 10C search radius and replacing 16 samples with nine gives $9/64$ of the previous ray count, about 86% fewer. This estimates ray counts only. Density, cover and segment lengths affect execution time.

Reuse spatial indices, traversal work and scratch buffers. Measure single-threaded performance before considering parallel execution.

## 7. Migration and verification

Update the Obsidian definition template before changing ScriptableObjects. Replace profile selectors, legacy damage fields and duplicate runtime calculations. Update serialized settings and snapshot compatibility. Route normal indirect impacts through this resolver. Run BalanceMatrix when unit or direct weapon stats change.

From the Unity project root use the following gates after implementation.

~~~powershell
.\Tools\BlastProbe\Run.ps1
dotnet run --project Tools/Sim/Sim.csproj -c Release -- simdamage
dotnet run --project Tools/Sim/Sim.csproj -c Release -- simfire
dotnet run --project Tools/Sim/Sim.csproj -c Release -- simresolve
~~~

Use seed 1234 and 100,000 trials per stochastic fixture. Use synthetic definitions and record measured outcomes separately.

| Gate and fixture | Required outcome |
|---|---|
| simdamage and groundproposal, exposed reference target at $L,C,4C,5C$ | More than 95% exceed 10 HP at $L$, 50% ±0.5 percentage points exceed 4 HP at $C$, fewer than 25% exceed 9 HP at $C$, fewer than 10% take any fragmentation at $4C$, zero at $5C$ |
| BlastProbe, sweep distance and projected area | Hit probability never increases with distance or decreases with area. Weakening frequencies within 0.5 percentage points of the curve |
| BlastProbe, threshold and range boundaries | Check exact 10 and 4 HP rolls, insufficient-strength warnings, disabled components, $R_B=5C$ accepted and any excess rejected |
| Sim damage, rotated boxes and partial cover | Projected area within 0.01 m² of analytical values, nine valid samples, clear fraction in ninths, overlapping depths counted once, mean transmission within $10^{-6}$ |
| Sim damage, ground and elevated sources | Equal top height gives no bonus. One cm higher multiplies post-armor fragmentation by 1.25. Blast unchanged at equal distance and cover |
| Sim damage, frontal tank with clear front only | Fragment-only, blast-only, missed-fragment and combined fixtures use the recorded shared multiplier exactly once. Side, rear and clear non-front fixtures receive no reduction. Fully absorbed damage stays zero |
| Sim damage, nominal cutoff | Include exact boundary, exclude the next cm even at maximum roll, keep fractional damage inside |
| Sim fire and resolve, friendly units and large building with center outside range | Closest wall qualifies. Reversed enumeration and exhaustive sampling produce identical per-target damage and simulation hashes |
| Unity Play Mode, normal indirect order through Simulation.Step | Confirm a single impact at the intended height and one health change per damaged target matching the seeded headless fixture. Record visual observations separately |

### Proposed performance gate

Extend the Release Sim harness with a barrage benchmark. Use an i5-9400 reference desktop, 10 km map, 50,000 units, seed 1234, 100 warm-up iterations and 1,000 measured iterations per layout. Run flat, obstructed and mixed terrain.

| Simultaneous explosions | Mean targets per explosion |
|---:|---:|
| 1 | 50 |
| 1 | 500 |
| 10 | 100 |
| 50 | 100 |
| 50 | 500 |
| 100 | 1,000 |

Record median, p95, p99, preliminary rejections, rays, intersection tests and allocations. Target under 10 ms p95 for explosion processing at 50 × 100 with zero warmed managed allocations. Report the two larger stress cases separately. These are proposed budgets pending measurement.


# Groundburst gameplay values · 2026-12-13

All authored damage and armor values are whole HP. The 15 [chart entries](../../docs-rts/Weapons/Propelled/_Explosives%20Real%20Life%20Comparison%20Chart.md) use the [unified equations](explosives_v0.2.0.md) and existing game radii. Unit health and direct armor stay fixed. Crater size plays no role.

## Authored damage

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

| Unit asset | Health HP | Direct armor | Blast armor | Previous blast armor |
|---|---:|---:|---:|---:|
| Infantry | 10 | 0 | 0 | 0 |
| PulsarBuggy | 48 | 2 | 2 | 5 |
| SelfPropelledMediumMortar | 82 | 7 | 10 | 10 |
| IronCurtainTank | 180 | 14 | 24 | 40 |

- Keep 165 blast and 36 frag for the 155 mm entry. Set the 227 mm entry to 200 blast and the 250 lb bomb to 250 blast. Check the ordering of combined mean damage before the health cap against each unit at clear contact. Keep the accepted fragment and armor values.
- The buggy now has two points each of direct and blast armor. Ten blocks the 120 mm blast rolls. The tank's 24 blocks the 122 mm blast rolls. Against 14 direct armor, a full-strength fragment base of 28 breaks even at the lowest roll. Lower bases can be fully absorbed.
- The 155 mm target is at least 90% of 180 HP, or **162 HP on average before the health cap**. With clear samples at zero distance, no frontal protection and no elevation bonus, both components exceed armor on every roll. A blast base of 164 lands exactly on the continuous target. Use 165 for one HP of margin against discrete draws and truncation. Expected damage is (165 − 24) + (36 − 14) = **163 HP**.
- Double blast with each doubling of bomb weight. Fragmentation rises by four per step. The 300 mm rocket matches both components of the 500 lb bomb at contact. Existing radii still differ.
- Match the 50 kg warhead to the 250 lb bomb on blast alone. It has no fragmentation. The unchanged 100 kg warhead has 268 blast, only 18 higher. The remaining rows retain their rounded baseline.

## Verification

From the Unity root run `dotnet run --project Tools/Sim/Sim.csproj -c Release -- groundproposal`. With seed 1234 and 100,000 trials per row, verify all 60 open zero-distance means against the integral of each randomized component after armor. Tolerance is 0.5% of summed bases plus two milli-HP. Require over 95% at the lethal anchor and 50% ±0.5 percentage points at the casualty anchor on the exposed fragmentation reference fixture. Require zero fragmentation for both exceptions.

### Measured gameplay outcomes

**Fragmentation recalibration · 2026-12-13.** Seed 1234, 100,000 trials per profile against the uncovered 0.5 m² reference target. The two blast-only rows are exempt. At the casualty radius, 75% of hits use a quarter of base damage capped at 6 HP before variation. This preserves the integer base stats and the close-range results. The analytical target for exceeding 4 HP is 50% to within one part per million.

| Base frag HP | Hit at C | >10 HP at L | >4 HP at C | >9 HP at C |
|---|---:|---:|---:|---:|
| 20 | 64.529% | 95.944% | 50.182% | 16.293% |
| 22 | 60.284% | 95.949% | 50.090% | 15.167% |
| 24 and above | 57.151% | 95.949% | 50.078% | 14.335% |

The hit column is calculated. Outcome columns are measured. The workbooks separate the Reference sheet from the larger infantry silhouette used in Infantry Rolls.

All 60 mean checks and the fragmentation checks passed. For the 155 mm tank fixture, the simulated mean was 163.076 HP before the cap. Mean actual loss was 149.700 HP (83.2%) because overkill is discarded. The 90% criterion applies to resolved damage as in the previous proposal.

The table gives mean damage before the health cap in HP and the probability of depleting a full tank health bar. These measured results use zero distance, clear exposure, no frontal protection and no elevation bonus. They exclude delivery accuracy.

| Asset | Infantry | Buggy | Carrier | Tank | Tank depleted |
|---|---:|---:|---:|---:|---:|
| Grenade | 21.0 | 18.0 | 13.0 | 6.4 | 0% |
| Mortar60mmGround | 23.0 | 20.0 | 15.0 | 8.2 | 0% |
| Mortar81mmGround | 27.0 | 23.1 | 17.0 | 10.1 | 0% |
| Mortar120mmGround | 34.0 | 30.0 | 21.0 | 14.0 | 0% |
| Shell105mmGround | 35.0 | 31.0 | 21.1 | 14.0 | 0% |
| Shell155mmGround | 201.1 | 197.1 | 184.1 | 163.1 | 39.8% |
| Rocket122mmGround | 41.0 | 37.0 | 24.3 | 12.1 | 0% |
| Rocket227mmGround | 232.1 | 228.1 | 215.1 | 194.1 | 57.1% |
| Rocket300mmGround | 536.1 | 532.1 | 519.1 | 498.1 | 100% |
| Bomb250lbGround | 282.1 | 278.1 | 265.1 | 244.1 | 75.6% |
| Bomb500lbGround | 536.1 | 532.1 | 519.1 | 498.1 | 100% |
| Bomb1000lbGround | 1040.2 | 1036.2 | 1023.2 | 1002.2 | 100% |
| Bomb2000lbGround | 2044.3 | 2040.3 | 2027.3 | 2006.3 | 100% |
| Warhead50kg | 250.0 | 248.0 | 240.0 | 226.0 | 68.3% |
| Warhead100kg | 268.0 | 266.0 | 258.0 | 244.0 | 73.9% |