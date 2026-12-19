using System;
using System.Collections.Generic;
using System.Numerics;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        public partial class GameplayUnits
        {
            readonly List<int> airSlots = new List<int>();
            readonly List<uint> airCandidates = new List<uint>();
            readonly List<uint> airBuildings = new List<uint>();
            readonly AirFrame[] airFrames;
            readonly AirContactResult[] airContacts;
            readonly AirAdvisory[] airAdvisories;
            Vector3 airSteering;
            float airIndexPadding;

            struct AirFrame
            {
                internal Vector3 Base, Velocity;
                internal bool Landed;
            }

            internal struct AirContactResult
            {
                internal bool Hit;
                internal float Time;
                internal AirDetonationCause Cause;
                internal int UnitId;

                internal void Offer(float time, AirDetonationCause cause, int unitId = -1)
                {
                    if (!Hit || time < Time)
                    {
                        Hit = true;
                        Time = time;
                        Cause = cause;
                        UnitId = unitId;
                    }
                }
            }

            struct AirAdvisory
            {
                internal bool Valid, Dive, TerrainClearance;
                internal int Target;
                internal Vector2 Aim;
                internal Vector3 Steering;
                internal float Floor;
            }

            readonly struct AirBox
            {
                internal readonly Vector3 Center, Forward, Right;
                internal readonly float Width, Length, Height;

                internal AirBox(Vector3 center, float width, float length, float height, float yaw)
                {
                    Center = center;
                    Width = width;
                    Length = length;
                    Height = height;
                    Forward = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
                    Right = new Vector3(Forward.Z, 0f, -Forward.X);
                }

                internal float Radius => MathF.Sqrt(Width * Width + Length * Length);

                internal float Extent(Vector3 axis) =>
                    Math.Abs(Vector3.Dot(axis, Right)) * Width + Math.Abs(Vector3.Dot(axis, Forward)) * Length;

                internal float DistanceSquaredToCorner(Vector3 point)
                {
                    Vector3 offset = point - Center;
                    float x = Math.Max(0f, Math.Abs(Vector3.Dot(offset, Right)) - Width);
                    float z = Math.Max(0f, Math.Abs(Vector3.Dot(offset, Forward)) - Length);
                    return x * x + z * z;
                }
            }

            float HitboxHalfWidth(int id) => hitboxHalfWidthMm[id] * 0.001f;
            float HitboxHalfLength(int id) => hitboxHalfLengthMm[id] * 0.001f;
            Vector3 AirBase(TrackedUnit unit) => new Vector3(unit.x, BaseY(unit.id), unit.z);

            AirBox UnitAirBox(TrackedUnit unit, Vector3 basePosition)
            {
                float halfHeight = TopHeightM(unit.id) * 0.5f;
                return new AirBox(basePosition + Vector3.UnitY * halfHeight,
                    HitboxHalfWidth(unit.id), HitboxHalfLength(unit.id), halfHeight, unit.yaw);
            }

            static AirBox BuildingAirBox(Occluder box) =>
                new AirBox(new Vector3((box.Min.X + (float)box.Max.X) * 0.005f,
                    (box.Min.Z + (float)box.Max.Z) * 0.005f, (box.Min.Y + (float)box.Max.Y) * 0.005f),
                    (box.Max.X - box.Min.X) * 0.005f, (box.Max.Y - box.Min.Y) * 0.005f,
                    (box.Max.Z - box.Min.Z) * 0.005f, 0f);

            internal void CaptureAirFrames()
            {
                if (airSlots.Count == 0) return;
                airIndexPadding = 0f;
                for (int i = 0; i < tracker.Count; i++)
                {
                    var unit = tracker.Slot(i);
                    int id = unit.id;
                    airFrames[id] = new AirFrame
                    {
                        Base = AirBase(unit),
                        Velocity = isAir[id]
                            ? AirVelocity(id)
                            : new Vector3(nativePositions.VelXMS(id), 0f, nativePositions.VelZMS(id)),
                        Landed = landed[id]
                    };
                    float width = HitboxHalfWidth(id), length = HitboxHalfLength(id);
                    airIndexPadding = Math.Max(airIndexPadding, MathF.Sqrt(width * width + length * length) - unit.radius);
                }
            }

            static BoundsCm FlightBounds(Vector3 start, Vector3 end, float pad) =>
                new BoundsCm((int)MathF.Floor((Math.Min(start.X, end.X) - pad) * 100f),
                    (int)MathF.Floor((Math.Min(start.Z, end.Z) - pad) * 100f),
                    (int)MathF.Ceiling((Math.Max(start.X, end.X) + pad) * 100f),
                    (int)MathF.Ceiling((Math.Max(start.Z, end.Z) + pad) * 100f));

            void UpdateAirAdvisory(int id, TrackedUnit unit, int target = -1, Vector2? divePoint = null,
                bool maintainTerrainClearance = true)
            {
                ref var advisory = ref airAdvisories[id];
                bool dive = divePoint.HasValue;
                Vector2 aim = dive && target < 0 ? divePoint.Value : default;
                if (AirCheckDue(id))
                {
                    Vector3 steering = PredictAirSeparation(id, unit, target, divePoint, maintainTerrainClearance);
                    advisory = new AirAdvisory
                    {
                        Valid = true, Dive = dive, TerrainClearance = maintainTerrainClearance,
                        Target = target, Aim = aim, Steering = steering, Floor = forecastFlightFloor
                    };
                }
                else if (advisory.Dive != dive || advisory.Target != target || advisory.Aim != aim ||
                    advisory.TerrainClearance != maintainTerrainClearance)
                    advisory = default;

                if (advisory.Valid)
                {
                    airSteering = advisory.Steering;
                    forecastFlightFloor = advisory.Floor;
                }
            }

            Vector3 PredictAirSeparation(int id, TrackedUnit unit, int ignoredUnit, Vector2? divePoint,
                bool maintainTerrainClearance)
            {
                var frame = airFrames[id];
                AirBox body = UnitAirBox(unit, frame.Base);
                float speed = new Vector2(frame.Velocity.X, frame.Velocity.Z).Length();
                float rotation = flightLimits[id].Roll * FlightMotion.RadiansPerMicrodegree * SimMath.TickRate;
                float rollLead = Math.Min(4f, 0.5f / Math.Max(0.1f, rotation));
                float horizon = 2f + Math.Min(2f, speed / 20f) + rollLead;
                if (IsForwardOnly(id))
                    horizon += Math.Min(3f, 0.35f / TurnRateAt(id, speed));
                float clearance = BodyLengthM(id) * (IsForwardOnly(id) ? 5f : 2f);
                Vector3 future = frame.Base + frame.Velocity * horizon;
                // An elongated box follows travel, with only a local margin
                // to the sides and rear. A hovering unit searches locally.
                BoundsCm area = FlightBounds(frame.Base, future, clearance + body.Radius + airIndexPadding + 8f);
                nativePositions.QueryAirBounds(area, airCandidates);
                Vector3 response = Vector3.Zero;
                foreach (uint key in airCandidates)
                {
                    int other = (int)key - 1;
                    if (other == id || other == ignoredUnit || !IsAlive(other) || IsInside(other) || IsRiding(other) ||
                        !tracker.TryGet(other, out var target))
                        continue;
                    AirBox targetBody = UnitAirBox(target, airFrames[other].Base);
                    if (divePoint.HasValue && Vector2.Distance(divePoint.Value,
                        new Vector2(targetBody.Center.X, targetBody.Center.Z)) <= clearance + targetBody.Radius)
                        continue;
                    response += PredictClearance(body, frame.Velocity, targetBody, airFrames[other].Velocity,
                        clearance, horizon, id < other);
                }

                if (airWorld.buildingRayIndex != null)
                {
                    airWorld.buildingRayIndex.Query(area, airBuildings);
                    foreach (uint key in airBuildings)
                    {
                        AirBox building = BuildingAirBox(airWorld.buildingRayBoxes[key]);
                        if (divePoint.HasValue && building.DistanceSquaredToCorner(
                            new Vector3(divePoint.Value.X, 0f, divePoint.Value.Y)) == 0f)
                            continue;
                        response += PredictClearance(body, frame.Velocity, building,
                            Vector3.Zero, clearance, horizon, true);
                    }
                }

                if (maintainTerrainClearance)
                {
                    // Look uphill along the velocity vector so the climb can start before a rise.
                    // Intervene if the forecast falls more than half a metre below minimum clearance.
                    float descentLimitY = float.NegativeInfinity;
                    float localGround = terrain.HeightAt((int)unit.x, (int)unit.z);
                    if (IsDeckFlight(id) || orders[id].order == UnitOrder.Land)
                    {
                        // A controlled descent brakes at the local floor. Keep forecasting terrain rises
                        // and any descent too fast to brake before reaching the floor.
                        float ground = localGround;
                        float descent = Math.Max(0f, -frame.Velocity.Y);
                        float brakingRate = ClimbAuthority(id);
                        float stopY = frame.Base.Y - descent * descent / (2f * brakingRate);
                        descentLimitY = Math.Min(stopY, ground + minFlightM[id]);
                    }
                    int samples = Math.Max(1, (int)MathF.Ceiling(speed * horizon / 4f));
                    for (int i = 0; i <= samples; i++)
                    {
                        Vector3 point = Vector3.Lerp(frame.Base, future, i / (float)samples);
                        if (!terrain.InBounds((int)MathF.Floor(point.X), (int)MathF.Floor(point.Z))) continue;
                        float sample = terrain.HeightAt((int)point.X, (int)point.Z);
                        if (sample > localGround + 0.05f && i <= samples / 2)
                            forecastFlightFloor = Math.Max(forecastFlightFloor, sample + minFlightM[id]);
                        float gap = Math.Max(point.Y, descentLimitY) - sample;
                        float deficit = minFlightM[id] - gap - 0.5f;
                        if (deficit > 0f)
                            response.Y = Math.Max(response.Y, Math.Min(2f, 0.3f + deficit / Math.Max(1f, minFlightM[id])));
                    }
                }
                return response;
            }

            static Vector3 PredictClearance(AirBox body, Vector3 velocity, AirBox target, Vector3 targetVelocity,
                float clearance, float horizon, bool climbOnTie)
            {
                Vector3 offset = body.Center - target.Center;
                Vector3 relative = velocity - targetVelocity;
                float relativeSpeedSquared = relative.LengthSquared();
                float time = relativeSpeedSquared > 0.0001f
                    ? Math.Clamp(-Vector3.Dot(offset, relative) / relativeSpeedSquared, 0f, horizon) : 0f;
                Vector3 separation = offset + relative * time;
                float limit = clearance + 5f;
                if (Math.Abs(separation.Y) > body.Height + target.Height + limit ||
                    new Vector2(separation.X, separation.Z).Length() > body.Radius + target.Radius + limit)
                    return Vector3.Zero;
                float gap = SurfaceGap(body, target, separation);
                if (gap >= limit) return Vector3.Zero;

                float strength = (limit - gap) / Math.Max(1f, clearance);
                float horizontal = MathF.Sqrt(separation.X * separation.X + separation.Z * separation.Z);
                // If the courses intersect, use the approaching side to pick
                // a consistent turn. A head-on pair turns to their own right.
                Vector3 away = horizontal > 0.5f ? separation
                    : new Vector3(offset.X - relative.X, separation.Y, offset.Z - relative.Z);
                float run = Math.Max(0.5f, MathF.Sqrt(away.X * away.X + away.Z * away.Z));
                return new Vector3((away.X - away.Z) / run,
                    Math.Abs(separation.Y) > 0.1f ? MathF.Sign(separation.Y) : climbOnTie ? 1f : -1f,
                    (away.Z + away.X) / run) * strength;
            }

            static float SurfaceGap(AirBox a, AirBox b, Vector3 aMinusB)
            {
                float vertical = Math.Max(0f, Math.Abs(aMinusB.Y) - a.Height - b.Height);
                if (!SeparatedOnAxis(a, b, aMinusB, a.Forward) && !SeparatedOnAxis(a, b, aMinusB, a.Right) &&
                    !SeparatedOnAxis(a, b, aMinusB, b.Forward) && !SeparatedOnAxis(a, b, aMinusB, b.Right))
                    return vertical;

                // Disjoint rectangles attain their closest distance at a
                // vertex of at least one box. Translation uses the forecast.
                float distanceSquared = float.PositiveInfinity;
                Vector3 aCenter = b.Center + aMinusB;
                for (int side = -1; side <= 1; side += 2)
                    for (int end = -1; end <= 1; end += 2)
                    {
                        Vector3 aCorner = aCenter + a.Right * (a.Width * side) + a.Forward * (a.Length * end);
                        Vector3 bCornerInAFrame = a.Center - aMinusB + b.Right * (b.Width * side) +
                            b.Forward * (b.Length * end);
                        distanceSquared = Math.Min(distanceSquared,
                            Math.Min(b.DistanceSquaredToCorner(aCorner), a.DistanceSquaredToCorner(bCornerInAFrame)));
                    }
                return MathF.Sqrt(distanceSquared + vertical * vertical);
            }

            static bool SeparatedOnAxis(AirBox a, AirBox b, Vector3 offset, Vector3 axis) =>
                Math.Abs(Vector3.Dot(offset, axis)) > a.Extent(axis) + b.Extent(axis);

            float SteerAirBearing(float bearing)
            {
                float x = MathF.Sin(bearing) + airSteering.X * 1.5f;
                float z = MathF.Cos(bearing) + airSteering.Z * 1.5f;
                return MathF.Atan2(x, z);
            }

            internal void ResolveAirContacts(float now)
            {
                if (airSlots.Count == 0) return;
                tracker.Rebuild();
                float maxMove = 0f;
                for (int i = 0; i < tracker.Count; i++)
                {
                    var unit = tracker.Slot(i);
                    Vector3 moved = AirBase(unit) - airFrames[unit.id].Base;
                    maxMove = Math.Max(maxMove, new Vector2(moved.X, moved.Z).Length());
                }

                // Sweep actual movement every tick and collect all impacts
                // before applying damage.
                foreach (int id in airSlots)
                {
                    airContacts[id] = default;
                    if (!IsAlive(id) || IsRiding(id) || (landed[id] && airFrames[id].Landed && now >= boostUntil[id]) ||
                        !tracker.TryGet(id, out var unit))
                        continue;
                    airContacts[id] = FindAirContact(unit, maxMove);
                }
                foreach (int id in airSlots)
                    if (airContacts[id].Hit && detonates[id])
                    {
                        MoveToAirImpact(id);
                        ApplyDamage(id, hp[id], now, contact: airContacts[id]);
                    }
                ResolveAirWarheads();
                foreach (int id in airSlots)
                    if (airContacts[id].Hit && !detonates[id] && IsAlive(id))
                    {
                        MoveToAirImpact(id);
                        ApplyDamage(id, hp[id], now, AirEventKind.Crashed);
                    }
            }

            void MoveToAirImpact(int id)
            {
                tracker.TryGet(id, out var unit);
                Vector3 point = Vector3.Lerp(airFrames[id].Base, AirBase(unit), airContacts[id].Time);
                nativePositions.Place(id, point.X, point.Z, unit.yaw);
                SetBaseY(id, point.Y);
            }

            AirContactResult FindAirContact(TrackedUnit unit, float maxMove)
            {
                int id = unit.id;
                Vector3 start = airFrames[id].Base, end = AirBase(unit);
                Vector3 motion = end - start;
                AirBox body = UnitAirBox(unit, start);
                AirContactResult result = default;
                bool landingGroundRoll = landed[id] || IsLandingFinal(id);
                int samples = Math.Max(1, (int)MathF.Ceiling(new Vector2(motion.X, motion.Z).Length() * 2f));
                for (int i = 0; i <= samples; i++)
                {
                    float t = i / (float)samples;
                    Vector3 point = start + motion * t;
                    float ground = terrain.HeightAt((int)point.X, (int)point.Z);
                    if (point.Y <= ground && (!landingGroundRoll || point.Y < ground - 0.05f))
                    {
                        result.Offer(t, AirDetonationCause.Terrain);
                        break;
                    }
                }
                BoundsCm area = FlightBounds(start, end, body.Radius + maxMove + airIndexPadding);
                nativePositions.QueryAirBounds(area, airCandidates);
                foreach (uint key in airCandidates)
                {
                    int other = (int)key - 1;
                    if (other == id || !IsAlive(other) || IsInside(other) || IsRiding(other) ||
                        !tracker.TryGet(other, out var target))
                        continue;
                    Vector3 targetStart = airFrames[other].Base;
                    if (SweepAirBoxes(body, UnitAirBox(target, targetStart),
                        motion - (AirBase(target) - targetStart), out float time))
                        result.Offer(time, AirDetonationCause.Unit, other);
                }
                if (airWorld.buildingRayIndex != null)
                {
                    airWorld.buildingRayIndex.Query(FlightBounds(start, end, body.Radius), airBuildings);
                    foreach (uint key in airBuildings)
                        if (SweepAirBoxes(body, BuildingAirBox(airWorld.buildingRayBoxes[key]), motion, out float time))
                            result.Offer(time, AirDetonationCause.Building);
                }
                return result;
            }

            static bool SweepAirBoxes(AirBox a, AirBox b, Vector3 motion, out float enter)
            {
                Vector3 offset = a.Center - b.Center;
                enter = 0f;
                float exit = 1f;
                return ContactInterval(offset.Y, motion.Y, a.Height + b.Height, ref enter, ref exit) &&
                    ContactAxis(a, b, offset, motion, a.Forward, ref enter, ref exit) &&
                    ContactAxis(a, b, offset, motion, a.Right, ref enter, ref exit) &&
                    ContactAxis(a, b, offset, motion, b.Forward, ref enter, ref exit) &&
                    ContactAxis(a, b, offset, motion, b.Right, ref enter, ref exit);
            }

            static bool ContactAxis(AirBox a, AirBox b, Vector3 offset, Vector3 motion, Vector3 axis,
                ref float enter, ref float exit) =>
                ContactInterval(Vector3.Dot(offset, axis), Vector3.Dot(motion, axis),
                    a.Extent(axis) + b.Extent(axis), ref enter, ref exit);

            static bool ContactInterval(float offset, float travel, float extent, ref float enter, ref float exit)
            {
                if (Math.Abs(travel) < 0.00001f) return Math.Abs(offset) <= extent;
                float t0 = (-extent - offset) / travel, t1 = (extent - offset) / travel;
                enter = Math.Max(enter, Math.Min(t0, t1));
                exit = Math.Min(exit, Math.Max(t0, t1));
                return enter <= exit;
            }
        }
    }
}
