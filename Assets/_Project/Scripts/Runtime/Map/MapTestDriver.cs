using UnityEngine;

namespace OCP
{
    // Map test-scene driver: replays the demo paint at runtime (same code
    // the builder used), registers the spawned infantry in a tracker, and
    // shows a live proximity readout and two timed movement orders.
    public sealed class MapTestDriver : MonoBehaviour
    {
        public Transform[] units;
        public UnitDef speedTestDef;
        public Transform[] speedTestViews;

        MapData map;
        UnitTracker tracker;
        int[] queryBuf = new int[128];
        int neighbors;
        OrderBook speedTest;
        UnitTracker speedTracker;
        float elapsed;
        readonly int[] speedTestIds = new int[2];
        readonly float[] arrival = new float[2];

        void Start()
        {
            map = new MapData(200, 200);
            MapPresets.PaintDemo(map);
            var count = units != null ? units.Length : 0;
            tracker = new UnitTracker(count > 0 ? count : 1, 0f, 0f, 4f, 50, 50);
            for (var i = 0; i < count; i++)
                tracker.Add(units[i].position.x, units[i].position.z, 0f, 0.5f);
            if (speedTestDef == null || speedTestViews == null || speedTestViews.Length != 2)
                return;
            speedTracker = new UnitTracker(2, 0f, 0f, 8f, 25, 25);
            speedTest = new OrderBook(2, map, speedTracker, new FlowField(0f, 0f, 10f, 20, 20),
                1234u, null, TerrainSpeedData.Load());
            for (var lane = 0; lane < 2; lane++)
            {
                var position = speedTestViews[lane].position;
                var yaw = Mathf.PI / 2f;
                var radius = Mathf.Max(speedTestDef.widthM, speedTestDef.lengthM) / 2f;
                var id = speedTracker.Add(position.x, position.z, yaw, radius);
                speedTestIds[lane] = id;
                speedTest.Spawn(id, new SpawnArgs
                {
                    x = position.x, z = position.z, yaw = yaw, radius = radius,
                    hp = speedTestDef.health, topY = speedTestDef.heightM,
                    domain = DirectFireDomain.Vehicle, locomotion = speedTestDef.Locomotion,
                    topSpeed = speedTestDef.topSpeedForwardMS, turnRadius = speedTestDef.turnRadiusM,
                    forwardAcceleration = speedTestDef.accelerationForwardMS2,
                    braking = speedTestDef.brakingMS2,
                    rotRadS = speedTestDef.rotationDegS * Mathf.Deg2Rad
                });
                speedTest.SetMove(id, MapPresets.SpeedLaneEndX, position.z);
            }
        }

        void FixedUpdate()
        {
            if (speedTest == null || (arrival[0] > 0f && arrival[1] > 0f))
                return;
            elapsed += Time.fixedDeltaTime;
            speedTest.Tick(Time.fixedDeltaTime, elapsed);
            for (var lane = 0; lane < speedTestIds.Length; lane++)
            {
                var id = speedTestIds[lane];
                TrackedUnit pose;
                if (speedTracker.TryGet(id, out pose))
                {
                    speedTestViews[lane].SetPositionAndRotation(new Vector3(pose.x, speedTest.BaseY(id), pose.z),
                        Quaternion.Euler(0f, pose.yaw * Mathf.Rad2Deg, 0f));
                }
                if (arrival[lane] == 0f && speedTest.GetOrder(id) == UnitOrder.Idle)
                    arrival[lane] = elapsed;
            }
        }

        void Update()
        {
            tracker.Rebuild();
            neighbors = 0;
            if (tracker.Count > 0)
            {
                var u = tracker.Slot(0);
                neighbors = tracker.Query(u.x, u.z, 20f, queryBuf, queryBuf.Length);
            }
        }

        void OnGUI()
        {
            if (tracker == null)
                return;
            GUI.contentColor = Color.black;
            GUI.Label(new Rect(10f, 10f, 800f, 20f),
                "Map test — units " + tracker.Count
                + ", neighbors of unit 0 in 20m: " + neighbors);
            if (speedTest != null)
            {
                GUI.Label(new Rect(10f, 32f, 800f, 20f), "60 m Move orders    Road: "
                    + LaneTime(0) + "    Rough: " + LaneTime(1));
            }
        }

        string LaneTime(int lane)
        {
            return arrival[lane] > 0f ? arrival[lane].ToString("F2") + " s"
                : elapsed.ToString("F2") + " s (moving)";
        }
    }
}
