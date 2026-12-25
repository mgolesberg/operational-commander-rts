using System;
using OCP;
using System.Numerics;

namespace Sim.Core
{
    // Order guidance and the explicit runway profiles feed the fixed-tick flight integrator.
    public sealed partial class Simulation
    {
        public partial class GameplayUnits
        {
            internal Simulation airWorld;

            // F-036 altitude bands, meters AGL.
            internal const float BandLowMaxM = 3000f;
            internal const float BandMediumMaxM = 7500f;
            // Provisional preferred heights, meters AGL.
            internal const float PrefLowM = 250f;
            internal const float PrefMediumM = 1500f;
            internal const float PrefHighPracticalM = 5000f;
            internal const float PrefHighMaxM = 9000f;
            internal const float DefaultMinFlightM = 15f;
            internal const float DefaultTaxiMS = 5f;
            // OWA terminal dive bands: height above the aim point (m).
            internal const float OwaDiveHighM = 500f;
            internal const float OwaDiveMidM = 200f;
            const int OwaForecastTicks = 240;
            const int OwaMaxNoseDown = -89000000;
            internal const float TakeoffAssistDurationS = 2f;
            const float TakeoffAssistMinLiftMS2 = 40f;
            internal const float EdgeMarginM = 300f;
            internal const float EdgeMarginFraction = 0.15f;
            internal const int AirCheckInterval = 3;

            readonly bool[] isAir;
            readonly AirMovementClass[] airClass;
            readonly bool[] detonates;
            readonly bool[] warheadCanTargetAir;

            internal bool IsDetonating(int id) => detonates[id];
            internal bool CanDiveAtAircraft(int id) => warheadCanTargetAir[id];
            bool CanDiveAt(int id, int target) => warheadCanTargetAir[id] || !IsAircraftTarget(target);
            readonly bool[] takeoffAssist;
            readonly bool[] gravityCapable;
            internal readonly PreferredHeight[] prefHeight;
            readonly float[] minFlightM;
            readonly float[] maxHeightM;
            readonly float[] minLandM;
            readonly float[] minTakeoffM;
            readonly int[] warheadBlast;
            readonly int[] warheadFrag;
            readonly int[] warheadLethalCm;
            readonly int[] warheadCasualtyCm;
            readonly int[] warheadForwardReachCm;
            readonly int[] warheadMaxDirectMhp;
            readonly int[] hardpoints;
            readonly float[] minSpeedMS;
            readonly float[] taxiMS;
            readonly FlightMotion[] flight;
            readonly FlightLimits[] flightLimits;
            readonly OwaApproach[] owaApproaches;
            readonly byte[] airCheckPhase;
            AirControl flightControl;
            float forecastFlightFloor;

            struct AirControl
            {
                internal float Bearing, Speed, VerticalSpeed;
                internal bool Face, OwaTerminal, GroundProfile;
                internal float OrbitYawRate;
                internal int OwaPitch;
            }

            struct OwaApproach
            {
                internal byte Angle;
                internal int Target, Pitch, Speed;
                internal float X, Z, SetupAltitude, ExtensionX, ExtensionZ;
                internal bool Deck, Committed, Extending;
            }

            struct OwaIntercept
            {
                internal int Pitch, Speed;
                internal float Angle;
                internal bool Reachable, LastChance, FallsShort, Blocked;
            }

            const float GravityMS2 = FlightMotion.Gravity * SimMath.TickRate / 1000f;

            readonly bool[] landed;
            readonly int[] orbitSide;
            readonly bool[] vaporize;
            readonly float[] boostUntil;
            readonly AirLandingPlan[] landings;
            readonly AirHoldPoint[] airHoldPoints;

            struct AirHoldPoint
            {
                internal bool Set;
                internal float X, Z;
            }

            internal static AltitudeBand BandForAltitude(float aglM) =>
                aglM <= BandLowMaxM ? AltitudeBand.Low :
                aglM <= BandMediumMaxM ? AltitudeBand.Medium : AltitudeBand.High;

            internal static byte OwaDiveAngle(float heightAboveAim) =>
                heightAboveAim > OwaDiveHighM ? (byte)60 : heightAboveAim > OwaDiveMidM ? (byte)45 : (byte)15;

            internal bool IsAir(int id) => (uint)id < (uint)maxUnits && isAir[id];
            internal bool IsLanded(int id) => (uint)id < (uint)maxUnits && landed[id];
            internal bool CanLand(int id) => IsAir(id) && minLandM[id] >= 0f;
            internal bool IsLandingFinal(int id) => IsAir(id) && landings[id].Duration > 0f;
            internal bool AirWeaponsLocked(int id) => IsAir(id) && (landed[id] || orders[id].order == UnitOrder.Land);
            internal void ResetLandingApproach(int id) => landings[id] = default;
            internal void ResetOwaApproach(int id) => owaApproaches[id] = default;

            internal static byte PickAirCheckPhase(ulong seed, int id)
            {
                // Each aircraft has a stable stream independent of the combat RNG.
                var random = new Pcg32(seed, 0x41495200UL + (uint)id);
                return (byte)(random.Next() % AirCheckInterval);
            }

            bool AirCheckDue(int id) => airWorld.Tick % AirCheckInterval == airCheckPhase[id];

            void CaptureIdlePoint(int id, float x, float z)
            {
                airHoldPoints[id] = new AirHoldPoint { Set = true, X = x, Z = z };
                var order = orders[id];
                order.destX = x;
                order.destZ = z;
                orders[id] = order;
                orbitSide[id] = 0;
            }

            internal void SetAirHold(int id)
            {
                if (!airHoldPoints[id].Set && tracker.TryGet(id, out var unit))
                    airHoldPoints[id] = new AirHoldPoint { Set = true, X = unit.x, Z = unit.z };
                var point = airHoldPoints[id];
                SetPointOrder(id, UnitOrder.HoldFire, point.X, point.Z);
                orbitSide[id] = 0;
            }

            internal bool TryGetAirHoldPoint(int id, out float x, out float z)
            {
                if ((uint)id < (uint)maxUnits && isAir[id] && airHoldPoints[id].Set)
                {
                    x = airHoldPoints[id].X;
                    z = airHoldPoints[id].Z;
                    return true;
                }
                x = z = 0f;
                return false;
            }

            internal float AirAGL(int id, TrackedUnit u) => BaseY(id) - terrain.HeightAt((int)u.x, (int)u.z);

            internal AltitudeBand AirBand(int id, TrackedUnit u) => BandForAltitude(AirAGL(id, u));

            internal float PitchOf(int id) => flight[id].Pitch * FlightMotion.RadiansPerMicrodegree;
            internal float RollOf(int id) => -flight[id].Roll * FlightMotion.RadiansPerMicrodegree;
            float VerticalMS(int id) => flight[id].Velocity.Z / 1000f;
            Vector3 AirVelocity(int id)
            {
                var v = flight[id].Velocity;
                return new Vector3(v.X, v.Z, v.Y) / 1000f;
            }

            void SetAirVelocity(int id, float x, float y, float z) =>
                flight[id].Velocity = new FlightVector(FlightLimits.ToVelocity(x),
                    FlightLimits.ToVelocity(z), FlightLimits.ToVelocity(y));

            void SetVerticalMS(int id, float speed)
            {
                var v = flight[id].Velocity;
                flight[id].Velocity = new FlightVector(v.X, v.Y, FlightLimits.ToVelocity(speed));
            }

            void PrepareFlightLimits(int id, bool wings, float stallSpeed) =>
                flightLimits[id] = new FlightLimits(airClass[id], wings, topSpeed[id], minSpeedMS[id],
                    stallSpeed, forwardAcceleration[id], rotRad[id]);

            internal float AirPrefAlt(int id)
            {
                float alt;
                switch (prefHeight[id])
                {
                    case PreferredHeight.AsLowAsPossible: alt = minFlightM[id]; break;
                    case PreferredHeight.Low: alt = PrefLowM; break;
                    case PreferredHeight.AsHighAsPractical: alt = PrefHighPracticalM; break;
                    case PreferredHeight.AsHighAsPossible: alt = PrefHighMaxM; break;
                    default: alt = PrefMediumM; break;
                }
                alt = Math.Max(alt, minFlightM[id]);
                if (maxHeightM[id] > 0f) alt = Math.Min(alt, maxHeightM[id]);
                return alt;
            }

            // Only deck (AsLowAsPossible) and Low track the terrain below.
            // Medium and above hold a stable MSL reference so bumps in the
            // ground underneath do not bob the aircraft.
            internal bool FollowsTerrain(int id) =>
                prefHeight[id] == PreferredHeight.AsLowAsPossible || AirPrefAlt(id) <= PrefLowM + 0.5f;

            bool IsDeckFlight(int id) =>
                prefHeight[id] == PreferredHeight.AsLowAsPossible && orders[id].order != UnitOrder.Land;

            internal bool IsForwardOnly(int id) => isAir[id] && airClass[id] == AirMovementClass.ForwardOnly;
            internal bool IsRotary(int id) => isAir[id] && airClass[id] != AirMovementClass.ForwardOnly;
            internal bool IsQuadPlus(int id) => isAir[id] && airClass[id] == AirMovementClass.QuadPlus;

            internal float BodyLengthM(int id)
            {
                long half = hitboxHalfLengthMm[id];
                if (half > 0) return half * 2f / 1000f;
                return Math.Max(0.5f, radius[id] * 2f);
            }

            internal float TopHeightM(int id) => EffTopUm(id) / 1000000f;

