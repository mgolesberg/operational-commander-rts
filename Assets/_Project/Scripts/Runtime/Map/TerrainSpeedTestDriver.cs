using Sim.Content;
using Sim.Runner;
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

        SpeedLanePresentation course;
        Transform[] views;
        int rate = 1;
        bool paused;

        public bool SpeedCourseReady => course != null;
        public int LaneUnitCount => views?.Length ?? 0;
        public float LaneArrivalSeconds(int index) => course?.Arrival(index) ?? 0f;
        public void CompleteSpeedValidation() => course.CompleteForVerification();
        public void RestartSpeedValidation() => Restart();

        public static CompositeTerrain CreateMap()
        {
            var map = new CompositeTerrain(MapWidth, MapDepth);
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
            for (var lane = 0; lane < lanes.Length; lane++)
            {
                for (var unit = 0; unit < units.Length; unit++)
                {
                    var def = units[unit];
                    var view = UnitFactory.Spawn(def, Vector3.zero, def.name);
                    view.transform.SetParent(transform, false);
                    views[lane * units.Length + unit] = view.transform;
                }
            }
            Restart();
        }

        void Restart()
        {
            var costs = SpeedLanePresentation.LoadCosts();
            var specs = new SpeedLane[views.Length];
            for (var i = 0; i < views.Length; i++)
            {
                var def = units[i % units.Length];
                var lane = lanes[i / units.Length];
                var z = 8f + (i / units.Length) * LaneWidth + (i % units.Length + 0.5f) * LaneWidth / units.Length;
                var ground = lane.ground switch
                {
                    TerrainType.Road => GroundKind.Road,
                    TerrainType.Rough => GroundKind.Rough,
                    TerrainType.Water1m => GroundKind.Water1m,
                    _ => GroundKind.Even
                };
                specs[i] = SpeedLanePresentation.Lane(def, new Vector3(StartX, 0f, z), FinishX, costs,
                    new TerrainProfile(ground, (Vegetation)lane.vegetation, lane.soft, lane.wet));
            }
            course = new SpeedLanePresentation(specs, MapWidth * 100, MapDepth * 100, views);
        }

        void FixedUpdate()
        {
            if (!paused) course?.Advance(Time.fixedDeltaTime * rate);
        }

        void OnGUI()
        {
            if (course == null)
                return;
            GUILayout.BeginArea(new Rect(12f, 12f, 675f, 320f), GUI.skin.box);
            GUILayout.Label($"1 km terrain speed test   |   {course.Elapsed:F1} s simulated   |   {views.Length - course.Remaining}/{views.Length} finished");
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
                    float arrival = course.Arrival(i);
                    float distance = course.X(i) - StartX;
                    var result = arrival > 0f
                        ? $"{arrival:F1} s / {distance / arrival:F2} m/s"
                        : $"{distance:F0} m";
                    GUILayout.Label(result, GUILayout.Width(120f));
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("Finished cells show arrival time and mean speed, including acceleration and braking.");
            GUILayout.EndArea();
        }
    }
}
