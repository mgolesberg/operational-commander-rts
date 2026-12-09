using System;
using Sim.Core;

namespace Sim.Tests
{
    public static class TerrainChecks
    {
        public static void Run()
        {
            const int stride = 401;
            var samples = new short[stride * 401];
            var random = new Pcg32(1234, 0);
            for (int i = 0; i < samples.Length; i++)
                samples[i] = (short)((int)(random.Next() % 201) - 100);
            var field = new Heightfield(2, 2, samples);
            for (int i = 0; i <= 200; i++)
            {
                Require(field.TileSample(0, 0, 200, i) == field.TileSample(1, 0, 0, i));
                Require(field.TileSample(0, 0, i, 200) == field.TileSample(0, 1, i, 0));
            }
            for (int i = 0; i < 200; i++)
            {
                int point = i * 500 + 250;
                int height = field.ElevationCm(100000, point);
                Require(Math.Abs(field.ElevationCm(99999, point) - height) <= 4);
                Require(Math.Abs(field.ElevationCm(100001, point) - height) <= 4);
                height = field.ElevationCm(point, 100000);
                Require(Math.Abs(field.ElevationCm(point, 99999) - height) <= 4);
                Require(Math.Abs(field.ElevationCm(point, 100001) - height) <= 4);
            }

            var corners = new short[201 * 201];
            corners[0] = -10;
            corners[1] = 30;
            corners[201] = -30;
            corners[202] = 10;
            var triangle = new Heightfield(1, 1, corners);
            Require(triangle.ElevationCm(250, 250) == 0);
            Require(triangle.ElevationCm(375, 125) == 150);
            Require(triangle.ElevationCm(125, 375) == -150);
            corners[0] = 99;
            Require(triangle.ElevationCm(0, 0) == -100);
            RejectOutside(triangle, -1, 0);
            RejectOutside(triangle, 0, 100000);
        }

        private static void RejectOutside(Heightfield field, int x, int y)
        {
            try { field.ElevationCm(x, y); }
            catch (ArgumentOutOfRangeException) { return; }
            throw new InvalidOperationException("Heightfield must reject coordinates outside the half-open map.");
        }

        private static void Require(bool condition)
        {
            if (!condition) throw new InvalidOperationException("Heightfield seam or interpolation check failed.");
        }
    }
}
