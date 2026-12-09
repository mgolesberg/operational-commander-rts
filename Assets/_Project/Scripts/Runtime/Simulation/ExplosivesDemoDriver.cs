using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    // Demo driver for the explosive schema (F-003): timed scripted shots
    // against staged unit lanes. Flight uses Ballistics (solve + animate),
    // damage uses ExplosiveDamage (one roll per target, crater override,
    // terrain shadows from the demo height grid). View-level only: no
    // OrderBook, no F-003 sim integration yet — the numbers come from the
    // same equation the headless BlastProbe gate checks.
    public sealed class ExplosivesDemoDriver : MonoBehaviour
    {
        [System.Serializable]
        public sealed class ShotConfig
        {
            public PropelledWeaponDef weapon;
            public Vector3 firingPoint;
            public Vector3 burstPoint; // x/z aim; y ignored (burst height from the def)
            public float delayS;
            public string laneName;
            public int team;
            [Tooltip("Zero for an independent shot. Use a common positive ID for a volley on one target.")]
            public int volley;
            public Unit trackingTarget;

        }

        [System.Serializable]
        public sealed class TargetConfig
        {
            public Unit unit;
            public Vector2 groundVelocity;
            [Tooltip("Teams with a scripted spotter on this target (bitmask).")]
            public int visibleToTeams = -1;
            public bool invulnerable;
            [HideInInspector] public bool dead;
        }

        public List<ShotConfig> shots = new List<ShotConfig>();
        public List<TargetConfig> targets = new List<TargetConfig>();
        [Tooltip("Controlled comparison. Each shot bursts at its marker and affects its matching target.")]
        public bool compareCover;
        public uint seed = 1234;
        public float flashLife = 0.6f;
        [Range(0f, 1f)] public float correctionPerImpact = 0.1f;
        [Range(0f, 1f)] public float correctionCap = 0.6f;

        readonly IndirectFireCorrection correction = new();
        readonly Dictionary<Unit, int> targetIndices = new();
        readonly Dictionary<(int team, int target, int volley), int> volleyRemaining = new();
        readonly Dictionary<(int team, int target, int volley), float> volleyBonuses = new();
        IndirectTrajectory[] paths;
        XorShift dispersionRng;
        Material trajectoryMaterial;

        CompositeTerrain map;
        XorShift rng;
        float clock;
        bool[] launched;
        float[] launchVx;
        float[] launchVy;
        float[] launchVz;
        float[] flightT;
        GameObject[] shells;
        GameObject[] flashes;
        float[] flashAge;
        string[] log = new string[10];
        int logCount;
        int killsInf;
        int killsVeh;

        void Start()
        {
            map = compareCover ? MapPresets.CreateExplosiveCoverDemo() : MapPresets.CreateExplosivesDemo();
            rng = new XorShift(seed);
            dispersionRng = new XorShift(seed ^ 0x9E3779B9u);
            paths = new IndirectTrajectory[shots.Count];
            for (var i = 0; i < targets.Count; i++)
                if (targets[i]?.unit != null)
                    targetIndices[targets[i].unit] = i;
            foreach (var shot in shots)
            {
                if (shot?.weapon == null || shot.weapon.flight != PropelledFlight.Ballistic
                    || shot.volley <= 0 || !TryGetTarget(shot, out var target))
                    continue;
                var key = (shot.team, target, shot.volley);
                volleyRemaining.TryGetValue(key, out var count);
                volleyRemaining[key] = count + 1;
            }
            launched = new bool[shots.Count];
            launchVx = new float[shots.Count];
            launchVy = new float[shots.Count];
            launchVz = new float[shots.Count];
            flightT = new float[shots.Count];
            shells = new GameObject[shots.Count];
            flashes = new GameObject[shots.Count];
            flashAge = new float[shots.Count];
            for (var i = 0; i < flashes.Length; i++)
                flashAge[i] = float.MaxValue;
            PushLog("Explosives demo -- seed " + seed);
        }

        void PushLog(string line)
        {
            for (var i = log.Length - 1; i > 0; i--)
                log[i] = log[i - 1];
            log[0] = line;
            if (logCount < log.Length)
                logCount++;
        }

        static GameObject MakeShell()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Shell";
            go.transform.localScale = new Vector3(0.8f, 0.8f, 0.8f);
            Object.Destroy(go.GetComponent<Collider>());
            var renderer = go.GetComponent<MeshRenderer>();
            var shader = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");
            var mat = new Material(shader);
            mat.color = new Color(0.15f, 0.12f, 0.1f);
            renderer.sharedMaterial = mat;
            return go;
        }

        static GameObject MakeFlash()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Flash";
            Object.Destroy(go.GetComponent<Collider>());
            var renderer = go.GetComponent<MeshRenderer>();
            var shader = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");
            var mat = new Material(shader);
            mat.color = new Color(1f, 0.55f, 0.15f);
            renderer.sharedMaterial = mat;
            go.SetActive(false);
            return go;
        }

        bool TryGetTarget(ShotConfig shot, out int index)
        {
            index = -1;
            return !ReferenceEquals(shot.trackingTarget, null)
                && targetIndices.TryGetValue(shot.trackingTarget, out index);
        }

        bool IsVisible(int team, TargetConfig target)
        {
            return !target.dead && target.unit != null && team >= 0 && team < 32
                && (target.visibleToTeams & (1 << team)) != 0;
        }

        void MoveDemoTargets(float dt)
        {
            foreach (var target in targets)
            {
                if (target?.unit == null || target.dead || target.groundVelocity == Vector2.zero)
                    continue;
                var position = target.unit.transform.position;
                position.x = Mathf.Clamp(position.x + target.groundVelocity.x * dt, 0f, map.Width - 0.01f);
                position.z = Mathf.Clamp(position.z + target.groundVelocity.y * dt, 0f, map.Height - 0.01f);
                position.y = map.HeightAt((int)position.x, (int)position.z);
                target.unit.transform.position = position;
            }
        }

        void PlanIndirect(int shotIndex)
        {
            var shot = shots[shotIndex];
            var weapon = shot.weapon;
            var aim = shot.burstPoint;
            var bonus = 0f;
            if (TryGetTarget(shot, out var index) && IsVisible(shot.team, targets[index]))
            {
                var target = targets[index];
                var velocity = new Vector3(target.groundVelocity.x, 0f, target.groundVelocity.y);
                aim = IndirectTrajectory.Lead(shot.firingPoint, target.unit.transform.position,
                    velocity, weapon.maximumRangeM, weapon.highArc);
                var key = (shot.team, index, shot.volley);
                if (shot.volley <= 0 || !volleyBonuses.TryGetValue(key, out bonus))
                {
                    bonus = correction.Bonus(shot.team, index, true, correctionPerImpact, correctionCap);
                    if (shot.volley > 0)
                        volleyBonuses.Add(key, bonus);
                }
            }

            var range = IndirectTrajectory.PlanarRange(shot.firingPoint, aim);
            var cep = IndirectTrajectory.Cep(range, weapon.maximumRangeM, weapon.minimumCepM,
                weapon.maximumCepM, weapon.dispersionExponent, bonus);
            var impact = IndirectTrajectory.Scatter(shot.firingPoint, aim, cep,
                weapon.alongToCrossRatio, ref dispersionRng);
            impact.y = map.HeightAt(Mathf.FloorToInt(impact.x), Mathf.FloorToInt(impact.z))
                + weapon.burstHeightM;
            var height = weapon.highArc ? 0.65f * range + 8f : 0.18f * range + 4f;
            var duration = IndirectTrajectory.Duration(range, weapon.maximumRangeM, weapon.highArc);
            paths[shotIndex] = new IndirectTrajectory(shot.firingPoint, impact, duration, height);
            ShowPath(shells[shotIndex], paths[shotIndex]);
            var report = shot.laneName + ": CEP " + cep.ToString("F2") + " m, correction "
                + Mathf.RoundToInt(bonus * 100f) + "%";
            PushLog(report);
            Debug.Log(report);
        }

        void ShowPath(GameObject shell, IndirectTrajectory path)
        {
            if (trajectoryMaterial == null)
            {
                trajectoryMaterial = new Material(Shader.Find("Sprites/Default"));
                trajectoryMaterial.color = new Color(1f, 0.75f, 0.25f, 0.7f);
            }
            var line = shell.AddComponent<LineRenderer>();
            line.sharedMaterial = trajectoryMaterial;
            line.widthMultiplier = 0.3f;
            line.positionCount = 33;
            for (var i = 0; i < line.positionCount; i++)
                line.SetPosition(i, path.Position((float)i / (line.positionCount - 1)));
        }

        void OnDestroy()
        {
            if (trajectoryMaterial != null)
                Destroy(trajectoryMaterial);
        }

        void ObserveImpact(ShotConfig shot)
        {
            if (!TryGetTarget(shot, out var index))
                return;
            if (shot.volley > 0)
            {
                var key = (shot.team, index, shot.volley);
                var remaining = volleyRemaining[key] - 1;
                if (remaining > 0)
                {
                    volleyRemaining[key] = remaining;
                    return;
                }
                volleyRemaining.Remove(key);
                volleyBonuses.Remove(key);
            }
            correction.Observe(shot.team, index, IsVisible(shot.team, targets[index]));
        }

        void FixedUpdate()
        {
            var dt = Time.fixedDeltaTime;
            clock += dt;
            if (!compareCover)
                MoveDemoTargets(dt);
            for (var i = 0; i < shots.Count; i++)
            {
                var shot = shots[i];
                if (shot == null || shot.weapon == null)
                    continue;
                if (!launched[i])
                {
                    if (clock < shot.delayS)
                        continue;
                    if (compareCover)
                    {
                        launched[i] = true;
                        flashes[i] = MakeFlash();
                        rng = new XorShift(seed);
                        Detonate(i, new Vector3(shot.burstPoint.x, shot.weapon.burstHeightM, shot.burstPoint.z));
                        continue;
                    }
                    shells[i] = MakeShell();
                    shells[i].transform.position = shot.firingPoint;
                    if (shot.weapon.flight == PropelledFlight.Ballistic)
                        PlanIndirect(i);
                    else
                        Ballistics.SolveLaunch(shot.firingPoint.x, shot.firingPoint.y, shot.firingPoint.z,
                            shot.burstPoint.x, shot.burstPoint.z, shot.weapon.burstHeightM,
                            shot.weapon.launchSpeedMS, shot.weapon.ballisticDrag,
                            out launchVx[i], out launchVy[i], out launchVz[i]);
                    flashes[i] = MakeFlash();
                    launched[i] = true;
                    flightT[i] = 0f;
                    PushLog(shot.laneName + ": " + shot.weapon.weaponName + " away");
                    continue;
                }
                if (shells[i] == null)
                    continue;
                if (shot.weapon.flight == PropelledFlight.Ballistic)
                {
                    flightT[i] += dt;
                    var path = paths[i];
                    shells[i].transform.position = path.Position(flightT[i] / path.duration);
                    if (flightT[i] >= path.duration)
                    {
                        ObserveImpact(shot);
                        Detonate(i, path.impact);
                        Destroy(shells[i]);
                        shells[i] = null;
                    }
                    continue;
                }
                var burstY = shot.weapon.burstHeightM;
                float nx, ny, nz, nvx, nvy, nvz;
                var p = shells[i].transform.position;
                Ballistics.Step(p.x, p.y, p.z, launchVx[i], launchVy[i], launchVz[i],
                    shot.weapon.ballisticDrag, dt,
                    out nx, out ny, out nz, out nvx, out nvy, out nvz);
                launchVx[i] = nvx;
                launchVy[i] = nvy;
                launchVz[i] = nvz;
                flightT[i] += dt;
                if ((burstY > 0f && ny <= burstY && nvy < 0f) || (burstY <= 0f && ny <= 0f))
                {
                    var crossing = Mathf.Clamp01((p.y - burstY) / (p.y - ny));
                    Detonate(i, new Vector3(Mathf.Lerp(p.x, nx, crossing), burstY,
                        Mathf.Lerp(p.z, nz, crossing)));
                    Object.Destroy(shells[i]);
                    shells[i] = null;
                    continue;
                }
                p.x = nx;
                p.y = ny;
                p.z = nz;
                shells[i].transform.position = p;
            }
            for (var i = 0; i < flashes.Length; i++)
            {
                if (flashAge[i] > flashLife)
                    continue;
                flashAge[i] += dt;
                if (flashAge[i] >= flashLife)
                {
                    flashes[i].SetActive(false);
                    flashAge[i] = float.MaxValue;
                }
            }
        }

        void Detonate(int shotIndex, Vector3 burst)
        {
            var shot = shots[shotIndex];
            var w = shot.weapon;
            var flash = flashes[shotIndex];
            flash.transform.position = burst;
            var r = Mathf.Max(w.craterRadiusM, w.lethalRadiusM * 0.5f, 1f);
            flash.transform.localScale = new Vector3(r * 2f, r, r * 2f);
            flash.SetActive(true);
            flashAge[shotIndex] = 0f;
            var killed = 0;
            var hit = 0;
            var firstTarget = compareCover ? shotIndex : 0;
            var endTarget = compareCover ? firstTarget + 1 : targets.Count;
            for (var i = firstTarget; i < endTarget; i++)
            {
                var t = targets[i];
                if (t == null || t.unit == null || t.dead)
                    continue;
                var up = t.unit.transform.position;
                var dx = up.x - burst.x;
                var dz = up.z - burst.z;
                var dist = Mathf.Sqrt(dx * dx + dz * dz);
                var def = t.unit.def;
                var exposure = new ExplosionExposure { blast = 1f, fragments = 1f };
                if (dist > w.craterRadiusM)
                {
                    var forward = t.unit.transform.forward;
                    exposure = ExplosionExposure.Sample(map, burst.x, burst.y, burst.z,
                        up.x, up.y, up.z, def.heightM, def.widthM, def.lengthM,
                        forward.x, forward.z, def.unitClass == "infantry",
                        def.HasAbility("frontal_armor"));
                }
                var burstHeight = compareCover ? w.burstHeightM : burst.y - up.y;
                var dmg = w.groundBurstProfile == GroundBurstProfile.Legacy
                    ? ExplosiveDamage.ResolveExposedDamage(w.lethalRadiusM, w.casualtyRadiusM,
                        w.casualtyDamage, w.maxDamage, burstHeight, w.purePressure,
                        w.craterRadiusM, dist, exposure.blast, exposure.fragments,
                        def.blastArmor, exposure.frontArmor, ref rng)
                    : ExplosiveDamage.ResolveGroundBurst(w.groundBurstProfile, w.lethalRadiusM,
                        w.casualtyRadiusM, w.casualtyDamage, w.maxDamage, burstHeight,
                        w.craterRadiusM, dist, exposure.blast, exposure.fragments,
                        def.blastArmor, def.directArmor, exposure.frontArmor, ref rng);
                if (compareCover)
                {
                    var result = shot.laneName + "  " + dmg.ToString("F1") + " damage"
                        + "  |  blast " + exposure.blast.ToString("P0")
                        + "  |  fragments " + exposure.fragments.ToString("P0");
                    PushLog(result);
                    Debug.Log(result);
                }
                if (dmg <= 0f)
                    continue;
                hit++;
                if (t.invulnerable)
                    continue;
                t.unit.TakeDamage(dmg);
                if (t.unit.health <= 0f)
                {
                    t.dead = true;
                    killed++;
                    if (t.unit.def.unitClass == "infantry")
                        killsInf++;
                    else
                        killsVeh++;
                    Object.Destroy(t.unit.gameObject);
                }
            }
            if (!compareCover)
            {
                var result = shot.laneName + ": " + w.weaponName + " hit " + hit + ", killed " + killed
                    + " (inf " + killsInf + " / veh " + killsVeh + " total)";
                PushLog(result);
                Debug.Log(result);
            }
        }

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(12f, 12f, 650f, 300f));
            GUILayout.Label(compareCover ? "EXPLOSION COVER (matched bursts)"
                : "EXPLOSIVES DEMO (inf " + killsInf + " / veh " + killsVeh + " killed)");
            for (var i = 0; i < logCount; i++)
            {
                if (!string.IsNullOrEmpty(log[i]))
                    GUILayout.Label(log[i]);
            }
            GUILayout.EndArea();
        }
    }
}
