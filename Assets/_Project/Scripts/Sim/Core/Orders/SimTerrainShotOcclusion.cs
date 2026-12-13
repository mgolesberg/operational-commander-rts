using System;
using Sim.Core;

namespace OCP
{
    // Unit orders and damage remain on the existing combat path. Only the
    // geometry query crosses the meter/centimeter boundary here.
    public sealed class SimTerrainShotOcclusion : IShotOcclusion, IExplosionTerrain
    {
        private readonly Simulation world;
        private readonly TerrainRayQuery terrain;

        public SimTerrainShotOcclusion(Simulation world)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            terrain = new TerrainRayQuery(world);
        }

        public float MaximumElevationM => MaximumElevationCm * 0.01f;
        public int MaximumElevationCm => world.MaximumTerrainElevationCm;

        internal long ClipShotMm(SimShot shot, long limitMm, int playableWidthCm, int playableHeightCm)
        {
            if (limitMm <= 0) return 0;
            var start = new PointCm(RoundMmToCm(shot.ox), RoundMmToCm(shot.oz), RoundMmToCm(shot.oy));
            var end = new PointCm(
                RoundMmToCm(shot.ox + shot.dx * limitMm / SimFixed.OneQ30),
                RoundMmToCm(shot.oz + shot.dz * limitMm / SimFixed.OneQ30),
                RoundMmToCm(shot.oy + shot.dy * limitMm / SimFixed.OneQ30));
            return terrain.TryFirstContact(start, end, SurfaceFlags.BlocksRays, 1, 1,
                out TerrainContact hit, playableWidthCm, playableHeightCm)
                ? (long)(limitMm * hit.Numerator / hit.Denominator)
                : limitMm;
        }

        private static int RoundMmToCm(long mm) => checked((int)((mm + Math.Sign(mm) * 5L) / 10L));

        public float FirstBlocker(DirectShot shot, float limit)
        {
            PointCm start = ToPoint(shot.ox, shot.oy, shot.oz);
            PointCm end = ToPoint(shot.ox + shot.dx * (double)limit,
                shot.oy + shot.dy * (double)limit, shot.oz + shot.dz * (double)limit);
            return terrain.TryFirstContact(start, end, SurfaceFlags.BlocksRays, out TerrainContact hit)
                ? (float)(limit * ((double)hit.Numerator / (double)hit.Denominator))
                : float.PositiveInfinity;
        }

        public float FirstTerrainContact(float ox, float oy, float oz, float dx, float dy, float dz,
            float limit, int width, int height)
        {
            double entry = 0, exit = limit;
            if (!MapData.ClipMapAxis(ox, dx, width, ref entry, ref exit) ||
                !MapData.ClipMapAxis(oz, dz, height, ref entry, ref exit))
                return float.PositiveInfinity;
            var ray = new DirectShot
            {
                ox = (float)(ox + entry * dx), oy = (float)(oy + entry * dy), oz = (float)(oz + entry * dz),
                dx = dx, dy = dy, dz = dz
            };
            return (float)entry + FirstBlocker(ray, (float)(exit - entry));
        }

        public bool TryPickUnit(float ox, float oy, float oz, float dx, float dy, float dz,
            float limit, int width, int height, out uint id)
        {
            id = 0;
            double entry = 0, exit = limit;
            double ceiling = (world.MaximumTerrainElevationCm + 50000d) / 100d;
            if (oy > ceiling)
            {
                if (dy >= 0) return false;
                entry = (ceiling - oy) / dy;
            }
            if (!MapData.ClipMapAxis(ox, dx, width, ref entry, ref exit) ||
                !MapData.ClipMapAxis(oz, dz, height, ref entry, ref exit))
                return false;
            var start = ToPoint(ox + entry * dx, oy + entry * dy, oz + entry * dz);
            var end = ToPoint(ox + exit * dx, oy + exit * dy, oz + exit * dz);
            if (start.X == end.X && start.Y == end.Y && start.Z == end.Z)
                return false;
            var hit = world.TraceRay(start, end, default, scanAllUnits: false, segment: true);
            if (hit.Object.Kind != RayTerminationKind.Unit)
                return false;
            id = hit.Object.Id;
            return true;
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
            return Math.Min(limit, ObstructionCm(start, end, checked((int)Math.Ceiling(limit * 100.0))) * 0.01f);
        }

        public int ObstructionCm(PointCm start, PointCm end, int limit) =>
            terrain.ObstructionCm(start, end, limit);

        private static PointCm ToPoint(double x, double y, double z) =>
            new PointCm(ToCentimeters(x), ToCentimeters(z), ToCentimeters(y));

        private static int ToCentimeters(double meters) =>
            checked((int)Math.Round(meters * 100.0, MidpointRounding.AwayFromZero));
    }
}
