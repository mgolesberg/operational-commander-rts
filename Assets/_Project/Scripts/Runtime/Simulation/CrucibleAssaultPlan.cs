using System;
using System.Collections.Generic;
using Sim.Core;

namespace OCP
{
    // Trench-assault variant of the Crucible: three east-west trench lines
    // across the full 10 km frontage at 1 km, 3 km and 5 km from the north
    // edge (z = 1000, 3000, 5000; map +Z runs south). Each line is a 2 m
    // wide, 3 m deep straight cut alternating 100 m of trench with 20 m of
    // gap. Hostile infantry holds the trenches; armor and extra infantry hold
    // the north half; Sovereigns sit on the north rim and mortars in the
    // north quarter. Every hostile unit stays on Idle (fire at will), with
    // auto-acquisition ceilings so Sovereigns only engage targets in the
    // north 3.5 km (z <= 3500) and mortars only targets in the north 5.5 km
    // (z <= 5500). The player spawns friendlies at will at the south spawn
    // point (bottom of the south slope) and walks them 2 km north on quiet
    // move orders. Pure C# so headless harnesses verify every claim below.
    public static class CrucibleAssaultPlan
    {
        public const int MapSize = 10000;
        public const float TrenchMeters = 100f;
        public const float GapMeters = 20f;
        public const int TrenchWidthM = 2;
        public const int TrenchDepthM = 3;
        public static readonly float[] TrenchLines = { 1000f, 3000f, 5000f };

        // Auto-acquisition ceilings (meters south of the north edge).
        public const float SovereignCeilingZ = 3500f;
        public const float MortarCeilingZ = 5500f;

        // Friendly spawn at the bottom of the south slope (rim base r = 4400
        // on the south axis) and the quiet-move rally 2 km north of it.
        public const float SpawnX = 5000f;
        public const float SpawnZ = 9400f;
        public const float RallyX = 5000f;
        public const float RallyZ = 7400f;

        // Headroom for player-spawned friendlies on top of the hostile roster.
        public const int SpawnHeadroom = 256;

        public const int TrenchInfantryPerFullSegment = 5;
        public const int NorthInfantry = 250;
        public const int BigBrothers = 10;
        public const int Buggies = 50;
        public const int IronCurtains = 20;
        public const int Mortars = 6;
        public const int Sovereigns = 4;

        // The assault holds the central third of the map; trench infantry
        // holds only the middle sixth of each line. Everything outside stays
        // dug but empty.
        public static bool InMiddleThird(float x) => x >= MapSize / 3f && x < MapSize * 2f / 3f;
        public static bool InMiddleSixth(float x) => x >= MapSize * 5f / 12f && x < MapSize * 7f / 12f;

        public static int TrenchInfantryPerLine
        {
            get
            {
                // One line's worth: infantry every 20 m along each dug segment
                // inside the middle sixth.
                int total = 0;
                for (float start = 0f; start < MapSize; start += TrenchMeters + GapMeters)
                {
                    float end = Math.Min(start + TrenchMeters, MapSize);
                    for (float x = start + 10f; x < end; x += 20f)
                        if (InMiddleSixth(x))
                            total++;
                }
                return total;
            }
        }

        public static int HostileTotal =>
            3 * TrenchInfantryPerLine + NorthInfantry + BigBrothers + Buggies + IronCurtains + Mortars + Sovereigns;

        public static int Capacity => HostileTotal + SpawnHeadroom;

        public enum UnitKind { TrenchInfantry, Infantry, BigBrother, Buggy, IronCurtain, Mortar, Sovereign }

        public readonly struct Spawn
        {
            public readonly UnitKind Kind;
            public readonly int Side;
            public readonly float X;
            public readonly float Z;
            public readonly float Yaw;
            public readonly float MaxTargetZ;
            public EngageMode? EngageModeOverride =>
                Kind == UnitKind.Mortar || Kind == UnitKind.Sovereign ? EngageMode.AnyTarget : (EngageMode?)null;
            public AutoEngageDistance EngageDistance =>
                EngageModeOverride.HasValue ? AutoEngageDistance.Full : AutoEngageDistance.ThreeQuarters;

            public Spawn(UnitKind kind, int side, float x, float z, float yaw, float maxTargetZ)
            {
                Kind = kind;
                Side = side;
                X = x;
                Z = z;
                Yaw = yaw;
                MaxTargetZ = maxTargetZ;
            }
        }