            void InitAir(int id, SpawnArgs a)
            {
                // The position registry can give this slot to a ground reinforcement.
                if (isAir[id])
                    airSlots.Remove(id);
                bool air = a.airClass != AirMovementClass.None;
                isAir[id] = air;
                airClass[id] = a.airClass;
                detonates[id] = air && a.detonates;
                warheadCanTargetAir[id] = a.warheadCanTargetAir;
                takeoffAssist[id] = air && a.takeoffAssist;
                gravityCapable[id] = air && a.gravityBombCapable;
                prefHeight[id] = a.preferredHeight;
                minFlightM[id] = air && a.minFlightHeightM > 0f ? a.minFlightHeightM : DefaultMinFlightM;
                maxHeightM[id] = air ? Math.Max(0f, a.maxHeightM) : 0f;
                float landingDistance = a.minLandingDistanceM ?? -1f;
                minLandM[id] = air && landingDistance >= 0f && !float.IsInfinity(landingDistance) ? landingDistance : -1f;
                minTakeoffM[id] = air ? Math.Max(0f, a.minTakeoffDistanceM) : 0f;
                warheadBlast[id] = Math.Max(0, a.warheadBlastMhp);
                warheadFrag[id] = Math.Max(0, a.warheadFragMhp);
                warheadLethalCm[id] = Math.Max(0, a.warheadLethalCm);
                warheadCasualtyCm[id] = Math.Max(0, a.warheadCasualtyCm);
                warheadForwardReachCm[id] = Math.Max(0, a.warheadForwardReachCm);
                warheadMaxDirectMhp[id] = Math.Max(0, a.warheadMaxDirectMhp);
                hardpoints[id] = Math.Max(0, a.hardpoints);
                minSpeedMS[id] = air && a.airClass == AirMovementClass.ForwardOnly ? Math.Max(0f, a.minSpeedMS) : 0f;
                taxiMS[id] = air && a.taxiSpeedMS > 0f ? a.taxiSpeedMS : DefaultTaxiMS;
                if (air) PrepareFlightLimits(id, a.wings, a.stallSpeedMS);
                flight[id] = default;
                if (air) flight[id].SetAttitude(FlightMotion.Angle(a.yaw), 0, 0);
                landed[id] = false;
                orbitSide[id] = 0;
                vaporize[id] = false;
                boostUntil[id] = 0f;
                landings[id] = default;
                airHoldPoints[id] = air ? new AirHoldPoint { Set = true, X = a.x, Z = a.z } : default;
                owaApproaches[id] = default;
                airAdvisories[id] = default;
                if (air)
                {
                    airCheckPhase[id] = PickAirCheckPhase(airWorld.Seed, id);
                    // Keep contact resolution in the same ID order as checkpoint restore.
                    airSlots.Insert(~airSlots.BinarySearch(id), id);
                    float ground = terrain.HeightAt((int)a.x, (int)a.z);
                    if (a.startLanded)
                    {
                        landed[id] = true;
                        SetBaseY(id, ground);
                    }
                    else
                    {
                        float alt = a.spawnAltM > 0f ? a.spawnAltM : minFlightM[id];
                        SetBaseY(id, ground + alt);
                        if (IsForwardOnly(id))
                            flight[id].Velocity = flight[id].Attitude.Nose.Scale(flightLimits[id].Minimum, SimFixed.OneQ30);
                    }
                }
            }

            // Select the order intent. AirIntegrate resolves edge and
            // separation advisories before rotating, applying forces and moving.
            internal void AirAct(int id, ref TrackedUnit u, float dt, float now)
            {
                float terrainH = terrain.HeightAt((int)u.x, (int)u.z);
                float pref = AirPrefAlt(id);
                float speed = CurrentSpeed(id);
                movementFractionQ[id] = topSpeed[id] > 0f
                    ? SimFixed.RatioQ30((int)Math.Min(speed * 1000d, 1000000000d), (int)(topSpeed[id] * 1000d))
                    : 0;
                var order = orders[id].order;
                flightControl = new AirControl { Bearing = u.yaw, Speed = IsForwardOnly(id) ? minSpeedMS[id] : 0f };
                airSteering = default;
                forecastFlightFloor = float.NegativeInfinity;
                if (order != UnitOrder.Land)
                    ResetLandingApproach(id);
                if (now < boostUntil[id])
                {
                    airAdvisories[id] = default;
                    AssistedTakeoff(id, ref u, dt, terrainH);
                    return;
                }
                if (landed[id])
                {
                    airAdvisories[id] = default;
                    LandedAct(id, ref u, dt, now, terrainH, order);
                    return;
                }
                if (order == UnitOrder.Board)
                {
                    airAdvisories[id] = default;
                    FinishOrder(id);
                    DecelerateAir(id, ref u, dt);
                    return;
                }
                bool acquire = order == UnitOrder.AttackMove ||
                    order == UnitOrder.Idle && queued[id].Count == 0 && (!detonates[id] || engageAny[id]) ||
                    order == UnitOrder.PriorityMove && detonates[id] && engageAny[id];
                int autoTarget = acquire ? AirAcquire(id, u, order == UnitOrder.Idle) : -1;
                // Use the advisory from the latest scheduled scan. Waypoint and
                // separation steering share a turn, while edge avoidance may
                // apply its own additional yaw/bank step.
                bool dive = detonates[id] &&
                    (order == UnitOrder.Chase || order == UnitOrder.AttackGround || autoTarget != -1);
                if (!dive)
                    ResetOwaApproach(id);
                if (IsLandingFinal(id))
                    airAdvisories[id] = default;
                else if (!dive)
                    UpdateAirAdvisory(id, u);
                if (order == UnitOrder.Land)
                {
                    AirLanding(id, ref u, dt, now);
                }
                else if (order == UnitOrder.Idle || order == UnitOrder.HoldFire)
                {
                    if (queued[id].Count > 0)
                    {
                        FinishOrder(id);
                        AirClimbToward(id, terrainH + pref, dt);
                        AirIntegrate(id, ref u, dt);
                        return;
                    }
                    if (autoTarget != -1)
                        AirEngage(id, ref u, autoTarget, dt, now, terrainH, pref);
                    else
                    {
                        AirHold(id, ref u, dt, now, terrainH, pref);
                        if (order == UnitOrder.Idle && !detonates[id])
                            FireAll(id, ref u, dt, now, skip: PrimarySlot(id), idle: true);
                    }
                }
                else if (order == UnitOrder.Move || order == UnitOrder.PriorityMove)
                {
                    if (autoTarget != -1)
                    {
                        AirEngage(id, ref u, autoTarget, dt, now, terrainH, pref);
                        return;
                    }
                    float dx = orders[id].destX, dz = orders[id].destZ;
                    if (AirTravel(id, ref u, dx, dz, pref, topSpeed[id], dt, now))
                    {
                        if (order == UnitOrder.Move && queued[id].Count == 0)
                        {
                            airHoldPoints[id] = new AirHoldPoint { Set = true, X = dx, Z = dz };
                            SetAirHold(id);
                        }
                        else
                            FinishOrder(id);
                        return;
                    }
                    if (order == UnitOrder.PriorityMove)
                        FireAll(id, ref u, dt, now);
                }
                else if (order == UnitOrder.AttackMove)
                {
                    if (autoTarget != -1)
                        AirEngage(id, ref u, autoTarget, dt, now, terrainH, pref);
                    else if (AirTravel(id, ref u, orders[id].destX, orders[id].destZ, pref, topSpeed[id], dt, now))
                    {
                        FinishOrder(id);
                        return;
                    }
                    else if (!detonates[id])
                        FireAll(id, ref u, dt, now, skip: PrimarySlot(id));
                }
                else if (order == UnitOrder.Chase)
                {
                    int target = orders[id].targetId;
                    TrackedUnit t;
                    if (!IsAlive(target) || IsInside(target) || detonates[id] && !CanDiveAt(id, target) ||
                        !tracker.TryGet(target, out t))
                    {
                        ResetOwaApproach(id);
                        DecelerateAir(id, ref u, dt);
                        FinishOrder(id);
                        return;
                    }
                    AirEngage(id, ref u, target, dt, now, terrainH, pref);
                }
                else if (order == UnitOrder.AttackGround)
                {
                    if (detonates[id])
                        AirDiveToTarget(id, ref u, orders[id].attackX,
                            terrain.HeightAt((int)orders[id].attackX, (int)orders[id].attackZ), orders[id].attackZ, dt);
                    else
                    {
                        float range = MaxRangeOf(id);
                        float dx = orders[id].attackX - u.x, dz = orders[id].attackZ - u.z;
                        if ((float)Math.Sqrt(dx * dx + dz * dz) <= Math.Max(range, ArrivalM))
                        {
                            var aim = AttackGroundAim(orders[id].attackX, orders[id].attackZ);
                            if (RepositionForOrder(id, ref u, -1, aim, dt, now, pref))
                            {
                                FireAtPoint(id, ref u, orders[id].attackX, orders[id].attackZ, dt, now);
                                return;
                            }
                            if (IsForwardOnly(id))
                                AirOrbitPoint(id, ref u, orders[id].attackX, orders[id].attackZ, pref, dt);
                            else
                            {
                                FaceAirBearing(MathF.Atan2(dx, dz));
                                AirHold(id, ref u, dt, now, terrainH, pref);
                            }
                            FireAtPoint(id, ref u, orders[id].attackX, orders[id].attackZ, dt, now);
                        }
                        else
                            AirTravel(id, ref u, orders[id].attackX, orders[id].attackZ, pref, topSpeed[id], dt, now);
                    }
                }
            }

            int AirAcquire(int id, TrackedUnit u, bool idle)
            {
                int primary = detonates[id] ? 0 : PrimarySlot(id);
                if (primary < 0 || !detonates[id] && !SlotLive(id, primary)) return -1;
                if ((idle && !IdleWeaponCheckDue(id)) ||
                    (!idle && !detonates[id] && !EvaluationDue(id, primary, primary)))
                {
                    // Keep steering toward the last selection between scans.
                    long stored = mountTarget[id * MaxSlots + primary];
                    if (stored < -1 && airWorld.buildingRayBoxes != null &&
                        airWorld.buildingRayBoxes.ContainsKey((uint)(-stored - 1))) return BuildingAim;
                    int targetId = (int)stored - 1;
                    return stored > 0 && IsAlive(targetId) && !IsInside(targetId) ? targetId : -1;
                }
                // The terminal payload uses the OWA's provisional 1000 m sensor radius.
                if (detonates[id])
                    return RetainPropelled(id, u, 0, 1000000L, warheadCanTargetAir[id]);

                return SelectDirect(id, primary, u, true, out int target) ? target : -1;
            }

            // Steady station-keeping: rotary hover, forward-only orbit.
            void AirHold(int id, ref TrackedUnit u, float dt, float now, float terrainH, float pref)
            {
                // Older saves can contain an idle order without a saved point.
                if (orders[id].order == UnitOrder.Idle && !airHoldPoints[id].Set)
                    CaptureIdlePoint(id, u.x, u.z);
                if (IsForwardOnly(id))
                    AirOrbitPoint(id, ref u, orders[id].destX, orders[id].destZ, pref, dt);
                else if (orders[id].order == UnitOrder.Idle || orders[id].order == UnitOrder.HoldFire)
                    AirTravel(id, ref u, orders[id].destX, orders[id].destZ, pref, topSpeed[id], dt, now);
                else
                {
                    AirBrakeTo(0f);
                    AirClimbToward(id, terrainH + pref, dt);


                    AirIntegrate(id, ref u, dt);
                }
            }

