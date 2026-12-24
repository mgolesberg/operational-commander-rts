using Sim.Core;
using UnityEngine;

namespace OCP
{
    // Each fixed-step lane has an independent deterministic gameplay world.
    public sealed class FiringRangeDriver : MonoBehaviour
    {
        [Header("Scenario (assigned by the scene builder)")]
        public DirectWeaponDef weapon;
        public Transform[] shooters = new Transform[4];
        public Transform[] targets = new Transform[4];
        [Tooltip("Zero-based lane for the 40%-health versus fresh exchange.")]
        public int woundedExchangeLane = -1;
        [Tooltip("Same seed = same shots, hits, and damage every run.")]
        public uint seed = 1234;

        [Header("Presentation")]
        public float tracerLife = 0.8f;
        public float tracerWidth = 0.24f;
        public int tracerPoolSize = 32;

        const int LogSize = 48;
        int laneCount;
        MatchRunner[] runners;
        Unit[] victims;
        float clock;
        int[] fired;
        int[] hits;
        float[] damage;
        float[] laneRange;
        public int ReturnShots { get; private set; }

        public int LaneCount => laneCount;
        public int Shots(int lane) => fired[lane];

        GameObject[] tracerObjects;
        Material[] tracerMaterials;
        float[] tracerAge;
        int tracerNext;

        string[] log = new string[LogSize];
        int logCount;

