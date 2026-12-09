using System;
using System.IO;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;
using Sim.Runner;

namespace Sim.Tests
{
    public static class FoundationChecks
    {
        public static void Run()
        {
            CheckConstruction();
            CheckLockstep();
            CheckRealtimeAndDivergence();
            CheckPeerConstruction();
        }

        private static void CheckConstruction()
        {
            var field = new Heightfield(1, 1, new short[201 * 201]);
            var types = new[] { new UnitType(80, 100, 180, 10, grounded: true) };
            var world = new Simulation(8, field.WidthCm, field.HeightCm, 1234, types, field);
            var elevations = new[] { 0, 0, 0, 0, -200, 0, 0, 0, 0 };
            var trench = new SurfacePatch(9, FeatureKind.Trench, 1, 0, SurfaceFlags.None,
                500, 500, 1500, 1500, 500, elevations);
            var overlap = new SurfacePatch(10, FeatureKind.Trench, 1, 0, SurfaceFlags.None,
                1000, 500, 2000, 1500, 500, elevations);
            world.Step(new[] { new Command(0, 0, CommandKind.Spawn, x: 499, y: 1000) },
                new[] { trench, overlap }, out bool placed);
            Require(!placed && world.TerrainRevision == 0 && world.GetSurface(1000, 1000).SurfaceId == 0,
                "overlap rejects whole transaction");
            world.Step(new[] { new Command(0, 1, CommandKind.SetVelocity, 1, x: 100) },
                new[] { trench }, out placed);
            Require(world.GetUnit(0).X == 499, "unit approaching the edit waits for new navigation");
            var unaffected = new Simulation(2, field.WidthCm, field.HeightCm, 1234, types, field);
            unaffected.Step(new[] {
                new Command(0, 0, CommandKind.Spawn, x: 5000, y: 5000),
                new Command(0, 1, CommandKind.SetVelocity, 1, x: 100)
            }, new[] { trench }, out bool placedAway);
            Require(placedAway && !unaffected.NavigationReady && unaffected.GetUnit(0).X == 5001,
                "unit away from pending construction continues moving");
            Require(placed && world.Tick == 2 && world.TerrainRevision == 1 && !world.NavigationReady,
                "construction committed and old navigation invalidated");
            SurfaceSample center = world.GetSurface(1000, 1000);
            Require(center.SurfaceId == 9 && center.ElevationCm == -200, "detailed surface owns its footprint");
            Require(world.GetSurface(499, 1000).ElevationCm == 0 && world.GetSurface(500, 1000).ElevationCm == 0 &&
                world.GetSurface(501, 1000).ElevationCm == 0, "continuous entry across the flat fixture seam");
            Require(!world.PublishNavigation(0) && world.PublishNavigation(1) && world.NavigationReady,
                "only current navigation data is accepted");
            world.Step(Array.Empty<Command>());
            UnitSnapshot entry = world.GetUnit(0);
            Require(entry.X == 500 && entry.Z == 0 && entry.SurfaceId == 9, "grounded unit crosses the seam");
            world.Step(new[] { new Command(0, 2, CommandKind.SetVelocity, 1, x: 50000) });
            Require(world.GetUnit(0).X == 1000 && world.GetUnit(0).Z == -200, "unit follows the detailed surface");
            var barrier = new SurfacePatch(11, FeatureKind.Obstacle, 2, 0, SurfaceFlags.BlocksMovement,
                1500, 500, 2500, 1500, 500, new int[9]);
            world.Step(Array.Empty<Command>(), new[] { barrier }, out placed);
            Require(placed && world.PublishNavigation(2), "movement blocker placed");
            Require(world.TryGetTerrainFeature(9, out SurfacePatch feature) &&
                feature.Revision == 1 && feature.GeometryOffset == 0 && feature.GeometryCount == 9 &&
                world.TryGetTerrainFeature(11, out feature) && feature.Revision == 2 &&
                feature.GeometryOffset == 9 && feature.GeometryCount == 9, "stable packed feature records");
            world.Step(new[] { new Command(0, 3, CommandKind.SetVelocity, 1, x: 200000) });
            Require(world.GetUnit(0).X == 1000, "movement segment cannot skip over the new blocker");
            using var bytes = new MemoryStream();
            world.WriteCheckpoint(bytes);
            bytes.Position = 0;
            Simulation restored = Simulation.ReadCheckpoint(bytes, field);
            Require(world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()) &&
                restored.GetSurface(1000, 1000).ElevationCm == -200, "terrain checkpoint preserves geometry");
        }

