using System;
using System.IO;
using Sim.Core;
using Sim.Content;
using Sim.Protocol;
using Sim.Runner;

namespace Sim.Tests
{
    public static class DeterminismChecks
    {
        public static void Verify()
        {
            Console.WriteLine("Determinism fixture SHA-256 " + Run());
            TerrainChecks.Run();
            SpatialChecks.Run();
            FoundationChecks.Run();
            ReplayChecks.Run();
            QueryChecks.Run();
            TerrainRayChecks.Run();
            GroupRouteChecks.Run();
            LiveTerrainCombatChecks.Run();
#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
            UnityChecks.Run();
            string terrainCsv = UnityEngine.Resources.Load<UnityEngine.TextAsset>("TerrainSpeed").text;
            TerrainContentChecks.Run(terrainCsv);
            GroupOrderChecks.Run(terrainCsv);
            OrderAuthorityChecks.Run(terrainCsv);
#endif
            Console.WriteLine("Terrain, spatial equivalence, flow field, ray, lockstep and replay checks passed.");
        }

        public static string Run()
        {
            var random = new Pcg32(42, 54);
            foreach (uint expected in new uint[] { 0xa15c02b7, 0x7b47f409, 0xba1d3330, 0x83d2f293, 0xbfa4784b })
                Require(random.Next() == expected, "PCG32 reference vector");
            Require(SimMath.FloorDivide(-501, 500) == -2, "negative cell rounding");
            Require(SimMath.ImportElevation(-32768) == short.MinValue, "minimum import height");
            bool rejected = false;
            try { SimMath.ImportElevation(32768); }
            catch (OverflowException) { rejected = true; }
            Require(rejected, "out of range elevation rejected");

            var first = NewWorld();
            var second = NewWorld();
            var infantry = new Command(0, 4, CommandKind.Spawn, x: 500, y: 200, z: int.MaxValue, yaw: 65535);
            var vehicle = new Command(1, 0, CommandKind.Spawn, x: 200, y: 500);
            var motion = new Command(0, 5, CommandKind.SetVelocity, 1, -51, int.MaxValue, 150);
            HeadlessRunner.Run(first, new[] { new[] { vehicle, motion, infantry }, Array.Empty<Command>() });
            HeadlessRunner.Run(second, new[] { new[] { infantry, vehicle, motion }, Array.Empty<Command>() });
            UnitSnapshot unit = first.GetUnit(0);
            Require(unit.Id == 1 && unit.X == 499 && unit.Y == 999 && unit.Z == int.MaxValue
                && unit.Yaw == 65535, "canonical spawn order, signed residual and boundary saturation");
            string hash = Hash(first);
            Require(hash == Hash(second), "canonical state hash");
            Require(hash == "535264534A52700D3722F0DF6797AABAC4A34AA35E90BD2B9BF38B3C6F00CCF0", "golden state hash");


            rejected = false;
            try { first.Step(new[] { infantry, infantry }); }
            catch (ArgumentException) { rejected = true; }
            Require(rejected && Hash(first) == hash, "duplicate sequence rejected before mutation");

            using var bytes = new MemoryStream();
            first.WriteCheckpoint(bytes);
            byte[] checkpoint = bytes.ToArray();
            bytes.Position = 0;
            Simulation restored = Simulation.ReadCheckpoint(bytes);
            Require(hash == Hash(restored), "checkpoint round trip");
            Require(checkpoint[0] == 1 && checkpoint[1] == 0 && checkpoint[4] == 2, "little-endian header");
            var results = first.Step(new[] { new Command(0, 6, CommandKind.Remove, 1), infantry });
            Require(results[0] == CommandResult.Capacity && results[1] == CommandResult.Accepted, "capacity before remove");
            first.Step(new[] { infantry });
            Require(first.GetUnit(0).Id == 2 && first.GetUnit(1).Id == 3, "slot reuse with monotonic IDs");
            return hash;
        }

        private static Simulation NewWorld() =>
            new Simulation(2, 1000, 1000, 1234, new[] { new UnitType(80, 100, 180, 10) });

        private static string Hash(Simulation sim) => BitConverter.ToString(sim.ComputeStateHash()).Replace("-", "");

        private static void Require(bool condition, string check)
        {
            if (!condition) throw new InvalidOperationException(check);
        }
    }
}
