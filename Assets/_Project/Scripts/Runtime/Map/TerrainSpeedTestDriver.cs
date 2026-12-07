using UnityEngine;

namespace OCP
{
    public sealed class TerrainSpeedTestDriver : MonoBehaviour
    {
        const int MapWidth = 1100;
        const int MapDepth = 400;
        public const float StartX = 45.5f;
        public const float FinishX = 1045.5f;
        const int LaneWidth = 48;
        const float StepSeconds = 1f / 30f;

        static readonly (string label, TerrainType ground, VegLevel vegetation, bool soft, bool wet)[] lanes =
        {
            ("Dry open ground", TerrainType.Even, VegLevel.None, false, false),
            ("Packed road", TerrainType.Road, VegLevel.None, false, false),
            ("Dry rocky ground", TerrainType.Rough, VegLevel.None, false, false),
            ("Light vegetation", TerrainType.Even, VegLevel.Light, false, false),
            ("Thick vegetation", TerrainType.Even, VegLevel.Thick, false, false),
            ("Wet soft ground", TerrainType.Even, VegLevel.None, true, true),
            ("Wet rough brush", TerrainType.Rough, VegLevel.Light, true, true),
            ("Shallow water (1 m)", TerrainType.Water1m, VegLevel.None, false, false)
        };

        public UnitDef[] units;
        public RtsCamera courseCamera;

        OrderBook[] orders;
        UnitTracker[] trackers;
        Transform[] views;
        float[] distance;
        float[] arrival;
        int remaining;
        int ticks;
        int rate = 1;
        bool paused;
        float accumulatedTime;

        public static MapData CreateMap()
        {
            var map = new MapData(MapWidth, MapDepth);
            for (var lane = 0; lane < lanes.Length; lane++)
            {
                var profile = lanes[lane];
                var firstZ = 8 + lane * LaneWidth;
                map.FillRect(0, firstZ, MapWidth - 1, firstZ + LaneWidth - 1, TerrainType.Impassable, 0);
                for (var z = firstZ + 2; z < firstZ + LaneWidth - 2; z++)
                {
                    for (var x = 0; x < MapWidth; x++)
                    {
                        map.SetCell(x, z, profile.ground, 0, profile.soft, profile.wet);
                        if (profile.vegetation != VegLevel.None)
                            map.SetOverlays(x, z, profile.ground == TerrainType.Rough, profile.vegetation, false);
                    }
                }
            }
            return map;
        }

        void Start()
        {
            var count = lanes.Length * units.Length;
            views = new Transform[count];
            distance = new float[count];
            arrival = new float[count];
            for (var lane = 0; lane < lanes.Length; lane++)
            {
                for (var unit = 0; unit < units.Length; unit++)
                {
                    var def = units[unit];
                    var view = def.prototypeVehicleShape == PrototypeVehicleShape.None
                        ? UnitFactory.SpawnTexturedBlock(def, Vector3.zero, def.name, true)
                        : UnitFactory.SpawnPrototypeVehicle(def, Vector3.zero, def.name, true, out _);
                    view.transform.SetParent(transform, false);
                    views[lane * units.Length + unit] = view.transform;
                }
            }
            Restart();
        }

