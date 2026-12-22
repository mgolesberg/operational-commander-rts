// Basic unit orders for direct control AND the future subordinate AI:
// both issue the same orders, so delegation dogfoods this code. Pure C#,
// deterministic, headless-capable: movement, facing, acquisition, firing,
// and damage resolve here; Unity views sync from outside.
//
// Conventions: yaw radians, 0 = +Z, forward = (sin yaw, cos yaw),
// matching BodyArmor/Flanking. Sim arrays are id-indexed (ids from
// UnitTracker, never recycled in practice); resolve scratch is rebuilt
// in slot order every tick. Dead units leave the tracker at end of
// damage phase.
//
// Approximations (stage 1): turn_radius selects pivot-vs-steer but its
// value is not simulated (no Dubins); separation is a capped push; one flow field recomputed
// whenever the goal changes.
using System;
using System.Collections.Generic;
using Sim.Core;

namespace OCP
{
    public enum UnitOrder : byte
    {
        Idle, Hide, Move, PriorityMove, AttackMove, Chase, AttackGround, HoldFire, Board, Land, Delete
    }
    // No Stop state: Stop() issues Idle (confirmed design).

    public struct OrderState
    {
        public UnitOrder order;
        public float destX;
        public float destZ;
        public int targetId;
        public float attackX;
        public float attackZ;
        public bool holding; // attack-move stopped on contact
    }

    public struct SlotArgs
    {
        public int weaponId;
        public int damage; // milli-HP per hit
        public float period;
        public float maxRange;
        // Authored probability against a 1 m square at 500 m. Null accepts
        // pre-calibrated sigma from existing programmatic callers.
        public float? accuracy1m2At500M;
        public float movingAccuracyReduction;
        public float sigma;
        public float traverseHalfRad;
        public float traverseRadS;
        public float mountDirRad;
        public float muzzleForwardM, muzzleRightM;
        public bool limitElevation;
        public float minElevationRad;
        public float maxElevationRad;
        public float elevationRadS;
        public float movingSigmaIncrease;
        public float firingSpeedReduction;
        public bool avoidInfantry;
    }

    public enum LocomotionClass
    {
        Unspecified = 0,
        Leg = 1,
        Track = 2,
        Wheeled = 3,
        Walker = 4,
        Hover = 5
    }

    // F-036: how an air unit moves. None marks a ground unit; any other
    // value marks an air unit and selects its steering model. Rotary classes
    // (QuadPlus, BasicHelo, ForwardVtol) can hover and turn in place;
    // ForwardOnly keeps momentum, turns at its yaw rate, and cannot fly
    // slower than its minimum forward speed while airborne.
    public enum AirMovementClass : byte
    {
        None = 0,
        QuadPlus = 1,
        BasicHelo = 2,
        ForwardOnly = 3,
        ForwardVtol = 4
    }

    // F-036: altitude bands above ground level, shared by aircraft and AA.
    public enum AltitudeBand : byte { Low = 0, Medium = 1, High = 2 }

    // F-036: preferred height above ground level. Medium is the zero value
    // so a default SpawnArgs gets the ticketed default.
    public enum PreferredHeight : byte
    {
        Medium = 0,
        AsLowAsPossible = 1,
        Low = 2,
        AsHighAsPractical = 3,
        AsHighAsPossible = 4
    }

    // F-036: when a detonates==true unit may engage on its own.
    public enum EngageMode : byte { ExplicitOnly = 0, AnyTarget = 1 }

    public enum AirEventKind : byte { Detonated = 0, Crashed = 1, Landed = 2, TookOff = 3, TakeoffAssist = 4, Destroyed = 5 }
    public enum AirDetonationCause : byte { Damage, Terrain, Unit, Building }

    public struct AirDetonationTrace
    {
        public AirDetonationCause cause;
        public int contactUnitId;
        public float contactTickFraction;
        public SimShot ray;
        public SimResolveHit rayResult;
        public int rayUnitId;
        public int rolledDamageMhp, directArmorMhp, resolvedDamageMhp, hpLostMhp;
    }

    // Transient per-tick air events for the Unity presenter (destruction
    // fireball, landing/takeoff cues, takeoff-assist plume). Cleared every
    // tick like FiredShots; never checkpointed.
    public struct AirEvent
    {
        public int unitId;
        public AirEventKind kind;
        public float x, y, z;
        public float vx, vy, vz;
        public float yaw, pitch, roll;
        public AirDetonationTrace? detonation;
    }

