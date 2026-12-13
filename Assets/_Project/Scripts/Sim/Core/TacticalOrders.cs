using System.Collections.Generic;
using System.IO;
using Sim.Content;
using Sim.Protocol;

namespace Sim.Core
{
    public readonly struct TacticalOrder
    {
        public CommandKind Kind { get; }
        public uint Target { get; }
        public int HoldDistanceCm { get; }

        internal TacticalOrder(CommandKind kind, uint target, int holdDistanceCm)
        {
            Kind = kind;
            Target = target;
            HoldDistanceCm = holdDistanceCm;
        }
    }

    public sealed partial class Simulation
    {
        private const int TacticalSectionMagic = 0x54414354;
        private const int MixedOrderSectionMagic = 0x4D495851;
        private readonly SortedDictionary<uint, TacticalOrder> tacticalOrders = new SortedDictionary<uint, TacticalOrder>();
        private readonly SortedDictionary<uint, Queue<Command>> mixedOrderQueues = new SortedDictionary<uint, Queue<Command>>();
        private readonly List<uint> lostChases = new List<uint>();

        public bool TryGetTacticalOrder(uint unit, out TacticalOrder order) =>
            tacticalOrders.TryGetValue(unit, out order);

        private CommandResult ApplyTacticalOrder(Command command)
        {
            if (!slots.TryGetValue(command.Unit, out int slot)) return CommandResult.UnknownUnit;
            if (team[slot] != command.Player) return CommandResult.WrongPlayer;

            TacticalOrder order;
            if (command.Kind == CommandKind.Chase || command.Kind == CommandKind.QueueChase)
            {
                uint target = unchecked((uint)command.X);
                if (!slots.TryGetValue(target, out int targetSlot)) return CommandResult.UnknownUnit;
                if (!ValidChase(slot, targetSlot, command.Y)) return CommandResult.Invalid;
                if (command.Kind == CommandKind.QueueChase && TryAppendMixedOrder(command))
                    return CommandResult.Accepted;
                order = new TacticalOrder(CommandKind.Chase, target, command.Y);
            }
            else
            {
                order = new TacticalOrder(CommandKind.HoldFire, 0, 0);
            }

            RemoveFromGroups(command.Unit);
            directMoves.Remove(command.Unit);
            mixedOrderQueues.Remove(command.Unit);
            StopMotion(slot);
            tacticalOrders[command.Unit] = order;
            return CommandResult.Accepted;
        }

        private bool ValidChase(int slot, int target, int holdDistanceCm) =>
            groupBinding != null && holdDistanceCm >= 0 && team[target] != team[slot] &&
            types[type[slot]].MovementProfile < groupBinding.SpeedsMmPerSec.Length;

        private void SteerChases()
        {
            if (tacticalOrders.Count == 0) return;
            lostChases.Clear();
            foreach (var entry in tacticalOrders)
            {
                TacticalOrder order = entry.Value;
                if (order.Kind != CommandKind.Chase) continue;
                int slot = slots[entry.Key];
                if (!slots.TryGetValue(order.Target, out int target))
                {
                    StopMotion(slot);
                    lostChases.Add(entry.Key);
                    continue;
                }

                long dx = (long)x[target] - x[slot];
                long dy = (long)y[target] - y[slot];
                if (dx * dx + dy * dy <= (long)order.HoldDistanceCm * order.HoldDistanceCm)
                {
                    StopMotion(slot);
                    continue;
                }
                ushort profile = types[type[slot]].MovementProfile;
                int speed = ScaledSpeed(slot, profile, groupBinding.SpeedsMmPerSec[profile]);
                SteerToward(slot, x[target], y[target], speed);
            }
            foreach (uint unit in lostChases)
            {
                tacticalOrders.Remove(unit);
                StartNextMixedOrder(unit);
            }
        }

        private bool TryAppendMixedOrder(Command command)
        {
            if (!mixedOrderQueues.TryGetValue(command.Unit, out Queue<Command> queue))
            {
                if (!tacticalOrders.ContainsKey(command.Unit) &&
                    (command.Kind != CommandKind.QueueChase || !directMoves.ContainsKey(command.Unit)))
                    return false;
                queue = new Queue<Command>();
                mixedOrderQueues.Add(command.Unit, queue);
            }
            // Player is implicit in the owner and sequence has no meaning after acceptance.
            queue.Enqueue(new Command(command.Player, 0, command.Kind, command.Unit,
                command.X, command.Y, type: command.Kind == CommandKind.QueueDirectMove ? command.Type : (ushort)0));
            return true;
        }

        private void StartNextMixedOrder(uint unit)
        {
            if (!mixedOrderQueues.TryGetValue(unit, out Queue<Command> queue)) return;
            while (queue.Count > 0)
            {
                Command next = queue.Dequeue();
                if (next.Kind == CommandKind.QueueDirectMove)
                {
                    var move = new DirectOrder { X = next.X, Y = next.Y, Profile = next.Type };
                    // Coalesce consecutive Move legs to preserve normal direct-move timing.
                    while (queue.Count > 0 && queue.Peek().Kind == CommandKind.QueueDirectMove)
                    {
                        Command leg = queue.Dequeue();
                        move.Legs.Enqueue(new DirectLeg { X = leg.X, Y = leg.Y, Profile = leg.Type });
                    }
                    directMoves.Add(unit, move);
                    break;
                }
                uint target = unchecked((uint)next.X);
                if (!slots.ContainsKey(target)) continue;
                tacticalOrders.Add(unit, new TacticalOrder(CommandKind.Chase, target, next.Y));
                break;
            }
            if (queue.Count == 0) mixedOrderQueues.Remove(unit);
        }

