using UnityEngine;

namespace OCP
{
    // Firing-range test driver: one infantryman engages a target at 300m, another
    // a target at 100m, using real weapon stats, fire-rate tickers, tracers,
    // and an on-screen shot log. Deterministic per lane: each lane owns an
    // XorShift stream seeded from `seed`, so identical seeds give identical
    // shot sequences every run (only log interleaving may vary with fps).
    public sealed class FiringRangeDriver : MonoBehaviour
    {
        [Header("Scenario (assigned by the scene builder)")]
        public DirectWeaponDef weapon;
        public Transform[] shooters = new Transform[4];
        public Transform[] targets = new Transform[4];
        [Tooltip("Same seed = same shots, hits, and damage every run.")]
        public uint seed = 1234;

        [Header("Presentation")]
        public float tracerLife = 0.8f;
        public float tracerWidth = 0.12f;
        public int tracerPoolSize = 32;

        // Pulse Rifle fallback if the weapon asset is missing.
        const float FallbackDamage = 19f;
        const float FallbackPeriod = 2f;
        const float FallbackAccuracy = 0.34f;
        const float FallbackMaxRange = 500f;

        const int LogSize = 48;

        int laneCount;
        XorShift[] rng;
        float[] nextShot;
        float clock;
        float aimSigma;
        int[] fired;
        int[] hits;
        float[] damage;
        float[] laneRange;

        CombatBody[] bodies;
        Unit[] bodyUnits;
        DirectShot[] shotBuf = new DirectShot[1];
        DirectHit[] hitBuf = new DirectHit[1];

        GameObject[] tracerObjects;
        Material[] tracerMaterials;
        float[] tracerAge;
        int tracerNext;

        string[] log = new string[LogSize];
        int logCount;

        void Start()
        {
            if (shooters == null || targets == null
                || shooters.Length != targets.Length || shooters.Length == 0)
            {
                Debug.LogError("OCP: firing range needs matching shooter/target arrays.");
                enabled = false;
                return;
            }
            laneCount = shooters.Length;
            rng = new XorShift[laneCount];
            nextShot = new float[laneCount];
            fired = new int[laneCount];
            hits = new int[laneCount];
            damage = new float[laneCount];
            laneRange = new float[laneCount];
            bodies = new CombatBody[2 * laneCount];
            bodyUnits = new Unit[2 * laneCount];
            var accuracy = weapon != null ? weapon.accuracy1m2At500M : FallbackAccuracy;
            aimSigma = DirectAim.SigmaFromAccuracy(accuracy);
            if (tracerLife <= 0f)
                tracerLife = 0.8f;
            var period = Period();
            for (var lane = 0; lane < laneCount; lane++)
            {
                if (shooters[lane] == null || targets[lane] == null)
                {
                    Debug.LogError("OCP: firing range lane " + lane + " is missing a transform.");
                    enabled = false;
                    return;
                }
                rng[lane] = new XorShift(XorShift.MixSeed(seed + (uint)lane));
                SetBody(lane, shooters[lane].position);
                SetBody(laneCount + lane, targets[lane].position);
                bodyUnits[lane] = shooters[lane].GetComponent<Unit>();
                bodyUnits[laneCount + lane] = targets[lane].GetComponent<Unit>();
                laneRange[lane] = (targets[lane].position - shooters[lane].position).magnitude;
                nextShot[lane] = lane * period / laneCount; // stagger lanes for a readable log
            }
            tracerObjects = new GameObject[tracerPoolSize];
            tracerMaterials = new Material[tracerPoolSize];
            tracerAge = new float[tracerPoolSize];
            var shader = Shader.Find("Standard")
                ?? Shader.Find("Universal Render Pipeline/Lit");
            var tint = DirectFireTracer.CurrentTracerColor(DirectFireDomain.Infantry);
            for (var i = 0; i < tracerPoolSize; i++)
            {
                var rod = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rod.name = "Tracer";
                rod.transform.SetParent(transform, false);
                if (shader != null)
                {
                    var material = new Material(shader);
                    material.color = tint;
                    rod.GetComponent<MeshRenderer>().sharedMaterial = material;
                }
                rod.SetActive(false);
                tracerObjects[i] = rod;
                tracerMaterials[i] = rod.GetComponent<MeshRenderer>().sharedMaterial;
                tracerAge[i] = float.MaxValue; // idle
            }
            PushLog("Firing range start — seed " + seed);
        }

        float Period()
        {
            return weapon != null ? weapon.secondsPerShot : FallbackPeriod;
        }

        void SetBody(int index, Vector3 pos)
        {
            CombatBody body;
            body.x = pos.x;
            body.z = pos.z;
            body.halfWidth = 0.5f;
            body.halfLength = 0.5f;
            body.topY = 2f;
            bodies[index] = body;
        }