    public struct SpawnArgs
    {
        public LocomotionClass locomotion;
        public float x;
        public float z;
        public float yaw;
        public int side;
        public DirectFireDomain domain;
        public int hp; // milli-HP
        public float radius;
        public float hitboxWidth;
        public float hitboxLength;
        public float topY;
        public float topSpeed;
        public float reverseSpeed;
        public float forwardAcceleration;
        public float reverseAcceleration;
        public float braking;
        public float reverseMoveDistance;
        public float rotRadS;
        public float turnRadius;
        public float armorMin;
        public float armorMax;
        public int armorDirect; // milli-HP points
        public int armorBlast; // milli-HP points
        public int resistedWeaponId;
        public int damageReduction; // milli-HP subtracted when the resisted weapon hits
        public float indirectRange;
        // Auto-acquisition engagement ceiling, meters south (map +Z). The unit
        // only auto-targets enemies at or north of this line; explicit Chase
        // and Attack Ground orders bypass it (user override wins). Zero or
        // negative means unlimited.
        public float maxTargetZ;
        public bool foldsIntoTwoSeats;
        public int internalSpots;
        public int externalSpots;
        public SlotArgs[] slots; // up to MaxSlots

        // F-036/F-037 air parameters. airClass None (default) is a ground
        // unit and ignores every field below.
        public AirMovementClass airClass;
        public bool wings;
        // A winged aircraft with zero flight minimum can author a separate stall speed.
        public float stallSpeedMS;
        // Fly into the target (or ground) and explode instead of firing.
        public bool detonates;
        // Floor above the terrain under the unit, meters AGL. <=0 keeps 15.
        public float minFlightHeightM;
        public PreferredHeight preferredHeight;
        // Ceiling AGL, meters. <=0 means unbounded.
        public float maxHeightM;
        // Null disables landing. Zero permits a vertical landing. A positive
        // distance is the strip length from final approach entry to a stop.
        public float? minLandingDistanceM;
        // Takeoff strip needs, meters. <=0 means vertical takeoff for rotary
        // classes and no takeoff for forward-only.
        public float minTakeoffDistanceM;
        // OWA warhead for detonates==true (milli-HP and cm, unified
        // resolver bases). Placeholder until gravity bombs land.
        public int warheadBlastMhp;
        public int warheadFragMhp;
        public int warheadLethalCm;
        public int warheadCasualtyCm;
        public int warheadForwardReachCm;
        public int warheadMaxDirectMhp;
        public EngageMode engageMode;
        public bool takeoffAssist;
        // Placeholder hardpoints and gravity-bomb handling (F-037): stored
        // and checkpointed, no behavior yet.
        public int hardpoints;
        public bool gravityBombCapable;
        // Forward-only minimum forward speed while airborne, m/s.
        public float minSpeedMS;
        // Taxi speed on the ground, m/s. <=0 keeps 5.
        public float taxiSpeedMS;
        // Initial altitude AGL for air spawns, meters. <=0 keeps minimum
        // flight height. Ground units ignore it.
        public float spawnAltM;
        // Spawn parked on the ground (air units only). Takeoff needs a
        // minTakeoffDistanceM run; landing strips are not required.
        public bool startLanded;
    }

    public struct FiredShot
    {
        public int shooterId, weaponSlot;
        public float ox;
        public float oy;
        public float oz;
        public float dx;
        public float dy;
        public float dz;
        public float dist;
        public int damage; // milli-HP per hit
        public DirectFireDomain domain;
        public int weaponId;
    }

    // (observerId, targetId) visibility hook. Null = everything observed
    // (vision off); the fog/vision system plugs in here later.
    public delegate bool ObservedFn(int observerId, int targetId);

    internal sealed class GameplayOrderState
    {
        internal readonly OrderState[] Active;
        internal readonly Queue<OrderState>[] Queues;

        internal readonly int[][] Passengers;
        internal readonly int[] InternalSpots;
        internal readonly int[] Carrier;
        internal readonly int[] Seat;

        private readonly ITerrainQueries terrain;

        internal GameplayOrderState(int capacity, ITerrainQueries terrain)
        {
            this.terrain = terrain;
            Passengers = new int[capacity][];
            InternalSpots = new int[capacity];
            Carrier = new int[capacity];
            Seat = new int[capacity];
            Active = new OrderState[capacity];
            Queues = new Queue<OrderState>[capacity];
            for (int id = 0; id < capacity; id++)
                Queues[id] = new Queue<OrderState>();
        }

        // Views only: copies up to buffer.Length queued legs, oldest
        // first, without disturbing the queue. Returns the count copied.
        // The struct enumerator keeps this allocation-free.
        internal int CopyQueue(int id, OrderState[] buffer)
        {
            var n = 0;
            foreach (OrderState st in Queues[id])
            {
                if (n >= buffer.Length)
                    break;
                buffer[n] = st;
                n++;
            }
            return n;
        }

