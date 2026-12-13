using System.Collections.Generic;
using Sim.Core;
using UnityEngine;

namespace OCP
{
    internal sealed class MatchPresentation : System.IDisposable
    {
        readonly ScenarioBootstrap scene;
        readonly Simulation world;
        readonly GameObject[] views;
        readonly GameObject[] cellMarkers;
        readonly Unit[] units;
        readonly Transform[] prototypeMounts;
        readonly UnitLocomotionView[] locomotionViews;
        readonly List<int> spawnedIds = new List<int>();
        readonly Dictionary<int, Color> tracerTints = new Dictionary<int, Color>();
        readonly float[] prevX, prevZ, prevBaseY, prevYaw;
        readonly bool[] hasPrev;

        GameObject[] tracerObjects;
        Material[] tracerMaterials;
        float[] tracerAge;
        float[] tracerBaseWidth;
        int tracerNext;

        internal Unit[] Units => units;
        internal IndirectBattery Battery { get; private set; }
        IGameplayOrderView Sim => world.Gameplay;

        internal MatchPresentation(ScenarioBootstrap scene, Simulation world)
        {
            this.scene = scene;
            this.world = world;
            int capacity = world.Capacity;
            views = new GameObject[capacity];
            cellMarkers = new GameObject[capacity];
            units = new Unit[capacity];
            prototypeMounts = new Transform[capacity];
            locomotionViews = new UnitLocomotionView[capacity];
            prevX = new float[capacity];
            prevZ = new float[capacity];
            prevBaseY = new float[capacity];
            prevYaw = new float[capacity];
            hasPrev = new bool[capacity];
            BuildTracers();
        }

        internal void SpawnView(int id, UnitDef def, int side, float x, float z)
        {
            var position = new Vector3(x, Sim.BaseY(id), z);
            var go = UnitFactory.Spawn(def, position, def.name + "_" + id, side == scene.playerSide,
                out prototypeMounts[id]);
            var unit = go.GetComponent<Unit>();
            unit.BindSimulation(world, id);
            TeamMarker.Attach(go.transform, def, side == scene.playerSide);
            views[id] = go;
            units[id] = unit;
            locomotionViews[id] = go.GetComponentInChildren<UnitLocomotionView>();
            if (scene.scenario == ScenarioBootstrap.DemoScenario.TrenchRat)
                cellMarkers[id] = BuildCellMarker(id);
            spawnedIds.Add(id);
        }

        internal void EnsureBattery() => Battery ??= new IndirectBattery(scene.Terrain, world);
        internal void SetTracerTint(int weapon, Color tint) => tracerTints.Add(weapon, tint);

        internal void ConsumeTick(float clock)
        {
            Battery?.Tick(clock);
            SpawnFiredTracers();
        }

        internal void Render(float blend)
        {
            SyncViews(blend);
            TickTracers();
        }

        public void Dispose()
        {
            Battery?.Dispose();
            foreach (var view in views)
                if (view != null) Object.Destroy(view);
            foreach (var marker in cellMarkers)
                if (marker != null) Object.Destroy(marker);
            foreach (var tracer in tracerObjects)
                if (tracer != null) Object.Destroy(tracer);
            foreach (var material in tracerMaterials)
                if (material != null) Object.Destroy(material);
        }

        internal void CapturePrevPositions()
        {
            for (var i = 0; i < spawnedIds.Count; i++)
            {
                var id = spawnedIds[i];
                if (!world.TryGetUnit((uint)id, out var snapshot) || snapshot.Health == 0)
                    continue;
                prevX[id] = snapshot.X * 0.01f;
                prevZ[id] = snapshot.Y * 0.01f;
                prevBaseY[id] = snapshot.Z * 0.01f;
                prevYaw[id] = YawRadians(snapshot);
                hasPrev[id] = true;
            }
        }

        static float YawRadians(UnitSnapshot snapshot) => snapshot.Yaw * (2f * Mathf.PI / 65536f);

