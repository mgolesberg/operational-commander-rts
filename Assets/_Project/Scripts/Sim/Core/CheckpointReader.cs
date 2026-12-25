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

        public static Simulation ReadCheckpoint(Stream input, Heightfield ground, GroupNavigationBinding binding) =>
            ReadCheckpoint(input, ground, binding, null, null);

        public static Simulation ReadCheckpoint(Stream input, Heightfield ground, GroupNavigationBinding binding,
            OCP.ITerrainQueries gameplayPaint, OCP.TerrainSpeedTable gameplaySpeeds)
        {
            using var reader = new BinaryReader(input, System.Text.Encoding.UTF8, leaveOpen: true);
            uint schema = reader.ReadUInt32();
            bool gameplay = schema == GameplayCheckpointSchema || schema == PreDudLogCheckpointSchema || schema == MountMemoryCheckpointSchema || schema == PropelledCheckpointSchema || schema == TrenchCheckCheckpointSchema ||
                schema == FrontalHullCheckpointSchema || schema == EngagementCeilingCheckpointSchema ||
                schema == BurstCheckpointSchema || schema == SprintCheckpointSchema ||
                schema == OwaApproachCheckpointSchema ||
                schema == AirAdvisoryCheckpointSchema ||
                schema == ScheduledAirContactCheckpointSchema ||
                schema == FlightMotionCheckpointSchema ||
                schema == DirectionalWarheadCheckpointSchema ||
                schema == RadialWarheadCheckpointSchema ||
                schema == LegacyLandingCheckpointSchema;
            if (schema != Schema && !gameplay)
                throw new InvalidDataException("Unsupported checkpoint schema.");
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
            world.ReadUnits(reader, gameplay);
            bool hasTerrain = reader.ReadBoolean();
            if (hasTerrain != (ground != null)) throw new InvalidDataException("Checkpoint terrain does not match the supplied map.");
            world.terrain?.ReadState(reader);
            if (gameplay)
            {
                if (!hasTerrain) throw new InvalidDataException("Gameplay checkpoints require Sim terrain.");
                world.ReadGameplayCheckpoint(reader, gameplayPaint, gameplaySpeeds, schema);
            }
            else
                world.ReadOrderSections(reader, binding);
            return world;
        }

        private void ReadOrderSections(BinaryReader reader, GroupNavigationBinding binding)
        {
            int? section = ReadSectionTag(reader);
            bool hasGroups = section == GroupSectionMagic;
            if (hasGroups)
            {
                ReadGroups(reader, binding);
                section = ReadSectionTag(reader);
            }
            else if (binding != null)
            {
                BindGroupNavigation(binding);
            }
            if (hasGroups && section == DirectSectionMagic)
            {
                ReadDirect(reader);
                section = ReadSectionTag(reader);
            }
            if (section == TacticalSectionMagic)
            {
                ReadTacticalOrders(reader);
                section = ReadSectionTag(reader);
            }
            if (section == MixedOrderSectionMagic)
            {
                ReadMixedOrderQueues(reader);
                section = ReadSectionTag(reader);
            }
            if (section.HasValue) throw new InvalidDataException("Unknown or out-of-order checkpoint section.");
        }

        private static int? ReadSectionTag(BinaryReader reader)
        {
            int first = reader.BaseStream.ReadByte();
            if (first < 0) return null;
            return first | reader.ReadByte() << 8 | reader.ReadByte() << 16 | reader.ReadByte() << 24;
        }

        private void ReadUnits(BinaryReader reader, bool gameplay)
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
                bool invalidId = gameplay ? ids[slot] != (uint)slot : ids[slot] == 0 || ids[slot] >= nextId;
                if (invalidId || type[slot] >= types.Length ||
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
