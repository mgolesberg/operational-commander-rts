using System;
using System.Collections.Generic;
using Sim.Core;
using Sim.Protocol;

namespace OCP
{
    public sealed class MatchRunner
    {
        const float StepSeconds = 1f / SimMath.TickRate;
        readonly Simulation world;
        readonly List<Command> pendingOrders = new List<Command>();
        double remainingTime;

        internal MatchRunner(Simulation world) => this.world = world;

        public IGameplayOrderView Orders => world.Gameplay;
        internal event Action BeforeTick;
        internal event Action<float> AfterTick;

        public void IssueOrder(int id, UnitOrder order, float x = 0f, float z = 0f,
            int target = 0, bool queue = false)
        {
            if (!world.TryGetUnit((uint)id, out var unit) || unit.Health == 0)
                return;
            int first = order == UnitOrder.Chase || order == UnitOrder.Board
                ? target : (int)MathF.Round(x * 100f);
            pendingOrders.Add(new Command(unit.Team, (uint)pendingOrders.Count,
                CommandKind.GameplayOrder, (uint)id, first, (int)MathF.Round(z * 100f),
                queue ? 1 : 0, (ushort)order));
        }

        public void IssueUnload(int id)
        {
            if (world.TryGetUnit((uint)id, out var unit) && unit.Health > 0)
                pendingOrders.Add(new Command(unit.Team, (uint)pendingOrders.Count, CommandKind.Unload, (uint)id));
        }

        internal float Advance(float elapsed)
        {
            remainingTime += elapsed;
            while (remainingTime >= StepSeconds)
            {
                BeforeTick?.Invoke();
                world.Step(pendingOrders.Count == 0 ? Array.Empty<Command>() : pendingOrders.ToArray());
                pendingOrders.Clear();
                remainingTime -= StepSeconds;
                AfterTick?.Invoke(world.Tick / (float)SimMath.TickRate);
            }
            return Math.Clamp((float)(remainingTime / StepSeconds), 0f, 1f);
        }
    }
}
