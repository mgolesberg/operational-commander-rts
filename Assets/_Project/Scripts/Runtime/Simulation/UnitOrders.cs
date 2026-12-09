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

namespace OCP
{
    public enum UnitOrder : byte
    {
        Idle, Hide, Move, PriorityMove, AttackMove, Chase, AttackGround, HoldFire, Board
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
        public float damage;
        public float period;
        public float maxRange;
        public float sigma;
        public float traverseHalfRad;
        public float traverseRadS;
        public float mountDirRad;
        public float muzzleForwardM;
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

    public struct SpawnArgs
    {
        public LocomotionClass locomotion;
        public float x;
        public float z;
        public float yaw;
        public int side;
        public DirectFireDomain domain;
        public float hp;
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
        public int armorDirect;
        public int armorBlast;
        public int resistedWeaponId;
        public float damageReduction;
        public float indirectRange;
        public int internalSpots;
        public int externalSpots;
        public SlotArgs[] slots; // up to MaxSlots
    }

    public struct FiredShot
    {
        public float ox;
        public float oy;
        public float oz;
        public float dx;
        public float dy;
        public float dz;
        public float dist;
        public float damage;
        public DirectFireDomain domain;
        public int weaponId;
    }

    // (observerId, targetId) visibility hook. Null = everything observed
    // (vision off); the fog/vision system plugs in here later.
    public delegate bool ObservedFn(int observerId, int targetId);

    public sealed class OrderBook
    {
        public const int MaxSlots = 3;
        public const float ArrivalM = 2f;
        public const float RiderSizeM = 1f;
        public const float InteriorHitChance = 0.25f;
        public const float InteriorDamageFraction = 0.25f;
        public const float DestroyedHullExitDamageFraction = 0.25f;
        public const float AimEpsilonRad = 0.035f; // ~2deg turret-on-target gate
        public const float FaceEpsilonRad = 0.09f; // ~5deg aligned-enough-to-hold
        public const float ResumeMargin = 1.1f; // attack-move hysteresis
        public const float ChaseHoldFraction = 0.9f;
        public const float CreepFraction = 0.2f; // held vehicles creep to turn
        public const float SeparateSpeed = 2f; // m/s cap on separation push
        public const float KneelStillS = 2f; // Take Cover: stationary time
        public const float KneelHeightM = 1f; // Take Cover: kneeling height
        public const float StoodSlowS = 1f; // half pace after standing
        public const float SprintDurS = 5f; // Sprint: faster, cannot fire
        public const float SprintCooldownS = 60f; // Sprint: once per this
        public const float SprintMemoryS = 5f; // Sprint: "under fire" window
        public const float DmgMidFrac = 0.5f; // damaged: debuffs start
        public const float DmgCritFrac = 0.25f; // critical: debuffs + roll
        public const float OnFireKillS = 180f; // On fire: kills in ~3min

        readonly int maxUnits;
        readonly ITerrainQueries terrain;
        readonly IDirectRayResolver directRays;
        readonly int[] flowWanted;
        readonly int[] flowBuiltWanted;
        int flowBuiltCount;
        readonly UnitTracker tracker;
        readonly FlowField flow;
        readonly ObservedFn observed;
        readonly OrderState[] orders;
        readonly Queue<OrderState>[] queued;
        readonly bool[] spawned;
        readonly int[][] passengers; // seats store rider id + 1, with interior seats first
        readonly int[] internalSpots;
        readonly int[] carrier; // carrier id + 1, or zero on foot
        readonly int[] seat;
        readonly int[] bodyByTrackerSlot;
        XorShift transportRng;
        readonly float[] hp;
        readonly float[] maxHp;
        readonly float[] radius;
        readonly float[] hitboxHalfWidth;
        readonly float[] hitboxHalfLength;
        readonly float[] topY;
        readonly float[] indirectRange;
        readonly float[] topSpeed;
        readonly float[] reverseSpeed;
        readonly float[] reverseMoveDistance;
        readonly float[] rotRad;
        readonly float[] turnRadius;
        readonly LocomotionClass[] locomotion;
        readonly TerrainSpeedTable terrainSpeeds;
        readonly float[] groundY;
        readonly int[] side;
        readonly DirectFireDomain[] domain;
        readonly bool[] hasArmor;
        readonly float[] armorMin;
        readonly float[] armorMax;
        readonly int[] armorDirect;
        readonly int[] armorBlast;
        readonly FlankMemory[] flankMem;
        readonly CrestMemory[] crestMem;
        readonly float[] sig;
        readonly float[] dmg;
        readonly float[] period;
        readonly float[] range;
        readonly float[] travHalf;
        readonly float[] travRate;
        readonly float[] mountDir;
        readonly float[] turretYaw;
        readonly SlotArgs[] slotMounts;
        readonly float[] movementFraction;
        readonly float[] signedSpeed;
        readonly float[] forwardAcceleration;
        readonly float[] reverseAcceleration;
        readonly float[] braking;
        readonly float[] turretPitch;
        readonly int[] slotWeaponIds;
        readonly int[] shotWeaponIds;
        readonly int[] resistedWeaponIds;
        readonly float[] damageReductions;
        readonly float[] nextFire;
        readonly bool[] avoidInf;
        readonly CombatBody[] bodies;
        readonly BodyArmor[] armor;
        readonly float[] heights;
        readonly FlankMemory[] memUsed;
        readonly bool[] crestFlags;
        readonly int[] slotIds;
        readonly int[] queryBuf;
        readonly DirectShot[] shots;
        readonly DirectHit[] hits;
        readonly List<FiredShot> fired;
        DirectFire.DirectGrid grid;
        XorShift rng;
        float flowGoalX;
        float flowGoalZ;
        bool flowValid;
        int shotCount;
        readonly bool[] kneeling;
        readonly float[] lastX;
        readonly float[] lastZ;
        readonly float[] lastMovedAt;
        readonly float[] stoodAt;
        readonly float[] sprintUntil;
        readonly float[] sprintReadyAt;
        readonly float[] lastDamageAt;
        readonly bool[] onFire;
        readonly bool[] brokenSlot1;
        readonly bool[] lucky;
        readonly bool[] critRolled;

        public OrderBook(int maxUnits, ITerrainQueries map, UnitTracker tracker,
            FlowField flow, uint seed, ObservedFn observed, TerrainSpeedTable terrainSpeeds = null,
            IDirectRayResolver directRays = null, ITerrainQueries terrain = null)
        {
            this.maxUnits = maxUnits;
            this.terrain = terrain ?? map;
            if (directRays != null)
                this.directRays = directRays;
            else if (map is IShotOcclusion)
                this.directRays = new OccludedDirectRayResolver((IShotOcclusion)map);
            else
                this.directRays = LegacyDirectRayResolver.Instance;
            this.flowWanted = new int[maxUnits];
            this.flowBuiltWanted = new int[maxUnits];
            this.flowBuiltCount = 0;
            this.tracker = tracker;
            this.flow = flow;
            this.observed = observed;
            this.terrainSpeeds = terrainSpeeds;
            orders = new OrderState[maxUnits];
            queued = new Queue<OrderState>[maxUnits];
            for (var i = 0; i < maxUnits; i++)
                queued[i] = new Queue<OrderState>();
            spawned = new bool[maxUnits];
            passengers = new int[maxUnits][];
            internalSpots = new int[maxUnits];
            carrier = new int[maxUnits];
            seat = new int[maxUnits];
            bodyByTrackerSlot = new int[maxUnits];
            hp = new float[maxUnits];
            maxHp = new float[maxUnits];
            radius = new float[maxUnits];
            hitboxHalfWidth = new float[maxUnits];
            hitboxHalfLength = new float[maxUnits];
            topY = new float[maxUnits];
            indirectRange = new float[maxUnits];
            topSpeed = new float[maxUnits];
            reverseSpeed = new float[maxUnits];
            reverseMoveDistance = new float[maxUnits];
            rotRad = new float[maxUnits];
            turnRadius = new float[maxUnits];
            locomotion = new LocomotionClass[maxUnits];
            groundY = new float[maxUnits];
            side = new int[maxUnits];
            domain = new DirectFireDomain[maxUnits];
            hasArmor = new bool[maxUnits];
            armorMin = new float[maxUnits];
            armorMax = new float[maxUnits];
            armorDirect = new int[maxUnits];
            armorBlast = new int[maxUnits];
            flankMem = new FlankMemory[maxUnits];
            crestMem = new CrestMemory[maxUnits];
            sig = new float[maxUnits * MaxSlots];
            dmg = new float[maxUnits * MaxSlots];
            period = new float[maxUnits * MaxSlots];
            range = new float[maxUnits * MaxSlots];
            travHalf = new float[maxUnits * MaxSlots];
            travRate = new float[maxUnits * MaxSlots];
            mountDir = new float[maxUnits * MaxSlots];
            turretYaw = new float[maxUnits * MaxSlots];
            slotMounts = new SlotArgs[maxUnits * MaxSlots];
            movementFraction = new float[maxUnits];
            signedSpeed = new float[maxUnits];
            forwardAcceleration = new float[maxUnits];
            reverseAcceleration = new float[maxUnits];
            braking = new float[maxUnits];
            turretPitch = new float[maxUnits * MaxSlots];
            slotWeaponIds = new int[maxUnits * MaxSlots];
            shotWeaponIds = new int[maxUnits * MaxSlots];
            resistedWeaponIds = new int[maxUnits];
            damageReductions = new float[maxUnits];
            nextFire = new float[maxUnits * MaxSlots];
            avoidInf = new bool[maxUnits * MaxSlots];
            bodies = new CombatBody[maxUnits];
            armor = new BodyArmor[maxUnits];
            heights = new float[maxUnits];
            memUsed = new FlankMemory[maxUnits];
            crestFlags = new bool[maxUnits];
            slotIds = new int[maxUnits];
            queryBuf = new int[maxUnits];
            shots = new DirectShot[maxUnits * MaxSlots];
            hits = new DirectHit[maxUnits * MaxSlots];
            fired = new List<FiredShot>(maxUnits * MaxSlots);
            var nx = (this.terrain.Width + 11) / 12;
            var nz = (this.terrain.Height + 11) / 12;
            grid.minX = 0f;
            grid.minZ = 0f;
            grid.cellSize = 12f;
            grid.nx = nx;
            grid.nz = nz;
            grid.maxSmallRadius = 0f;
            grid.cellStart = new int[nx * nz + 1];
            grid.cellCursor = new int[nx * nz];
            grid.cellEntries = new int[4 * maxUnits];
            grid.overflow = new int[maxUnits];
            grid.overflowCount = 0;
            rng = new XorShift(seed);
            transportRng = new XorShift(seed ^ 0x8BE3F21Du);
            flow.BuildCoarse(this.terrain);
            flowValid = false;
            shotCount = 0;
            kneeling = new bool[maxUnits];
            lastX = new float[maxUnits];
            lastZ = new float[maxUnits];
            lastMovedAt = new float[maxUnits];
            stoodAt = new float[maxUnits];
            sprintUntil = new float[maxUnits];
            sprintReadyAt = new float[maxUnits];
            lastDamageAt = new float[maxUnits];
            onFire = new bool[maxUnits];
            brokenSlot1 = new bool[maxUnits];
            lucky = new bool[maxUnits];
            critRolled = new bool[maxUnits];
        }

