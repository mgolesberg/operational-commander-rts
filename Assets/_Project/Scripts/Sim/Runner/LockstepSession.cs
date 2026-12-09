using System;
using System.Collections.Generic;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Runner
{
    public enum HashCheck { Match, Mismatch, WrongTick }

    public sealed class LockstepSession
    {
        private readonly Simulation world;
        private readonly LockstepInputs inputs;
        private readonly Dictionary<ulong, SortedDictionary<byte, SurfacePatch[]>> placements =
            new Dictionary<ulong, SortedDictionary<byte, SurfacePatch[]>>();
        public bool Diverged { get; private set; }
        public ulong Tick => world.Tick;

        public LockstepSession(Simulation world, MatchHeader local, MatchHeader remote,
            ReadOnlySpan<byte> players, uint futureWindow)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            if (!local.Equals(remote) || local.TickRate != SimMath.TickRate || local.Seed != world.Seed)
                throw new ArgumentException("Incompatible lockstep handshake.", nameof(remote));
            inputs = new LockstepInputs(players, futureWindow, world.Tick);
        }

        public BatchResult Submit(ulong tick, byte player, ReadOnlySpan<Command> commands) =>
            Submit(tick, player, commands, ReadOnlySpan<SurfacePatch>.Empty);

        public BatchResult Submit(ulong tick, byte player, ReadOnlySpan<Command> commands,
            ReadOnlySpan<SurfacePatch> construction)
        {
            foreach (SurfacePatch patch in construction)
                if (patch == null || patch.Owner != player) return BatchResult.InvalidCommand;
            BatchResult result = inputs.Submit(tick, player, commands);
            if (result != BatchResult.Accepted || construction.IsEmpty) return result;
            if (!placements.TryGetValue(tick, out SortedDictionary<byte, SurfacePatch[]> byPlayer))
            {
                byPlayer = new SortedDictionary<byte, SurfacePatch[]>();
                placements.Add(tick, byPlayer);
            }
            byPlayer.Add(player, construction.ToArray());
            return BatchResult.Accepted;
        }

        public bool TryStep()
        {
            if (Diverged || !inputs.TryTake(out Command[] batch)) return false;
            if (!placements.TryGetValue(world.Tick, out SortedDictionary<byte, SurfacePatch[]> byPlayer))
                world.Step(batch);
            else
            {
                int count = 0;
                foreach (SurfacePatch[] patches in byPlayer.Values) count = checked(count + patches.Length);
                var construction = new SurfacePatch[count];
                int offset = 0;
                foreach (SurfacePatch[] patches in byPlayer.Values)
                {
                    patches.CopyTo(construction, offset);
                    offset += patches.Length;
                }
                ulong tick = world.Tick;
                world.Step(batch, construction, out _);
                placements.Remove(tick);
            }
            return true;
        }

        public byte[] CaptureHash() => world.ComputeStateHash();

        // The transport attaches the simulation tick to every peer digest.
        public HashCheck VerifyPeerHash(ulong tick, ReadOnlySpan<byte> peerHash)
        {
            if (tick != Tick) return HashCheck.WrongTick;
            if (Diverged) return HashCheck.Mismatch;
            if (peerHash.SequenceEqual(world.ComputeStateHash())) return HashCheck.Match;
            Diverged = true;
            return HashCheck.Mismatch;
        }

        public string Diagnose(Simulation peerCheckpoint)
        {
            if (!Diverged) throw new InvalidOperationException("No divergence has been detected.");
            return world.FindFirstDifference(peerCheckpoint);
        }
    }

    public sealed class RealtimeTicks
    {
        private const long Interval = TimeSpan.TicksPerSecond / SimMath.TickRate;
        private long pending;

        public float Fraction => (float)Math.Min(pending, Interval) / Interval;

        // Clock sampling belongs to the host. No elapsed time enters the authoritative step.
        public int Advance(TimeSpan elapsed, int stepLimit, Func<bool> tryStep)
        {
            if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
            if (stepLimit < 0) throw new ArgumentOutOfRangeException(nameof(stepLimit));
            if (tryStep == null) throw new ArgumentNullException(nameof(tryStep));
            pending = checked(pending + elapsed.Ticks);
            int steps = 0;
            while (pending >= Interval && steps < stepLimit && tryStep())
            {
                pending -= Interval;
                steps++;
            }
            return steps;
        }
    }
}
