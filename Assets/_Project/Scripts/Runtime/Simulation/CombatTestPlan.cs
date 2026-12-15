using System;
using Sim.Core;

namespace OCP
{
    // Shared by the Unity fixture and headless MatchRunner checks. All positions in game meters.
    public sealed class CombatTestPlan
    {
        internal const int TriggerX = 225, RoadZ = 240;
        public const int RangeSize = 800;
        internal const int GroupSize = 16;
        internal static readonly int[] Distances = { 5, 15, 30, 60 };
        internal static readonly (int X, int Z)[] Sites = { (200, 600), (600, 600), (200, 200), (600, 200) };
        public const string SixInfantryScene = "InfAmbushScene6";
        static readonly (int X, int Z)[] SixOffsets =
            { (-99, -14), (-91, -41), (-80, -60),
              (-60, -80), (-41, -91), (-14, -99) };
        static readonly (int X, int Z)[] EightOffsets =
            { (-99, -14), (-96, -28), (-91, -41), (-80, -60),
              (-60, -80), (-41, -91), (-28, -96), (-14, -99) };

        readonly MatchRunner match;
        int[] infantry;
        internal int Tank { get; private set; }
        internal bool Released { get; private set; }
        internal readonly int[,] Targets = new int[4, GroupSize];

        internal CombatTestPlan(MatchRunner match) => this.match = match;

        internal void StartAmbush(string sceneName, Func<bool, int, int, float, int> spawn)
        {
            var offsets = sceneName == SixInfantryScene ? SixOffsets : EightOffsets;
            infantry = new int[offsets.Length];
            Tank = spawn(true, 100, RoadZ, MathF.PI / 2);
            // Quiet Move continues well past the release point, preventing arrival braking.
            match.IssueOrder(Tank, UnitOrder.Move, 370, RoadZ);
            for (int i = 0; i < infantry.Length; i++)
            {
                var offset = offsets[i];
                // Hold Fire tracks with the body, but the weapon keeps its initial heading.
                float facing = MathF.Atan2(-offset.X, -offset.Z);
                infantry[i] = spawn(false, TriggerX + offset.X, RoadZ + offset.Z, facing);
                match.IssueOrder(infantry[i], UnitOrder.HoldFire);
            }
            match.BeforeTick += CheckTrigger;
        }

        void CheckTrigger()
        {
            if (!match.Orders.TryGetTrackedUnit(Tank, out var tank) || tank.x < TriggerX) return;
            match.BeforeTick -= CheckTrigger;
            Released = true;
            match.IssueOrder(Tank, UnitOrder.Idle);
            foreach (int id in infantry) match.IssueOrder(id, UnitOrder.Idle);
        }

        internal static int ImpactSeconds(int site) => 4 + 7 * site;

        internal void StartRange(Simulation world, Func<int, float, float, int> spawn,
            Func<int, IndirectWeaponSettings> settings)
        {
            for (int site = 0; site < Sites.Length; site++)
            {
                var center = Sites[site];
                for (int kind = 0; kind < 4; kind++)
                for (int ring = 0; ring < Distances.Length; ring++)
                {
                    // Separate sight lines so near targets do not screen the next distance.
                    double angle = (90 * kind + 18 * ring) * Math.PI / 180;
                    int id = spawn(kind, center.X + (float)(Math.Cos(angle) * Distances[ring]),
                        center.Z + (float)(Math.Sin(angle) * Distances[ring]));
                    Targets[site, kind * 4 + ring] = id;
                    match.IssueOrder(id, UnitOrder.HoldFire);
                }
                world.ScheduleGroundImpact(settings(site), center.X * 100, center.Z * 100,
                    ImpactSeconds(site) * SimMath.TickRate);
            }
        }
    }
}
