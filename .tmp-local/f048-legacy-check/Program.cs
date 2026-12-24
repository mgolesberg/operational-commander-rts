using System;
using System.IO;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

var field = SimTerrainQueries.FlatHeightfield(400, 400);
if (args[0] == "write")
{
    var sim = new Simulation(3, field.WidthCm, field.HeightCm, 1234,
        new[] { new UnitType(1, 1, 1, 1) }, field);
    sim.InitializeGameplay(new SimTerrainQueries(sim, 400, 400));
    var slots = new SlotArgs[3];
    slots[2] = new SlotArgs { damage = 10, period = .1f, maxRange = 120, traverseHalfRad = MathF.PI,
        traverseRadS = 100 };
    sim.SpawnGameplayUnit(new SpawnArgs { x = 100, z = 100, radius = .5f, topY = 2, hp = 10000, slots = slots });
    sim.SpawnGameplayUnit(new SpawnArgs { x = 100, z = 200, radius = .5f, topY = 2, hp = 10000, side = 1 });
    sim.InstallIndirectWeapon(0, 1, new IndirectWeaponSettings { RangeMm = 400000, RapidMs = 1000,
        LaunchSpeedMmPerSecond = 150000, HighArc = true, ExponentQ30 = 1073741824, LethalUm = 1000000,
        CasualtyUm = 2000000, BlastMhp = 1000 }, 2);
    sim.Step(Array.Empty<Command>());
    using var file = File.Create(args[1]);
    sim.WriteCheckpoint(file);
}
else
{
    using var file = File.OpenRead(args[1]);
    var restored = Simulation.ReadCheckpoint(file, field);
    restored.Step(Array.Empty<Command>());
    if (restored.IndirectAmmo(0,1) != 2 || restored.Gameplay.FiredShots.Count != 1 ||
        restored.Gameplay.FiredShots[0].weaponSlot != 2)
        throw new Exception("Legacy slots did not survive");
    Console.WriteLine("Pre-F-048 checkpoint loaded, indirect ammo and third direct slot survived.");
}
