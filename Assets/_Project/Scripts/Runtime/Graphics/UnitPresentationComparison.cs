using System;
using UnityEngine;

namespace OCP
{
    public sealed class UnitPresentationComparison : MonoBehaviour
    {
        const int UnitsPerMode = 16;
        const int WarmupFrames = 30;
        const int SampleFrames = 120;
        public UnitDef infantry;
        public UnitDef vehicle;
        public UnitDef tank;
        public UnitDef mortar;
        public RtsCamera rtsCamera;

        GameObject billboards;
        GameObject blocks;
        readonly Transform[] mounts = new Transform[UnitsPerMode];
        readonly float[] tankSweepRates = new float[UnitsPerMode];
        readonly float[] samples = new float[SampleFrames];
        int phase;
        int frame;
        bool restoreCamera;
        string billboardTiming;
        string blockTiming;

        void Start()
        {
            // Centre the display in positive Sim coordinates, preserving the camera framing.
            var center = new Vector3(50f, 0f, 50f);
            transform.position = center;
            rtsCamera.focus += center;
            rtsCamera.minX += center.x;
            rtsCamera.maxX += center.x;
            rtsCamera.minZ += center.z;
            rtsCamera.maxZ += center.z;
            billboards = BuildGroup(false);
            blocks = BuildGroup(true);
            ShowComparison();
        }

        GameObject BuildGroup(bool texturedBlocks)
        {
            var group = new GameObject(texturedBlocks ? "3D models" : "Billboards");
            group.transform.SetParent(transform, false);
            for (var i = 0; i < UnitsPerMode; i++)
            {
                var column = i % 4;
                var def = column == 0 ? infantry : column == 1 ? vehicle
                    : column == 2 ? (tank != null ? tank : infantry) : (mortar != null ? mortar : vehicle);
                var row = i / 4;
                var position = new Vector3((column - 1.5f) * 6.5f, 0f, row * 9f - 13.5f);
                var friendly = row < 2;
                GameObject unit;
                if (!texturedBlocks)
                    unit = UnitFactory.SpawnBillboard(def, position, def.name);
                else if (def.prototypeVehicleShape != PrototypeVehicleShape.None)
                {
                    unit = UnitFactory.SpawnPrototypeVehicle(def, position, def.name, friendly, out mounts[i]);
                    if (def.prototypeVehicleShape == PrototypeVehicleShape.Tank && def.weapons.Count > 0
                        && def.weapons[0] is DirectWeaponDef cannon)
                        tankSweepRates[i] = def.DirectMountAt(0, cannon).freeTraverseDegS;
                }
                else
                    unit = UnitFactory.SpawnInfantry(def, position, def.name, friendly);
                unit.transform.SetParent(group.transform, false);
                var yaw = row % 2 == 0 ? 0f : Mathf.PI;
                unit.transform.localRotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);
                var view = unit.GetComponent<YawBillboard>();
                if (view != null)
                {
                    view.faceCamera = false;
                    view.subjectYaw = yaw;
                }
                TeamMarker.Attach(unit.transform, def, friendly);
            }
            return group;
        }

        // These are stationary, unarmed displays. Rebind at layout changes so
        // both timed passes can use the same camera and the same positions.
        void BindGroup(GameObject group)
        {
            var world = SimTerrainQueries.CreateFlatTerrainWorld(100, 100, 1234, UnitsPerMode, null);
            world.InitializeGameplay(new SimTerrainQueries(world, 100, 100), TerrainSpeedData.Load());
            var terrain = new TerrainSnapshots(world, 100, 100);
            rtsCamera.Terrain = terrain;
            for (int i = 0; i < UnitsPerMode; i++)
            {
                var view = group.transform.GetChild(i).GetComponent<Unit>();
                var position = view.transform.position;
                var args = ScenarioBootstrap.MovementArgs(view.def, i < 8 ? 0 : 1,
                    position.x, position.z, view.transform.eulerAngles.y * Mathf.Deg2Rad);
                view.BindSimulation(world, world.SpawnGameplayUnit(args), terrain);
            }
        }

        void ShowComparison()
        {
            billboards.transform.localPosition = new Vector3(-16f, 0f, 0f);
            blocks.transform.localPosition = new Vector3(16f, 0f, 0f);
            BindGroup(billboards);
            BindGroup(blocks);
            billboards.SetActive(true);
            blocks.SetActive(true);
        }