        internal void AdvanceOrder(Sim.Core.Simulation.GameplayUnits actions, int id, ref TrackedUnit u, float dt, float now)
        {
            var st = Active[id];
            switch (st.order)
            {
                case UnitOrder.Board:
                    actions.BoardAct(id, ref u, st.targetId, dt, now);
                    return;
                case UnitOrder.Hide:
                    actions.HideAct(id, ref u, dt, now);
                    return;
                case UnitOrder.Idle:
                    actions.IdleAct(id, ref u, dt, now);
                    return;
                case UnitOrder.Move:
                    actions.Travel(id, ref u, st.destX, st.destZ, dt, now);
                    return;
                case UnitOrder.PriorityMove:
                    actions.Travel(id, ref u, st.destX, st.destZ, dt, now);
                    actions.FireAll(id, ref u, dt, now);
                    return;
                case UnitOrder.AttackMove:
                    actions.AttackMoveAct(id, ref u, dt, now);
                    return;
                case UnitOrder.Chase:
                    actions.ChaseAct(id, ref u, dt, now);
                    return;
                case UnitOrder.AttackGround:
                    actions.AttackGroundAct(id, ref u, dt, now);
                    return;
                case UnitOrder.HoldFire:
                    actions.HoldFireAct(id, ref u, dt, now);
                    return;
            }
        }

        internal void SetHide(int id, IUnitPositionRegistry tracker)
        {
            var order = Active[id];
            order.order = UnitOrder.Hide;
            order.holding = false;
            TrackedUnit unit;
            if (tracker.TryGet(id, out unit))
            {
                FindTrenchBottom(unit.x, unit.z, out order.destX, out order.destZ);
            }
            Active[id] = order;
            Queues[id].Clear();
        }

        internal void SetBoard(int id, int vehicle, bool append)
        {
            var order = new OrderState { order = UnitOrder.Board, targetId = vehicle };
            if (append && Active[id].order != UnitOrder.Idle)
                Queues[id].Enqueue(order);
            else
            {
                Queues[id].Clear();
                Active[id] = order;
            }
        }

        // Nearest cell 2m+ below the hider, tie-broken by distance. False
        // when already at the bottom (or on open ground): hold instead.
        bool FindTrenchBottom(float x, float z, out float bx, out float bz)
        {
            var ix = (int)x;
            var iz = (int)z;
            var startH = terrain.HeightAt(ix, iz);
            var r = (int)Sim.Core.Simulation.GameplayUnits.HideSeekM;
            var found = false;
            var bestD2 = float.PositiveInfinity;
            bx = x;
            bz = z;
            for (var dz = -r; dz <= r; dz++)
            {
                for (var dx = -r; dx <= r; dx++)
                {
                    var cx = ix + dx;
                    var cz = iz + dz;
                    if (!terrain.InBounds(cx, cz))
                        continue;
                    if (terrain.HeightAt(cx, cz) > startH - 2)
                        continue;
                    var d2 = (float)(dx * dx + dz * dz);
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        bx = cx + 0.5f;
                        bz = cz + 0.5f;
                        found = true;
                    }
                }
            }
            return found;
        }

        internal bool UnloadPassengers(int vehicle, IUnitPositionRegistry tracker, Func<int, bool> isAlive,
            Func<int, float> radiusOf, Action<int, float, float, float, float> placeRider, Action<int> onDestroyedExit = null)
        {
            var seats = Passengers[vehicle];
            TrackedUnit hull;
            if (seats == null || !tracker.TryGet(vehicle, out hull))
                return false;
            var unloaded = false;
            for (var i = 0; i < seats.Length; i++)
            {
                if (seats[i] == 0 || Seat[seats[i] - 1] != i)
                    continue;
                var id = seats[i] - 1;
                if (isAlive(id) && !TryExit(id, hull, i, seats.Length, radiusOf, placeRider, onDestroyedExit != null))
                    continue;
                Carrier[id] = 0;
                for (int j = i; j < seats.Length; j++)
                    if (seats[j] == id + 1) seats[j] = 0;
                SetOrder(id, UnitOrder.Idle);
                onDestroyedExit?.Invoke(id);
                unloaded = true;
            }
            return unloaded;
        }

