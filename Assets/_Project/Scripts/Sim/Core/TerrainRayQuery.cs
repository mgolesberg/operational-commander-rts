using System;
using System.Collections.Generic;
using System.Numerics;

namespace Sim.Core
{
    public readonly struct TerrainContact
    {
        public readonly uint SurfaceId;
        public readonly BigInteger Numerator, Denominator;

        internal TerrainContact(uint surfaceId, BigInteger numerator, BigInteger denominator)
        {
            SurfaceId = surfaceId;
            Numerator = numerator;
            Denominator = denominator;
        }
    }

    public interface ITerrainRayQuery
    {
        // The Boolean distinguishes a base-ground contact (surface zero) from a miss.
        bool TryFirstContact(PointCm start, PointCm end, SurfaceFlags mask, out TerrainContact contact);
    }

    public sealed class TerrainRayQuery : ITerrainRayQuery
    {
        private readonly Simulation world;
        private readonly List<SurfacePatch> features = new List<SurfacePatch>();
        private readonly List<PatchInterval> intervals = new List<PatchInterval>();

        public TerrainRayQuery(Simulation world)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            if (world.BaseTerrain == null) throw new ArgumentException("A ray query requires terrain.", nameof(world));
        }

        // Reuse the terrain triangle traversal, collecting solid intervals instead of stopping at first contact.
        private ExplosionIntervals occupied;
        internal void CollectOccupied(PointCm start, PointCm end, ExplosionIntervals output)
        {
            occupied = output;
            try { TryFirstContact(start, end, SurfaceFlags.BlocksRays, out _); }
            finally { occupied = null; }
        }