        private static void CheckLockstep()
        {
            var inputs = new LockstepInputs(new byte[] { 1, 0 }, 3);
            var later = new Command(0, 4, CommandKind.Spawn);
            var earlier = new Command(0, 3, CommandKind.Spawn);
            Require(inputs.Submit(4, 0, new[] { later }) == BatchResult.InvalidTick, "future window");
            Require(inputs.Submit(0, 2, Array.Empty<Command>()) == BatchResult.InvalidPlayer, "unknown peer");
            Require(inputs.Submit(0, 1, new[] { earlier }) == BatchResult.InvalidCommand, "spoofed player");
            Require(inputs.Submit(0, 0, new[] { later, later }) == BatchResult.Duplicate, "duplicate sequence");
            Require(inputs.Submit(0, 0, new[] { later, earlier }) == BatchResult.Accepted, "out-of-order input");
            Require(inputs.Submit(0, 0, new[] { later }) == BatchResult.Duplicate, "duplicate batch");
            Require(!inputs.TryTake(out _) && inputs.Tick == 0, "pause for missing peer");
            Require(inputs.Submit(0, 1, Array.Empty<Command>()) == BatchResult.Accepted, "explicit empty batch");
            Require(inputs.TryTake(out Command[] commands) && inputs.Tick == 1 && commands.Length == 2 &&
                commands[0].Sequence == 3 && commands[1].Sequence == 4, "canonical ready tick");
        }

        private static void CheckRealtimeAndDivergence()
        {
            var types = new[] { new UnitType(80, 100, 180, 10) };
            var peer = new Simulation(8, 1000, 1000, 1234, types);
            var world = new Simulation(8, 1000, 1000, 1234, types);
            var header = new MatchHeader(1, SimMath.TickRate, 1234, "build", "map", "unit", "config");
            var session = new LockstepSession(world, header, header, new byte[] { 0 }, 3);
            var clock = new RealtimeTicks();
            var spawn = new Command(0, 0, CommandKind.Spawn, x: 100);
            session.Submit(0, 0, new[] { spawn });
            peer.Step(new[] { spawn });
            Require(clock.Advance(TimeSpan.FromMilliseconds(99), 4, session.TryStep) == 0, "partial tick time");
            Require(clock.Advance(TimeSpan.FromMilliseconds(201), 4, session.TryStep) == 1 && session.Tick == 1,
                "real-time runner pauses and retains unapplied time");
            Require(session.VerifyPeerHash(1, peer.ComputeStateHash()) == HashCheck.Match, "headless and paced agree");
            session.Submit(1, 0, Array.Empty<Command>());
            peer.Step(new[] { new Command(0, 1, CommandKind.SetVelocity, 1, x: 200) });
            Require(clock.Advance(TimeSpan.Zero, 4, session.TryStep) == 1 &&
                session.VerifyPeerHash(2, peer.ComputeStateHash()) == HashCheck.Mismatch &&
                session.Diagnose(peer) == "unit 1 position", "divergence reports the first component");
            session.Submit(2, 0, Array.Empty<Command>());
            Require(!session.TryStep() && session.Tick == 2, "lockstep stops after divergence");
        }

        private static void CheckPeerConstruction()
        {
            var heights = new short[201 * 201];
            var field = new Heightfield(1, 1, heights);
            var types = new[] { new UnitType(80, 100, 180, 10) };
            var host = new Simulation(2, 100000, 100000, 1234, types, field);
            var peer = new Simulation(2, 100000, 100000, 1234, types, field);
            var header = new MatchHeader(1, SimMath.TickRate, 1234, "build", "map", "unit", "config");
            var first = new LockstepSession(host, header, header, new byte[] { 0, 1 }, 3);
            var second = new LockstepSession(peer, header, header, new byte[] { 1, 0 }, 3);
            var a = new SurfacePatch(7, FeatureKind.Obstacle, 0, 0, SurfaceFlags.BlocksMovement,
                500, 500, 1500, 1500, 500, new int[9]);
            var b = new SurfacePatch(3, FeatureKind.Trench, 0, 1, SurfaceFlags.None,
                1500, 500, 2500, 1500, 500, new int[9]);
            Require(first.Submit(0, 1, Array.Empty<Command>(), new[] { a }) == BatchResult.InvalidCommand,
                "construction owner validation");
            first.Submit(0, 1, Array.Empty<Command>(), new[] { b });
            first.Submit(0, 0, Array.Empty<Command>(), new[] { a });
            second.Submit(0, 0, Array.Empty<Command>(), new[] { a });
            second.Submit(0, 1, Array.Empty<Command>(), new[] { b });
            Require(first.TryStep() && second.TryStep() && host.TerrainRevision == 1 &&
                first.VerifyPeerHash(1, second.CaptureHash()) == HashCheck.Match,
                "arrival order does not affect lockstep construction");
        }

        private static void Require(bool condition, string check)
        {
            if (!condition) throw new InvalidOperationException(check);
        }
    }
}