        bool TryExit(int id, TrackedUnit hull, int index, int capacity, Func<int, float> radiusOf,
            Action<int, float, float, float, float> placeRider, bool destroyed)
        {
            var distance = hull.radius + radiusOf(id) + Sim.Core.Simulation.GameplayUnits.ArrivalM + 1f;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var angle = hull.yaw + (index / (float)capacity + attempt / 8f) * 2f * (float)Math.PI;
                var x = hull.x + MathF.Sin(angle) * distance;
                var z = hull.z + MathF.Cos(angle) * distance;
                if (x < 0f || x >= terrain.Width || z < 0f || z >= terrain.Height
                    || !terrain.IsPassable((int)x, (int)z))
                    continue;
                placeRider(id, x, z, hull.yaw, terrain.HeightAt((int)x, (int)z));
                return true;
            }
            if (!destroyed)
                return false;
            placeRider(id, hull.x, hull.z, hull.yaw, terrain.HeightAt((int)hull.x, (int)hull.z));
            return true;
        }

        internal void SetAttackGround(int id, float x, float z)
        {
            var st = Active[id];
            st.order = UnitOrder.AttackGround;
            st.attackX = ClampX(x);
            st.attackZ = ClampZ(z);
            st.holding = false;
            Active[id] = st;
            Queues[id].Clear();
        }

        internal void SetChase(int id, int targetId)
        {
            var st = Active[id];
            st.order = UnitOrder.Chase;
            st.targetId = targetId;
            st.holding = false;
            Active[id] = st;
            Queues[id].Clear();
        }

        internal void SetOrder(int id, UnitOrder order)
        {
            var st = Active[id];
            st.order = order;
            st.holding = false;
            Active[id] = st;
            Queues[id].Clear();
        }

        // Order completion (arrival, target lost): runs the next queued
        // order, else idles. A quiet Move that finishes with nothing queued
        // anchors Hold Fire instead (the air arrival rule), so columns that
        // walk in stay silent until ordered. Explicit orders clear the queue
        // instead, so this is the only path that pops.
        internal void FinishOrder(int id)
        {
            if (Queues[id].Count > 0)
            {
                var st = Queues[id].Dequeue();
                st.holding = false;
                Active[id] = st;
            }
            else if (Active[id].order == UnitOrder.Move)
                SetOrder(id, UnitOrder.HoldFire);
            else
                SetOrder(id, UnitOrder.Idle);
        }

        internal void SetPointOrder(int id, UnitOrder order, float x, float z)
        {
            var st = Active[id];
            st.order = order;
            st.destX = ClampX(x);
            st.destZ = ClampZ(z);
            st.holding = false;
            Active[id] = st;
            Queues[id].Clear();
        }

        // Shift-queue: appends a Move/PriorityMove/AttackMove leg. From
        // Idle (empty queue) it issues immediately, SC2-style; otherwise
        // it runs when the current order finishes. Any explicit order
        // (Move, Stop, Hide, ...) clears the queue as a user override.
        internal void QueuePointOrder(int id, UnitOrder order, float x, float z)
        {
            if (Active[id].order == UnitOrder.Idle && Queues[id].Count == 0)
            {
                SetPointOrder(id, order, x, z);
                return;
            }
            OrderState st;
            st.order = order;
            st.destX = ClampX(x);
            st.destZ = ClampZ(z);
            st.targetId = -1;
            st.attackX = 0f;
            st.attackZ = 0f;
            st.holding = false;
            Queues[id].Enqueue(st);
        }

        // Shift-queue for attack-ground (point variant of the same rule).
        internal void QueueAttackGround(int id, float x, float z)
        {
            if (Active[id].order == UnitOrder.Idle && Queues[id].Count == 0)
            {
                SetAttackGround(id, x, z);
                return;
            }
            OrderState st;
            st.order = UnitOrder.AttackGround;
            st.destX = ClampX(x);
            st.destZ = ClampZ(z);
            st.targetId = -1;
            st.attackX = ClampX(x);
            st.attackZ = ClampZ(z);
            st.holding = false;
            Queues[id].Enqueue(st);
        }

        // Shift-queue for chase (right-click on an enemy while shifting).
        internal void QueueChase(int id, int targetId)
        {
            if (Active[id].order == UnitOrder.Idle && Queues[id].Count == 0)
            {
                SetChase(id, targetId);
                return;
            }
            OrderState st;
            st.order = UnitOrder.Chase;
            st.destX = 0f;
            st.destZ = 0f;
            st.targetId = targetId;
            st.attackX = 0f;
            st.attackZ = 0f;
            st.holding = false;
            Queues[id].Enqueue(st);
        }

        float ClampX(float x)
        {
            if (x < 0f)
                return 0f;
            if (x > terrain.Width)
                return terrain.Width;
            return x;
        }

        float ClampZ(float z)
        {
            if (z < 0f)
                return 0f;
            if (z > terrain.Height)
                return terrain.Height;
            return z;
        }
    }
}
