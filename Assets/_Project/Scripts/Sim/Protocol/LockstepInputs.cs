using System;
using System.Collections.Generic;

namespace Sim.Protocol
{
    public readonly struct MatchHeader : IEquatable<MatchHeader>
    {
        public readonly uint ProtocolVersion, TickRate;
        public readonly ulong Seed;
        public readonly string Build, MapHash, ContentHash, ConfigurationHash;

        public MatchHeader(uint protocolVersion, uint tickRate, ulong seed, string build,
            string mapHash, string contentHash, string configurationHash)
        {
            ProtocolVersion = protocolVersion;
            TickRate = tickRate;
            Seed = seed;
            Build = build ?? throw new ArgumentNullException(nameof(build));
            MapHash = mapHash ?? throw new ArgumentNullException(nameof(mapHash));
            ContentHash = contentHash ?? throw new ArgumentNullException(nameof(contentHash));
            ConfigurationHash = configurationHash ?? throw new ArgumentNullException(nameof(configurationHash));
        }

        public bool Equals(MatchHeader other) =>
            ProtocolVersion == other.ProtocolVersion && TickRate == other.TickRate && Seed == other.Seed &&
            Build == other.Build && MapHash == other.MapHash && ContentHash == other.ContentHash &&
            ConfigurationHash == other.ConfigurationHash;

        public override bool Equals(object obj) => obj is MatchHeader other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(ProtocolVersion, TickRate, Seed,
            Build, MapHash, ContentHash, ConfigurationHash);
    }

    public enum BatchResult { Accepted, InvalidPlayer, InvalidTick, Duplicate, InvalidCommand }

    // Tick numbers denote the state before a step. All players must explicitly submit each tick.
    public sealed class LockstepInputs
    {
        private readonly byte[] players;
        private readonly Dictionary<ulong, Dictionary<byte, Command[]>> pending =
            new Dictionary<ulong, Dictionary<byte, Command[]>>();
        private readonly uint futureWindow;
        public ulong Tick { get; private set; }

        public LockstepInputs(ReadOnlySpan<byte> requiredPlayers, uint futureWindow, ulong initialTick = 0)
        {
            if (requiredPlayers.IsEmpty) throw new ArgumentException("Require at least one player.", nameof(requiredPlayers));
            players = requiredPlayers.ToArray();
            Array.Sort(players);
            for (int i = 0; i < players.Length; i++)
                if (players[i] == byte.MaxValue || (i > 0 && players[i] == players[i - 1]))
                    throw new ArgumentException("Player IDs must be unique and below 255.", nameof(requiredPlayers));
            Tick = initialTick;
            this.futureWindow = futureWindow;
        }

        public BatchResult Submit(ulong tick, byte player, ReadOnlySpan<Command> commands)
        {
            if (Array.BinarySearch(players, player) < 0) return BatchResult.InvalidPlayer;
            if (tick < Tick || tick - Tick > futureWindow || tick == ulong.MaxValue)
                return BatchResult.InvalidTick;
            if (pending.TryGetValue(tick, out Dictionary<byte, Command[]> batches) && batches.ContainsKey(player))
                return BatchResult.Duplicate;
            Command[] sorted = commands.ToArray();
            Array.Sort(sorted);
            for (int i = 0; i < sorted.Length; i++)
            {
                if (sorted[i].Player != player) return BatchResult.InvalidCommand;
                if (i > 0 && sorted[i - 1].Sequence == sorted[i].Sequence) return BatchResult.Duplicate;
            }
            if (batches == null)
            {
                batches = new Dictionary<byte, Command[]>();
                pending.Add(tick, batches);
            }
            batches.Add(player, sorted);
            return BatchResult.Accepted;
        }

        public bool TryTake(out Command[] commands)
        {
            commands = Array.Empty<Command>();
            if (!pending.TryGetValue(Tick, out Dictionary<byte, Command[]> batches) || batches.Count != players.Length)
                return false;
            int count = 0;
            foreach (byte player in players) count = checked(count + batches[player].Length);
            if (count > 0)
            {
                commands = new Command[count];
                int offset = 0;
                foreach (byte player in players)
                {
                    Command[] batch = batches[player];
                    batch.CopyTo(commands, offset);
                    offset += batch.Length;
                }
            }
            pending.Remove(Tick);
            Tick++;
            return true;
        }
    }
}
