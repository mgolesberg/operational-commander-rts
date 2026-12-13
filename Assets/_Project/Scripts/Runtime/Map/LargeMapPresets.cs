// Large battle maps: The Crucible (10km bowl) and Gettysburg (10km 1863 terrain, shifted window).
// Pure C# (no UnityEngine) so headless harnesses can verify every claim below.
// Gameplay stays full 1m resolution; Unity visuals decimate (MapView.BuildChunkDecimated).
// Coordinate convention: +X east, +Z south, datum at map center.
// Map north as drawn on the 1863 sheets is -Z. See operational-commander-rts/Docs/Maps.md
// for both briefs and the Gettysburg uncertainty list (uncertain areas stay clear flat).
namespace OCP
{
    // These maps paint most of the grid. A dense authoring raster avoids
    // allocating a separate terrain patch for every painted meter.
    public static class LargeMapPresets
    {
        public const int CrucibleSize = 10000;
        public const int GettysburgSize = 10000;
        // 1863-sheet coords of the Gettysburg map corner: the 10km window
        // stays centered on town east-west but shifts south to keep the
        // Round Tops in frame. Town in map coords below.
        const int SheetX0 = 5000;
        const int SheetZ0 = 5900;
        const int Tx = 10000 - SheetX0; // town x (5000, centered)
        const int Tz = 10000 - SheetZ0; // town z (4100, 900m north of center)

        // The Crucible: 10km x 10km close-quarters bowl. Rim rises to ~35m with
        // thick vegetation and rough footing on the steep band; the middle is
        // flat and clear. No roads, no water, nothing impassable: the pain
        // comes from the bowl (short sight lines uphill, exposure downhill),
        // not from the ground itself.
        public static MapData CreateCrucible()
        {
            var map = new MapData(CrucibleSize, CrucibleSize);
            PaintCrucible(map);
            return map;
        }

        static void PaintCrucible(MapData map)
        {
            const float c = CrucibleSize * 0.5f;
            for (var z = 0; z < CrucibleSize; z++)
            {
                for (var x = 0; x < CrucibleSize; x++)
                {
                    var dx = x + 0.5f - c;
                    var dz = z + 0.5f - c;
                    var r = (float)System.Math.Sqrt(dx * dx + dz * dz);
                    var t = Clamp01((r - 3000f) / 2000f);
                    var h = (short)System.Math.Round(35f * t * t * t * (t * (t * 6f - 15f) + 10f));
                    if (r > 3000f)
                    {
                        // Deterministic +/-1m tooth so the rim is not a glass table.
                        uint n = (uint)(x * 374761393 + z * 668265263);
                        n = (n ^ (n >> 13)) * 1274126177u;
                        h = (short)System.Math.Max(0, h + (int)(n % 3u) - 1);
                    }
                    var ground = TerrainType.Even;
                    var veg = VegLevel.None;
                    if (r >= 2800f && r < 3600f)
                        veg = VegLevel.Light;
                    else if (r >= 3600f)
                    {
                        veg = VegLevel.Thick;
                        if (r < 4700f && ((x * 31 + z * 17) & 7) < 5)
                            ground = TerrainType.Rough;
                    }
                    map.SetCell(x, z, ground, h);
                    if (veg != VegLevel.None)
                        map.SetOverlays(x, z, ground == TerrainType.Rough, veg, false);
                }
            }
        }

        // Gettysburg and vicinity as in 1863: 10km x 10km at true scale,
        // town 900m north of map center, terrain only (no troop
        // concentrations). Ridges, named hills, woods, roads, and Rock Creek
        // / Willoughby Run / Stevens Run / Plum Run are approximated from
        // docs-rts/images/Gettysburg Map (ACW35a, 36b, 37a, 37b: same
        // ground, four battle times). Anything outside reliable sheet
        // coverage or otherwise unsure is left as the initial clear flat;
        // each such spot is listed in Docs/Maps.md.
        public static MapData CreateGettysburg()
        {
            var map = new MapData(GettysburgSize, GettysburgSize);
            PaintGettysburg(map);
            return map;
        }

