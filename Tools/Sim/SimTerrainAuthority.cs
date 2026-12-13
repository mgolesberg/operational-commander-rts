using System;
using System.Collections.Generic;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

// Builds authoritative Sim terrain mirrors of legacy height fixtures so the
// F-022 harnesses resolve exposures against Sim.Core/Sim.Content instead of
// the compatibility MapData sampling. Compiled into Sim.exe only; every
// order harness now drives gameplay through Simulation.Step.
internal static class SimTerrainAuthority
{
    internal static SimTerrainQueries Mirror(ITerrainQueries map)
    {
        if (map == null) throw new ArgumentNullException("map");
        var ground = new Heightfield(1, 1, new short[201 * 201]);
        var world = new Simulation(1, 100000, 100000, 1234,
            new UnitType[] { new UnitType(300, 600, 250, 48) }, ground);
        List<SurfacePatch> patches = MirrorPatches(map);
        world.Step(Array.Empty<Command>(), patches.ToArray(), out bool accepted);
        if (!accepted) throw new InvalidOperationException("Sim terrain mirror rejected.");
        return new SimTerrainQueries(world, map.Width, map.Height);
    }

    // The fixture measures volleys around the origin; the Sim map is half-open
    // from zero. Only the terrain query needs the translated range coordinates.
    internal sealed class CenteredRange : IShotOcclusion
    {
        private readonly IShotOcclusion terrain;
        internal CenteredRange(bool clipToMap = false)
        {
            var world = SimTerrainQueries.CreateFlatTerrainWorld(1000, 1000, 1234);
            terrain = clipToMap ? new SimTerrainQueries(world, 1000, 1000) : new SimTerrainShotOcclusion(world);
        }
        public float MaximumElevationM => terrain.MaximumElevationM;
        public float FirstBlocker(DirectShot shot, float limit)
        {
            shot.ox += 500f;
            shot.oz += 500f;
            return terrain.FirstBlocker(shot, limit);
        }
    }

    private static List<SurfacePatch> MirrorPatches(ITerrainQueries map)
    {
        List<int[]> boxes = ComponentBoxes(map);
        var patches = new List<SurfacePatch>(boxes.Count);
        uint id = 1;
        foreach (int[] box in boxes)
            patches.Add(MirrorPatch(map, box, id++));
        return patches;
    }

    private static SurfacePatch MirrorPatch(ITerrainQueries map, int[] box, uint id)
    {
        int cols = box[2] - box[0] + 2;
        int rows = box[3] - box[1] + 2;
        int floor = int.MaxValue;
        int peak = int.MinValue;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int h = CellHeight(map, box[0] + c, box[1] + r);
                if (h < floor) floor = h;
                if (h > peak) peak = h;
            }
        if (floor > 0 || peak < 0)
            throw new InvalidOperationException("Mirror patch must touch the flat datum.");
        if (floor < 0 && peak > 0)
            throw new InvalidOperationException("Mirror patch mixes cut and fill; split the fixture.");
        // Vertices shared with a feature cell take the feature height, so
        // flat floors and plateaus extend to the shared edge instead of
        // ramping across the interior. Rim vertices stay at datum.
        bool raise = peak > 0;
        var heights = new int[cols * rows];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                heights[r * cols + c] = VertexHeight(map, box[0] + c, box[1] + r, raise);
        FeatureKind kind = raise ? FeatureKind.Berm : FeatureKind.Trench;
        return new SurfacePatch(id, kind, 0, 0,
            SurfaceFlags.BlocksRays | SurfaceFlags.BlocksVision,
            box[0] * 100, box[1] * 100, (box[2] + 1) * 100, (box[3] + 1) * 100,
            100, heights);
    }

    private static int CellHeight(ITerrainQueries map, int x, int z)
    {
        if (x < 0 || z < 0 || x >= map.Width || z >= map.Height) return 0;
        return map.HeightAt(x, z) * 100;
    }

    private static int VertexHeight(ITerrainQueries map, int vx, int vz, bool raise)
    {
        int h = CellHeight(map, vx, vz);
        if (raise)
        {
            h = Math.Max(h, CellHeight(map, vx - 1, vz));
            h = Math.Max(h, CellHeight(map, vx, vz - 1));
            h = Math.Max(h, CellHeight(map, vx - 1, vz - 1));
        }
        else
        {
            h = Math.Min(h, CellHeight(map, vx - 1, vz));
            h = Math.Min(h, CellHeight(map, vx, vz - 1));
            h = Math.Min(h, CellHeight(map, vx - 1, vz - 1));
        }
        return h;
    }

    // Connected non-zero regions dilated by one cell, as inclusive cell boxes.
    // Dilation guarantees zero-valued rims so patches stitch to the flat base.
    private static List<int[]> ComponentBoxes(ITerrainQueries map)
    {
        int w = map.Width;
        int h = map.Height;
        if (w * 100 > 100000 || h * 100 > 100000)
            throw new InvalidOperationException("Mirror fixture exceeds the 1 km Sim world.");
        var dilated = new bool[w * h];
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (map.HeightAt(x, z) != 0)
                {
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx;
                            int nz = z + dz;
                            if (nx >= 0 && nx < w && nz >= 0 && nz < h)
                                dilated[nz * w + nx] = true;
                        }
                }
            }
        var seen = new bool[w * h];
        var boxes = new List<int[]>();
        var stack = new Stack<int>();
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!dilated[z * w + x] || seen[z * w + x]) continue;
                int x0 = x;
                int x1 = x;
                int z0 = z;
                int z1 = z;
                stack.Clear();
                stack.Push(z * w + x);
                seen[z * w + x] = true;
                while (stack.Count > 0)
                {
                    int cell = stack.Pop();
                    int cx = cell % w;
                    int cz = cell / w;
                    if (cx < x0) x0 = cx;
                    if (cx > x1) x1 = cx;
                    if (cz < z0) z0 = cz;
                    if (cz > z1) z1 = cz;
                    if (cx > 0) Visit(dilated, seen, w, h, stack, cx - 1, cz);
                    if (cx + 1 < w) Visit(dilated, seen, w, h, stack, cx + 1, cz);
                    if (cz > 0) Visit(dilated, seen, w, h, stack, cx, cz - 1);
                    if (cz + 1 < h) Visit(dilated, seen, w, h, stack, cx, cz + 1);
                }
                boxes.Add(new int[] { x0, z0, x1, z1 });
            }
        for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count; j++)
            {
                if (boxes[i][0] <= boxes[j][2] && boxes[j][0] <= boxes[i][2] &&
                    boxes[i][1] <= boxes[j][3] && boxes[j][1] <= boxes[i][3])
                    throw new InvalidOperationException("Mirror fixture boxes intersect.");
            }
        return boxes;
    }

    private static void Visit(bool[] dilated, bool[] seen, int w, int h, Stack<int> stack, int x, int z)
    {
        if (dilated[z * w + x] && !seen[z * w + x])
        {
            seen[z * w + x] = true;
            stack.Push(z * w + x);
        }
    }
}
