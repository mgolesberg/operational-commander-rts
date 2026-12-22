using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Sim.Content;
using Sim.Protocol;

namespace Sim.Core
{
    public enum CriticalCondition : byte
    {
        None, CriticalWounds, OnFire, WeaponBroken, Lucky
    }

    public readonly struct UnitSnapshot
    {
        public readonly uint Id, Health, MaxHealth, SurfaceId;
        public readonly bool IsInside, IsRiding;
        public readonly ushort Type, Yaw;
        public readonly byte Team;
        public readonly int X, Y, Z;
        public readonly CriticalCondition Critical;

        internal UnitSnapshot(uint id, uint health, ushort type, ushort yaw, byte team, int x, int y, int z, uint surfaceId,
            uint maxHealth, bool isInside = false, bool isRiding = false, CriticalCondition critical = CriticalCondition.None)
        {
            Id = id;
            MaxHealth = maxHealth;
            IsInside = isInside;
            IsRiding = isRiding;
            Health = health;
            Type = type;
            Yaw = yaw;
            Team = team;
            X = x;
            Y = y;
            Z = z;
            SurfaceId = surfaceId;
            Critical = critical;
        }
    }

    public sealed partial class Simulation
    {
        public const uint Schema = 1;
        private readonly UnitType[] types;
        private readonly TerrainSurface terrain;
        private readonly Dictionary<uint, int> slots;
        private SpatialIndex unitIndex;
        private readonly int[] active, denseIndex, free;
        private readonly uint[] ids, health, surfaceIds;
        private readonly ushort[] type, yaw;
        private readonly byte[] team;
        private readonly int[] x, y, z, vx, vy, vz, rx, ry, rz;
        private readonly Pcg32[] random;
        private Command[] commands = Array.Empty<Command>();
        private CommandResult[] results = Array.Empty<CommandResult>();
        private int freeCount;
        private ulong nextId = 1;

        public ulong Tick { get; private set; }
        public ulong Seed { get; }
        public int Count { get; private set; }
        public int WidthCm { get; }
        public int HeightCm { get; }
        public int Capacity => ids.Length;

        public Simulation(int capacity, int widthCm, int heightCm, ulong seed, UnitType[] unitTypes,
            Heightfield ground = null)
        {
            if (capacity <= 0 || widthCm <= 0 || heightCm <= 0)
                throw new ArgumentException("World dimensions and capacity must be positive.");
            if (unitTypes == null || unitTypes.Length == 0 || unitTypes.Length > 65536)
                throw new ArgumentException("A type table indexed by uint16 is required.", nameof(unitTypes));
            types = (UnitType[])unitTypes.Clone();
            foreach (UnitType definition in types)
                if (definition.Health == 0) throw new ArgumentException("Uninitialized unit type.", nameof(unitTypes));
            WidthCm = widthCm;
            HeightCm = heightCm;
            Seed = seed;
            if (ground != null)
            {
                if (ground.WidthCm != widthCm || ground.HeightCm != heightCm)
                    throw new ArgumentException("Terrain dimensions must match the world.", nameof(ground));
                terrain = new TerrainSurface(ground);
            }
            slots = new Dictionary<uint, int>(capacity);
            active = new int[capacity];
            denseIndex = new int[capacity];
            free = new int[capacity];
            for (int i = 0; i < capacity; i++) free[i] = capacity - 1 - i;
            freeCount = capacity;
            ids = new uint[capacity];
            health = new uint[capacity];
            surfaceIds = new uint[capacity];
            type = new ushort[capacity];
            yaw = new ushort[capacity];
            team = new byte[capacity];
            x = new int[capacity];
            y = new int[capacity];
            z = new int[capacity];
            vx = new int[capacity];
            vy = new int[capacity];
            vz = new int[capacity];
            rx = new int[capacity];
            ry = new int[capacity];
            rz = new int[capacity];
            // Stream IDs 0-2 are reserved for controllers, navigation and gameplay in schema 1.
            random = new[] { new Pcg32(seed, 0), new Pcg32(seed, 1), new Pcg32(seed, 2) };
        }

        public UnitSnapshot GetUnit(int index)
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            return SnapshotAtSlot(active[index]);
        }

        public bool TryGetUnit(uint id, out UnitSnapshot snapshot)
        {
            if (slots.TryGetValue(id, out int slot))
            {
                snapshot = SnapshotAtSlot(slot);
                return true;
            }
            snapshot = default;
            return false;
        }

