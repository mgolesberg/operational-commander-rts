using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Sim.Core;
using Sim.Protocol;

namespace OCP
{
    public sealed class MatchRunner
    {
        const float StepSeconds = 1f / SimMath.TickRate;
        const int TickAverageWindow = 10;
        readonly Simulation world;
        readonly List<Command> pendingOrders = new List<Command>();
        readonly long[] recentTickDurations = new long[TickAverageWindow];
        double remainingTime;
        long totalTickDuration, recentTickTotal, measuredTicks;
        int nextTickSample;

        public double AverageTickMilliseconds => measuredTicks == 0 ? 0 :
            totalTickDuration * 1000.0 / Stopwatch.Frequency / measuredTicks;

        public double RollingAverageTickMilliseconds => measuredTicks == 0 ? 0 :
            recentTickTotal * 1000.0 / Stopwatch.Frequency / Math.Min(measuredTicks, TickAverageWindow);

        internal MatchRunner(Simulation world) => this.world = world;

        public IGameplayOrderView Orders => world.Gameplay;
        internal event Action BeforeTick;
        internal event Action<float> PresentTick;
        public event Action<float> AfterTick;

        internal Action<TickTimingSample> RecordTickTiming { get; set; }
        internal bool IsRecordingTickTimings => RecordTickTiming != null;

        internal struct TickPresentationTimings
        {
            internal long IndirectVisuals, AirEffects, DirectVisuals;
        }

        internal readonly struct TickTimingSample
        {
            internal const string CsvHeader = "frame,tick,unit_slots,total_ms,before_tick_ms,simulation_ms,presentation_ms,after_tick_ms," +
                "commands_ms,setup_ms,unit_actions_ms,riders_ms,air_contacts_ms,direct_combat_ms,air_warheads_ms,damage_cleanup_ms," +
                "indirect_tracking_ms,indirect_impacts_ms,indirect_fire_ms,direct_targeting_ms,propelled_targeting_ms," +
                "indirect_visuals_ms,air_effects_ms,direct_visuals_ms,death_processing_ms";

            internal readonly ulong Tick;
            internal readonly int UnitSlots;
            internal readonly long Total, Before, Simulation, Presentation, After;
            internal readonly GameplayTickTimings Gameplay;

            internal TickTimingSample(ulong tick, int unitSlots, long total, long before, long simulation,
                long presentation, long after, GameplayTickTimings gameplay)
            {
                Tick = tick;
                UnitSlots = unitSlots;
                Total = total;
                Before = before;
                Simulation = simulation;
                Presentation = presentation;
                After = after;
                Gameplay = gameplay;
            }

            internal string ToCsv(int frame, TickPresentationTimings visuals = default, long deathProcessing = 0)
            {
                var row = new StringBuilder(FormattableString.Invariant($"{frame},{Tick},{UnitSlots}"));
                ReadOnlySpan<long> timings = stackalloc long[] { Total, Before, Simulation, Presentation, After,
                    Gameplay.Commands, Gameplay.Setup, Gameplay.UnitActions, Gameplay.Riders, Gameplay.AirContacts,
                    Gameplay.DirectCombat, Gameplay.AirWarheads, Gameplay.DamageCleanup, Gameplay.IndirectTracking,
                    Gameplay.IndirectImpacts, Gameplay.IndirectFire, Gameplay.DirectTargeting, Gameplay.PropelledTargeting,
                    visuals.IndirectVisuals, visuals.AirEffects, visuals.DirectVisuals, deathProcessing };
                foreach (long elapsed in timings)
                    row.Append(',').Append((elapsed * 1000.0 / Stopwatch.Frequency).ToString("F4", CultureInfo.InvariantCulture));
                return row.ToString();
            }
        }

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
                var record = RecordTickTiming;
                world.MeasureGameplayTicks = record != null;
                long start = Stopwatch.GetTimestamp();
                BeforeTick?.Invoke();
                long before = record == null ? 0 : Stopwatch.GetTimestamp();
                world.Step(pendingOrders.Count == 0 ? Array.Empty<Command>() : pendingOrders.ToArray());
                pendingOrders.Clear();
                remainingTime -= StepSeconds;
                long stepped = record == null ? 0 : Stopwatch.GetTimestamp();
                float clock = world.Tick / (float)SimMath.TickRate;
                PresentTick?.Invoke(clock);
                long presented = record == null ? 0 : Stopwatch.GetTimestamp();
                AfterTick?.Invoke(clock);
                long end = Stopwatch.GetTimestamp();
                long duration = end - start;
                totalTickDuration += duration;
                recentTickTotal += duration - recentTickDurations[nextTickSample];
                recentTickDurations[nextTickSample] = duration;
                nextTickSample = (nextTickSample + 1) % TickAverageWindow;
                measuredTicks++;
                record?.Invoke(new TickTimingSample(world.Tick, world.Count, duration,
                    before - start, stepped - before, presented - stepped, end - presented, world.LastGameplayTickTimings));
            }
            return Math.Clamp((float)(remainingTime / StepSeconds), 0f, 1f);
        }
    }
}
