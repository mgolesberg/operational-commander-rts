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
        Idle, Hide, Move, PriorityMove, AttackMove, Chase, AttackGround, HoldFire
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

    public struct SpawnArgs
    {
        public float x;
        public float z;
        public float yaw;
        public int side;
        public DirectFireDomain domain;
        public float hp;
        public float radius;
        public float topY;
        public float topSpeed;
        public float reverseSpeed;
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
    }

    // (observerId, targetId) visibility hook. Null = everything observed
    // (vision off); the fog/vision system plugs in here later.
    public delegate bool ObservedFn(int observerId, int targetId);

    public sealed class OrderBook
    {
        public const int MaxSlots = 3;
        public const float ArrivalM = 2f;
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
        readonly MapData map;
        readonly UnitTracker tracker;
        readonly FlowField flow;
        readonly ObservedFn observed;
        readonly OrderState[] orders;
        readonly Queue<OrderState>[] queued;
        readonly bool[] spawned;
        readonly float[] hp;
        readonly float[] maxHp;
        readonly float[] radius;
        readonly float[] topY;
        readonly float[] indirectRange;
        readonly float[] topSpeed;
        readonly float[] reverseSpeed;
        readonly float[] reverseMoveDistance;
        readonly float[] rotRad;
        readonly float[] turnRadius;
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

        public OrderBook(int maxUnits, MapData map, UnitTracker tracker,
            FlowField flow, uint seed, ObservedFn observed)
        {
            this.maxUnits = maxUnits;
            this.map = map;
            this.tracker = tracker;
            this.flow = flow;
            this.observed = observed;
            orders = new OrderState[maxUnits];
            queued = new Queue<OrderState>[maxUnits];
            for (var i = 0; i < maxUnits; i++)
                queued[i] = new Queue<OrderState>();
            spawned = new bool[maxUnits];
            hp = new float[maxUnits];
            maxHp = new float[maxUnits];
            radius = new float[maxUnits];
            topY = new float[maxUnits];
            indirectRange = new float[maxUnits];
            topSpeed = new float[maxUnits];
            reverseSpeed = new float[maxUnits];
            reverseMoveDistance = new float[maxUnits];
            rotRad = new float[maxUnits];
            turnRadius = new float[maxUnits];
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
            var nx = (map.width + 11) / 12;
            var nz = (map.height + 11) / 12;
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
            flow.BuildCoarse(map);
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
            topY[id] = a.topY;
            topSpeed[id] = a.topSpeed;
            rotRad[id] = a.rotRadS;
            turnRadius[id] = a.turnRadius;
            reverseSpeed[id] = a.reverseSpeed;
            reverseMoveDistance[id] = a.reverseMoveDistance;
            groundY[id] = map.HeightAt((int)a.x, (int)a.z);
            side[id] = a.side;
            domain[id] = a.domain;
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
            if (damage <= 0f || !IsAlive(id))
                return;
            var remaining = hp[id] - damage;
            hp[id] = Math.Max(0f, remaining);
            lastDamageAt[id] = now;
            if (remaining <= 0f)
                OnKilled(id, -remaining);
        }

        public bool IsAlive(int id)
        {
            return spawned[id] && hp[id] > 0f;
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
            if (x > map.width)
                return map.width;
            return x;
        }

        float ClampZ(float z)
        {
            if (z < 0f)
                return 0f;
            if (z > map.height)
                return map.height;
            return z;
        }

        public void Tick(float dt, float now)
        {
            tracker.Rebuild();
            fired.Clear();
            shotCount = 0;
            for (var id = 0; id < maxUnits; id++)
            {
                if (!spawned[id] || hp[id] <= 0f)
                    continue;
                TrackedUnit u;
                if (!tracker.TryGet(id, out u))
                    continue;
                Act(id, ref u, dt, now);
            }
            for (var id = 0; id < maxUnits; id++)
            {
                if (!spawned[id] || hp[id] <= 0f)
                    continue;
                TrackedUnit u;
                if (!tracker.TryGet(id, out u))
                    continue;
                Separate(id, ref u, dt);
            }
            var count = tracker.Count;
            for (var s = 0; s < count; s++)
            {
                var u = tracker.Slot(s);
                var id = u.id;
                slotIds[s] = id;
                CombatBody b;
                b.x = u.x;
                b.z = u.z;
                b.radius = radius[id];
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
                var skyY = map.MaxElevation + DirectFire.SkyMarginM;
                DirectFire.Resolve(shots, shotCount, bodies, count, armor, memUsed, now,
                    heights, crestFlags, ref grid, ref rng, hits, skyY);
                for (var i = 0; i < shotCount; i++)
                {
                    var h = hits[i];
                    if (h.bodyIndex >= 0)
                    {
                        var victim = slotIds[h.bodyIndex];
                        var before = hp[victim];
                        var damage = h.damage;
                        if (shotWeaponIds[i] != 0 && shotWeaponIds[i] == resistedWeaponIds[victim])
                            damage = ApplyWeaponProtection(damage, damageReductions[victim]);
                        hp[victim] -= damage;
                        lastDamageAt[victim] = now;
                        if (hp[victim] <= 0f)
                        {
                            hp[victim] = 0f;
                            if (before > 0f)
                                OnKilled(victim, damage - before);
                        }
                    }
                    LogShot(i, h.distance);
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
                TrackedUnit u;
                if (tracker.TryGet(id, out u))
                    tracker.Remove(id);
            }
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
                map.AddHull(u.x, u.z, radius[id]);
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

        void LogShot(int i, float dist)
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
            fired.Add(f);
        }

        void Act(int id, ref TrackedUnit u, float dt, float now)
        {
            movementFraction[id] = 0f;
            var g = map.HeightAt((int)u.x, (int)u.z);
            if (domain[id] == DirectFireDomain.Infantry)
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
            var target = Acquire(id, u.x, u.z, 0, now);
            if (target >= 0)
                FaceTarget(id, ref u, target, dt);
            FireAll(id, ref u, dt, now);
        }

        void HoldFireAct(int id, ref TrackedUnit u, float dt, float now)
        {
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
                FinishOrder(id);
                return;
            }
            FlowStep(id, ref u, destX, destZ, dt, EffSpeed(id, now), true);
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
            if (tid < 0 || !spawned[tid] || hp[tid] <= 0f || !tracker.TryGet(tid, out t))
            {
                FinishOrder(id);
                return;
            }
            var dx = t.x - u.x;
            var dz = t.z - u.z;
            var holdAt = Math.Max(indirectRange[id], SlotRange(id, 0) * ChaseHoldFraction);
            if (dx * dx + dz * dz > holdAt * holdAt)
                FlowStep(id, ref u, t.x, t.z, dt, EffSpeed(id, now));
            else
                FaceTarget(id, ref u, tid, dt);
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
                FlowStep(id, ref u, st.attackX, st.attackZ, dt, EffSpeed(id, now));
                return;
            }
            FacePoint(id, ref u, st.attackX, st.attackZ, dt);
            if (indirectRange[id] <= 0f)
                FireAtPoint(id, ref u, st.attackX, st.attackZ, dt, now);
        }

        void FlowStep(int id, ref TrackedUnit u, float goalX, float goalZ, float dt, float speed, bool allowReverse = false)
        {
            if (!flowValid || goalX != flowGoalX || goalZ != flowGoalZ)
            {
                flow.ComputeGoal(goalX, goalZ);
                flowGoalX = goalX;
                flowGoalZ = goalZ;
                flowValid = true;
            }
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
                if (d2 >= near * near || d2 < 1e-6f)
                    return; // blocked or unreached: hold
                var d = MathF.Sqrt(d2);
                fx = gx / d;
                fz = gz / d;
            }
            var desired = MathF.Atan2(fx, fz);
            var goalDx = goalX - u.x;
            var goalDz = goalZ - u.z;
            var reverseLimit = reverseMoveDistance[id];
            var reversing = allowReverse && reverseLimit > 0f && reverseSpeed[id] > 0f
                && goalDx * goalDx + goalDz * goalDz <= reverseLimit * reverseLimit
                && Math.Abs(WrapPi(desired - u.yaw)) > 2f * MathF.PI / 3f;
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
            var step = (reversing ? Math.Min(speed, reverseSpeed[id]) : speed) * factor * dt;
            var signedStep = reversing ? -step : step;
            var rawX = u.x + MathF.Sin(u.yaw) * signedStep;
            var rawZ = u.z + MathF.Cos(u.yaw) * signedStep;
            var x = ClampX(rawX);
            var z = ClampZ(rawZ);
            if (x != rawX || z != rawZ)
            {
                var dx = x - u.x;
                var dz = z - u.z;
                step = MathF.Sqrt(dx * dx + dz * dz);
            }
            if (topSpeed[id] > 0f && dt > 0f)
                movementFraction[id] = Math.Min(1f, step / (topSpeed[id] * dt));
            u.x = x;
            u.z = z;
            tracker.Move(id, u.x, u.z, u.yaw);
            // Tracks disabled 2026-12-04 (D-016): per-tick stamping per
            // vehicle costs too much for now. Re-enable by restoring:
            // if (domain[id] != DirectFireDomain.Infantry)
            //     map.StampTracks(u.x, u.z, radius[id]);
        }

        // Take Cover: infantry kneel after 2s stationary, except against a
        // trench lip (2-4m step) where they stand to observe/fire over it.
        // Next to a 1m rise they kneel only in Hide; otherwise they stand
        // for observability. Any displacement stands them back up.
        void TrackStance(int id, ref TrackedUnit u, float now)
        {
            if (domain[id] != DirectFireDomain.Infantry)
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
            var startH = map.HeightAt(ix, iz);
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
                    if (!map.InBounds(cx, cz))
                        continue;
                    if (map.HeightAt(cx, cz) > startH - 2)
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
            var rim = map.HeightAt(ix, iz);
            for (var dz = -2; dz <= 2; dz++)
            {
                for (var dx = -2; dx <= 2; dx++)
                {
                    var h = map.HeightAt(ix + dx, iz + dz);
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
            if (domain[id] != DirectFireDomain.Infantry)
                return;
            var st = orders[id];
            // Deep enough anywhere counts: a 1m stop radius strands units
            // on the ramp next to a 1m-wide floor, so depth rules and
            // only exact arrival backs it up.
            if (map.HeightAt((int)u.x, (int)u.z) <= map.HeightAt((int)st.destX, (int)st.destZ))
                return;
            var dx = st.destX - u.x;
            var dz = st.destZ - u.z;
            if (dx * dx + dz * dz <= 0.09f)
                return;
            var desired = MathF.Atan2(dx, dz);
            var remaining = TurnToward(ref u.yaw, desired, rotRad[id] * dt);
            var factor = 1f;
            if (turnRadius[id] > 0f)
            {
                factor = MathF.Cos(remaining);
                if (factor < 0f)
                    factor = 0f;
            }
            var step = EffSpeed(id, now) * factor * dt;
            u.x = ClampX(u.x + MathF.Sin(u.yaw) * step);
            u.z = ClampZ(u.z + MathF.Cos(u.yaw) * step);
            tracker.Move(id, u.x, u.z, u.yaw);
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
            if (domain[id] != DirectFireDomain.Infantry)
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
            return domain[id] == DirectFireDomain.Infantry && now < sprintUntil[id];
        }

        float EffSpeed(int id, float now)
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
            if (domain[id] != DirectFireDomain.Infantry)
                return speed;
            if (Sprinting(id, now))
                speed *= 2f;
            // No acceleration model: half pace for 1s after standing.
            if (now - stoodAt[id] < StoodSlowS)
                speed *= 0.5f;
            return speed;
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
            return kneeling[id] ? KneelHeightM : topY[id];
        }

        public bool IsKneeling(int id)
        {
            return kneeling[id];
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
            var h = map.HeightAt(ix, iz);
            var dh = map.HeightAt(ix + dx, iz + dz) - h;
            var g = (h - map.HeightAt(ix - 2 * dx, iz - 2 * dz)) * 0.5f;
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
                if (!spawned[other.id] || hp[other.id] <= 0f)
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
                u.x = ClampX(u.x + pushX);
                u.z = ClampZ(u.z + pushZ);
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
            if (remaining > FaceEpsilonRad && turnRadius[id] > 0f)
            {
                var step = topSpeed[id] * CreepFraction * dt;
                u.x = ClampX(u.x + MathF.Sin(u.yaw) * step);
                u.z = ClampZ(u.z + MathF.Cos(u.yaw) * step);
            }
            tracker.Move(id, u.x, u.z, u.yaw);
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
                if (u.id == id || !spawned[u.id] || hp[u.id] <= 0f)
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
                if (u.id == id || !spawned[u.id] || hp[u.id] <= 0f)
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
                if (tid == id || !spawned[tid] || hp[tid] <= 0f)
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
            var gy = map.HeightAt((int)px, (int)pz);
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

        // Slews the mount toward the target bearing, clamped to its arc.
        // Fixed mounts (zero traverse) are rigid to the hull, so aiming
        // them means turning the hull. Returns true when on target.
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
            if (map.RayTerrain(muzzleX, muzzleY, muzzleZ, dx, dy, dz, maxRange, out dirt))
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