            // Engage a live target: detonates dive into it, the rest close
            // to range and fire while holding (rotary) or orbiting (forward).
            void AirEngage(int id, ref TrackedUnit u, int target, float dt, float now, float terrainH, float pref)
            {
                TrackedUnit t;
                float targetTop;
                if (target == BuildingAim)
                {
                    int slot = detonates[id] ? 0 : PrimarySlot(id);
                    if (slot < 0) return;
                    var aim = mountAim[id * MaxSlots + slot];
                    t = new TrackedUnit { x = aim.X / 1000000f, z = aim.Z / 1000000f };
                    targetTop = aim.Y / 1000000f;
                }
                else
                {
                    if (!tracker.TryGet(target, out t)) return;
                    targetTop = BaseY(target) + TopHeightM(target);
                }
                if (detonates[id])
                {
                    float aimY = target == BuildingAim ? targetTop : UnitAim(target, t).Y / 1000000f;
                    AirDiveToTarget(id, ref u, t.x, aimY, t.z, dt, target == BuildingAim ? -1 : target);
                    return;
                }
                float range = MaxRangeOf(id);
                float dx = t.x - u.x, dz = t.z - u.z;
                float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                float refGround = FollowsTerrain(id) ? terrainH : terrain.HeightAt((int)t.x, (int)t.z);
                bool closing = dist > Math.Max(range * 0.9f, ArrivalM);
                float wantY = refGround + pref;
                if (!IsDeckFlight(id))
                {
                    wantY = closing ? Math.Max(wantY, targetTop) : targetTop + 50f;
                }
                wantY = AirClampAlt(id, refGround, wantY);
                if (!closing && orders[id].order == UnitOrder.Chase &&
                    RepositionForOrder(id, ref u, target, UnitAim(target, t), dt, now, pref))
                {
                    FireAt(id, ref u, target, dt, now);
                    return;
                }
                if (closing)
                {
                    AirTravel(id, ref u, t.x, t.z, wantY - refGround, topSpeed[id], dt, now);
                }
                else if (IsForwardOnly(id))
                {
                    AirOrbitPoint(id, ref u, t.x, t.z, wantY - refGround, dt);
                }
                else
                {
                    AirBrakeTo(0f);
                    AirClimbToward(id, wantY, dt);
                    FaceAirBearing(MathF.Atan2(dx, dz));


                    AirIntegrate(id, ref u, dt);
                }
                if (orders[id].order == UnitOrder.Chase)
                    FireAt(id, ref u, target, dt, now);
                else if (orders[id].order == UnitOrder.Idle)
                    FireAll(id, ref u, dt, now, idle: true, selectedSlot: PrimarySlot(id));
                else
                    FireAll(id, ref u, dt, now);
            }

            // Chase and Attack Ground share the same setup and terminal pilot.
            void AirDiveToTarget(int id, ref TrackedUnit u, float px, float py, float pz, float dt, int target = -1)
            {
                var aim = new Vector3(px, py, pz);
                var start = new Vector3(u.x, BaseY(id), u.z);
                float dx = px - u.x, dz = pz - u.z;
                float distance = MathF.Sqrt(dx * dx + dz * dz);
                float bearing = MathF.Atan2(dx, dz);
                float headingError = Math.Abs(WrapPiLocal(bearing - u.yaw));
                float ground = terrain.HeightAt((int)u.x, (int)u.z);
                bool deck = IsDeckFlight(id);
                ref var plan = ref owaApproaches[id];
                if (plan.Angle == 0 || plan.Deck != deck || plan.Target != target ||
                    target < 0 && (plan.X != px || plan.Z != pz))
                {
                    float height = start.Y - py;
                    plan = new OwaApproach
                    {
                        Angle = OwaDiveAngle(deck ? 0f : height),
                        Target = target, X = px, Z = pz, SetupAltitude = start.Y, Deck = deck
                    };
                }

                float slope = MathF.Tan(plan.Angle * (MathF.PI / 180f));
                float speed = topSpeed[id];
                bool forward = IsForwardOnly(id);
                if (deck && IsQuadPlus(id))
                {
                    var surface = airWorld.GetSurface((int)(px * 100f), (int)(pz * 100f));
                    if (surface.SurfaceId != 0 && airWorld.TryGetTerrainFeature(surface.SurfaceId, out var feature) &&
                        feature.Kind == FeatureKind.Trench)
                    {
                        // Start braking before the lip so the quad has time
                        // to follow the drop and still point the nose at the aim.
                        const float trenchEntrySpeed = 6f;
                        float brakingRun = Math.Max(0f, distance - 6f);
                        float deceleration = Math.Max(1f, forwardAcceleration[id] * 0.3f);
                        speed = Math.Min(speed, MathF.Sqrt(trenchEntrySpeed * trenchEntrySpeed +
                            2f * deceleration * brakingRun));
                    }
                }
                if (plan.Extending && (flight[id].AvoidingEdge ||
                    Vector2.DistanceSquared(new Vector2(u.x, u.z), new Vector2(plan.ExtensionX, plan.ExtensionZ)) < 10000f))
                    plan.Extending = false;
                if (forward && !plan.Extending && AirCheckDue(id) && !flight[id].AvoidingEdge)
                {
                    var limits = flightLimits[id];
                    float pitchRate = Math.Max(0.1f, limits.Pitch / 1000000f * SimMath.TickRate);
                    float lead = speed * (85f / pitchRate + 4f);
                    if (headingError < 1.05f && (plan.Committed || distance <= 1.5f * Math.Max(0f, start.Y - py) / slope + lead))
                    {
                        int terminalSpeed = plan.Committed ? plan.Speed : limits.Top;
                        var intercept = FindOwaIntercept(id, start, aim, terminalSpeed, plan.Committed, plan.Pitch);
                        if (!plan.Committed && limits.Minimum > 0 && limits.Minimum < limits.Top &&
                            (!intercept.Reachable || intercept.Angle > plan.Angle + 1f))
                        {
                            var slowed = FindOwaIntercept(id, start, aim, limits.Minimum, false, 0);
                            intercept.FallsShort &= slowed.FallsShort;
                            if (slowed.Reachable && (!intercept.Reachable ||
                                Math.Abs(slowed.Angle - plan.Angle) < Math.Abs(intercept.Angle - plan.Angle)))
                                intercept = slowed;
                        }
                        if (intercept.Reachable)
                        {
                            // Wait while the forecast can still steepen to the selected profile.
                            // A legal intercept already steeper than requested is a late entry.
                            float entryAngle = plan.Angle - (plan.Angle == 15 && !deck ? 3f : 2f);
                            if (plan.Committed || start.Y <= py || intercept.LastChance || intercept.Angle >= entryAngle)
                            {
                                plan.Committed = true;
                                plan.Pitch = intercept.Pitch;
                                plan.Speed = intercept.Speed;
                            }
                        }
                        else if (plan.Committed && intercept.Blocked)
                            plan.Committed = false;
                        else if (!plan.Committed && intercept.FallsShort && headingError <= 0.35f)
                            ExtendOwaApproach(id, ref plan, aim, bearing, lead, slope);
                    }
                    else if (headingError >= 1.05f)
                    {
                        // The aim has passed outside the direct approach. Establish
                        // a new approach at the current altitude before trying again.
                        plan.Committed = false;
                    }
                }
                else if (!forward)
                {
                    float run = Math.Max(0f, start.Y - py) / slope;
                    plan.Committed = (plan.Committed || distance <= Math.Max(3f, run)) &&
                        OwaPathClear(id, start, aim, aim, 0f, 3f);
                }

                if (flight[id].AvoidingEdge)
                    plan.Committed = false;
                UpdateAirAdvisory(id, u, target, new Vector2(px, pz), maintainTerrainClearance: !plan.Committed);
                flightControl.Bearing = plan.Extending
                    ? InterceptBearing(id, u, plan.ExtensionX - u.x, plan.ExtensionZ - u.z)
                    : plan.Committed || !forward ? bearing : InterceptBearing(id, u, dx, dz);
                flightControl.Speed = forward && !plan.Committed && headingError > 0.35f
                    ? Math.Clamp(distance * TurnRateAt(id, CurrentSpeed(id)), minSpeedMS[id], speed) : speed;
                // A hovering quad can translate sideways before its nose has
                // turned. Align in place before accelerating on a short run.
                bool alignRotary = !forward && headingError > 0.2f && distance < 20f && CurrentSpeed(id) < 3f;
                if (alignRotary)
                {
                    flightControl.Face = true;
                    flightControl.Speed = 0f;
                }
                else if (plan.Committed && !forward)
                {
                    flightControl.Face = true;
                    float rise = py - start.Y - TopHeightM(id) * 0.5f;
                    float range = Math.Max(0.01f, MathF.Sqrt(distance * distance + rise * rise));
                    float closing = Math.Min(2f, speed / range);
                    flightControl.Speed = distance * closing;
                    // A body-center intercept can spend its vertical margin
                    // correcting for the slower descent response near contact.
                    flightControl.VerticalSpeed = rise * closing * (target >= 0 ? 1.25f : 1f);
                    // Let the rotor attitude track the intercept velocity
                    // until the final ticks, when the warhead needs to point
                    // at the aim to meet it on contact.
                    flightControl.OwaTerminal = range <= Math.Max(3f, AirVelocity(id).Length() * dt * 5f);
                    flightControl.OwaPitch = FlightMotion.Bearing((long)(rise * 1000f),
                        Math.Max(1L, (long)(distance * 1000f)));
                }
                else if (plan.Committed)
                {
                    flightControl.OwaTerminal = true;
                    flightControl.OwaPitch = plan.Pitch;
                    flightControl.Speed = plan.Speed / 1000f;
                }
                if (!plan.Committed)
                {
                    float approach = deck ? ground + minFlightM[id] : Math.Min(start.Y, plan.SetupAltitude);
                    AirClimbToward(id, AirClampAlt(id, ground, approach), dt);
                }
                AirIntegrate(id, ref u, dt);
            }

