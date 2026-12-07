using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    // Mouse + hotkey order issuance. Right-click smart-orders the selection
    // (enemy unit -> chase it, anything else -> priority move there).
    // A/D/G arm click-targeted attack-move/priority-move/attack-ground,
    // S stops, F holds fire, double F arms quiet move, Escape cancels. Holding Shift with
    // any targeted order or right-click
    // queues that one order behind the current one (from Idle it issues
    // at once). Every order click exits targeting mode, so the next click
    // selects again; S or a fresh unshifted order clears the queue. Sits on the
    // camera object; the scene builder assigns driver. Clicks are
    // press/release within threshold so drags (camera rotate/pan, future
    // box select) never issue.
    public sealed class OrderInput : MonoBehaviour
    {
        public OrdersDriver driver;
        public KeyCode attackMoveKey = KeyCode.A;
        [UnityEngine.Serialization.FormerlySerializedAs("quietMoveKey")]
        public KeyCode moveOrderKey = KeyCode.D;
        public KeyCode stopKey = KeyCode.S;
        public KeyCode holdFireKey = KeyCode.F;
        public KeyCode attackGroundKey = KeyCode.G;
        public KeyCode unloadKey = KeyCode.U;
        public float clickThresholdPx = 5f;

        public enum PendingOrder { None, AttackMove, PriorityMove, QuietMove, AttackGround }
        public enum Command { AttackMove, Stop, PriorityMove, HoldFire, AttackGround, QuietMove, Hide, Unload }

        public bool Ready => driver != null && driver.Sim != null;

        static PendingOrder pending = PendingOrder.None;

        public static bool Targeting
        {
            get { return pending != PendingOrder.None; }
        }

        public static string PendingLabel()
        {
            switch (pending)
            {
                case PendingOrder.AttackMove:
                    return "Click a point to attack-move or an enemy to chase.";
                case PendingOrder.PriorityMove:
                    return "Click a point for Priority Move.";
                case PendingOrder.QuietMove:
                    return "Click a point to move without firing.";
                case PendingOrder.AttackGround:
                    return "Click a point to attack ground.";
                default:
                    return "";
            }
        }

        const float HoldFireDoubleTapSeconds = 0.30f;
        float holdFireTapAt = float.NegativeInfinity;
        readonly List<Unit> holdFireSelection = new List<Unit>();
        Camera cam;
        readonly List<LineRenderer> indirectPreviews = new();
        Material previewMaterial;
        List<Unit> selection = new List<Unit>();
        List<Unit> pool = new List<Unit>();
        bool leftArmed;
        Vector3 leftDownPos;
        bool rightArmed;
        Vector3 rightDownPos;

        void Awake()
        {
            cam = GetComponent<Camera>();
            if (GetComponent<CommandHud>() == null)
                gameObject.AddComponent<CommandHud>();
        }

        void Update()
        {
            if (!Ready)
                return;
            if (Input.GetKeyDown(attackMoveKey))
                Activate(Command.AttackMove);
            else if (Input.GetKeyDown(moveOrderKey))
                Activate(Command.PriorityMove);
            else if (Input.GetKeyDown(attackGroundKey))
                Activate(Command.AttackGround);
            else if (Input.GetKeyDown(KeyCode.Escape))
            {
                pending = PendingOrder.None;
                holdFireTapAt = float.NegativeInfinity;
            }
            if (Input.GetKeyDown(KeyCode.Quote))
                JumpToSelection();
            if (Input.GetKeyDown(unloadKey))
                Activate(Command.Unload);
            if (Input.GetKeyDown(stopKey))
                Activate(Command.Stop);
            if (Input.GetKeyDown(holdFireKey))
                Activate(Command.HoldFire);
            CompleteHoldFireTap(Time.unscaledTime);
            if (Input.GetMouseButtonDown(0))
            {
                leftArmed = !CommandHud.PointerOver;
                leftDownPos = Input.mousePosition;
            }
            if (Input.GetMouseButtonUp(0) && leftArmed)
            {
                leftArmed = false;
                if (CommandHud.PointerOver)
                {
                    RtsCamera.suppressEmptyClick = true;
                }
                else if (pending != PendingOrder.None)
                {
                    if (IsClick(leftDownPos))
                    {
                        ResolveTargetedClick();
                        // The click became an order: don't let the camera
                        // read the same release as an empty-ground deselect.
                        RtsCamera.suppressEmptyClick = true;
                    }
                }
                else if (!IsClick(leftDownPos))
                {
                    BoxSelect();
                }
            }
            if (Input.GetMouseButtonDown(1))
            {
                rightArmed = !CommandHud.PointerOver;
                rightDownPos = Input.mousePosition;
            }
            if (Input.GetMouseButtonUp(1) && rightArmed)
            {
                rightArmed = false;
                if (CommandHud.PointerOver || !IsClick(rightDownPos))
                    return;
                if (RtsCamera.suppressEmptyClick)
                {
                    RtsCamera.suppressEmptyClick = false;
                    return;
                }
                if (pending != PendingOrder.None)
                {
                    pending = PendingOrder.None;
                    return;
                }
                ResolveSmartClick();
            }
            UpdateIndirectPreviews();
        }

        public KeyCode CommandKey(Command command)
        {
            switch (command)
            {
                case Command.PriorityMove: return moveOrderKey;
                case Command.AttackMove: return attackMoveKey;
                case Command.AttackGround: return attackGroundKey;
                case Command.Stop: return stopKey;
                case Command.HoldFire:
                case Command.QuietMove: return holdFireKey;
                case Command.Unload: return unloadKey;
                default: return KeyCode.None;
            }
        }

        public void Activate(Command command)
        {
            if (!Ready || GetCommandSelectionCount() == 0)
                return;
            if (command == Command.HoldFire)
            {
                TapHoldFire(Time.unscaledTime);
                return;
            }
            holdFireTapAt = float.NegativeInfinity;
            switch (command)
            {
                case Command.PriorityMove: pending = PendingOrder.PriorityMove; break;
                case Command.QuietMove: pending = PendingOrder.QuietMove; break;
                case Command.AttackMove: pending = PendingOrder.AttackMove; break;
                case Command.AttackGround: pending = PendingOrder.AttackGround; break;
                case Command.Stop: pending = PendingOrder.None; IssueStop(); break;
                case Command.Hide: pending = PendingOrder.None; IssueHide(); break;
                case Command.Unload: if (HasSelectedTransport()) IssueUnload(); break;
            }
        }

        // Defer the single tap so double F leaves the existing order intact until a target is chosen.
        void TapHoldFire(float now)
        {
            if (now - holdFireTapAt <= HoldFireDoubleTapSeconds)
            {
                Activate(Command.QuietMove);
                return;
            }

            CompleteHoldFireTap(now);
            pending = PendingOrder.None;
            holdFireTapAt = now;
            UnitSelection.CopySelected(holdFireSelection);
        }

        void CompleteHoldFireTap(float now)
        {
            if (float.IsNegativeInfinity(holdFireTapAt) || now - holdFireTapAt <= HoldFireDoubleTapSeconds)
                return;
            holdFireTapAt = float.NegativeInfinity;
            IssueHoldFire();
        }

        public int GetCommandSelectionCount()
        {
            var count = 0;
            var selected = SelectedUnits();
            for (var i = 0; i < selected; i++)
            {
                if (Controllable(selection[i]))
                    count++;
            }
            return count;
        }

        public bool HasSelectedTransport()
        {
            var count = SelectedUnits();
            for (var i = 0; i < count; i++)
            {
                var unit = selection[i];
                if (Controllable(unit) && driver.Sim.HasTransportSeats(unit.unitId))
                    return true;
            }
            return false;
        }

        readonly List<LineRenderer> rangePreviews = new();
        string indirectRangeLabel;

        void UpdateIndirectPreviews()
        {
            var rangesShown = 0;
            var impactsShown = 0;
            indirectRangeLabel = null;
            var battery = driver.Battery;
            if (battery != null && !CommandHud.PointerOver
                && (pending == PendingOrder.AttackGround || pending == PendingOrder.AttackMove))
            {
                var enemy = pending == PendingOrder.AttackMove ? PickUnit() : null;
                var target = Usable(enemy) && enemy.side != driver.playerSide ? enemy.unitId : -1;
                var hasTerrain = PickGround(out var cursor);
                var hasCursor = hasTerrain;
                if (!hasCursor && cam != null)
                {
                    var ray = cam.ScreenPointToRay(Input.mousePosition);
                    if (new Plane(Vector3.up, Vector3.zero).Raycast(ray, out var distance))
                    {
                        cursor = ray.GetPoint(distance);
                        hasCursor = true;
                    }
                }
                var count = SelectedUnits();
                for (var i = 0; i < count; i++)
                {
                    var unit = selection[i];
                    if (!Controllable(unit))
                        continue;
                    for (var slot = 0; slot < OrderBook.MaxSlots; slot++)
                    {
                        var mount = battery.At(unit.unitId, slot);
                        if (mount == null || mount.weapon.maximumRangeM <= 0f)
                            continue;
                        var maxRange = mount.weapon.maximumRangeM;
                        var withinRange = battery.Forecast(unit.unitId, mount, cursor, target,
                            out var origin, out _, out var cep);
                        var circle = PreviewLine(rangePreviews, rangesShown++, "Indirect weapon maximum range", 192);
                        DrawEllipse(circle, battery, origin, Vector3.forward, maxRange, maxRange,
                            new Color(1f, 0.8f, 0.25f, 0.75f), 0.6f);

                        if (hasCursor)
                        {
                            var direction = cursor - origin;
                            direction.y = 0f;
                            direction = direction.sqrMagnitude > 0f ? direction.normalized : Vector3.forward;
                            var aspect = Mathf.Sqrt(Mathf.Max(1f, mount.weapon.alongToCrossRatio));
                            var radius = IndirectTrajectory.ProbabilityRadius(cep, 0.95f);
                            var ring = PreviewLine(indirectPreviews, impactsShown++, "95% impact area", 64);
                            var canFire = hasTerrain && withinRange && mount.ammo.Rounds > 0;
                            DrawEllipse(ring, battery, cursor, direction, radius * aspect, radius / aspect,
                                canFire ? Color.cyan : new Color(1f, 0.4f, 0.3f), 0.35f);
                        }

                        if (indirectRangeLabel == null)
                        {
                            indirectRangeLabel = "Max range " + maxRange.ToString("N0") + " m";
                            if (hasCursor)
                            {
                                var distance = IndirectTrajectory.PlanarRange(origin, cursor);
                                indirectRangeLabel += "  |  Cursor " + distance.ToString("N0") + " m";
                            }
                        }
                    }
                }
            }
            HidePreviews(indirectPreviews, impactsShown);
            HidePreviews(rangePreviews, rangesShown);
        }

        LineRenderer PreviewLine(List<LineRenderer> pool, int index, string name, int segments)
        {
            if (index == pool.Count)
            {
                if (previewMaterial == null)
                    previewMaterial = new Material(Shader.Find("Sprites/Default"));
                var ringObject = new GameObject(name);
                ringObject.transform.SetParent(transform, false);
                var line = ringObject.AddComponent<LineRenderer>();
                line.sharedMaterial = previewMaterial;
                line.loop = true;
                line.positionCount = segments;
                pool.Add(line);
            }
            return pool[index];
        }

        void DrawEllipse(LineRenderer ring, IndirectBattery battery, Vector3 center,
            Vector3 forward, float along, float across, Color color, float groundOffset)
        {
            ring.enabled = true;
            ring.startColor = color;
            ring.endColor = color;
            ring.widthMultiplier = Mathf.Max(0.2f, Vector3.Distance(cam.transform.position, center) * 0.001f);
            var side = new Vector3(forward.z, 0f, -forward.x);
            for (var i = 0; i < ring.positionCount; i++)
            {
                var angle = i * (2f * Mathf.PI / ring.positionCount);
                var sample = center + forward * (along * Mathf.Cos(angle)) + side * (across * Mathf.Sin(angle));
                sample.y = battery.Ground(sample) + groundOffset;
                ring.SetPosition(i, sample);
            }
        }

        static void HidePreviews(List<LineRenderer> lines, int first)
        {
            for (var i = first; i < lines.Count; i++)
                lines[i].enabled = false;
        }

        void OnDisable()
        {
            pending = PendingOrder.None;
            indirectRangeLabel = null;
            HidePreviews(indirectPreviews, 0);
            HidePreviews(rangePreviews, 0);
        }

        void OnDestroy()
        {
            if (previewMaterial != null)
                Destroy(previewMaterial);
        }

        bool IsClick(Vector3 downPos)
        {
            return (Input.mousePosition - downPos).magnitude < clickThresholdPx;
        }

        static bool Queueing()
        {
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        }

        void OnGUI()
        {
            if (indirectRangeLabel != null)
            {
                var mouse = Input.mousePosition;
                var x = Mathf.Clamp(mouse.x + 16f, 0f, Mathf.Max(0f, Screen.width - 270f));
                var y = Mathf.Clamp(Screen.height - mouse.y + 18f, 0f, Mathf.Max(0f, Screen.height - 24f));
                GUI.Box(new Rect(x, y, 270f, 24f), indirectRangeLabel);
            }
            if (!leftArmed || pending != PendingOrder.None || IsClick(leftDownPos))
                return;
            var a = leftDownPos;
            var b = Input.mousePosition;
            var rect = new Rect(Mathf.Min(a.x, b.x), Screen.height - Mathf.Max(a.y, b.y),
                Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));
            GUI.Box(rect, "");
        }

        // Drag box: own-side units inside the screen rect. Shift adds.
        void BoxSelect()
        {
            if (cam == null)
                return;
            var a = leftDownPos;
            var b = Input.mousePosition;
            var x0 = Mathf.Min(a.x, b.x);
            var x1 = Mathf.Max(a.x, b.x);
            var y0 = Mathf.Min(a.y, b.y);
            var y1 = Mathf.Max(a.y, b.y);
            var add = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!add)
                UnitSelection.Clear();
            var n = UnitSelection.CopyAll(pool);
            for (var i = 0; i < n; i++)
            {
                var unit = pool[i];
                if (unit.side != driver.playerSide)
                    continue;
                var sp = cam.WorldToScreenPoint(unit.transform.position);
                if (sp.z >= 0f && sp.x >= x0 && sp.x <= x1 && sp.y >= y0 && sp.y <= y1)
                    unit.selected = true;
            }
        }

        Unit PickUnit()
        {
            RaycastHit hitInfo;
            if (cam == null)
                return null;
            if (!Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out hitInfo))
                return null;
            if (hitInfo.collider == null)
                return null;
            return hitInfo.collider.GetComponentInParent<Unit>();
        }

        bool PickGround(out Vector3 point)
        {
            point = new Vector3();
            if (cam == null)
                return false;
            return driver.GroundPoint(cam, Input.mousePosition, out point);
        }

        int SelectedUnits()
        {
            return UnitSelection.CopySelected(selection);
        }

        bool Usable(Unit unit)
        {
            return unit != null && unit.unitId >= 0 && driver.Sim.IsAlive(unit.unitId);
        }

        bool Controllable(Unit unit)
        {
            return Usable(unit) && unit.side == driver.playerSide && !driver.Sim.IsRiding(unit.unitId);
        }

        void ResolveTargetedClick()
        {
            var mode = pending;
            var queue = Queueing();
            var picked = PickUnit();
            if (picked != null && picked.side != driver.playerSide && Usable(picked)
                && driver.Sim.IsAlive(picked.unitId))
            {
                if (mode == PendingOrder.AttackMove)
                {
                    var n = SelectedUnits();
                    for (var i = 0; i < n; i++)
                    {
                        if (Controllable(selection[i]))
                        {
                            if (queue)
                                driver.Sim.QueueChase(selection[i].unitId, picked.unitId);
                            else
                                driver.Sim.SetChase(selection[i].unitId, picked.unitId);
                        }
                    }
                    pending = PendingOrder.None;
                    return;
                }
                if (mode == PendingOrder.AttackGround)
                {
                    var pos = picked.transform.position;
                    IssueAttackGround(pos.x, pos.z, Queueing());
                    return;
                }
                pending = PendingOrder.None;
                return; // Move + unit click: no ground to move to, exit mode
            }
            Vector3 point;
            if (!PickGround(out point))
                return;
            if (mode == PendingOrder.AttackMove)
            {
                var n = SelectedUnits();
                for (var i = 0; i < n; i++)
                {
                    if (Controllable(selection[i]))
                    {
                        if (queue)
                            driver.Sim.QueuePointOrder(selection[i].unitId, UnitOrder.AttackMove, point.x, point.z);
                        else
                            driver.Sim.SetAttackMove(selection[i].unitId, point.x, point.z);
                    }
                }
                pending = PendingOrder.None;
            }
            else if (mode == PendingOrder.PriorityMove || mode == PendingOrder.QuietMove)
            {
                IssueMove(point, queue, priority: mode == PendingOrder.PriorityMove);
                pending = PendingOrder.None;
            }
            else
            {
                IssueAttackGround(point.x, point.z, queue);
            }
        }

        void ResolveSmartClick()
        {
            holdFireTapAt = float.NegativeInfinity;
            var queue = Queueing();
            var picked = PickUnit();
            if (picked != null && picked.side != driver.playerSide && Usable(picked)
                && driver.Sim.IsAlive(picked.unitId))
            {
                var n = SelectedUnits();
                for (var i = 0; i < n; i++)
                {
                    if (Controllable(selection[i]))
                    {
                        if (queue)
                            driver.Sim.QueueChase(selection[i].unitId, picked.unitId);
                        else
                            driver.Sim.SetChase(selection[i].unitId, picked.unitId);
                    }
                }
                return;
            }
            if (Usable(picked) && picked.side == driver.playerSide)
            {
                var boarding = false;
                var n = SelectedUnits();
                for (var i = 0; i < n; i++)
                {
                    if (Controllable(selection[i]))
                        boarding |= driver.Sim.SetBoard(selection[i].unitId, picked.unitId, queue);
                }
                if (boarding)
                    return;
            }
            Vector3 point;
            if (picked != null)
                point = picked.transform.position;
            else if (!PickGround(out point))
                return;
            IssueMove(point, queue, priority: true);
        }

        void IssueMove(Vector3 point, bool queue, bool priority)
        {
            var count = SelectedUnits();
            for (var i = 0; i < count; i++)
            {
                var unit = selection[i];
                if (!Controllable(unit))
                    continue;
                if (queue)
                    driver.Sim.QueuePointOrder(unit.unitId, priority ? UnitOrder.PriorityMove : UnitOrder.Move, point.x, point.z);
                else if (priority)
                    driver.Sim.SetPriorityMove(unit.unitId, point.x, point.z);
                else
                    driver.Sim.SetMove(unit.unitId, point.x, point.z);
            }
        }

        void IssueAttackGround(float x, float z, bool queue)
        {
            var n = SelectedUnits();
            for (var i = 0; i < n; i++)
            {
                if (Controllable(selection[i]))
                {
                    if (queue)
                        driver.Sim.QueueAttackGround(selection[i].unitId, x, z);
                    else
                        driver.Sim.SetAttackGround(selection[i].unitId, x, z);
                }
            }
            pending = PendingOrder.None;
        }

        void IssueUnload()
        {
            var n = SelectedUnits();
            for (var i = 0; i < n; i++)
            {
                if (Controllable(selection[i]))
                    driver.Sim.Unload(selection[i].unitId);
            }
        }

        void IssueStop()
        {
            var n = SelectedUnits();
            for (var i = 0; i < n; i++)
            {
                if (Controllable(selection[i]))
                    driver.Sim.Stop(selection[i].unitId);
            }
        }

        // Quote: center the camera on the selection centroid.
        void JumpToSelection()
        {
            var n = SelectedUnits();
            var cx = 0f;
            var cz = 0f;
            var count = 0;
            for (var i = 0; i < n; i++)
            {
                var unit = selection[i];
                if (!Usable(unit))
                    continue;
                cx += unit.transform.position.x;
                cz += unit.transform.position.z;
                count++;
            }
            if (count == 0 || cam == null)
                return;
            var rts = cam.GetComponent<RtsCamera>();
            if (rts != null)
                rts.JumpTo(new Vector3(cx / count, 0f, cz / count));
        }

        void IssueHide()
        {
            var count = SelectedUnits();
            for (var i = 0; i < count; i++)
            {
                var unit = selection[i];
                if (Controllable(unit))
                    driver.Sim.SetHide(unit.unitId);
            }
        }

        void IssueHoldFire()
        {
            foreach (var unit in holdFireSelection)
            {
                if (Controllable(unit))
                    driver.Sim.SetHoldFire(unit.unitId);
            }
            holdFireSelection.Clear();
        }
    }
}
