# Explosive damage for v0.2.0

**2026-12-12 · Equation layer implemented and tested in isolation. Live integration pending.**

The [Sim resolver](../Assets/_Project/Scripts/Sim/Core/ExplosionEquations.cs) accepts prepared centimeter and milli-HP inputs, nine obstruction depths, a front-face mask and a deterministic target seed. Its [headless checks](../Tools/Sim/ExplosionEquationChecks.cs) run under `simdamage`. Live impacts still use the previous profiles. Generating the nine samples, wiring definitions and measuring barrage performance remain pending.

One resolver handles every ground burst and airburst. It evaluates fragmentation and blast independently for each unit or building, then applies one combined health change. A tank that qualifies for frontal protection uses **one reduction roll for both components**, even when fragmentation misses.

This design supersedes the explosive profiles, damage anchors, sampling patterns and crater damage bypass in D-028, D-031 and D-037. Projectile delivery, accuracy, terrain deformation and unrelated direct-fire rules stay separate. Individual explosive values are deferred to a balance pass.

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

**Shared tuning defaults** are a 0.96 lethal hit probability, 0.25 weakened damage multiplier, 0.5 weakening probability at $C$, 100 cm blast distance scale $s$ and 50 cm obstruction half-thickness $h$. Keep these proposed values in shared balance data. Recheck all definitions if they change.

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

Calibrate against a fully exposed 5,000 cm² target with zero armor, no elevation bonus and no blast contribution. Compare resolved damage before the remaining-health cap. The lethal test is **strictly greater than 10 HP**. The casualty test is **at least 4 HP**.

### Strength on a hit

The probability of a weakened hit rises with distance,

$$
q(d)=\begin{cases}
0 & 0\le d\le L\\
\frac12\frac{d-L}{C-L} & L<d\le C\\
\frac12+\frac12\frac{d-C}{R-C} & C<d<R.
\end{cases}
$$

Draw $U_q$ uniformly on $[0,1)$. Set $D=0.25F$ if $U_q<q(d)$ and $D=F$ otherwise. Apply a separate uniform multiplier $M_f=0.5+U_f$ after this choice. The maximum stat is the full-strength base before random variation.

### Calibrating the reference probabilities

For base damage $D>0$ and threshold $T$, the continuous probability of reaching the threshold after variation is

$$
S(D,T)=\operatorname{clamp}(1.5-T/D,0,1),\qquad S(0,T)=0.
$$

Use the actual discrete Sim draw distribution and milli-HP conversion for preparation. Count outcomes above 10,000 milli-HP for the lethal check and at or above 4,000 for the casualty check. An exact minimum roll on a 20 HP base yields 10 HP and fails the strict check.

$$
S_f(d,T)=(1-q(d))S(F,T)+q(d)S(0.25F,T).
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

Update the Obsidian definition template before changing ScriptableObjects. Replace profile selectors, legacy damage fields and duplicate runtime calculations. Update serialized settings and snapshot compatibility. Route normal indirect impacts through this resolver. Defer asset tuning and run the mandatory BalanceMatrix gate when stats change.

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
| BlastProbe, exposed reference target at $L,C,4C,5C$ | More than 95% exceed 10 HP at $L$, 50% ±0.5 percentage points reach 4 HP at $C$, fewer than 10% take any fragmentation at $4C$, zero at $5C$ |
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