            void ExtendOwaApproach(int id, ref OwaApproach plan, Vector3 aim, float bearing, float lead, float slope)
            {
                // Continue through the aim and turn back from a waypoint
                // beyond the needed setup distance. This escapes a turn
                // circle that cannot contain a usable terminal entry.
                float margin = Math.Min(EdgeMarginM, EdgeMarginFraction * Math.Min(terrain.Width, terrain.Height)) + 100f;
                float turnRoom = MinOrbitM(id) * 1.5f;
                float wanted = Math.Max(0f, plan.SetupAltitude - aim.Y) / slope + lead + turnRoom;
                float best = 0f;
                for (int i = 0; i < 5; i++)
                {
                    float course = i == 0 ? bearing : (i - 1) * (MathF.PI * 0.5f);
                    float x = MathF.Sin(course), z = MathF.Cos(course);
                    float availableX = Math.Abs(x) < 0.001f ? float.PositiveInfinity
                        : ((x > 0f ? terrain.Width - margin : margin) - aim.X) / x;
                    float availableZ = Math.Abs(z) < 0.001f ? float.PositiveInfinity
                        : ((z > 0f ? terrain.Height - margin : margin) - aim.Z) / z;
                    float available = Math.Min(wanted, Math.Min(availableX, availableZ));
                    if (available <= best) continue;
                    best = available;
                    plan.ExtensionX = aim.X + x * available;
                    plan.ExtensionZ = aim.Z + z * available;
                }
                plan.Extending = best > 100f;
                if (plan.Extending && !plan.Deck && best < wanted)
                    plan.SetupAltitude = Math.Min(plan.SetupAltitude, aim.Y + Math.Max(0f, best - lead - turnRoom) * slope);
            }

            OwaIntercept FindOwaIntercept(int id, Vector3 start, Vector3 aim, int speed, bool committed, int previousPitch)
            {
                float dx = aim.X - start.X, dz = aim.Z - start.Z;
                float run = MathF.Sqrt(dx * dx + dz * dz);
                float xAxis = dx / Math.Max(0.01f, run), zAxis = dz / Math.Max(0.01f, run);
                float width = Math.Max(4f, BodyLengthM(id));
                var intercept = new OwaIntercept { Speed = speed };
                if (committed)
                {
                    float previousMiss = ForecastOwa(id, start, aim, run, xAxis, zAxis, previousPitch, speed,
                        true, out intercept.Angle, out float previousLateral);
                    if (Math.Abs(previousMiss) <= Math.Clamp(run * 0.001f, 0.02f, 0.3f) && previousLateral <= width)
                    {
                        intercept.Pitch = previousPitch;
                        intercept.Reachable = true;
                        return intercept;
                    }
                    intercept.Blocked = float.IsPositiveInfinity(previousMiss);
                }
                int down = OwaMaxNoseDown;
                int up = committed || start.Y <= aim.Y ? 45000000 : 0;
                float low = ForecastOwa(id, start, aim, run, xAxis, zAxis, down, speed, false, out float lowAngle, out _);
                float scanTravel = flight[id].Velocity.Length * (0.001f * AirCheckInterval / SimMath.TickRate);
                float scanDrop = scanTravel * MathF.Tan(Math.Clamp(lowAngle, 0f, 80f) * (MathF.PI / 180f));
                intercept.LastChance = -low <= scanDrop + 3f;
                intercept.FallsShort = low > 0f;
                if (intercept.FallsShort)
                    return intercept;
                // Solve for the pitch request whose projected path intersects
                // the target plane at the aim elevation.
                for (int i = 0; i < 12 && up - down > 20000; i++)
                {
                    int test = (down + up) / 2;
                    float error = ForecastOwa(id, start, aim, run, xAxis, zAxis, test, speed, false, out _, out _);
                    if (error < 0f) down = test;
                    else up = test;
                }
                intercept.Pitch = (down + up) / 2;
                float miss = ForecastOwa(id, start, aim, run, xAxis, zAxis, intercept.Pitch, speed,
                    true, out intercept.Angle, out float lateral);
                intercept.Blocked |= float.IsPositiveInfinity(miss);
                intercept.Reachable = Math.Abs(miss) <= 4f && lateral <= width;
                return intercept;
            }

            float ForecastOwa(int id, Vector3 start, Vector3 aim, float run, float xAxis, float zAxis,
                int pitch, int speed, bool checkTerrain, out float angle, out float lateral)
            {
                var motion = flight[id];
                var limits = flightLimits[id];
                var last = start;
                float along = 0f;
                int forecastTicks = Math.Min(OwaForecastTicks, Math.Abs(pitch - motion.Pitch) / Math.Max(1, limits.Pitch) + 85);
                for (int tick = 0; tick < forecastTicks; tick++)
                {
                    int yaw = FlightMotion.Angle(MathF.Atan2(aim.X - last.X, aim.Z - last.Z));
                    StepOwaForward(ref motion, limits, yaw, pitch, speed, false);
                    var v = motion.Velocity;
                    var next = last + new Vector3(v.X, v.Z, v.Y) * (0.001f / SimMath.TickRate);
                    float advance = (next.X - start.X) * xAxis + (next.Z - start.Z) * zAxis;
                    if (advance >= run)
                    {
                        var hit = Vector3.Lerp(last, next, Math.Clamp((run - along) / Math.Max(0.001f, advance - along), 0f, 1f));
                        return OwaForecastResult(id, aim, hit, last, v, checkTerrain, out angle, out lateral);
                    }
                    if (checkTerrain && !OwaPathClear(id, last, next, aim, run - advance, 0f))
                    {
                        angle = 0f;
                        lateral = float.PositiveInfinity;
                        return float.PositiveInfinity;
                    }
                    last = next;
                    along = advance;
                }

                // Once the pitch transient has settled, project the remaining
                // straight run. Recompute from the live state on the next scan.
                var velocity = motion.Velocity;
                float closing = (velocity.X * xAxis + velocity.Y * zAxis) / 1000f;
                float time = (run - along) / Math.Max(0.1f, closing);
                var end = last + new Vector3(velocity.X, velocity.Z, velocity.Y) * (time / 1000f);
                return OwaForecastResult(id, aim, end, last, velocity, checkTerrain, out angle, out lateral);
            }

            float OwaForecastResult(int id, Vector3 aim, Vector3 end, Vector3 last, FlightVector velocity,
                bool checkTerrain, out float angle, out float lateral)
            {
                angle = MathF.Atan2(-velocity.Z, MathF.Sqrt((float)velocity.X * velocity.X + (float)velocity.Y * velocity.Y))
                    * (180f / MathF.PI);
                lateral = new Vector2(aim.X - end.X, aim.Z - end.Z).Length();
                if (checkTerrain && !OwaPathClear(id, last, end, aim, 0f, 4f))
                    return float.PositiveInfinity;
                return end.Y - aim.Y;
            }

            bool OwaPathClear(int id, Vector3 start, Vector3 end, Vector3 aim, float remaining, float exempt)
            {
                float length = new Vector2(end.X - start.X, end.Z - start.Z).Length();
                int samples = Math.Max(1, (int)MathF.Ceiling(length * 2f));
                for (int i = 1; i <= samples; i++)
                {
                    float fraction = i / (float)samples;
                    if (remaining + (1f - fraction) * length <= exempt) break;
                    Vector3 p = Vector3.Lerp(start, end, fraction);
                    if (!terrain.InBounds((int)MathF.Floor(p.X), (int)MathF.Floor(p.Z)) ||
                        p.Y <= terrain.HeightAt((int)p.X, (int)p.Z))
                        return false;
                }
                if (airWorld.buildingRayIndex != null)
                {
                    float halfHeight = TopHeightM(id) * 0.5f;
                    var body = new AirBox(start + Vector3.UnitY * halfHeight, HitboxHalfWidth(id),
                        HitboxHalfLength(id), halfHeight, MathF.Atan2(end.X - start.X, end.Z - start.Z));
                    airWorld.buildingRayIndex.Query(FlightBounds(start, end, body.Radius), airBuildings);
                    foreach (uint key in airBuildings)
                    {
                        var building = BuildingAirBox(airWorld.buildingRayBoxes[key]);
                        bool aimInside = building.DistanceSquaredToCorner(aim) == 0f &&
                            Math.Abs(aim.Y - building.Center.Y) <= building.Height;
                        if (!aimInside && SweepAirBoxes(body, building, end - start, out _))
                            return false;
                    }
                }
                return true;
            }

            static void StepOwaForward(ref FlightMotion motion, FlightLimits limits, int yaw, int pitch,
                int speed, bool edge)
            {
                int turn = Math.Clamp(FlightMotion.Wrap(yaw - motion.Yaw), -limits.Yaw, limits.Yaw);
                int heading = FlightMotion.Wrap(motion.Yaw + turn);
                SimDirectAim.SinCosFull(heading, out long sx, out long cz);
                const long q = SimFixed.OneQ30;
                var v = motion.Velocity;
                int side = (int)(v.Length * (turn * FlightMotion.RadiansPerMicrodegree) -
                    (v.X * cz - v.Y * sx) / q / 22);
                int roll = Math.Clamp(FlightMotion.Bearing(side, FlightMotion.Gravity), -26000000, 26000000);
                motion.Turn(limits, yaw, pitch, roll, edge);
                // Bias the force request vertically as the nose slews. The
                // shared integrator projects it into the actual thrust cone.
                var request = motion.Attitude.Nose.Scale(limits.Thrust, q);
                int vertical = request.Z + Math.Clamp(pitch / 5000, -2 * FlightMotion.Gravity, 2 * FlightMotion.Gravity);
                motion.Apply(limits, new FlightVector(request.X + (int)(cz * side / q),
                    request.Y - (int)(sx * side / q), vertical), speed, false, preserveBrake: speed < limits.Top);
            }

            // Find the shorter of the two turn-then-straight approaches
            // that can reach the point at the aircraft's current turn radius.
            float InterceptBearing(int id, TrackedUnit unit, float dx, float dz)
            {
                float bearing = MathF.Atan2(dx, dz);
                if (Math.Abs(WrapPiLocal(bearing - unit.yaw)) < 0.07f) return bearing;
                float speed = Math.Max(minSpeedMS[id], CurrentSpeed(id));
                float radius = speed / TurnRateAt(id, speed) * 1.05f;
                float rightX = MathF.Cos(unit.yaw), rightZ = -MathF.Sin(unit.yaw);
                float bestCourse = bearing, bestLength = float.MaxValue;
                for (int turn = -1; turn <= 1; turn += 2)
                {
                    float x = dx - turn * rightX * radius;
                    float z = dz - turn * rightZ * radius;
                    float distance = MathF.Sqrt(x * x + z * z);
                    if (distance < radius) continue;
                    float straight = MathF.Sqrt(Math.Max(0f, distance * distance - radius * radius));
                    float course = MathF.Atan2(x, z) + turn * MathF.Atan2(radius, straight);
                    float arc = turn * WrapPiLocal(course - unit.yaw);
                    if (arc < 0f) arc += 2f * MathF.PI;
                    float length = radius * arc + straight;
                    if (length >= bestLength) continue;
                    bestLength = length;
                    // A long arc can wrap beyond the controller's shortest
                    // yaw delta, so explicitly start on the chosen side.
                    bestCourse = unit.yaw + turn * Math.Min(arc, MathF.PI * 0.5f);
                }
                return bestCourse;
            }

