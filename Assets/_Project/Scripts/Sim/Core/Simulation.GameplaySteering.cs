using System;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        public partial class GameplayUnits
        {
            internal void Travel(int id, ref TrackedUnit unit, float x, float z, float dt, float now)
            {
                if (Steer(id, ref unit, x, z, dt, now, ArrivalM, true))
                    FinishOrder(id);
            }

            // Gameplay owns the queue. Resolve only its active leg, using the same
            // centimeter targets and per-axis velocity bounds as direct Sim orders.
            private bool Steer(int id, ref TrackedUnit unit, float goalX, float goalZ,
                float dt, float now, float stoppingRadius, bool allowReverse = false)
            {
                int x = Centimeters(unit.x), y = Centimeters(unit.z);
                int tx = Centimeters(goalX), ty = Centimeters(goalZ);
                long dx = (long)tx - x, dy = (long)ty - y;
                double distance = Math.Sqrt(dx * dx + dy * dy);
                if (distance <= stoppingRadius * 100d)
                {
                    Decelerate(id, ref unit, dt);
                    return speedMmPerSec[id] == 0;
                }
                if (!navigation.Waypoint(x, y, ref tx, ref ty))
                {
                    Decelerate(id, ref unit, dt);
                    return false;
                }

                float bearing = MathF.Atan2(tx - x, ty - y);
                bool reverse = allowReverse && reverseSpeed[id] > 0f &&
                    distance <= reverseMoveDistance[id] * 100d &&
                    Math.Abs(WrapPi(bearing - unit.yaw)) > 2f * MathF.PI / 3f;
                if (braking[id] > 0 && (reverse ? speedMmPerSec[id] > 0 : speedMmPerSec[id] < 0))
                {
                    Decelerate(id, ref unit, dt);
                    return false;
                }
                if (reverse) bearing = WrapPi(bearing + MathF.PI);
                float error = TurnToward(ref unit.yaw, bearing, rotRad[id] * dt);
                float terrainScale = TerrainSpeedFactor(id, unit.x, unit.z);
                float limit = EffSpeed(id, now, terrainScale);
                if (braking[id] > 0)
                {
                    float run = (float)(distance / 100d) - stoppingRadius * 0.75f;
                    limit = Math.Min(limit, MathF.Sqrt(2f * braking[id] * run));
                }
                if (reverse) limit = Math.Min(limit, reverseSpeed[id] * terrainScale);
                if (turnRadius[id] > 0) limit *= Math.Max(0f, MathF.Cos(error));
                else if (reverseMoveDistance[id] > 0 && Math.Abs(error) > FaceEpsilonRad) limit = 0;

                int speed = (int)Math.Round(limit * 1000d);
                SteerToward(x, y, tx, ty, speed, dt, out int vx, out int vy);
                int target = (int)Math.Min(speed, Math.Sqrt((long)vx * vx + (long)vy * vy));
                AdvanceHull(id, ref unit, reverse ? -target : target, terrainScale, dt);
                return false;
            }

            private void Decelerate(int id, ref TrackedUnit unit, float dt)
            {
                if (speedMmPerSec[id] != 0) AdvanceHull(id, ref unit, 0, 1f, dt);
            }

            private bool AdvanceAlongHeading(ref TrackedUnit unit, double speed, float dt) =>
                tracker.TryAdvance(ref unit, MathF.Sin(unit.yaw) * speed,
                    MathF.Cos(unit.yaw) * speed, dt, terrain);

            private void AdvanceHull(int id, ref TrackedUnit unit, int target, float scale, float dt)
            {
                int initial = speedMmPerSec[id];
                float rate = Math.Abs(target) <= Math.Abs(initial) ? braking[id] :
                    scale * (target < 0 ? reverseAcceleration[id] : forwardAcceleration[id]);
                // Average the acceleration ramp and cruise interval over this tick.
                double ramp = rate > 0 ? Math.Min(dt, Math.Abs(target - initial) / (1000d * rate)) : 0;
                double final = ramp < dt ? target : initial + Math.Sign(target - initial) * 1000d * rate * ramp;
                double average = final + (initial - final) * ramp / (2d * dt);
                var start = WeaponPosition(id, unit);
                if (!AdvanceAlongHeading(ref unit, average, dt)) final = 0;
                speedMmPerSec[id] = (int)Math.Round(final);
                tracker.CommitPose(unit);
                long maxTravel = UmRound(topSpeed[id]) * phase.stepUs / 1000000L;
                if (maxTravel <= 0) return;
                var end = WeaponPosition(id, unit);
                long dx = end.X - start.X, dz = end.Z - start.Z;
                long actual = (long)SimBallistics.ISqrt((ulong)(dx * dx + dz * dz));
                movementFractionQ[id] = SimFixed.RatioQ30(Math.Min(actual, maxTravel), maxTravel);
            }
        }
    }
}
