using System;
using System.Security.Cryptography;

namespace Sim.Core
{
    // All tiles read the same immutable seam samples from a row-major lattice.
    public sealed class Heightfield
    {
        public const int SampleCm = 500;
        public const int TileCm = 100000;
        public const int SamplesPerTile = TileCm / SampleCm;

        private readonly short[] samples;
        private readonly int stride;
        private readonly byte[] contentHash;
        internal ReadOnlySpan<byte> ContentHash => contentHash;
        public int MaximumElevationCm { get; }
        public int TilesX { get; }
        public int TilesY { get; }
        public int WidthCm { get; }
        public int HeightCm { get; }

        public Heightfield(int tilesX, int tilesY, ReadOnlySpan<short> elevationDm)
        {
            if (tilesX <= 0 || tilesY <= 0)
                throw new ArgumentException("Tile counts must be positive.");
            TilesX = tilesX;
            TilesY = tilesY;
            WidthCm = checked(tilesX * TileCm);
            HeightCm = checked(tilesY * TileCm);
            stride = checked(tilesX * SamplesPerTile + 1);
            int rows = checked(tilesY * SamplesPerTile + 1);
            if (elevationDm.Length != checked(stride * rows))
                throw new ArgumentException("Provide every global sample including the north and east edges.", nameof(elevationDm));
            samples = elevationDm.ToArray();
            short max = short.MinValue;
            foreach (short sample in samples) if (sample > max) max = sample;
            MaximumElevationCm = max * 10;
            // Feed SHA-256 fixed-size chunks using explicit little-endian heights.
            using var sha = SHA256.Create();
            var bytes = new byte[8192];
            for (int offset = 0; offset < samples.Length;)
            {
                int count = Math.Min(bytes.Length / 2, samples.Length - offset);
                for (int i = 0; i < count; i++)
                {
                    ushort sample = unchecked((ushort)samples[offset + i]);
                    bytes[2 * i] = (byte)(sample & 255);
                    bytes[2 * i + 1] = (byte)(sample >> 8);
                }
                sha.TransformBlock(bytes, 0, count * 2, bytes, 0);
                offset += count;
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            contentHash = sha.Hash;
        }

        public short TileSample(int tileX, int tileY, int sampleX, int sampleY)
        {
            if ((uint)tileX >= (uint)TilesX || (uint)tileY >= (uint)TilesY ||
                (uint)sampleX > SamplesPerTile || (uint)sampleY > SamplesPerTile)
                throw new ArgumentOutOfRangeException(nameof(sampleX), "Sample lies outside the tile.");
            return samples[(tileY * SamplesPerTile + sampleY) * stride + tileX * SamplesPerTile + sampleX];
        }

        internal int VertexElevationCm(int column, int row) => samples[row * stride + column] * 10;

        public int ElevationCm(int x, int y)
        {
            if ((uint)x >= (uint)WidthCm || (uint)y >= (uint)HeightCm)
                throw new ArgumentOutOfRangeException(nameof(x), "Point lies outside the half-open map.");
            return BoundaryElevationCm(x, y);
        }

        internal int BoundaryElevationCm(int x, int y)
        {
            int column = Math.Min(x / SampleCm, WidthCm / SampleCm - 1);
            int row = Math.Min(y / SampleCm, HeightCm / SampleCm - 1);
            int index = row * stride + column;
            int dx = x - column * SampleCm;
            int dy = y - row * SampleCm;

            // The southwest-to-northeast diagonal is shared by both planes.
            // Interpolate in centimeters before dividing toward zero.
            long southwest = samples[index] * 10L;
            long northeast = samples[index + stride + 1] * 10L;
            long weighted = southwest * (SampleCm - Math.Max(dx, dy)) + northeast * Math.Min(dx, dy);
            if (dx >= dy) weighted += samples[index + 1] * 10L * (dx - dy);
            else weighted += samples[index + stride] * 10L * (dy - dx);
            return (int)(weighted / SampleCm);
        }
    }
}
