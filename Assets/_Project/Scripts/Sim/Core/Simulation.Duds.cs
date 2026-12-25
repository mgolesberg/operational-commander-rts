using System.Collections.Generic;
using System.IO;

namespace Sim.Core
{
    // F-049: why an explosive failed to produce an effect.
    public enum DudCause : byte
    {
        Indirect = 0,
        Warhead = 1,
        Cookoff = 2
    }

    // One dudded explosive resolution. The log exists so dud frequency can
    // be tracked later; it checkpoints with the match so replay preserves
    // identical counts.
    public readonly struct DudEvent
    {
        public readonly long Tick;
        public readonly DudCause Cause;
        public readonly int Unit;
        public readonly ulong Round;

        internal DudEvent(long tick, DudCause cause, int unit, ulong round)
        {
            Tick = tick;
            Cause = cause;
            Unit = unit;
            Round = round;
        }
    }

    public sealed partial class Simulation
    {
        private const uint DudLogCheckpointSchema = 0x47504C12;

        private readonly List<DudEvent> dudLog = new List<DudEvent>();

        public int DudCount => dudLog.Count;

        public IReadOnlyList<DudEvent> DudEvents => dudLog;

        internal void LogDud(long tick, DudCause cause, int unit, ulong round) =>
            dudLog.Add(new DudEvent(tick, cause, unit, round));

        // Global 1% dud rate for propelled weapons (F-049). Every eligible
        // explosive resolution rolls exactly once through this pure hash, so
        // the outcome is deterministic across replay and checkpoint restore
        // and consumes no shared RNG stream. Scope values carry a cause tag
        // in the top nibble so indirect rounds, warheads and cookoffs never
        // share a draw even when their ids coincide.
        internal static bool RollExplosiveDud(ulong worldSeed, ulong scope)
        {
            uint mixed = SimXorShift.MixSeed((uint)(worldSeed ^ scope) ^ 0x44554421u);
            return new SimXorShift(mixed).NextQ30() < SimFixed.OneQ30 / 100;
        }

        internal static ulong IndirectDudScope(ulong round) => round ^ (0x1uL << 60);

        internal static ulong WarheadDudScope(ulong tick, int unit) =>
            (((ulong)(uint)tick << 32) | (uint)unit) ^ (0x2uL << 60);

        internal static ulong CookoffDudScope(ulong tick, int unit) =>
            (((ulong)(uint)tick << 32) | (uint)unit) ^ (0x3uL << 60);

        private void WriteDudLog(BinaryWriter writer)
        {
            writer.Write(dudLog.Count);
            foreach (var dud in dudLog)
            {
                writer.Write(dud.Tick);
                writer.Write((byte)dud.Cause);
                writer.Write(dud.Unit);
                writer.Write(dud.Round);
            }
        }

        private void ReadDudLog(BinaryReader reader)
        {
            int count = ReadGameplayCount(reader);
            for (int i = 0; i < count; i++)
            {
                long tick = reader.ReadInt64();
                var cause = (DudCause)reader.ReadByte();
                int unit = reader.ReadInt32();
                ulong round = reader.ReadUInt64();
                if (cause > DudCause.Cookoff)
                    throw new InvalidDataException("Invalid dud event.");
                dudLog.Add(new DudEvent(tick, cause, unit, round));
            }
        }
    }
}
