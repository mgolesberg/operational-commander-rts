using System;
using System.Diagnostics;
using OCP;
using Sim.Core;
using Sim.Content;
using Sim.Protocol;

const int count = 200;
const int ticks = 150;
foreach (string scenario in new[] { "open", "blocked" })
{
    var samples = new double[5];
    int shots = 0;
    for (int run = -1; run < samples.Length; run++)
    {
        var field = SimTerrainQueries.FlatHeightfield(2000, 400);
        var sim = new Simulation(3 * count, field.WidthCm, field.HeightCm, 1234,
            new[] { new UnitType(1, 1, 1, 1) }, field);
        sim.InitializeGameplay(new SimTerrainQueries(sim, 2000, 400));
        var slots = new[] { new SlotArgs { damage = 1000, period = 2, maxRange = 120,
            traverseHalfRad = MathF.PI, traverseRadS = 50 } };
        for (int i = 0; i < count; i++)
        {
            float x = 100 + 8 * i;
            sim.SpawnGameplayUnit(new SpawnArgs { x = x, z = 100, radius = .5f,
                topY = 2, hp = 100000000, slots = slots });
            sim.SpawnGameplayUnit(new SpawnArgs { x = x, z = 200, radius = .5f,
                topY = 2, hp = 100000000, side = 1 });
        }
        if (scenario == "blocked")
            sim.RegisterGameplayBuilding(new Occluder(9, new PointCm(0, 14900, 0),
                new PointCm(190000, 15100, 1000), SurfaceFlags.BlocksRays), 100000000, 0, 0);
        for (int t = 0; t < 30; t++) sim.Step(Array.Empty<Command>());
        var start = Stopwatch.GetTimestamp();
        shots = 0;
        for (int t = 0; t < ticks; t++)
        {
            sim.Step(Array.Empty<Command>());
            shots += sim.Gameplay.FiredShots.Count;
        }
        if (run >= 0) samples[run] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / ticks;
    }
    Array.Sort(samples);
    Console.WriteLine($"{scenario}: {samples[2]:F3} ms/tick ({samples[0]:F3}�{samples[^1]:F3}), {shots} launches per {ticks} ticks");
}