        public int ObstructionCm(PointCm start, PointCm end, int limit)
        {
            if (limit <= 0 || !TryFirstContact(start, end, SurfaceFlags.BlocksRays, out _))
                return 0;

            // The smallest vertical lift that clears terrain is the obstruction
            // depth rounded up to centimeters, capped at the supplied limit.
            int low = 1, high = limit;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                var liftedStart = new PointCm(start.X, start.Y, checked(start.Z + mid));
                var liftedEnd = new PointCm(end.X, end.Y, checked(end.Z + mid));
                if (TryFirstContact(liftedStart, liftedEnd, SurfaceFlags.BlocksRays, out _))
                    low = mid + 1;
                else
                    high = mid;
            }
            return low;
        }

        // BigInteger keeps comparisons exact even for int32 endpoints and patch elevations.
        // Fractions are never converted to floating point in authoritative queries.
        private readonly struct Fraction : IComparable<Fraction>
        {
            internal readonly BigInteger N, D;
            internal Fraction(BigInteger n, BigInteger d)
            {
                N = d.Sign < 0 ? -n : n;
                D = BigInteger.Abs(d);
            }
            public int CompareTo(Fraction other) => (N * other.D).CompareTo(other.N * D);
            internal static Fraction Min(Fraction a, Fraction b) => a.CompareTo(b) <= 0 ? a : b;
        }

        private readonly struct PatchInterval
        {
            internal readonly SurfacePatch Patch;
            internal readonly Fraction Enter, Exit;
            internal PatchInterval(SurfacePatch patch, Fraction enter, Fraction exit)
            {
                Patch = patch;
                Enter = enter;
                Exit = exit;
            }
        }

        private readonly struct Segment
        {
            internal readonly PointCm Start;
            internal readonly long X, Y, Z;
            internal Segment(PointCm start, PointCm end)
            {
                Start = start;
                X = (long)end.X - start.X;
                Y = (long)end.Y - start.Y;
                Z = (long)end.Z - start.Z;
            }
        }

        public bool TryFirstContact(PointCm start, PointCm end, SurfaceFlags mask, out TerrainContact contact)
        {
            return TryFirstContact(start, end, mask, BigInteger.One, BigInteger.One, out contact);
        }

        internal bool TryFirstContact(PointCm start, PointCm directionPoint, SurfaceFlags mask,
            BigInteger limitN, BigInteger limitD, out TerrainContact contact,
            int playableWidthCm = int.MaxValue, int playableHeightCm = int.MaxValue)
        {
            contact = default;
            if ((mask & (SurfaceFlags.BlocksMovement | SurfaceFlags.BlocksVision | SurfaceFlags.BlocksRays)) == 0)
                return false;
            var ray = new Segment(start, directionPoint);
            int maximum = world.MaximumTerrainElevationCm;
            if (start.Z >= maximum && ((long)start.Z - maximum) * limitD + ray.Z * limitN >= 0)
                return false;
            var enter = new Fraction(0, 1);
            var exit = new Fraction(limitN, limitD);
            if (!ClipAxis(start.X, ray.X, 0, Math.Min(world.WidthCm, playableWidthCm), ref enter, ref exit) ||
                !ClipAxis(start.Y, ray.Y, 0, Math.Min(world.HeightCm, playableHeightCm), ref enter, ref exit))
                return false;

            world.ReadTerrainFeatures(new BoundsCm(
                Math.Min(start.X, CoordinateFloor(start.X, ray.X, exit)),
                Math.Min(start.Y, CoordinateFloor(start.Y, ray.Y, exit)),
                Math.Max(start.X, CoordinateCeiling(start.X, ray.X, exit)),
                Math.Max(start.Y, CoordinateCeiling(start.Y, ray.Y, exit))), features);
            intervals.Clear();
            foreach (SurfacePatch patch in features)
            {
                Fraction a = enter, b = exit;
                if (ClipAxis(start.X, ray.X, patch.Left, patch.Right, ref a, ref b) &&
                    ClipAxis(start.Y, ray.Y, patch.Bottom, patch.Top, ref a, ref b))
                    intervals.Add(new PatchInterval(patch, a, b));
            }
            intervals.Sort(CompareIntervals);

            Fraction cursor = enter;
            foreach (PatchInterval part in intervals)
            {
                if (TraceLattice(ray, cursor, part.Enter, null, out contact)) return true;
                if ((part.Patch.Flags & mask) != 0 &&
                    TraceLattice(ray, part.Enter, part.Exit, part.Patch, out contact)) return true;
                cursor = part.Exit;
            }
            return TraceLattice(ray, cursor, exit, null, out contact);
        }

        private static int CoordinateFloor(int start, long delta, Fraction time)
        {
            BigInteger value = start * time.D + delta * time.N;
            BigInteger quotient = BigInteger.DivRem(value, time.D, out BigInteger remainder);
            return (int)(remainder.Sign < 0 ? quotient - 1 : quotient);
        }

        private static int CoordinateCeiling(int start, long delta, Fraction time)
        {
            BigInteger value = start * time.D + delta * time.N;
            BigInteger quotient = BigInteger.DivRem(value, time.D, out BigInteger remainder);
            return (int)(remainder.Sign > 0 ? quotient + 1 : quotient);
        }

        private static int CompareIntervals(PatchInterval a, PatchInterval b)
        {
            int compare = a.Enter.CompareTo(b.Enter);
            return compare != 0 ? compare : a.Patch.Id.CompareTo(b.Patch.Id);
        }

        private static bool ClipAxis(int start, long delta, int min, int max, ref Fraction enter, ref Fraction exit)
        {
            if (delta == 0) return start >= min && start < max;
            var a = new Fraction((long)(delta > 0 ? min : max) - start, delta);
            var b = new Fraction((long)(delta > 0 ? max : min) - start, delta);
            if (a.CompareTo(enter) > 0) enter = a;
            if (b.CompareTo(exit) < 0) exit = b;
            return enter.CompareTo(exit) < 0;
        }

        private static int CellAt(int start, long delta, int origin, int spacing, Fraction time)
        {
            BigInteger dividend = ((long)start - origin) * time.D + delta * time.N;
            BigInteger quotient = BigInteger.DivRem(dividend, spacing * time.D, out BigInteger remainder);
            if (remainder.Sign < 0 || (remainder.IsZero && delta < 0)) quotient--;
            return (int)quotient;
        }

        private bool TraceLattice(Segment ray, Fraction enter, Fraction exit, SurfacePatch patch,
            out TerrainContact contact)
        {
            contact = default;
            if (enter.CompareTo(exit) >= 0) return false;
            int spacing = patch?.SampleSpacingCm ?? Heightfield.SampleCm;
            int left = patch?.Left ?? 0;
            int bottom = patch?.Bottom ?? 0;
            int column = CellAt(ray.Start.X, ray.X, left, spacing, enter);
            int row = CellAt(ray.Start.Y, ray.Y, bottom, spacing, enter);
            int stepX = Math.Sign(ray.X), stepY = Math.Sign(ray.Y);
            while (enter.CompareTo(exit) < 0)
            {
                long x = (long)left + (long)column * spacing;
                long y = (long)bottom + (long)row * spacing;
                var crossX = stepX == 0 ? exit : new Fraction(x + (stepX > 0 ? spacing : 0) - ray.Start.X, ray.X);
                var crossY = stepY == 0 ? exit : new Fraction(y + (stepY > 0 ? spacing : 0) - ray.Start.Y, ray.Y);
                Fraction end = Fraction.Min(exit, Fraction.Min(crossX, crossY));

                int sw = Vertex(patch, column, row);
                int ne = Vertex(patch, column + 1, row + 1);
                long diagonalStart = ((long)ray.Start.X - x) - ((long)ray.Start.Y - y);
                long diagonalDelta = ray.X - ray.Y;
                int side = (diagonalStart * enter.D + diagonalDelta * enter.N).Sign;
                if (side == 0) side = Math.Sign(diagonalDelta);
                bool east = side >= 0;
                Fraction split = end;
                if (diagonalDelta != 0)
                {
                    var crossing = new Fraction(-diagonalStart, diagonalDelta);
                    if (crossing.CompareTo(enter) > 0 && crossing.CompareTo(end) < 0) split = crossing;
                }

                if (TracePlane(ray, patch, column, row, x, y, spacing, sw, ne, east, enter, split, out contact))
                    return true;
                if (split.CompareTo(end) < 0 &&
                    TracePlane(ray, patch, column, row, x, y, spacing, sw, ne, !east, split, end, out contact))
                    return true;
                if (end.CompareTo(exit) >= 0) break;
                if (crossX.CompareTo(end) == 0) column += stepX;
                if (crossY.CompareTo(end) == 0) row += stepY;
                enter = end;
            }
            return false;
        }

        private int Vertex(SurfacePatch patch, int column, int row) => patch == null
            ? world.BaseTerrain.VertexElevationCm(column, row)
            : patch.VertexElevationCm(column, row);

        private bool TracePlane(Segment ray, SurfacePatch patch, int column, int row, long left, long bottom,
            int spacing, int sw, int ne, bool east, Fraction enter, Fraction exit, out TerrainContact contact)
        {
            int corner = east ? Vertex(patch, column + 1, row) : Vertex(patch, column, row + 1);
            long slopeX = east ? (long)corner - sw : (long)ne - corner;
            long slopeY = east ? (long)ne - corner : (long)corner - sw;
            BigInteger clearance = ((long)ray.Start.Z - sw) * spacing
                - (BigInteger)slopeX * (ray.Start.X - left) - (BigInteger)slopeY * (ray.Start.Y - bottom);
            BigInteger delta = ray.Z * spacing - (BigInteger)slopeX * ray.X - (BigInteger)slopeY * ray.Y;
            if (occupied != null)
            {
                bool belowStart = (clearance * enter.D + delta * enter.N).Sign < 0;
                bool belowEnd = (clearance * exit.D + delta * exit.N).Sign < 0;
                if (belowStart || belowEnd)
                {
                    var crossing = belowStart == belowEnd ? default : new Fraction(-clearance, delta);
                    var a = belowStart ? enter : crossing;
                    var b = belowEnd ? exit : crossing;
                    occupied.Add((long)((a.N << 30) / a.D), (long)((b.N << 30) / b.D));
                }
                contact = default;
                return false;
            }
            if ((clearance * enter.D + delta * enter.N).Sign < 0)
            {
                contact = new TerrainContact(patch?.Id ?? 0, enter.N, enter.D);
                return true;
            }
            // Contact requires entering solid ground; tangency at a ridge or
            // a segment laid along a surface remains clear.
            if ((clearance * exit.D + delta * exit.N).Sign < 0)
            {
                var first = new Fraction(-clearance, delta);
                contact = new TerrainContact(patch?.Id ?? 0, first.N, first.D);
                return true;
            }
            contact = default;
            return false;
        }
    }
}