        private UnitSnapshot SnapshotAtSlot(int slot)
        {
            if (gameplayTracker != null)
            {
                SurfaceSample surface = terrain?.Query(x[slot], y[slot]) ?? default;
                return new UnitSnapshot(ids[slot], (uint)gameplayOrders.HP(slot), type[slot], yaw[slot],
                    team[slot], x[slot], y[slot], z[slot], surface.SurfaceId,
                    (uint)gameplayOrders.MaxHP(slot), gameplayOrders.IsInside(slot), gameplayOrders.IsRiding(slot),
                    gameplayOrders.CriticalConditionOf(slot));
            }
            return new UnitSnapshot(ids[slot], health[slot], type[slot], yaw[slot],
                team[slot], x[slot], y[slot], z[slot], surfaceIds[slot], types[type[slot]].Health);
        }

        // Results follow canonical command order and remain valid until the next Step.
        public ReadOnlySpan<CommandResult> Step(ReadOnlySpan<Command> batch)
            => Step(batch, ReadOnlySpan<SurfacePatch>.Empty, out _);

        public ReadOnlySpan<CommandResult> Step(ReadOnlySpan<Command> batch,
            ReadOnlySpan<SurfacePatch> construction, out bool constructionAccepted)
        {
            if (gameplayOrders != null)
                return StepGameplay(batch, construction, out constructionAccepted);
            return StepMovement(batch, construction, out constructionAccepted);
        }

        private ReadOnlySpan<CommandResult> StepMovement(ReadOnlySpan<Command> batch,
            ReadOnlySpan<SurfacePatch> construction, out bool constructionAccepted)
        {
            ulong nextTick = checked(Tick + 1);
            PrepareCommands(batch, ref commands, ref results);
            for (int i = 0; i < batch.Length; i++) results[i] = Apply(commands[i]);
            constructionAccepted = construction.IsEmpty || (terrain != null && terrain.TryConstruct(construction));
            ProcessGroups();
            SteerDirectMoves();
            SteerChases();
            AdvanceMovement();
            Tick = nextTick;
            return results.AsSpan(0, batch.Length);
        }

        private static void PrepareCommands(ReadOnlySpan<Command> batch,
            ref Command[] commands, ref CommandResult[] results)
        {
            if (commands.Length < batch.Length)
            {
                commands = new Command[batch.Length];
                results = new CommandResult[batch.Length];
            }
            batch.CopyTo(commands);
            Array.Sort(commands, 0, batch.Length);
            for (int i = 1; i < batch.Length; i++)
                if (commands[i - 1].CompareTo(commands[i]) == 0)
                    throw new ArgumentException("Duplicate player sequence within tick.", nameof(batch));
        }

        public SurfacePatch ReadPlacement(BinaryReader reader)
        {
            if (terrain == null) throw new InvalidDataException("A placement requires base terrain.");
            return SurfacePatch.ReadState(reader);
        }

        public SurfaceSample GetSurface(int x, int y)
        {
            if (terrain == null) throw new InvalidOperationException("World has no heightfield.");
            return terrain.Query(x, y);
        }

        public bool TryGetTerrainFeature(uint id, out SurfacePatch patch)
        {
            patch = null;
            return terrain != null && terrain.TryGetFeature(id, out patch);
        }

        internal bool HasTerrain => terrain != null;

        internal bool CanNavigateBetween(int x, int y, int nextX, int nextY) =>
            terrain != null && terrain.CanTraverse(x, y, nextX, nextY);

        public int MaximumTerrainElevationCm => terrain?.MaximumElevationCm ?? 0;

        public Heightfield BaseTerrain => terrain?.BaseTerrain;

        public void ReadTerrainFeatures(BoundsCm bounds, List<SurfacePatch> output)
        {
            if (terrain == null) throw new InvalidOperationException("World has no heightfield.");
            terrain.ReadFeatures(bounds, output);
        }

        public uint TerrainTileRevision(int x, int y) => terrain?.TileRevision(x, y) ?? 0;

        public uint NavigationRegionRevision(int x, int y) => terrain?.RegionRevision(x, y) ?? 0;
        public bool IsNavigationRegionReady(int x, int y) => terrain?.IsRegionReady(x, y) ?? true;
        internal uint PublishedNavigationRevision => terrain?.NavigationRevision ?? 0;

        public uint TerrainRevision => terrain?.Revision ?? 0;
        public bool NavigationReady => terrain?.NavigationReady ?? true;
        public bool PublishNavigation(uint revision) => terrain != null && terrain.PublishNavigation(revision);

        public bool TryConstructTerrain(ReadOnlySpan<SurfacePatch> patches)
        {
            if (terrain == null || !terrain.TryConstruct(patches))
                return false;
            if (!patches.IsEmpty)
                gameplayOrders?.InvalidateMovementTerrain();
            return true;
        }

