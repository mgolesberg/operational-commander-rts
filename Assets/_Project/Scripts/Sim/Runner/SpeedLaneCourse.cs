using System;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Runner
{
    public readonly struct SpeedLane
    {
        public readonly int StartX, EndX, Y, Elevation, Speed, Acceleration, Braking;
        public readonly UnitType Type;

        // Coordinates in centimeters. Speeds and accelerations use millimeters.
        public SpeedLane(int startX, int endX, int y, int elevation, int speed, int acceleration, int braking,
            byte terrainPercent, UnitType type)
        {
            if (endX <= startX + 200L || speed <= 0 || acceleration < 0 || braking < 0 ||
                terrainPercent == 0 || terrainPercent > 100)
                throw new ArgumentException("The course requires a passable eastbound lane and valid movement values.");
            StartX = startX;
            EndX = endX;
            Y = y;
            Elevation = elevation;
            Speed = (int)((long)speed * terrainPercent / 100);
            Acceleration = (int)((long)acceleration * terrainPercent / 100);
            Braking = braking;
            Type = type;
            if (Speed == 0) throw new ArgumentException("Scaled lane speed must be positive.");
        }
    }

    public sealed class SpeedLaneCourse
    {
        private const int ArrivalRadius = 200;
        private const int TickRate = SimMath.TickRate;
        private readonly SpeedLane[] lanes;
        private readonly int[] speeds;
        private readonly ulong[] arrivals;
        private readonly Command[] batch;
        private readonly Action<Command[]> advance;

        public Simulation World { get; }
        public int Remaining { get; private set; }
        public ulong Ticks => World.Tick - 1;

        public SpeedLaneCourse(ReadOnlySpan<SpeedLane> definitions, int widthCm, int heightCm,
            Func<Simulation, Action<Command[]>> client = null)
        {
            lanes = definitions.ToArray();
            Remaining = lanes.Length;
            speeds = new int[lanes.Length];
            arrivals = new ulong[lanes.Length];
            batch = new Command[lanes.Length];
            var types = new UnitType[lanes.Length];
            for (int i = 0; i < lanes.Length; i++)
            {
                SpeedLane lane = lanes[i];
                if (lane.StartX < 0 || lane.EndX >= widthCm || lane.Y < 0 || lane.Y >= heightCm)
                    throw new ArgumentException("A lane lies outside the course.", nameof(definitions));
                types[i] = lane.Type;
                batch[i] = new Command(0, (uint)i, CommandKind.Spawn, x: lane.StartX, y: lane.Y,
                    z: lane.Elevation, type: checked((ushort)i), yaw: 16384);
            }
            World = new Simulation(lanes.Length, widthCm, heightCm, 1234, types);
            World.Step(batch);
            advance = client == null ? StepHeadless : client(World);
        }

        private void StepHeadless(Command[] commands) => World.Step(commands);

        public ulong ArrivalTick(int lane) => arrivals[lane];

        public void Step()
        {
            if (Remaining == 0) return;
            for (int i = 0; i < lanes.Length; i++)
            {
                SpeedLane lane = lanes[i];
                int distance = Math.Max(0, lane.EndX - World.GetUnit(i).X);
                int target = distance <= ArrivalRadius ? 0 : ApproachSpeed(lane, distance - 150);
                int start = speeds[i];
                int rate = target > start ? lane.Acceleration : lane.Braking;
                int delta = target - start;
                int allowed = rate / TickRate;
                int end = rate == 0 ? target : start + Math.Max(-allowed, Math.Min(allowed, delta));
                int average = end;
                if (rate > 0)
                {
                    long ramp = Math.Min(rate, Math.Abs((long)delta) * TickRate);
                    average = (int)(end + ((long)start - end) * ramp / (2L * rate));
                }
                speeds[i] = end;
                batch[i] = new Command(0, (uint)i, CommandKind.SetVelocity, (uint)i + 1, x: average);
                if (arrivals[i] == 0 && distance <= ArrivalRadius && end == 0)
                {
                    arrivals[i] = Ticks + 1;
                    Remaining--;
                }
            }
            advance(batch);
        }

        private static int ApproachSpeed(SpeedLane lane, int remainingCm)
        {
            if (lane.Braking == 0) return lane.Speed;
            ulong cap = (ulong)lane.Speed * (ulong)lane.Speed;
            ulong distance = (ulong)remainingCm * 20;
            if (distance > cap / (uint)lane.Braking) return lane.Speed;
            ulong square = distance * (uint)lane.Braking;
            uint low = 0, high = (uint)lane.Speed;
            while (low < high)
            {
                uint mid = low + (high - low + 1) / 2;
                if ((ulong)mid * mid <= square) low = mid;
                else high = mid - 1;
            }
            return (int)low;
        }
    }
}
