using System.Collections.Generic;
using UnityEngine;
using CommandKind = Sim.Protocol.CommandKind;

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
        public ScenarioBootstrap driver;
        public KeyCode attackMoveKey = KeyCode.A;
        [UnityEngine.Serialization.FormerlySerializedAs("quietMoveKey")]
        public KeyCode moveOrderKey = KeyCode.D;
        public KeyCode stopKey = KeyCode.S;
        public KeyCode holdFireKey = KeyCode.F;
        public KeyCode attackGroundKey = KeyCode.G;
        public KeyCode unloadKey = KeyCode.U;
        public KeyCode flightHeightKey = KeyCode.H;
        public KeyCode deleteKey = KeyCode.Delete;
        public KeyCode sprintKey = KeyCode.Q;
        public float clickThresholdPx = 5f;

        public enum PendingOrder { None, AttackMove, PriorityMove, QuietMove, AttackGround, Land }
        public enum Command { AttackMove, Stop, PriorityMove, HoldFire, AttackGround, QuietMove, Hide, Unload, Land, FlightHeight, Delete, Sprint, ArtilleryBurst }

        public bool Ready => driver != null && driver.Match != null;
        internal bool ConfirmingDelete => deleteSelection.Count > 0;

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
                case PendingOrder.Land:
                    return "Click where the aircraft should come to a stop.";
                default:
                    return "";
            }
        }

        const float HoldFireDoubleTapSeconds = 0.30f;
        float holdFireTapAt = float.NegativeInfinity;
        readonly List<Unit> holdFireSelection = new List<Unit>();
        readonly List<Unit> deleteSelection = new List<Unit>();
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
            if (ConfirmingDelete)
            {
                if (RtsInput.KeyDown(KeyCode.Escape))
                    CancelDelete();
                return;
            }
            if (RtsInput.KeyDown(deleteKey))
            {
                Activate(Command.Delete);
                return;
            }
            if (RtsInput.KeyDown(attackMoveKey))
                Activate(Command.AttackMove);
            else if (RtsInput.KeyDown(moveOrderKey))
                Activate(Command.PriorityMove);
            else if (RtsInput.KeyDown(attackGroundKey))
                Activate(Command.AttackGround);
            else if (RtsInput.KeyDown(KeyCode.Escape))
            {
                pending = PendingOrder.None;
                holdFireTapAt = float.NegativeInfinity;
            }
            if (RtsInput.KeyDown(KeyCode.Quote))
                JumpToSelection();
            if (RtsInput.KeyDown(unloadKey))
                Activate(Command.Unload);
            if (RtsInput.KeyDown(flightHeightKey))
                Activate(Command.FlightHeight);
            if (RtsInput.KeyDown(sprintKey))
                Activate(Command.Sprint);
            if (RtsInput.KeyDown(stopKey))
                Activate(Command.Stop);
            if (RtsInput.KeyDown(holdFireKey))
                Activate(Command.HoldFire);
            CompleteHoldFireTap(Time.unscaledTime);
            if (RtsInput.MouseDown(0))
            {
                leftArmed = !CommandHud.PointerOver;
                leftDownPos = RtsInput.MousePosition;
            }
            if (RtsInput.MouseUp(0) && leftArmed)
            {
                leftArmed = false;
                if (!CommandHud.PointerOver)
                {
                    if (pending != PendingOrder.None)
                    {
                        if (IsClick(leftDownPos))
                            ResolveTargetedClick();
                    }
                    else if (!IsClick(leftDownPos))
                    {
                        BoxSelect();
                    }
                    else
                    {
                        var unit = PickUnit();
                        if (unit != null)
                            unit.SelectFromClick();
                        else
                            UnitSelection.Clear();
                    }
                }
            }
            if (RtsInput.MouseDown(1))
            {
                rightArmed = !CommandHud.PointerOver;
                rightDownPos = RtsInput.MousePosition;
            }
            if (RtsInput.MouseUp(1) && rightArmed)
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
                case Command.FlightHeight: return flightHeightKey;
                case Command.Delete: return deleteKey;
                case Command.Sprint: return sprintKey;
                default: return KeyCode.None;
            }
        }

        public void Activate(Command command)
        {
            if (!Ready || ConfirmingDelete || GetCommandSelectionCount() == 0)
                return;
            if (command == Command.Sprint || command == Command.ArtilleryBurst)
            {
                var kind = command == Command.Sprint ? CommandKind.Sprint : CommandKind.ArtilleryBurst;
                foreach (var unit in selection)
                    if (Controllable(unit) && TryReadAbility(command, unit.unitId, out var ability) &&
                        ability.CooldownSeconds <= 0f)
                        driver.Match.IssueAbilityCommand(unit.unitId, kind);
                return;
            }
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
                case Command.Land: if (HasSelectedLandingAircraft()) pending = PendingOrder.Land; break;
                case Command.FlightHeight: if (HasSelectedAircraft()) CycleFlightHeight(); break;
                case Command.Delete: RequestDelete(); break;
            }
        }

        bool TryReadAbility(Command command, int id, out AbilityState state) => command == Command.Sprint
            ? driver.Match.Orders.TryGetSprint(id, out state)
            : driver.Match.Orders.TryGetArtilleryBurst(id, out state);

        internal bool SelectedSprint(out AbilityState state, out bool allAutocast) =>
            SelectedAbility(Command.Sprint, out state, out allAutocast);

        internal bool SelectedArtilleryBurst(out AbilityState state, out bool allAutocast) =>
            SelectedAbility(Command.ArtilleryBurst, out state, out allAutocast);

        bool SelectedAbility(Command command, out AbilityState state, out bool allAutocast)
        {
            state = default;
            allAutocast = true;
            bool found = false;
            SelectedUnits();
            foreach (var unit in selection)
            {
                if (!Controllable(unit) || !TryReadAbility(command, unit.unitId, out var ability))
                    continue;
                allAutocast &= ability.Autocast;
                if (!found || ability.CooldownSeconds < state.CooldownSeconds)
                    state = ability;
                found = true;
            }
            return found;
        }

        internal void ToggleSprintAutocast() => ToggleAbilityAutocast(Command.Sprint);

        internal void ToggleArtilleryBurstAutocast() => ToggleAbilityAutocast(Command.ArtilleryBurst);

        void ToggleAbilityAutocast(Command command)
        {
            if (!Ready || ConfirmingDelete || !SelectedAbility(command, out _, out var allAutocast)) return;
            var kind = command == Command.Sprint
                ? CommandKind.SetSprintAutocast : CommandKind.SetArtilleryBurstAutocast;
            foreach (var unit in selection)
                if (Controllable(unit) && TryReadAbility(command, unit.unitId, out _))
                    driver.Match.IssueAbilityCommand(unit.unitId, kind, allAutocast ? 0 : 1);
        }

        void RequestDelete()
        {
            var count = SelectedUnits();
            for (var i = 0; i < count; i++)
                if (Controllable(selection[i]))
                    deleteSelection.Add(selection[i]);
            pending = PendingOrder.None;
            leftArmed = rightArmed = false;
            UpdateIndirectPreviews();
        }

        internal void ConfirmDelete()
        {
            if (Ready)
                foreach (var unit in deleteSelection)
                    if (Controllable(unit))
                        driver.Match.IssueOrder(unit.unitId, UnitOrder.Delete);
            CancelDelete();
        }

        internal void CancelDelete() => deleteSelection.Clear();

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

        public bool HasSelectedLandingAircraft()
        {
            var count = SelectedUnits();
            for (int i = 0; i < count; i++)
                if (Controllable(selection[i]) && driver.Match.Orders.CanLand(selection[i].unitId))
                    return true;
            return false;
        }

        public bool HasSelectedAircraft()
        {
            var count = SelectedUnits();
            for (int i = 0; i < count; i++)
                if (Controllable(selection[i]) && driver.Match.Orders.IsAir(selection[i].unitId))
                    return true;
            return false;
        }

        public PreferredHeight SelectedAirPreference()
        {
            var count = SelectedUnits();
            for (int i = 0; i < count; i++)
                if (Controllable(selection[i]) && driver.Match.Orders.IsAir(selection[i].unitId))
                    return driver.Match.Orders.AirPreference(selection[i].unitId);
            return PreferredHeight.Medium;
        }

        // No AsHighAsPractical step: that band implies sensor and weapon
        // range knowledge the design does not have yet.
        static readonly PreferredHeight[] HeightCycle =
        {
            PreferredHeight.AsLowAsPossible, PreferredHeight.Low, PreferredHeight.Medium,
            PreferredHeight.AsHighAsPossible
        };

        void CycleFlightHeight()
        {
            var count = SelectedUnits();
            var current = PreferredHeight.Medium;
            for (int i = 0; i < count; i++)
                if (Controllable(selection[i]) && driver.Match.Orders.IsAir(selection[i].unitId))
                {
                    current = driver.Match.Orders.AirPreference(selection[i].unitId);
                    break;
                }
            var next = HeightCycle[0];
            for (int i = 0; i < HeightCycle.Length; i++)
                if (HeightCycle[i] == current)
                {
                    next = HeightCycle[(i + 1) % HeightCycle.Length];
                    break;
                }
            for (int i = 0; i < count; i++)
                if (Controllable(selection[i]) && driver.Match.Orders.IsAir(selection[i].unitId))
                    driver.Match.IssueAirPreference(selection[i].unitId, next);
        }

        public bool HasSelectedTransport()
        {
            var count = SelectedUnits();
            for (var i = 0; i < count; i++)
            {
                var unit = selection[i];
                if (Controllable(unit) && driver.Match.Orders.HasTransportSeats(unit.unitId))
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
                var count = SelectedUnits();
                for (var i = 0; i < count; i++)
                {
                    var unit = selection[i];
                    if (!Controllable(unit))
                        continue;
                    for (var slot = 0; slot < Sim.Core.Simulation.GameplayUnits.MaxSlots; slot++)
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

                        if (hasTerrain)
                        {
                            var direction = cursor - origin;
                            direction.y = 0f;
                            direction = direction.sqrMagnitude > 0f ? direction.normalized : Vector3.forward;
                            var aspect = Mathf.Sqrt(Mathf.Max(1f, mount.weapon.alongToCrossRatio));
                            var radius = IndirectTrajectory.ProbabilityRadius(cep, 0.95f);
                            var ring = PreviewLine(indirectPreviews, impactsShown++, "95% impact area", 64);
                            var canFire = withinRange && mount.Rounds > 0;
                            DrawEllipse(ring, battery, cursor, direction, radius * aspect, radius / aspect,
                                canFire ? Color.cyan : new Color(1f, 0.4f, 0.3f), 0.35f);
                        }

                        if (indirectRangeLabel == null)
                        {
                            indirectRangeLabel = "Max range " + maxRange.ToString("N0") + " m";
                            if (hasTerrain)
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
            CancelDelete();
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
            return (RtsInput.MousePosition - downPos).magnitude < clickThresholdPx;
        }

        static bool Queueing()
        {
            return RtsInput.EitherHeld(KeyCode.LeftShift, KeyCode.RightShift);
        }

        void OnGUI()
        {
            if (indirectRangeLabel != null)
            {
                var mouse = RtsInput.MousePosition;
                var x = Mathf.Clamp(mouse.x + 16f, 0f, Mathf.Max(0f, Screen.width - 270f));
                var y = Mathf.Clamp(Screen.height - mouse.y + 18f, 0f, Mathf.Max(0f, Screen.height - 24f));
                GUI.Box(new Rect(x, y, 270f, 24f), indirectRangeLabel);
            }
            if (!leftArmed || pending != PendingOrder.None || IsClick(leftDownPos))
                return;
            var a = leftDownPos;
            var b = RtsInput.MousePosition;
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
            var b = RtsInput.MousePosition;
            var x0 = Mathf.Min(a.x, b.x);
            var x1 = Mathf.Max(a.x, b.x);
            var y0 = Mathf.Min(a.y, b.y);
            var y1 = Mathf.Max(a.y, b.y);
            var add = RtsInput.EitherHeld(KeyCode.LeftShift, KeyCode.RightShift);
            if (!add)
                UnitSelection.Clear();
            var n = UnitSelection.CopyAll(pool);
            for (var i = 0; i < n; i++)
            {
                var unit = pool[i];
                if (unit.side != driver.playerSide || !Usable(unit) ||
                    !unit.TryGetSelectionPosition(out var position))
                    continue;
                var sp = cam.WorldToScreenPoint(position);
                if (sp.z >= 0f && sp.x >= x0 && sp.x <= x1 && sp.y >= y0 && sp.y <= y1)
                    unit.selected = true;
            }
        }

        Unit PickUnit() => driver.Presentation.PickUnit(cam, RtsInput.MousePosition);

        bool PickGround(out Vector3 point)
        {
            point = new Vector3();
            if (cam == null)
                return false;
            return driver.Presentation.GroundPoint(cam, RtsInput.MousePosition, out point);
        }

        int SelectedUnits()
        {
            return UnitSelection.CopySelected(selection);
        }

        bool Usable(Unit unit)
        {
            return unit != null && unit.isActiveAndEnabled && unit.TrySnapshot(out var state) &&
                state.Health > 0 && !state.IsInside;
        }

        bool Controllable(Unit unit)
        {
            return unit != null && unit.TrySnapshot(out var state) && state.Health > 0 &&
                state.Team == driver.playerSide && !state.IsRiding;
        }

        void ResolveTargetedClick()
        {
            var mode = pending;
            var queue = Queueing();
            var picked = PickUnit();
            if (picked != null && picked.side != driver.playerSide && Usable(picked))
            {
                if (mode == PendingOrder.AttackMove)
                {
                    var n = SelectedUnits();
                    for (var i = 0; i < n; i++)
                    {
                        if (Controllable(selection[i]))
                        {
                            driver.Match.IssueOrder(selection[i].unitId, UnitOrder.Chase, target: picked.unitId, queue: queue);
                        }
                    }
                    pending = PendingOrder.None;
                    return;
                }
                if (mode == PendingOrder.AttackGround)
                {
                    if (picked.TryGetSelectionPosition(out var pos))
                        IssueAttackGround(pos.x, pos.z, queue);
                    return;
                }
                pending = PendingOrder.None;
                return; // Move + unit click: no ground to move to, exit mode
            }
            Vector3 point;
            if (!PickGround(out point))
                return;
            if (mode == PendingOrder.Land)
            {
                var count = SelectedUnits();
                for (int i = 0; i < count; i++)
                    if (Controllable(selection[i]) && driver.Match.Orders.CanLand(selection[i].unitId))
                        driver.Match.IssueOrder(selection[i].unitId, UnitOrder.Land, point.x, point.z, queue: queue);
                pending = PendingOrder.None;
            }
            else if (mode == PendingOrder.AttackMove)
            {
                var n = SelectedUnits();
                for (var i = 0; i < n; i++)
                {
                    if (Controllable(selection[i]))
                    {
                        driver.Match.IssueOrder(selection[i].unitId, UnitOrder.AttackMove, point.x, point.z, queue: queue);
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
            if (picked != null && picked.side != driver.playerSide && Usable(picked))
            {
                var n = SelectedUnits();
                for (var i = 0; i < n; i++)
                {
                    if (Controllable(selection[i]))
                    {
                        driver.Match.IssueOrder(selection[i].unitId, UnitOrder.Chase, target: picked.unitId, queue: queue);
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
                    if (Controllable(selection[i]) && driver.Match.Orders.CanBoard(selection[i].unitId, picked.unitId))
                    {
                        driver.Match.IssueOrder(selection[i].unitId, UnitOrder.Board, target: picked.unitId, queue: queue);
                        boarding = true;
                    }
                }
                if (boarding)
                    return;
            }
            Vector3 point;
            if ((picked == null || !picked.TryGetSelectionPosition(out point)) && !PickGround(out point))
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
                driver.Match.IssueOrder(unit.unitId, priority ? UnitOrder.PriorityMove : UnitOrder.Move,
                    point.x, point.z, queue: queue);
            }
        }

        void IssueAttackGround(float x, float z, bool queue)
        {
            var n = SelectedUnits();
            for (var i = 0; i < n; i++)
            {
                if (Controllable(selection[i]))
                {
                    driver.Match.IssueOrder(selection[i].unitId, UnitOrder.AttackGround, x, z, queue: queue);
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
                    driver.Match.IssueUnload(selection[i].unitId);
            }
        }

        void IssueStop()
        {
            var n = SelectedUnits();
            for (var i = 0; i < n; i++)
            {
                if (Controllable(selection[i]))
                    driver.Match.IssueOrder(selection[i].unitId, UnitOrder.Idle);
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
                if (!Usable(unit) || !unit.TryGetSelectionPosition(out var position))
                    continue;
                cx += position.x;
                cz += position.z;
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
                    driver.Match.IssueOrder(unit.unitId, UnitOrder.Hide);
            }
        }

        void IssueHoldFire()
        {
            foreach (var unit in holdFireSelection)
            {
                if (Controllable(unit))
                    driver.Match.IssueOrder(unit.unitId, UnitOrder.HoldFire);
            }
            holdFireSelection.Clear();
        }
    }
}