        void Update()
        {
            clock += Time.deltaTime;
            var period = Period();
            for (var lane = 0; lane < laneCount; lane++)
            {
                if (clock >= nextShot[lane])
                {
                    Fire(lane);
                    nextShot[lane] += period;
                }
            }
            for (var i = 0; i < tracerPoolSize; i++)
            {
                if (tracerAge[i] > tracerLife)
                    continue;
                tracerAge[i] += Time.deltaTime;
                var f = 1f - tracerAge[i] / tracerLife;
                if (f <= 0f)
                {
                    tracerObjects[i].SetActive(false);
                    tracerAge[i] = float.MaxValue;
                    continue;
                }
                var rod = tracerObjects[i];
                var s = rod.transform.localScale;
                s.x = tracerWidth * f;
                s.y = tracerWidth * f;
                rod.transform.localScale = s;
            }
        }

        void Fire(int lane)
        {
            var from = shooters[lane].position + Vector3.up * 1.2f;
            var aim = targets[lane].position + Vector3.up * 1f;
            float ax, ay, az;
            DirectAim.DisperseAim(ref rng[lane],
                from.x, from.y, from.z, aim.x, aim.y, aim.z, aimSigma,
                out ax, out ay, out az);
            float dx, dy, dz;
            DirectFire.AimDirection(from.x, from.y, from.z, ax, ay, az,
                out dx, out dy, out dz);
            DirectShot shot;
            shot.ox = from.x;
            shot.oy = from.y;
            shot.oz = from.z;
            shot.dx = dx;
            shot.dy = dy;
            shot.dz = dz;
            shot.maxDistance = weapon != null ? weapon.maximumRangeM : FallbackMaxRange;
            shot.baseDamage = weapon != null ? weapon.damagePerHit : FallbackDamage;
            shot.excludeIndex = lane;
            shot.coverMultiplier = 1f;
            shot.domain = DirectFireDomain.Infantry;
            shotBuf[0] = shot;
            // All-infantry flat range: no armor, memories, heights, or crests.
            DirectFire.ResolveBrute(shotBuf, 1, bodies, bodies.Length, null, null, 0f,
                null, null, ref rng[lane], hitBuf);
            var hit = hitBuf[0];
            fired[lane]++;
            if (hit.bodyIndex >= 0)
            {
                hits[lane]++;
                damage[lane] += hit.damage;
                var victim = bodyUnits[hit.bodyIndex];
                if (victim != null)
                    victim.TakeDamage(hit.damage);
                PushLog("Lane " + (lane + 1) + ": HIT body " + hit.bodyIndex
                    + " for " + hit.damage.ToString("F1"));
            }
            else
            {
                PushLog("Lane " + (lane + 1) + ": MISS");
            }
            SpawnTracer(from, new Vector3(dx, dy, dz), hit.distance, shot.domain);
        }

        void SpawnTracer(Vector3 from, Vector3 dir, float distance, DirectFireDomain domain)
        {
            if (distance > 1000f)
                distance = 1000f;
            if (distance < 0.01f)
                distance = 0.01f;
            var i = tracerNext;
            tracerNext = (tracerNext + 1) % tracerPoolSize;
            // Re-tint per shot so a mid-run settings change applies at once.
            if (tracerMaterials[i] != null)
                tracerMaterials[i].color = DirectFireTracer.CurrentTracerColor(
                    domain, weapon != null ? weapon.tracerTint : default);
            var rod = tracerObjects[i];
            rod.transform.position = from + dir * (distance / 2f);
            rod.transform.LookAt(from + dir * distance);
            rod.transform.localScale = new Vector3(tracerWidth, tracerWidth, distance);
            rod.SetActive(true);
            tracerAge[i] = 0f;
        }

        void PushLog(string line)
        {
            log[logCount % LogSize] = line;
            logCount++;
            Debug.Log("OCP " + line);
        }

        void OnGUI()
        {
            GUI.contentColor = Color.black;
            var y = 10f;
            GUI.Label(new Rect(10f, y, 800f, 20f),
                "Firing range — seed " + seed + " — t=" + clock.ToString("F1") + "s");
            y += 22f;
            for (var lane = 0; lane < laneCount; lane++)
            {
                var acc = fired[lane] > 0 ? 100f * hits[lane] / fired[lane] : 0f;
                GUI.Label(new Rect(10f, y, 800f, 20f), "Lane " + (lane + 1)
                    + " (" + laneRange[lane].ToString("F0") + "m): fired " + fired[lane]
                    + " hits " + hits[lane] + " acc " + acc.ToString("F0") + "%"
                    + " dmg " + damage[lane].ToString("F0"));
                y += 22f;
            }
            y += 8f;
            var first = logCount > 14 ? logCount - 14 : 0;
            for (var i = first; i < logCount; i++)
            {
                GUI.Label(new Rect(10f, y, 1200f, 20f), log[i % LogSize]);
                y += 20f;
            }
        }
    }
}