        private void AdvanceMovement()
        {
            for (int i = 0; i < Count; i++)
            {
                int slot = active[i];
                int oldX = x[slot];
                int oldY = y[slot];
                if (terrain != null && types[type[slot]].Grounded) AdvanceGrounded(slot);
                else
                {
                    SimMath.AdvanceAxis(ref x[slot], vx[slot], ref rx[slot], 0, WidthCm - 1);
                    SimMath.AdvanceAxis(ref y[slot], vy[slot], ref ry[slot], 0, HeightCm - 1);
                    SimMath.AdvanceAxis(ref z[slot], vz[slot], ref rz[slot], int.MinValue, int.MaxValue);
                }
                if (unitIndex != null && (x[slot] != oldX || y[slot] != oldY))
                    unitIndex.Upsert(ids[slot], UnitBounds(slot));
            }
        }

        private void AdvanceGrounded(int slot)
        {
            TryAdvanceHorizontal(slot, WidthCm - 1, HeightCm - 1, null);
            SurfaceSample sample = terrain.Query(x[slot], y[slot]);
            z[slot] = sample.ElevationCm;
            surfaceIds[slot] = sample.SurfaceId;
        }

        // Both order modes integrate mm/s on the same fixed tick. Gameplay
        // additionally checks authored paint and updates elevation in its stance phase.
        internal bool TryAdvanceHorizontal(int slot, int lastX, int lastY, OCP.SimTerrainQueries map)
        {
            int nextX = x[slot], nextY = y[slot];
            SimMath.AdvanceAxis(ref nextX, vx[slot], ref rx[slot], 0, lastX);
            SimMath.AdvanceAxis(ref nextY, vy[slot], ref ry[slot], 0, lastY);
            bool clear = map != null
                ? map.CanTraverseCm(x[slot], y[slot], nextX, nextY)
                : terrain.CanTraverse(x[slot], y[slot], nextX, nextY);
            if (!clear)
            {
                rx[slot] = ry[slot] = 0;
                return false;
            }
            x[slot] = nextX;
            y[slot] = nextY;
            return true;
        }

        private CommandResult Apply(Command command)
        {
            if (command.Player == byte.MaxValue) return CommandResult.Invalid;
            if (command.Kind == CommandKind.Spawn) return Spawn(command);
            if (command.Kind == CommandKind.GroupMove) return ApplyGroupMove(command);
            if (command.Kind == CommandKind.DirectMove) return ApplyDirectMove(command);
            if (command.Kind == CommandKind.QueueDirectMove) return ApplyQueueDirectMove(command);
            if (command.Kind == CommandKind.HoldFire || command.Kind == CommandKind.Chase ||
                command.Kind == CommandKind.QueueChase)
                return ApplyTacticalOrder(command);
            if (command.Kind != CommandKind.Remove && command.Kind != CommandKind.SetVelocity &&
                command.Kind != CommandKind.Stop)
                return CommandResult.Invalid;
            if (!slots.TryGetValue(command.Unit, out int slot)) return CommandResult.UnknownUnit;
            if (team[slot] != command.Player) return CommandResult.WrongPlayer;
            // A direct velocity or removal overrides group and direct steering for that unit.
            RemoveFromGroups(command.Unit);
            directMoves.Remove(command.Unit);
            tacticalOrders.Remove(command.Unit);
            mixedOrderQueues.Remove(command.Unit);
            if (command.Kind == CommandKind.Stop)
            {
                StopMotion(slot);
            }
            else if (command.Kind == CommandKind.SetVelocity)
            {
                vx[slot] = command.X;
                vy[slot] = command.Y;
                vz[slot] = command.Z;
            }
            else
            {
                int last = active[--Count];
                active[denseIndex[slot]] = last;
                denseIndex[last] = denseIndex[slot];
                slots.Remove(command.Unit);
                unitIndex?.Remove(command.Unit);
                ids[slot] = 0;
                free[freeCount++] = slot;
            }
            return CommandResult.Accepted;
        }