        static void PaintGettysburg(MapData map)
        {
            map.FillRect(0, 0, GettysburgSize - 1, GettysburgSize - 1, TerrainType.Open, 0);

            // High ground: relief meters above town datum, capsule falloff.
            PaintRidge(map, Tx - 850, Tz - 1900, Tx - 1050, Tz + 3600, 300, 14, TerrainType.Even, VegLevel.None); // Seminary Ridge
            PaintRidge(map, Tx - 1400, Tz - 1700, Tx - 1500, Tz + 500, 250, 10, TerrainType.Even, VegLevel.None); // McPherson Ridge
            PaintRidge(map, Tx - 2600, Tz - 2000, Tx - 2700, Tz + 1000, 350, 12, TerrainType.Even, VegLevel.None); // Herr Ridge
            PaintHill(map, Tx - 400, Tz - 2400, 550, 18, TerrainType.Even, VegLevel.None); // Oak Hill
            PaintHill(map, Tx + 1500, Tz - 1500, 300, 8, TerrainType.Even, VegLevel.None); // Barlow's Knoll
            PaintHill(map, Tx + 300, Tz + 900, 400, 16, TerrainType.Even, VegLevel.None); // Cemetery Hill
            PaintRidge(map, Tx + 200, Tz + 1200, Tx - 200, Tz + 3500, 250, 14, TerrainType.Even, VegLevel.None); // Cemetery Ridge
            PaintHill(map, Tx - 100, Tz + 4800, 350, 38, TerrainType.Rough, VegLevel.None); // Little Round Top
            PaintHill(map, Tx - 400, Tz + 5400, 400, 55, TerrainType.Rough, VegLevel.None); // Round Top
            PaintHill(map, Tx - 600, Tz + 4200, 250, 12, TerrainType.Rough, VegLevel.None); // Devil's Den
            PaintHill(map, Tx + 1400, Tz + 1500, 450, 22, TerrainType.Even, VegLevel.None); // Culp's Hill
            PaintHill(map, Tx + 2800, Tz + 500, 600, 18, TerrainType.Even, VegLevel.None); // Benner Hill
            PaintHill(map, Tx + 3500, Tz + 2000, 800, 28, TerrainType.Even, VegLevel.None); // Wolf Hill
            PaintHill(map, Tx - 1000, Tz + 3800, 400, 5, TerrainType.Even, VegLevel.None); // Peach Orchard / Wheatfield rise
            PaintHill(map, Tx + 1200, Tz + 2500, 300, 10, TerrainType.Even, VegLevel.None); // Powers Hill

            // Streams: uniform shallow water (widths approximated, see Maps.md).
            PaintStream(map, Tx + 2200, Tz - 4000, Tx + 2300, Tz - 1000, Tx + 2500, Tz + 2000, Tx + 2300, Tz + 5000, Tx + 2100, Tz + 8000, 5); // Rock Creek
            PaintStream(map, Tx - 2200, Tz - 2500, Tx - 2300, Tz, Tx - 2600, Tz + 2500, 0, 0, 0, 0, 4); // Willoughby Run
            PaintStream(map, Tx - 700, Tz - 1000, Tx - 600, Tz + 1000, Tx - 800, Tz + 3000, 0, 0, 0, 0, 3); // Stevens Run
            PaintStream(map, Tx - 500, Tz + 3500, Tx - 300, Tz + 5000, 0, 0, 0, 0, 0, 0, 3); // Plum Run

            // Roads: 1863 turnpikes and farm roads, ~4m wide. Streams crossed
            // by a road read as fords (road paint runs after water).
            PaintRoad(map, 0, Tz - 800, Tx - 150, Tz - 50); // Chambersburg Pike
            PaintRoad(map, 0, Tz + 800, Tx - 100, Tz + 100); // Hagerstown Rd
            PaintRoad(map, Tx - 50, Tz + 150, Tx - 700, GettysburgSize); // Emmitsburg Rd
            PaintRoad(map, Tx + 100, Tz + 200, Tx + 800, GettysburgSize); // Taneytown Rd
            PaintRoad(map, Tx + 150, Tz + 150, Tx + 2500, Tz + 6000); // Baltimore Pike
            PaintRoad(map, Tx + 2500, Tz + 6000, Tx + 4000, GettysburgSize);
            PaintRoad(map, Tx + 100, Tz - 100, GettysburgSize, Tz - 2000); // Hanover Rd
            PaintRoad(map, Tx + 150, Tz - 200, GettysburgSize, Tz - 4000); // York Pike
            PaintRoad(map, Tx + 50, Tz - 150, Tx + 1000, 0); // Harrisburg Rd
            PaintRoad(map, Tx - 50, Tz - 150, Tx - 1000, 0); // Carlisle Rd
            PaintRoad(map, Tx - 150, Tz - 150, Tx - 3000, 0); // Mummasburg Rd
            PaintRoad(map, Tx + 200, Tz - 200, Tx + 3000, 0); // Heidlersburg Rd
            for (var gx = Tx - 300; gx <= Tx + 300; gx += 100) // town street grid
                PaintRoad(map, gx, Tz - 300, gx, Tz + 300);
            for (var gz = Tz - 300; gz <= Tz + 300; gz += 100)
                PaintRoad(map, Tx - 300, gz, Tx + 300, gz);

            // Woods: 1863 woodlots from the green overprint (orchards read as
            // clear; exact tree lines are approximate, see Maps.md).
            PaintWoods(map, Tx - 1500, Tz - 950, 250, VegLevel.Thick); // McPherson's Woods
            PaintWoods(map, Tx - 1700, Tz - 450, 200, VegLevel.Light); // Herbst wood
            PaintWoods(map, Tx - 900, Tz - 1500, 300, VegLevel.Light); // Seminary Woods north end
            PaintWoods(map, Tx - 1400, Tz + 400, 450, VegLevel.Light); // Pitzer woods
            PaintWoods(map, Tx - 100, Tz + 4800, 400, VegLevel.Thick); // Little Round Top woods
            PaintWoods(map, Tx - 400, Tz + 5400, 450, VegLevel.Thick); // Round Top woods
            PaintWoods(map, Tx + 1400, Tz + 1500, 500, VegLevel.Thick); // Culp's Hill woods
            PaintWoods(map, Tx + 1800, Tz + 2500, 350, VegLevel.Thick); // Spangler's Spring woods
            PaintWoods(map, Tx + 3500, Tz + 2000, 800, VegLevel.Thick); // Wolf Hill woods
            PaintWoods(map, Tx + 2800, Tz + 500, 600, VegLevel.Light); // Benner Hill woods
            PaintWoods(map, Tx - 500, Tz + 3000, 150, VegLevel.Light); // Trostle woods
        }

