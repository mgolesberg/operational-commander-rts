using System;
using Sim.Core;

namespace OCP
{
    // The live scene and the seeded rehearsal issue the same orders from these starts.
    internal static class WitnessSovereignPlan
    {
        internal readonly struct Lane
        {
            internal readonly float TargetX, TargetZ, StartX, StartZ, Altitude;
            internal readonly PreferredHeight Height;
            internal readonly bool Retribution;
            internal readonly float? StagingX;
            internal readonly int LaunchSecond;

            internal Lane(float targetX, float targetZ, float startZ, float altitude, PreferredHeight height,
                bool retribution = false, float? startX = null, float? stagingX = null, int launchSecond = 0)
            {
                TargetX = targetX;
                TargetZ = targetZ;
                StartX = startX ?? targetX;
                StartZ = startZ;
                Altitude = altitude;
                Height = height;
                Retribution = retribution;
                StagingX = stagingX;
                LaunchSecond = launchSecond;
            }

            internal bool StartsLanded => LaunchSecond > 0;
            internal float Yaw => MathF.Atan2((StagingX ?? StartX) - StartX, 0f);
        }

        internal static readonly Lane[] Lanes =
        {
            // The Medium Retribution adds a cross-bowl leg. The deck
            // Retribution launches from the back of its straight lane.
            new Lane(5000, 5000, 1200, 1500, PreferredHeight.Medium, retribution: true, startX: 9400, stagingX: 2300),
            new Lane(4750, 5200, 1200, 1500, PreferredHeight.Medium),
            new Lane(5250, 5200, 1300, 1500, PreferredHeight.Medium),
            new Lane(4625, 5400, 450, 0, PreferredHeight.AsLowAsPossible, retribution: true, launchSecond: 70),
            new Lane(4875, 5400, 650, 30, PreferredHeight.AsLowAsPossible),
            new Lane(5125, 5400, 700, 30, PreferredHeight.AsLowAsPossible),
            new Lane(5375, 5400, 800, 250, PreferredHeight.Low),
            new Lane(4750, 5600, 1000, 250, PreferredHeight.Low),
            new Lane(5250, 5600, 2100, 4000, PreferredHeight.AsHighAsPossible),
            new Lane(5000, 5800, 2300, 4000, PreferredHeight.AsHighAsPossible)
        };

        internal static void Deploy(MatchRunner match, Func<Lane, int> spawnTarget,
            Func<Lane, int> spawnAttacker, int[] targets, int[] attackers)
        {
            for (int i = 0; i < Lanes.Length; i++)
            {
                targets[i] = spawnTarget(Lanes[i]);
                match.IssueOrder(targets[i], UnitOrder.Idle);
            }
            for (int i = 0; i < Lanes.Length; i++)
            {
                var lane = Lanes[i];
                int attacker = attackers[i] = spawnAttacker(lane);
                match.IssueAirPreference(attacker, lane.Height);
                if (lane.StagingX is float x)
                    match.IssueOrder(attacker, UnitOrder.Move, x, lane.StartZ);
                if (lane.StartsLanded)
                {
                    match.IssueOrder(attacker, UnitOrder.HoldFire);
                    LaunchFromHold(match, attacker, targets[i], lane.LaunchSecond * SimMath.TickRate);
                }
                else
                    match.IssueOrder(attacker, UnitOrder.Chase, target: targets[i], queue: lane.StagingX.HasValue);
            }
        }

        static void LaunchFromHold(MatchRunner match, int attacker, int target, int launchTick)
        {
            int ticks = 0;
            match.BeforeTick += Launch;
            void Launch()
            {
                if (++ticks <= launchTick) return;
                match.BeforeTick -= Launch;
                if (match.Orders.IsLanded(attacker) && match.Orders.GetOrder(attacker) == UnitOrder.HoldFire)
                    match.IssueOrder(attacker, UnitOrder.Chase, target: target);
            }
        }
    }
}