        void Restart()
        {
            var map = CreateMap();
            remaining = views.Length;
            ticks = 0;
            accumulatedTime = 0f;
            trackers = new UnitTracker[views.Length];
            orders = new OrderBook[views.Length];
            for (var i = 0; i < views.Length; i++)
            {
                var def = units[i % units.Length];
                var z = 8f + (i / units.Length) * LaneWidth + (i % units.Length + 0.5f) * LaneWidth / units.Length;
                var radius = Mathf.Max(def.widthM, def.lengthM) * 0.5f;
                var yaw = Mathf.PI * 0.5f;
                var tracker = new UnitTracker(1, 0f, z - 5f, 10f, MapWidth / 10, 1);
                var flow = new FlowField(0f, z - 5f, 10f, MapWidth / 10, 1);
                var book = new OrderBook(1, map, tracker, flow, 1234u, null, TerrainSpeedData.Load());
                trackers[i] = tracker;
                orders[i] = book;
                var id = tracker.Add(StartX, z, yaw, radius);
                distance[i] = 0f;
                arrival[i] = 0f;
                book.Spawn(id, new SpawnArgs
                {
                    x = StartX, z = z, yaw = yaw, radius = radius, hp = def.health, topY = def.heightM,
                    domain = def.prototypeVehicleShape == PrototypeVehicleShape.None
                        ? DirectFireDomain.Infantry : DirectFireDomain.Vehicle,
                    locomotion = def.Locomotion, topSpeed = def.topSpeedForwardMS,
                    forwardAcceleration = def.accelerationForwardMS2, braking = def.brakingMS2,
                    turnRadius = def.turnRadiusM, rotRadS = def.rotationDegS * Mathf.Deg2Rad
                });
                book.SetMove(id, FinishX, z);
                views[i].SetPositionAndRotation(new Vector3(StartX, 0f, z), Quaternion.Euler(0f, 90f, 0f));
            }
        }

        void FixedUpdate()
        {
            if (paused || remaining == 0)
                return;
            accumulatedTime += Time.fixedDeltaTime * rate;
            while (accumulatedTime >= StepSeconds && remaining > 0)
            {
                accumulatedTime -= StepSeconds;
                Step();
            }
        }

        void Step()
        {
            var time = ++ticks * StepSeconds;
            for (var i = 0; i < views.Length; i++)
            {
                if (arrival[i] > 0f)
                    continue;
                var book = orders[i];
                book.Tick(StepSeconds, time);
                const int id = 0;
                if (!trackers[i].TryGet(id, out var pose))
                    continue;
                distance[i] = pose.x - StartX;
                views[i].SetPositionAndRotation(new Vector3(pose.x, book.BaseY(id), pose.z),
                    Quaternion.Euler(0f, pose.yaw * Mathf.Rad2Deg, 0f));
                if (book.GetOrder(id) == UnitOrder.Idle)
                {
                    arrival[i] = time;
                    remaining--;
                }
            }
        }

        void OnGUI()
        {
            if (orders == null)
                return;
            GUILayout.BeginArea(new Rect(12f, 12f, 675f, 320f), GUI.skin.box);
            GUILayout.Label($"1 km terrain speed test   |   {ticks * StepSeconds:F1} s simulated   |   {views.Length - remaining}/{views.Length} finished");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(paused ? "Resume" : "Pause")) paused = !paused;
            if (GUILayout.Button("Restart")) Restart();
            foreach (var option in new[] { 1, 4, 10 })
            {
                if (GUILayout.Toggle(rate == option, option + "x", GUI.skin.button)) rate = option;
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Terrain (click to focus)", GUILayout.Width(155f));
            foreach (var label in new[] { "Infantry", "Pulsar Buggy", "Iron Curtain", "Mortar Carrier" })
                GUILayout.Label(label, GUILayout.Width(120f));
            GUILayout.EndHorizontal();
            for (var lane = 0; lane < lanes.Length; lane++)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(lanes[lane].label, GUILayout.Width(155f)))
                {
                    courseCamera.focus = new Vector3((StartX + FinishX) * 0.5f, 0f, 8f + (lane + 0.5f) * LaneWidth);
                    courseCamera.distance = 780f;
                }
                for (var unit = 0; unit < units.Length; unit++)
                {
                    var i = lane * units.Length + unit;
                    var result = arrival[i] > 0f
                        ? $"{arrival[i]:F1} s / {distance[i] / arrival[i]:F2} m/s"
                        : $"{distance[i]:F0} m";
                    GUILayout.Label(result, GUILayout.Width(120f));
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("Finished cells show arrival time and mean speed, including acceleration and braking.");
            GUILayout.EndArea();
        }
    }
}
