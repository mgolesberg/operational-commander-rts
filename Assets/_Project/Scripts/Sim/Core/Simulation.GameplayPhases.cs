using System;
using System.Collections.Generic;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        internal sealed class GameplayPhaseState
        {
            internal readonly GameplayShot[] shots;
            internal readonly List<OCP.FiredShot> fired;
            internal readonly List<OCP.AirEvent> air;
            internal int shotCount;
            internal long nowUs, stepUs;

            internal GameplayPhaseState(int maxUnits)
            {
                shots = new GameplayShot[maxUnits * GameplayUnits.MaxSlots];
                fired = new List<OCP.FiredShot>(shots.Length);
                air = new List<OCP.AirEvent>();
            }
        }

        private static void RunGameplayPhases(GameplayUnits units, GameplayPhaseState phase, float dt, float now,
            long? exactTimeUs = null)
        {
            phase.nowUs = exactTimeUs ?? (long)Math.Round(now * 1000000d);
            phase.stepUs = (long)Math.Round(dt * 1000000d);
            BeginTick(units, phase);
            AdvanceUnits(units, dt, now);
            SyncRiders(units);
            units.ResolveAirContacts(now);
            units.ResolveCombat(now);
            units.ResolveAirWarheads();
            UpdateDamageAndRemoveDead(units, phase.stepUs, now);
            units.ResolveAirWarheads();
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

        private static void UpdateDamageAndRemoveDead(GameplayUnits units, long stepUs, float now)
        {
            for (var id = 0; id < units.maxUnits; id++)
            {
                if (!units.spawned[id] || units.hp[id] <= 0 || !units.onFire[id])
                    continue;
                var before = units.hp[id];
                const long burnDurationUs = 4L * (long)GameplayUnits.OnFireKillS * 1000000L;
                var burnMhp = (int)((units.maxHp[id] * stepUs + burnDurationUs / 2) / burnDurationUs);
                units.hp[id] -= burnMhp;
                units.lastDamageAt[id] = now;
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
                if (4L * units.hp[id] > units.maxHp[id])
                {
                    // Healing clears crits (lucky persists); nothing heals
                    // yet, so this arm waits for repair mechanics.
                    units.onFire[id] = false;
                    units.brokenSlot1[id] = false;
                    units.critRolled[id] = false;
                }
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