            // Travel toward a ground point at the given AGL. Returns true on arrival.
            bool AirTravel(int id, ref TrackedUnit u, float dx, float dz, float agl, float speed, float dt, float now)
            {
                float ox = dx - u.x, oz = dz - u.z;
                float dist = (float)Math.Sqrt(ox * ox + oz * oz);
                float arrival = IsForwardOnly(id) ? Math.Max(ArrivalM, MinOrbitM(id) * 0.35f) : ArrivalM;
                float bearing = MathF.Atan2(ox, oz);
                if (IsForwardOnly(id))
                {
                    flightControl.Bearing = InterceptBearing(id, u, ox, oz);
                    flightControl.Speed = Math.Min(speed, Math.Max(minSpeedMS[id], dist * TurnRateAt(id, CurrentSpeed(id))));
                }
                else
                {
                    // The local fastest approach accelerates toward the waypoint
                    // and reserves enough distance to brake through a thrust reversal.
                    float usable = Math.Max(1f, forwardAcceleration[id] * 0.3f);
                    float reversalTime = FlightMotion.QuarterTurn * FlightMotion.RadiansPerMicrodegree /
                        Math.Max(0.1f, rotRad[id]);
                    float lead = Math.Min(dist * 0.8f, reversalTime * CurrentSpeed(id));
                    float stop = MathF.Sqrt(2f * usable * Math.Max(0f, dist - lead - ArrivalM));
                    float limit = IsDeckFlight(id) ? Math.Min(speed, 24f) : speed;
                    float approach = Math.Min(limit, Math.Min(stop + 0.5f, dist * 1.1f));
                    SteerAirVelocity(bearing, approach, faceBearing: !IsQuadPlus(id));
                }
                float ground = terrain.HeightAt((int)u.x, (int)u.z);
                float refGround = FollowsTerrain(id) ? ground : terrain.HeightAt((int)dx, (int)dz);
                AirClimbToward(id, AirClampAlt(id, ground, refGround + agl), dt);
                AirIntegrate(id, ref u, dt);
                return dist <= arrival && (IsForwardOnly(id) || CurrentSpeed(id) <= 0.65f);
            }

            float TurnRateAt(int id, float speed)
            {
                var limits = flightLimits[id];
                float yawRate = limits.Yaw * FlightMotion.RadiansPerMicrodegree * SimMath.TickRate;
                // A 30 degree coordinated bank and at most 15 degrees of
                // thrust deflection bound the available lateral acceleration.
                float lateral = (limits.Wings ? GravityMS2 * 0.5f : 0f)
                    + limits.Thrust * (SimMath.TickRate / 1000f) * 0.258819f;
                return Math.Max(0.00001f, Math.Min(yawRate, lateral / Math.Max(1f, speed)));
            }

            internal float MinOrbitM(int id) => Math.Max(10f, minSpeedMS[id] / TurnRateAt(id, minSpeedMS[id]));

            // Hold a tangent and lead radial error from the current motion.
            void AirOrbitPoint(int id, ref TrackedUnit u, float cx, float cz, float agl, float dt)
            {
                float ox = cx - u.x, oz = cz - u.z;
                float dist = MathF.Sqrt(ox * ox + oz * oz);
                float bearing = dist > 0.01f ? MathF.Atan2(ox, oz) : u.yaw;
                if (orbitSide[id] == 0)
                {
                    float right = WrapPiLocal(bearing + MathF.PI * 0.5f - u.yaw);
                    float left = WrapPiLocal(bearing - MathF.PI * 0.5f - u.yaw);
                    orbitSide[id] = Math.Abs(right) <= Math.Abs(left) ? 1 : -1;
                }
                float loiter = Math.Max(minSpeedMS[id] * 1.2f, topSpeed[id] * 0.3f);
                float rate = TurnRateAt(id, loiter) * 0.88f;
                float radius = Math.Max(10f, loiter / rate);
                float off = MathF.PI * 0.5f - Math.Clamp((dist - radius) / radius, -0.8f, 0.8f);
                flightControl.Bearing = bearing + orbitSide[id] * off;
                flightControl.Speed = loiter;
                flightControl.OrbitYawRate = -orbitSide[id] * rate;
                float ground = terrain.HeightAt((int)u.x, (int)u.z);
                float refGround = FollowsTerrain(id) ? ground : terrain.HeightAt((int)cx, (int)cz);
                AirClimbToward(id, AirClampAlt(id, ground, refGround + agl), dt);
                AirIntegrate(id, ref u, dt);
            }

            float CurrentSpeed(int id)
            {
                var v = flight[id].Velocity;
                return new FlightVector(v.X, v.Y, 0).Length / 1000f;
            }

            internal float AirSpeed3D(int id) => flight[id].Velocity.Length / 1000f;

            void SteerAirVelocity(float bearing, float speed, bool faceBearing = true)
            {
                flightControl.Bearing = bearing;
                flightControl.Speed = speed;
                flightControl.Face = faceBearing;
            }

            void FaceAirBearing(float bearing)
            {
                flightControl.Bearing = bearing;
                flightControl.Face = true;
            }

            void TurnOnGround(int id, ref TrackedUnit unit, float bearing)
            {
                ref var motion = ref flight[id];
                int step = FlightMotion.Angle(rotRad[id] / SimMath.TickRate);
                int yawDelta = FlightMotion.Wrap(FlightMotion.Angle(bearing) - motion.Yaw);
                motion.SetAttitude(motion.Yaw + Math.Clamp(yawDelta, -step, step), 0, 0);
                unit.yaw = motion.Yaw * FlightMotion.RadiansPerMicrodegree;
                tracker.CommitPose(unit);
            }

            static float WrapPiLocal(float a)
            {
                while (a > MathF.PI) a -= MathF.PI * 2f;
                while (a <= -MathF.PI) a += MathF.PI * 2f;
                return a;
            }

            float ClimbAuthority(int id) => IsForwardOnly(id)
                ? Math.Max(0.6f, forwardAcceleration[id] * 0.17f)
                : Math.Max(1f, forwardAcceleration[id] * 0.75f);

            void AirClimbToward(int id, float wantY, float dt)
            {
                float dy = Math.Max(wantY, forecastFlightFloor) - BaseY(id);
                float climb = ClimbAuthority(id);
                float braking = dy >= 0f && IsRotary(id) ? GravityMS2 : climb;
                float step = braking * dt;
                float remaining = Math.Max(0f, Math.Abs(dy) - (IsDeckFlight(id) ? 0f : 0.05f));
                float stop = MathF.Sqrt(step * step + 2f * braking * remaining) - step;
                float maxClimb = IsForwardOnly(id) ? Math.Max(3f, CurrentSpeed(id) * 0.14f) : 40f;
                float maxSink = IsForwardOnly(id) ? Math.Max(4f, CurrentSpeed(id) * 0.30f) : 60f;
                flightControl.VerticalSpeed = Math.Clamp(dy * (IsForwardOnly(id) ? 0.45f : 1.4f),
                    -Math.Min(stop, maxSink), Math.Min(stop, maxClimb));
            }

            float AirClampAlt(int id, float terrainH, float wantY)
            {
                float floor = terrainH + minFlightM[id];
                if (maxHeightM[id] > 0f) return Math.Min(Math.Max(wantY, floor), terrainH + maxHeightM[id]);
                return Math.Max(wantY, floor);
            }

            void AirBrakeTo(float speed) => flightControl.Speed = speed;

            void DecelerateAir(int id, ref TrackedUnit u, float dt)
            {
                AirBrakeTo(IsForwardOnly(id) ? minSpeedMS[id] : 0f);
                AirIntegrate(id, ref u, dt);
            }

            void AirIntegrate(int id, ref TrackedUnit u, float dt)
            {
                ref var motion = ref flight[id];
                var limits = flightLimits[id];
                bool rotor = IsRotary(id) || flightControl.GroundProfile;
                if (flightControl.GroundProfile)
                {
                    // Explicit vertical landing is a runway-profile capability,
                    // including the legacy forward-only zero-length strip.
                    limits = new FlightLimits(AirMovementClass.QuadPlus, false, topSpeed[id], 0f, 0f,
                        forwardAcceleration[id], rotRad[id]);
                }
                bool edge = !flightControl.GroundProfile && ResolveEdgeCourse(id, u);
                float bearing = flightControl.Bearing;
                float speed = flightControl.Speed;
                if (motion.AvoidingEdge && !flightControl.GroundProfile)
                {
                    bearing = motion.EdgeBearing;
                    speed = rotor ? Math.Max(5f, Math.Min(topSpeed[id], 25f)) : minSpeedMS[id];
                }
                else if (!rotor)
                    bearing = SteerAirBearing(bearing);

                int course = FlightMotion.Angle(WrapPiLocal(bearing));
                if (!rotor && flightControl.OwaTerminal && !motion.AvoidingEdge)
                {
                    StepOwaForward(ref motion, limits, course, flightControl.OwaPitch,
                        Math.Clamp(FlightLimits.ToVelocity(speed), 0, limits.Top), edge);
                    AdvanceFlight(id, ref u);
                    return;
                }
                SimDirectAim.SinCosFull(course, out long sin, out long cos);
                long q = SimFixed.OneQ30;
                // Reserve part of the total velocity limit for the requested climb.
                int goalSpeed = Math.Clamp(FlightLimits.ToVelocity(speed), 0, limits.Top);
                int goalUp = Math.Clamp(FlightLimits.ToVelocity(flightControl.VerticalSpeed), -limits.Top, limits.Top);
                int horizontalCap = (int)SimBallistics.ISqrt((ulong)((long)limits.Top * limits.Top - (long)goalUp * goalUp));
                int horizontalGoal = Math.Min(goalSpeed, horizontalCap);
                var goal = new FlightVector((int)(sin * horizontalGoal / q), (int)(cos * horizontalGoal / q), goalUp);
                int yaw = !rotor || flightControl.Face ? course : motion.Yaw;
                FlightVector thrust = rotor
                    ? GuideRotor(id, u, motion, limits, goal, yaw, dt, out int pitch, out int roll)
                    : GuideForward(id, u, motion, limits, goalSpeed, horizontalGoal, goalUp, yaw, dt, out pitch, out roll);
                if (rotor && flightControl.OwaTerminal && !motion.AvoidingEdge)
                {
                    // Keep the nose on the aim throughout the terminal run.
                    yaw = course;
                    pitch = flightControl.OwaPitch;
                }
                motion.Turn(limits, yaw, pitch, roll, edge);
                motion.Apply(limits, thrust, goalSpeed, rotor,
                    preserveBrake: !rotor && landings[id].OnFinalApproach && VerticalMS(id) >= -1.5f);
                AdvanceFlight(id, ref u);
            }

