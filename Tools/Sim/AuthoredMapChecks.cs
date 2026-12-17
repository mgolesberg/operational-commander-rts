using System;
using System.IO;
using OCP;
using Sim.Core;

internal static class AuthoredMapChecks
{
    public static void Run(string path)
    {
        var sample = AuthoredMap.Parse(File.ReadAllText(path));
        var world = sample.Build(1234, out var paint);
        var snapshot = new TerrainSnapshots(world, paint.Width, paint.Height, paint);
        var hill = snapshot.Read(7, 2);
        if (snapshot.Width != 15 || snapshot.Height != 10 ||
            hill.Ground != TerrainType.Rough || hill.Vegetation != VegLevel.Light ||
            Math.Abs(hill.Elevation - 2f) > .001f || sample[1, 0].Resource != "Deposit" ||
            Math.Abs(snapshot.Read(2, 7).Elevation + 2.5f) > .001f ||
            snapshot.Read(14, 0).Ground != TerrainType.Road)
            throw new Exception("Authored placement or terrain sample mismatch.");

        const string header = "OCPMAP 1 2 1\n";
        var edge = AuthoredMap.Parse(header + "1 0 WaterDeep Thick -3 2 Edge_2");
        var edgeWorld = edge.Build(1234, out var edgePaint);
        if (edgePaint.IsPassable(9, 4) || edgePaint.VegAt(9, 4) != VegLevel.None ||
            edge[1, 0].Cover != VegLevel.Thick || edge[0, 0].Resource != null ||
            edgeWorld.GetSurface(750, 250).ElevationCm != -100 ||
            edgeWorld.GetSurface(500, 0).ElevationCm != -300)
            throw new Exception("Map edge, independent layers, or patch seam mismatch.");

        foreach (var invalid in new[] { "", "OCPMAP 2 1 1", "OCPMAP 1 201 1",
            header + "2 0 Even None 0 0 -", header + "0 0 Even None 3277 0 -",
            header + "0 0 Even None 0 0 -\n0 0 Even None 0 0 -", header + "0 0 Bog None 0 0 -" })
        {
            try { AuthoredMap.Parse(invalid); }
            catch (FormatException) { continue; }
            throw new Exception("Invalid map accepted: " + invalid);
        }
        Console.WriteLine("Authored map checks passed.");
    }
}
