using System;
using OCP;

namespace Sim.Core
{
    // F-036 general aircraft behavior + F-037 forward-only flight handling.
    // Air units live in the same gameplay slots as ground units (snapshots,
    // spatial index, hitboxes, checkpoints) but steer in 3D: momentum on the
    // horizontal plane plus an independent vertical speed, all integrated on
    // the fixed 0.1 s tick. Rotary classes (QuadPlus, BasicHelo,
    // ForwardVtol) can hover and turn in place; ForwardOnly keeps momentum,
    // turns at its yaw rate, and holds at least its minimum forward speed
    // while airborne. Provisional constants are recorded in FEATURES.md.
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
            internal const float DefaultGravityAssistMS2 = 4f;
            internal const float TakeoffAssistDurationS = 2f;
            const float TakeoffAssistMinLiftMS2 = 40f;
            const float DiveAccelerationMS2 = 40f;
            internal const float EdgeMarginM = 300f;
            internal const float EdgeMarginFraction = 0.15f;

            readonly bool[] isAir;
            readonly AirMovementClass[] airClass;
            readonly bool[] detonates;
            readonly bool[] engageAny;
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
            readonly float[] vertAccelMS2;
            readonly float[] gravAssistMS2;
            readonly float[] velXMS;
            readonly float[] velZMS;
            readonly float[] vertMS;
            readonly float[] pitchRad;
            readonly float[] rollRad;
            // F-038: previous-tick horizontal velocity for the quad-plus
            // thrust-tilt pose (pitch/roll from acceleration, not speed).
            readonly float[] quadPrevVelX;
            readonly float[] quadPrevVelZ;
            // F-038 quad-plus pose limits and responsiveness. The tilt maps
            // horizontal acceleration to radians so full accel leans hard
            // without ever reaching inversion; the smoothing rate keeps
            // pitch/roll visibly faster than the yaw rate.
            internal const float QuadTiltPerAccel = 0.017f;
            internal const float QuadTiltMaxRad = 1.5f;
            internal const float QuadTiltSmoothPerS = 12f;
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

            internal bool IsAir(int id) => (uint)id < (uint)maxUnits && isAir[id];
            internal bool IsLanded(int id) => (uint)id < (uint)maxUnits && landed[id];
            internal bool CanLand(int id) => IsAir(id) && minLandM[id] >= 0f;
            internal bool IsLandingFinal(int id) => IsAir(id) && landings[id].Duration > 0f;
            internal bool AirWeaponsLocked(int id) => IsAir(id) && (landed[id] || orders[id].order == UnitOrder.Land);
            internal void ResetLandingApproach(int id) => landings[id] = default;

            internal void SetAirHold(int id)
            {
                if (!airHoldPoints[id].Set && tracker.TryGet(id, out var unit))
                    airHoldPoints[id] = new AirHoldPoint { Set = true, X = unit.x, Z = unit.z };
                var point = airHoldPoints[id];
                SetPointOrder(id, UnitOrder.HoldFire, point.X, point.Z);
                orbitSide[id] = 0;
            }

            internal float AirAGL(int id, TrackedUnit u) => BaseY(id) - terrain.HeightAt((int)u.x, (int)u.z);

            internal AltitudeBand AirBand(int id, TrackedUnit u) => BandForAltitude(AirAGL(id, u));

