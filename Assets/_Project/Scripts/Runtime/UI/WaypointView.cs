using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCP
{
    // Queue overlay for the Order Queue verification scene (F-001).
    // Selected units only: one line per leg (current order + queued),
    // green for Move, blue for PriorityMove, red for AttackMove / Chase /
    // AttackGround, a numbered flag at each stop, and a red X for
    // attack-ground points. Chase endpoints track the live target unit.
    // Pure view: reads IGameplayOrderView, never writes it.
    public sealed class WaypointView : MonoBehaviour
    {
        public ScenarioBootstrap driver;

        const int MaxUnits = 12;
        const int MaxLegs = 6; // current order + 5 queued

        static readonly Color MoveColor = Color.green;
        static readonly Color PriorityColor = new Color(0.25f, 0.55f, 1f);
        static readonly Color AttackColor = Color.red;

        Camera cam;
        readonly List<Unit> pool = new List<Unit>();
        readonly List<Unit> targets = new List<Unit>();
        readonly OrderState[] scratch = new OrderState[MaxLegs];
        readonly List<Leg> legs = new List<Leg>();
        LegVisual[] visuals;
        GUIStyle numberStyle;
        static readonly string[] Numbers = { "1", "2", "3", "4", "5", "6" };
        Material lineGreen;
        Material lineBlue;
        Material lineRed;

        struct Leg
        {
            public Vector3 from;
            public Vector3 to;
            public Color color;
            public bool cross;
            public int number;
        }

        sealed class LegVisual
        {
            public GameObject root;
            public LineRenderer line;
            public GameObject disc;
            public GameObject crossA;
            public GameObject crossB;
        }

        void Awake()
        {
            cam = GetComponent<Camera>();
            lineGreen = Tinted(MoveColor);
            lineBlue = Tinted(PriorityColor);
            lineRed = Tinted(AttackColor);
            visuals = new LegVisual[MaxUnits * MaxLegs];
            for (var i = 0; i < visuals.Length; i++)
                visuals[i] = BuildLegVisual();
            numberStyle = new GUIStyle();
            numberStyle.alignment = TextAnchor.MiddleCenter;
            numberStyle.fontSize = 16;
            numberStyle.normal.textColor = Color.white;
        }

        static Shader Unlit()
        {
            return Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Unlit/Color")
                ?? Shader.Find("Standard");
        }

        static Material Tinted(Color color)
        {
            var material = new Material(Unlit());
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            else
                material.color = color;
            return material;
        }

        static Material ForColor(Color color, Material green, Material blue, Material red)
        {
            if (color == MoveColor)
                return green;
            if (color == PriorityColor)
                return blue;
            return red;
        }

        LegVisual BuildLegVisual()
        {
            var v = new LegVisual();
            v.root = new GameObject("WaypointLeg");
            v.line = v.root.AddComponent<LineRenderer>();
            v.line.useWorldSpace = true;
            v.line.positionCount = 2;
            v.line.startWidth = 0.25f;
            v.line.endWidth = 0.25f;
            v.line.shadowCastingMode = ShadowCastingMode.Off;
            v.line.receiveShadows = false;
            v.disc = GameObject.CreatePrimitive(PrimitiveType.Cube);
            v.disc.name = "Flag";
            v.disc.transform.SetParent(v.root.transform, false);
            v.disc.transform.localScale = new Vector3(0.7f, 0.08f, 0.7f);
            Strip(v.disc);
            v.crossA = GameObject.CreatePrimitive(PrimitiveType.Cube);
            v.crossA.name = "CrossA";
            v.crossA.transform.SetParent(v.root.transform, false);
            v.crossA.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            v.crossA.transform.localScale = new Vector3(1f, 0.08f, 0.28f);
            Strip(v.crossA);
            v.crossB = GameObject.CreatePrimitive(PrimitiveType.Cube);
            v.crossB.name = "CrossB";
            v.crossB.transform.SetParent(v.root.transform, false);
            v.crossB.transform.localRotation = Quaternion.Euler(0f, -45f, 0f);
            v.crossB.transform.localScale = new Vector3(1f, 0.08f, 0.28f);
            Strip(v.crossB);
            v.root.SetActive(false);
            return v;
        }

        static void Strip(GameObject go)
        {
            Destroy(go.GetComponent<Collider>());
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        static Color ColorFor(UnitOrder order)
        {
            switch (order)
            {
                case UnitOrder.Move:
                case UnitOrder.Board:
                case UnitOrder.Land:
                    return MoveColor;
                case UnitOrder.PriorityMove:
                    return PriorityColor;
                default:
                    return AttackColor;
            }
        }

        Unit FindUnit(int unitId)
        {
            UnitSelection.CopyAll(targets);
            for (var i = 0; i < targets.Count; i++)
            {
                if (targets[i] != null && targets[i].unitId == unitId)
                    return targets[i];
            }
            return null;
        }

        float GroundY(float x, float z, float fallback)
        {
            var terrain = driver != null ? driver.Terrain : null;
            if (terrain == null) return fallback;
            int ix = Mathf.Clamp((int)x, 0, terrain.Width - 1);
            int iz = Mathf.Clamp((int)z, 0, terrain.Height - 1);
            return terrain.Read(ix, iz).Elevation + 0.5f;
        }

        bool LegEnd(OrderState st, Vector3 from, bool air, int unitId, out Vector3 to, out bool cross)
        {
            cross = false;
            switch (st.order)
            {
                case UnitOrder.Move:
                case UnitOrder.PriorityMove:
                case UnitOrder.AttackMove:
                case UnitOrder.Land:
                    to = new Vector3(st.destX, air ? GroundY(st.destX, st.destZ, from.y) : from.y, st.destZ);
                    return true;
                case UnitOrder.HoldFire:
                    // Air holds orbit their point; show it like any other destination.
                    if (!air)
                    {
                        to = from;
                        return false;
                    }
                    to = new Vector3(st.destX, GroundY(st.destX, st.destZ, from.y), st.destZ);
                    return true;
                case UnitOrder.Idle:
                    // Idling air circles its recorded holding point when one exists.
                    if (!air)
                    {
                        to = from;
                        return false;
                    }
                    float hx = st.destX, hz = st.destZ;
                    if (driver != null && driver.Match != null &&
                        driver.Match.Orders.TryGetAirHoldPoint(unitId, out hx, out hz))
                    {
                        to = new Vector3(hx, GroundY(hx, hz, from.y), hz);
                        return true;
                    }
                    to = new Vector3(st.destX, GroundY(st.destX, st.destZ, from.y), st.destZ);
                    return true;
                case UnitOrder.Chase:
                case UnitOrder.Board:
                    var target = FindUnit(st.targetId);
                    if (target == null || !target.TryGetSelectionPosition(out var targetPosition))
                    {
                        to = from;
                        return false;
                    }
                    to = targetPosition + Vector3.up * 0.5f;
                    return true;
                case UnitOrder.AttackGround:
                    to = new Vector3(st.attackX, air ? GroundY(st.attackX, st.attackZ, from.y) : from.y, st.attackZ);
                    cross = true;
                    return true;
                default:
                    to = from;
                    return false;
            }
        }

        void LateUpdate()
        {
            legs.Clear();
            if (driver == null || driver.Match == null || cam == null)
            {
                HideAll();
                return;
            }
            var count = UnitSelection.CopySelected(pool);
            var shown = 0;
            for (var u = 0; u < count && shown < MaxUnits; u++)
            {
                var unit = pool[u];
                if (unit == null || !unit.TryGetSelectionPosition(out var position))
                    continue;
                shown++;
                var from = position + Vector3.up * 0.5f;
                var number = 1;
                var drawn = 0;
                Vector3 to;
                bool cross;
                var air = driver.Match.Orders.IsAir(unit.unitId);
                var current = driver.Match.Orders.GetOrderState(unit.unitId);
                if (drawn < MaxLegs && LegEnd(current, from, air, unit.unitId, out to, out cross))
                {
                    legs.Add(new Leg
                    {
                        from = from,
                        to = to,
                        color = ColorFor(current.order),
                        cross = cross,
                        number = number
                    });
                    from = to;
                    number++;
                    drawn++;
                }
                var queued = driver.Match.Orders.CopyQueue(unit.unitId, scratch);
                for (var i = 0; i < queued && drawn < MaxLegs; i++)
                {
                    if (!LegEnd(scratch[i], from, air, unit.unitId, out to, out cross))
                        continue;
                    legs.Add(new Leg
                    {
                        from = from,
                        to = to,
                        color = ColorFor(scratch[i].order),
                        cross = cross,
                        number = number
                    });
                    from = to;
                    number++;
                    drawn++;
                }
            }
            for (var i = 0; i < visuals.Length; i++)
            {
                var v = visuals[i];
                if (i >= legs.Count)
                {
                    v.root.SetActive(false);
                    continue;
                }
                var leg = legs[i];
                v.root.SetActive(true);
                v.line.SetPosition(0, leg.from);
                v.line.SetPosition(1, leg.to);
                v.line.sharedMaterial = ForColor(leg.color, lineGreen, lineBlue, lineRed);
                v.disc.SetActive(!leg.cross);
                v.crossA.SetActive(leg.cross);
                v.crossB.SetActive(leg.cross);
                var marker = leg.cross ? v.crossA : v.disc;
                marker.transform.position = leg.to;
                if (leg.cross)
                    v.crossB.transform.position = leg.to;
            }
        }

        void HideAll()
        {
            for (var i = 0; i < visuals.Length; i++)
                visuals[i].root.SetActive(false);
        }

        void OnGUI()
        {
            if (cam == null)
                return;
            for (var i = 0; i < legs.Count; i++)
            {
                var sp = cam.WorldToScreenPoint(legs[i].to + Vector3.up * 1.2f);
                if (sp.z < 0f)
                    continue;
                numberStyle.normal.textColor = legs[i].color;
                GUI.Label(new Rect(sp.x - 20f, Screen.height - sp.y - 12f, 40f, 24f),
                    Numbers[legs[i].number - 1], numberStyle);
            }
        }
    }
}