        public readonly struct TrenchSegment
        {
            public readonly float X0;
            public readonly float X1;
            public readonly float Z;

            public TrenchSegment(float x0, float x1, float z)
            {
                X0 = x0;
                X1 = x1;
                Z = z;
            }
        }

        // West-to-east trench runs per line: 100 m of trench, 20 m of gap.
        public static IEnumerable<TrenchSegment> TrenchSegments()
        {
            foreach (float z in TrenchLines)
            {
                for (float start = 0f; start < MapSize; start += TrenchMeters + GapMeters)
                    yield return new TrenchSegment(start, Math.Min(start + TrenchMeters, MapSize), z);
            }
        }

        // The single painted row of a trench line (a 1 m slit) and the
        // infantry sit line at its center.
        public static int TrenchRow(float line) => (int)line - 1;
        public static float TrenchSitZ(float line) => line - 0.5f;

        // Carves the 2 m assault trenches into a 1 m paint grid: straight
        // cuts 3 m below the local ground along each dug segment. Impassable
        // cells (cutout lips and cliffs) are left intact, so the trench can
        // pause for a few meters where it crosses a wall.
        public static void CarveTrenches(MapData map)
        {
            foreach (var segment in TrenchSegments())
            {
                int x0 = Math.Max((int)segment.X0, 0);
                int x1 = Math.Min((int)Math.Ceiling(segment.X1), map.Width);
                int z = TrenchRow(segment.Z);
                for (int x = x0; x < x1; x++)
                {
                    if (!map.InBounds(x, z) || !map.IsPassable(x, z))
                        continue;
                    map.SetCell(x, z, TerrainType.Open, (short)(map.HeightAt(x, z) - TrenchDepthM));
                }
                map.MarkSharpSurface(x0, z, x1 - 1, z);
            }
        }

        // One narrow occluding surface per trench line so rays and vision
        // read the same 2 m cut the units stand in. Interior vertices sample
        // the carved paint at the 25 cm lattice; boundary vertices sample the
        // live heightfield so they match its boundary exactly. Gap stretches
        // sample natural ground, so they occlude exactly like uncut terrain.
        // The east edge stops one lattice step short of the map border so
        // every boundary vertex stays inside the public elevation query.
        public static SurfacePatch[] TrenchPatches(MapData paint, Heightfield field)
        {
            var patches = new SurfacePatch[TrenchLines.Length];
            for (int i = 0; i < TrenchLines.Length; i++)
            {
                float line = TrenchLines[i];
                const int spacing = 25;
                int left = 0, bottom = TrenchRow(line) * 100, right = MapSize * 100 - spacing, top = (TrenchRow(line) + 1) * 100;
                int columns = (right - left) / spacing + 1;
                int rows = (top - bottom) / spacing + 1;
                var heights = new int[columns * rows];
                for (int row = 0; row < rows; row++)
                {
                    for (int column = 0; column < columns; column++)
                    {
                        int wx = left + column * spacing, wy = bottom + row * spacing;
                        bool boundary = column == 0 || column == columns - 1 || row == 0 || row == rows - 1;
                        heights[row * columns + column] = boundary
                            ? field.ElevationCm(wx, wy)
                            : paint.HeightAt(Math.Min(wx / 100, paint.Width - 1), Math.Min(wy / 100, paint.Height - 1)) * 100;
                    }
                }
                patches[i] = new SurfacePatch((uint)(901 + i), FeatureKind.Trench, 0, 0,
                    SurfaceFlags.BlocksRays | SurfaceFlags.BlocksVision,
                    left, bottom, right, top, spacing, heights);
            }
            return patches;
        }

