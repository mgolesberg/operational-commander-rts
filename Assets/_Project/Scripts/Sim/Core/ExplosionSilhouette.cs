using System;

namespace Sim.Core
{
    // Project along the sight line onto the dominant coordinate plane. This is
    // an affine transform of the orthographic silhouette, preserving centroids
    // and area ratios. Reflections make the projected sweep positive on both axes.
    internal static class ExplosionSilhouette
    {
        private const int Scale = 16; // sixteenths of a cm
        private readonly struct Vertex
        {
            internal readonly long X, Y;
            internal Vertex(long x, long y) { X = x; Y = y; }
            internal long Axis(bool vertical) => vertical ? Y : X;
        }

        private static int Clip(ReadOnlySpan<Vertex> polygon, Span<Vertex> result, bool vertical, long edge, bool lower)
        {
            int n = 0;
            Vertex previous = polygon[polygon.Length - 1];
            long a = previous.Axis(vertical) - edge;
            foreach (var current in polygon)
            {
                long b = current.Axis(vertical) - edge;
                if (a < 0 && b > 0 || a > 0 && b < 0)
                    result[n++] = new Vertex(previous.X + (current.X - previous.X) * a / (a - b),
                        previous.Y + (current.Y - previous.Y) * a / (a - b));
                if (lower ? b <= 0 : b >= 0) result[n++] = current;
                previous = current;
                a = b;
            }
            return n;
        }

        private static long Area(ReadOnlySpan<Vertex> p)
        {
            long sum = 0;
            Vertex a = p[p.Length - 1];
            foreach (var b in p)
            {
                sum += a.X * b.Y - a.Y * b.X;
                a = b;
            }
            return sum;
        }

        private static Vertex Centroid(ReadOnlySpan<Vertex> p)
        {
            long area = 0, x = 0, y = 0;
            Vertex a = p[p.Length - 1];
            foreach (var b in p)
            {
                long cross = a.X * b.Y - a.Y * b.X;
                area += cross;
                x += (a.X + b.X) * cross;
                y += (a.Y + b.Y) * cross;
                a = b;
            }
            return new Vertex(x / (3 * area), y / (3 * area));
        }

        // Cut off one third of the remaining area, then bisect the rest.
        private static long Cut(ReadOnlySpan<Vertex> p, bool vertical, int parts)
        {
            long lo = long.MaxValue, hi = long.MinValue;
            foreach (var v in p)
            {
                lo = Math.Min(lo, v.Axis(vertical));
                hi = Math.Max(hi, v.Axis(vertical));
            }
            Span<Vertex> scratch = stackalloc Vertex[12];
            long target = Area(p) / parts;
            while (hi - lo > 1)
            {
                long mid = lo + (hi - lo) / 2;
                int count = Clip(p, scratch, vertical, mid, true);
                if (Area(scratch.Slice(0, count)) < target) lo = mid;
                else hi = mid;
            }
            return hi;
        }

        private static int Split(Span<Vertex> remaining, int count, Span<Vertex> piece, bool vertical, int parts,
            out int rest)
        {
            var p = remaining.Slice(0, count);
            if (parts == 1)
            {
                rest = 0;
                p.CopyTo(piece);
                return count;
            }
            long edge = Cut(p, vertical, parts);
            int n = Clip(p, piece, vertical, edge, true);
            Span<Vertex> scratch = stackalloc Vertex[12];
            rest = Clip(p, scratch, vertical, edge, false);
            scratch.Slice(0, rest).CopyTo(remaining);
            return n;
        }

        // Local +Y is the front. Return the mask of samples on that face.
        internal static int Sample(PointCm source, int width, int length, int height, Span<PointCm> points)
        {
            Span<long> d = stackalloc long[] { source.X, source.Y, source.Z };
            Span<long> h = stackalloc long[] { width * 8L, length * 8L, height * 8L };
            if ((source.X | source.Y | source.Z) == 0)
                d[width <= length && width <= height ? 0 : length <= height ? 1 : 2] = 1;
            int k = Math.Abs(d[0]) >= Math.Abs(d[1]) ? 0 : 1;
            if (Math.Abs(d[2]) > Math.Abs(d[k])) k = 2;
            int i = (k + 1) % 3, j = (k + 2) % 3;
            long a = Math.Abs(d[i]), b = Math.Abs(d[j]), c = Math.Abs(d[k]);
            long w = h[i], l = h[j], r = h[k], u = r * a / c, v = r * b / c;
            Span<Vertex> hull = stackalloc Vertex[12];
            hull[0] = new Vertex(-w - u, -l - v);
            hull[1] = new Vertex(w - u, -l - v);
            hull[2] = new Vertex(w + u, -l + v);
            hull[3] = new Vertex(w + u, l + v);
            hull[4] = new Vertex(-w + u, l + v);
            hull[5] = new Vertex(-w - u, l - v);
            Span<Vertex> band = stackalloc Vertex[12], cell = stackalloc Vertex[12];
            Span<long> p = stackalloc long[3];
            // Opposite cells have opposite centroids. Only the first band and
            // the lower third of the middle band require polygon integration.
            Span<Vertex> centers = stackalloc Vertex[9];
            long edge = Cut(hull.Slice(0, 6), false, 3);
            int m = Clip(hull.Slice(0, 6), band, false, edge, true);
            for (int row = 0; row < 3; row++)
            {
                int size = Split(band, m, cell, true, 3 - row, out m);
                centers[row] = Centroid(cell.Slice(0, size));
            }
            int right = Clip(hull.Slice(0, 6), cell, false, edge, false);
            m = Clip(cell.Slice(0, right), band, false, -edge, true);
            int count = Split(band, m, cell, true, 3, out _);
            centers[3] = Centroid(cell.Slice(0, count));
            centers[4] = default;
            for (int t = 0; t < 4; t++) centers[8 - t] = new Vertex(-centers[t].X, -centers[t].Y);
            int mask = 0;
            for (int index = 0; index < 9; index++)
            {
                Vertex center = centers[index];
                long ti = a == 0 ? long.MaxValue : (w - center.X) * c / a;
                long tj = b == 0 ? long.MaxValue : (l - center.Y) * c / b;
                long t = Math.Min(r, Math.Min(ti, tj));
                int face = t == r ? k : t == ti ? i : j;
                if (face == 1 && d[1] > 0) mask |= 1 << index;
                p[k] = t;
                p[i] = center.X + a * t / c;
                p[j] = center.Y + b * t / c;
                p[face] = h[face];
                points[index] = new PointCm(Round(p[0], d[0]), Round(p[1], d[1]), Round(p[2], d[2]));
            }
            return mask;
        }

        private static int Round(long x, long direction) =>
            (int)((x + Math.Sign(x) * (Scale / 2)) / Scale) * (direction < 0 ? -1 : 1);
    }
}
