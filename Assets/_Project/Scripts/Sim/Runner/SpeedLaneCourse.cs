using System;
using System.Collections.Generic;
using OCP;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Runner
{
    public readonly struct SpeedLane
    {
        public readonly SpawnArgs Spawn;
        public readonly int EndX;

        public SpeedLane(SpawnArgs spawn, int endX)
        {
            if (endX <= spawn.x * 100 + 200 || spawn.topSpeed <= 0)
                throw new ArgumentException("Expected an eastbound lane longer than the arrival radius.");
            Spawn = spawn;
            EndX = endX;
        }
    }

    public sealed class SpeedLaneCourse
    {
        private readonly ulong[] arrivals;
        private readonly Command[] moves;
        private readonly Command[] openingCommands;
        private readonly Action<Command[]> advance;

        public Simulation World { get; }
        public int Remaining { get; private set; }
        public ulong Ticks => World.Tick;

        public SpeedLaneCourse(ReadOnlySpan<SpeedLane> lanes, MapData paint, TerrainSpeedTable speeds,
            Func<Simulation, Action<Command[]>> client = null)
        {
            Remaining = lanes.Length;
            arrivals = new ulong[lanes.Length];
            moves = new Command[lanes.Length];
            World = SimTerrainQueries.CreateFlatTerrainWorld(paint.Width, paint.Height, 1234, lanes.Length, null);
            World.InitializeGameplay(new SimTerrainQueries(World, paint.Width, paint.Height, paint), speeds);
            var opening = new List<Command>(lanes.Length);
            for (int i = 0; i < lanes.Length; i++)
            {
                var lane = lanes[i];
                var spawn = lane.Spawn;
                if (spawn.x < 0 || lane.EndX >= paint.Width * 100 || spawn.z < 0 || spawn.z >= paint.Height)
                    throw new ArgumentException("A lane lies outside the course.", nameof(lanes));
                int id = World.SpawnGameplayUnit(spawn);
                // The course measures the authored movement stats with abilities disabled.
                if (World.Gameplay.TryGetSprint(id, out _))
                    opening.Add(new Command((byte)spawn.side, (uint)opening.Count, CommandKind.SetSprintAutocast, (uint)id));
                moves[i] = new Command((byte)spawn.side, (uint)opening.Count, CommandKind.GameplayOrder, (uint)id,
                    lane.EndX, (int)Math.Round(spawn.z * 100), type: (ushort)UnitOrder.Move);
                opening.Add(moves[i]);
            }
            openingCommands = opening.ToArray();
            advance = client == null ? StepHeadless : client(World);
        }

        private void StepHeadless(Command[] commands) => World.Step(commands);

        public uint UnitId(int lane) => moves[lane].Unit;
        public ulong ArrivalTick(int lane) => arrivals[lane];

        public void Step()
        {
            if (Remaining == 0) return;
            advance(Ticks == 0 ? openingCommands : Array.Empty<Command>());
            for (int i = 0; i < moves.Length; i++)
            {
                var order = World.Gameplay.GetOrder((int)UnitId(i));
                if (arrivals[i] != 0 || (order != UnitOrder.Idle && order != UnitOrder.HoldFire)) continue;
                var unit = World.GetUnit(i);
                long dx = unit.X - moves[i].X, dy = unit.Y - moves[i].Y;
                if (dx * dx + dy * dy > 200L * 200)
                    throw new InvalidOperationException($"Lane {i} stopped outside the arrival radius.");
                arrivals[i] = Ticks;
                Remaining--;
            }
        }
    }
}