            FlightVector GuideRotor(int id, TrackedUnit u, FlightMotion motion, FlightLimits limits,
                FlightVector goal, int yaw, float dt, out int pitch, out int roll)
            {
                const long q = SimFixed.OneQ30;
                FlightVector velocity = motion.Velocity;
                int goalUp = goal.Z;
                float dodge = forwardAcceleration[id] * dt * (IsQuadPlus(id) ? 2f : 1f);
                Vector2 steer = new Vector2(airSteering.X, airSteering.Z);
                if (steer.LengthSquared() > 1f) steer = Vector2.Normalize(steer);
                if (motion.AvoidingEdge) steer = Vector2.Zero;
                bool verticalLanding = orders[id].order == UnitOrder.Land && minLandM[id] == 0f;
                var wanted = (goal - velocity).Scale(1, verticalLanding ? 15 : 5);
                // Use the body tilt already in flight to damp reversals,
                // especially for helicopters with a slow pitch axis.
                var upAxis = motion.Attitude.Up;
                int x = wanted.X + FlightLimits.ToVelocity(steer.X * dodge) - (int)(upAxis.X * 300 / q);
                int y = wanted.Y + FlightLimits.ToVelocity(steer.Y * dodge) - (int)(upAxis.Y * 300 / q);
                int z = (goalUp - velocity.Z) / 2 + ClearanceStep(id, u, dt);
                int tiltAuthority = Math.Max(1, (limits.Thrust - limits.Hover) * 7 / 10);
                var planar = new FlightVector(x, y, 0).Limit(tiltAuthority);
                var request = new FlightVector(planar.X, planar.Y, Math.Clamp(z, -FlightMotion.Gravity, limits.Thrust));
                // Resolve the desired thrust in the yaw frame. Limit
                // tilt changes before applying thrust along the resulting up.
                var thrust = request + new FlightVector(0, 0, limits.Hover);
                SimDirectAim.SinCosFull(yaw, out long sx, out long cz);
                long forward = (thrust.X * sx + thrust.Y * cz) / q;
                long right = (thrust.X * cz - thrust.Y * sx) / q;
                long up = Math.Max(1, thrust.Z);
                pitch = Math.Clamp(-FlightMotion.Bearing(forward, up), -65000000, 65000000);
                long verticalPlane = (long)SimBallistics.ISqrt((ulong)(forward * forward + up * up));
                roll = Math.Clamp(FlightMotion.Bearing(right, verticalPlane), -65000000, 65000000);
                return request;
            }

            FlightVector GuideForward(int id, TrackedUnit u, FlightMotion motion, FlightLimits limits,
                int goalSpeed, int horizontalGoal, int goalUp, int yaw, float dt, out int pitch, out int roll)
            {
                const long q = SimFixed.OneQ30;
                FlightVector velocity = motion.Velocity;
                int headingDelta = Math.Clamp(FlightMotion.Wrap(yaw - motion.Yaw), -limits.Yaw, limits.Yaw);
                float rate = Math.Abs(headingDelta) == limits.Yaw || motion.AvoidingEdge
                    ? headingDelta * FlightMotion.RadiansPerMicrodegree / dt : flightControl.OrbitYawRate;
                int vertical = Math.Clamp((goalUp - velocity.Z) / 10 + ClearanceStep(id, u, dt), -420, 260);
                int travelPitch = FlightMotion.Bearing(velocity.Z, Math.Max(1000, FlightLimits.ToVelocity(CurrentSpeed(id))));
                // Pitch follows the flight path plus a bounded control lead.
                // When sinking too quickly the nose rotates up before the
                // thrust can pull the velocity out of the descent.
                pitch = Math.Clamp(travelPitch + vertical * 95000, -55000000, 55000000);
                int yawForStep = FlightMotion.Wrap(motion.Yaw + headingDelta);
                SimDirectAim.SinCosFull(yawForStep, out long sx, out long cz);
                // Bank for the commanded turn and remove sideslip when the
                // nose and the persistent travel vector disagree.
                long sideways = (velocity.X * cz - velocity.Y * sx) / q;
                int sideStep = FlightLimits.ToVelocity(CurrentSpeed(id) * rate * dt) - (int)(sideways / 22);
                roll = Math.Clamp(FlightMotion.Bearing(sideStep, FlightMotion.Gravity), -26000000, 26000000);
                int throttle = Math.Clamp((goalSpeed - velocity.Length) / 5, -limits.BrakeAt(velocity.Length), limits.Thrust);
                int wantedLift = vertical + FlightMotion.Gravity - (int)(motion.Attitude.Up.Z * FlightMotion.Gravity / q);
                if (wantedLift > 2)
                    throttle = Math.Max(throttle, Math.Min(limits.Thrust, Math.Abs(wantedLift) * 3));
                return new FlightVector((int)((sx * throttle + cz * sideStep) / q),
                    (int)((cz * throttle - sx * sideStep) / q), vertical);
            }

            void AdvanceFlight(int id, ref TrackedUnit u)
            {
                ref var motion = ref flight[id];
                u.yaw = motion.Yaw * FlightMotion.RadiansPerMicrodegree;
                motion.Velocity = nativePositions.AdvanceFlight(ref u, motion.Velocity, ref motion.VerticalRemainder,
                    maxHeightM[id], terrain);
                tracker.CommitPose(u);
            }

            int ClearanceStep(int id, TrackedUnit unit, float dt)
            {
                float y = airSteering.Y;
                if (y < 0f && AirAGL(id, unit) <= minFlightM[id] + 3f) return 0;
                float gain = IsForwardOnly(id) ? 0.6f : ClimbAuthority(id);
                return FlightLimits.ToVelocity(Math.Clamp(y, -1f, 1f) * gain * dt);
            }

            // Keep the advisory between scans. Stagger them over the ten-tick
            // period, and grant the extra D-085 turn only on the scan tick.
            bool ResolveEdgeCourse(int id, TrackedUnit unit)
            {
                if (!AirCheckDue(id)) return false;
                float margin = Math.Min(EdgeMarginM, EdgeMarginFraction * Math.Min(terrain.Width, terrain.Height));
                var v = AirVelocity(id);
                float lead = Math.Min(margin * 0.5f, CurrentSpeed(id) * 2f);
                bool near = unit.x + Math.Min(0f, v.X * 2f) < margin + lead ||
                    unit.z + Math.Min(0f, v.Z * 2f) < margin + lead ||
                    unit.x + Math.Max(0f, v.X * 2f) > terrain.Width - margin - lead ||
                    unit.z + Math.Max(0f, v.Z * 2f) > terrain.Height - margin - lead;
                flight[id].AvoidingEdge = near;
                if (near) flight[id].EdgeBearing = InwardBearing(unit);
                return near;
            }

            float InwardBearing(TrackedUnit unit) =>
                MathF.Atan2(terrain.Width * 0.5f - unit.x, terrain.Height * 0.5f - unit.z);

            // ---- landing and takeoff (F-036) ----
            bool LandingCell(int x, int z)
            {
                if (!terrain.InBounds(x, z))
                    return false;
                var ground = terrain.TerrainAt(x, z);
                if (ground != TerrainType.Even && ground != TerrainType.Road)
                    return false;
                if (terrain.VegAt(x, z) != VegLevel.None || terrain.IsRough(x, z) || terrain.HasTracks(x, z))
                    return false;
                var simMap = terrain as SimTerrainQueries;
                if (simMap != null)
                {
                    var p = simMap.ProfileAtCm(x * 100, z * 100);
                    if (p.Ground != Sim.Content.GroundKind.Even && p.Ground != Sim.Content.GroundKind.Road)
                        return false;
                    if (p.Vegetation != Sim.Content.Vegetation.Clear)
                        return false;
                    if (p.Ground != Sim.Content.GroundKind.Road && p.Wet)
                        return false;
                }
                return true;
            }

            // Sample the footprint along the strip at the authored terrain cell size.
            float StripRun(int id, float x, float z, float heading, float maxLen)
            {
                float dx = MathF.Sin(heading), dz = MathF.Cos(heading);
                if (!LandingFootprint(id, x, z, heading)) return 0f;
                float run = 0f;
                while (run < maxLen)
                {
                    float next = Math.Min(maxLen, run + 1f);
                    if (!LandingFootprint(id, x + dx * next, z + dz * next, heading))
                        break;
                    run = next;
                }
                return run;
            }

            struct AirLandingPlan
            {
                internal bool Planned, OnFinalApproach;
                internal float Heading, EntryX, EntryZ, EntryAgl, Duration, Elapsed;
            }

            bool TryPlanLanding(int id, TrackedUnit unit, float stopX, float stopZ, out AirLandingPlan plan)
            {
                plan = default;
                if (minLandM[id] == 0f)
                {
                    plan.Planned = LandingFootprint(id, stopX, stopZ, unit.yaw);
                    plan.Heading = unit.yaw;
                    plan.EntryAgl = Math.Max(minFlightM[id], AirAGL(id, unit));
                    return plan.Planned;
                }

                float preferred = MathF.Atan2(stopX - unit.x, stopZ - unit.z);
                for (int i = 0; i <= 16; i++)
                {
                    // Search either side of the bearing from the aircraft to the stop.
                    int step = (i + 1) / 2 * (i % 2 == 0 ? -1 : 1);
                    float heading = preferred + step * MathF.PI / 8f;
                    float x = stopX - MathF.Sin(heading) * minLandM[id];
                    float z = stopZ - MathF.Cos(heading) * minLandM[id];
                    if (!LandingFootprint(id, x, z, heading) ||
                        StripRun(id, x, z, heading, minLandM[id]) < minLandM[id] ||
                        !LandingFootprint(id, stopX, stopZ, heading))
                        continue;
                    plan = new AirLandingPlan { Planned = true, Heading = heading, EntryX = x, EntryZ = z };
                    return true;
                }
                return false;
            }

