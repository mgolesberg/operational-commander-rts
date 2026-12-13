using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Runner
{
    public sealed class ReplayRecorder : IDisposable
    {
        internal const uint Magic = 0x3250434F;
        internal const byte Batch = 1, Checkpoint = 2, End = 3;
        internal const int HashBytes = 32, HashInterval = 50, CheckpointInterval = 600;
        internal const int CommandBytes = 26;
        private readonly BinaryWriter writer;
        private readonly Simulation world;
        private bool faulted, disposed;

        public ReplayRecorder(Stream stream, Simulation world, MatchHeader header)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            if (header.Seed != world.Seed || header.TickRate != SimMath.TickRate)
                throw new ArgumentException("Replay header does not match the simulation.", nameof(header));
            writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            writer.Write(Magic);
            writer.Write(header.ProtocolVersion);
            writer.Write(header.TickRate);
            writer.Write(header.Seed);
            writer.Write(header.Build);
            writer.Write(header.MapHash);
            writer.Write(header.ContentHash);
            writer.Write(header.ConfigurationHash);
            WriteCheckpoint();
        }

        public void Step(ReadOnlySpan<Command> commands) =>
            Step(commands, ReadOnlySpan<SurfacePatch>.Empty);

        public void Step(ReadOnlySpan<Command> commands, ReadOnlySpan<SurfacePatch> construction,
            uint? publishedNavigation = null)
        {
            if (disposed) throw new ObjectDisposedException(nameof(ReplayRecorder));
            if (faulted) throw new InvalidOperationException("Recording failed and cannot continue.");
            Command[] batch = commands.ToArray();
            Array.Sort(batch);
            for (int i = 1; i < batch.Length; i++)
                if (batch[i - 1].CompareTo(batch[i]) == 0)
                    throw new ArgumentException("Duplicate player sequence within tick.", nameof(commands));
            if (world.Tick == ulong.MaxValue) throw new InvalidOperationException("Tick counter exhausted.");
            byte[] edits = WritePlacements(construction, publishedNavigation);
            if (publishedNavigation.HasValue && publishedNavigation.Value != world.TerrainRevision)
                throw new ArgumentException("Navigation publication does not match the current terrain revision.");
            try
            {
                if (publishedNavigation.HasValue && !world.PublishNavigation(publishedNavigation.Value))
                    throw new InvalidOperationException("No active terrain for navigation publication.");
                world.Step(batch, construction, out _);
                writer.Write(Batch);
                writer.Write(world.Tick);
                writer.Write(batch.Length);
                writer.Write(edits.Length);
                writer.Write(edits);
                foreach (Command command in batch) WriteCommand(command);
                if (world.Tick % HashInterval == 0) writer.Write(world.ComputeStateHash());
                if (world.Tick % CheckpointInterval == 0) WriteCheckpoint();
            }
            catch
            {
                faulted = true;
                throw;
            }
        }

        private static byte[] WritePlacements(ReadOnlySpan<SurfacePatch> construction, uint? publishedNavigation)
        {
            if (construction.IsEmpty && !publishedNavigation.HasValue) return Array.Empty<byte>();
            using var bytes = new MemoryStream();
            using var binary = new BinaryWriter(bytes);
            binary.Write(publishedNavigation.HasValue);
            if (publishedNavigation.HasValue) binary.Write(publishedNavigation.Value);
            binary.Write(construction.Length);
            foreach (SurfacePatch patch in construction)
            {
                if (patch == null) throw new ArgumentException("Replay construction entries must have geometry.");
                patch.WritePlacement(binary);
            }
            return bytes.ToArray();
        }

        private void WriteCommand(Command command)
        {
            writer.Write(command.Player);
            writer.Write(command.Sequence);
            writer.Write((byte)command.Kind);
            writer.Write(command.Unit);
            writer.Write(command.X);
            writer.Write(command.Y);
            writer.Write(command.Z);
            writer.Write(command.Type);
            writer.Write(command.Yaw);
        }

        private void WriteCheckpoint()
        {
            using var bytes = new MemoryStream();
            using (var compressed = new DeflateStream(bytes, CompressionLevel.Fastest, leaveOpen: true))
                world.WriteCheckpoint(compressed);
            byte[] payload = bytes.ToArray();
            using var hash = SHA256.Create();
            writer.Write(Checkpoint);
            writer.Write(world.Tick);
            writer.Write(payload.Length);
            writer.Write(hash.ComputeHash(payload));
            writer.Write(payload);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                if (faulted) return;
                writer.Write(End);
                writer.Write(world.Tick);
                writer.Write(HashBytes);
                writer.Write(world.ComputeStateHash());
            }
            finally
            {
                writer.Dispose();
            }
        }
    }

    public sealed class ReplayReader : IDisposable
    {
        private readonly BinaryReader reader;
        private readonly Heightfield ground;
        private readonly GroupNavigationBinding navigation;
        private readonly OCP.ITerrainQueries gameplayPaint;
        private readonly OCP.TerrainSpeedTable gameplaySpeeds;
        private byte[] finalHash;
        private readonly List<(ulong Tick, long Offset)> checkpoints = new List<(ulong, long)>();
        public MatchHeader Header { get; }
        public ulong FinalTick { get; private set; }

        public ReplayReader(Stream stream, MatchHeader expected, Heightfield ground = null)
            : this(stream, expected, ground, null)
        {
        }

        public ReplayReader(Stream stream, MatchHeader expected, Heightfield ground, GroupNavigationBinding navigation,
            OCP.ITerrainQueries gameplayPaint, OCP.TerrainSpeedTable gameplaySpeeds)
        {
            if (!stream.CanSeek) throw new ArgumentException("Replay reads require a seekable stream.", nameof(stream));
            this.ground = ground;
            this.navigation = navigation;
            this.gameplayPaint = gameplayPaint;
            this.gameplaySpeeds = gameplaySpeeds;
            reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            if (reader.ReadUInt32() != ReplayRecorder.Magic) throw new InvalidDataException("Unsupported replay format.");
            Header = new MatchHeader(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt64(),
                reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString());
            if (!Header.Equals(expected)) throw new InvalidDataException("Replay handshake mismatch.");
            BuildIndex();
        }

        public ReplayReader(Stream stream, MatchHeader expected, Heightfield ground, GroupNavigationBinding navigation)
            : this(stream, expected, ground, navigation, null, null)
        {
        }

        private void BuildIndex()
        {
            Stream stream = reader.BaseStream;
            bool checkpointRequired = true;
            while (stream.Position < stream.Length)
            {
                byte kind = reader.ReadByte();
                ulong tick = reader.ReadUInt64();
                int count = reader.ReadInt32();
                if (count < 0) throw new InvalidDataException("Negative replay record size.");
                if (kind == ReplayRecorder.Checkpoint && checkpointRequired)
                {
                    if (checkpoints.Count > 0 && tick != FinalTick)
                        throw new InvalidDataException("Checkpoint tick mismatch.");
                    checkpoints.Add((tick, stream.Position - sizeof(int)));
                    Skip(ReplayRecorder.HashBytes + (long)count);
                    FinalTick = tick;
                    checkpointRequired = false;
                }
                else if (kind == ReplayRecorder.Batch && !checkpointRequired)
                {
                    if (FinalTick == ulong.MaxValue || tick != FinalTick + 1)
                        throw new InvalidDataException("Replay ticks are not contiguous.");
                    int constructionBytes = reader.ReadInt32();
                    if (constructionBytes < 0) throw new InvalidDataException("Invalid replay construction size.");
                    Skip(constructionBytes + (long)count * ReplayRecorder.CommandBytes +
                        (tick % ReplayRecorder.HashInterval == 0 ? ReplayRecorder.HashBytes : 0));
                    FinalTick = tick;
                    checkpointRequired = tick % ReplayRecorder.CheckpointInterval == 0;
                }
                else if (kind == ReplayRecorder.End && !checkpointRequired && tick == FinalTick &&
                    count == ReplayRecorder.HashBytes)
                {
                    finalHash = reader.ReadBytes(count);
                    if (finalHash.Length != count || stream.Position != stream.Length)
                        throw new InvalidDataException("Invalid replay footer.");
                    break;
                }
                else throw new InvalidDataException("Unexpected replay record.");
            }
            if (checkpointRequired || finalHash == null)
                throw new InvalidDataException("Incomplete replay checkpoint or footer.");
        }

        private void Skip(long bytes)
        {
            Stream stream = reader.BaseStream;
            if (bytes > stream.Length - stream.Position) throw new EndOfStreamException();
            stream.Position += bytes;
        }

        public Simulation Seek(ulong tick)
        {
            if (tick < checkpoints[0].Tick || tick > FinalTick) throw new ArgumentOutOfRangeException(nameof(tick));
            int low = 0;
            int high = checkpoints.Count;
            while (high - low > 1)
            {
                int middle = low + (high - low) / 2;
                if (checkpoints[middle].Tick <= tick) low = middle;
                else high = middle;
            }
            var checkpoint = checkpoints[low];
            reader.BaseStream.Position = checkpoint.Offset;
            Simulation world = ReadCheckpoint();
            if (world.Tick != checkpoint.Tick || world.Seed != Header.Seed)
                throw new InvalidDataException("Checkpoint state does not match the replay header or index.");
            while (world.Tick < tick) ReadBatch(world);
            if (tick == FinalTick && !finalHash.AsSpan().SequenceEqual(world.ComputeStateHash()))
                throw new InvalidDataException($"Replay final hash mismatch at tick {tick}.");
            return world;
        }

        public void VerifyContinuously()
        {
            reader.BaseStream.Position = checkpoints[0].Offset;
            Simulation world = ReadCheckpoint();
            if (world.Tick != checkpoints[0].Tick || world.Seed != Header.Seed)
                throw new InvalidDataException("Initial checkpoint does not match the replay.");
            while (world.Tick < FinalTick)
            {
                ReadBatch(world);
                if (world.Tick % ReplayRecorder.CheckpointInterval != 0) continue;
                if (reader.ReadByte() != ReplayRecorder.Checkpoint || reader.ReadUInt64() != world.Tick)
                    throw new InvalidDataException("Missing or misordered replay checkpoint.");
                Simulation restored = ReadCheckpoint();
                if (!world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()))
                    throw new InvalidDataException($"Checkpoint mismatch at tick {world.Tick}.");
            }
            if (!finalHash.AsSpan().SequenceEqual(world.ComputeStateHash()))
                throw new InvalidDataException($"Replay final hash mismatch at tick {FinalTick}.");
        }

        private Simulation ReadCheckpoint()
        {
            int length = reader.ReadInt32();
            byte[] expected = reader.ReadBytes(ReplayRecorder.HashBytes);
            byte[] payload = reader.ReadBytes(length);
            using var hash = SHA256.Create();
            if (payload.Length != length || !expected.AsSpan().SequenceEqual(hash.ComputeHash(payload)))
                throw new InvalidDataException("Replay checkpoint checksum mismatch.");
            using var bytes = new MemoryStream(payload);
            using var compressed = new DeflateStream(bytes, CompressionMode.Decompress);
            using var state = new MemoryStream();
            compressed.CopyTo(state);
            state.Position = 0;
            return Simulation.ReadCheckpoint(state, ground, navigation, gameplayPaint, gameplaySpeeds);
        }

        private void ReadBatch(Simulation world)
        {
            if (reader.ReadByte() != ReplayRecorder.Batch) throw new InvalidDataException("Expected replay commands.");
            ulong tick = reader.ReadUInt64();
            int count = reader.ReadInt32();
            int size = reader.ReadInt32();
            SurfacePatch[] construction = ReadPlacements(world, size);
            var commands = new Command[count];
            for (int i = 0; i < count; i++)
            {
                commands[i] = new Command(reader.ReadByte(), reader.ReadUInt32(),
                    (CommandKind)reader.ReadByte(), reader.ReadUInt32(), reader.ReadInt32(),
                    reader.ReadInt32(), reader.ReadInt32(), reader.ReadUInt16(), reader.ReadUInt16());
                if (i > 0 && commands[i - 1].CompareTo(commands[i]) >= 0)
                    throw new InvalidDataException("Noncanonical replay commands.");
            }
            world.Step(commands, construction, out _);
            if (tick % ReplayRecorder.HashInterval == 0 &&
                !reader.ReadBytes(ReplayRecorder.HashBytes).AsSpan().SequenceEqual(world.ComputeStateHash()))
                throw new InvalidDataException($"Replay state hash mismatch at tick {tick}.");
        }

        private SurfacePatch[] ReadPlacements(Simulation world, int size)
        {
            if (size == 0) return Array.Empty<SurfacePatch>();
            byte[] payload = reader.ReadBytes(size);
            if (payload.Length != size) throw new EndOfStreamException();
            using var data = new MemoryStream(payload);
            using var binary = new BinaryReader(data);
            if (binary.ReadBoolean() && !world.PublishNavigation(binary.ReadUInt32()))
                throw new InvalidDataException("Replay attempted to publish stale navigation.");
            int count = binary.ReadInt32();
            if (count < 0 || count > (data.Length - data.Position) / 40)
                throw new InvalidDataException("Invalid replay placement count.");
            var result = new SurfacePatch[count];
            for (int i = 0; i < count; i++) result[i] = world.ReadPlacement(binary);
            if (data.Position != data.Length) throw new InvalidDataException("Trailing replay placement data.");
            return result;
        }

        public void Dispose() => reader.Dispose();
    }
}