        private void WriteMixedOrderQueues(BinaryWriter writer)
        {
            if (mixedOrderQueues.Count == 0) return;
            writer.Write(MixedOrderSectionMagic);
            writer.Write(mixedOrderQueues.Count);
            foreach (var entry in mixedOrderQueues)
            {
                writer.Write(entry.Key);
                writer.Write(entry.Value.Count);
                foreach (Command order in entry.Value)
                {
                    writer.Write((byte)order.Kind);
                    writer.Write(order.X);
                    writer.Write(order.Y);
                    writer.Write(order.Type);
                }
            }
        }

        private void ReadMixedOrderQueues(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count <= 0 || count > Count) throw new InvalidDataException("Invalid mixed order queue count.");
            for (int i = 0; i < count; i++)
            {
                uint unit = reader.ReadUInt32();
                int length = reader.ReadInt32();
                if (length <= 0 || !slots.TryGetValue(unit, out int slot) ||
                    mixedOrderQueues.ContainsKey(unit) ||
                    (!directMoves.ContainsKey(unit) && !tacticalOrders.ContainsKey(unit)))
                    throw new InvalidDataException("Invalid mixed order queue.");
                var queue = new Queue<Command>();
                for (int leg = 0; leg < length; leg++)
                {
                    var kind = (CommandKind)reader.ReadByte();
                    int targetX = reader.ReadInt32();
                    int targetY = reader.ReadInt32();
                    ushort profile = reader.ReadUInt16();
                    uint target = unchecked((uint)targetX);
                    bool valid = kind == CommandKind.QueueDirectMove
                        ? groupBinding != null && HasTerrain && profile < TerrainCosts.LocomotionCount &&
                            (uint)targetX < (uint)WidthCm && (uint)targetY < (uint)HeightCm
                        : kind == CommandKind.QueueChase && profile == 0 && groupBinding != null &&
                            target > 0 && target < nextId && target != unit && targetY >= 0 &&
                            types[type[slot]].MovementProfile < groupBinding.SpeedsMmPerSec.Length &&
                            (!slots.TryGetValue(target, out int targetSlot) || ValidChase(slot, targetSlot, targetY));
                    if (!valid) throw new InvalidDataException("Invalid mixed order leg.");
                    queue.Enqueue(new Command(team[slot], 0, kind, unit, targetX, targetY, type: profile));
                }
                mixedOrderQueues.Add(unit, queue);
            }
        }

        private string CompareMixedOrderQueues(Simulation other)
        {
            if (mixedOrderQueues.Count != other.mixedOrderQueues.Count) return "mixed order queue count";
            foreach (var entry in mixedOrderQueues)
            {
                if (!other.mixedOrderQueues.TryGetValue(entry.Key, out Queue<Command> expected) ||
                    entry.Value.Count != expected.Count)
                    return $"unit {entry.Key} mixed order queue";
                var expectedOrders = expected.GetEnumerator();
                foreach (Command order in entry.Value)
                {
                    expectedOrders.MoveNext();
                    Command next = expectedOrders.Current;
                    if (order.Kind != next.Kind || order.X != next.X || order.Y != next.Y || order.Type != next.Type)
                        return $"unit {entry.Key} mixed order queue";
                }
            }
            return null;
        }

        private void StopMotion(int slot)
        {
            vx[slot] = vy[slot] = vz[slot] = 0;
            rx[slot] = ry[slot] = rz[slot] = 0;
        }

        private void WriteTacticalOrders(BinaryWriter writer)
        {
            if (tacticalOrders.Count == 0) return;
            writer.Write(TacticalSectionMagic);
            writer.Write(tacticalOrders.Count);
            foreach (var entry in tacticalOrders)
            {
                writer.Write(entry.Key);
                writer.Write((byte)entry.Value.Kind);
                writer.Write(entry.Value.Target);
                writer.Write(entry.Value.HoldDistanceCm);
            }
        }

        private void ReadTacticalOrders(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count <= 0 || count > Count) throw new InvalidDataException("Invalid tactical order count.");
            for (int i = 0; i < count; i++)
            {
                uint unit = reader.ReadUInt32();
                var kind = (CommandKind)reader.ReadByte();
                uint target = reader.ReadUInt32();
                int holdDistance = reader.ReadInt32();
                if (!slots.TryGetValue(unit, out int slot) || tacticalOrders.ContainsKey(unit) ||
                    memberGroup.ContainsKey(unit) || directMoves.ContainsKey(unit))
                    throw new InvalidDataException("Invalid tactical order unit.");
                bool valid = kind == CommandKind.HoldFire
                    ? target == 0 && holdDistance == 0
                    : kind == CommandKind.Chase && slots.TryGetValue(target, out int targetSlot) &&
                        ValidChase(slot, targetSlot, holdDistance);
                if (!valid) throw new InvalidDataException("Invalid tactical order.");
                tacticalOrders.Add(unit, new TacticalOrder(kind, target, holdDistance));
            }
        }

        private string CompareTacticalOrders(Simulation other)
        {
            if (tacticalOrders.Count != other.tacticalOrders.Count) return "tactical order count";
            foreach (var entry in tacticalOrders)
            {
                TacticalOrder order = entry.Value;
                if (!other.tacticalOrders.TryGetValue(entry.Key, out TacticalOrder expected) ||
                    order.Kind != expected.Kind || order.Target != expected.Target ||
                    order.HoldDistanceCm != expected.HoldDistanceCm)
                    return $"unit {entry.Key} tactical order";
            }
            return null;
        }
    }
}