        // Small flat quad marking the 1m cell a unit stands on (snapped
        // in SyncViews). TrenchRat only: verifies team movement.
        GameObject BuildCellMarker(int id)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.name = "CellMarker_" + id;
            marker.transform.SetParent(scene.transform, false);
            Object.Destroy(marker.GetComponent<Collider>());
            marker.transform.localScale = new Vector3(0.9f, 0.06f, 0.9f);
            var mat = MarkerMaterial();
            var renderer = marker.GetComponent<MeshRenderer>();
            if (renderer != null && mat != null)
                renderer.sharedMaterial = mat;
            return marker;
        }

        static Material markerMaterial;
        static bool markerMaterialTried;

        static Material MarkerMaterial()
        {
            if (!markerMaterialTried)
            {
                markerMaterialTried = true;
                var shader = Shader.Find("Standard")
                    ?? Shader.Find("Universal Render Pipeline/Lit");
                if (shader != null)
                {
                    markerMaterial = new Material(shader);
                    markerMaterial.color = Color.yellow;
                }
            }
            return markerMaterial;
        }

        void SyncViews(float blend)
        {
            for (var i = 0; i < spawnedIds.Count; i++)
            {
                var id = spawnedIds[i];
                var view = views[id];
                if (view == null)
                    continue;
                if (!world.TryGetUnit((uint)id, out var snapshot) || snapshot.Health == 0)
                {
                    Object.Destroy(view);
                    views[id] = null;
                    prototypeMounts[id] = null;
                    locomotionViews[id] = null;
                    units[id] = null;
                    hasPrev[id] = false;
                    if (cellMarkers[id] != null)
                    {
                        Object.Destroy(cellMarkers[id]);
                        cellMarkers[id] = null;
                    }
                    continue;
                }
                var inside = snapshot.IsInside;
                if (inside)
                    units[id].selected = false;
                view.SetActive(!inside);
                float ix = snapshot.X * 0.01f;
                float iz = snapshot.Y * 0.01f;
                float iy = snapshot.Z * 0.01f;
                float iyaw = YawRadians(snapshot);
                if (hasPrev[id] && blend > 0f)
                {
                    ix = Mathf.Lerp(prevX[id], ix, blend);
                    iz = Mathf.Lerp(prevZ[id], iz, blend);
                    iy = Mathf.Lerp(prevBaseY[id], iy, blend);
                    var delta = Mathf.Repeat(iyaw - prevYaw[id] + Mathf.PI, Mathf.PI * 2f) - Mathf.PI;
                    iyaw = prevYaw[id] + delta * blend;
                }
                else if (!hasPrev[id])
                {
                    prevX[id] = ix;
                    prevZ[id] = iz;
                    prevBaseY[id] = iy;
                    prevYaw[id] = iyaw;
                    hasPrev[id] = true;
                }
                view.transform.position = new Vector3(ix, iy, iz);
                if (cellMarkers[id] != null)
                    cellMarkers[id].transform.position = new Vector3(
                        Mathf.Floor(ix) + 0.5f, iy + 0.08f, Mathf.Floor(iz) + 0.5f);
                var kneeling = Sim.IsKneeling(id);
                view.transform.rotation = Quaternion.Euler(0f, iyaw * Mathf.Rad2Deg, 0f);
                if (prototypeMounts[id] != null)
                    SyncPrototypeMount(id, iyaw);
                if (locomotionViews[id] != null)
                    locomotionViews[id].SetKneeling(kneeling);
            }
        }

        void SpawnFiredTracers()
        {
            if (tracerObjects.Length == 0)
                return;
            var fired = Sim.FiredShots;
            for (var i = 0; i < fired.Count; i++)
            {
                var shot = fired[i];
                var distance = shot.dist;
                if (distance > 1000f)
                    distance = 1000f;
                if (distance < 0.01f)
                    distance = 0.01f;
                var slot = tracerNext;
                tracerNext = (tracerNext + 1) % tracerObjects.Length;
                if (tracerMaterials[slot] != null)
                {
                    tracerTints.TryGetValue(shot.weaponId, out var tint);
                    tracerMaterials[slot].color = DirectFireTracer.CurrentTracerColor(shot.domain, tint);
                }
                var rod = tracerObjects[slot];
                var from = new Vector3(shot.ox, shot.oy, shot.oz);
                var dir = new Vector3(shot.dx, shot.dy, shot.dz);
                rod.transform.position = from + dir * (distance / 2f);
                rod.transform.LookAt(from + dir * distance);
                var w = scene.tracerWidth * (shot.damage >= scene.heavyTracerDamage ? scene.heavyTracerScale : 1f);
                rod.transform.localScale = new Vector3(w, w, distance);
                rod.SetActive(true);
                tracerAge[slot] = 0f;
                tracerBaseWidth[slot] = w;
            }
        }