        public void Spawn(int id, SpawnArgs a)
        {
            indirectRange[id] = a.indirectRange;
            carrier[id] = 0;
            internalSpots[id] = Math.Max(0, a.internalSpots);
            var capacity = internalSpots[id] + Math.Max(0, a.externalSpots);
            passengers[id] = a.domain == DirectFireDomain.Vehicle && capacity > 0 ? new int[capacity] : null;
            spawned[id] = true;
            OrderState st;
            st.order = UnitOrder.Idle;
            st.destX = a.x;
            st.destZ = a.z;
            st.targetId = -1;
            st.attackX = a.x;
            st.attackZ = a.z;
            st.holding = false;
            orders[id] = st;
            queued[id].Clear();
            hp[id] = a.hp;
            maxHp[id] = a.hp;
            radius[id] = a.radius;
            hitboxHalfWidth[id] = a.hitboxWidth > 0f ? a.hitboxWidth * 0.5f : radius[id];
            hitboxHalfLength[id] = a.hitboxLength > 0f ? a.hitboxLength * 0.5f : radius[id];
            topY[id] = a.topY;
            topSpeed[id] = a.topSpeed;
            rotRad[id] = a.rotRadS;
            turnRadius[id] = a.turnRadius;
            reverseSpeed[id] = a.reverseSpeed;
            signedSpeed[id] = 0f;
            forwardAcceleration[id] = a.forwardAcceleration;
            reverseAcceleration[id] = a.reverseAcceleration;
            braking[id] = a.braking;
            reverseMoveDistance[id] = a.reverseMoveDistance;
            groundY[id] = terrain.HeightAt((int)a.x, (int)a.z);
            side[id] = a.side;
            domain[id] = a.domain;
            locomotion[id] = a.locomotion;
            if (locomotion[id] == LocomotionClass.Unspecified && a.domain == DirectFireDomain.Infantry)
                locomotion[id] = LocomotionClass.Leg;
            hasArmor[id] = a.armorMin > 0f || a.armorMax > 0f;
            armorMin[id] = a.armorMin;
            resistedWeaponIds[id] = a.resistedWeaponId;
            damageReductions[id] = Math.Max(0f, a.damageReduction);
            armorMax[id] = a.armorMax;
            armorDirect[id] = a.armorDirect;
            armorBlast[id] = a.armorBlast;
            flankMem[id] = a.domain != DirectFireDomain.Infantry ? new FlankMemory() : null;
            crestMem[id] = new CrestMemory();
            for (var s = 0; s < MaxSlots; s++)
            {
                var i = id * MaxSlots + s;
                if (a.slots != null && s < a.slots.Length)
                {
                    var sl = a.slots[s];
                    sig[i] = sl.sigma;
                    dmg[i] = sl.damage;
                    period[i] = sl.period;
                    range[i] = sl.maxRange;
                    travHalf[i] = sl.traverseHalfRad;
                    travRate[i] = sl.traverseRadS;
                    mountDir[i] = sl.mountDirRad;
                    turretYaw[i] = a.yaw + sl.mountDirRad;
                    slotMounts[i] = sl;
                    slotWeaponIds[i] = sl.weaponId;
                    turretPitch[i] = 0f;
                    avoidInf[i] = sl.avoidInfantry;
                }
                else
                {
                    sig[i] = 0f;
                    dmg[i] = 0f;
                    period[i] = 1f;
                    range[i] = 0f;
                    travHalf[i] = 0f;
                    travRate[i] = 0f;
                    mountDir[i] = 0f;
                    turretYaw[i] = a.yaw;
                    slotMounts[i] = default(SlotArgs);
                    slotWeaponIds[i] = 0;
                    turretPitch[i] = 0f;
                    avoidInf[i] = false;
                }
                nextFire[i] = 0f;
            }
            kneeling[id] = false;
            lastX[id] = a.x;
            lastZ[id] = a.z;
            lastMovedAt[id] = 0f;
            stoodAt[id] = -StoodSlowS - 1f;
            sprintUntil[id] = 0f;
            sprintReadyAt[id] = 0f;
            lastDamageAt[id] = -SprintMemoryS - 1f;
            onFire[id] = false;
            brokenSlot1[id] = false;
            lucky[id] = false;
            critRolled[id] = false;
        }

        public float HP(int id)
        {
            return hp[id];
        }

        // Test scenes only: sets current HP directly, bypassing damage.
        // maxHp is untouched, so a high value also never degrades.
        public void SetHP(int id, float value)
        {
            hp[id] = value;
        }

        public float MaxHP(int id)
        {
            return maxHp[id];
        }

        public void ApplyExplosionDamage(int id, float damage, float now)
        {
            if (damage <= 0f || !IsAlive(id) || IsInside(id))
                return;
            ApplyDamage(id, damage, now);
        }

        void ApplyDamage(int id, float damage, float now)
        {
            if (!IsAlive(id))
                return;
            var remaining = hp[id] - damage;
            hp[id] = Math.Max(0f, remaining);
            lastDamageAt[id] = now;
            if (remaining <= 0f)
                OnKilled(id, -remaining);
        }

        public bool IsAlive(int id)
        {
            return id >= 0 && id < maxUnits && spawned[id] && hp[id] > 0f;
        }

        public bool IsRiding(int id)
        {
            return carrier[id] != 0;
        }

        public bool IsExteriorRider(int id)
        {
            return IsRiding(id) && !IsInside(id);
        }

        public bool IsInside(int id)
        {
            return IsRiding(id) && seat[id] < internalSpots[carrier[id] - 1];
        }

        internal bool HasTransportSeats(int id)
        {
            return IsAlive(id) && passengers[id] != null;
        }

        public bool CanBoard(int id, int vehicle)
        {
            return IsAlive(id) && IsAlive(vehicle) && !IsRiding(id)
                && domain[id] == DirectFireDomain.Infantry && side[id] == side[vehicle]
                && passengers[vehicle] != null;
        }

        public bool SetBoard(int id, int vehicle, bool queue = false)
        {
            if (!CanBoard(id, vehicle))
                return false;
            var st = new OrderState { order = UnitOrder.Board, targetId = vehicle };
            if (queue && orders[id].order != UnitOrder.Idle)
                queued[id].Enqueue(st);
            else
            {
                queued[id].Clear();
                orders[id] = st;
            }
            return true;
        }

        void BoardAct(int id, ref TrackedUnit u, int vehicle, float dt, float now)
        {
            TrackedUnit hull;
            if (!CanBoard(id, vehicle) || !tracker.TryGet(vehicle, out hull))
            {
                FinishOrder(id);
                return;
            }
            var seats = passengers[vehicle];
            var index = Array.IndexOf(seats, 0);
            if (index < 0)
            {
                FinishOrder(id);
                return;
            }
            var dx = hull.x - u.x;
            var dz = hull.z - u.z;
            var reach = radius[vehicle] + radius[id] + ArrivalM;
            if (dx * dx + dz * dz > reach * reach)
            {
                FlowStep(id, ref u, hull.x, hull.z, dt, now, stoppingRadius: reach);
                return;
            }
            seats[index] = id + 1;
            carrier[id] = vehicle + 1;
            seat[id] = index;
            signedSpeed[id] = 0f;
            SetOrder(id, UnitOrder.HoldFire);
        }

