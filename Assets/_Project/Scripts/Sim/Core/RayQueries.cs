using System;

namespace Sim.Core
{
    public readonly struct PointCm
    {
        public readonly int X, Y, Z;
        public PointCm(int x, int y, int z) { X = x; Y = y; Z = z; }
    }

    public readonly struct Occluder
    {
        public readonly uint Id;
        public readonly PointCm Min, Max;
        public readonly SurfaceFlags Flags;

        public Occluder(uint id, PointCm min, PointCm max, SurfaceFlags flags)
        {
            if (id == 0 || min.X > max.X || min.Y > max.Y || min.Z > max.Z)
                throw new ArgumentException("A mapped occluder requires a nonzero ID and valid box bounds.");
            Id = id;
            Min = min;
            Max = max;
            Flags = flags;
        }
    }

    public interface IRayOcclusion
    {
        // Returns zero if clear and otherwise the nearest obstructing object's ID.
        uint FirstBlocker(PointCm start, PointCm end, SurfaceFlags mask, uint excludeId = 0);
    }

    // Geometry is supplied by authoritative content. Projection and rendering are irrelevant.
    public sealed class BoxOcclusion : IRayOcclusion
    {
        private readonly Occluder[] boxes;

        public BoxOcclusion(ReadOnlySpan<Occluder> boxes)
        {
            this.boxes = boxes.ToArray();
            Array.Sort(this.boxes, (a, b) => a.Id.CompareTo(b.Id));
            for (int i = 0; i < this.boxes.Length; i++)
                if (this.boxes[i].Id == 0 || (i > 0 && this.boxes[i - 1].Id == this.boxes[i].Id))
                    throw new ArgumentException("Occluder IDs must be unique and nonzero.", nameof(boxes));
        }

        private readonly struct Fraction : IComparable<Fraction>
        {
            private readonly long numerator;
            private readonly ulong denominator;

            internal Fraction(long numerator, ulong denominator)
            {
                this.numerator = numerator;
                this.denominator = denominator;
            }

            public int CompareTo(Fraction other)
            {
                if (numerator < 0 && other.numerator >= 0) return -1;
                if (numerator >= 0 && other.numerator < 0) return 1;
                // Each factor is at most uint.MaxValue because inputs are differences of int32 coordinates.
                ulong left = (ulong)Math.Abs(numerator) * other.denominator;
                ulong right = (ulong)Math.Abs(other.numerator) * denominator;
                return numerator < 0 ? right.CompareTo(left) : left.CompareTo(right);
            }
        }

        public uint FirstBlocker(PointCm start, PointCm end, SurfaceFlags mask, uint excludeId = 0)
        {
            uint bestId = 0;
            var best = new Fraction(1, 1);
            foreach (Occluder box in boxes)
            {
                if (box.Id == excludeId || (box.Flags & mask) == 0) continue;
                var entry = new Fraction(0, 1);
                var exit = new Fraction(1, 1);
                if (Clip(start.X, end.X, box.Min.X, box.Max.X, ref entry, ref exit) &&
                    Clip(start.Y, end.Y, box.Min.Y, box.Max.Y, ref entry, ref exit) &&
                    Clip(start.Z, end.Z, box.Min.Z, box.Max.Z, ref entry, ref exit) &&
                    (bestId == 0 || entry.CompareTo(best) < 0))
                {
                    bestId = box.Id;
                    best = entry;
                }
            }
            return bestId;
        }

        private static bool Clip(int start, int end, int min, int max, ref Fraction entry, ref Fraction exit)
        {
            long delta = (long)end - start;
            if (delta == 0) return start >= min && start <= max;
            ulong distance = (ulong)Math.Abs(delta);
            var near = new Fraction(delta > 0 ? (long)min - start : (long)start - max, distance);
            var far = new Fraction(delta > 0 ? (long)max - start : (long)start - min, distance);
            if (near.CompareTo(entry) > 0) entry = near;
            if (far.CompareTo(exit) < 0) exit = far;
            return entry.CompareTo(exit) <= 0;
        }
    }
}
