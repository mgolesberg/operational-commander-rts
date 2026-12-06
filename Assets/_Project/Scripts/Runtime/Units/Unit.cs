using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCP
{
    // Runtime unit: links a UnitDef to its billboard, health, selection,
    // and hover state, and owns the world-space health bar floating above
    // it. Click selects (shift-click toggles); bar visibility follows the
    // HealthBarMode setting. No death handling yet: damage clamps at 0.
    public sealed class Unit : MonoBehaviour
    {
        public UnitDef def;
        public float maxHealth = 100f;
        public bool selected;
        public bool hovered;
        [Tooltip("Team id in the sim (driver-assigned)")]
        public int side;
        [Tooltip("UnitTracker/OrderBook id, -1 when unregistered (driver-assigned)")]
        public int unitId = -1;

        [HideInInspector]
        public float health;
        public float HealthFraction => HealthBars.Fraction(health, maxHealth);

        const float BarWidth = 1f;
        const float BarHeight = 0.12f;

        GameObject barRoot;
        Transform barFill;
        MeshRenderer barRenderer;
        Collider bodyCollider;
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

        // Start, not Awake: UnitFactory assigns def after AddComponent,
        // and the health bar is sized from it.
        void Start()
        {
            health = maxHealth;
            UnitSelection.Register(this);
            bodyCollider = GetComponent<Collider>();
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

        void OnMouseDown()
        {
            if (CommandHud.PointerOver || OrderInput.Targeting)
                return; // targeting click: selection stays, OrderInput assigns
            if (Input.GetMouseButton(1) || Input.GetMouseButton(2))
                return; // selection is left-button only (OnMouseDown fires for any button)
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                selected = !selected;
            else if (UnitSelection.IsDoubleClick(this, Time.time))
                UnitSelection.SelectLike(this);
            else
                UnitSelection.SelectExclusive(this);
        }

        public void TakeDamage(float amount)
        {
            health = Mathf.Max(0f, health - amount);
        }

        void LateUpdate()
        {
            if (ring != null && ring.activeSelf != selected)
                ring.SetActive(selected);
            var show = HealthBars.Visible(GameSettings.healthBarMode,
                health < maxHealth, hovered, selected);
            if (barRoot.activeSelf != show)
                barRoot.SetActive(show);
            if (!show)
                return;
            var anchor = transform.position;
            anchor.y = bodyCollider != null && bodyCollider.enabled
                ? bodyCollider.bounds.max.y : anchor.y + (def != null ? def.heightM : 1f);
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

            var fraction = HealthFraction;
            if (fraction == lastFraction)
                return;
            lastFraction = fraction;
            barRenderer.enabled = fraction > 0f;
            barFill.localScale = new Vector3(BarWidth * fraction, BarHeight, 1f);
            barFill.localPosition = new Vector3(-BarWidth * (1f - fraction) / 2f, 0f, -0.01f);
            barRenderer.sharedMaterial = barFillMaterials[HealthBars.ColorIndex(fraction)];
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
                if (other.def != model.def || other.side != model.side)
                {
                    other.selected = false;
                    continue;
                }
                if (cam == null)
                {
                    other.selected = true;
                    continue;
                }
                var sp = cam.WorldToScreenPoint(other.transform.position);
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
                if (unit != null && unit.selected)
                    buffer.Add(unit);
            }
            return buffer.Count;
        }
    }
}