        void Start()
        {
            if (weapon == null || shooters == null || targets == null
                || shooters.Length != targets.Length || shooters.Length == 0)
            {
                Debug.LogError("OCP: firing range needs a weapon and matching shooter/target arrays.");
                enabled = false;
                return;
            }
            laneCount = shooters.Length;
            runners = new MatchRunner[laneCount];
            victims = new Unit[laneCount];
            fired = new int[laneCount];
            hits = new int[laneCount];
            damage = new float[laneCount];
            laneRange = new float[laneCount];
            if (tracerLife <= 0f)
                tracerLife = 0.8f;
            for (var lane = 0; lane < laneCount; lane++)
            {
                if (shooters[lane] == null || targets[lane] == null)
                {
                    Debug.LogError("OCP: firing range lane " + lane + " is missing a transform.");
                    enabled = false;
                    return;
                }
                var world = SimTerrainQueries.CreateFlatTerrainWorld(1000, 1000, seed + (uint)lane, 2, null);
                world.InitializeGameplay(new SimTerrainQueries(world, 1000, 1000), TerrainSpeedData.Load());
                var terrain = new TerrainSnapshots(world, 1000, 1000);
                var shooter = shooters[lane].GetComponent<Unit>();
                var target = victims[lane] = targets[lane].GetComponent<Unit>();
                Vector3 origin = shooters[lane].position, goal = targets[lane].position;
                var args = ScenarioBootstrap.MovementArgs(shooter.def, 0, origin.x, origin.z,
                    Mathf.Atan2(goal.x - origin.x, goal.z - origin.z));
                args.slots = new[] { ScenarioBootstrap.WeaponSlot(shooter.def, 0, weapon, 1) };
                bool exchange = lane == woundedExchangeLane;
                var dummy = ScenarioBootstrap.MovementArgs(target.def, 1, goal.x, goal.z, Mathf.PI);
                if (exchange)
                {
                    int RangeWeaponId(WeaponDef candidate) => candidate == weapon ? 1 : 0;
                    ScenarioBootstrap.ApplyArmor(ref args, shooter.def, RangeWeaponId);
                    ScenarioBootstrap.ApplyArmor(ref dummy, target.def, RangeWeaponId);
                    dummy.slots = new[] { ScenarioBootstrap.WeaponSlot(target.def, 0, weapon, 1) };
                }
                shooter.BindSimulation(world, world.SpawnGameplayUnit(args, exchange ? args.hp * 2 / 5 : (int?)null), terrain);
                target.BindSimulation(world, world.SpawnGameplayUnit(dummy), terrain);
                laneRange[lane] = (goal - origin).magnitude;
                var runner = runners[lane] = new MatchRunner(world);
                int index = lane;
                runner.AfterTick += _ => ConsumeShots(index);
                if (lane == 0 && Camera.main != null && Camera.main.TryGetComponent(out RtsCamera camera))
                    camera.Terrain = terrain;
            }
            tracerObjects = new GameObject[tracerPoolSize];
            tracerMaterials = new Material[tracerPoolSize];
            tracerAge = new float[tracerPoolSize];
            var shader = DirectFireTracer.TracerShader();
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

        void Update()
        {
            clock += Time.deltaTime;
            for (int lane = 0; lane < laneCount; lane++)
                runners[lane].Advance(Time.deltaTime);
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

        void ConsumeShots(int lane)
        {
            var shots = runners[lane].Orders.FiredShots;
            if (shots.Count == 0) return;
            if (lane == woundedExchangeLane)
            {
                var wounded = shooters[lane].GetComponent<Unit>();
                var fresh = victims[lane];
                foreach (var shot in shots)
                {
                    if (shot.shooterId == wounded.unitId) fired[lane]++;
                    else ReturnShots++;
                    DrawTracer(shot);
                }
                if (wounded.CurrentHealth <= 0f) wounded.gameObject.SetActive(false);
                if (fresh.CurrentHealth <= 0f) fresh.gameObject.SetActive(false);
                PushLog(ExchangeSummary(wounded, fresh));
                return;
            }
            var target = victims[lane];
            float total = target.CurrentMaxHealth - target.CurrentHealth;
            if (target.CurrentHealth <= 0)
            {
                target.selected = false;
                target.gameObject.SetActive(false);
            }
            float dealt = total - damage[lane];
            damage[lane] = total;
            fired[lane] += shots.Count;
            if (dealt > 0) hits[lane]++;
            PushLog("Lane " + (lane + 1) + (dealt > 0 ? " HIT for " + dealt.ToString("F1") : " MISS"));
            foreach (var shot in shots)
                DrawTracer(shot);
        }

        void DrawTracer(FiredShot shot) =>
            SpawnTracer(new Vector3(shot.ox, shot.oy, shot.oz), new Vector3(shot.dx, shot.dy, shot.dz),
                shot.dist, shot.domain);

        string ExchangeSummary(Unit wounded, Unit fresh) =>
            $"{laneRange[woundedExchangeLane]:0} m exchange | Wounded {wounded.CurrentHealth:0.##} HP, {Shots(woundedExchangeLane)} shots" +
            $" | Fresh {fresh.CurrentHealth:0.##} HP, {ReturnShots} shots";

        void SpawnTracer(Vector3 from, Vector3 dir, float distance, DirectFireDomain domain)
        {
            // Draw the full resolved travel: hit, weapon range, or the 4000 m sky ceiling.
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
            if (runners == null)
                return;
            GUI.contentColor = Color.black;
            var y = 10f;
            GUI.Label(new Rect(10f, y, 800f, 20f),
                "Firing range — seed " + seed + " — t=" + clock.ToString("F1") + "s");
            y += 22f;
            // The lane runners step in lockstep. Add their averages for the whole range.
            double averageTickMilliseconds = 0;
            double rollingAverageTickMilliseconds = 0;
            foreach (var runner in runners)
            {
                averageTickMilliseconds += runner.AverageTickMilliseconds;
                rollingAverageTickMilliseconds += runner.RollingAverageTickMilliseconds;
            }
            MatchPresentation.DrawAverageTick(10f, y, averageTickMilliseconds, rollingAverageTickMilliseconds);
            y += 44f;
            for (var lane = 0; lane < laneCount; lane++)
            {
                if (lane == woundedExchangeLane)
                {
                    GUI.Label(new Rect(10f, y, 800f, 20f),
                        ExchangeSummary(shooters[lane].GetComponent<Unit>(), victims[lane]));
                    y += 22f;
                    continue;
                }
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
