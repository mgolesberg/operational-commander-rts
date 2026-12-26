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
        readonly Transform[] prototypeMounts, browningGuns;
        readonly float[] recoilUntil;
        readonly UnitLocomotionView[] locomotionViews;
        readonly List<int> spawnedIds = new List<int>();
        readonly Dictionary<int, Color> tracerTints = new Dictionary<int, Color>();
        readonly float[] prevX, prevZ, prevBaseY, prevYaw;
        readonly bool[] hasPrev;
        readonly StrategicSymbolBatch symbols;
        readonly SymbolView[] symbolViews;

        struct SymbolView
        {
            internal StrategicSymbolBatch.Symbol symbol;
            internal Renderer[] model;
            internal float bodySize, centerHeight;
            internal bool hidden, iconMode;
            internal Rect hitRect;
        }

        GameObject[] tracerObjects;
        Material[] tracerMaterials;
        float[] tracerAge;
        float[] tracerBaseWidth;
        int tracerNext;
        readonly List<GameObject> airBursts = new List<GameObject>();
        static Material airBurstMaterial;
        static Material airDustMaterial;
        static Texture2D airDustTexture;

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
            browningGuns = new Transform[capacity];
            recoilUntil = new float[capacity];
            locomotionViews = new UnitLocomotionView[capacity];
            prevX = new float[capacity];
            prevZ = new float[capacity];
            prevBaseY = new float[capacity];
            prevYaw = new float[capacity];
            hasPrev = new bool[capacity];
            symbols = new StrategicSymbolBatch(capacity);
            symbolViews = new SymbolView[capacity];
            Camera.onPreCull += PrepareSymbols;
            Camera.onPostRender += symbols.Draw;
            BuildTracers();
        }

        internal void SpawnView(int id, UnitDef def, int side, float x, float z)
        {
            var position = new Vector3(x, Sim.BaseY(id), z);
            var go = UnitFactory.Spawn(def, position, def.name + "_" + id, side == scene.playerSide,
                out prototypeMounts[id]);
            if (prototypeMounts[id] != null)
                browningGuns[id] = prototypeMounts[id].Find("Browning Pulsar/Gun");
            var unit = go.GetComponent<Unit>();
            unit.BindSimulation(world, id);
            TeamMarker.Attach(go.transform, def, side == scene.playerSide);
            symbolViews[id] = new SymbolView
            {
                symbol = symbols.Find(def, side == scene.playerSide),
                model = go.GetComponentsInChildren<Renderer>(true),
                bodySize = Mathf.Max(def.lengthM, def.widthM, def.heightM),
                centerHeight = def.heightM * 0.5f
            };
            views[id] = go;
            units[id] = unit;
            locomotionViews[id] = go.GetComponentInChildren<UnitLocomotionView>();
            if (scene.scenario == ScenarioBootstrap.DemoScenario.TrenchRat)
                cellMarkers[id] = BuildCellMarker(id);
            spawnedIds.Add(id);
        }

        internal void EnsureBattery() => Battery ??= new IndirectBattery(scene.Terrain, world);
        internal void SetTracerTint(int weapon, Color tint) => tracerTints.Add(weapon, tint);

        internal MatchRunner.TickPresentationTimings LastTickTimings { get; private set; }

        internal static void DrawAverageTick(float x, float y, double milliseconds, double rollingMilliseconds)
        {
            GUI.Label(new Rect(x, y, 315f, 20f), $"Average tick   {milliseconds:F2} ms");
            GUI.Label(new Rect(x, y + 22f, 315f, 20f),
                $"Rolling average (last 10 ticks)   {rollingMilliseconds:F2} ms");
        }

        internal void ConsumeTick(float clock)
        {
            bool measure = scene.Match.IsRecordingTickTimings;
            long start = measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            Battery?.Tick(clock);
            long indirect = measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            SpawnAssistPlumes();
            SpawnAirBursts();
            SpawnCookoffBursts();
            long air = measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            var shots = Sim.FiredShots;
            for (int i = 0; i < shots.Count; i++)
                if (shots[i].weaponSlot == 0)
                    recoilUntil[shots[i].shooterId] = Time.time + 0.42f;
            SpawnFiredTracers();
            if (measure) LastTickTimings = new MatchRunner.TickPresentationTimings
            {
                IndirectVisuals = indirect - start,
                AirEffects = air - indirect,
                DirectVisuals = System.Diagnostics.Stopwatch.GetTimestamp() - air
            };
        }

        internal void Render(float blend)
        {
            TeamMarker.UpdateColors();
            UnitFactory.UpdateTeamPanelColors();
            SyncViews(blend);
            TickTracers();
        }

        public void Dispose()
        {
            Camera.onPreCull -= PrepareSymbols;
            Camera.onPostRender -= symbols.Draw;
            symbols.Dispose();
            Battery?.Dispose();
            foreach (var view in views)
                if (view != null) Object.Destroy(view);
            foreach (var marker in cellMarkers)
                if (marker != null) Object.Destroy(marker);
            foreach (var tracer in tracerObjects)
                if (tracer != null) Object.Destroy(tracer);
            foreach (var material in tracerMaterials)
                if (material != null) Object.Destroy(material);
            foreach (var burst in airBursts)
                if (burst != null) Object.Destroy(burst);
            airBursts.Clear();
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
            for (var i = 0; i < spawnedIds.Count;)
            {
                var id = spawnedIds[i];
                var view = views[id];
                if (view == null || !world.TryGetUnit((uint)id, out var snapshot) || snapshot.Health == 0)
                {
                    if (view != null)
                        Object.Destroy(view);
                    views[id] = null;
                    prototypeMounts[id] = null;
                    browningGuns[id] = null;
                    recoilUntil[id] = 0f;
                    locomotionViews[id] = null;
                    units[id] = null;
                    symbolViews[id] = default;
                    hasPrev[id] = false;
                    Battery?.ClearMounts(id);
                    if (cellMarkers[id] != null)
                    {
                        Object.Destroy(cellMarkers[id]);
                        cellMarkers[id] = null;
                    }
                    spawnedIds.RemoveAt(i);
                    continue;
                }
                i++;
                var visible = !snapshot.IsInside && !symbolViews[id].hidden;
                if (!visible)
                    units[id].selected = false;
                if (view.activeSelf != visible)
                    view.SetActive(visible);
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
                var rotation = Quaternion.Euler(0f, iyaw * Mathf.Rad2Deg, 0f);
                if (Sim.IsAir(id))
                    rotation = Quaternion.Euler(-Sim.AirPitch(id) * Mathf.Rad2Deg,
                        iyaw * Mathf.Rad2Deg, Sim.AirRoll(id) * Mathf.Rad2Deg);
                view.transform.rotation = rotation;
                if (prototypeMounts[id] != null)
                    SyncPrototypeMount(id, iyaw);
                if (locomotionViews[id] != null)
                    locomotionViews[id].SetKneeling(kneeling);
            }
        }

        internal void SetUnitVisible(int id, bool visible)
        {
            if ((uint)id < (uint)units.Length && units[id] != null)
            {
                symbolViews[id].hidden = !visible;
                if (!visible)
                {
                    units[id].selected = false;
                    views[id].SetActive(false);
                    symbolViews[id].hitRect = default;
                }
            }
        }

        void PrepareSymbols(Camera camera)
        {
            if (camera != Camera.main)
                return;

            var friendly = TeamColorPalette.Get(GameSettings.friendlyTeamColor);
            var enemy = TeamColorPalette.Get(GameSettings.enemyTeamColor);
            if (QualitySettings.activeColorSpace == ColorSpace.Linear)
            {
                friendly = ((Color)friendly).linear;
                enemy = ((Color)enemy).linear;
            }

            symbols.Begin(camera);
            float exit = Mathf.Max(scene.symbolShowBelowPixels, scene.symbolModelReturnPixels);
            for (int i = 0; i < spawnedIds.Count; i++)
            {
                int id = spawnedIds[i];
                ref var entry = ref symbolViews[id];
                entry.hitRect = default;
                var view = views[id];
                if (view == null || !view.activeSelf || entry.symbol.aspectHeight <= 0f)
                    continue;

                var anchor = view.transform.position;
                anchor.y += entry.centerHeight;
                var screen = camera.WorldToScreenPoint(anchor);
                float pixels = entry.bodySize * symbols.ReferencePixelsPerMeter;
                if (!camera.orthographic)
                    pixels /= Mathf.Max(screen.z, camera.nearClipPlane);
                bool useIcon = screen.z > camera.nearClipPlane &&
                    pixels < (entry.iconMode ? exit : scene.symbolShowBelowPixels);
                if (entry.iconMode != useIcon)
                {
                    entry.iconMode = useIcon;
                    foreach (var renderer in entry.model)
                        if (renderer != null)
                            renderer.forceRenderingOff = useIcon;
                }
                if (useIcon && screen.z <= camera.farClipPlane)
                    symbols.Add(screen, entry.symbol, scene.symbolWidthPixels,
                        units[id].side == scene.playerSide ? friendly : enemy, out entry.hitRect);
            }
        }

        // Takeoff ignition emits a 2 s plume along the rocket nozzle.
        void SpawnAssistPlumes()
        {
            var airs = world.AirEvents;
            for (int i = 0; i < airs.Count; i++)
            {
                var e = airs[i];
                if (e.kind != AirEventKind.TakeoffAssist)
                    continue;
                if (e.unitId < 0 || e.unitId >= units.Length)
                    continue;
                var unit = units[e.unitId];
                var view = views[e.unitId];
                if (unit == null || unit.def == null || view == null)
                    continue;
                var def = unit.def;
                float nozzleBack = -def.lengthM * 0.3f - Mathf.Max(0f, def.prototypeBarrelLengthM);
                var rotation = Quaternion.Euler(-e.pitch * Mathf.Rad2Deg, e.yaw * Mathf.Rad2Deg, e.roll * Mathf.Rad2Deg);
                var nozzle = new Vector3(e.x, e.y, e.z) + rotation * new Vector3(0f, def.heightM * 0.55f, nozzleBack);
                var backward = rotation * Vector3.back;
                var plume = new GameObject("Takeoff assist plume " + e.unitId);
                plume.AddComponent<MeshFilter>();
                plume.AddComponent<MeshRenderer>().sharedMaterial = AssistPlumeMaterial();
                plume.AddComponent<RocketPlumeView>().Initialize(
                    nozzle, backward, (uint)e.unitId, Mathf.Max(0f, def.prototypeBarrelLengthM), e.y);
            }
        }

        static Material assistPlumeMaterial;

        static Material AssistPlumeMaterial()
        {
            if (assistPlumeMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Standard")
                    ?? Shader.Find("Universal Render Pipeline/Lit");
                assistPlumeMaterial = new Material(shader);
            }
            return assistPlumeMaterial;
        }

        // Consume the death pose before SyncViews removes the unit's view.
        // Warhead detonations reuse the ground-burst flash and dirt plume.
        void SpawnAirBursts()
        {
            var airs = world.AirEvents;
            if (airs.Count == 0)
                return;
            for (int i = 0; i < airs.Count; i++)
            {
                var e = airs[i];
                if (e.kind == AirEventKind.Destroyed || e.kind == AirEventKind.Crashed)
                {
                    SpawnAircraftBreakup(e);
                    continue;
                }
                if (e.kind != AirEventKind.Detonated)
                    continue;
                // A dudded warhead is deleted without effect: no flash or
                // plume, just the breakup debris of the destroyed munition.
                if (world.IsDudWarhead(e.unitId))
                {
                    SpawnAircraftBreakup(e);
                    continue;
                }
                float radius = 6f;
                if (e.unitId >= 0 && e.unitId < units.Length && units[e.unitId] != null &&
                    units[e.unitId].def != null && units[e.unitId].def.TerminalWarhead is PropelledWeaponDef payload)
                    radius = Mathf.Max(1f, payload.casualtyRadiusM);
                var position = new Vector3(e.x, e.y, e.z);
                var flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.Destroy(flash.GetComponent<Collider>());
                flash.name = "Air burst " + e.unitId;
                flash.GetComponent<Renderer>().sharedMaterial = AirBurstMaterial();
                flash.transform.SetPositionAndRotation(position, Quaternion.identity);
                flash.transform.localScale = Vector3.one;
                flash.AddComponent<IndirectBurstView>().radius = radius;
                airBursts.RemoveAll(existing => existing == null);
                airBursts.Add(flash);
                float ground = position.y;
                if (scene.Terrain != null)
                {
                    int gx = Mathf.FloorToInt(position.x), gz = Mathf.FloorToInt(position.z);
                    if (gx >= 0 && gz >= 0 && gx < scene.Terrain.Width && gz < scene.Terrain.Height)
                        ground = scene.Terrain.Read(gx, gz).Elevation;
                }
                if (position.y - ground <= radius + 2f)
                {
                    var plume = new GameObject("Air burst dirt plume " + e.unitId);
                    plume.transform.position = new Vector3(position.x, ground + 0.15f, position.z);
                    plume.AddComponent<MeshFilter>();
                    plume.AddComponent<MeshRenderer>().sharedMaterial = AirDustMaterial();
                    plume.AddComponent<DirtPlumeView>().Initialize(radius,
                        (ulong)(e.unitId + 1) * 7919u + (ulong)world.Tick);
                    airBursts.Add(plume);
                }
            }
        }

        // Cookoff bursts reuse the ground-burst flash and dirt plume at the
        // victim's center. Dudded charges emit no event and show nothing.
        void SpawnCookoffBursts()
        {
            var bursts = world.CookoffEvents;
            if (bursts.Count == 0)
                return;
            for (int i = 0; i < bursts.Count; i++)
            {
                var e = bursts[i];
                var position = new Vector3(e.x, e.y, e.z);
                var flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.Destroy(flash.GetComponent<Collider>());
                flash.name = "Cookoff burst " + e.unitId;
                flash.GetComponent<Renderer>().sharedMaterial = AirBurstMaterial();
                flash.transform.SetPositionAndRotation(position, Quaternion.identity);
                flash.transform.localScale = Vector3.one;
                flash.AddComponent<IndirectBurstView>().radius = Mathf.Max(1f, e.radiusM);
                airBursts.RemoveAll(existing => existing == null);
                airBursts.Add(flash);
                float ground = position.y;
                if (scene.Terrain != null)
                {
                    int gx = Mathf.FloorToInt(position.x), gz = Mathf.FloorToInt(position.z);
                    if (gx >= 0 && gx < scene.Terrain.Width && gz >= 0 && gz < scene.Terrain.Height)
                        ground = scene.Terrain.Read(gx, gz).Elevation;
                }
                if (position.y - ground <= e.radiusM + 2f)
                {
                    var plume = new GameObject("Cookoff dirt plume " + e.unitId);
                    plume.transform.position = new Vector3(position.x, ground + 0.15f, position.z);
                    plume.AddComponent<MeshFilter>();
                    plume.AddComponent<MeshRenderer>().sharedMaterial = AirDustMaterial();
                    plume.AddComponent<DirtPlumeView>().Initialize(Mathf.Max(1f, e.radiusM),
                        (ulong)(e.unitId + 1) * 7919u + (ulong)world.Tick);
                    airBursts.Add(plume);
                }
            }
        }

        void SpawnAircraftBreakup(AirEvent death)
        {
            var unit = units[death.unitId];
            if (unit == null || unit.def == null)
                return;
            var hull = views[death.unitId].GetComponentInChildren<MeshRenderer>();
            var breakup = new GameObject("Aircraft breakup " + death.unitId);
            breakup.AddComponent<IndirectBurstView>().InitializeAircraftBreakup(death, unit.def,
                hull != null ? hull.sharedMaterial : null, AirBurstMaterial(), scene.Terrain);
            airBursts.RemoveAll(existing => existing == null);
            airBursts.Add(breakup);
        }

        static Material AirBurstMaterial()
        {
            if (airBurstMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Standard")
                    ?? Shader.Find("Universal Render Pipeline/Lit");
                airBurstMaterial = new Material(shader) { color = new Color(1f, 0.45f, 0.1f) };
            }
            return airBurstMaterial;
        }

        static Material AirDustMaterial()
        {
            if (airDustMaterial == null)
            {
                const int size = 32;
                airDustTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var offset = new Vector2((x + 0.5f) / size - 0.5f, (y + 0.5f) / size - 0.5f);
                    float alpha = Mathf.Clamp01(1f - 2f * offset.magnitude);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * alpha * alpha));
                }
                airDustTexture.SetPixels32(pixels);
                airDustTexture.Apply(false, true);
                airDustMaterial = new Material(AirBurstMaterial().shader) { mainTexture = airDustTexture };
            }
            return airDustMaterial;
        }

        void SpawnFiredTracers()
        {
            if (tracerObjects.Length == 0)
                return;
            var fired = Sim.FiredShots;
            for (var i = 0; i < fired.Count; i++)
            {
                var shot = fired[i];
                // Draw the full resolved travel: hit, weapon range, or the 4000 m sky ceiling.
                var distance = shot.dist;
                if (distance < 0.01f)
                    distance = 0.01f;
                var slot = tracerNext;
                tracerNext = (tracerNext + 1) % tracerObjects.Length;
                if (tracerMaterials[slot] != null)
                {
                    tracerTints.TryGetValue(shot.weaponId, out var tint);
                    var shooter = units[shot.shooterId];
                    bool friendly = shooter == null || shooter.side == scene.playerSide;
                    tracerMaterials[slot].color = DirectFireTracer.CurrentTracerColor(shot.domain, tint, friendly);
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
            var shader = DirectFireTracer.TracerShader();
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
            var shape = units[id].def.prototypeVehicleShape;
            float elevation = 0f;
            if ((shape == PrototypeVehicleShape.MortarCarrier || shape == PrototypeVehicleShape.Sovereign) && Battery != null)
            {
                var slot = Battery.At(id, 0);
                if (slot != null)
                {
                    Vector3 origin, aim;
                    bool valid = Sim.TryGetIndirectFireOrder(id, out float x, out float z, out int target)
                        ? Battery.Forecast(id, slot, new Vector3(x, 0f, z), target, out origin, out aim, out _)
                        : Battery.RetainedAim(id, slot, out origin, out aim);
                    var delta = aim - origin;
                    if (valid && (delta.x != 0f || delta.z != 0f))
                    {
                        yaw = Mathf.Atan2(delta.x, delta.z);
                        if (shape == PrototypeVehicleShape.Sovereign)
                        {
                            float range = new Vector2(delta.x, delta.z).magnitude;
                            // Initial slope of the displayed parabolic indirect trajectory.
                            float arc = slot.weapon.highArc ? .65f * range + 8f : .18f * range + 4f;
                            elevation = Mathf.Clamp(Mathf.Atan2(delta.y + 4f * arc, range) * Mathf.Rad2Deg, 0f, 60f);
                        }
                    }
                }
            }
            Transform mount = prototypeMounts[id];
            float pitch = units[id].def.prototypeVehicleShape == PrototypeVehicleShape.Mech
                ? -Sim.VisualMountPitch(id, 0) * Mathf.Rad2Deg : 0f;
            mount.rotation = Quaternion.Euler(pitch, yaw * Mathf.Rad2Deg, 0f);
            if (browningGuns[id] != null)
                UnitFactory.PoseBrowning(browningGuns[id], Sim.VisualMountYaw(id, 1, hullYaw) * Mathf.Rad2Deg,
                    Sim.VisualMountPitch(id, 1) * Mathf.Rad2Deg);
            if (shape == PrototypeVehicleShape.Sovereign && mount.childCount != 0)
                mount.GetChild(0).localRotation = Quaternion.Euler(-elevation, 0f, 0f);
            if (shape == PrototypeVehicleShape.Tank && mount.childCount != 0)
            {
                var barrel = mount.GetChild(0);
                barrel.localRotation = Quaternion.Euler(-Sim.VisualMountPitch(id, 0) * Mathf.Rad2Deg, 0f, 0f);
                float remaining = Mathf.Clamp01((recoilUntil[id] - Time.time) / 0.42f);
                var rest = PrototypeVehicleGeometry.For(units[id].def).barrelOffset;
                barrel.localPosition = rest - barrel.localRotation * Vector3.forward * (0.38f * remaining * remaining);
            }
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
            if (cam == symbols.Camera && cam.pixelRect.Contains(screen))
            {
                // The last drawn icon is on top when symbols overlap.
                for (int i = spawnedIds.Count - 1; i >= 0; i--)
                {
                    int index = spawnedIds[i];
                    if (symbolViews[index].hitRect.Contains(screen) && views[index] != null && views[index].activeSelf)
                        return units[index];
                }
            }
            var ray = cam.ScreenPointToRay(screen);
            return scene.Terrain.Rays.TryPickUnit(ray.origin.x, ray.origin.y, ray.origin.z,
                ray.direction.x, ray.direction.y, ray.direction.z, cam.farClipPlane,
                scene.Terrain.Width, scene.Terrain.Height, out uint id) && id < (uint)units.Length &&
                views[id] != null && views[id].activeSelf && !symbolViews[id].iconMode
                ? units[id] : null;
        }
    }
}