        void StartMeasurement()
        {
            UnitSelection.Clear();
            billboardTiming = null;
            blockTiming = null;
            restoreCamera = rtsCamera.enabled;
            rtsCamera.enabled = false;
            billboards.transform.localPosition = Vector3.zero;
            blocks.transform.localPosition = Vector3.zero;
            BindGroup(billboards);
            BindGroup(blocks);
            billboards.SetActive(true);
            blocks.SetActive(false);
            phase = 1;
            frame = 0;
        }

        void Update()
        {
            TeamMarker.UpdateColors();
            UnitFactory.UpdateTeamPanelColors();
            if (blocks != null && blocks.activeSelf)
            {
                for (var i = 0; i < mounts.Length; i++)
                    if (mounts[i] != null)
                    {
                        var yaw = tankSweepRates[i] > 0f
                            ? Mathf.PingPong(Time.unscaledTime * tankSweepRates[i] + i * 17f, 140f) - 70f
                            : Mathf.Sin(Time.unscaledTime + i) * 70f;
                        mounts[i].localRotation = Quaternion.Euler(0f, yaw, 0f);
                    }
            }
            if (phase == 0)
                return;
            if (frame >= WarmupFrames)
                samples[frame - WarmupFrames] = Time.unscaledDeltaTime * 1000f;
            frame++;
            if (frame < WarmupFrames + SampleFrames)
                return;

            var sum = 0f;
            for (var i = 0; i < samples.Length; i++)
                sum += samples[i];
            Array.Sort(samples);
            var result = (sum / samples.Length).ToString("F2") + " ms mean, "
                + samples[Mathf.CeilToInt(samples.Length * 0.95f) - 1].ToString("F2") + " ms p95";
            if (phase == 1)
            {
                billboardTiming = result;
                phase = 2;
                frame = 0;
                billboards.SetActive(false);
                blocks.SetActive(true);
                return;
            }
            blockTiming = result;
            Debug.Log("Unit presentation, " + UnitsPerMode + " units per mode, " + SampleFrames
                + " frames each, " + Screen.width + " x " + Screen.height
                + ", vSync " + QualitySettings.vSyncCount + ", camera distance " + rtsCamera.distance
                + " m. Billboards: "
                + billboardTiming + "; 3D models: " + blockTiming);
            phase = 0;
            rtsCamera.enabled = restoreCamera;
            ShowComparison();
        }

        void OnDisable()
        {
            if (phase != 0 && rtsCamera != null)
                rtsCamera.enabled = restoreCamera;
        }

        void OnGUI()
        {
            if (billboards == null)
                return;
            var panel = new Rect(10f, 10f, 535f, 112f);
            var e = Event.current;
            if (e.type == EventType.MouseDown && panel.Contains(e.mousePosition))
                RtsCamera.suppressEmptyClick = true;
            GUI.Box(panel, "Unit presentation");
            var enabledBefore = GUI.enabled;
            GUI.enabled = enabledBefore && phase == 0;
            if (GUI.Button(new Rect(20f, 38f, 90f, 26f), "Close"))
                SetCamera(48f);
            if (GUI.Button(new Rect(115f, 38f, 90f, 26f), "Tactical"))
                SetCamera(115f);
            if (GUI.Button(new Rect(210f, 38f, 180f, 26f), "Measure 16 per mode"))
                StartMeasurement();
            if (GUI.Button(new Rect(395f, 38f, 140f, 26f), "Save comparison"))
            {
                var name = "UnitPresentation_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + ".png";
                var path = System.IO.Path.Combine(Application.persistentDataPath, name);
                ScreenCapture.CaptureScreenshot(path);
                Debug.Log("Unit presentation screenshot: " + path);
            }
            GUI.enabled = enabledBefore;
            GUI.Label(new Rect(20f, 67f, 455f, 20f), "Billboards (left): " + (billboardTiming ?? "pending"));
            GUI.Label(new Rect(20f, 88f, 455f, 20f), "3D models (right): " + (blockTiming ?? "pending"));
        }

        void SetCamera(float distance)
        {
            rtsCamera.JumpTo(Vector3.zero);
            rtsCamera.distance = distance;
        }
    }
}
