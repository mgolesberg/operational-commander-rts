using System;
using System.Collections.Generic;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        public partial class GameplayUnits
        {
            public const int MaxSlots = 5;
            public const float ArrivalM = 2f;
            public const float RiderSizeM = 1f;
            public const float DestroyedHullExitDamageFraction = 0.25f;
            public const float AimEpsilonRad = 0.035f; // ~2deg turret-on-target gate
            public const float FaceEpsilonRad = 0.09f; // ~5deg aligned-enough-to-hold
            public const float ResumeMargin = 1.1f; // attack-move hysteresis
            public const float ChaseHoldFraction = 0.9f;
            public const float CreepFraction = 0.2f; // held vehicles creep to turn
            public const float KneelStillS = 2f; // Take Cover: stationary time
            public const float KneelHeightM = 1f; // Take Cover: kneeling height
            public const float StoodSlowS = 1f; // half pace after standing
            public const float SprintDurS = 5f; // Sprint: faster, cannot fire
            public const float SprintCooldownS = 60f; // Sprint: once per this
            private const float SprintMultiplier = 3f;
            private const int SprintAutocastDistanceCm = 2000;
            private static readonly AutocastRule<double> SprintAutocast = new AutocastRule<double>(
                remainingDistanceCm => remainingDistanceCm > SprintAutocastDistanceCm);
            public const float OnFireKillS = 180f; // On fire: kills in ~3min

            internal readonly int maxUnits;
            internal readonly ITerrainQueries terrain;
            readonly IShotOcclusion shotOcclusion;
            internal readonly IUnitPositionRegistry tracker;
            readonly GameplayPositionRegistry nativePositions;
            readonly GameplayNavigation navigation;
            internal void InvalidateMovementTerrain() => navigation.Invalidate();
            readonly ObservedFn observed;
            readonly GameplayOrderState orderState;
            readonly GameplayPhaseState phase;
            OrderState[] orders { get { return orderState.Active; } }
            Queue<OrderState>[] queued { get { return orderState.Queues; } }
            internal readonly bool[] spawned;
            internal int[][] passengers { get { return orderState.Passengers; } }
            internal int[] internalSpots { get { return orderState.InternalSpots; } }
            internal int[] carrier { get { return orderState.Carrier; } }
            internal int[] seat { get { return orderState.Seat; } }
            // Hit points in milli-HP (1 hp = 1000), matching ExplosionEquations and
            // FinishShotMhp. Integer from here down; views convert back.
            internal readonly int[] hp;
            internal readonly int[] maxHp;
            internal readonly float[] radius;
            internal readonly long[] hitboxHalfWidthMm;
            internal readonly long[] hitboxHalfLengthMm;
            internal readonly long[] heightUm;
            readonly float[] indirectRange;
            readonly float[] maxTargetZ;
            readonly float[] topSpeed;
            readonly float[] reverseSpeed;
            readonly float[] reverseMoveDistance;
            readonly float[] rotRad;
            readonly float[] turnRadius;
            readonly bool[] foldsIntoTwoSeats;
            internal readonly bool[] engageAny;
            internal readonly AutoEngageDistance[] autoEngageDistance;
            readonly LocomotionClass[] locomotion;
            readonly TerrainSpeedTable terrainSpeeds;
            internal readonly float[] groundY;
            readonly int[] side;
            readonly DirectFireDomain[] domain;
            internal readonly bool[] hasArmor;
            internal readonly bool[] frontalArmor;
            internal readonly long[] armorMinQ;
            internal readonly long[] armorMaxQ;
            internal readonly int[] armorDirect;
            internal readonly int[] armorBlast;
            readonly GameplayCombatMemory combatMemory;
            readonly int[] dmg; // milli-HP per hit
            readonly DirectMount[] directMounts;
            // Zero is unset, -1 is Attack Ground, positive values are unit ID + 1.
            // Building targets use -(building ID + 1).
            readonly long[] mountTarget;
            readonly WeaponPoint[] mountAim;
            readonly byte[] sampleIndex;
            readonly long[] movementFractionQ;
            readonly int[] speedMmPerSec;
            readonly float[] forwardAcceleration;
            readonly float[] reverseAcceleration;
            readonly float[] braking;
            readonly int[] slotWeaponIds;
            internal readonly int[] resistedWeaponIds;
            internal readonly int[] damageReductions; // milli-HP subtracted per resisted hit
            readonly bool[] avoidInf;
            readonly int[] queryBuf;
            readonly bool[] kneeling;
            readonly float[] lastX;
            readonly float[] lastZ;
            readonly float[] lastMovedAt;
            readonly float[] stoodAt;
            readonly float[] sprintUntil;
            readonly float[] sprintReadyAt;
            readonly bool[] sprintAutocastOff;
            internal readonly bool[] onFire;
            internal readonly bool[] brokenSlot1;
            internal readonly bool[] lucky;
            internal readonly bool[] critRolled;

            // Gameplay units only exist inside a Simulation: the world allocates
            // order state and drives every order through Simulation.Step.
            // The old direct-construction path (unbound map plus tracker and
            // variable-dt Tick) is deleted; harnesses use GameplaySim.
            internal GameplayUnits(GameplayOrderState orderState, GameplayPhaseState phase, GameplayCombatMemory combatMemory,
                ITerrainQueries map, IUnitPositionRegistry tracker,
                uint seed, ObservedFn observed, TerrainSpeedTable terrainSpeeds = null,
                IShotOcclusion shotOcclusion = null, ITerrainQueries terrain = null)
            {
                this.orderState = orderState;
                this.phase = phase;
                this.combatMemory = combatMemory;
                int maxUnits = orderState.Active.Length;
                this.maxUnits = maxUnits;
                this.terrain = terrain ?? map;
                this.shotOcclusion = shotOcclusion ?? this.terrain as IShotOcclusion;
                InitializeFire(seed);
                this.tracker = tracker;
                nativePositions = tracker as GameplayPositionRegistry;
                this.observed = observed;
                this.terrainSpeeds = terrainSpeeds;
                spawned = new bool[maxUnits];
                hp = new int[maxUnits];
                maxHp = new int[maxUnits];
                radius = new float[maxUnits];
                hitboxHalfWidthMm = new long[maxUnits];
                hitboxHalfLengthMm = new long[maxUnits];
                heightUm = new long[maxUnits];
                indirectRange = new float[maxUnits];
                maxTargetZ = new float[maxUnits];
                for (int i = 0; i < maxUnits; i++) maxTargetZ[i] = float.PositiveInfinity;
                topSpeed = new float[maxUnits];
                reverseSpeed = new float[maxUnits];
                reverseMoveDistance = new float[maxUnits];
                rotRad = new float[maxUnits];
                turnRadius = new float[maxUnits];
                autoEngageDistance = new AutoEngageDistance[maxUnits];
                foldsIntoTwoSeats = new bool[maxUnits];
                locomotion = new LocomotionClass[maxUnits];
                groundY = nativePositions == null ? new float[maxUnits] : null;
                side = new int[maxUnits];
                domain = new DirectFireDomain[maxUnits];
                hasArmor = new bool[maxUnits];
                frontalArmor = new bool[maxUnits];
                armorMinQ = new long[maxUnits];
                armorMaxQ = new long[maxUnits];
                armorDirect = new int[maxUnits];
                armorBlast = new int[maxUnits];
                dmg = new int[maxUnits * MaxSlots];
                directMounts = new DirectMount[maxUnits * MaxSlots];
                mountTarget = new long[maxUnits * MaxSlots];
                mountAim = new WeaponPoint[maxUnits * MaxSlots];
                sampleIndex = new byte[maxUnits * MaxSlots];
                clearanceSeen = new uint[maxUnits];
                clearanceLeg = new (int, UnitOrder, long, bool, float, float)[maxUnits];
                movementFractionQ = new long[maxUnits];
                speedMmPerSec = new int[maxUnits];
                forwardAcceleration = new float[maxUnits];
                reverseAcceleration = new float[maxUnits];
                braking = new float[maxUnits];
                slotWeaponIds = new int[maxUnits * MaxSlots];
                resistedWeaponIds = new int[maxUnits];
                damageReductions = new int[maxUnits];
                avoidInf = new bool[maxUnits * MaxSlots];
                queryBuf = new int[maxUnits];
                navigation = new GameplayNavigation(this.terrain);
                kneeling = new bool[maxUnits];
                lastX = new float[maxUnits];
                lastZ = new float[maxUnits];
                lastMovedAt = new float[maxUnits];
                stoodAt = new float[maxUnits];
                sprintUntil = new float[maxUnits];
                sprintReadyAt = new float[maxUnits];
                sprintAutocastOff = new bool[maxUnits];
                onFire = new bool[maxUnits];
                brokenSlot1 = new bool[maxUnits];
                lucky = new bool[maxUnits];
                critRolled = new bool[maxUnits];
                isAir = new bool[maxUnits];
                airClass = new AirMovementClass[maxUnits];
                detonates = new bool[maxUnits];
                engageAny = new bool[maxUnits];
                warheadCanTargetAir = new bool[maxUnits];
                takeoffAssist = new bool[maxUnits];
                gravityCapable = new bool[maxUnits];
                prefHeight = new PreferredHeight[maxUnits];
                minFlightM = new float[maxUnits];
                maxHeightM = new float[maxUnits];
                minLandM = new float[maxUnits];
                minTakeoffM = new float[maxUnits];
                warheadBlast = new int[maxUnits];
                warheadFrag = new int[maxUnits];
                warheadLethalCm = new int[maxUnits];
                warheadCasualtyCm = new int[maxUnits];
                warheadForwardReachCm = new int[maxUnits];
                warheadMaxDirectMhp = new int[maxUnits];
                hardpoints = new int[maxUnits];
                minSpeedMS = new float[maxUnits];
                taxiMS = new float[maxUnits];
                flight = new FlightMotion[maxUnits];
                owaApproaches = new OwaApproach[maxUnits];
                flightLimits = new FlightLimits[maxUnits];
                airCheckPhase = new byte[maxUnits];
                airAdvisories = new AirAdvisory[maxUnits];
                landed = new bool[maxUnits];
                orbitSide = new int[maxUnits];
                vaporize = new bool[maxUnits];
                boostUntil = new float[maxUnits];
                landings = new AirLandingPlan[maxUnits];
                airHoldPoints = new AirHoldPoint[maxUnits];
                airFrames = new AirFrame[maxUnits];
                airContacts = new AirContactResult[maxUnits];
            }

            internal void Spawn(int id, SpawnArgs a)
            {
                clearanceLeg[id] = default;
                // A reinforcement may reuse a dead unit's ID.
                if (spawned[id])
                    for (int i = 0; i < mountTarget.Length; i++)
                        if (mountTarget[i] == id + 1) mountTarget[i] = 0;
                Array.Clear(mountTarget, id * MaxSlots, MaxSlots);
                Array.Clear(mountAim, id * MaxSlots, MaxSlots);
                Array.Clear(sampleIndex, id * MaxSlots, MaxSlots);
                indirectRange[id] = a.indirectRange;
                maxTargetZ[id] = a.maxTargetZ <= 0f ? float.PositiveInfinity : a.maxTargetZ;
                carrier[id] = 0;
                internalSpots[id] = Math.Max(0, a.internalSpots);
                var capacity = internalSpots[id] + Math.Max(0, a.externalSpots);
                passengers[id] = a.domain == DirectFireDomain.Vehicle && capacity > 0 ? new int[capacity] : null;
                spawned[id] = true;
                OrderState st = default;
                st.order = UnitOrder.Idle;
                st.destX = a.x;
                st.destZ = a.z;
                st.targetId = -1;
                st.attackX = a.x;
                st.attackZ = a.z;
                st.holding = false;
                orders[id] = st;
                queued[id].Clear();
                hp[id] = maxHp[id] = Math.Max(0, a.hp);
                radius[id] = a.radius;
                hitboxHalfWidthMm[id] = MmRound(a.hitboxWidth > 0f ? a.hitboxWidth * 0.5f : radius[id]);
                hitboxHalfLengthMm[id] = MmRound(a.hitboxLength > 0f ? a.hitboxLength * 0.5f : radius[id]);
                heightUm[id] = UmRound(a.topY);
                topSpeed[id] = a.topSpeed;
                rotRad[id] = a.rotRadS;
                turnRadius[id] = a.airClass == AirMovementClass.None ? a.turnRadius : 0f;
                reverseSpeed[id] = a.reverseSpeed;
                speedMmPerSec[id] = 0;
                forwardAcceleration[id] = a.forwardAcceleration;
                reverseAcceleration[id] = a.reverseAcceleration;
                braking[id] = a.braking;
                reverseMoveDistance[id] = a.reverseMoveDistance;
                SetBaseY(id, terrain.HeightAt((int)a.x, (int)a.z));
                side[id] = a.side;
                domain[id] = a.domain;
                foldsIntoTwoSeats[id] = a.foldsIntoTwoSeats;
                engageAny[id] = a.engageMode == EngageMode.AnyTarget;
                autoEngageDistance[id] = a.autoEngageDistance;
                locomotion[id] = a.locomotion;
                if (locomotion[id] == LocomotionClass.Unspecified && a.domain == DirectFireDomain.Infantry)
                    locomotion[id] = LocomotionClass.Leg;
                hasArmor[id] = a.armorMin > 0f || a.armorMax > 0f;
                frontalArmor[id] = a.frontalArmor;
                armorMinQ[id] = Q30(a.armorMin);
                resistedWeaponIds[id] = a.resistedWeaponId;
                damageReductions[id] = Math.Max(0, a.damageReduction);
                armorMaxQ[id] = Q30(a.armorMax);
                armorDirect[id] = a.armorDirect;
                armorBlast[id] = a.armorBlast;
                combatMemory.ResetUnit(id, a.domain);
                for (var s = 0; s < MaxSlots; s++)
                {
                    var i = id * MaxSlots + s;
                    if (a.slots != null && s < a.slots.Length)
                    {
                        var sl = a.slots[s];
                        dmg[i] = sl.damage;
                        directMounts[i] = new DirectMount(sl, Angle(a.yaw));
                        slotWeaponIds[i] = sl.weaponId;
                        avoidInf[i] = sl.avoidInfantry;
                    }
                    else
                    {
                        dmg[i] = 0;
                        directMounts[i] = new DirectMount(default, Angle(a.yaw));
                        slotWeaponIds[i] = 0;
                        avoidInf[i] = false;
                    }
                }
                kneeling[id] = false;
                InitAir(id, a);
                lastX[id] = a.x;
                lastZ[id] = a.z;
                lastMovedAt[id] = 0f;
                stoodAt[id] = -StoodSlowS - 1f;
                sprintUntil[id] = 0f;
                sprintReadyAt[id] = 0f;
                onFire[id] = false;
                brokenSlot1[id] = false;
                lucky[id] = false;
                critRolled[id] = false;
            }

            public int HP(int id)
            {
                return hp[id];
            }

            // Spawn-time HP only, via Simulation.SpawnGameplayUnit: sets current
            // HP directly, bypassing damage. maxHp is untouched.
            internal void SetHP(int id, int valueMhp)
            {
                hp[id] = Math.Max(0, valueMhp);
            }

            internal int RestoreHealth(int id, int amountMhp)
            {
                if (amountMhp <= 0 || !IsAlive(id) || hp[id] >= maxHp[id]) return 0;
                int restored = Math.Min(amountMhp, maxHp[id] - hp[id]);
                hp[id] += restored;
                if (!BelowCritical(id)) ClearCritical(id);
                return restored;
            }

            internal bool BelowCritical(int id) => 4L * hp[id] < maxHp[id];

            internal CriticalCondition CriticalConditionOf(int id)
            {
                if (hp[id] <= 0) return CriticalCondition.None;
                if (lucky[id]) return CriticalCondition.Lucky;
                if (onFire[id]) return CriticalCondition.OnFire;
                if (brokenSlot1[id]) return CriticalCondition.WeaponBroken;
                return BelowCritical(id) ? CriticalCondition.CriticalWounds : CriticalCondition.None;
            }

            internal void ClearCritical(int id)
            {
                onFire[id] = false;
                brokenSlot1[id] = false;
                critRolled[id] = false;
            }

            internal bool WeaponBroken(int id, int slot) => slot == 0 && brokenSlot1[id];

            public int MaxHP(int id)
            {
                return maxHp[id];
            }

            internal void ApplyExplosionDamage(int id, int damageMhp, float now)
            {
                if (damageMhp <= 0 || !IsAlive(id) || IsInside(id))
                    return;
                ApplyDamage(id, damageMhp, now);
            }

            internal void Delete(int id, float now)
            {
                // Deletion consumes the unit without stamping a terrain wreck.
                vaporize[id] = true;
                ApplyDamage(id, hp[id], now);
            }

            void ApplyDamage(int id, int damageMhp, float now, AirEventKind airDeath = AirEventKind.Destroyed,
                AirContactResult contact = default)
            {
                if (!IsAlive(id))
                    return;
                var remaining = hp[id] - damageMhp;
                hp[id] = Math.Max(0, remaining);
                if (remaining <= 0)
                    OnKilled(id, -remaining, now, airDeath, contact);
            }

            public bool IsAlive(int id)
            {
                return id >= 0 && id < maxUnits && spawned[id] && hp[id] > 0;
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

            public bool HasTransportSeats(int id)
            {
                return IsAlive(id) && passengers[id] != null;
            }

            public bool CanBoard(int id, int vehicle)
            {
                return IsAlive(id) && IsAlive(vehicle) && !IsRiding(id)
                    && id != vehicle && (domain[id] == DirectFireDomain.Infantry || foldsIntoTwoSeats[id])
                    && side[id] == side[vehicle]
                    && passengers[vehicle] != null;
            }

            internal bool SetBoard(int id, int vehicle, bool queue = false)
            {
                if (!CanBoard(id, vehicle))
                    return false;
                orderState.SetBoard(id, vehicle, queue);
                return true;
            }

            internal void BoardAct(int id, ref TrackedUnit u, int vehicle, float dt, float now)
            {
                TrackedUnit hull;
                if (!CanBoard(id, vehicle) || !tracker.TryGet(vehicle, out hull))
                {
                    FinishOrder(id);
                    return;
                }
                var seats = passengers[vehicle];
                var index = Array.IndexOf(seats, 0);
                int second = -1;
                if (index >= 0 && foldsIntoTwoSeats[id])
                {
                    // Keep a folded rider entirely inside or entirely outside.
                    int split = internalSpots[vehicle];
                    if (index < split)
                        second = Array.IndexOf(seats, 0, index + 1, split - index - 1);
                    if (second < 0)
                    {
                        index = Array.IndexOf(seats, 0, split);
                        if (index >= 0) second = Array.IndexOf(seats, 0, index + 1);
                    }
                    if (second < 0) index = -1;
                }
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
                    Steer(id, ref u, hull.x, hull.z, dt, now, stoppingRadius: reach);
                    return;
                }
                seats[index] = id + 1;
                if (second >= 0) seats[second] = id + 1;
                carrier[id] = vehicle + 1;
                seat[id] = index;
                speedMmPerSec[id] = 0;
                SetOrder(id, UnitOrder.HoldFire);
            }

            internal bool Unload(int vehicle)
            {
                return IsAlive(vehicle) && UnloadPassengers(vehicle, false);
            }

            internal bool UnloadPassengers(int vehicle, bool destroyed, float now = 0f)
            {
                Action<int> onDestroyedExit = null;
                if (destroyed)
                    onDestroyedExit = id => ApplyDamage(id, (int)(maxHp[id] * (double)DestroyedHullExitDamageFraction + 0.5), now);
                return orderState.UnloadPassengers(vehicle, tracker, IsAlive, RadiusOf, PlaceRider, onDestroyedExit);
            }

            internal float RadiusOf(int id)
            {
                return radius[id];
            }

            internal bool IsGameplayInfantry(int id) => domain[id] == DirectFireDomain.Infantry;

            internal void PlaceRider(int id, float x, float z, float yaw, float y)
            {
                tracker.Place(id, x, z, yaw);
                SetBaseY(id, y);
                kneeling[id] = false;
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

            internal bool CanAcquireIndirectTarget(int id)
            {
                var order = orders[id].order;
                return order == UnitOrder.AttackMove || engageAny[id] &&
                    (order == UnitOrder.Idle || order == UnitOrder.PriorityMove);
            }

            public bool TryGetIndirectFireOrder(int id, out float x, out float z, out int target)
            {
                var order = orders[id];
                x = order.attackX;
                z = order.attackZ;
                target = order.order == UnitOrder.Chase ? order.targetId : -1;
                return order.order == UnitOrder.AttackGround || target >= 0;
            }

            public int CopyQueue(int id, OrderState[] buffer)
            {
                return orderState.CopyQueue(id, buffer);
            }

            public List<FiredShot> FiredShots
            {
                get { return phase.fired; }
            }

            // Order mutation is Simulation-only: Unity and harnesses issue orders
            // as Commands through Simulation.Step, never by direct call.
            internal void SetIdle(int id)
            {
                SetOrder(id, UnitOrder.Idle);
                if (isAir[id] && tracker.TryGet(id, out var unit))
                    CaptureIdlePoint(id, unit.x, unit.z);
            }

            internal void Stop(int id)
            {
                SetIdle(id);
            }

            internal void SetHoldFire(int id)
            {
                SetOrder(id, UnitOrder.HoldFire);
            }

            internal void SetMove(int id, float x, float z)
            {
                SetPointOrder(id, UnitOrder.Move, x, z);
            }

            internal void SetPriorityMove(int id, float x, float z)
            {
                SetPointOrder(id, UnitOrder.PriorityMove, x, z);
            }

            internal void SetAttackMove(int id, float x, float z)
            {
                SetPointOrder(id, UnitOrder.AttackMove, x, z);
            }

            void ResetMountOrders(int id)
            {
                clearanceLeg[id] = default;
                Array.Clear(mountTarget, id * MaxSlots, MaxSlots);
            }

            internal void SetAttackGround(int id, float x, float z)
            {
                ResetMountOrders(id);
                orderState.SetAttackGround(id, x, z);
            }
            internal void SetChase(int id, int targetId)
            {
                ResetMountOrders(id);
                orderState.SetChase(id, targetId);
            }
            void SetOrder(int id, UnitOrder order)
            {
                ResetMountOrders(id);
                orderState.SetOrder(id, order);
            }
            void FinishOrder(int id)
            {
                ResetMountOrders(id);
                orderState.FinishOrder(id);
                if (isAir[id] && orders[id].order == UnitOrder.Idle && tracker.TryGet(id, out var unit))
                    CaptureIdlePoint(id, unit.x, unit.z);
            }

            internal bool IsOnSide(int id, int player)
            {
                return side[id] == player;
            }

            void SetPointOrder(int id, UnitOrder order, float x, float z)
            {
                ResetMountOrders(id);
                orderState.SetPointOrder(id, order, x, z);
            }

            internal void QueuePointOrder(int id, UnitOrder order, float x, float z)
            {
                orderState.QueuePointOrder(id, order, x, z);
            }

            internal void QueueAttackGround(int id, float x, float z)
            {
                orderState.QueueAttackGround(id, x, z);
            }
            internal void QueueChase(int id, int targetId)
            {
                orderState.QueueChase(id, targetId);
            }

            public int QueuedCount(int id)
            {
                return queued[id].Count;
            }

            internal void ApplyDirectDamage(int id, int damageMhp, float now)
            {
                if (damageMhp > 0)
                    ApplyDamage(id, damageMhp, now);
            }

            // Fresh kill: vehicles may leave a wreck. P(hull) scales with
            // victim size (tanks often, buggies rarely) and falls to zero at
            // 100% overkill (excess == maxHp). Exact kills keep a small
            // nothing-left chance. The hull is just raised ground.
            internal void OnKilled(int id, int excessMhp, float now, AirEventKind airDeath = AirEventKind.Destroyed,
                AirContactResult contact = default)
            {
                if (domain[id] == DirectFireDomain.Infantry || !tracker.TryGet(id, out var u))
                    return;
                if (detonates[id])
                {
                    QueueAirWarhead(id, u, now, contact);
                    return;
                }
                // F-049 cookoff: a non-infantry unit that dies with propelled
                // ammunition still loaded detonates its largest explosive at
                // its center. The charge is queued and resolved after the
                // hitbox delete, so the dead unit cannot shield its own blast.
                // Like a detonating aircraft, this fires even for vaporized
                // (deleted) units. The wreck below is stamped only after the
                // cookoff resolves, so the fresh hull cannot shield it either.
                Cookoff pending = null;
                if (airWorld != null && airWorld.TryGetCookoffCharge(id, out var charge))
                {
                    var source = new PointCm((int)Math.Round(u.x * 100d), (int)Math.Round(u.z * 100d),
                        (int)Math.Round((BaseY(id) + TopHeightM(id) * 0.5f) * 100d));
                    pending = new Cookoff(id, source, charge, CookoffDudScope((ulong)airWorld.Tick, id), now);
                    cookoffs.Enqueue(pending);
                }
                if (IsAir(id) && !IsInside(id))
                    EmitAirEvent(id, airDeath, u);
                if (vaporize[id])
                    return;
                long remaining = SimFixed.RatioQ30(maxHp[id] - Math.Clamp(excessMhp, 0, maxHp[id]), maxHp[id]);
                long size = Math.Clamp(SimFixed.RatioQ30(maxHp[id], 250000),
                    SimFixed.OneQ30 / 10, SimFixed.OneQ30 * 4 / 5);
                if (simRng.NextQ30() < size * remaining / SimFixed.OneQ30)
                {
                    if (pending != null)
                    {
                        // The wreck is stamped after this victim's cookoff
                        // resolves so the fresh 1 m hull cannot shield it.
                        pending.Hull = true;
                        pending.HullX = u.x;
                        pending.HullZ = u.z;
                        pending.HullRadius = radius[id];
                    }
                    else terrain.AddHull(u.x, u.z, radius[id]);
                }
            }

            sealed class Cookoff
            {
                internal readonly int Id;
                internal readonly PointCm Source;
                internal readonly IndirectWeaponSettings Settings;
                internal readonly ulong Scope;
                internal readonly float Time;
                internal bool Hull;
                internal float HullX, HullZ, HullRadius;

                internal Cookoff(int id, PointCm source, IndirectWeaponSettings settings, ulong scope, float time)
                {
                    Id = id;
                    Source = source;
                    Settings = settings;
                    Scope = scope;
                    Time = time;
                }
            }

            readonly Queue<Cookoff> cookoffs = new Queue<Cookoff>();
            bool resolvingCookoffs;

            // Warhead unit ids dudded on the current tick, for the presenter
            // (dudded detonations show breakup without the flash). Cleared
            // every tick like AirEvents; never checkpointed.
            internal readonly List<int> dudWarheads = new List<int>();

            internal IReadOnlyList<int> DudWarheads => dudWarheads;

            // Flash radius for the presenter, matching the indirect visual
            // scale: yield-derived when the charge has one, else the lethal
            // radius with a 2 m floor.
            static float CookoffRadiusM(IndirectWeaponSettings settings) =>
                settings.ExplosiveYieldGrams > 0
                    ? Math.Max(2f, 7f * MathF.Pow(settings.ExplosiveYieldGrams / 950f, 1f / 3f))
                    : Math.Max(2f, settings.LethalUm / 1000000f);

            // F-049: resolve every queued cookoff after the victims have left
            // the hitbox index, same tick they died. Dead units already fail
            // the blast geometry's alive check, so the queue mainly orders
            // chained cookoffs after their victims. Reentrant: nested kills
            // queue while draining and the outer loop picks them up.
            internal void ResolveCookoffs()
            {
                if (airWorld == null || resolvingCookoffs || cookoffs.Count == 0)
                    return;
                resolvingCookoffs = true;
                try
                {
                    ExplosionScene scene = null;
                    while (cookoffs.TryDequeue(out var cookoff))
                    {
                        bool dud = RollExplosiveDud(airWorld.Seed, cookoff.Scope);
                        if (dud)
                            airWorld.LogDud((long)airWorld.Tick, DudCause.Cookoff, cookoff.Id, cookoff.Scope);
                        else
                        {
                            scene ??= new ExplosionScene(airWorld, terrain);
                            scene.Resolve(cookoff.Source, cookoff.Settings.Equations, cookoff.Scope, cookoff.Time, dud: false);
                            phase.cookoffs.Add(new CookoffEvent
                            {
                                unitId = cookoff.Id,
                                x = cookoff.Source.X / 100f,
                                y = cookoff.Source.Z / 100f,
                                z = cookoff.Source.Y / 100f,
                                radiusM = CookoffRadiusM(cookoff.Settings)
                            });
                        }
                        if (cookoff.Hull)
                            terrain.AddHull(cookoff.HullX, cookoff.HullZ, cookoff.HullRadius);
                    }
                }
                finally
                {
                    resolvingCookoffs = false;
                }
            }

            // Critical roll on dropping below 25%: on fire / smoking (empty:
            // no signatures yet) / weapon spot 1 broken / blind / mute (both
            // skipped: those systems don't exist) / lucky (immune, persists).
            internal void RollCritical(int id)
            {
                long roll = simRng.NextQ30() * 6 / SimFixed.OneQ30;
                if (roll == 0)
                    onFire[id] = true;
                else if (roll == 2)
                    brokenSlot1[id] = true;
                else if (roll == 5)
                    lucky[id] = true;
            }

            void LogShot(GameplayShot shot, long distanceMm)
            {
                FiredShot f;
                var s = shot.ToLegacyRay();
                f.ox = s.ox;
                f.oy = s.oy;
                f.oz = s.oz;
                f.dx = s.dx;
                f.dy = s.dy;
                f.dz = s.dz;
                f.dist = distanceMm / 1000f;
                f.damage = shot.Damage;
                f.domain = shot.Domain;
                f.weaponId = shot.WeaponId;
                f.shooterId = shot.ShooterId;
                f.weaponSlot = shot.WeaponSlot;
                phase.fired.Add(f);
            }

            internal void Act(int id, ref TrackedUnit u, float dt, float now)
            {
                if (isAir[id])
                {
                    AirAct(id, ref u, dt, now);
                    return;
                }
                movementFractionQ[id] = 0;
                var g = terrain.HeightAt((int)u.x, (int)u.z);
                combatMemory.NoteGround(id, g * 100, phase.nowUs);
                tracker.Stop(id);
                if (locomotion[id] == LocomotionClass.Leg)
                {
                    if (UpdateInfantryHeight(id, ref u, g, dt, now))
                        return;
                }
                else
                    SetBaseY(id, g);
                orderState.AdvanceOrder(this, id, ref u, dt, now);
            }

            const int TrenchExposureCm = 36;

            bool UpdateInfantryHeight(int id, ref TrackedUnit u, int ground, float dt, float now)
            {
                ref var order = ref orders[id];
                float baseY = BaseY(id);
                int rim = RimHeight(u.x, u.z);
                bool inTrench = rim - ground >= 2;
                bool climbingOut = !inTrench && order.trenchChecked && baseY < ground;
                if (!inTrench && !climbingOut)
                    order.trenchChecked = false;

                bool attackCheck = inTrench && order.order == UnitOrder.AttackMove &&
                    (order.trenchChecked || LeavesTrench(u, order, rim));
                bool risingToFire = inTrench && (order.order == UnitOrder.Idle || attackCheck);
                float target = ground;
                if (risingToFire)
                    target = Math.Max(ground, rim + TrenchExposureCm / 100f - heightUm[id] / 1000000f);
                else if (inTrench && baseY > ground && order.order != UnitOrder.HoldFire &&
                    (order.order != UnitOrder.Move || LeavesTrench(u, order, rim)))
                    target = baseY;

                // Always start the climb from the last simulated height.
                SetBaseY(id, baseY + Math.Clamp(target - baseY, -dt, dt));
                TrackStance(id, ref u, now, inTrench);
                if (climbingOut)
                {
                    // Complete the exit before going back to ordinary attack-move acquisition.
                    Travel(id, ref u, order.destX, order.destZ, dt, now);
                    return true;
                }
                if (!risingToFire)
                    return false;

                bool atFiringHeight = Math.Abs(BaseY(id) - target) < 0.005f;
                if (!attackCheck)
                {
                    if (!atFiringHeight)
                        Decelerate(id, ref u, dt, now);
                    return !atFiringHeight;
                }

                if (atFiringHeight && order.trenchChecked && !EngageFromTrench(id, ref u, dt, now))
                {
                    Travel(id, ref u, order.destX, order.destZ, dt, now);
                    return true;
                }

                speedMmPerSec[id] = 0;
                if (atFiringHeight && !order.trenchChecked)
                {
                    order.trenchChecked = true;
                    EngageFromTrench(id, ref u, dt, now);
                }
                return true;
            }

            bool LeavesTrench(TrackedUnit unit, OrderState order, int rim)
            {
                if (terrain.HeightAt((int)order.destX, (int)order.destZ) > rim - 2)
                    return true;
                float dx = order.destX - unit.x, dz = order.destZ - unit.z;
                float length = MathF.Sqrt(dx * dx + dz * dz);
                return length > ArrivalM && terrain.RayTerrain(unit.x, rim - 1.99f, unit.z,
                    dx / length, 0f, dz / length, length, out _);
            }

            bool EngageFromTrench(int id, ref TrackedUnit unit, float dt, float now)
            {
                bool engaged = false;
                int exclude = tracker.SlotOf(id);
                for (int slot = 0; slot < MaxSlots; slot++)
                {
                    if (!SlotLive(id, slot) || !SelectDirect(id, slot, unit, MayTurnHull(id, slot), out int target))
                        continue;
                    if (slot == PrimarySlot(id)) engaged = true;
                    if (slot == PrimarySlot(id)) FaceSelectedAim(id, slot, ref unit, false, dt);
                    if (!Sprinting(id, now))
                        TryFireDirect(id, id * MaxSlots + slot, exclude, unit, mountAim[id * MaxSlots + slot], false);
                }
                return engaged;
            }

            // Idle and Hold Fire keep the ground hull facing in place.
            internal void IdleAct(int id, ref TrackedUnit u, float dt, float now)
            {
                Decelerate(id, ref u, dt, now);
                FireAll(id, ref u, dt, now, idle: true);
            }

            internal void HoldFireAct(int id, ref TrackedUnit u, float dt, float now)
            {
                Decelerate(id, ref u, dt, now);
            }

            internal void AttackMoveAct(int id, ref TrackedUnit u, float dt, float now)
            {
                int primary = PrimarySlot(id);
                bool direct = primary >= 0 && SlotLive(id, primary);
                int target = -1;
                bool due;
                if (direct)
                    due = EvaluationDue(id, primary, primary);
                else if (primary >= 0 && airWorld.indirectWeapons != null)
                    due = airWorld.indirectWeapons.IsReady(id, primary, phase.nowUs / 1000L) ||
                        (((long)airWorld.Tick + id * 31L + primary) & 3) == 0;
                else
                    due = true;
                bool holding;
                if (!due)
                    // Off ticks reuse the retained mount target so the unit
                    // keeps steering toward its last selection instead of
                    // resuming travel on a stale holding flag from a prior order.
                    holding = RetainedAttackMoveTarget(id, primary);
                else
                    holding = direct ? SelectDirect(id, primary, u, true, out target)
                        : primary >= 0 && airWorld.indirectWeapons?.HasAttackMoveTarget(id, u) == true;
                orders[id].holding = holding;
                if (!holding)
                {
                    Travel(id, ref u, orders[id].destX, orders[id].destZ, dt, now);
                    FireAll(id, ref u, dt, now, skip: primary);
                    return;
                }
                Decelerate(id, ref u, dt, now);
                if (direct)
                {
                    FaceSelectedAim(id, primary, ref u, frontalArmor[id], dt);
                    if (!Sprinting(id, now))
                        TryFireDirect(id, id * MaxSlots + primary, tracker.SlotOf(id), u,
                            mountAim[id * MaxSlots + primary], true);
                }
                FireAll(id, ref u, dt, now, skip: primary);
            }

            bool RetainedAttackMoveTarget(int id, int primary)
            {
                if (primary < 0) return false;
                long stored = mountTarget[id * MaxSlots + primary];
                if (stored > 0)
                {
                    int target = (int)stored - 1;
                    return IsAlive(target) && !IsInside(target);
                }
                if (stored < -1)
                    return airWorld.buildingRayBoxes != null &&
                        airWorld.buildingRayBoxes.ContainsKey((uint)(-stored - 1));
                return false;
            }

            void FaceSelectedAim(int id, int slot, ref TrackedUnit unit, bool face, float dt)
            {
                var aim = mountAim[id * MaxSlots + slot];
                float x = aim.X / 1000000f, z = aim.Z / 1000000f;
                if (face || !PrimaryBearsOnPoint(id, ref unit, x, z))
                    FacePoint(id, ref unit, x, z, dt);
            }

            bool PrimaryBearsOnPoint(int id, ref TrackedUnit u, float tx, float tz)
            {
                int primary = PrimarySlot(id);
                if (primary < 0 || !SlotLive(id, primary))
                    return false;
                var mount = directMounts[id * MaxSlots + primary];
                float rel = WrapPi(MathF.Atan2(tx - u.x, tz - u.z) - (u.yaw + Radians(mount.Offset)));
                // A mount that cannot slew (or has no arc) is hull-aimed: the
                // turret snaps to the hull line, so only an aligned hull bears.
                float allow = (mount.YawRate <= 0 || mount.HalfArc <= 0)
                    ? AimEpsilonRad
                    : Radians(mount.HalfArc) + AimEpsilonRad;
                return rel <= allow && rel >= -allow;
            }

            internal void ChaseAct(int id, ref TrackedUnit u, float dt, float now)
            {
                var st = orders[id];
                var tid = st.targetId;
                TrackedUnit t;
                if (tid < 0 || !IsAlive(tid) || IsInside(tid) || !tracker.TryGet(tid, out t))
                {
                    Decelerate(id, ref u, dt, now);
                    FinishOrder(id);
                    return;
                }
                var dx = t.x - u.x;
                var dz = t.z - u.z;
                var holdAt = PrimaryRange(id) * ChaseHoldFraction;
                if (dx * dx + dz * dz > holdAt * holdAt)
                {
                    float shootingRange = indirectRange[id] > 0f ? indirectRange[id] : MaxRangeOf(id);
                    Steer(id, ref u, t.x, t.z, dt, now, stoppingRadius: holdAt, sprintRange: shootingRange);
                }
                else
                {
                    if (RepositionForOrder(id, ref u, tid, UnitAim(tid, t), dt, now))
                    {
                        FireAt(id, ref u, tid, dt, now);
                        return;
                    }
                    // F-045: the hull only turns for a frontal-armor tank
                    // facing its targeted enemy, or when the primary mount
                    // cannot bear (explicit Chase still fires every slot).
                    Decelerate(id, ref u, dt, now);
                    if (PrimarySlot(id) >= 0 && (frontalArmor[id] || !PrimaryBearsOnPoint(id, ref u, t.x, t.z)))
                        FaceTarget(id, ref u, tid, dt);
                }
                FireAt(id, ref u, tid, dt, now);
            }

            internal void AttackGroundAct(int id, ref TrackedUnit u, float dt, float now)
            {
                var st = orders[id];
                var dx = st.attackX - u.x;
                var dz = st.attackZ - u.z;
                var holdAt = PrimaryRange(id);
                if (dx * dx + dz * dz > holdAt * holdAt)
                {
                    Steer(id, ref u, st.attackX, st.attackZ, dt, now, stoppingRadius: holdAt);
                    return;
                }
                var point = AttackGroundAim(st.attackX, st.attackZ);
                if (RepositionForOrder(id, ref u, -1, point, dt, now))
                {
                    FireAtPoint(id, ref u, st.attackX, st.attackZ, dt, now);
                    return;
                }
                // F-045: the hull only turns when the primary mount cannot
                // bear on the ordered point.
                Decelerate(id, ref u, dt, now);
                if (PrimarySlot(id) >= 0 && !PrimaryBearsOnPoint(id, ref u, st.attackX, st.attackZ))
                    FacePoint(id, ref u, st.attackX, st.attackZ, dt);
                FireAtPoint(id, ref u, st.attackX, st.attackZ, dt, now);
            }

            // Take Cover: infantry stand in trenches to keep firing height
            // based on standing body size. On other terrain the local rise
            // and time since movement determine whether they kneel.
            void TrackStance(int id, ref TrackedUnit u, float now, bool inTrench)
            {
                if (inTrench)
                    Stand(id, now);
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
                if (inTrench || now - lastMovedAt[id] < KneelStillS)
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

            // Logical base height (terrain for vehicles; eased + sit offset
            // for infantry). Views sync to this, not to raw terrain.
            public float BaseY(int id)
            {
                return nativePositions != null ? nativePositions.BaseY(id) : groundY[id];
            }

            void SetBaseY(int id, float height)
            {
                if (nativePositions != null)
                    nativePositions.SetBaseY(id, height);
                else
                    groundY[id] = height;
            }

            void TryAutocastSprint(int id, float now, double remainingDistanceCm)
            {
                if (SprintAutocast.ShouldActivate(!sprintAutocastOff[id],
                    CanSprint(id) && IsGameplayInfantry(id) && now >= sprintReadyAt[id], remainingDistanceCm))
                    TryStartSprint(id, now);
            }

            bool CanSprint(int id) => !isAir[id] && locomotion[id] == LocomotionClass.Leg;

            internal bool TryStartSprint(int id, float now)
            {
                if (!CanSprint(id) || now < sprintReadyAt[id]) return false;
                sprintUntil[id] = now + SprintDurS;
                sprintReadyAt[id] = now + SprintCooldownS;
                return true;
            }

            internal bool SetSprintAutocast(int id, bool enabled)
            {
                if (!CanSprint(id)) return false;
                sprintAutocastOff[id] = !enabled;
                return true;
            }

            internal bool TryGetSprint(int id, float now, out AbilityState state)
            {
                state = default;
                if (!IsAlive(id) || IsRiding(id) || !CanSprint(id)) return false;
                float cooldown = Math.Max(0f, sprintReadyAt[id] - now);
                state = new AbilityState(!sprintAutocastOff[id], Math.Max(0f, sprintUntil[id] - now),
                    cooldown, cooldown / SprintCooldownS);
                return true;
            }

            internal bool Sprinting(int id, float now) => now < sprintUntil[id];

            float TerrainSpeedFactor(int id, float x, float z)
            {
                var profile = terrain.SpeedProfileAt((int)x, (int)z);
                if (profile == MapData.ImpassableProfile || profile == MapData.DeepWaterProfile)
                    return 0f;
                return terrainSpeeds != null ? terrainSpeeds.Multiplier(profile, locomotion[id]) : 1f;
            }

            float EffSpeed(int id, float now, float terrainFactor, bool reverse)
            {
                float damageFactor = DmgSpeedMult(id);
                var speed = topSpeed[id] * damageFactor;
                var order = orders[id].order;
                if ((order == UnitOrder.PriorityMove || order == UnitOrder.Chase) && !Sprinting(id, now))
                {
                    var reduction = 0f;
                    for (var slot = 0; slot < MaxSlots; slot++)
                    {
                        var i = id * MaxSlots + slot;
                        if (phase.nowUs < directMounts[i].NextFireUs && SlotLive(id, slot))
                            reduction = Math.Max(reduction, directMounts[i].SpeedReductionQ / (float)SimFixed.OneQ30);
                    }
                    speed = Math.Max(0f, speed - reduction);
                }
                if (reverse)
                    speed = Math.Min(speed, reverseSpeed[id] * damageFactor);
                if (locomotion[id] == LocomotionClass.Leg)
                {
                    if (Sprinting(id, now))
                        speed *= SprintMultiplier;
                    // Half pace for 1s after standing.
                    if (now - stoodAt[id] < StoodSlowS)
                        speed *= 0.5f;
                }
                return speed * terrainFactor;
            }

            // Damaged: below 50% speed x0.75 and sigma x1.25; below 25%
            // speed x0.5 and sigma x1.5. Lucky units ignore all of it.
            float DmgSpeedMult(int id)
            {
                if (lucky[id])
                    return 1f;
                if (BelowCritical(id))
                    return 0.5f;
                if (2L * hp[id] < maxHp[id])
                    return 0.75f;
                return 1f;
            }

            int DmgSigmaPercent(int id)
            {
                if (lucky[id]) return 100;
                if (BelowCritical(id)) return 150;
                return 2L * hp[id] < maxHp[id] ? 125 : 100;
            }

            internal long EffTopUm(int id) => IsExteriorRider(id) || kneeling[id] ? 1000000L : heightUm[id];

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
                if (remaining > FaceEpsilonRad && turnRadius[id] > 0f && movementFractionQ[id] == 0)
                {
                    float creep = topSpeed[id] * TerrainSpeedFactor(id, u.x, u.z) * CreepFraction;
                    AdvanceAlongHeading(ref u, creep * 1000d, dt);
                }
                tracker.CommitPose(u);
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

            internal float MaxRangeOf(int id)
            {
                var best = 0f;
                for (var s = 0; s < MaxSlots; s++)
                {
                    var r = SlotRange(id, s);
                    if (r > best)
                        best = r;
                }
                return best;
            }

            float PrimaryRange(int id)
            {
                int primary = PrimarySlot(id);
                return primary < 0 ? 0f : SlotLive(id, primary) ? SlotRange(id, primary) :
                    (airWorld.indirectWeapons?.MountRangeMm(id, primary) ?? 0L) / 1000f;
            }

            float SlotRange(int id, int slot)
            {
                return directMounts[id * MaxSlots + slot].RangeMm / 1000f;
            }

            bool SlotLive(int id, int slot)
            {
                if (WeaponBroken(id, slot))
                    return false;
                var i = id * MaxSlots + slot;
                return directMounts[i].RangeMm > 0 && dmg[i] > 0 && directMounts[i].PeriodUs > 0;
            }

            bool EvaluationDue(int id, int slot, int primary) =>
                phase.nowUs >= directMounts[id * MaxSlots + slot].NextFireUs ||
                (((long)airWorld.Tick + id * 31L + slot) & 3) == 0;

            // All mounts on one idle unit share a phase. Adjacent IDs occupy
            // different phases, with every phase covered in each block of 40.
            internal bool IdleWeaponCheckDue(int id) =>
                ((long)airWorld.Tick + id * 31L) % (4 * SimMath.TickRate) == 0;

            internal void FireAll(int id, ref TrackedUnit u, float dt, float now, int skip = -1,
                bool idle = false, int selectedSlot = -1)
            {
                // F-036: landing removes weapon use.
                if (AirWeaponsLocked(id) || Sprinting(id, now))
                    return;
                bool idleDue = idle && IdleWeaponCheckDue(id);
                int primary = idle ? -1 : PrimarySlot(id);
                var exclude = tracker.SlotOf(id);
                for (var s = 0; s < MaxSlots; s++)
                {
                    int i = id * MaxSlots + s;
                    if (s == skip || (idle && !idleDue && mountTarget[i] == 0) || !SlotLive(id, s)) continue;
                    bool due = idle ? idleDue : EvaluationDue(id, s, primary);
                    if (due && s != selectedSlot && !SelectDirect(id, s, u, false, out _)) continue;
                    // Retained aim can drive traverse between Idle checks.
                    if (mountTarget[i] != 0)
                        TryFireDirect(id, i, exclude, u, mountAim[i], checkRange: s == selectedSlot,
                            allowLaunch: !idle || due);
                }
            }

            // Explicit target (chase): every live slot engages it, bypassing
            // auto-acquisition filters entirely (user override wins).
            void FireAt(int id, ref TrackedUnit u, int target, float dt, float now)
            {
                if (AirWeaponsLocked(id) || Sprinting(id, now))
                    return;
                TrackedUnit t;
                if (!tracker.TryGet(target, out t))
                    return;
                int primary = PrimarySlot(id);
                var exclude = tracker.SlotOf(id);
                for (var s = 0; s < MaxSlots; s++)
                {
                    if (!SlotLive(id, s))
                        continue;
                    var i = id * MaxSlots + s;
                    if (EvaluationDue(id, s, primary))
                    {
                        using var timing = new TargetTiming(airWorld);
                        var muzzle = DirectMuzzle(id, u, i);
                        mountTarget[i] = AimAtUnit(id, s, u, t, muzzle, MayTurnHull(id, s), out mountAim[i]) ? target + 1 : 0;
                    }
                    if (mountTarget[i] == target + 1) TryFireDirect(id, i, exclude, u, mountAim[i], true);
                }
            }

            WeaponPoint AttackGroundAim(float x, float z) =>
                new WeaponPoint(UmRound(x), terrain.HeightAt((int)x, (int)z) * 1000000L + 500000L, UmRound(z));

            void FireAtPoint(int id, ref TrackedUnit u, float px, float pz, float dt, float now)
            {
                if (AirWeaponsLocked(id) || Sprinting(id, now))
                    return;
                int primary = PrimarySlot(id);
                var exclude = tracker.SlotOf(id);
                var aim = AttackGroundAim(px, pz);
                for (var s = 0; s < MaxSlots; s++)
                {
                    if (!SlotLive(id, s))
                        continue;
                    var i = id * MaxSlots + s;
                    if (EvaluationDue(id, s, primary))
                    {
                        using var timing = new TargetTiming(airWorld);
                        mountTarget[i] = ClearSample(id, s, -1, u, DirectMuzzle(id, u, i), aim, MayTurnHull(id, s)) ? -1 : 0;
                    }
                    if (mountTarget[i] == -1)
                        TryFireDirect(id, i, exclude, u, aim, true);
                }
            }

            public float VisualMountPitch(int id, int slot)
            {
                var mount = directMounts[id * MaxSlots + slot];
                return Radians(mount.HasPitchLimit ? Math.Clamp(mount.Pitch, mount.MinPitch, mount.MaxPitch) : mount.Pitch);
            }

            public float VisualMountYaw(int id, int slot, float hullYaw)
            {
                var mount = directMounts[id * MaxSlots + slot];
                long center = Angle(hullYaw) + mount.Offset;
                if (mount.HalfArc <= 0 || mount.YawRate <= 0)
                    return Radians(center);
                return Radians(center + Math.Clamp(WrapAngle(mount.Yaw - center), -mount.HalfArc, mount.HalfArc));
            }
        }
    }
}
