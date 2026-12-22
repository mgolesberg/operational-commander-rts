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
        long elapsedTickTimestampUnits, measuredTicks;

        public double AverageTickMilliseconds => measuredTicks == 0 ? 0 :
            elapsedTickTimestampUnits * 1000.0 / System.Diagnostics.Stopwatch.Frequency / measuredTicks;

        internal MatchRunner(Simulation world) => this.world = world;

        public IGameplayOrderView Orders => world.Gameplay;
        internal event Action BeforeTick;
        public event Action<float> AfterTick;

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

        internal bool UnitHasAmmo(int id) => world.HasLimitedAmmo(id);
        internal bool UnitSavesAmmo(int id) => world.SavesAmmo(id);

        internal void IssueAmmoPolicy(int id, bool save)
        {
            if (world.TryGetUnit((uint)id, out var unit) && unit.Health > 0)
                pendingOrders.Add(new Command(unit.Team, (uint)pendingOrders.Count,
                    CommandKind.SetAmmoPolicy, (uint)id, x: save ? 1 : 0));
        }

        public void IssueAirPreference(int id, PreferredHeight preference)
        {
            if (world.TryGetUnit((uint)id, out var unit) && unit.Health > 0)
                pendingOrders.Add(new Command(unit.Team, (uint)pendingOrders.Count,
                    CommandKind.SetAirPreference, (uint)id, x: (int)preference));
        }

        internal void IssueAbilityCommand(int id, CommandKind kind, int value = 0)
        {
            if (world.TryGetUnit((uint)id, out var unit) && unit.Health > 0)
                pendingOrders.Add(new Command(unit.Team, (uint)pendingOrders.Count, kind, (uint)id, x: value));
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
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                BeforeTick?.Invoke();
                world.Step(pendingOrders.Count == 0 ? Array.Empty<Command>() : pendingOrders.ToArray());
                pendingOrders.Clear();
                remainingTime -= StepSeconds;
                AfterTick?.Invoke(world.Tick / (float)SimMath.TickRate);
                elapsedTickTimestampUnits += System.Diagnostics.Stopwatch.GetTimestamp() - start;
                measuredTicks++;
            }
            return Math.Clamp((float)(remainingTime / StepSeconds), 0f, 1f);
        }
    }
}