            bool LandingFootprint(int id, float x, float z, float heading)
            {
                float width = HitboxHalfWidth(id) + 0.25f, length = HitboxHalfLength(id);
                float sin = MathF.Sin(heading), cos = MathF.Cos(heading);
                for (int along = -1; along <= 1; along++)
                    for (int across = -1; across <= 1; across++)
                        if (!LandingCell((int)MathF.Floor(x + along * length * sin + across * width * cos),
                            (int)MathF.Floor(z + along * length * cos - across * width * sin)))
                            return false;
                return true;
            }

            void AirLanding(int id, ref TrackedUnit unit, float dt, float now)
            {
                ref AirLandingPlan plan = ref landings[id];
                float stopX = orders[id].destX, stopZ = orders[id].destZ;
                if (!plan.Planned && !TryPlanLanding(id, unit, stopX, stopZ, out plan))
                {
                    FinishOrder(id);
                    DecelerateAir(id, ref unit, dt);
                    return;
                }

                float ground = terrain.HeightAt((int)unit.x, (int)unit.z);
                float agl = BaseY(id) - ground;
                if (plan.Duration <= 0f)
                {
                    if (minLandM[id] == 0f)
                    {
                        float dx = stopX - unit.x, dz = stopZ - unit.z;
                        float distance = MathF.Sqrt(dx * dx + dz * dz);
                        if (distance <= 0.5f && CurrentSpeed(id) <= 0.5f && agl <= minFlightM[id] + 0.8f)
                        {
                            StartLandingFinal(id, unit, agl, Math.Max(2f, agl / 3f));
                        }
                        else
                        {
                            // Enter a stable hover over the landing point
                            // before descending from height. Keep the nose
                            // on the footprint heading used to clear the pad.
                            plan.OnFinalApproach |= distance <= 1f && CurrentSpeed(id) <= 1f;
                            bool rotor = IsRotary(id);
                            float usable = Math.Max(1f, forwardAcceleration[id] * 0.25f);
                            float stopSpeed = MathF.Sqrt(2f * usable * distance);
                            float speed = Math.Min(topSpeed[id], Math.Min(stopSpeed, distance * 0.42f));
                            SteerAirVelocity(MathF.Atan2(dx, dz), speed, faceBearing: false);
                            flightControl.GroundProfile = !rotor;
                            float approachAgl = rotor && !plan.OnFinalApproach ? plan.EntryAgl : minFlightM[id];
                            AirClimbToward(id, AirClampAlt(id, ground, ground + approachAgl), dt);
                            AirIntegrate(id, ref unit, dt);
                            return;
                        }
                    }
                    else if (!ApproachLandingStrip(id, ref unit, agl, dt, now))
                    {
                        return;
                    }
                }

                plan.Elapsed = Math.Min(plan.Duration, plan.Elapsed + dt);
                float progress = plan.Elapsed / plan.Duration;
                float remaining = 1f - progress;
                float distanceFraction = 1f - remaining * remaining;
                float x = plan.EntryX + (stopX - plan.EntryX) * distanceFraction;
                float z = plan.EntryZ + (stopZ - plan.EntryZ) * distanceFraction;
                float descent = Math.Min(1f, progress / (minLandM[id] == 0f ? 1f : 0.65f));
                float height = plan.EntryAgl * (1f - descent * descent * (3f - 2f * descent));
                float nextGround = terrain.HeightAt((int)x, (int)z);
                // The locked profile supplies a surface-relative glidepath and a
                // constant-deceleration roll. The final tick ends at zero speed.
                nativePositions.Place(id, x, z, plan.Heading);
                tracker.TryGet(id, out unit);
                float positionRate = 2f * remaining / plan.Duration;
                float vy = (nextGround + height - BaseY(id)) / dt;
                SetAirVelocity(id, (stopX - plan.EntryX) * positionRate, vy, (stopZ - plan.EntryZ) * positionRate);
                flight[id].SetAttitude(FlightMotion.Angle(plan.Heading),
                    FlightMotion.Angle(MathF.Atan2(vy, Math.Max(1f, CurrentSpeed(id)))), 0);
                SetBaseY(id, nextGround + height);
                if (progress < 1f)
                    return;

                flight[id].Velocity = default;
                landed[id] = true;
                orbitSide[id] = 0;
                flight[id].VerticalRemainder = 0;
                flight[id].SetAttitude(FlightMotion.Angle(plan.Heading), 0, 0);
                EmitAirEvent(id, AirEventKind.Landed, unit);
                ResetLandingApproach(id);
                FinishOrder(id);
            }

            bool ApproachLandingStrip(int id, ref TrackedUnit unit, float agl, float dt, float now)
            {
                ref AirLandingPlan plan = ref landings[id];
                float sin = MathF.Sin(plan.Heading), cos = MathF.Cos(plan.Heading);
                float dx = unit.x - plan.EntryX, dz = unit.z - plan.EntryZ;
                float along = dx * sin + dz * cos;
                float cross = dx * cos - dz * sin;
                float speed = LandingEntrySpeed(id);
                float corridor = Math.Max(2f, Math.Min(minLandM[id] * 0.06f, 5f));
                float stagingDistance = Math.Max(60f, MinOrbitM(id) * 2.5f);
                if (along > corridor)
                    plan.OnFinalApproach = false;
                float bearingError = Math.Abs(WrapPiLocal(plan.Heading - unit.yaw));
                if (!plan.OnFinalApproach && along <= corridor && agl <= minFlightM[id] + 2f &&
                    Math.Abs(cross) <= Math.Max(corridor, -along * 0.5f) &&
                    (IsRotary(id) || bearingError < 0.65f))
                    plan.OnFinalApproach = true;
                if (plan.OnFinalApproach && along >= -corridor && along <= corridor &&
                    Math.Abs(cross) <= corridor && agl <= minFlightM[id] + 0.8f &&
                    (IsRotary(id) || bearingError <= 0.25f) &&
                    CurrentSpeed(id) >= speed * 0.8f && CurrentSpeed(id) <= speed * 1.25f)
                {
                    float dxStop = orders[id].destX - unit.x, dzStop = orders[id].destZ - unit.z;
                    float distance = MathF.Sqrt(dxStop * dxStop + dzStop * dzStop);
                    float heading = MathF.Atan2(dxStop, dzStop);
                    if (StripRun(id, unit.x, unit.z, heading, distance) >= distance)
                    {
                        plan.Heading = heading;
                        StartLandingFinal(id, unit, agl, 2f * distance / CurrentSpeed(id));
                        return true;
                    }
                }

                if (!plan.OnFinalApproach)
                {
                    float stagingX = plan.EntryX - sin * stagingDistance;
                    float stagingZ = plan.EntryZ - cos * stagingDistance;
                    // When the runway is already ahead, capture the
                    // extended centerline instead of circling a staging point.
                    if (along < -stagingDistance * 0.6f && bearingError < 1.3f)
                    {
                        stagingX = plan.EntryX;
                        stagingZ = plan.EntryZ;
                    }
                    AirTravel(id, ref unit, stagingX, stagingZ, minFlightM[id], speed, dt, now);
                    return false;
                }

                float bearing = plan.Heading - MathF.Atan2(cross * 1.5f,
                    Math.Max(Math.Max(25f, MinOrbitM(id) * 0.3f), -along));
                if (IsRotary(id))
                    SteerAirVelocity(bearing, speed);
                else
                {
                    flightControl.Bearing = bearing;
                    flightControl.Speed = speed;
                }
                AirClimbToward(id, terrain.HeightAt((int)unit.x, (int)unit.z) + minFlightM[id], dt);


                AirIntegrate(id, ref unit, dt);
                return false;
            }

            float LandingEntrySpeed(int id) =>
                Math.Max(1f, IsForwardOnly(id) && minSpeedMS[id] > 0f
                    ? minSpeedMS[id] : Math.Min(taxiMS[id], topSpeed[id]));

            void StartLandingFinal(int id, TrackedUnit unit, float agl, float duration)
            {
                ref AirLandingPlan plan = ref landings[id];
                plan.EntryX = unit.x;
                plan.EntryZ = unit.z;
                plan.EntryAgl = Math.Max(0f, agl);
                plan.Duration = duration;
            }

            // Landed behavior (F-036): weapons off and no collision
            // deletion. Any movement-family order starts a takeoff.
            void LandedAct(int id, ref TrackedUnit u, float dt, float now, float terrainH, UnitOrder order)
            {
                // The ground pin lives in the hold and on-ground roll
                // branches: pinning it here would reset every tick of the
                // rotate climb, so liftoff could never accumulate.
                if (order == UnitOrder.Land)
                {
                    FinishOrder(id);
                    return;
                }
                if (order == UnitOrder.Idle || order == UnitOrder.HoldFire ||
                    order == UnitOrder.Board)
                {
                    SetBaseY(id, terrainH);
                    flight[id].Velocity = default;
                    if (queued[id].Count > 0 && order != UnitOrder.Board)
                        FinishOrder(id);
                    return;
                }
                float destX = orders[id].destX, destZ = orders[id].destZ;
                if (order == UnitOrder.Chase || order == UnitOrder.AttackGround)
                {
                    int t = orders[id].targetId;
                    TrackedUnit tu;
                    if (order == UnitOrder.Chase && t >= 0 && IsAlive(t) && tracker.TryGet(t, out tu))
                    {
                        destX = tu.x;
                        destZ = tu.z;
                    }
                    else if (order == UnitOrder.AttackGround)
                    {
                        destX = orders[id].attackX;
                        destZ = orders[id].attackZ;
                    }
                }
                AirTakeoff(id, ref u, destX, destZ, dt, now, terrainH);
            }