        private CommandResult Spawn(Command command)
        {
            if (command.Type >= types.Length || command.Unit != 0 ||
                (uint)command.X >= (uint)WidthCm || (uint)command.Y >= (uint)HeightCm)
                return CommandResult.Invalid;
            bool followsTerrain = terrain != null && types[command.Type].Grounded;
            SurfaceSample sample = followsTerrain ? terrain.Query(command.X, command.Y) : default;
            if ((sample.Flags & SurfaceFlags.BlocksMovement) != 0) return CommandResult.Invalid;
            if (freeCount == 0 || nextId > uint.MaxValue) return CommandResult.Capacity;
            int slot = free[--freeCount];
            uint id = (uint)nextId++;
            ids[slot] = id;
            slots.Add(id, slot);
            denseIndex[slot] = Count;
            active[Count++] = slot;
            team[slot] = command.Player;
            type[slot] = command.Type;
            yaw[slot] = command.Yaw;
            health[slot] = types[command.Type].Health;
            x[slot] = command.X;
            y[slot] = command.Y;
            z[slot] = followsTerrain ? sample.ElevationCm : command.Z;
            surfaceIds[slot] = sample.SurfaceId;
            vx[slot] = vy[slot] = vz[slot] = rx[slot] = ry[slot] = rz[slot] = 0;
            unitIndex?.Upsert(id, UnitBounds(slot));
            return CommandResult.Accepted;
        }

        // The index is derived from committed coordinates. Its presence never changes the tick result.
        public void QueryUnits(BoundsCm area, List<uint> results, out int candidateCount)
        {
            if (gameplayTracker != null)
            {
                gameplayTracker.QueryBounds(area, results, out candidateCount);
                return;
            }
            EnsureUnitIndex();
            unitIndex.Query(area, results);
            candidateCount = unitIndex.CandidateCount;
        }

        private void EnsureUnitIndex()
        {
            if (unitIndex == null)
            {
                unitIndex = new SpatialIndex();
                for (int i = 0; i < Count; i++)
                {
                    int slot = active[i];
                    unitIndex.Upsert(ids[slot], UnitBounds(slot));
                }
            }
        }

        private BoundsCm UnitBounds(int slot)
        {
            UnitType definition = types[type[slot]];
            // Half the sum of dimensions encloses the box at any yaw.
            int reach = (definition.WidthCm + definition.LengthCm + 1) / 2;
            return new BoundsCm(x[slot] - reach, y[slot] - reach,
                (int)Math.Min(int.MaxValue, (long)x[slot] + reach),
                (int)Math.Min(int.MaxValue, (long)y[slot] + reach));
        }

        // BinaryWriter encodes primitive integers in little-endian order.
        public void WriteCheckpoint(Stream output)
        {
            var gameplayTerrain = gameplayOrders?.terrain as OCP.SimTerrainQueries;
            if (gameplayOrders != null && gameplayTerrain == null)
                throw new InvalidOperationException("Gameplay checkpoints require a Sim terrain adapter.");
            using var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
            writer.Write(gameplayTerrain == null ? Schema : GameplayCheckpointSchema);
            writer.Write(Tick);
            writer.Write(Seed);
            writer.Write(WidthCm);
            writer.Write(HeightCm);
            writer.Write(Capacity);
            writer.Write(nextId);
            writer.Write(types.Length);
            foreach (UnitType definition in types)
            {
                writer.Write(definition.WidthCm);
                writer.Write(definition.LengthCm);
                writer.Write(definition.HeightCm);
                writer.Write(definition.MovementProfile);
                writer.Write(definition.Health);
                writer.Write(definition.Grounded);
            }
            writer.Write(random.Length);
            foreach (Pcg32 stream in random)
            {
                writer.Write(stream.State);
                writer.Write(stream.Increment);
            }
            writer.Write(freeCount);
            for (int i = 0; i < freeCount; i++) writer.Write(free[i]);
            writer.Write(Count);
            for (int i = 0; i < Count; i++) WriteUnit(writer, active[i]);
            writer.Write(terrain != null);
            terrain?.WriteState(writer);
            if (gameplayTerrain != null)
            {
                WriteGameplayCheckpoint(writer, gameplayTerrain);
                return;
            }
            WriteGroups(writer);
            WriteTacticalOrders(writer);
            WriteMixedOrderQueues(writer);
        }

        private void WriteUnit(BinaryWriter writer, int slot)
        {
            writer.Write(slot);
            writer.Write(ids[slot]);
            writer.Write(type[slot]);
            writer.Write(yaw[slot]);
            writer.Write(team[slot]);
            writer.Write(health[slot]);
            writer.Write(surfaceIds[slot]);
            writer.Write(x[slot]);
            writer.Write(y[slot]);
            writer.Write(z[slot]);
            writer.Write(vx[slot]);
            writer.Write(vy[slot]);
            writer.Write(vz[slot]);
            writer.Write(rx[slot]);
            writer.Write(ry[slot]);
            writer.Write(rz[slot]);
        }

        public byte[] ComputeStateHash()
        {
            using var bytes = new MemoryStream();
            WriteCheckpoint(bytes);
            bytes.Position = 0;
            using var sha = SHA256.Create();
            return sha.ComputeHash(bytes);
        }
    }
}
