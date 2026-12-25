using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Sim.Core
{
    // Stopwatch ticks. Targeting times are included in their parent phases.
    public struct GameplayTickTimings
    {
        public long Commands, Setup, UnitActions, Riders, AirContacts, DirectCombat, AirWarheads, DamageCleanup;
        public long IndirectTracking, IndirectImpacts, IndirectFire;
        public long DirectTargeting, PropelledTargeting;
        internal int DirectTargetChecks, PropelledTargetChecks;
    }

    public sealed partial class Simulation
    {
        public bool MeasureGameplayTicks { get; set; }
        public GameplayTickTimings LastGameplayTickTimings => gameplayTickTimings;
        GameplayTickTimings gameplayTickTimings;

        static void RecordPhase(ref long start, ref long duration)
        {
            if (start < 0) return;
            long end = Stopwatch.GetTimestamp();
            duration += end - start;
            start = end;
        }

        readonly struct TargetTiming : IDisposable
        {
            readonly Simulation world;
            readonly bool propelled;
            readonly long start;

            internal TargetTiming(Simulation world, bool propelled = false)
            {
                this.world = world.MeasureGameplayTicks ? world : null;
                this.propelled = propelled;
                start = this.world == null ? 0 : Stopwatch.GetTimestamp();
            }

            public void Dispose()
            {
                if (world == null) return;
                long elapsed = Stopwatch.GetTimestamp() - start;
                if (propelled)
                {
                    world.gameplayTickTimings.PropelledTargeting += elapsed;
                    world.gameplayTickTimings.PropelledTargetChecks++;
                }
                else
                {
                    world.gameplayTickTimings.DirectTargeting += elapsed;
                    world.gameplayTickTimings.DirectTargetChecks++;
                }
            }
        }

        internal sealed class GameplayPhaseState
        {
            internal readonly GameplayShot[] shots;
            internal readonly List<OCP.FiredShot> fired;
            internal readonly List<OCP.AirEvent> air;
            internal readonly List<OCP.CookoffEvent> cookoffs;
            internal int shotCount;
            internal long nowUs, stepUs;

            internal GameplayPhaseState(int maxUnits)
            {
                shots = new GameplayShot[maxUnits * GameplayUnits.MaxSlots];
                fired = new List<OCP.FiredShot>(shots.Length);
                air = new List<OCP.AirEvent>();
                cookoffs = new List<OCP.CookoffEvent>();
            }
        }

        private void RunGameplayPhases(GameplayUnits units, GameplayPhaseState phase, float dt, float now,
            long exactTimeUs, ref long timingStart)
        {
            phase.nowUs = exactTimeUs;
            phase.stepUs = (long)Math.Round(dt * 1000000d);
            BeginTick(units, phase);
            RecordPhase(ref timingStart, ref gameplayTickTimings.Setup);
            AdvanceUnits(units, dt, now);
            RecordPhase(ref timingStart, ref gameplayTickTimings.UnitActions);
            SyncRiders(units);
            RecordPhase(ref timingStart, ref gameplayTickTimings.Riders);
            units.ResolveAirContacts(now);
            RecordPhase(ref timingStart, ref gameplayTickTimings.AirContacts);
            units.ResolveCombat(now);
            RecordPhase(ref timingStart, ref gameplayTickTimings.DirectCombat);
            units.ResolveAirWarheads();
            units.ResolveCookoffs();
            RecordPhase(ref timingStart, ref gameplayTickTimings.AirWarheads);
            UpdateDamageAndRemoveDead(units, phase.nowUs, phase.stepUs, now);
            RecordPhase(ref timingStart, ref gameplayTickTimings.DamageCleanup);
            units.ResolveAirWarheads();
            units.ResolveCookoffs();
            RecordPhase(ref timingStart, ref gameplayTickTimings.AirWarheads);
        }

        private static void BeginTick(GameplayUnits units, GameplayPhaseState phase)
        {
            units.tracker.Rebuild();
            units.CaptureAirFrames();
            phase.fired.Clear();
            phase.shotCount = 0;
        }

        private static void AdvanceUnits(GameplayUnits units, float dt, float now)
        {
            for (var id = 0; id < units.maxUnits; id++)
            {
                if (!units.IsAlive(id) || units.IsRiding(id))
                    continue;
                OCP.TrackedUnit u;
                if (!units.tracker.TryGet(id, out u))
                    continue;
                units.Act(id, ref u, dt, now);
            }
        }

        private static void UpdateDamageAndRemoveDead(GameplayUnits units, long nowUs, long stepUs, float now)
        {
            const long burnDurationUs = 4L * (long)GameplayUnits.OnFireKillS * 1000000L;
            long intervalStartUs = (nowUs - stepUs) % burnDurationUs;
            for (var id = 0; id < units.maxUnits; id++)
            {
                if (!units.spawned[id] || units.hp[id] <= 0 || !units.onFire[id])
                    continue;
                var before = units.hp[id];
                // Carry fractional milli-HP between ticks without rounding small units' burn to zero.
                long fraction = units.maxHp[id] * intervalStartUs % burnDurationUs;
                var burnMhp = (int)((units.maxHp[id] * stepUs + fraction) / burnDurationUs);
                if (burnMhp == 0) continue;
                units.hp[id] -= burnMhp;
                if (units.hp[id] <= 0)
                {
                    units.hp[id] = 0;
                    units.OnKilled(id, burnMhp - before, now);
                }
            }
            for (var id = 0; id < units.maxUnits; id++)
            {
                if (!units.spawned[id] || units.hp[id] <= 0)
                    continue;
                if (!units.BelowCritical(id))
                    units.ClearCritical(id);
                else if (!units.critRolled[id] && !units.lucky[id])
                {
                    units.critRolled[id] = true;
                    units.RollCritical(id);
                }
            }
            for (var id = 0; id < units.maxUnits; id++)
            {
                if (!units.spawned[id] || units.hp[id] > 0)
                    continue;
                units.UnloadPassengers(id, true, now);
                if (units.IsRiding(id))
                {
                    var seats = units.passengers[units.carrier[id] - 1];
                    for (int i = 0; i < seats.Length; i++)
                        if (seats[i] == id + 1) seats[i] = 0;
                    units.carrier[id] = 0;
                }
                units.tracker.Remove(id);
            }
        }

        private static void SyncRiders(GameplayUnits units)
        {
            for (var id = 0; id < units.maxUnits; id++)
            {
                if (!units.IsRiding(id) || !units.IsAlive(id))
                    continue;
                var vehicle = units.carrier[id] - 1;
                OCP.TrackedUnit hull;
                if (!units.tracker.TryGet(vehicle, out hull))
                    continue;
                var inside = units.IsInside(id);
                var index = units.seat[id] - units.internalSpots[vehicle];
                var exteriorCount = units.passengers[vehicle].Length - units.internalSpots[vehicle];
                var angle = inside ? hull.yaw : hull.yaw + index * 2f * (float)Math.PI / exteriorCount;
                var offset = inside ? 0f : Math.Max(0f, hull.radius - units.radius[id]);
                units.PlaceRider(id, hull.x + MathF.Sin(angle) * offset, hull.z + MathF.Cos(angle) * offset,
                    angle, units.BaseY(vehicle) + (inside ? 0f : units.heightUm[vehicle] / 1000000f));
            }
        }
    }
}
