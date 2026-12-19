using System;
using System.IO;
using OCP;

namespace Sim.Core
{
    // World axes are east, north, up. Velocity is mm/s and the tick is 100 ms.
    internal readonly struct FlightVector
    {
        internal readonly int X, Y, Z;
        internal FlightVector(int x, int y, int z) { X = x; Y = y; Z = z; }
        internal int Length => (int)SimBallistics.ISqrt((ulong)Dot(this));
        internal long Dot(FlightVector other) => (long)X * other.X + (long)Y * other.Y + (long)Z * other.Z;
        internal FlightVector Scale(long num, long den) => new FlightVector(
            (int)(X * num / den), (int)(Y * num / den), (int)(Z * num / den));

        internal FlightVector Limit(int limit)
        {
            int length = Length;
            return length > limit ? Scale(limit, length) : this;
        }

        public static FlightVector operator +(FlightVector a, FlightVector b) =>
            new FlightVector(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static FlightVector operator -(FlightVector a, FlightVector b) =>
            new FlightVector(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    }

    internal readonly struct FlightRotation
    {
        const long Q = SimFixed.OneQ30;
        readonly long x, y, z, w;

        // Intrinsic yaw, pitch, roll. The integer angles let the pilot limit
        // each axis independently and rebuild the quaternion without drift.
        internal FlightRotation(int yaw, int pitch, int roll)
        {
            SimDirectAim.SinCosFull(-yaw / 2, out long sy, out long cy);
            SimDirectAim.SinCosFull(pitch / 2, out long sp, out long cp);
            SimDirectAim.SinCosFull(roll / 2, out long sr, out long cr);
            long px = sp * cr / Q, py = cp * sr / Q;
            long pz = sp * sr / Q, pw = cp * cr / Q;
            x = (cy * px - sy * py) / Q;
            y = (cy * py + sy * px) / Q;
            z = (cy * pz + sy * pw) / Q;
            w = (cy * pw - sy * pz) / Q;
        }

        internal FlightVector Nose => new FlightVector((int)(2 * (x * y - w * z) / Q),
            (int)(Q - 2 * (x * x + z * z) / Q), (int)(2 * (y * z + w * x) / Q));
        internal FlightVector Up => new FlightVector((int)(2 * (x * z + w * y) / Q),
            (int)(2 * (y * z - w * x) / Q), (int)(Q - 2 * (x * x + y * y) / Q));
    }

    internal struct FlightMotion
    {
        internal const int Gravity = 980; // mm/s per tick
        internal const int Drag = 600;
        internal const int QuarterTurn = 90000000;
        internal const float RadiansPerMicrodegree = (float)(Math.PI / 180000000d);
        const long Q = SimFixed.OneQ30;
        const long ConeCos = 1037154959;  // cos(15°) in Q30
        const long ConeSin = 277904834;

        internal FlightVector Velocity;
        internal int Yaw, Pitch, Roll, VerticalRemainder;
        internal FlightRotation Attitude;
        internal bool AvoidingEdge;
        internal float EdgeBearing;

        internal static int Angle(float radians) => (int)Math.Round(radians / RadiansPerMicrodegree);
        internal static int Bearing(long x, long y) => (int)SimBallistics.Atan2Udeg(x << 16, y << 16);

        internal static int Wrap(int angle)
        {
            angle %= 360000000;
            if (angle > 180000000) return angle - 360000000;
            return angle <= -180000000 ? angle + 360000000 : angle;
        }

        internal void SetAttitude(int yaw, int pitch, int roll)
        {
            Yaw = Wrap(yaw);
            Pitch = pitch;
            Roll = roll;
            Attitude = new FlightRotation(Yaw, Pitch, Roll);
        }

        internal void Turn(FlightLimits limits, int yaw, int pitch, int roll, bool extraEdgeTurn)
        {
            int yawStep = limits.Yaw * (extraEdgeTurn ? 2 : 1);
            int rollStep = limits.Roll * (extraEdgeTurn ? 2 : 1);
            SetAttitude(Yaw + Math.Clamp(Wrap(yaw - Yaw), -yawStep, yawStep),
                Pitch + Math.Clamp(pitch - Pitch, -limits.Pitch, limits.Pitch),
                Roll + Math.Clamp(roll - Roll, -rollStep, rollStep));
        }

        internal void Apply(FlightLimits limits, FlightVector request, int targetSpeed, bool rotor, bool preserveBrake = false)
        {
            int speed = Velocity.Length;
            FlightVector nose = Attitude.Nose, up = Attitude.Up;
            var gravity = new FlightVector(0, 0, -Gravity);
            FlightVector lift = Lift(limits, nose, up, speed);
            FlightVector brake = default;
            if (speed > targetSpeed)
                brake = Velocity.Scale(-Math.Min(speed - targetSpeed, limits.BrakeAt(speed)), speed);

            FlightVector axis = rotor ? up : nose;
            FlightVector required = request - gravity - lift - brake;
            FlightVector thrust = limits.ExactUp && axis.Z > Q / 8
                ? axis.Scale(Math.Clamp(required.Z * Q / axis.Z, 0, limits.Thrust), Q)
                : AlongCone(required, axis, limits.Thrust, limits.ExactUp);
            if (preserveBrake && (long)speed * 100 > (long)targetSpeed * 105)
            {
                // Trim can counter passive acceleration while decelerating.
                long axial = thrust.Dot(Velocity);
                long trim = Math.Max(0, -(gravity + lift).Dot(Velocity));
                if (axial > trim) thrust = thrust.Scale(trim, axial);
            }
            FlightVector next = (Velocity + gravity + lift + brake + thrust).Limit(limits.Top);
            int nextSpeed = next.Length;
            if (speed >= limits.Minimum - 2 && nextSpeed > 0 && nextSpeed < limits.Minimum)
                next = next.Scale(limits.Minimum, nextSpeed);
            Velocity = next;
        }

        internal FlightVector Lift(FlightLimits limits, FlightVector nose, FlightVector up, int speed)
        {
            if (!limits.Wings || speed == 0) return default;
            long alignment = Math.Clamp(nose.Dot(Velocity) / speed, 0, Q);
            long magnitude = Gravity * alignment / Q * Math.Min(speed, limits.Stall) / limits.Stall;
            return up.Scale(magnitude, Q);
        }

        internal static FlightVector AlongCone(FlightVector desired, FlightVector axis, int max, bool exact)
        {
            long axial = desired.Dot(axis) / Q;
            if (exact) return axis.Scale(Math.Clamp(axial, 0, max), Q);
            FlightVector sideways = desired - axis.Scale(axial, Q);
            int lateral = sideways.Length;
            if (lateral * ConeCos <= axial * ConeSin)
                return desired.Limit(max);
            if (lateral == 0) return default;
            long projected = Math.Clamp((axial * ConeCos + lateral * ConeSin) / Q, 0, max);
            var direction = axis.Scale(ConeCos, Q) + sideways.Scale(ConeSin, lateral);
            return direction.Scale(projected, Q);
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write(Velocity.X); writer.Write(Velocity.Y); writer.Write(Velocity.Z);
            writer.Write(Yaw); writer.Write(Pitch); writer.Write(Roll);
            writer.Write(VerticalRemainder); writer.Write(AvoidingEdge);
        }

        internal void Read(BinaryReader reader)
        {
            Velocity = new FlightVector(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            SetAttitude(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            VerticalRemainder = reader.ReadInt32();
            AvoidingEdge = reader.ReadBoolean();
        }
    }

    internal readonly struct FlightLimits
    {
        internal readonly int Top, Minimum, Stall, Thrust, Hover, DragAtTop;
        internal readonly int Yaw, Pitch, Roll;
        internal readonly bool Wings, ExactUp;

        internal FlightLimits(AirMovementClass movement, bool wings, float speed, float minimum, float stall,
            float acceleration, float turnRadiansPerSecond)
        {
            Top = Math.Max(1, ToVelocity(speed));
            Minimum = Math.Clamp(ToVelocity(minimum), 0, Top);
            Stall = Math.Clamp(ToVelocity(stall > 0f ? stall : minimum), 1, Top);
            Wings = wings;
            int rotation = Math.Clamp(FlightMotion.Angle(turnRadiansPerSecond / SimMath.TickRate), 0, FlightMotion.QuarterTurn);
            bool quad = movement == AirMovementClass.QuadPlus;
            bool forward = movement == AirMovementClass.ForwardOnly || movement == AirMovementClass.ForwardVtol;
            Hover = movement == AirMovementClass.ForwardOnly ? 0 : FlightMotion.Gravity;
            Thrust = Math.Max(0, ToVelocity(acceleration / SimMath.TickRate)) + Hover;
            ExactUp = quad;
            Roll = quad || forward ? rotation : rotation * 3 / 4;
            Pitch = forward ? Roll / 5 : quad ? Roll : Roll / 2;
            Yaw = forward ? Roll / 5 : quad ? Roll * 2 / 3 : rotation;
            DragAtTop = forward ? FlightMotion.Drag / 2 : quad ? FlightMotion.Drag : FlightMotion.Drag * 3 / 4;
        }

        internal int BrakeAt(int speed) => (int)((long)DragAtTop * Math.Min(speed, Top) / Top);
        internal static int ToVelocity(float metersPerSecond) => (int)Math.Round(metersPerSecond * 1000d);
    }
}
