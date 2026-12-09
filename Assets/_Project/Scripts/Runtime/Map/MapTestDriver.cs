using Sim.Content;
using Sim.Runner;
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

        CompositeTerrain map;
        UnitTracker tracker;
        int[] queryBuf = new int[128];
        int neighbors;
        SpeedLanePresentation speedTest;

        public bool SpeedCourseReady => speedTest != null;
        public float LaneArrivalSeconds(int lane) => speedTest?.Arrival(lane) ?? 0f;
        public void CompleteSpeedValidation() => speedTest.CompleteForVerification();

        void Start()
        {
            map = new CompositeTerrain(200, 200);
            MapPresets.PaintDemo(map);
            var count = units != null ? units.Length : 0;
            tracker = new UnitTracker(count > 0 ? count : 1, 0f, 0f, 4f, 50, 50);
            for (var i = 0; i < count; i++)
                tracker.Add(units[i].position.x, units[i].position.z, 0f, 0.5f);
            if (speedTestDef == null || speedTestViews == null || speedTestViews.Length != 2)
                return;
            var costs = SpeedLanePresentation.LoadCosts();
            var lanes = new SpeedLane[2];
            for (var lane = 0; lane < lanes.Length; lane++)
            {
                var profile = new TerrainProfile(lane == 0 ? GroundKind.Road : GroundKind.Rough);
                lanes[lane] = SpeedLanePresentation.Lane(speedTestDef, speedTestViews[lane].position,
                    MapPresets.SpeedLaneEndX, costs, profile);
            }
            speedTest = new SpeedLanePresentation(lanes, 20000, 20000, speedTestViews);
        }

        void FixedUpdate() => speedTest?.Advance(Time.fixedDeltaTime);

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
            float arrived = speedTest.Arrival(lane);
            return arrived > 0f ? arrived.ToString("F2") + " s"
                : speedTest.Elapsed.ToString("F2") + " s (moving)";
        }
    }
}
