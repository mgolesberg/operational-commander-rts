using System;

namespace Sim.Core
{
    public static class SimMath
    {
        public const int TickRate = 10;

        public static int FloorDivide(int value, int divisor)
        {
            if (divisor <= 0) throw new ArgumentOutOfRangeException(nameof(divisor));
            int quotient = value / divisor;
            return value % divisor < 0 ? quotient - 1 : quotient;
        }

        public static short ImportElevation(int decimeters) => checked((short)decimeters);

        internal static void AdvanceAxis(ref int position, int velocity, ref int residual, int low, int high)
        {
            long accumulated = (long)velocity + residual;
            long next = position + accumulated / 100;
            residual = (int)(accumulated % 100);
            if (next <= low && (next < low || residual < 0))
            {
                position = low;
                residual = 0;
            }
            else if (next >= high && (next > high || residual > 0))
            {
                position = high;
                residual = 0;
            }
            else position = checked((int)next);
        }
    }

    // PCG-XSH-RR 64/32 with independently selected odd increments.
    public struct Pcg32
    {
        public ulong State { get; private set; }
        public ulong Increment { get; }

        public Pcg32(ulong seed, ulong stream)
        {
            if (stream > long.MaxValue) throw new ArgumentOutOfRangeException(nameof(stream));
            State = 0;
            Increment = (stream << 1) | 1;
            Next();
            State = unchecked(State + seed);
            Next();
        }

        internal void RestoreState(ulong state) => State = state;

        public uint Next()
        {
            unchecked
            {
                ulong state = State;
                State = state * 6364136223846793005UL + Increment;
                uint bits = (uint)(((state >> 18) ^ state) >> 27);
                int rotation = (int)(state >> 59);
                return (bits >> rotation) | (bits << ((32 - rotation) & 31));
            }
        }
    }
}
