using System;
using System.IO;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;
using Sim.Runner;

namespace Sim.Tests
{
    public static class ReplayChecks
    {
        public static void Run()
        {
            CheckConstruction();
            const ulong seed = 1234;
            var header = new MatchHeader(1, SimMath.TickRate, seed, "fixture-build", "flat", "fixture-unit", "fixture-rules");
            var world = new Simulation(8, 100000, 100000, seed, new[] { new UnitType(80, 100, 180, 10) });
            using var data = new MemoryStream();
            byte[][] expected = new byte[4][];
            using (var recorder = new ReplayRecorder(data, world, header))
            {
                recorder.Step(new[] {
                    new Command(0, 0, CommandKind.Spawn, x: 100, y: 200),
                    new Command(0, 1, CommandKind.SetVelocity, 1, 51, 11)
                });
                while (world.Tick < 630)
                {
                    recorder.Step(Array.Empty<Command>());
                    if (world.Tick == 50) expected[0] = world.ComputeStateHash();
                    if (world.Tick == 599) expected[1] = world.ComputeStateHash();
                    if (world.Tick == 600) expected[2] = world.ComputeStateHash();
                    if (world.Tick == 630) expected[3] = world.ComputeStateHash();
                }
            }

            data.Position = 0;
            using (var playback = new ReplayReader(data, header))
            {
                playback.VerifyContinuously();
                ulong[] targets = { 50, 599, 600, 630 };
                for (int i = targets.Length - 1; i >= 0; i--)
                {
                    Simulation restored = playback.Seek(targets[i]);
                    if (restored.Tick != targets[i] || !expected[i].AsSpan().SequenceEqual(restored.ComputeStateHash()))
                        throw new InvalidOperationException($"Replay seek divergence at tick {targets[i]}.");
                }
            }

            Console.WriteLine("630-tick replay SHA-256 " + BitConverter.ToString(expected[3]).Replace("-", ""));

            // Change the first spawn's X coordinate after the initial checkpoint.
            data.Position = 20;
            using (var binary = new BinaryReader(data, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                for (int i = 0; i < 4; i++) binary.ReadString();
                binary.ReadByte();
                binary.ReadUInt64();
                int compressedLength = binary.ReadInt32();
                data.Position += 32 + compressedLength + 17 + 10;
                data.WriteByte(99);
            }
            data.Position = 0;
            using var corrupt = new ReplayReader(data, header);
            try { corrupt.Seek(50); }
            catch (InvalidDataException error) when (error.Message.Contains("tick 50")) { return; }
            throw new InvalidOperationException("Replay did not detect divergent commands.");
        }

        private static void CheckConstruction()
        {
            const ulong seed = 1234;
            var ground = new Heightfield(1, 1, new short[201 * 201]);
            var world = new Simulation(2, ground.WidthCm, ground.HeightCm, seed,
                new[] { new UnitType(80, 100, 180, 10, grounded: true) }, ground);
            var header = new MatchHeader(1, SimMath.TickRate, seed, "fixture", "map", "units", "rules");
            using var bytes = new MemoryStream();
            var trench = new SurfacePatch(1, FeatureKind.Trench, 0, 0, SurfaceFlags.None, 500, 500, 1500, 1500,
                500, new[] { 0, 0, 0, 0, -100, 0, 0, 0, 0 });
            using (var writer = new ReplayRecorder(bytes, world, header))
            {
                writer.Step(new[] { new Command(0, 0, CommandKind.Spawn, x: 499, y: 1000) }, new[] { trench });
                writer.Step(new[] { new Command(0, 1, CommandKind.SetVelocity, 1, x: 50100) },
                    Array.Empty<SurfacePatch>(), 1);
            }

            bytes.Position = 0;
            using var reader = new ReplayReader(bytes, header, ground);
            reader.VerifyContinuously();
            Simulation result = reader.Seek(2);
            if (!result.NavigationReady || result.GetUnit(0).SurfaceId != 1 || result.GetUnit(0).Z != -100 ||
                !result.ComputeStateHash().AsSpan().SequenceEqual(world.ComputeStateHash()))
                throw new InvalidOperationException("Terrain edit replay diverged from the recorded world.");
        }
    }
}
