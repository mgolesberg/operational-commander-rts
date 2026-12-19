using System;
using System.IO;
using System.IO.Compression;
using OCP;

internal static class LargeMapEditorChecks
{
    static readonly string[] Names = { "Crucible", "Gettysburg" };
    const int Cells = 2000;

    public static void Export()
    {
        string folder = Path.Combine("Tools", "MapEditor", "presets");
        Directory.CreateDirectory(folder);
        foreach (var name in Names)
        {
            var map = name == "Crucible" ? LargeMapPresets.CreateCrucible() : LargeMapPresets.CreateGettysburg();
            using var file = File.Create(Path.Combine(folder, name + ".rgb.gz"));
            using var zip = new GZipStream(file, CompressionLevel.Optimal);
            byte[] row = new byte[Cells * 3];
            for (int z = 0; z < Cells; z++)
            {
                for (int x = 0; x < Cells; x++)
                {
                    int mx = x * AuthoredMap.CellMeters, mz = z * AuthoredMap.CellMeters;
                    row[3*x] = (byte)map.TerrainAt(mx, mz);
                    row[3*x + 1] = (byte)map.VegAt(mx, mz);
                    row[3*x + 2] = checked((byte)map.HeightAt(mx, mz));
                }
                zip.Write(row);
            }
            Console.WriteLine("Exported " + name);
        }
    }

    public static void Run()
    {
        foreach (string name in Names)
        {
            string path = Path.Combine("Assets", "_Project", "Data", "Maps", "Resources", "OcpMaps", name + ".txt");
            if (AuthoredMap.Parse(File.ReadAllText(path)).Preset != name) throw new Exception("Wrong scenario asset.");
            var doc = AuthoredMap.Parse($"OCPMAP 2 {name}\nground 0 0 1 1 Road\nground 1 0 1 1 Rough\ncover 1 0 1 1 Thick\n" +
                "elevation 0 0 2 1 -5\nrelief 1 0 1 0 2\nrelief 2 2 1999 1999 4\nresource 1999 1999 1999 1999 Ore");
            var world = LargeMapPresets.BuildAuthored(doc, 1234, 2, out var paint);
            if (paint.Width != 10000 || paint.Height != 10000 || paint.TerrainAt(4, 4) != TerrainType.Road ||
                paint.TerrainAt(5, 1) != TerrainType.Rough || paint.VegAt(9, 9) != VegLevel.Thick ||
                paint.HeightAt(0, 0) != -5 || world.GetSurface(700, 200).ElevationCm != -300 ||
                world.GetSurface(500000, 500000).ElevationCm != paint.HeightAt(5000, 5000) * 100 + 400 ||
                doc.ResourceAt(1999,1999) != "Ore" || doc.ResourceAt(1998,1999) != null)
                throw new Exception("Edited preset failed: " + name);
            if (name == "Crucible" && (paint.HeightAt(5000,5000) != 0 || paint.HeightAt(9999,9999) < 149 || paint.HeightAt(9999,9999) > 151) ||
                name == "Gettysburg" && (paint.HeightAt(4600,9500) != 55 || paint.TerrainAt(5001,4101) != TerrainType.Road))
                throw new Exception("Original terrain lost: " + name);
            if (name == "Crucible")
                CheckCrucibleShape(paint);
        }
        Console.WriteLine("Both 10 km editor maps passed.");
    }

