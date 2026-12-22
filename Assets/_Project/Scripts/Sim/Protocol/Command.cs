using System;

namespace Sim.Protocol
{
    public enum CommandKind : byte
    {
        Spawn, SetVelocity, Remove, GroupMove, DirectMove, QueueDirectMove, Stop, HoldFire, Chase, QueueChase,
        // GameplayOrder uses a scenario unit ID, order type, and queue bit in Z.
        // X/Y are centimeters for point orders. X is a scenario ID for Chase and Board.
        // SetAirPreference carries a PreferredHeight index in X.
        GameplayOrder, Unload, SetAmmoPolicy, SetAirPreference, Sprint, SetSprintAutocast,
        ArtilleryBurst, SetArtilleryBurstAutocast, SetEngageMode, SetAutoEngageDistance
    }
    public enum CommandResult : byte { Accepted, Invalid, UnknownUnit, WrongPlayer, Capacity }

    public readonly struct Command : IComparable<Command>
    {
        public readonly byte Player;
        public readonly uint Sequence, Unit;
        public readonly CommandKind Kind;
        public readonly int X, Y, Z;
        public readonly ushort Type, Yaw;

        public Command(byte player, uint sequence, CommandKind kind, uint unit = 0,
            int x = 0, int y = 0, int z = 0, ushort type = 0, ushort yaw = 0)
        {
            Player = player;
            Sequence = sequence;
            Kind = kind;
            Unit = unit;
            X = x;
            Y = y;
            Z = z;
            Type = type;
            Yaw = yaw;
        }

        public int CompareTo(Command other)
        {
            int player = Player.CompareTo(other.Player);
            return player != 0 ? player : Sequence.CompareTo(other.Sequence);
        }

        public static Command Chase(byte player, uint sequence, uint unit, uint target, int holdDistanceCm) =>
            new Command(player, sequence, CommandKind.Chase, unit, x: unchecked((int)target), y: holdDistanceCm);

        public static Command QueueChase(byte player, uint sequence, uint unit, uint target, int holdDistanceCm) =>
            new Command(player, sequence, CommandKind.QueueChase, unit, x: unchecked((int)target), y: holdDistanceCm);
    }
}