        public bool Unload(int vehicle)
        {
            return IsAlive(vehicle) && UnloadPassengers(vehicle, false);
        }

        bool UnloadPassengers(int vehicle, bool destroyed, float now = 0f)
        {
            var seats = passengers[vehicle];
            TrackedUnit hull;
            if (seats == null || !tracker.TryGet(vehicle, out hull))
                return false;
            var unloaded = false;
            for (var i = 0; i < seats.Length; i++)
            {
                if (seats[i] == 0)
                    continue;
                var id = seats[i] - 1;
                if (IsAlive(id) && !TryExit(id, hull, i, seats.Length, destroyed))
                    continue;
                carrier[id] = 0;
                seats[i] = 0;
                SetOrder(id, UnitOrder.Idle);
                if (destroyed)
                    ApplyDamage(id, maxHp[id] * DestroyedHullExitDamageFraction, now);
                unloaded = true;
            }
            return unloaded;
        }

        bool TryExit(int id, TrackedUnit hull, int index, int capacity, bool destroyed)
        {
            var distance = hull.radius + radius[id] + ArrivalM + 1f;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var angle = hull.yaw + (index / (float)capacity + attempt / 8f) * 2f * (float)Math.PI;
                var x = hull.x + MathF.Sin(angle) * distance;
                var z = hull.z + MathF.Cos(angle) * distance;
                if (x < 0f || x >= terrain.Width || z < 0f || z >= terrain.Height
                    || !terrain.IsPassable((int)x, (int)z))
                    continue;
                PlaceRider(id, x, z, hull.yaw, terrain.HeightAt((int)x, (int)z));
                return true;
            }
            if (!destroyed)
                return false;
            PlaceRider(id, hull.x, hull.z, hull.yaw, terrain.HeightAt((int)hull.x, (int)hull.z));
            return true;
        }

        void PlaceRider(int id, float x, float z, float yaw, float y)
        {
            tracker.Move(id, x, z, yaw);
            groundY[id] = y;
            kneeling[id] = false;
        }

        void SyncRiders()
        {
            for (var id = 0; id < maxUnits; id++)
            {
                if (!IsRiding(id) || !IsAlive(id))
                    continue;
                var vehicle = carrier[id] - 1;
                TrackedUnit hull;
                if (!tracker.TryGet(vehicle, out hull))
                    continue;
                var inside = IsInside(id);
                var index = seat[id] - internalSpots[vehicle];
                var exteriorCount = passengers[vehicle].Length - internalSpots[vehicle];
                var angle = inside ? hull.yaw : hull.yaw + index * 2f * (float)Math.PI / exteriorCount;
                var offset = inside ? 0f : Math.Max(0f, hull.radius - radius[id]);
                PlaceRider(id, hull.x + MathF.Sin(angle) * offset, hull.z + MathF.Cos(angle) * offset,
                    angle, groundY[vehicle] + (inside ? 0f : topY[vehicle]));
            }
        }

        public UnitOrder GetOrder(int id)
        {
            return orders[id].order;
        }

        // Views only: full copy of the current order (dest, target,
        // attack point) for overlays. Sim logic never reads this.
        public OrderState GetOrderState(int id)
        {
            return orders[id];
        }

        // Views only: copies up to buffer.Length queued legs, oldest
        // first, without disturbing the queue. Returns the count copied.
        // The struct enumerator keeps this allocation-free.
        public int CopyQueue(int id, OrderState[] buffer)
        {
            var n = 0;
            foreach (OrderState st in queued[id])
            {
                if (n >= buffer.Length)
                    break;
                buffer[n] = st;
                n++;
            }
            return n;
        }

        public List<FiredShot> FiredShots
        {
            get { return fired; }
        }

        public void SetIdle(int id)
        {
            SetOrder(id, UnitOrder.Idle);
        }

        public void Stop(int id)
        {
            SetOrder(id, UnitOrder.Idle);
        }

        public void SetHoldFire(int id)
        {
            SetOrder(id, UnitOrder.HoldFire);
        }

        public void SetHide(int id)
        {
            var st = orders[id];
            st.order = UnitOrder.Hide;
            st.holding = false;
            // One-time scan for the nearest trench bottom. destX/destZ are
            // unused by Hide otherwise, so they double as the rally point.
            TrackedUnit hu;
            float hx;
            float hz;
            if (tracker.TryGet(id, out hu)
                && FindTrenchBottom(hu.x, hu.z, out hx, out hz))
            {
                st.destX = hx;
                st.destZ = hz;
            }
            else if (tracker.TryGet(id, out hu))
            {
                st.destX = hu.x; // no trench in range: hold in place
                st.destZ = hu.z;
            }
            orders[id] = st;
            queued[id].Clear();
        }

        public void SetMove(int id, float x, float z)
        {
            SetPointOrder(id, UnitOrder.Move, x, z);
        }

        public void SetPriorityMove(int id, float x, float z)
        {
            SetPointOrder(id, UnitOrder.PriorityMove, x, z);
        }

        public void SetAttackMove(int id, float x, float z)
        {
            SetPointOrder(id, UnitOrder.AttackMove, x, z);
        }

        public void SetAttackGround(int id, float x, float z)
        {
            var st = orders[id];
            st.order = UnitOrder.AttackGround;
            st.attackX = ClampX(x);
            st.attackZ = ClampZ(z);
            st.holding = false;
            orders[id] = st;
            queued[id].Clear();
        }

        public void SetChase(int id, int targetId)
        {
            var st = orders[id];
            st.order = UnitOrder.Chase;
            st.targetId = targetId;
            st.holding = false;
            orders[id] = st;
            queued[id].Clear();
        }

        void SetOrder(int id, UnitOrder order)
        {
            var st = orders[id];
            st.order = order;
            st.holding = false;
            orders[id] = st;
            queued[id].Clear();
        }

        // Order completion (arrival, target lost): runs the next queued
        // order, else idles. Explicit orders clear the queue instead, so
        // this is the only path that pops.
        void FinishOrder(int id)
        {
            if (queued[id].Count > 0)
            {
                var st = queued[id].Dequeue();
                st.holding = false;
                orders[id] = st;
            }
            else
                SetOrder(id, UnitOrder.Idle);
        }

        void SetPointOrder(int id, UnitOrder order, float x, float z)
        {
            var st = orders[id];
            st.order = order;
            st.destX = ClampX(x);
            st.destZ = ClampZ(z);
            st.holding = false;
            orders[id] = st;
            queued[id].Clear();
        }

        // Shift-queue: appends a Move/PriorityMove/AttackMove leg. From
        // Idle (empty queue) it issues immediately, SC2-style; otherwise
        // it runs when the current order finishes. Any explicit order
        // (Move, Stop, Hide, ...) clears the queue as a user override.
        public void QueuePointOrder(int id, UnitOrder order, float x, float z)
        {
            if (orders[id].order == UnitOrder.Idle && queued[id].Count == 0)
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
            queued[id].Enqueue(st);
        }

        // Shift-queue for attack-ground (point variant of the same rule).
        public void QueueAttackGround(int id, float x, float z)
        {
            if (orders[id].order == UnitOrder.Idle && queued[id].Count == 0)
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
            queued[id].Enqueue(st);
        }

        // Shift-queue for chase (right-click on an enemy while shifting).
        public void QueueChase(int id, int targetId)
        {
            if (orders[id].order == UnitOrder.Idle && queued[id].Count == 0)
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
            queued[id].Enqueue(st);
        }

