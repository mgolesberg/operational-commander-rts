using System.Collections.Generic;
using Sim.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCP
{
    // Selection and health use the registered gameplay unit snapshot.
    public sealed class Unit : MonoBehaviour
    {
        public UnitDef def;
        public bool selected;
        public bool hovered;
        public int unitId { get; private set; } = -1;
        Simulation simulation;
        UnitSnapshot spawn; // Team and maximum HP survive removal from the live registry.
        internal TerrainSnapshots LocalTerrain { get; private set; }

        internal bool TrySnapshot(out UnitSnapshot snapshot)
        {
            snapshot = default;
            return simulation != null && simulation.TryGetUnit((uint)unitId, out snapshot);
        }

        public int side => simulation == null ? -1 : spawn.Team;
        public float CurrentHealth => TrySnapshot(out var snapshot) ? snapshot.Health / 1000f : 0f;
        public float CurrentMaxHealth => spawn.MaxHealth / 1000f;
        public float HealthFraction => HealthBars.Fraction(CurrentHealth, CurrentMaxHealth);

        internal void BindSimulation(Simulation world, int id, TerrainSnapshots localTerrain = null)
        {
            if (world?.Gameplay == null || !world.TryGetUnit((uint)id, out spawn))
                throw new System.ArgumentException("Unit views require a registered gameplay unit.");
            simulation = world;
            unitId = id;
            LocalTerrain = localTerrain;
        }

        internal bool TryGetSelectionPosition(out Vector3 position)
        {
            if (!isActiveAndEnabled || !TrySnapshot(out var snapshot) || snapshot.IsInside || snapshot.Health == 0)
            {
                position = default;
                return false;
            }
            position = Position(snapshot);
            return true;
        }

        static Vector3 Position(UnitSnapshot snapshot) =>
            new Vector3(snapshot.X * 0.01f, snapshot.Z * 0.01f, snapshot.Y * 0.01f);

        const float BarWidth = 1f;
        const float BarHeight = 0.12f;

        GameObject barRoot;
        Transform barFill;
        MeshRenderer barRenderer;
        Camera barCamera;
        float lastFraction = -1f;
        static Mesh barQuad;
        static Material barBackMaterial;
        static Material[] barFillMaterials;
        static readonly Color[] barColors =
        {
            new Color(1f, 0.27f, 0.25f), new Color(1f, 0.76f, 0.22f), new Color(0.30f, 0.91f, 0.42f)
        };
        GameObject ring;
        static Material ringMaterial;
        Transform flame, flameCore;
        static Mesh flameMesh;
        static Material flameMaterial, flameCoreMaterial;

        // Start, not Awake: UnitFactory assigns def after AddComponent,
        // and the health bar is sized from it.
        void Start()
        {
            UnitSelection.Register(this);
            BuildBar();
            BuildRing();
        }

        void OnDestroy()
        {
            UnitSelection.Unregister(this);
        }

        void OnMouseEnter()
        {
            hovered = true;
        }

        void OnMouseExit()
        {
            hovered = false;
        }

        internal void SelectFromClick()
        {
            if (RtsInput.EitherHeld(KeyCode.LeftShift, KeyCode.RightShift))
                selected = !selected;
            else if (UnitSelection.IsDoubleClick(this, Time.time))
                UnitSelection.SelectLike(this);
            else
                UnitSelection.SelectExclusive(this);
        }

        void LateUpdate()
        {
            if (simulation == null)
            {
                enabled = false;
                throw new System.InvalidOperationException("Unit view started without a Sim world.");
            }
            if (ring != null && ring.activeSelf != selected)
                ring.SetActive(selected);
            if (!TrySnapshot(out var snapshot) || snapshot.Health == 0 || snapshot.IsInside)
            {
                barRoot.SetActive(false);
                UpdateFlame(false);
                return;
            }
            UpdateFlame(snapshot.Critical == CriticalCondition.OnFire);
            float currentHealth = snapshot.Health / 1000f;
            float maximumHealth = snapshot.MaxHealth / 1000f;
            var show = HealthBars.Visible(GameSettings.healthBarMode,
                currentHealth < maximumHealth, hovered, selected);
            if (barRoot.activeSelf != show)
                barRoot.SetActive(show);
            if (!show)
                return;
            var anchor = Position(snapshot);
            anchor.y += def.heightM;
            anchor.y += 0.3f;
            if (barCamera == null || !barCamera.isActiveAndEnabled)
                barCamera = Camera.main;
            if (barCamera != null)
            {
                var distance = Vector3.Dot(anchor - barCamera.transform.position, barCamera.transform.forward);
                var extent = barCamera.orthographic ? barCamera.orthographicSize
                    : Mathf.Max(0f, distance) * Mathf.Tan(barCamera.fieldOfView * Mathf.Deg2Rad * 0.5f);
                var metersPerPixel = 2f * extent / Mathf.Max(1, barCamera.pixelHeight);
                var scale = Mathf.Max(1f, metersPerPixel * 26f / BarWidth);
                barRoot.transform.localScale = Vector3.one * scale;
                anchor += barCamera.transform.up * (metersPerPixel * 4f);
                barRoot.transform.rotation = barCamera.transform.rotation;
            }
            barRoot.transform.position = anchor;

            var fraction = HealthBars.Fraction(currentHealth, maximumHealth);
            if (fraction == lastFraction)
                return;
            lastFraction = fraction;
            barRenderer.enabled = fraction > 0f;
            barFill.localScale = new Vector3(BarWidth * fraction, BarHeight, 1f);
            barFill.localPosition = new Vector3(-BarWidth * (1f - fraction) / 2f, 0f, -0.01f);
            barRenderer.sharedMaterial = barFillMaterials[HealthBars.ColorIndex(fraction)];
        }

        void UpdateFlame(bool burning)
        {
            if (!burning)
            {
                if (flame != null && flame.gameObject.activeSelf)
                    flame.gameObject.SetActive(false);
                return;
            }
            if (flame == null)
                BuildFlame();
            if (!flame.gameObject.activeSelf)
                flame.gameObject.SetActive(true);

            float phase = Time.time * 14f + unitId * 0.73f;
            float pulse = Mathf.Sin(phase);
            float size = Mathf.Clamp(def.heightM * 0.35f, 0.2f, 1.4f);
            float bodyHeight = simulation.Gameplay.IsKneeling(unitId) ? 1f : def.heightM;
            flame.localPosition = Vector3.up * (bodyHeight * 0.72f);
            flame.localScale = new Vector3(size, size * (1f + 0.18f * pulse), size);
            flame.localRotation = Quaternion.Euler(0f, 22f, 10f * Mathf.Sin(phase * 0.65f));
            flameCore.localScale = new Vector3(0.53f, 0.56f + 0.1f * Mathf.Cos(phase * 1.3f), 0.53f);
        }

        void BuildFlame()
        {
            if (flameMesh == null)
            {
                flameMesh = new Mesh { name = "Crossed flame" };
                flameMesh.vertices = new[]
                {
                    new Vector3(-0.35f, 0f, 0f), new Vector3(0.35f, 0f, 0f), new Vector3(0.08f, 1f, 0f),
                    new Vector3(0f, 0f, -0.35f), new Vector3(0f, 0f, 0.35f), new Vector3(0f, 1f, 0.08f)
                };
                flameMesh.triangles = new[] { 0, 1, 2, 2, 1, 0, 3, 4, 5, 5, 4, 3 };
                flameMesh.RecalculateBounds();
                flameMaterial = new Material(BarShader());
                SetBarColor(flameMaterial, new Color(1f, 0.26f, 0.035f));
                flameCoreMaterial = new Material(BarShader());
                SetBarColor(flameCoreMaterial, new Color(1f, 0.78f, 0.13f));
            }
            flame = AddFlameFace("Burning", transform, flameMaterial);
            flameCore = AddFlameFace("Flame core", flame, flameCoreMaterial);
            flameCore.localRotation = Quaternion.Euler(0f, 45f, 0f);
        }

        static Transform AddFlameFace(string name, Transform parent, Material material)
        {
            var visual = new GameObject(name);
            visual.transform.SetParent(parent, false);
            visual.AddComponent<MeshFilter>().sharedMesh = flameMesh;
            var renderer = visual.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return visual.transform;
        }

        public static Color HealthColor(float fraction)
        {
            return barColors[HealthBars.ColorIndex(fraction)];
        }

        void BuildBar()
        {
            barRoot = new GameObject("HealthBar");
            barRoot.transform.SetParent(transform, false);
            if (barBackMaterial == null)
            {
                barBackMaterial = new Material(BarShader());
                SetBarColor(barBackMaterial, Color.black);
                barFillMaterials = new Material[barColors.Length];
                for (var i = 0; i < barColors.Length; i++)
                {
                    barFillMaterials[i] = new Material(BarShader());
                    SetBarColor(barFillMaterials[i], barColors[i]);
                }
                barQuad = new Mesh { name = "Health bar quad" };
                barQuad.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
                    new Vector3(0.5f, 0.5f, 0f), new Vector3(0.5f, -0.5f, 0f)
                };
                barQuad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                barQuad.RecalculateNormals();
            }
            var back = AddBarFace("Back", barBackMaterial);
            back.transform.localScale = new Vector3(BarWidth + 0.04f, BarHeight + 0.04f, 1f);
            barRenderer = AddBarFace("Fill", barFillMaterials[2]);
            barFill = barRenderer.transform;
            barRoot.SetActive(false);
        }

        MeshRenderer AddBarFace(string name, Material material)
        {
            var face = new GameObject(name);
            face.transform.SetParent(barRoot.transform, false);
            face.AddComponent<MeshFilter>().sharedMesh = barQuad;
            var renderer = face.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        // Flat yellow marker at the unit's feet, visible exactly while
        // selected. A child of the view, so it tracks position and yaw
        // for free; feet height is the view origin by construction.
        // Back-to-back faces (repo billboard convention): stock shaders
        // cull backfaces, so one face alone can vanish from above.
        void BuildRing()
        {
            var size = 1.6f;
            if (def != null)
                size = Mathf.Max(def.lengthM, def.widthM) + 0.6f;
            ring = new GameObject("SelectionRing");
            ring.transform.SetParent(transform, false);
            ring.transform.localPosition = new Vector3(0f, 0.06f, 0f);
            AddRingFace(size, -90f, 0.004f);
            AddRingFace(size, 90f, -0.004f);
            ring.SetActive(false);
        }

        void AddRingFace(float size, float pitchDeg, float dy)
        {
            var face = GameObject.CreatePrimitive(PrimitiveType.Quad);
            face.name = "Face";
            face.transform.SetParent(ring.transform, false);
            face.transform.localRotation = Quaternion.Euler(pitchDeg, 0f, 0f);
            face.transform.localPosition = new Vector3(0f, dy, 0f);
            face.transform.localScale = new Vector3(size, size, 1f);
            StripBarQuad(face);
            if (ringMaterial == null)
            {
                ringMaterial = new Material(BarShader());
                SetBarColor(ringMaterial, Color.yellow);
            }
            face.GetComponent<MeshRenderer>().sharedMaterial = ringMaterial;
        }

        // Bar quads must not catch mouse events (they would block hover on
        // the unit) and must not cast shadows.
        static void StripBarQuad(GameObject quad)
        {
            Object.Destroy(quad.GetComponent<Collider>());
            var renderer = quad.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        static Shader BarShader()
        {
            return Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Unlit/Color")
                ?? Shader.Find("Standard");
        }

        // URP's color property is _BaseColor, not _Color (Material.color).
        static void SetBarColor(Material material, Color color)
        {
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            else
                material.color = color;
        }
    }

    // Click selection: plain click selects one unit, shift-click toggles,
    // double-click selects like units on screen, drag boxes select (Shift
    // adds, see OrderInput.BoxSelect), and RtsCamera clears on
    // empty-ground clicks.
    public static class UnitSelection
    {
        static readonly HashSet<Unit> units = new HashSet<Unit>();

        public static void Register(Unit unit)
        {
            units.Add(unit);
        }

        public static void Unregister(Unit unit)
        {
            units.Remove(unit);
        }

        // Standalone scenes can host several isolated Sim worlds with overlapping ids.
        static readonly HashSet<TerrainSnapshots> queried = new HashSet<TerrainSnapshots>();
        public static Unit PickLocal(Ray ray, float limit)
        {
            queried.Clear();
            Unit closest = null;
            float best = float.PositiveInfinity;
            foreach (var unit in units)
            {
                var source = unit.LocalTerrain;
                if (source == null || !queried.Add(source)) continue;
                if (!source.Rays.TryPickUnit(ray.origin.x, ray.origin.y, ray.origin.z,
                    ray.direction.x, ray.direction.y, ray.direction.z, limit, source.Width, source.Height, out uint id))
                    continue;
                foreach (var candidate in units)
                {
                    if (candidate.LocalTerrain != source || candidate.unitId != id ||
                        !candidate.TryGetSelectionPosition(out var position)) continue;
                    float distance = (position - ray.origin).sqrMagnitude;
                    if (distance < best) { best = distance; closest = candidate; }
                    break;
                }
            }
            queried.Clear();
            return closest;
        }

        public static void SelectExclusive(Unit unit)
        {
            foreach (var other in units)
                other.selected = false;
            unit.selected = true;
        }

        // Double-click standard: same def, same side, on screen now.
        public static void SelectLike(Unit model)
        {
            var cam = Camera.main;
            foreach (var other in units)
            {
                if (other.def != model.def || other.side != model.side ||
                    !other.TryGetSelectionPosition(out var position))
                {
                    other.selected = false;
                    continue;
                }
                if (cam == null)
                {
                    other.selected = true;
                    continue;
                }
                var sp = cam.WorldToScreenPoint(position);
                other.selected = sp.z >= 0f && sp.x >= 0f && sp.y >= 0f
                    && sp.x <= Screen.width && sp.y <= Screen.height;
            }
        }

        public static void Clear()
        {
            foreach (var unit in units)
                unit.selected = false;
        }

        // Copies all registered units into buffer (cleared first).
        public static int CopyAll(List<Unit> buffer)
        {
            buffer.Clear();
            foreach (var unit in units)
                buffer.Add(unit);
            return buffer.Count;
        }

        // Double-click tracking: second press on the same unit within the
        // window selects like units (same def, same side) on screen.
        public const float DoubleClickS = 0.35f;
        static Unit lastClicked;
        static float lastClickTime = -10f;

        public static bool IsDoubleClick(Unit unit, float now)
        {
            var dbl = unit == lastClicked && now - lastClickTime < DoubleClickS;
            lastClicked = unit;
            lastClickTime = now;
            return dbl;
        }

        // Copies selected units into buffer (cleared first). Returns count.
        public static int CopySelected(List<Unit> buffer)
        {
            buffer.Clear();
            foreach (var unit in units)
            {
                if (unit != null && unit.selected && unit.TryGetSelectionPosition(out _))
                    buffer.Add(unit);
            }
            return buffer.Count;
        }
    }
}