    // Rim profile, soft-dry base, and scattered veg/rough cover on the edited
    // Crucible paint. Samples stride 10m and skip the test-doc stroke corner
    // (meters x < 32, z < 16), which the edit fixture repaints hard dry.
    static void CheckCrucibleShape(MapData paint)
    {
        Require(paint.HeightAt(5000, 5) >= 149 && paint.HeightAt(5000, 5) <= 151, "rim ring at 150m");
        int mid = paint.HeightAt(5000, 350);
        Require(mid >= 73 && mid <= 77, "mid-slope near 75m");
        Require(paint.HeightAt(5000, 550) >= 0 && paint.HeightAt(5000, 550) <= 3, "slope foot near 1m");
        // Circular rim holds along the flanks where the old edge ring had declined.
        Require(paint.HeightAt(2150, 500) >= 149 && paint.HeightAt(2150, 500) <= 151, "circular rim flank");
        // Cutout sits 100m off the edges: rim survives behind it.
        Require(paint.HeightAt(10, 500) >= 149 && paint.HeightAt(10, 500) <= 151, "rim behind cutout");
        Require(paint.HeightAt(9990, 500) >= 149 && paint.HeightAt(9990, 500) <= 151, "rim behind far cutout");
        // Rounded outer corner: the sharp corner stays rim, inside is floor.
        Require(paint.HeightAt(100, 100) >= 149 && paint.HeightAt(100, 100) <= 151, "rounded corner spares rim");
        Require(paint.HeightAt(200, 200) == 0, "rounded corner interior is floor");
        // Corner cutout: floor at 0m, abrupt wall, impassable lip below the rim.
        Require(paint.HeightAt(500, 500) == 0, "corner cutout floor");
        Require(paint.HeightAt(9500, 500) == 0, "far corner cutout floor");
        Require(paint.HeightAt(2099, 500) == 0, "cutout edge at floor");
        Require(paint.HeightAt(2102, 500) >= 149 && paint.HeightAt(2102, 500) <= 151, "cliff top at rim");
        Require(paint.TerrainAt(2100, 500) == TerrainType.Impassable, "lip blocks movement");
        Require(paint.HeightAt(2100, 500) >= 147 && paint.HeightAt(2100, 500) <= 149, "lip sits below the rim");
        Require(paint.TerrainAt(2101, 500) == TerrainType.Impassable, "lip band is two wide");
        Require(paint.TerrainAt(500, 2101) == TerrainType.Impassable, "lip blocks the other side");
        Require(paint.HeightAt(500, 2101) >= 147 && paint.HeightAt(500, 2101) <= 149, "side lip height");
        Require(paint.TerrainAt(7899, 500) == TerrainType.Impassable, "far corner lip blocks");
        Require(paint.HeightAt(7899, 500) >= 147 && paint.HeightAt(7899, 500) <= 149, "far corner lip height");
        Require(!paint.IsPassable(2101, 500), "lip cell impassable");
        Require(!paint.CanTraverse(2110, 500, 2090, 500), "no path down the cliff");
        Require(paint.CanTraverse(2110, 500, 2110, 600), "rim beside the lip stays open");
        // Low walls get a graded ramp instead of a cliff: walkable shoulder.
        Require(paint.TerrainAt(2105, 1500) != TerrainType.Impassable, "ramp stays walkable");
        Require(paint.HeightAt(2105, 1500) >= 8 && paint.HeightAt(2105, 1500) <= 11, "ramp grades the wall");
        Require(paint.CanTraverse(2115, 1500, 2095, 1500), "ramp connects slope to floor");
        // Above the ramp line the wall turns back into an impassable cliff.
        Require(paint.TerrainAt(2100, 1400) == TerrainType.Impassable, "high wall stays cliff");
        // The cutout opens into the flat: no lip there, and the passage is open.
        Require(paint.TerrainAt(2050, 1950) != TerrainType.Impassable, "opening has no lip");
        Require(paint.CanTraverse(2060, 1950, 2040, 1950), "cutout opens to the flat");
        int light = 0, thick = 0, rough = 0, overlap = 0, bad = 0, wet = 0, notSoftDry = 0, lip = 0, samples = 0;
        int rimSamples = 0, rimLight = 0, rimThick = 0, rimRough = 0, rimNotLight = 0;
        int slopeSamples = 0, slopeVeg = 0;
        int maxBowlH = int.MinValue, minBowlH = int.MaxValue;
        for (int z = 0; z < 10000; z += 10)
        for (int x = 0; x < 10000; x += 10)
        {
            if (x < 32 && z < 16)
                continue;
            samples++;
            var rdx = x - 5000;
            var rdz = z - 5000;
            if (rdx * rdx + rdz * rdz < 4300 * 4300)
            {
                int h = paint.HeightAt(x, z);
                if (h > maxBowlH) maxBowlH = h;
                if (h < minBowlH) minBowlH = h;
            }
            var ground = paint.TerrainAt(x, z);
            var veg = paint.VegAt(x, z);
            if (ground == TerrainType.Impassable)
            {
                lip++;
                // Cliff lips only ring high walls now (2m below ground above 40m).
                if (paint.HeightAt(x, z) < 38 || paint.HeightAt(x, z) > 150)
                    throw new Exception("Crucible shape check failed: lip height");
                continue;
            }
            if (ground == TerrainType.Road ||
                ground == TerrainType.Water1m || ground == TerrainType.WaterDeep)
                bad++;
            if (veg == VegLevel.Light)
                light++;
            else if (veg == VegLevel.Thick)
                thick++;
            bool isRough = paint.IsRough(x, z);
            if (isRough)
                rough++;
            if (isRough && veg != VegLevel.None)
                overlap++;
            // Rim top (r >= 4900): every passable cell outside the corner
            // cutout squares and their ramp/lip bands reads light veg, with
            // rim-confined rough scattered along it. The slope below the rim
            // (4400 <= r < 4900) stays clear of vegetation.
            var rdxRim = x + 0.5 - 5000;
            var rdzRim = z + 0.5 - 5000;
            var r2Rim = rdxRim * rdxRim + rdzRim * rdzRim;
            if (r2Rim >= 4900.0 * 4900.0 && !InCutoutBand(x, z))
            {
                rimSamples++;
                if (veg == VegLevel.Light)
                    rimLight++;
                else
                    rimNotLight++;
                if (veg == VegLevel.Thick)
                    rimThick++;
                if (isRough)
                    rimRough++;
            }
            else if (r2Rim >= 4400.0 * 4400.0 && !InCutoutBand(x, z))
            {
                slopeSamples++;
                if (veg != VegLevel.None)
                    slopeVeg++;
            }
            int condition = paint.SpeedProfileAt(x, z) % 4;
            if (condition % 2 == 1)
                wet++;
            if (condition != 2)
                notSoftDry++;
        }
        Require(maxBowlH >= 10, "bowl hills present");
        Require(minBowlH <= -3, "bowl gullies present");
        Require(samples > 900000, "sample coverage");
        Require(lip > 200, "cliff lip present");
        Require(bad == 0, "no roads or water");
        Require(wet == 0, "nothing wet");
        Require(notSoftDry == 0, "base stays soft dry");
        Require(light > 5000, "light vegetation patches present");
        Require(thick > 5000, "dense vegetation patches present");
        Require(rough > 5000, "rough patches present");
        Require(overlap > 200, "rough overlaps vegetation");
        Require(rimSamples > 100000, "rim sample coverage");
        Require(rimNotLight == 0, "rim all light veg");
        Require(rimThick == 0, "no dense veg on rim");
        Require(rimRough > 2000, "rim rough patches present");
        Require(slopeSamples > 20000, "slope sample coverage");
        Require(slopeVeg == 0, "slope clear of vegetation");
    }

    static bool InCutoutBand(int x, int z)
    {
        // Corner cutout squares plus their 12m ramp and 2m lip bands.
        const int margin = 100 - 16;
        const int end = 100 + 2000 + 16;
        bool inX = (x >= margin && x < end) || (x >= 10000 - end && x < 10000 - margin);
        bool inZ = (z >= margin && z < end) || (z >= 10000 - end && z < 10000 - margin);
        return inX && inZ;
    }

    static void Require(bool passed, string description)
    {
        if (!passed) throw new Exception("Crucible shape check failed: " + description);
    }
}