        public int QueuedCount(int id)
        {
            return queued[id].Count;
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

        public void Tick(float dt, float now)
        {
            tracker.Rebuild();
            fired.Clear();
            shotCount = 0;
            for (var id = 0; id < maxUnits; id++)
            {
                if (!IsAlive(id) || IsRiding(id))
                    continue;
                TrackedUnit u;
                if (!tracker.TryGet(id, out u))
                    continue;
                Act(id, ref u, dt, now);
            }
            for (var id = 0; id < maxUnits; id++)
            {
                if (!IsAlive(id) || IsRiding(id))
                    continue;
                TrackedUnit u;
                if (!tracker.TryGet(id, out u))
                    continue;
                Separate(id, ref u, dt);
            }
            SyncRiders();
            var count = 0;
            for (var slot = 0; slot < tracker.Count; slot++)
            {
                var u = tracker.Slot(slot);
                var id = u.id;
                if (IsInside(id) || !IsAlive(id))
                    continue;
                var s = count++;
                bodyByTrackerSlot[slot] = s;
                slotIds[s] = id;
                CombatBody b;
                b.x = u.x;
                b.z = u.z;
                var exterior = IsExteriorRider(id);
                b.halfWidth = exterior ? RiderSizeM * 0.5f : hitboxHalfWidth[id];
                b.halfLength = exterior ? RiderSizeM * 0.5f : hitboxHalfLength[id];
                b.topY = EffTop(id);
                bodies[s] = b;
                heights[s] = groundY[id];
                var ba = hasArmor[id]
                    ? BodyArmor.FromYaw(u.yaw, armorMin[id], armorMax[id])
                    : new BodyArmor();
                ba.directArmor = armorDirect[id];
                ba.blastArmor = armorBlast[id];
                armor[s] = ba;
                memUsed[s] = flankMem[id];
                crestFlags[s] = crestMem[id].IsDebuffed(now);
            }
            if (shotCount > 0)
            {
                // Sky ceiling 500m above the highest terrain: climbing rays
                // terminate there instead of flying to max range.
                var skyY = terrain.MaxElevation + DirectFire.SkyMarginM;
                for (var i = 0; i < shotCount; i++)
                {
                    var exclude = shots[i].excludeIndex;
                    if (exclude >= 0)
                        shots[i].excludeIndex = bodyByTrackerSlot[exclude];
                }
                directRays.Resolve(shots, shotCount, bodies, count, armor, memUsed, now,
                    heights, crestFlags, ref grid, ref rng, hits, skyY);
                for (var i = 0; i < shotCount; i++)
                {
                    var h = hits[i];
                    if (h.bodyIndex >= 0)
                    {
                        var victim = slotIds[h.bodyIndex];
                        ApplyDirectDamage(victim, h, shotWeaponIds[i], now);
                        if (IsExteriorRider(victim))
                        {
                            var vehicle = carrier[victim] - 1;
                            var slot = tracker.SlotOf(vehicle);
                            if (slot >= 0 && IsAlive(vehicle))
                            {
                                var body = bodyByTrackerSlot[slot];
                                if (body != shots[i].excludeIndex)
                                {
                                    // The same projectile also strikes the hull. Use the
                                    // original damage roll with the hull's own armor and elevation.
                                    var hullHit = DirectFire.FinishShot(shots[i], h.damageRoll, bodies,
                                        armor, memUsed, now, heights, crestFlags, body, h.distance,
                                        h.distance, ref transportRng);
                                    ApplyDirectDamage(vehicle, hullHit, shotWeaponIds[i], now);
                                }
                            }
                        }
                    }
                    LogShot(i, h.distance, shotWeaponIds[i]);
                }
            }
            for (var id = 0; id < maxUnits; id++)
            {
                if (!spawned[id] || hp[id] <= 0f || !onFire[id])
                    continue;
                var before = hp[id];
                var burn = maxHp[id] * DmgCritFrac / OnFireKillS * dt;
                hp[id] -= burn;
                lastDamageAt[id] = now;
                if (hp[id] <= 0f)
                {
                    hp[id] = 0f;
                    OnKilled(id, burn - before);
                }
            }
            for (var id = 0; id < maxUnits; id++)
            {
                if (!spawned[id] || hp[id] <= 0f)
                    continue;
                var f = HpFrac(id);
                if (f > DmgCritFrac)
                {
                    // Healing clears crits (lucky persists); nothing heals
                    // yet, so this arm waits for repair mechanics.
                    onFire[id] = false;
                    brokenSlot1[id] = false;
                    critRolled[id] = false;
                }
                else if (!critRolled[id] && !lucky[id])
                {
                    critRolled[id] = true;
                    RollCritical(id);
                }
            }
            for (var id = 0; id < maxUnits; id++)
            {
                if (!spawned[id] || hp[id] > 0f)
                    continue;
                UnloadPassengers(id, true, now);
                if (IsRiding(id))
                {
                    passengers[carrier[id] - 1][seat[id]] = 0;
                    carrier[id] = 0;
                }
                tracker.Remove(id);
            }
        }

        void ApplyDirectDamage(int id, DirectHit hit, int weaponId, float now)
        {
            if (!IsAlive(id))
                return;
            var damage = hit.damage;
            if (weaponId != 0 && weaponId == resistedWeaponIds[id])
                damage = ApplyWeaponProtection(damage, damageReductions[id]);
            var seats = passengers[id];
            if (hit.penetrated && seats != null && internalSpots[id] > 0)
            {
                var occupied = 0;
                for (var i = 0; i < internalSpots[id]; i++)
                {
                    if (seats[i] != 0 && IsAlive(seats[i] - 1))
                        occupied++;
                }
                if (occupied > 0 && transportRng.NextUnit() < InteriorHitChance)
                {
                    var selected = (int)(transportRng.NextUnit() * occupied);
                    for (var i = 0; i < internalSpots[id]; i++)
                    {
                        if (seats[i] == 0 || !IsAlive(seats[i] - 1))
                            continue;
                        if (selected-- == 0)
                        {
                            ApplyDamage(seats[i] - 1, damage * InteriorDamageFraction, now);
                            break;
                        }
                    }
                }
            }
            ApplyDamage(id, damage, now);
        }

        // Fresh kill: vehicles may leave a wreck. P(hull) scales with
        // victim size (tanks often, buggies rarely) and falls to zero at
        // 100% overkill (excess == maxHp). Exact kills keep a small
        // nothing-left chance. The hull is just raised ground.
        void OnKilled(int id, float excess)
        {
            if (domain[id] == DirectFireDomain.Infantry)
                return;
            var over = excess / maxHp[id];
            if (over < 0f)
                over = 0f;
            if (over > 1f)
                over = 1f;
            var sizeBase = maxHp[id] / 250f;
            if (sizeBase < 0.1f)
                sizeBase = 0.1f;
            if (sizeBase > 0.8f)
                sizeBase = 0.8f;
            TrackedUnit u;
            if (!tracker.TryGet(id, out u))
                return;
            if (rng.NextUnit() < sizeBase * (1f - over))
                terrain.AddHull(u.x, u.z, radius[id]);
        }

        // Critical roll on dropping below 25%: on fire / smoking (empty:
        // no signatures yet) / weapon spot 1 broken / blind / mute (both
        // skipped: those systems don't exist) / lucky (immune, persists).
        void RollCritical(int id)
        {
            var roll = (int)(rng.NextUnit() * 6f);
            if (roll == 0)
                onFire[id] = true;
            else if (roll == 2)
                brokenSlot1[id] = true;
            else if (roll == 5)
                lucky[id] = true;
        }

        void LogShot(int i, float dist, int weaponId)
        {
            FiredShot f;
            var s = shots[i];
            f.ox = s.ox;
            f.oy = s.oy;
            f.oz = s.oz;
            f.dx = s.dx;
            f.dy = s.dy;
            f.dz = s.dz;
            f.dist = dist;
            f.damage = s.baseDamage;
            f.domain = s.domain;
            f.weaponId = weaponId;
            fired.Add(f);
        }

        void Act(int id, ref TrackedUnit u, float dt, float now)
        {
            movementFraction[id] = 0f;
            var g = terrain.HeightAt((int)u.x, (int)u.z);
            if (locomotion[id] == LocomotionClass.Leg)
            {
                // Trench Rat: infantry climb at most 1 m/s vertically.
                // Idle or holding fire in a trench: sit a block up (legs
                // in, head out). Idle fires from there; HoldFire just watches.
                var target = (float)g;
                if (orders[id].order == UnitOrder.Idle || orders[id].order == UnitOrder.HoldFire)
                {
                    var rim = RimHeight(u.x, u.z);
                    if (rim - g >= 2)
                        target = rim - 1;
                }
                var dy = target - groundY[id];
                var step = dt;
                if (dy > step)
                    dy = step;
                else if (dy < -step)
                    dy = -step;
                groundY[id] += dy;
            }
            else
            {
                groundY[id] = g;
            }
            crestMem[id].NoteMove(g, now);
            TrackStance(id, ref u, now);
            MaybeSprint(id, now);
            var st = orders[id];
            switch (st.order)
            {
                case UnitOrder.Board:
                    BoardAct(id, ref u, st.targetId, dt, now);
                    return;
                case UnitOrder.Hide:
                    HideAct(id, ref u, dt, now);
                    return;
                case UnitOrder.Idle:
                    IdleAct(id, ref u, dt, now);
                    return;
                case UnitOrder.Move:
                    MoveTo(id, ref u, st.destX, st.destZ, dt, now);
                    return;
                case UnitOrder.PriorityMove:
                    MoveTo(id, ref u, st.destX, st.destZ, dt, now);
                    FireAll(id, ref u, dt, now);
                    return;
                case UnitOrder.AttackMove:
                    AttackMoveAct(id, ref u, dt, now);
                    return;
                case UnitOrder.Chase:
                    ChaseAct(id, ref u, dt, now);
                    return;
                case UnitOrder.AttackGround:
                    AttackGroundAct(id, ref u, dt, now);
                    return;
                case UnitOrder.HoldFire:
                    HoldFireAct(id, ref u, dt, now);
                    return;
            }
        }

        void IdleAct(int id, ref TrackedUnit u, float dt, float now)
        {
            BrakeToStop(id, ref u, dt);
            var target = Acquire(id, u.x, u.z, 0, now);
            if (target >= 0)
                FaceTarget(id, ref u, target, dt);
            FireAll(id, ref u, dt, now);
        }

        void HoldFireAct(int id, ref TrackedUnit u, float dt, float now)
        {
            BrakeToStop(id, ref u, dt);
            var target = Acquire(id, u.x, u.z, 0, now);
            if (target >= 0)
                FaceTarget(id, ref u, target, dt);
        }

        void MoveTo(int id, ref TrackedUnit u, float destX, float destZ, float dt, float now)
        {
            var dx = destX - u.x;
            var dz = destZ - u.z;
            if (dx * dx + dz * dz <= ArrivalM * ArrivalM)
            {
                BrakeToStop(id, ref u, dt);
                if (signedSpeed[id] == 0f)
                    FinishOrder(id);
                return;
            }
            FlowStep(id, ref u, destX, destZ, dt, now, true);
        }

        void AttackMoveAct(int id, ref TrackedUnit u, float dt, float now)
        {
            var st = orders[id];
            var maxRange = MaxRangeOf(id);
            if (st.holding)
            {
                if (!AnyEnemyInRange(id, u.x, u.z, maxRange * ResumeMargin))
                {
                    st.holding = false;
                    orders[id] = st;
                }
                else
                {
                    BrakeToStop(id, ref u, dt);
                    var target = Acquire(id, u.x, u.z, 0, now);
                    if (target >= 0)
                        FaceTarget(id, ref u, target, dt);
                    FireAll(id, ref u, dt, now);
                    return;
                }
            }
            if (!st.holding)
            {
                if (AnyEnemyInRange(id, u.x, u.z, maxRange))
                {
                    st.holding = true;
                    orders[id] = st;
                    BrakeToStop(id, ref u, dt);
                    var target = Acquire(id, u.x, u.z, 0, now);
                    if (target >= 0)
                        FaceTarget(id, ref u, target, dt);
                    FireAll(id, ref u, dt, now);
                    return;
                }
                MoveTo(id, ref u, st.destX, st.destZ, dt, now);
            }
        }

        void ChaseAct(int id, ref TrackedUnit u, float dt, float now)
        {
            var st = orders[id];
            var tid = st.targetId;
            TrackedUnit t;
            if (tid < 0 || !IsAlive(tid) || IsInside(tid) || !tracker.TryGet(tid, out t))
            {
                BrakeToStop(id, ref u, dt);
                FinishOrder(id);
                return;
            }
            var dx = t.x - u.x;
            var dz = t.z - u.z;
            var holdAt = Math.Max(indirectRange[id], SlotRange(id, 0) * ChaseHoldFraction);
            if (dx * dx + dz * dz > holdAt * holdAt)
                FlowStep(id, ref u, t.x, t.z, dt, now, stoppingRadius: holdAt);
            else
            {
                BrakeToStop(id, ref u, dt);
                FaceTarget(id, ref u, tid, dt);
            }
            if (indirectRange[id] <= 0f)
                FireAt(id, ref u, tid, dt, now);
        }

        void AttackGroundAct(int id, ref TrackedUnit u, float dt, float now)
        {
            var st = orders[id];
            var dx = st.attackX - u.x;
            var dz = st.attackZ - u.z;
            var holdAt = Math.Max(indirectRange[id], SlotRange(id, 0));
            if (dx * dx + dz * dz > holdAt * holdAt)
            {
                FlowStep(id, ref u, st.attackX, st.attackZ, dt, now, stoppingRadius: holdAt);
                return;
            }
            BrakeToStop(id, ref u, dt);
            FacePoint(id, ref u, st.attackX, st.attackZ, dt);
            if (indirectRange[id] <= 0f)
                FireAtPoint(id, ref u, st.attackX, st.attackZ, dt, now);
        }

        // Coarse cells of every steered unit, deduplicated: the goal flood
        // stops once all of these are settled. Blocked cells stay in the set
        // for membership (a unit standing on one brakes, exactly like a full
        // flood) but never count toward termination (they never pop).
        int CollectFlowWanted()
        {
            var count = 0;
            for (var id = 0; id < maxUnits; id++)
            {
                if (!IsAlive(id) || IsRiding(id))
                    continue;
                TrackedUnit u;
                if (!tracker.TryGet(id, out u))
                    continue;
                var cell = flow.CellIndex(u.x, u.z);
                var dup = false;
                for (var i = 0; i < count; i++)
                {
                    if (flowWanted[i] == cell)
                    {
                        dup = true;
                        break;
                    }
                }
                if (!dup)
                    flowWanted[count++] = cell;
            }
            return count;
        }

        void RecomputeFlow(float goalX, float goalZ)
        {
            var count = CollectFlowWanted();
            flow.ComputeGoal(goalX, goalZ, flowWanted, count);
            flowGoalX = goalX;
            flowGoalZ = goalZ;
            flowValid = true;
            for (var i = 0; i < count; i++)
                flowBuiltWanted[i] = flowWanted[i];
            flowBuiltCount = count;
        }

        bool FlowBuiltContains(int cell)
        {
            for (var i = 0; i < flowBuiltCount; i++)
            {
                if (flowBuiltWanted[i] == cell)
                    return true;
            }
            return false;
        }

        void FlowStep(int id, ref TrackedUnit u, float goalX, float goalZ, float dt, float now,
            bool allowReverse = false, float stoppingRadius = ArrivalM)
        {
            if (!flowValid || goalX != flowGoalX || goalZ != flowGoalZ)
                RecomputeFlow(goalX, goalZ);
            float fx, fz;
            flow.SampleDir(u.x, u.z, out fx, out fz);
            if (fx == 0f && fz == 0f)
            {
                // The goal cell carries no gradient, so short moves
                // would stall at its edge: steer straight when close.
                var gx = goalX - u.x;
                var gz = goalZ - u.z;
                var d2 = gx * gx + gz * gz;
                var near = flow.CellSize * 1.5f;
                if (d2 >= near * near)
                {
                    // Far with no gradient: either truly unreachable or a
                    // cell the last build never settled (late joiner).
                    // Rebuild once in the latter case; otherwise brake,
                    // exactly like a full flood.
                    if (!FlowBuiltContains(flow.CellIndex(u.x, u.z)))
                    {
                        RecomputeFlow(goalX, goalZ);
                        flow.SampleDir(u.x, u.z, out fx, out fz);
                    }
                    if (fx == 0f && fz == 0f)
                    {
                        BrakeToStop(id, ref u, dt);
                        return;
                    }
                }
                else if (d2 < 1e-6f)
                {
                    BrakeToStop(id, ref u, dt);
                    return;
                }
                else
                {
                    var d = MathF.Sqrt(d2);
                    fx = gx / d;
                    fz = gz / d;
                }
            }
            var desired = MathF.Atan2(fx, fz);
            var goalDx = goalX - u.x;
            var goalDz = goalZ - u.z;
            var reverseLimit = reverseMoveDistance[id];
            var reversing = allowReverse && reverseLimit > 0f && reverseSpeed[id] > 0f
                && goalDx * goalDx + goalDz * goalDz <= reverseLimit * reverseLimit
                && Math.Abs(WrapPi(desired - u.yaw)) > 2f * MathF.PI / 3f;
            if (braking[id] > 0f && ((reversing && signedSpeed[id] > 0f) || (!reversing && signedSpeed[id] < 0f)))
            {
                BrakeToStop(id, ref u, dt);
                return;
            }
            if (reversing)
                desired = WrapPi(desired + MathF.PI);
            var remaining = TurnToward(ref u.yaw, desired, rotRad[id] * dt);
            var factor = 1f;
            if (turnRadius[id] > 0f)
            {
                factor = MathF.Cos(remaining);
                if (factor < 0f)
                    factor = 0f;
            }
            if (reverseLimit > 0f && turnRadius[id] <= 0f && Math.Abs(remaining) > FaceEpsilonRad)
                factor = 0f;
            var terrainFactor = TerrainSpeedFactor(id, u.x, u.z);
            var speed = EffSpeed(id, now, terrainFactor);
            speed = LimitApproachSpeed(id, speed, goalDx, goalDz, stoppingRadius);
            if (reversing)
                speed = -Math.Min(speed, reverseSpeed[id] * terrainFactor);
            Drive(id, ref u, speed * factor, terrainFactor, dt);
        }

        // Take Cover: infantry kneel after 2s stationary, except against a
        // trench lip (2-4m step) where they stand to observe/fire over it.
        // Next to a 1m rise they kneel only in Hide; otherwise they stand
        // for observability. Any displacement stands them back up.
        void TrackStance(int id, ref TrackedUnit u, float now)
        {
            if (locomotion[id] != LocomotionClass.Leg)
                return;
            if (u.x != lastX[id] || u.z != lastZ[id])
            {
                lastX[id] = u.x;
                lastZ[id] = u.z;
                lastMovedAt[id] = now;
                if (kneeling[id])
                {
                    kneeling[id] = false;
                    stoodAt[id] = now;
                }
                return;
            }
            if (now - lastMovedAt[id] < KneelStillS)
                return;
            float lip;
            float rise;
            LipSurvey(u.x, u.z, out lip, out rise);
            if (lip >= 2f && lip < 5f)
            {
                Stand(id, now);
                return;
            }
            if (rise >= 1f && rise < 2f)
            {
                if (orders[id].order == UnitOrder.Hide)
                    kneeling[id] = true;
                else
                    Stand(id, now);
                return;
            }
            kneeling[id] = true;
        }

        void Stand(int id, float now)
        {
            if (kneeling[id])
            {
                kneeling[id] = false;
                stoodAt[id] = now;
            }
        }

        // Hide seeks the nearest trench bottom this far, one scan per order.
        public const float HideSeekM = 20f;

        // Nearest cell 2m+ below the hider, tie-broken by distance. False
        // when already at the bottom (or on open ground): hold instead.
        bool FindTrenchBottom(float x, float z, out float bx, out float bz)
        {
            var ix = (int)x;
            var iz = (int)z;
            var startH = terrain.HeightAt(ix, iz);
            var r = (int)HideSeekM;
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

        // Highest terrain in a 5x5 window: the local rim for sit tests.
        int RimHeight(float x, float z)
        {
            var ix = (int)x;
            var iz = (int)z;
            var rim = terrain.HeightAt(ix, iz);
            for (var dz = -2; dz <= 2; dz++)
            {
                for (var dx = -2; dx <= 2; dx++)
                {
                    var h = terrain.HeightAt(ix + dx, iz + dz);
                    if (h > rim)
                        rim = h;
                }
            }
            return rim;
        }

        // Hide: walk to the cached trench bottom, then hold. Direct
        // steering (no flow field: the goal never changes, so Dijkstra
        // would just recompute per hiding unit). Vehicles hold in place.
        void HideAct(int id, ref TrackedUnit u, float dt, float now)
        {
            if (locomotion[id] != LocomotionClass.Leg)
            {
                BrakeToStop(id, ref u, dt);
                return;
            }
            var st = orders[id];
            // Deep enough anywhere counts: a 1m stop radius strands units
            // on the ramp next to a 1m-wide floor, so depth rules and
            // only exact arrival backs it up.
            if (terrain.HeightAt((int)u.x, (int)u.z) <= terrain.HeightAt((int)st.destX, (int)st.destZ))
            {
                BrakeToStop(id, ref u, dt);
                return;
            }
            var dx = st.destX - u.x;
            var dz = st.destZ - u.z;
            if (dx * dx + dz * dz <= 0.09f)
            {
                BrakeToStop(id, ref u, dt);
                return;
            }
            var desired = MathF.Atan2(dx, dz);
            var remaining = TurnToward(ref u.yaw, desired, rotRad[id] * dt);
            var factor = 1f;
            if (turnRadius[id] > 0f)
            {
                factor = MathF.Cos(remaining);
                if (factor < 0f)
                    factor = 0f;
            }
            var terrainFactor = TerrainSpeedFactor(id, u.x, u.z);
            var speed = LimitApproachSpeed(id, EffSpeed(id, now, terrainFactor), dx, dz, 0.3f);
            Drive(id, ref u, speed * factor, terrainFactor, dt);
        }

        // Logical base height (terrain for vehicles; eased + sit offset
        // for infantry). Views sync to this, not to raw terrain.
        public float BaseY(int id)
        {
            return groundY[id];
        }

        // Sprint: under fire (damaged within 5s) while closing on a
        // displacement order. Double speed, cannot fire, 5s, 60s cooldown.
        void MaybeSprint(int id, float now)
        {
            if (locomotion[id] != LocomotionClass.Leg)
                return;
            if (now < sprintUntil[id])
                return; // already sprinting
            if (now < sprintReadyAt[id])
                return;
            if (now - lastDamageAt[id] > SprintMemoryS)
                return;
            var order = orders[id].order;
            if (order != UnitOrder.Move && order != UnitOrder.PriorityMove
                && order != UnitOrder.AttackMove && order != UnitOrder.Chase)
                return;
            sprintUntil[id] = now + SprintDurS;
            sprintReadyAt[id] = now + SprintCooldownS;
        }

        bool Sprinting(int id, float now)
        {
            return locomotion[id] == LocomotionClass.Leg && now < sprintUntil[id];
        }

        float TerrainSpeedFactor(int id, float x, float z)
        {
            var profile = terrain.SpeedProfileAt((int)x, (int)z);
            if (profile == MapData.ImpassableProfile || profile == MapData.DeepWaterProfile)
                return 0f;
            return terrainSpeeds != null ? terrainSpeeds.Multiplier(profile, locomotion[id]) : 1f;
        }

        float EffSpeed(int id, float now, float terrainFactor)
        {
            var speed = topSpeed[id] * DmgSpeedMult(id);
            var order = orders[id].order;
            if ((order == UnitOrder.PriorityMove || order == UnitOrder.Chase) && !Sprinting(id, now))
            {
                var reduction = 0f;
                for (var slot = 0; slot < MaxSlots; slot++)
                {
                    var i = id * MaxSlots + slot;
                    if (now < nextFire[i] && SlotLive(id, slot))
                        reduction = Math.Max(reduction, slotMounts[i].firingSpeedReduction);
                }
                speed = Math.Max(0f, speed - reduction);
            }
            if (locomotion[id] == LocomotionClass.Leg)
            {
                if (Sprinting(id, now))
                    speed *= 2f;
                // No acceleration model: half pace for 1s after standing.
                if (now - stoodAt[id] < StoodSlowS)
                    speed *= 0.5f;
            }
            return speed * terrainFactor;
        }

        float HpFrac(int id)
        {
            if (maxHp[id] <= 0f)
                return 1f;
            return hp[id] / maxHp[id];
        }

        // Damaged: below 50% speed x0.75 and sigma x1.25; below 25%
        // speed x0.5 and sigma x1.5. Lucky units ignore all of it.
        float DmgSpeedMult(int id)
        {
            if (lucky[id])
                return 1f;
            var f = HpFrac(id);
            if (f < DmgCritFrac)
                return 0.5f;
            if (f < DmgMidFrac)
                return 0.75f;
            return 1f;
        }

        float DmgSigmaMult(int id)
        {
            if (lucky[id])
                return 1f;
            var f = HpFrac(id);
            if (f < DmgCritFrac)
                return 1.5f;
            if (f < DmgMidFrac)
                return 1.25f;
            return 1f;
        }

        float EffTop(int id)
        {
            return IsExteriorRider(id) ? RiderSizeM : kneeling[id] ? KneelHeightM : topY[id];
        }

        public bool IsKneeling(int id)
        {
            return IsExteriorRider(id) || kneeling[id];
        }

        // Lip survey: largest surface-normal-projected step and largest
        // signed rise to the 4 neighbors. Each direction takes its slope
        // reference from the two cells BEHIND (opposite side), so the
        // tested edge never tilts its own reference: on flat ground this
        // reduces to raw height differences, while a steady slope
        // projects near zero. Infantry call 2-4m steps trenches ("lips"
        // here since small ones are just lips).
        void LipSurvey(float x, float z, out float lip, out float rise)
        {
            var ix = (int)x;
            var iz = (int)z;
            lip = 0f;
            rise = 0f;
            SurveyDir(ix, iz, 1, 0, ref lip, ref rise);
            SurveyDir(ix, iz, -1, 0, ref lip, ref rise);
            SurveyDir(ix, iz, 0, 1, ref lip, ref rise);
            SurveyDir(ix, iz, 0, -1, ref lip, ref rise);
        }

        void SurveyDir(int ix, int iz, int dx, int dz, ref float lip, ref float rise)
        {
            var h = terrain.HeightAt(ix, iz);
            var dh = terrain.HeightAt(ix + dx, iz + dz) - h;
            var g = (h - terrain.HeightAt(ix - 2 * dx, iz - 2 * dz)) * 0.5f;
            var s = (dh - g) / MathF.Sqrt(g * g + 1f);
            var a = s < 0f ? -s : s;
            if (a > lip)
                lip = a;
            if (s > rise)
                rise = s;
        }

        // Capped overlap push for everyone (holders included), from the
        // tick-start grid: approximate but stable, never explosive.
        void Separate(int id, ref TrackedUnit u, float dt)
        {
            var found = tracker.Query(u.x, u.z, radius[id] + 5f, queryBuf, maxUnits);
            var pushX = 0f;
            var pushZ = 0f;
            for (var i = 0; i < found; i++)
            {
                var other = tracker.Slot(queryBuf[i]);
                if (other.id == id)
                    continue;
                if (!IsAlive(other.id) || IsRiding(other.id))
                    continue;
                var dx = u.x - other.x;
                var dz = u.z - other.z;
                var distSq = dx * dx + dz * dz;
                var dist = MathF.Sqrt(distSq);
                var overlap = radius[id] + other.radius - dist;
                if (overlap <= 0f)
                    continue;
                if (dist < 1e-6f)
                {
                    dx = (id & 1) == 0 ? 1f : -1f;
                    dz = 0f;
                    dist = 1f;
                }
                pushX += dx / dist * overlap;
                pushZ += dz / dist * overlap;
            }
            var mag = MathF.Sqrt(pushX * pushX + pushZ * pushZ);
            var cap = SeparateSpeed * dt;
            if (mag > cap && mag > 0f)
            {
                pushX = pushX / mag * cap;
                pushZ = pushZ / mag * cap;
            }
            if (pushX != 0f || pushZ != 0f)
            {
                if (TryMoveTo(ref u, ClampX(u.x + pushX), ClampZ(u.z + pushZ)))
                    tracker.Move(id, u.x, u.z, u.yaw);
            }
        }

        void FaceTarget(int id, ref TrackedUnit u, int target, float dt)
        {
            TrackedUnit t;
            if (!tracker.TryGet(target, out t))
                return;
            FaceBearing(id, ref u, MathF.Atan2(t.x - u.x, t.z - u.z), dt);
        }

        void FacePoint(int id, ref TrackedUnit u, float px, float pz, float dt)
        {
            FaceBearing(id, ref u, MathF.Atan2(px - u.x, pz - u.z), dt);
        }

        void FaceBearing(int id, ref TrackedUnit u, float desired, float dt)
        {
            var remaining = TurnToward(ref u.yaw, desired, rotRad[id] * dt);
            if (remaining > FaceEpsilonRad && turnRadius[id] > 0f && movementFraction[id] == 0f)
            {
                var step = topSpeed[id] * TerrainSpeedFactor(id, u.x, u.z) * CreepFraction * dt;
                TryMoveTo(ref u, ClampX(u.x + MathF.Sin(u.yaw) * step),
                    ClampZ(u.z + MathF.Cos(u.yaw) * step));
            }
            tracker.Move(id, u.x, u.z, u.yaw);
        }

        float LimitApproachSpeed(int id, float speed, float dx, float dz, float stoppingRadius)
        {
            if (braking[id] <= 0f)
                return speed;
            var distance = MathF.Sqrt(dx * dx + dz * dz);
            // Aim just inside the arrival radius so low speeds still complete the order.
            var remaining = Math.Max(0f, distance - stoppingRadius * 0.75f);
            return Math.Min(speed, MathF.Sqrt(2f * braking[id] * remaining));
        }

        void BrakeToStop(int id, ref TrackedUnit unit, float dt)
        {
            if (signedSpeed[id] != 0f)
                Drive(id, ref unit, 0f, 1f, dt);
        }

        void Drive(int id, ref TrackedUnit unit, float targetSpeed, float terrainFactor, float dt)
        {
            var startSpeed = signedSpeed[id];
            if (braking[id] > 0f && startSpeed * targetSpeed < 0f)
                targetSpeed = 0f;
            var accelerating = Math.Abs(targetSpeed) > Math.Abs(startSpeed);
            var rate = accelerating
                ? (targetSpeed < 0f ? reverseAcceleration[id] : forwardAcceleration[id]) * terrainFactor
                : braking[id];
            var delta = targetSpeed - startSpeed;
            var rampTime = rate > 0f ? Math.Min(dt, Math.Abs(delta) / rate) : 0f;
            var endSpeed = rate > 0f && Math.Abs(delta) > rate * dt
                ? startSpeed + Math.Sign(delta) * rate * dt : targetSpeed;
            var distance = (startSpeed + endSpeed) * 0.5f * rampTime + endSpeed * (dt - rampTime);
            var x = ClampX(unit.x + MathF.Sin(unit.yaw) * distance);
            var z = ClampZ(unit.z + MathF.Cos(unit.yaw) * distance);
            var dx = x - unit.x;
            var dz = z - unit.z;
            if (TryMoveTo(ref unit, x, z))
            {
                signedSpeed[id] = endSpeed;
                if (topSpeed[id] > 0f && dt > 0f)
                    movementFraction[id] = Math.Min(1f, MathF.Sqrt(dx * dx + dz * dz) / (topSpeed[id] * dt));
            }
            else
                signedSpeed[id] = 0f;
            tracker.Move(id, unit.x, unit.z, unit.yaw);
        }

        bool TryMoveTo(ref TrackedUnit unit, float x, float z)
        {
            if (!terrain.CanTraverse(unit.x, unit.z, x, z))
                return false;
            unit.x = x;
            unit.z = z;
            return true;
        }

        static float TurnToward(ref float yaw, float desired, float maxStep)
        {
            var d = WrapPi(desired - yaw);
            if (d > maxStep)
                yaw += maxStep;
            else if (d < -maxStep)
                yaw -= maxStep;
            else
                yaw = desired;
            var left = WrapPi(desired - yaw);
            return left < 0f ? -left : left;
        }

        static float WrapPi(float a)
        {
            while (a > MathF.PI)
                a -= MathF.PI * 2f;
            while (a <= -MathF.PI)
                a += MathF.PI * 2f;
            return a;
        }

        float MaxRangeOf(int id)
        {
            var best = 0f;
            for (var s = 0; s < MaxSlots; s++)
            {
                var r = range[id * MaxSlots + s];
                if (r > best)
                    best = r;
            }
            return best;
        }

        float SlotRange(int id, int slot)
        {
            return range[id * MaxSlots + slot];
        }

        bool SlotLive(int id, int slot)
        {
            if (slot == 0 && brokenSlot1[id])
                return false;
            var i = id * MaxSlots + slot;
            return range[i] > 0f && dmg[i] > 0f && period[i] > 0f;
        }

        bool AnyEnemyInRange(int id, float x, float z, float r)
        {
            var found = tracker.Query(x, z, r, queryBuf, maxUnits);
            for (var k = 0; k < found; k++)
            {
                var u = tracker.Slot(queryBuf[k]);
                if (u.id == id || !IsAlive(u.id) || IsInside(u.id))
                    continue;
                if (side[u.id] == side[id])
                    continue;
                if (observed != null && !observed(id, u.id))
                    continue;
                var dx = u.x - x;
                var dz = u.z - z;
                if (dx * dx + dz * dz <= r * r)
                    return true;
            }
            return false;
        }

        // Nearest enemy to self in the slot's range. avoidInfantry slots
        // run two passes: non-infantry first, everything if that finds
        // nothing (explicit orders bypass this and always override).
        // Nearest enemy to self in the slot's range (public: doubles as
        // the benchmark baseline and a future UI/AI query).
        public int Acquire(int id, float x, float z, int slot, float now)
        {
            var i = id * MaxSlots + slot;
            if (!SlotLive(id, slot))
                return -1;
            if (!avoidInf[i])
                return AcquirePass(id, x, z, range[i], false);
            var best = AcquirePass(id, x, z, range[i], true);
            if (best < 0)
                best = AcquirePass(id, x, z, range[i], false);
            return best;
        }

        int AcquirePass(int id, float x, float z, float rangeM, bool skipInfantry)
        {
            var found = tracker.Query(x, z, rangeM, queryBuf, maxUnits);
            var best = -1;
            var bestD2 = float.PositiveInfinity;
            for (var k = 0; k < found; k++)
            {
                var u = tracker.Slot(queryBuf[k]);
                if (u.id == id || !IsAlive(u.id) || IsInside(u.id))
                    continue;
                if (side[u.id] == side[id])
                    continue;
                if (skipInfantry && domain[u.id] == DirectFireDomain.Infantry)
                    continue;
                if (observed != null && !observed(id, u.id))
                    continue;
                var dx = u.x - x;
                var dz = u.z - z;
                var d2 = dx * dx + dz * dz;
                if (d2 <= rangeM * rangeM && d2 < bestD2)
                {
                    bestD2 = d2;
                    best = u.id;
                }
            }
            return best;
        }

        // NOT assigned to any order yet: picks the victim minimizing
        // estimated time-to-kill (damage-only: hit chance assumed 1).
        // Folds flank (via WouldFlank) and elevation (via grounds) into
        // the estimate. Roughly 10-20x Acquire per candidate (atan2 plus
        // memory scan dominate); use sparingly (commander-level picks).
        public int QuickestKill(int id, float x, float z, int slot, float now)
        {
            var i = id * MaxSlots + slot;
            if (!SlotLive(id, slot))
                return -1;
            if (!avoidInf[i])
                return QuickestPass(id, x, z, i, range[i], now, false);
            var best = QuickestPass(id, x, z, i, range[i], now, true);
            if (best < 0)
                best = QuickestPass(id, x, z, i, range[i], now, false);
            return best;
        }

        int QuickestPass(int id, float x, float z, int i, float rangeM, float now,
            bool skipInfantry)
        {
            var found = tracker.Query(x, z, rangeM, queryBuf, maxUnits);
            var best = -1;
            var bestTTK = float.PositiveInfinity;
            for (var k = 0; k < found; k++)
            {
                var u = tracker.Slot(queryBuf[k]);
                var tid = u.id;
                if (tid == id || !IsAlive(tid) || IsInside(tid))
                    continue;
                if (side[tid] == side[id])
                    continue;
                if (skipInfantry && domain[tid] == DirectFireDomain.Infantry)
                    continue;
                if (observed != null && !observed(id, tid))
                    continue;
                var dx = u.x - x;
                var dz = u.z - z;
                if (dx * dx + dz * dz > rangeM * rangeM)
                    continue;
                var mult = EstimateMult(id, x, z, tid, u, now);
                var ttk = hp[tid] / (dmg[i] * mult / period[i]);
                if (ttk < bestTTK)
                {
                    bestTTK = ttk;
                    best = tid;
                }
            }
            return best;
        }

        float EstimateMult(int id, float x, float z, int tid, TrackedUnit u, float now)
        {
            var shooterCrested = crestMem[id].IsDebuffed(now);
            var targetCrested = crestMem[tid].IsDebuffed(now);
            var mult = DirectFire.ElevationMultiplier(
                groundY[id], groundY[tid], shooterCrested, targetCrested);
            if (hasArmor[tid])
            {
                var sx = x - u.x;
                var sz = z - u.z;
                var lenSq = sx * sx + sz * sz;
                if (lenSq >= 1e-6f)
                {
                    var inv = 1f / MathF.Sqrt(lenSq);
                    var dot = sx * inv * MathF.Sin(u.yaw) + sz * inv * MathF.Cos(u.yaw);
                    if (dot > DirectFire.FrontalDot)
                        mult *= 1f - (armorMin[tid] + armorMax[tid]) * 0.5f;
                }
            }
            var mem = flankMem[tid];
            if (mem != null && mem.WouldFlank(now, MathF.Atan2(x - u.x, z - u.z)))
                mult *= FlankMemory.FlankMultiplier;
            return mult;
        }

        void FireAll(int id, ref TrackedUnit u, float dt, float now)
        {
            if (Sprinting(id, now))
                return;
            var exclude = tracker.SlotOf(id);
            for (var s = 0; s < MaxSlots; s++)
            {
                if (!SlotLive(id, s))
                    continue;
                var target = Acquire(id, u.x, u.z, s, now);
                if (target < 0)
                    continue;
                TrackedUnit t;
                if (!tracker.TryGet(target, out t))
                    continue;
                var i = id * MaxSlots + s;
                var aimY = groundY[target] + EffTop(target) * 0.5f;
                if (!AimTurret(id, s, u, t.x, aimY, t.z, dt))
                    continue;
                if (now < nextFire[i])
                    continue;
                nextFire[i] = now + period[i];
                AppendShot(id, i, exclude, ref u, t.x, aimY, t.z);
            }
        }

        // Explicit target (chase): every live slot engages it, bypassing
        // auto-acquisition filters entirely (user override wins).
        void FireAt(int id, ref TrackedUnit u, int target, float dt, float now)
        {
            if (Sprinting(id, now))
                return;
            TrackedUnit t;
            if (!tracker.TryGet(target, out t))
                return;
            var exclude = tracker.SlotOf(id);
            for (var s = 0; s < MaxSlots; s++)
            {
                if (!SlotLive(id, s))
                    continue;
                var i = id * MaxSlots + s;
                var dx = t.x - u.x;
                var dz = t.z - u.z;
                if (dx * dx + dz * dz > range[i] * range[i])
                    continue;
                var aimY = groundY[target] + EffTop(target) * 0.5f;
                if (!AimTurret(id, s, u, t.x, aimY, t.z, dt))
                    continue;
                if (now < nextFire[i])
                    continue;
                nextFire[i] = now + period[i];
                AppendShot(id, i, exclude, ref u, t.x, aimY, t.z);
            }
        }

        void FireAtPoint(int id, ref TrackedUnit u, float px, float pz, float dt, float now)
        {
            if (Sprinting(id, now))
                return;
            var exclude = tracker.SlotOf(id);
            var gy = terrain.HeightAt((int)px, (int)pz);
            for (var s = 0; s < MaxSlots; s++)
            {
                if (!SlotLive(id, s))
                    continue;
                var i = id * MaxSlots + s;
                var dx = px - u.x;
                var dz = pz - u.z;
                if (dx * dx + dz * dz > range[i] * range[i])
                    continue;
                if (!AimTurret(id, s, u, px, gy + 0.5f, pz, dt))
                    continue;
                if (now < nextFire[i])
                    continue;
                nextFire[i] = now + period[i];
                AppendShot(id, i, exclude, ref u, px, gy + 0.5f, pz);
            }
        }

        // Slewed elevation for the barrel model, mirroring AimTurret's clamp.
        public float VisualMountPitch(int id, int slot)
        {
            var i = id * MaxSlots + slot;
            var pitch = turretPitch[i];
            var mount = slotMounts[i];
            if (!mount.limitElevation)
                return pitch;
            return Math.Min(mount.maxElevationRad, Math.Max(mount.minElevationRad, pitch));
        }

        // Slews the mount toward the target bearing, clamped to its arc.
        // Fixed mounts (zero traverse) are rigid to the hull, so aiming
        // them means turning the hull. Returns true when on target.
        public float VisualMountYaw(int id, int slot, float hullYaw)
        {
            var i = id * MaxSlots + slot;
            var center = hullYaw + mountDir[i];
            if (travHalf[i] <= 0f || travRate[i] <= 0f)
                return center;
            var offset = WrapPi(turretYaw[i] - center);
            return center + Math.Min(travHalf[i], Math.Max(-travHalf[i], offset));
        }

        bool AimTurret(int id, int slot, TrackedUnit u, float tx, float ty, float tz, float dt)
        {
            var i = id * MaxSlots + slot;
            var desired = MathF.Atan2(tx - u.x, tz - u.z);
            var center = u.yaw + mountDir[i];
            var half = travHalf[i];
            if (travRate[i] <= 0f || half <= 0f)
                turretYaw[i] = center;
            else
            {
                var rel = WrapPi(desired - center);
                var clamped = rel;
                if (clamped > half)
                    clamped = half;
                else if (clamped < -half)
                    clamped = -half;
                var t = turretYaw[i];
                var d = WrapPi(center + clamped - t);
                var step = travRate[i] * dt;
                if (d > step)
                    t += step;
                else if (d < -step)
                    t -= step;
                else
                    t = center + clamped;
                turretYaw[i] = t;
            }
            var mount = slotMounts[i];
            var pitchReady = true;
            if (mount.limitElevation)
            {
                var dx = tx - u.x;
                var dz = tz - u.z;
                var muzzleY = groundY[id] + EffTop(id) * 0.6f;
                var pitch = MathF.Atan2(ty - muzzleY, MathF.Sqrt(dx * dx + dz * dz));
                var goal = Math.Min(mount.maxElevationRad, Math.Max(mount.minElevationRad, pitch));
                var pitchStep = Math.Max(0f, mount.elevationRadS) * dt;
                var delta = goal - turretPitch[i];
                turretPitch[i] += Math.Min(pitchStep, Math.Max(-pitchStep, delta));
                pitchReady = pitch >= mount.minElevationRad && pitch <= mount.maxElevationRad
                    && Math.Abs(pitch - turretPitch[i]) <= AimEpsilonRad;
            }
            var aimErr = WrapPi(desired - turretYaw[i]);
            if (aimErr < 0f)
                aimErr = -aimErr;
            return pitchReady && aimErr <= AimEpsilonRad;
        }

        internal static float ApplyWeaponProtection(float damage, float reduction)
        {
            return Math.Max(1f, damage - reduction);
        }

        void AppendShot(int id, int slotIndex, int exclude, ref TrackedUnit u,
            float ax, float ay, float az)
        {
            float jx, jy, jz;
            var maxRange = range[slotIndex];
            var muzzleY = groundY[id] + EffTop(id) * 0.6f;
            var sigma = sig[slotIndex] + slotMounts[slotIndex].movingSigmaIncrease * movementFraction[id];
            var offset = slotMounts[slotIndex].muzzleForwardM;
            var muzzleX = u.x + MathF.Sin(u.yaw) * offset;
            var muzzleZ = u.z + MathF.Cos(u.yaw) * offset;
            DirectAim.DisperseAim(ref rng, muzzleX, muzzleY, muzzleZ, ax, ay, az, sigma * DmgSigmaMult(id),
                out jx, out jy, out jz);
            float dx, dy, dz;
            DirectFire.AimDirection(muzzleX, muzzleY, muzzleZ, jx, jy, jz,
                out dx, out dy, out dz);
            if (maxRange > DirectFire.MaxRayDistanceM)
                maxRange = DirectFire.MaxRayDistanceM;
            float dirt;
            if (terrain.RayTerrain(muzzleX, muzzleY, muzzleZ, dx, dy, dz, maxRange, out dirt))
                maxRange = dirt; // terrain stops lasers cold; dirt is invincible
            DirectShot s;
            s.ox = muzzleX;
            s.oy = muzzleY;
            s.oz = muzzleZ;
            s.dx = dx;
            s.dy = dy;
            s.dz = dz;
            s.maxDistance = maxRange;
            s.baseDamage = dmg[slotIndex];
            s.excludeIndex = exclude;
            s.coverMultiplier = 1f;
            s.domain = domain[id];
            shots[shotCount] = s;
            shotWeaponIds[shotCount] = slotWeaponIds[slotIndex];
            shotCount++;
        }
    }
}