            internal float PitchOf(int id) => pitchRad[id];
            internal float RollOf(int id) => rollRad[id];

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
                bool air = a.airClass != AirMovementClass.None;
                isAir[id] = air;
                airClass[id] = a.airClass;
                detonates[id] = air && a.detonates;
                engageAny[id] = air && a.engageMode == EngageMode.AnyTarget;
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
                float va = air && a.verticalAccelMS2 > 0f ? a.verticalAccelMS2 : a.forwardAcceleration;
                // F-038: quad-plus ignores the gravity tax (vertical accel
                // and decel are symmetric) and has no separate brake stat:
                // max decel equals max accel. The symmetric rate keeps the
                // legacy sink authority so close-aboard vertical evasion
                // still opens the same miss distance.
                bool quadPlus = air && a.airClass == AirMovementClass.QuadPlus;
                vertAccelMS2[id] = Math.Max(1f, va);
                gravAssistMS2[id] = quadPlus ? 0f
                    : air && a.gravityAssistMS2 > 0f ? a.gravityAssistMS2 : DefaultGravityAssistMS2;
                if (air && a.airClass == AirMovementClass.QuadPlus && braking[id] <= 0f)
                    braking[id] = forwardAcceleration[id];
                velXMS[id] = velZMS[id] = vertMS[id] = 0f;
                pitchRad[id] = rollRad[id] = 0f;
                landed[id] = false;
                orbitSide[id] = 0;
                vaporize[id] = false;
                boostUntil[id] = 0f;
                landings[id] = default;
                airHoldPoints[id] = default;
                if (air)
                {
                    airSlots.Add(id);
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
                    }
                }
            }

            // ---- per-tick behavior ----
            internal void AirAct(int id, ref TrackedUnit u, float dt, float now)
            {
                float terrainH = terrain.HeightAt((int)u.x, (int)u.z);
                float pref = AirPrefAlt(id);
                float speed = (float)Math.Sqrt(velXMS[id] * velXMS[id] + velZMS[id] * velZMS[id]);
                movementFractionQ[id] = topSpeed[id] > 0f
                    ? SimFixed.RatioQ30((int)Math.Min(speed * 1000d, 1000000000d), (int)(topSpeed[id] * 1000d))
                    : 0;
                var order = orders[id].order;
                if (order != UnitOrder.Land)
                    ResetLandingApproach(id);
                if (now < boostUntil[id])
                {
                    AssistedTakeoff(id, ref u, dt, terrainH);
                    return;
                }
                if (landed[id])
                {
                    LandedAct(id, ref u, dt, now, terrainH, order);
                    if (now >= boostUntil[id]) AirUpdatePose(id, dt);
                    return;
                }
                if (order == UnitOrder.Board)
                {
                    FinishOrder(id);
                    return;
                }
                // Compute one advisory from the tick-start poses. Waypoint and
                // separation steering share a turn, while edge avoidance may
                // apply its own additional yaw/bank step.
                bool explicitDive = detonates[id] && (order == UnitOrder.Chase || order == UnitOrder.AttackGround);
                airSteering = IsLandingFinal(id) || explicitDive ? default : PredictAirSeparation(id, u);
                if (order == UnitOrder.Land)
                {
                    AirLanding(id, ref u, dt, now);
                }
                else if (order == UnitOrder.Hide)
                {
                    AirHold(id, ref u, dt, now, terrainH, pref);
                }
                else if (order == UnitOrder.Idle || order == UnitOrder.HoldFire)
                {
                    if (queued[id].Count > 0)
                    {
                        FinishOrder(id);
                        return;
                    }
                    bool engage = order == UnitOrder.Idle && AirMayAutoEngage(id);
                    int target = engage ? AirAcquire(id, u, now) : -1;
                    if (target >= 0)
                        AirEngage(id, ref u, target, dt, now, terrainH, pref);
                    else
                        AirHold(id, ref u, dt, now, terrainH, pref);
                }
                else if (order == UnitOrder.Move || order == UnitOrder.PriorityMove)
                {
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
                    int target = AirMayAutoEngage(id)
                        ? AirAcquire(id, u, now) : -1;
                    if (target >= 0)
                        AirEngage(id, ref u, target, dt, now, terrainH, pref);
                    else if (AirTravel(id, ref u, orders[id].destX, orders[id].destZ, pref, topSpeed[id], dt, now))
                    {
                        FinishOrder(id);
                        return;
                    }
                }
                else if (order == UnitOrder.Chase)
                {
                    int target = orders[id].targetId;
                    TrackedUnit t;
                    if (target < 0 || !IsAlive(target) || IsInside(target) || !tracker.TryGet(target, out t))
                    {
                        DecelerateAir(id, ref u, dt);
                        FinishOrder(id);
                        return;
                    }
                    AirEngage(id, ref u, target, dt, now, terrainH, pref);
                }
                else if (order == UnitOrder.AttackGround)
                {
                    if (detonates[id])
                        AirDiveToPoint(id, ref u, orders[id].attackX,
                            terrain.HeightAt((int)orders[id].attackX, (int)orders[id].attackZ), orders[id].attackZ, dt, now);
                    else
                    {
                        float range = MaxRangeOf(id);
                        float dx = orders[id].attackX - u.x, dz = orders[id].attackZ - u.z;
                        if ((float)Math.Sqrt(dx * dx + dz * dz) <= Math.Max(range, ArrivalM))
                        {
                            if (IsForwardOnly(id))
                                AirOrbitPoint(id, ref u, orders[id].attackX, orders[id].attackZ, pref, dt);
                            else
                            {
                                AirHold(id, ref u, dt, now, terrainH, pref);
                                FaceAirBearing(id, ref u, MathF.Atan2(dx, dz), dt);
                            }
                            FireAtPoint(id, ref u, orders[id].attackX, orders[id].attackZ, dt, now);
                        }
                        else
                            AirTravel(id, ref u, orders[id].attackX, orders[id].attackZ, pref, topSpeed[id], dt, now);
                    }
                }
                AirUpdatePose(id, dt);
            }

            bool AirMayAutoEngage(int id)
            {
                if (!detonates[id]) return true;
                return engageAny[id];
            }

            int AirAcquire(int id, float x, float z, int slot, float now) => Acquire(id, x, z, slot, now);

            int AirAcquire(int id, TrackedUnit u, float now)
            {
                int best = -1;
                for (int s = 0; s < MaxSlots; s++)
                {
                    if (!SlotLive(id, s)) continue;
                    int t = Acquire(id, u.x, u.z, s, now);
                    if (t >= 0 && (best < 0 || t < best)) best = t;
                }
                if (best >= 0 || !detonates[id])
                    return best;
                // Munitions without guns still pick the nearest enemy inside
                // the provisional 1000 m sensor radius.
                int found = tracker.Query(u.x, u.z, 1000f, queryBuf, maxUnits);
                long bestD2 = long.MaxValue;
                long ox = MmRound(u.x), oz = MmRound(u.z);
                for (int k = 0; k < found; k++)
                {
                    var c = tracker.Slot(queryBuf[k]);
                    if (!IsTargetCandidate(id, c.id, false))
                        continue;
                    long d2 = DistanceSquaredMm(c, ox, oz);
                    if (d2 < bestD2) { bestD2 = d2; best = c.id; }
                }
                return best;
            }

            // Steady station-keeping: rotary hover, forward-only orbit.
            void AirHold(int id, ref TrackedUnit u, float dt, float now, float terrainH, float pref)
            {
                if (IsForwardOnly(id))
                    AirOrbitPoint(id, ref u, orders[id].destX, orders[id].destZ, pref, dt);
                else if (orders[id].order == UnitOrder.HoldFire)
                    AirTravel(id, ref u, orders[id].destX, orders[id].destZ, pref, topSpeed[id], dt, now);
                else
                {
                    AirBrakeTo(id, 0f, dt);
                    AirClimbToward(id, terrainH + pref, dt);
                    AirSeparate(id, ref u, dt);
                    AirAvoidEdge(id, ref u, dt);
                    AirIntegrate(id, ref u, dt);
                }
            }

            // Engage a live target: detonates dive into it, the rest close
            // to range and fire while holding (rotary) or orbiting (forward).
            void AirEngage(int id, ref TrackedUnit u, int target, float dt, float now, float terrainH, float pref)
            {
                TrackedUnit t;
                if (!tracker.TryGet(target, out t))
                    return;
                if (detonates[id])
                {
                    float aimY = BaseY(target) + TopHeightM(target) * 0.5f;
                    AirDiveToTarget(id, ref u, t.x, aimY, t.z, dt, now, target);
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
                    float targetTop = BaseY(target) + TopHeightM(target);
                    wantY = closing ? Math.Max(wantY, targetTop) : targetTop + 50f;
                }
                wantY = AirClampAlt(id, refGround, wantY);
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
                    AirBrakeTo(id, 0f, dt);
                    AirClimbToward(id, wantY, dt);
                    FaceAirBearing(id, ref u, MathF.Atan2(dx, dz), dt);
                    AirSeparate(id, ref u, dt);
                    AirAvoidEdge(id, ref u, dt);
                    AirIntegrate(id, ref u, dt);
                }
                FireAt(id, ref u, target, dt, now);
            }

            // Point the nose at a 3D point and fly into it. Used by detonates
            // (AttackGround dives and Chase dives share it through callers).
            void AirDiveToPoint(int id, ref TrackedUnit u, float px, float groundY, float pz, float dt, float now)
            {
                AirDiveToTarget(id, ref u, px, groundY, pz, dt, now);
            }

            void AirDiveToTarget(int id, ref TrackedUnit u, float px, float py, float pz, float dt, float now, int target = -1)
            {
                float dx = px - u.x, dz = pz - u.z;
                float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                float bearing = (float)Math.Atan2(dx, dz);
                bool deck = IsDeckFlight(id);
                float closingSpeed = (velXMS[id] * dx + velZMS[id] * dz) / Math.Max(dist, 0.01f);
                float interceptTime = MathF.Sqrt(2f * Math.Abs(BaseY(id) - py) / DiveAccelerationMS2);
                bool deckFinal = deck && (dist <= 1f || (closingSpeed > CurrentSpeed(id) * 0.75f &&
                    dist <= closingSpeed * (interceptTime + 0.25f)));
                airSteering = PredictAirSeparation(id, u, target, new System.Numerics.Vector2(px, pz),
                    maintainTerrainClearance: deck && !deckFinal);
                TurnAirToward(id, ref u, SteerAirBearing(bearing), dt);
                float thrust = forwardAcceleration[id] * dt;
                if (thrust <= 0f) thrust = Math.Max(topSpeed[id], 10f) * dt;
                velXMS[id] += (float)Math.Sin(u.yaw) * thrust;
                velZMS[id] += (float)Math.Cos(u.yaw) * thrust;
                float speed = (float)Math.Sqrt(velXMS[id] * velXMS[id] + velZMS[id] * velZMS[id]);
                if (speed > topSpeed[id] && topSpeed[id] > 0f)
                {
                    velXMS[id] *= topSpeed[id] / speed;
                    velZMS[id] *= topSpeed[id] / speed;
                    speed = topSpeed[id];
                }
                // Attack glidepath into the aim point: the floor drops with
                // distance so a high munition dives steeply while a low one
                // comes in mostly horizontal, tracking the target height
                // itself in the final stretch. Only detonates dive, so
                // ground contact there is the detonation itself.
                // An aligned dive holds max speed all the way in. Off-axis
                // it sheds to the speed the yaw rate can turn onto the
                // target at this distance; a fast munition that held max
                // speed while sideways to the target would overshoot into
                // a stable orbit and never descend to the detonation.
                bool terminal = dist < 60f;
                float terrainH = terrain.HeightAt((int)u.x, (int)u.z);
                float maxY = maxHeightM[id] > 0f ? terrainH + maxHeightM[id] : float.MaxValue;
                float floor;
                if (terminal)
                    floor = py;
                else
                {
                    floor = py + Math.Max(0f, (dist - 30f) * 0.35f);
                    if (dist > 30f && (dist - 30f) * 0.35f >= minFlightM[id])
                        floor = Math.Max(floor, terrainH + minFlightM[id]);
                }
                floor = Math.Min(floor, maxY);
                {
                    // Gate on the velocity direction, not the nose: in a
                    // pursuit orbit the nose tracks the target while the
                    // velocity runs tangential, and releasing on nose
                    // alignment alone lets the munition re-accelerate into
                    // a stable orbit every pass instead of converging.
                    float velBearing = speed > 5f
                        ? (float)Math.Atan2(velXMS[id], velZMS[id])
                        : bearing;
                    float verr = Math.Abs(WrapPiLocal(bearing - velBearing));
                    float wantH = float.MaxValue;
                    if (verr > 0.35f)
                        wantH = Math.Max(8f, 0.7f * Math.Max(rotRad[id], 0.05f) * dist);
                    if (speed > wantH && speed > 0f && wantH < float.MaxValue)
                    {
                        float cut = Math.Min(speed - wantH, Math.Max(braking[id], 4f) * dt * 3f);
                        velXMS[id] *= (speed - cut) / speed;
                        velZMS[id] *= (speed - cut) / speed;
                        speed -= cut;
                    }
                }
                if (deck && !deckFinal)
                {
                    AirClimbToward(id, AirClampAlt(id, terrainH, terrainH + minFlightM[id]), dt);
                }
                else if (deckFinal)
                {
                    // Solve for the vertical acceleration needed to reach the aim height
                    // as the current horizontal motion reaches the target.
                    float tgo = Math.Max(dt, dist / Math.Max(closingSpeed, 8f));
                    float remaining = py - BaseY(id) - vertMS[id] * tgo;
                    float accel = 2f * remaining / (tgo * (tgo + dt));
                    vertMS[id] += Math.Clamp(accel, -DiveAccelerationMS2, DiveAccelerationMS2) * dt;
                }
                else
                {
                    // Higher approaches follow the existing steep-to-shallow glidepath.
                    float tgo = dist / Math.Max(speed, 8f);
                    float need = (floor - BaseY(id)) / Math.Max(Math.Min(tgo, 1.5f), 0.3f);
                    need = Math.Max(-60f, Math.Min(20f, need));
                    float dv = need - vertMS[id];
                    float vstep = DiveAccelerationMS2 * dt;
                    vertMS[id] += Math.Max(-vstep, Math.Min(vstep, dv));
                    vertMS[id] = Math.Max(-60f, Math.Min(20f, vertMS[id]));
                }
                if (!deck && terminal && BaseY(id) - py < 5f)
                {
                    // Committed: never level off at the aim height into an
                    // orbit. Punch through to the target or the ground so
                    // the detonation always resolves.
                    vertMS[id] = Math.Min(vertMS[id], -15f);
                }
                AirSeparate(id, ref u, dt);
                AirAvoidEdge(id, ref u, dt);
                AirIntegrate(id, ref u, dt);
            }

            // Travel toward a ground point at the given AGL. Returns true on arrival.
            bool AirTravel(int id, ref TrackedUnit u, float dx, float dz, float agl, float speed, float dt, float now)
            {
                float ox = dx - u.x, oz = dz - u.z;
                float dist = (float)Math.Sqrt(ox * ox + oz * oz);
                // Forward-only aircraft cannot stop on the point: arriving
                // means entering a stable orbit, so the disc covers the
                // minimum orbit radius.
                float arrivalR = Math.Max(ArrivalM, CurrentSpeed(id) * 0.5f);
                if (IsForwardOnly(id))
                    arrivalR = Math.Max(arrivalR, MinOrbitM(id) * 1.2f);
                if (dist <= arrivalR)
                {
                    // F-038: quads creep the last metres instead of
                    // braking to a stop outside the arrival disc.
                    if (airClass[id] == AirMovementClass.QuadPlus && dist > ArrivalM)
                        SteerAirVelocity(id, ref u, (float)Math.Atan2(ox, oz),
                            Math.Min(8f, dist), dt, faceBearing: false);
                    else if (IsRotary(id)) AirBrakeTo(id, 0f, dt);
                    else if (airSteering.X != 0f || airSteering.Z != 0f)
                        TurnAirToward(id, ref u, SteerAirBearing(u.yaw), dt);
                    float terrainH = terrain.HeightAt((int)u.x, (int)u.z);
                    float arriveGround = FollowsTerrain(id) ? terrainH : terrain.HeightAt((int)dx, (int)dz);
                    AirClimbToward(id, arriveGround + agl, dt);
                    AirSeparate(id, ref u, dt);
                    AirAvoidEdge(id, ref u, dt);
                    AirIntegrate(id, ref u, dt);
                    return dist <= ArrivalM || (IsForwardOnly(id) && dist <= arrivalR);
                }
                // Cruise bleeds speed from ~340 m out. Inside 300 m the
                // terminal phase holds a constant speed: a distance-coupled
                // target settles into a self-sustaining orbit, while a
                // constant speed spirals into the arrival disc.
                // F-038: quad-plus flies the time-optimal stopping curve
                // instead of the distance-coupled crawl, so the fastest way
                // to the destination is actually fast.
                bool quad = airClass[id] == AirMovementClass.QuadPlus;
                float want;
                if (IsForwardOnly(id) && dist < 300f && minSpeedMS[id] > 0f)
                    want = Math.Min(speed, minSpeedMS[id]);
                else if (quad)
                    want = speed;
                else
                    want = Math.Min(speed, Math.Max(IsForwardOnly(id) ? minSpeedMS[id] : 0f, dist * 0.15f));
                if (IsRotary(id))
                {
                    float bearing = (float)Math.Atan2(ox, oz);
                    float approach = quad
                        ? Math.Min(want, (float)Math.Sqrt(2f * Math.Max(forwardAcceleration[id], 1f) *
                            Math.Max(0f, dist - ArrivalM)) + 1f)
                        : Math.Min(want, dist * 1.0f);
                    SteerAirVelocity(id, ref u, bearing, approach, dt,
                        faceBearing: !quad);
                }
                else
                {
                    float bearing = (float)Math.Atan2(ox, oz);
                    TurnAirToward(id, ref u, SteerAirBearing(bearing), dt);
                    float sp = CurrentSpeed(id);
                    if (sp < want)
                    {
                        float add = forwardAcceleration[id] * dt;
                        velXMS[id] += (float)Math.Sin(u.yaw) * add;
                        velZMS[id] += (float)Math.Cos(u.yaw) * add;
                    }
                    else if (sp > want)
                    {
                        float cut = Math.Min(sp - want, Math.Max(braking[id], 1f) * dt);
                        velXMS[id] *= (sp - cut) / sp;
                        velZMS[id] *= (sp - cut) / sp;
                    }
                    AirAutoThrottle(id, ref u, dt);
                }
                float terrainH2 = terrain.HeightAt((int)u.x, (int)u.z);
                float refGround = FollowsTerrain(id) ? terrainH2 : terrain.HeightAt((int)dx, (int)dz);
                AirClimbToward(id, refGround + agl, dt);
                AirSeparate(id, ref u, dt);
                AirAvoidEdge(id, ref u, dt);
                AirIntegrate(id, ref u, dt);
                return false;
            }

            // Forward-only loiter circle around a ground point at the given
            // AGL. Minimum orbit distance comes from the turn radius and the
            // minimum speed: R >= max(turnRadius, minSpeed / yawRate).
            internal float MinOrbitM(int id)
            {
                float r = turnRadius[id];
                float w = rotRad[id] > 0f ? rotRad[id] : 0.5f;
                return Math.Max(r, minSpeedMS[id] / w);
            }

            void AirOrbitPoint(int id, ref TrackedUnit u, float cx, float cz, float agl, float dt)
            {
                float ox = cx - u.x, oz = cz - u.z;
                float dist = (float)Math.Sqrt(ox * ox + oz * oz);
                float bearing = (float)Math.Atan2(ox, oz);
                if (orbitSide[id] == 0)
                {
                    float right = WrapPiLocal(bearing + (float)Math.PI * 0.5f - u.yaw);
                    float left = WrapPiLocal(bearing - (float)Math.PI * 0.5f - u.yaw);
                    orbitSide[id] = Math.Abs(right) <= Math.Abs(left) ? 1 : -1;
                }
                float r = Math.Max(MinOrbitM(id), 10f);
                float off = 90f - Math.Max(-45f, Math.Min(45f, (dist - r) / r * 45f));
                float desired = bearing + orbitSide[id] * off * (float)Math.PI / 180f;
                TurnAirToward(id, ref u, SteerAirBearing(desired), dt);
                float loiter = Math.Max(minSpeedMS[id], topSpeed[id] * 0.3f);
                float sp = CurrentSpeed(id);
                if (sp < loiter)
                {
                    float add = Math.Max(forwardAcceleration[id], 1f) * dt;
                    velXMS[id] += (float)Math.Sin(u.yaw) * add;
                    velZMS[id] += (float)Math.Cos(u.yaw) * add;
                }
                else if (sp > Math.Max(loiter, minSpeedMS[id]) * 1.5f && braking[id] > 0f)
                {
                    float cut = Math.Min(sp - loiter, braking[id] * dt);
                    velXMS[id] *= (sp - cut) / sp;
                    velZMS[id] *= (sp - cut) / sp;
                }
                AirAutoThrottle(id, ref u, dt);
                float terrainH = terrain.HeightAt((int)u.x, (int)u.z);
                float refGround = FollowsTerrain(id) ? terrainH : terrain.HeightAt((int)cx, (int)cz);
                AirClimbToward(id, refGround + agl, dt);
                AirSeparate(id, ref u, dt);
                AirAvoidEdge(id, ref u, dt);
                AirIntegrate(id, ref u, dt);
            }

            // F-038: quad-plus translates without turning. The nose (true
            // forward for weapons and vision) keeps its yaw while the
            // velocity steers freely, including backward and sideways.
            // Other rotary classes keep the old nose-follows-travel
            // behavior so existing helos are unaffected.
            void SteerAirVelocity(int id, ref TrackedUnit unit, float bearing, float speed, float dt,
                bool faceBearing = true)
            {
                float ax = MathF.Sin(bearing) * speed - velXMS[id];
                float az = MathF.Cos(bearing) * speed - velZMS[id];
                float step = Math.Max(forwardAcceleration[id], 1f) * dt;
                float length = MathF.Sqrt(ax * ax + az * az);
                float scale = length > step ? step / length : 1f;
                velXMS[id] += ax * scale;
                velZMS[id] += az * scale;
                if (faceBearing)
                    FaceAirBearing(id, ref unit, bearing, dt);
            }

            void FaceAirBearing(int id, ref TrackedUnit unit, float bearing, float dt)
            {
                TurnToward(ref unit.yaw, bearing, rotRad[id] * dt);
                tracker.CommitPose(unit);
            }

            void AirThrustTo(int id, TrackedUnit unit, float speed, float dt)
            {
                float add = Math.Min(Math.Max(speed - CurrentSpeed(id), 0f), Math.Max(forwardAcceleration[id], 1f) * dt);
                velXMS[id] += MathF.Sin(unit.yaw) * add;
                velZMS[id] += MathF.Cos(unit.yaw) * add;
            }

            // Forward-only auto-throttle: hold at least minimum speed with
            // longitudinal thrust, never by teleporting the velocity.
            void AirAutoThrottle(int id, ref TrackedUnit u, float dt)
            {
                if (!IsForwardOnly(id)) return;
                float sp = CurrentSpeed(id);
                if (sp < minSpeedMS[id] && minSpeedMS[id] > 0f)
                {
                    float add = Math.Max(forwardAcceleration[id], 1f) * dt;
                    velXMS[id] += (float)Math.Sin(u.yaw) * add;
                    velZMS[id] += (float)Math.Cos(u.yaw) * add;
                }
            }

            float CurrentSpeed(int id) =>
                (float)Math.Sqrt(velXMS[id] * velXMS[id] + velZMS[id] * velZMS[id]);

            internal float AirSpeed3D(int id)
            {
                float h = CurrentSpeed(id);
                float v = vertMS[id];
                return (float)Math.Sqrt(h * h + v * v);
            }

            // Yaw toward a bearing at the yaw rate, same at all airspeeds
            // (F-037): no speed-scaled turn factor. Returns the applied rate.
            float TurnAirToward(int id, ref TrackedUnit u, float desired, float dt)
            {
                float before = u.yaw;
                float err = WrapPiLocal(desired - u.yaw);
                float step = rotRad[id] * dt;
                if (err > step) u.yaw += step;
                else if (err < -step) u.yaw -= step;
                else u.yaw = desired;
                u.yaw = WrapPiLocal(u.yaw);
                tracker.CommitPose(u);
                float applied = WrapPiLocal(u.yaw - before) / Math.Max(dt, 1e-6f);
                rollRad[id] = Math.Max(-0.5f, Math.Min(0.5f, -applied * CurrentSpeed(id) * 0.02f));
                AirBankToward(id, dt);
                return applied;
            }

            // Banked lift (F-037): a forward-only aircraft rolls into its
            // turn and the lift vector pulls the momentum vector toward the
            // nose, limited to BankAuthorityMps2 of lateral acceleration.
            // Without this, longitudinal thrust alone cannot tighten an
            // orbit: the required centripetal force exceeds it and the
            // arrival disc is unreachable. Drift persists because the pull
            // is capped and lags the yaw rate.
            internal const float BankAuthorityMps2 = 8f;

            void AirBankToward(int id, float dt)
            {
                float sp = CurrentSpeed(id);
                if (sp < 0.5f) return;
                TrackedUnit u;
                if (!tracker.TryGet(id, out u)) return;
                float velBearing = (float)Math.Atan2(velXMS[id], velZMS[id]);
                float err = WrapPiLocal(u.yaw - velBearing);
                float maxTurn = BankAuthorityMps2 * dt / sp;
                float turn = Math.Max(-maxTurn, Math.Min(maxTurn, err));
                float s = (float)Math.Sin(turn), c = (float)Math.Cos(turn);
                float vx = velXMS[id] * c + velZMS[id] * s;
                float vz = -velXMS[id] * s + velZMS[id] * c;
                velXMS[id] = vx;
                velZMS[id] = vz;
            }

            static float WrapPiLocal(float a)
            {
                while (a > MathF.PI) a -= MathF.PI * 2f;
                while (a <= -MathF.PI) a += MathF.PI * 2f;
                return a;
            }

            // Vertical speed toward an absolute altitude with the
            // gravity-lift tax (F-037): climbs pay, descents benefit.
            void AirClimbToward(int id, float wantY, float dt)
            {
                float dy = wantY - BaseY(id);
                float climb = Math.Max(1f, vertAccelMS2[id] - gravAssistMS2[id]);
                float sink = vertAccelMS2[id] + gravAssistMS2[id];
                float want = Math.Max(-sink * 10f, Math.Min(climb * 10f, dy * 2f));
                float rate = dy > 0f ? climb : sink;
                float step = rate * dt;
                // Deck flight budgets for this tick's travel before braking on later ticks.
                float stop = IsDeckFlight(id)
                    ? (float)Math.Sqrt(step * step + 2f * rate * Math.Abs(dy)) - step
                    : (float)Math.Sqrt(2f * rate * Math.Max(Math.Abs(dy) - 0.5f, 0f));
                want = Math.Max(-stop, Math.Min(stop, want));
                float dv = want - vertMS[id];
                vertMS[id] += Math.Max(-step, Math.Min(step, dv));
            }

            float AirClampAlt(int id, float terrainH, float wantY)
            {
                float floor = terrainH + minFlightM[id];
                if (maxHeightM[id] > 0f) return Math.Min(Math.Max(wantY, floor), terrainH + maxHeightM[id]);
                return Math.Max(wantY, floor);
            }

            void AirBrakeTo(int id, float speed, float dt)
            {
                float sp = CurrentSpeed(id);
                if (sp <= speed) return;
                float cut = Math.Min(sp - speed, Math.Max(braking[id], 1f) * dt);
                if (cut <= 0f || sp <= 0f) return;
                velXMS[id] *= (sp - cut) / sp;
                velZMS[id] *= (sp - cut) / sp;
            }

            void DecelerateAir(int id, ref TrackedUnit u, float dt)
            {
                if (IsRotary(id)) AirBrakeTo(id, 0f, dt);
                else AirBrakeTo(id, minSpeedMS[id], dt);
                AirIntegrate(id, ref u, dt);
            }

            void AirIntegrate(int id, ref TrackedUnit u, float dt)
            {
                nativePositions.TryAdvanceAir(ref u, velXMS[id] * 1000d, velZMS[id] * 1000d, dt);
                // Read back clamped axes so the momentum state cannot
                // balloon while the position is pinned at the map edge.
                velXMS[id] = nativePositions.VelXMS(id);
                velZMS[id] = nativePositions.VelZMS(id);
                float cap = Math.Max(topSpeed[id] * 1.5f, 30f);
                float sp = CurrentSpeed(id);
                if (sp > cap && sp > 0f)
                {
                    velXMS[id] *= cap / sp;
                    velZMS[id] *= cap / sp;
                }
                SetBaseY(id, BaseY(id) + vertMS[id] * dt);
                tracker.CommitPose(u);
            }

            void AirUpdatePose(int id, float dt)
            {
                if (airClass[id] == AirMovementClass.QuadPlus)
                {
                    // F-038 thrust-vector tilt: lean into horizontal
                    // acceleration resolved in the nose frame, level when
                    // unaccelerated. Positive pitch is nose-up, so forward
                    // accel pitches the nose down; lateral accel banks into
                    // the turn. Hard-clamped below inversion and smoothed
                    // fast so the attitude leads the yaw rate.
                    float step = Math.Max(dt, 1e-6f);
                    float ax = (velXMS[id] - quadPrevVelX[id]) / step;
                    float az = (velZMS[id] - quadPrevVelZ[id]) / step;
                    TrackedUnit qp;
                    float yaw = tracker.TryGet(id, out qp) ? qp.yaw : 0f;
                    float sin = MathF.Sin(yaw), cos = MathF.Cos(yaw);
                    float fwd = ax * sin + az * cos;
                    float lat = ax * cos - az * sin;
                    float k = Math.Min(1f, QuadTiltSmoothPerS * dt);
                    float pitchT = Math.Max(-QuadTiltMaxRad,
                        Math.Min(QuadTiltMaxRad, -fwd * QuadTiltPerAccel));
                    float rollT = Math.Max(-QuadTiltMaxRad,
                        Math.Min(QuadTiltMaxRad, -lat * QuadTiltPerAccel));
                    pitchRad[id] += (pitchT - pitchRad[id]) * k;
                    rollRad[id] += (rollT - rollRad[id]) * k;
                    quadPrevVelX[id] = velXMS[id];
                    quadPrevVelZ[id] = velZMS[id];
                    return;
                }
                float hSpeed = CurrentSpeed(id);
                if (hSpeed > 0.5f)
                    pitchRad[id] = Math.Max(-0.6f, Math.Min(0.6f, (float)Math.Atan2(vertMS[id], hSpeed)));
                else
                    pitchRad[id] *= 0.9f;
            }

            // F-036: steer away from the map edge; the clamp below is a
            // backstop and never counts as a collision.
            void AirAvoidEdge(int id, ref TrackedUnit u, float dt)
            {
                float margin = Math.Min(EdgeMarginM, EdgeMarginFraction * Math.Min(terrain.Width, terrain.Height));
                if (margin <= 1f) return;
                float cx = terrain.Width * 0.5f, cz = terrain.Height * 0.5f;
                bool near = u.x < margin || u.z < margin ||
                    u.x > terrain.Width - margin || u.z > terrain.Height - margin;
                if (!near) return;
                if (IsRotary(id))
                {
                    float bearing = (float)Math.Atan2(cx - u.x, cz - u.z);
                    float step = Math.Max(forwardAcceleration[id], 2f) * dt;
                    velXMS[id] += (float)Math.Sin(bearing) * step;
                    velZMS[id] += (float)Math.Cos(bearing) * step;
                }
                else
                {
                    float bearing = (float)Math.Atan2(cx - u.x, cz - u.z);
                    float toCenter = (float)Math.Sqrt((cx - u.x) * (cx - u.x) + (cz - u.z) * (cz - u.z));
                    if (toCenter > 1f)
                        TurnAirToward(id, ref u, bearing, dt);
                }
            }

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
                    return;
                }

                float ground = terrain.HeightAt((int)unit.x, (int)unit.z);
                float agl = BaseY(id) - ground;
                if (plan.Duration <= 0f)
                {
                    if (minLandM[id] == 0f)
                    {
                        float dx = stopX - unit.x, dz = stopZ - unit.z;
                        if (dx * dx + dz * dz <= 0.09f && CurrentSpeed(id) <= 0.5f &&
                            agl <= minFlightM[id] + 0.8f)
                        {
                            StartLandingFinal(id, unit, agl, Math.Max(2f, agl / 3f));
                        }
                        else
                        {
                            // A vertical landing is an explicit capability, even on a forward-only unit.
                            float distance = MathF.Sqrt(dx * dx + dz * dz);
                            float speed = Math.Min(topSpeed[id], distance);
                            SteerAirVelocity(id, ref unit, MathF.Atan2(dx, dz), speed, dt);
                            AirClimbToward(id, ground + minFlightM[id], dt);
                            AirSeparate(id, ref unit, dt);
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
                velXMS[id] = (stopX - plan.EntryX) * positionRate;
                velZMS[id] = (stopZ - plan.EntryZ) * positionRate;
                vertMS[id] = (nextGround + height - BaseY(id)) / dt;
                SetBaseY(id, nextGround + height);
                if (progress < 1f)
                    return;

                velXMS[id] = velZMS[id] = vertMS[id] = 0f;
                landed[id] = true;
                orbitSide[id] = 0;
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
                float stagingDistance = Math.Max(30f, MinOrbitM(id) * 3f);
                if (along > corridor)
                    plan.OnFinalApproach = false;
                if (!plan.OnFinalApproach && agl <= minFlightM[id] + 2f && along <= corridor &&
                    Math.Abs(cross) <= Math.Max(corridor, -along * 0.5f))
                    plan.OnFinalApproach = true;

                float bearingError = Math.Abs(WrapPiLocal(plan.Heading - unit.yaw));
                if (plan.OnFinalApproach && along >= -corridor && along <= corridor &&
                    Math.Abs(cross) <= corridor && agl <= minFlightM[id] + 0.8f &&
                    (IsRotary(id) || bearingError <= 0.25f) &&
                    CurrentSpeed(id) >= speed * 0.8f && CurrentSpeed(id) <= speed * 1.2f)
                {
                    float dxStop = orders[id].destX - unit.x, dzStop = orders[id].destZ - unit.z;
                    float distance = MathF.Sqrt(dxStop * dxStop + dzStop * dzStop);
                    float heading = MathF.Atan2(dxStop, dzStop);
                    if (StripRun(id, unit.x, unit.z, heading, distance) >= distance)
                    {
                        plan.Heading = heading;
                        StartLandingFinal(id, unit, agl, 2f * distance / speed);
                        return true;
                    }
                }

                if (!plan.OnFinalApproach)
                {
                    AirTravel(id, ref unit, plan.EntryX - sin * stagingDistance, plan.EntryZ - cos * stagingDistance,
                        minFlightM[id], speed, dt, now);
                    return false;
                }

                float bearing = plan.Heading - MathF.Atan2(cross, Math.Max(15f, -along));
                if (IsRotary(id))
                    SteerAirVelocity(id, ref unit, bearing, speed, dt);
                else
                {
                    TurnAirToward(id, ref unit, SteerAirBearing(bearing), dt);
                    AirBrakeTo(id, speed, dt);
                    AirThrustTo(id, unit, speed, dt);
                }
                AirClimbToward(id, terrain.HeightAt((int)unit.x, (int)unit.z) + minFlightM[id], dt);
                AirSeparate(id, ref unit, dt);
                AirAvoidEdge(id, ref unit, dt);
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
                if (order == UnitOrder.Idle || order == UnitOrder.HoldFire || order == UnitOrder.Hide ||
                    order == UnitOrder.Board)
                {
                    SetBaseY(id, terrainH);
                    vertMS[id] = 0f;
                    velXMS[id] = velZMS[id] = 0f;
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
                    float step = Math.Max(1f, vertAccelMS2[id] - gravAssistMS2[id]) * dt;
                    vertMS[id] = Math.Min(vertMS[id] + step, 10f);
                    SetBaseY(id, BaseY(id) + vertMS[id] * dt);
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
                    vertMS[id] = 0f;
                    velXMS[id] = velZMS[id] = 0f;
                    return;
                }
                TurnAirToward(id, ref u, bestHdg, dt);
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
                        vertMS[id] = 0f;
                        velXMS[id] += (float)Math.Sin(u.yaw) * accel * dt;
                        velZMS[id] += (float)Math.Cos(u.yaw) * accel * dt;
                        tracker.TryAdvance(ref u, velXMS[id] * 1000d, velZMS[id] * 1000d, dt, terrain);
                        tracker.CommitPose(u);
                        return;
                    }
                    else
                    {
                        // Rotating: ground roll (traverse-checked) plus the
                        // climb-out on BaseY.
                        float step = Math.Max(1f, vertAccelMS2[id] - gravAssistMS2[id]) * dt;
                        vertMS[id] = Math.Min(vertMS[id] + step, 10f);
                        SetBaseY(id, BaseY(id) + vertMS[id] * dt);
                    }
                }
                else
                {
                    // Slow taxi toward alignment, on the ground.
                    SetBaseY(id, terrainH);
                    vertMS[id] = 0f;
                    velXMS[id] = (float)Math.Sin(u.yaw) * taxiMS[id];
                    velZMS[id] = (float)Math.Cos(u.yaw) * taxiMS[id];
                    tracker.TryAdvance(ref u, velXMS[id] * 1000d, velZMS[id] * 1000d, dt, terrain);
                    tracker.CommitPose(u);
                    return;
                }
                tracker.TryAdvance(ref u, velXMS[id] * 1000d, velZMS[id] * 1000d, dt, terrain);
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
                velXMS[id] = MathF.Sin(u.yaw) * speed;
                velZMS[id] = MathF.Cos(u.yaw) * speed;

                float clearance = AirClampAlt(id, terrainH, terrainH + minFlightM[id]);
                float lift = Math.Max(TakeoffAssistMinLiftMS2, accel * 1.5f);
                float step = lift * dt;
                float rise = Math.Max(0f, clearance - BaseY(id));
                // Accelerate up the ramp and brake into level flight at the clearance height.
                float desired = MathF.Sqrt(step * step + 2f * lift * rise) - step;
                vertMS[id] += Math.Clamp(desired - vertMS[id], -step, step);
                pitchRad[id] = MathF.Atan2(vertMS[id], Math.Max(0.01f, speed));
                rollRad[id] = 0f;
                if (ignition) EmitAirEvent(id, AirEventKind.TakeoffAssist, u);
                AirIntegrate(id, ref u, dt);
                if (landed[id] && clearance - BaseY(id) <= 0.05f && speed >= minSpeedMS[id])
                {
                    SetBaseY(id, clearance);
                    vertMS[id] = 0f;
                    landed[id] = false;
                    orbitSide[id] = 0;
                    EmitAirEvent(id, AirEventKind.TookOff, u);
                }
            }

            readonly System.Collections.Generic.Queue<(int Id, PointCm Source, SimShot Ray, float Time)> airWarheads = new();
            bool resolvingAirWarheads;

            void QueueAirWarhead(int id, TrackedUnit u, float now)
            {
                // Remove the munition from blast geometry before processing any queued bursts.
                vaporize[id] = true;
                EmitAirEvent(id, AirEventKind.Detonated, u);
                if (warheadForwardReachCm[id] <= 0 && warheadCasualtyCm[id] <= 0)
                    return;
                var source = new PointCm((int)Math.Round(u.x * 100d), (int)Math.Round(u.z * 100d),
                    (int)Math.Round((BaseY(id) + TopHeightM(id) * 0.5f) * 100d));
                var ray = warheadForwardReachCm[id] > 0 ? MakeWarheadRay(u, source) : default;
                airWarheads.Enqueue((id, source, ray, now));
            }

            SimShot MakeWarheadRay(TrackedUnit unit, PointCm center)
            {
                int id = unit.id;
                SimDirectAim.SinCosFull(WrapAngle(WeaponHeading(unit)), out long yawSin, out long yawCos);
                SimDirectAim.SinCosFull(Angle(pitchRad[id]), out long pitchSin, out long pitchCos);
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
                        if (warhead.Ray.maxDistMm > 0)
                        {
                            ResolveDirectionalWarhead(warhead.Ray, warheadMaxDirectMhp[id], warhead.Time);
                            continue;
                        }
                        var eq = new ExplosionEquations(warheadLethalCm[id], warheadCasualtyCm[id],
                            warheadBlast[id], warheadFrag[id]);
                        scene ??= new ExplosionScene(airWorld, terrain);
                        scene.Resolve(warhead.Source, eq, (uint)(airWorld.Tick + 1), warhead.Time);
                    }
                }
                finally
                {
                    resolvingAirWarheads = false;
                }
            }

            void EmitAirEvent(int id, AirEventKind kind, TrackedUnit u)
            {
                var list = airWorld != null ? airWorld.GameplayAirEvents() : null;
                if (list == null)
                    return;
                list.Add(new AirEvent
                {
                    unitId = id, kind = kind, x = u.x, y = BaseY(id), z = u.z,
                    vx = velXMS[id], vy = vertMS[id], vz = velZMS[id],
                    yaw = u.yaw, pitch = pitchRad[id], roll = rollRad[id]
                });
            }
        }
    }
}
