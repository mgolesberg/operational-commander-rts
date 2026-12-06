using UnityEngine;

namespace OCP
{
    // Map test-scene driver: replays the demo paint at runtime (same code
    // the builder used), registers the spawned infantry in a tracker, and
    // shows a live proximity readout. Flow-following movement integration
    // comes later.
    public sealed class MapTestDriver : MonoBehaviour
    {
        public Transform[] units;

        MapData map;
        UnitTracker tracker;
        int[] queryBuf = new int[128];
        int neighbors;

        void Start()
        {
            map = new MapData(200, 200);
            MapPresets.PaintDemo(map);
            var count = units != null ? units.Length : 0;
            tracker = new UnitTracker(count > 0 ? count : 1, 0f, 0f, 4f, 50, 50);
            for (var i = 0; i < count; i++)
                tracker.Add(units[i].position.x, units[i].position.z, 0f, 0.5f);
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
            GUI.contentColor = Color.black;
            GUI.Label(new Rect(10f, 10f, 800f, 20f),
                "Map test — units " + tracker.Count
                + ", neighbors of unit 0 in 20m: " + neighbors);
        }
    }
}
