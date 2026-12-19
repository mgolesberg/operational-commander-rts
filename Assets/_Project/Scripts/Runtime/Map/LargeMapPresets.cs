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

        // The Crucible: 10km x 10km close-quarters bowl. A circular rim at 150m
        // starts declining 100m in from each wall midpoint and falls over 500m
        // into a flat 0m bowl. Each corner holds a rounded 2000m square cutout
        // at 0m, set 100m off the edges and reaching into the flat, with an
        // abrupt cliff where it meets high ground, ringed there by a 2m
        // impassable lip 2m below the high ground so units can see and shoot
        // over it but cannot path down. Smooth hills (to 20m) and gullies (to
        // 5m deep) scatter across the flat bowl only. Base ground
        // is Even, clear, soft, dry; deterministic light/thick vegetation
        // patches scatter first, then rough patches that may overlap veg, then the rim
        // top is forced to light veg with its own rim-confined rough while the
        // slope below it is cleared of vegetation. No
        // roads, no water: the pain comes from the bowl (short sight lines
        // uphill, exposure downhill), not from the ground itself.
        public static MapData CreateCrucible()
        {
            var map = new MapData(CrucibleSize, CrucibleSize);
            PaintCrucible(map);
            return map;
        }

        public static Sim.Core.Simulation BuildAuthored(AuthoredMap document, uint seed, int capacity, out MapData paint)
        {
            MapData baseline = document.Preset == "Crucible" ? CreateCrucible() :
                document.Preset == "Gettysburg" ? CreateGettysburg() : null;
            return document.Build(seed, out paint, baseline, capacity);
        }

        // Rim profile: circular rim at 150m starting 100m in from each wall
        // midpoint (r=4900m), smootherstep decline over 500m, flat 0m bowl
        // inside r=4400m. r is meters from the map center.
        const float CrucibleRimRadius = CrucibleSize * 0.5f - 100f;
        const int CrucibleSlopeWidth = 500;
        const short CrucibleRimHeight = 150;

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
                    short h;
                    if (r >= CrucibleRimRadius)
                    {
                        h = CrucibleRimHeight;
                    }
                    else if (r >= CrucibleRimRadius - CrucibleSlopeWidth)
                    {
                        var t = Clamp01((CrucibleRimRadius - r) / CrucibleSlopeWidth);
                        var s = t * t * t * (t * (t * 6f - 15f) + 10f);
                        h = (short)System.Math.Round(CrucibleRimHeight * (1f - s));
                    }
                    else
                    {
                        h = 0;
                    }
                    if (r >= CrucibleRimRadius - CrucibleSlopeWidth)
                    {
                        // Deterministic +/-1m tooth so the rim and slope are not a glass table.
                        uint n = (uint)(x * 374761393 + z * 668265263);
                        n = (n ^ (n >> 13)) * 1274126177u;
                        h = (short)System.Math.Max(0, h + (int)(n % 3u) - 1);
                    }
                    // Base: Even, clear, soft, dry everywhere. Patches below add cover and footing.
                    map.SetCell(x, z, TerrainType.Even, h, true, false);
                }
            }
            // Deterministic cover/footing patches (fixed seed, no per-run RNG).
            // Vegetation first so rough patches may overlap it.
            uint rng = 0x1A2B3C4Du;
            ScatterVegPatches(map, ref rng, VegLevel.Light, 250, 40, 140);
            ScatterVegPatches(map, ref rng, VegLevel.Thick, 170, 30, 110);
            ScatterRoughPatches(map, ref rng, 220, 35, 130);
            // Rim top reads light vegetation with rim-confined rough scattered
            // along it (keeping the light veg so the two overlap). The slope
            // below the rim stays clear of vegetation. Cutouts carved below
            // clear both.
            PaintRimLightVeg(map);
            PaintSlopeClearVeg(map);
            // Rim rough uses its own fixed stream so the bowl relief below
            // keeps the same deterministic layout as before the rim work.
            uint rimRng = 0x51AB3F2Du;
            ScatterRimRoughPatches(map, ref rimRng, 80, 35, 130);
            // Bowl relief: smooth hills and gullies confined to the flat so
            // rim, slope, lips, cutouts, and the map center stay as painted.
            // Cutouts are carved after, clearing any relief beneath them.
            ScatterBumps(map, ref rng, 60, 80, 250, 5, 20);
            ScatterBumps(map, ref rng, 80, 40, 150, -5, -2);
            // Ridges: elongated hills (100-700m long) at random angles, under
            // the same 20m cap and bowl confinement as the hills.
            ScatterRidges(map, ref rng, 10, 100, 700, 40, 120, 5, 20);
            // Corner cliff cutouts last so they clear patches beneath them.
            CarveAllCutouts(map);
        }

        static void ScatterRidges(MapData map, ref uint rng, int count, int minLength, int maxLength, int minWidth, int maxWidth, int minPeak, int maxPeak)
        {
            var placed = 0;
            for (var attempt = 0; attempt < count * 100 && placed < count; attempt++)
            {
                var cx = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                var cz = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                var length = minLength + (int)(NextCrucibleRandom(ref rng) % (uint)(maxLength - minLength + 1));
                var width = minWidth + (int)(NextCrucibleRandom(ref rng) % (uint)(maxWidth - minWidth + 1));
                var peak = minPeak + (int)(NextCrucibleRandom(ref rng) % (uint)(maxPeak - minPeak + 1));
                var angle = System.Math.PI * (NextCrucibleRandom(ref rng) % 180u) / 180.0;
                var halfLen = length / 2;
                if (!BowlSpotFree(cx, cz, halfLen))
                    continue;
                ApplyRidge(map, cx, cz, halfLen, width / 2, peak, angle);
                placed++;
            }
        }

        // Elliptical cosine ridge along angle, fading to zero at the rim.
        static void ApplyRidge(MapData map, int cx, int cz, int halfLen, int halfWid, int peak, double angle)
        {
            var cos = System.Math.Cos(angle);
            var sin = System.Math.Sin(angle);
            for (var z = cz - halfLen; z <= cz + halfLen; z++)
            {
                for (var x = cx - halfLen; x <= cx + halfLen; x++)
                {
                    var dx = x - cx;
                    var dz = z - cz;
                    var lx = (dx * cos + dz * sin) / halfLen;
                    var lz = (-dx * sin + dz * cos) / halfWid;
                    var q = lx * lx + lz * lz;
                    if (q > 1.0)
                        continue;
                    var f = 0.5 * (1.0 + System.Math.Cos(System.Math.PI * System.Math.Sqrt(q)));
                    map.AddHeight(x, z, (short)System.Math.Round(peak * f));
                }
            }
        }

        static void ScatterBumps(MapData map, ref uint rng, int count, int minRadius, int maxRadius, int minPeak, int maxPeak)
        {
            var placed = 0;
            for (var attempt = 0; attempt < count * 100 && placed < count; attempt++)
            {
                var cx = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                var cz = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                var radius = minRadius + (int)(NextCrucibleRandom(ref rng) % (uint)(maxRadius - minRadius + 1));
                var peak = minPeak + (int)(NextCrucibleRandom(ref rng) % (uint)(maxPeak - minPeak + 1));
                if (!BowlSpotFree(cx, cz, radius))
                    continue;
                ApplyBump(map, cx, cz, radius, peak);
                placed++;
            }
        }

        // A relief patch must sit fully inside the flat bowl (rim, slope, and
        // lips untouched), clear of the map center gate sample, and clear of
        // every corner cutout square.
        static bool BowlSpotFree(int cx, int cz, int radius)
        {
            const float c = CrucibleSize * 0.5f;
            var dx = cx + 0.5f - c;
            var dz = cz + 0.5f - c;
            if ((float)System.Math.Sqrt(dx * dx + dz * dz) + radius >= 4400f)
                return false;
            var ox = cx - 5000;
            var oz = cz - 5000;
            if (ox * ox + oz * oz < (radius + 5) * (radius + 5))
                return false;
            int[] lo = { CrucibleCutoutMargin, CrucibleSize - CrucibleCutoutMargin - CrucibleCutout };
            foreach (var x0 in lo)
            {
                foreach (var z0 in lo)
                {
                    var nx = cx < x0 ? x0 - cx : cx >= x0 + CrucibleCutout ? cx - (x0 + CrucibleCutout - 1) : 0;
                    var nz = cz < z0 ? z0 - cz : cz >= z0 + CrucibleCutout ? cz - (z0 + CrucibleCutout - 1) : 0;
                    if (nx * nx + nz * nz < (radius + 1) * (radius + 1))
                        return false;
                }
            }
            return true;
        }

        // Cosine bump (peak > 0) or dip (peak < 0), fading to zero at the edge.
        static void ApplyBump(MapData map, int cx, int cz, int radius, int peak)
        {
            for (var z = cz - radius; z <= cz + radius; z++)
            {
                for (var x = cx - radius; x <= cx + radius; x++)
                {
                    var dx = x - cx;
                    var dz = z - cz;
                    var d2 = dx * dx + dz * dz;
                    if (d2 > radius * radius)
                        continue;
                    var f = 0.5 * (1.0 + System.Math.Cos(System.Math.PI * System.Math.Sqrt(d2) / radius));
                    map.AddHeight(x, z, (short)System.Math.Round(peak * f));
                }
            }
        }

        // Each cutout square sits 100m off the map edges so a rim strip stays
        // behind it.
        const int CrucibleCutoutMargin = 100;
        static void CarveAllCutouts(MapData map)
        {
            CarveCornerCutout(map, CrucibleCutoutMargin, CrucibleCutoutMargin);
            CarveCornerCutout(map, CrucibleSize - CrucibleCutoutMargin - CrucibleCutout, CrucibleCutoutMargin);
            CarveCornerCutout(map, CrucibleCutoutMargin, CrucibleSize - CrucibleCutoutMargin - CrucibleCutout);
            CarveCornerCutout(map, CrucibleSize - CrucibleCutoutMargin - CrucibleCutout,
                CrucibleSize - CrucibleCutoutMargin - CrucibleCutout);
        }

        // Corner cutout: a rounded square at 0m reaching into the flat bowl so
        // each corner opens to the flat. Low walls (neighboring ground at or
        // below 40m) get a 12m graded ramp so units can walk between the slope
        // and the cutout floor; higher walls get the abrupt cliff with a 2m
        // impassable lip 2m below the high ground, which blocks movement but
        // sits low enough to see and shoot over. Where the cutout meets the
        // flat there is no lip. The 40m line is judgement: below it a short
        // shoulder still reads as a climbable bank.
        const int CrucibleCutout = 2000;
        const int CrucibleCutoutRadius = 200;
        const int CrucibleLipWidth = 2;
        const int CrucibleRampWidth = 12;
        const int CrucibleRampMax = 40;

        static void CarveCornerCutout(MapData map, int x0, int z0)
        {
            const float half = CrucibleCutout * 0.5f;
            var cx = x0 + half;
            var cz = z0 + half;
            var inner = half - CrucibleCutoutRadius;
            for (var z = z0 - CrucibleRampWidth - 1; z < z0 + CrucibleCutout + CrucibleRampWidth + 1; z++)
            {
                for (var x = x0 - CrucibleRampWidth - 1; x < x0 + CrucibleCutout + CrucibleRampWidth + 1; x++)
                {
                    // Signed distance to the rounded square: negative inside.
                    var qx = System.Math.Abs(x + 0.5f - cx) - inner;
                    var qz = System.Math.Abs(z + 0.5f - cz) - inner;
                    var ox = System.Math.Max(qx, 0f);
                    var oz = System.Math.Max(qz, 0f);
                    var d = (float)System.Math.Sqrt(ox * ox + oz * oz)
                        + System.Math.Min(System.Math.Max(qx, qz), 0f)
                        - CrucibleCutoutRadius;
                    if (d <= 0f)
                        map.SetCell(x, z, TerrainType.Even, 0, true, false);
                    else if (d <= CrucibleRampWidth)
                        PaintBoundary(map, x, z, d);
                }
            }
        }

        static void PaintBoundary(MapData map, int x, int z, float d)
        {
            if (!map.InBounds(x, z) || map.TerrainAt(x, z) == TerrainType.Impassable)
                return;
            var baseH = map.HeightAt(x, z);
            if (baseH < 10)
                return;
            if (baseH <= CrucibleRampMax)
                map.SetCell(x, z, TerrainType.Even, (short)System.Math.Round(baseH * d / CrucibleRampWidth), true, false);
            else if (d <= CrucibleLipWidth)
                map.SetCell(x, z, TerrainType.Impassable, (short)(baseH - 2));
        }

        static uint NextCrucibleRandom(ref uint state)
        {
            state = state * 1664525u + 1013904223u;
            return state;
        }

        static void ScatterVegPatches(MapData map, ref uint rng, VegLevel veg, int count, int minRadius, int maxRadius)
        {
            for (var i = 0; i < count; i++)
            {
                var cx = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                var cz = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                var radius = minRadius + (int)(NextCrucibleRandom(ref rng) % (uint)(maxRadius - minRadius + 1));
                map.OverlayCircle(cx, cz, radius, false, veg);
            }
        }

        static void ScatterRoughPatches(MapData map, ref uint rng, int count, int minRadius, int maxRadius)
        {
            for (var i = 0; i < count; i++)
            {
                var cx = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                var cz = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                var radius = minRadius + (int)(NextCrucibleRandom(ref rng) % (uint)(maxRadius - minRadius + 1));
                var r2 = radius * radius;
                for (var z = cz - radius; z <= cz + radius; z++)
                {
                    for (var x = cx - radius; x <= cx + radius; x++)
                    {
                        var dx = x - cx;
                        var dz = z - cz;
                        if (dx * dx + dz * dz > r2)
                            continue;
                        if (!map.InBounds(x, z))
                            continue;
                        // Keep whatever vegetation the veg pass painted here.
                        map.SetOverlays(x, z, true, map.VegAt(x, z), map.HasTracks(x, z));
                    }
                }
            }
        }

        static bool OnRimTop(int x, int z)
        {
            const float c = CrucibleSize * 0.5f;
            var dx = x + 0.5f - c;
            var dz = z + 0.5f - c;
            return dx * dx + dz * dz >= CrucibleRimRadius * CrucibleRimRadius;
        }

        static bool OnRimSlope(int x, int z)
        {
            const float c = CrucibleSize * 0.5f;
            var dx = x + 0.5f - c;
            var dz = z + 0.5f - c;
            var inner = CrucibleRimRadius - CrucibleSlopeWidth;
            var d2 = dx * dx + dz * dz;
            return d2 >= inner * inner && d2 < CrucibleRimRadius * CrucibleRimRadius;
        }

        static void PaintRimLightVeg(MapData map)
        {
            for (var z = 0; z < CrucibleSize; z++)
            {
                for (var x = 0; x < CrucibleSize; x++)
                {
                    if (!OnRimTop(x, z))
                        continue;
                    var ground = map.TerrainAt(x, z);
                    if (ground != TerrainType.Even && ground != TerrainType.Rough)
                        continue;
                    // Force light veg, keeping any rough footing underneath.
                    map.SetOverlays(x, z, map.IsRough(x, z), VegLevel.Light, map.HasTracks(x, z));
                }
            }
        }

        static void PaintSlopeClearVeg(MapData map)
        {
            for (var z = 0; z < CrucibleSize; z++)
            {
                for (var x = 0; x < CrucibleSize; x++)
                {
                    if (!OnRimSlope(x, z))
                        continue;
                    var ground = map.TerrainAt(x, z);
                    if (ground != TerrainType.Even && ground != TerrainType.Rough)
                        continue;
                    // Clear vegetation, keeping any rough footing underneath.
                    map.SetOverlays(x, z, map.IsRough(x, z), VegLevel.None, map.HasTracks(x, z));
                }
            }
        }

        static void ScatterRimRoughPatches(MapData map, ref uint rng, int count, int minRadius, int maxRadius)
        {
            var placed = 0;
            for (var attempt = 0; attempt < count * 100 && placed < count; attempt++)
            {
                var cx = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                var cz = (int)(NextCrucibleRandom(ref rng) % (uint)CrucibleSize);
                if (!OnRimTop(cx, cz))
                    continue;
                var radius = minRadius + (int)(NextCrucibleRandom(ref rng) % (uint)(maxRadius - minRadius + 1));
                var r2 = radius * radius;
                for (var z = cz - radius; z <= cz + radius; z++)
                {
                    for (var x = cx - radius; x <= cx + radius; x++)
                    {
                        var dx = x - cx;
                        var dz = z - cz;
                        if (dx * dx + dz * dz > r2)
                            continue;
                        if (!map.InBounds(x, z))
                            continue;
                        // Keep the rim's light veg; only add rough footing.
                        map.SetOverlays(x, z, true, map.VegAt(x, z), map.HasTracks(x, z));
                    }
                }
                placed++;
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
