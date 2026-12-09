using System;
using Sim.Core;

namespace OCP
{
    // Unit orders and damage remain on the existing combat path. Only the
    // geometry query crosses the meter/centimeter boundary here.
    public sealed class SimTerrainShotOcclusion : IShotOcclusion, IExplosionTerrain
    {
        private readonly Simulation world;
        private readonly ITerrainRayQuery terrain;

        public SimTerrainShotOcclusion(Simulation world)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            terrain = new TerrainRayQuery(world);
        }

        public float MaximumElevationM => world.MaximumTerrainElevationCm * 0.01f;

        public float FirstBlocker(DirectShot shot, float limit)
        {
            PointCm start = ToPoint(shot.ox, shot.oy, shot.oz);
            PointCm end = ToPoint(shot.ox + shot.dx * (double)limit,
                shot.oy + shot.dy * (double)limit, shot.oz + shot.dz * (double)limit);
            return terrain.TryFirstContact(start, end, SurfaceFlags.BlocksRays, out TerrainContact hit)
                ? (float)(limit * ((double)hit.Numerator / (double)hit.Denominator))
                : float.PositiveInfinity;
        }

        public bool HasLineOfSight(float ox, float oy, float oz, float tx, float ty, float tz)
        {
            if (ox == tx && oz == tz) return true;
            const double trim = 0.001;
            double dx = (double)tx - ox, dy = (double)ty - oy, dz = (double)tz - oz;
            PointCm start = ToPoint(ox + dx * trim, oy + dy * trim, oz + dz * trim);
            PointCm end = ToPoint(tx - dx * trim, ty - dy * trim, tz - dz * trim);
            return !terrain.TryFirstContact(start, end, SurfaceFlags.BlocksVision, out _);
        }

        public float TerrainObstruction(float x0, float y0, float z0,
            float x1, float y1, float z1, float limit)
        {
            if (limit <= 0f || Math.Min(y0, y1) >= MaximumElevationM) return 0f;
            PointCm start = ToPoint(x0, y0, z0);
            PointCm end = ToPoint(x1, y1, z1);
            if (!terrain.TryFirstContact(start, end, SurfaceFlags.BlocksRays, out _)) return 0f;

            // The smallest vertical lift that clears all solid terrain is
            // the maximum obstruction depth, rounded up to centimeters.
            int low = 1;
            int high = checked((int)Math.Ceiling(limit * 100.0));
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                var liftedStart = new PointCm(start.X, start.Y, checked(start.Z + mid));
                var liftedEnd = new PointCm(end.X, end.Y, checked(end.Z + mid));
                if (terrain.TryFirstContact(liftedStart, liftedEnd, SurfaceFlags.BlocksRays, out _))
                    low = mid + 1;
                else high = mid;
            }
            return Math.Min(limit, low * 0.01f);
        }

        private static PointCm ToPoint(double x, double y, double z) =>
            new PointCm(ToCentimeters(x), ToCentimeters(z), ToCentimeters(y));

        private static int ToCentimeters(double meters) =>
            checked((int)Math.Round(meters * 100.0, MidpointRounding.AwayFromZero));
    }
}