            void AirTakeoff(int id, ref TrackedUnit u, float destX, float destZ, float dt, float now, float terrainH)
            {
                bool assistAvailable = takeoffAssist[id] && boostUntil[id] <= 0f;
                // Rotary VTOL-style vertical liftoff when no strip is needed.
                if (!assistAvailable && IsRotary(id) && minTakeoffM[id] <= 0f)
                {
                    float step = ClimbAuthority(id) * dt;
                    SetVerticalMS(id, Math.Min(VerticalMS(id) + step, 10f));
                    SetBaseY(id, BaseY(id) + VerticalMS(id) * dt);
                    if (AirAGL(id, u) >= minFlightM[id])
                    {
                        landed[id] = false;
                        orbitSide[id] = 0;
                        EmitAirEvent(id, AirEventKind.TookOff, u);
                    }
                    return;
                }
                // Find the longest suitable run within 500 m (16 headings).
                float bestHdg = u.yaw, bestRun = -1f;
                float wantBearing = (float)Math.Atan2(destX - u.x, destZ - u.z);
                float requiredRun = assistAvailable ? Math.Max(minTakeoffM[id], 0f) : Math.Max(minTakeoffM[id], 10f);
                float runLimit = assistAvailable ? requiredRun : 500f;
                for (int k = 0; k < 16; k++)
                {
                    float hdg = k * (float)Math.PI / 8f;
                    float run = runLimit > 0f ? StripRun(id, u.x, u.z, hdg, runLimit)
                        : LandingFootprint(id, u.x, u.z, hdg) ? 0f : -1f;
                    float tie = Math.Abs(WrapPiLocal(hdg - wantBearing));
                    float bestTie = bestRun < 0f ? float.MaxValue : Math.Abs(WrapPiLocal(bestHdg - wantBearing));
                    bool valid = run >= requiredRun;
                    bool bestValid = bestRun >= requiredRun;
                    if (valid && !bestValid || valid == bestValid &&
                        (run > bestRun + 1f || (Math.Abs(run - bestRun) <= 1f && tie < bestTie)))
                    {
                        bestRun = run;
                        bestHdg = hdg;
                    }
                }
                if (bestRun < requiredRun)
                {
                    // Holding short: stay glued to the ground.
                    SetBaseY(id, terrainH);
                    flight[id].Velocity = default;
                    return;
                }
                TurnOnGround(id, ref u, bestHdg);
                float align = Math.Abs(WrapPiLocal(bestHdg - u.yaw));
                if (align < 0.2f)
                {
                    if (assistAvailable)
                    {
                        boostUntil[id] = now + TakeoffAssistDurationS;
                        AssistedTakeoff(id, ref u, dt, terrainH, ignition: true);
                        return;
                    }
                    float accel = Math.Max(forwardAcceleration[id], 1f);
                    float rotate = IsForwardOnly(id)
                        ? Math.Max(minSpeedMS[id], topSpeed[id] * 0.6f)
                        : taxiMS[id] * 2f;
                    if (CurrentSpeed(id) < rotate)
                    {
                        // Still on the ground: roll, pinned to the strip.
                        SetBaseY(id, terrainH);
                        float speed = Math.Min(topSpeed[id], CurrentSpeed(id) + accel * dt);
                        SetAirVelocity(id, MathF.Sin(u.yaw) * speed, 0f, MathF.Cos(u.yaw) * speed);
                        var v = flight[id].Velocity;
                        tracker.TryAdvance(ref u, v.X, v.Y, dt, terrain);
                        tracker.CommitPose(u);
                        return;
                    }
                    else
                    {
                        // Rotating: ground roll (traverse-checked) plus the
                        // climb-out on BaseY.
                        float step = ClimbAuthority(id) * dt;
                        SetVerticalMS(id, Math.Min(VerticalMS(id) + step, 10f));
                        SetBaseY(id, BaseY(id) + VerticalMS(id) * dt);
                    }
                }
                else
                {
                    // Slow taxi toward alignment, on the ground.
                    SetBaseY(id, terrainH);
                    SetAirVelocity(id, MathF.Sin(u.yaw) * taxiMS[id], 0f, MathF.Cos(u.yaw) * taxiMS[id]);
                    var v = flight[id].Velocity;
                    tracker.TryAdvance(ref u, v.X, v.Y, dt, terrain);
                    tracker.CommitPose(u);
                    return;
                }
                tracker.TryAdvance(ref u, flight[id].Velocity.X, flight[id].Velocity.Y, dt, terrain);
                tracker.CommitPose(u);
                if (AirAGL(id, u) >= minFlightM[id] && CurrentSpeed(id) > 0.5f)
                {
                    landed[id] = false;
                    orbitSide[id] = 0;
                    EmitAirEvent(id, AirEventKind.TookOff, u);
                }
            }

            void AssistedTakeoff(int id, ref TrackedUnit u, float dt, float terrainH, bool ignition = false)
            {
                float accel = Math.Max(forwardAcceleration[id], topSpeed[id] * 0.9f / TakeoffAssistDurationS);
                float speed = Math.Min(topSpeed[id], CurrentSpeed(id) + accel * dt);
                float clearance = AirClampAlt(id, terrainH, terrainH + minFlightM[id]);
                float lift = Math.Max(TakeoffAssistMinLiftMS2, accel * 1.5f);
                float step = lift * dt;
                float rise = Math.Max(0f, clearance - BaseY(id));
                // Accelerate up the ramp and brake into level flight at the clearance height.
                float desired = MathF.Sqrt(step * step + 2f * lift * rise) - step;
                float vertical = VerticalMS(id) + Math.Clamp(desired - VerticalMS(id), -step, step);
                SetAirVelocity(id, MathF.Sin(u.yaw) * speed, vertical, MathF.Cos(u.yaw) * speed);
                flight[id].SetAttitude(flight[id].Yaw,
                    FlightMotion.Angle(MathF.Atan2(vertical, Math.Max(0.01f, speed))), 0);
                if (ignition) EmitAirEvent(id, AirEventKind.TakeoffAssist, u);
                AdvanceFlight(id, ref u);
                if (landed[id] && clearance - BaseY(id) <= 0.05f && speed >= minSpeedMS[id])
                {
                    SetBaseY(id, clearance);
                    SetVerticalMS(id, 0f);
                    landed[id] = false;
                    orbitSide[id] = 0;
                    EmitAirEvent(id, AirEventKind.TookOff, u);
                }
            }

            readonly System.Collections.Generic.Queue<(int Id, PointCm Source, SimShot Ray, float Time, int TraceIndex)> airWarheads = new();
            bool resolvingAirWarheads;

            void QueueAirWarhead(int id, TrackedUnit u, float now, AirContactResult contact)
            {
                // Remove the munition from blast geometry before processing any queued bursts.
                vaporize[id] = true;
                var source = new PointCm((int)Math.Round(u.x * 100d), (int)Math.Round(u.z * 100d),
                    (int)Math.Round((BaseY(id) + TopHeightM(id) * 0.5f) * 100d));
                var ray = warheadForwardReachCm[id] > 0 ? MakeWarheadRay(u, source) : default;
                AirDetonationTrace? trace = airWorld.TraceAirDetonations ? new AirDetonationTrace
                {
                    cause = contact.Cause,
                    contactUnitId = contact.Hit ? contact.UnitId : -1,
                    contactTickFraction = contact.Hit ? contact.Time : float.NaN,
                    ray = ray,
                    rayUnitId = -1
                } : null;
                int eventIndex = EmitAirEvent(id, AirEventKind.Detonated, u, trace);
                if (ray.maxDistMm > 0 || warheadCasualtyCm[id] > 0)
                    airWarheads.Enqueue((id, source, ray, now, trace.HasValue ? eventIndex : -1));
            }

            SimShot MakeWarheadRay(TrackedUnit unit, PointCm center)
            {
                int id = unit.id;
                SimDirectAim.SinCosFull(WrapAngle(WeaponHeading(unit)), out long yawSin, out long yawCos);
                SimDirectAim.SinCosFull(Angle(PitchOf(id)), out long pitchSin, out long pitchCos);
                long dx = yawSin * pitchCos / SimFixed.OneQ30;
                long dz = yawCos * pitchCos / SimFixed.OneQ30;
                long noseMm = hitboxHalfLengthMm[id];
                return new SimShot
                {
                    ox = center.X * 10L + dx * noseMm / SimFixed.OneQ30,
                    oy = center.Z * 10L + pitchSin * noseMm / SimFixed.OneQ30,
                    oz = center.Y * 10L + dz * noseMm / SimFixed.OneQ30,
                    dx = dx, dy = pitchSin, dz = dz,
                    maxDistMm = warheadForwardReachCm[id] * 10L,
                    excludeIndex = -1
                };
            }

            internal void ResolveAirWarheads()
            {
                if (resolvingAirWarheads || airWarheads.Count == 0)
                    return;
                resolvingAirWarheads = true;
                try
                {
                    ExplosionScene scene = null;
                    // Finish each payload before resolving the warheads of any units it kills.
                    while (airWarheads.TryDequeue(out var warhead))
                    {
                        int id = warhead.Id;
                        // F-049: the dud roll happens at detonation. The unit
                        // is already destroyed; a dud just deletes the
                        // munition without its damage effect.
                        ulong scope = WarheadDudScope((ulong)airWorld.Tick, id);
                        bool dud = RollExplosiveDud(airWorld.Seed, scope);
                        if (dud)
                        {
                            airWorld.LogDud((long)airWorld.Tick, DudCause.Warhead, id, scope);
                            dudWarheads.Add(id);
                            continue;
                        }
                        if (warhead.Ray.maxDistMm > 0)
                        {
                            ResolveDirectionalWarhead(warhead.Ray, warheadMaxDirectMhp[id], warhead.Time,
                                warhead.TraceIndex);
                            continue;
                        }
                        var eq = new ExplosionEquations(warheadLethalCm[id], warheadCasualtyCm[id],
                            warheadBlast[id], warheadFrag[id]);
                        scene ??= new ExplosionScene(airWorld, terrain);
                        scene.Resolve(warhead.Source, eq, (uint)(airWorld.Tick + 1), warhead.Time, dud: false);
                    }
                }
                finally
                {
                    resolvingAirWarheads = false;
                }
            }

            int EmitAirEvent(int id, AirEventKind kind, TrackedUnit u, AirDetonationTrace? trace = null)
            {
                var list = airWorld != null ? airWorld.GameplayAirEvents() : null;
                if (list == null)
                    return -1;
                var v = AirVelocity(id);
                list.Add(new AirEvent
                {
                    unitId = id, kind = kind, x = u.x, y = BaseY(id), z = u.z,
                    vx = v.X, vy = v.Y, vz = v.Z,
                    yaw = u.yaw, pitch = PitchOf(id), roll = RollOf(id), detonation = trace
                });
                return list.Count - 1;
            }
        }
    }
}