        void TickTracers()
        {
            for (var i = 0; i < tracerObjects.Length; i++)
            {
                if (tracerAge[i] > scene.tracerLife)
                    continue;
                tracerAge[i] += Time.deltaTime;
                var f = 1f - tracerAge[i] / scene.tracerLife;
                if (f <= 0f)
                {
                    tracerObjects[i].SetActive(false);
                    tracerAge[i] = float.MaxValue;
                    continue;
                }
                var rod = tracerObjects[i];
                var s = rod.transform.localScale;
                s.x = tracerBaseWidth[i] * f;
                s.y = tracerBaseWidth[i] * f;
                rod.transform.localScale = s;
            }
        }

        void BuildTracers()
        {
            int capacity = Mathf.Max(0, scene.tracerPoolSize);
            tracerObjects = new GameObject[capacity];
            tracerMaterials = new Material[capacity];
            tracerAge = new float[capacity];
            tracerBaseWidth = new float[capacity];
            var shader = Shader.Find("Standard")
                ?? Shader.Find("Universal Render Pipeline/Lit");
            for (var i = 0; i < capacity; i++)
            {
                var rod = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rod.name = "Tracer";
                rod.transform.SetParent(scene.transform, false);
                if (shader != null)
                    rod.GetComponent<MeshRenderer>().sharedMaterial = new Material(shader);
                rod.SetActive(false);
                tracerObjects[i] = rod;
                tracerMaterials[i] = rod.GetComponent<MeshRenderer>().sharedMaterial;
                tracerAge[i] = float.MaxValue; // idle
            }
        }

        void SyncPrototypeMount(int id, float hullYaw)
        {
            var yaw = Sim.VisualMountYaw(id, 0, hullYaw);
            if (units[id].def.prototypeVehicleShape == PrototypeVehicleShape.MortarCarrier && Battery != null)
            {
                var slot = Battery.At(id, 0);
                if (slot != null && Sim.TryGetIndirectFireOrder(id, out float x, out float z, out int target))
                {
                    var point = new Vector3(x, 0f, z);
                    if (Battery.Forecast(id, slot, point, target, out var origin, out var aim, out _))
                    {
                        var delta = aim - origin;
                        if (delta.x != 0f || delta.z != 0f)
                            yaw = Mathf.Atan2(delta.x, delta.z);
                    }
                }
            }
            Transform mount = prototypeMounts[id];
            mount.rotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);
            if (units[id].def.prototypeVehicleShape == PrototypeVehicleShape.Tank && mount.childCount != 0)
                mount.GetChild(0).localRotation = Quaternion.Euler(-Sim.VisualMountPitch(id, 0) * Mathf.Rad2Deg, 0f, 0f);
        }

        // Return the first contact within playable terrain.
        internal bool GroundPoint(Camera cam, Vector3 screen, out Vector3 point)
        {
            point = new Vector3();
            if (cam == null || scene.Terrain == null)
                return false;
            return scene.Terrain.GroundPoint(cam.ScreenPointToRay(screen), cam.farClipPlane, out point);
        }

        internal Unit PickUnit(Camera cam, Vector3 screen)
        {
            if (cam == null || scene.Terrain == null)
                return null;
            var ray = cam.ScreenPointToRay(screen);
            return scene.Terrain.Rays.TryPickUnit(ray.origin.x, ray.origin.y, ray.origin.z,
                ray.direction.x, ray.direction.y, ray.direction.z, cam.farClipPlane,
                scene.Terrain.Width, scene.Terrain.Height, out uint id) && id < (uint)units.Length
                ? units[id] : null;
        }
    }
}
