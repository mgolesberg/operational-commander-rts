using System;
using System.IO;
using Sim.Content;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        // Restore expects a stream containing exactly one checkpoint. Base terrain is shared content.
        // Worlds with group orders need the same navigation binding to restore route state.
        public static Simulation ReadCheckpoint(Stream input, Heightfield ground = null) =>
            ReadCheckpoint(input, ground, null);

        public static Simulation ReadCheckpoint(Stream input, Heightfield ground, GroupNavigationBinding binding)
        {
            using var reader = new BinaryReader(input, System.Text.Encoding.UTF8, leaveOpen: true);
            if (reader.ReadUInt32() != Schema) throw new InvalidDataException("Unsupported checkpoint schema.");
            ulong tick = reader.ReadUInt64();
            ulong seed = reader.ReadUInt64();
            int width = reader.ReadInt32();
            int height = reader.ReadInt32();
            int capacity = reader.ReadInt32();
            ulong nextId = reader.ReadUInt64();
            if (capacity <= 0 || nextId == 0 || nextId > (ulong)uint.MaxValue + 1)
                throw new InvalidDataException("Invalid checkpoint capacity or next unit ID.");
            int count = reader.ReadInt32();
            if (count <= 0 || count > 65536) throw new InvalidDataException("Invalid checkpoint type count.");
            var types = new UnitType[count];
            for (int i = 0; i < types.Length; i++)
            {
                ushort widthCm = reader.ReadUInt16();
                ushort lengthCm = reader.ReadUInt16();
                ushort heightCm = reader.ReadUInt16();
                ushort profile = reader.ReadUInt16();
                types[i] = new UnitType(widthCm, lengthCm, heightCm, reader.ReadUInt32(), profile, reader.ReadBoolean());
            }

            var world = new Simulation(capacity, width, height, seed, types, ground) { Tick = tick, nextId = nextId };
            if (reader.ReadInt32() != world.random.Length) throw new InvalidDataException("Invalid RNG stream count.");
            for (int i = 0; i < world.random.Length; i++)
            {
                ulong state = reader.ReadUInt64();
                ulong increment = reader.ReadUInt64();
                if (increment != world.random[i].Increment) throw new InvalidDataException("Invalid RNG stream selector.");
                world.random[i].RestoreState(state);
            }
            world.ReadUnits(reader);
            bool hasTerrain = reader.ReadBoolean();
            if (hasTerrain != (ground != null)) throw new InvalidDataException("Checkpoint terrain does not match the supplied map.");
            world.terrain?.ReadState(reader);
            world.ReadGroups(reader, binding);
            if (input.ReadByte() != -1) throw new InvalidDataException("Trailing checkpoint data.");
            return world;
        }

        private void ReadUnits(BinaryReader reader)
        {
            var occupied = new bool[Capacity];
            freeCount = reader.ReadInt32();
            if ((uint)freeCount > (uint)Capacity) throw new InvalidDataException("Invalid checkpoint free slot count.");
            for (int i = 0; i < freeCount; i++) free[i] = ReadSlot(reader, occupied);
            Count = reader.ReadInt32();
            if (Count != Capacity - freeCount) throw new InvalidDataException("Invalid checkpoint active unit count.");
            for (int i = 0; i < Count; i++)
            {
                int slot = ReadSlot(reader, occupied);
                active[i] = slot;
                denseIndex[slot] = i;
                ids[slot] = reader.ReadUInt32();
                type[slot] = reader.ReadUInt16();
                yaw[slot] = reader.ReadUInt16();
                team[slot] = reader.ReadByte();
                health[slot] = reader.ReadUInt32();
                surfaceIds[slot] = reader.ReadUInt32();
                x[slot] = reader.ReadInt32();
                y[slot] = reader.ReadInt32();
                z[slot] = reader.ReadInt32();
                vx[slot] = reader.ReadInt32();
                vy[slot] = reader.ReadInt32();
                vz[slot] = reader.ReadInt32();
                rx[slot] = ReadResidual(reader);
                ry[slot] = ReadResidual(reader);
                rz[slot] = ReadResidual(reader);
                if (ids[slot] == 0 || ids[slot] >= nextId || type[slot] >= types.Length ||
                    team[slot] == byte.MaxValue || (uint)x[slot] >= (uint)WidthCm || (uint)y[slot] >= (uint)HeightCm ||
                    slots.ContainsKey(ids[slot]))
                    throw new InvalidDataException("Invalid checkpoint unit.");
                slots.Add(ids[slot], slot);
            }
        }

        private static int ReadSlot(BinaryReader reader, bool[] occupied)
        {
            int slot = reader.ReadInt32();
            if ((uint)slot >= (uint)occupied.Length || occupied[slot])
                throw new InvalidDataException("Invalid or repeated checkpoint slot.");
            occupied[slot] = true;
            return slot;
        }

        private static int ReadResidual(BinaryReader reader)
        {
            int residual = reader.ReadInt32();
            if (residual <= -100 || residual >= 100) throw new InvalidDataException("Invalid movement residual.");
            return residual;
        }
    }
}