        static float Clamp01(float t)
        {
            return t <= 0f ? 0f : t >= 1f ? 1f : t;
        }

        // Capsule with quadratic height falloff; keeps the higher of old/new
        // ground so overlapping ridges combine instead of flattening.
        static void PaintRidge(MapData map, int ax, int az, int bx, int bz,
            int halfWidth, int height, TerrainType ground, VegLevel veg)
        {
            var x0 = System.Math.Max(0, System.Math.Min(ax, bx) - halfWidth);
            var x1 = System.Math.Min(map.Width - 1, System.Math.Max(ax, bx) + halfWidth);
            var z0 = System.Math.Max(0, System.Math.Min(az, bz) - halfWidth);
            var z1 = System.Math.Min(map.Height - 1, System.Math.Max(az, bz) + halfWidth);
            var dx = bx - ax;
            var dz = bz - az;
            var len2 = (float)(dx * dx + dz * dz);
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var t = len2 <= 0f ? 0f : ((x - ax) * dx + (z - az) * dz) / len2;
                    t = t < 0f ? 0f : t > 1f ? 1f : t;
                    var px = ax + dx * t - x;
                    var pz = az + dz * t - z;
                    var d = (float)System.Math.Sqrt(px * px + pz * pz);
                    if (d > halfWidth)
                        continue;
                    var fall = 1f - (d / halfWidth) * (d / halfWidth);
                    var h = (short)System.Math.Round(height * fall);
                    if (h < map.HeightAt(x, z) - 1)
                        continue;
                    map.SetCell(x, z, ground, h);
                    if (veg != VegLevel.None && fall > 0.3f)
                        map.SetOverlays(x, z, ground == TerrainType.Rough, veg, false);
                }
            }
        }

        static void PaintHill(MapData map, int cx, int cz, int radius, int height,
            TerrainType ground, VegLevel veg)
        {
            PaintRidge(map, cx, cz, cx, cz, radius, height, ground, veg);
        }

        // Woods overlay that keeps the existing footing: OverlayCircle would
        // force Even and pave over rocky ground (Little/Round Top).
        static void PaintWoods(MapData map, int cx, int cz, int radius, VegLevel veg)
        {
            for (var z = cz - radius; z <= cz + radius; z++)
            {
                for (var x = cx - radius; x <= cx + radius; x++)
                {
                    var dx = x - cx;
                    var dz = z - cz;
                    if (dx * dx + dz * dz > radius * radius)
                        continue;
                    if (!map.InBounds(x, z))
                        continue;
                    map.SetOverlays(x, z, map.IsRough(x, z), veg, map.HasTracks(x, z));
                }
            }
        }

        // Flat capsule stamp that keeps existing heights (fords included).
        static void StampLine(MapData map, int ax, int az, int bx, int bz, int halfWidth, TerrainType ground)
        {
            var x0 = System.Math.Max(0, System.Math.Min(ax, bx) - halfWidth);
            var x1 = System.Math.Min(map.Width - 1, System.Math.Max(ax, bx) + halfWidth);
            var z0 = System.Math.Max(0, System.Math.Min(az, bz) - halfWidth);
            var z1 = System.Math.Min(map.Height - 1, System.Math.Max(az, bz) + halfWidth);
            var dx = bx - ax;
            var dz = bz - az;
            var len2 = (float)(dx * dx + dz * dz);
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var t = len2 <= 0f ? 0f : ((x - ax) * dx + (z - az) * dz) / len2;
                    t = t < 0f ? 0f : t > 1f ? 1f : t;
                    var px = ax + dx * t - x;
                    var pz = az + dz * t - z;
                    if (px * px + pz * pz > halfWidth * halfWidth)
                        continue;
                    map.SetCell(x, z, ground, map.HeightAt(x, z));
                }
            }
        }

        static void PaintRoad(MapData map, int ax, int az, int bx, int bz)
        {
            StampLine(map, ax, az, bx, bz, 2, TerrainType.Road);
        }

        static void PaintStream(MapData map, int ax, int az, int bx, int bz,
            int cx, int cz, int dx, int dz, int ex, int ez, int halfWidth)
        {
            StampLine(map, ax, az, bx, bz, halfWidth, TerrainType.Water1m);
            if (cx != 0 || cz != 0)
                StampLine(map, bx, bz, cx, cz, halfWidth, TerrainType.Water1m);
            if (dx != 0 || dz != 0)
                StampLine(map, cx, cz, dx, dz, halfWidth, TerrainType.Water1m);
            if (ex != 0 || ez != 0)
                StampLine(map, dx, dz, ex, ez, halfWidth, TerrainType.Water1m);
        }
    }
}