        // Full assault world: Crucible baseline with trenches carved, the
        // authored (stroke-free) assault document applied, then the narrow
        // trench surfaces constructed on top.
        public static Simulation BuildWorld(AuthoredMap document, uint seed, int capacity, out MapData paint)
        {
            var baseline = LargeMapPresets.CreateCrucible();
            CarveTrenches(baseline);
            var world = document.Build(seed, out paint, baseline, capacity);
            if (!world.TryConstructTerrain(TrenchPatches(paint, world.BaseTerrain)))
                throw new InvalidOperationException("Could not construct the assault trench surfaces.");
            world.PublishNavigation(world.TerrainRevision);
            return world;
        }

        public static void Deploy(uint seed, int playerSide, Action<Spawn> spawn)
        {
            const int spacing = 20;
            const float yawSouth = 0f; // 0 rad = +Z = facing the southern attacker.
            var random = new Random(unchecked((int)seed));
            var occupied = new HashSet<(int X, int Z)>();
            int enemy = 1 - playerSide;

            // Trench infantry: every 20 m along each dug segment, middle sixth only.
            foreach (var segment in TrenchSegments())
            {
                for (float x = segment.X0 + 10f; x < segment.X1; x += spacing)
                {
                    if (!InMiddleSixth(x))
                        continue;
                    occupied.Add(((int)x / spacing, (int)TrenchSitZ(segment.Z) / spacing));
                    spawn(new Spawn(UnitKind.TrenchInfantry, enemy, x, TrenchSitZ(segment.Z), yawSouth, 0f));
                }
            }

            // Sovereigns first so the random placements below avoid their cells.
            // Everything holds the central third of the map.
            PlaceSovereigns();
            Place(UnitKind.Infantry, NorthInfantry, 3350, 6650, 100, 4900, 0f, false);
            Place(UnitKind.BigBrother, BigBrothers, 3350, 6650, 100, 4900, 0f, true);
            Place(UnitKind.Buggy, Buggies, 3350, 6650, 100, 4900, 0f, true);
            Place(UnitKind.IronCurtain, IronCurtains, 3350, 6650, 100, 4900, 0f, true);
            Place(UnitKind.Mortar, Mortars, 3350, 6650, 300, 2400, MortarCeilingZ, true);

            void Place(UnitKind kind, int count, int xMin, int xMax, int zMin, int zMax, float ceiling, bool avoidTrenches)
            {
                for (int i = 0; i < count; i++)
                {
                    int x, z;
                    int guard = 0;
                    do
                    {
                        x = random.Next(xMin / spacing, xMax / spacing);
                        z = random.Next(zMin / spacing, zMax / spacing);
                        guard++;
                        if (guard > 1000)
                            throw new InvalidOperationException("Crucible assault placement ran out of room.");
                    } while (!occupied.Add((x, z)) || InCutout(x * spacing, z * spacing) ||
                        (avoidTrenches && NearTrench(x * spacing + spacing / 2f, z * spacing + spacing / 2f)));
                    spawn(new Spawn(kind, enemy, x * spacing + spacing / 2f, z * spacing + spacing / 2f, yawSouth, ceiling));
                }
            }

            void PlaceSovereigns()
            {
                for (int i = 0; i < Sovereigns; i++)
                {
                    // Spread along the north rim top (r = 4920 m from the map
                    // center) across the central third.
                    float x = 3400f + i * (3200f / (Sovereigns - 1));
                    double dx = x - MapSize / 2f;
                    float z = MapSize / 2f - (float)Math.Sqrt(4920.0 * 4920.0 - dx * dx);
                    occupied.Add(((int)x / spacing, (int)z / spacing));
                    spawn(new Spawn(UnitKind.Sovereign, enemy, x, z, yawSouth, SovereignCeilingZ));
                }
            }
        }

        static bool InCutout(float x, float z)
        {
            // Corner cutout squares sit 100 m off the edges and reach 2000 m
            // into the map; keep a 50 m margin around each.
            bool west = x < 2150f, east = x > 7850f;
            bool north = z < 2150f, south = z > 7850f;
            return (west || east) && (north || south);
        }

        static bool NearTrench(float x, float z)
        {
            foreach (float line in TrenchLines)
            {
                if (Math.Abs(z - TrenchSitZ(line)) < 6f && x >= 0f && x < MapSize)
                    return true;
            }
            return false;
        }
    }
}
