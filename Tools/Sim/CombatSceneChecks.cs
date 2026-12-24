using System;
using System.IO;
using System.Globalization;
using System.Linq;
using OCP;
using Sim.Core;
using Sim.Protocol;

internal static class CombatSceneChecks
{
    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("Combat scene: " + detail);
    }

    internal static void Run()
    {
        var sim = GameplaySim.Flat(800, 800, 1234, 64);
        var runner = new MatchRunner(sim.world);
        var plan = new CombatTestPlan(runner);
        // Synthetic durable targets isolate scheduling and checkpoint behavior.
        plan.StartRange(sim.world, (kind, x, z) => sim.Spawn(new SpawnArgs
        {
            x = x, z = z, hp = 1000000, radius = .5f, topY = 2, side = 0
        }), index => new IndirectWeaponSettings { LethalUm = 5000000, CasualtyUm = 15000000, BlastMhp = 16000 });
        for (int site = 0; site < 4; site++)
        for (int point = 0; point < 16; point++)
        {
            var center = CombatTestPlan.Sites[site];
            Require(runner.Orders.TryGetTrackedUnit(plan.Targets[site, point], out var unit), "missing target");
            double dx = unit.x - center.X, dz = unit.z - center.Z;
            Require(Math.Abs(Math.Sqrt(dx * dx + dz * dz) - CombatTestPlan.Distances[point % 4]) < .01, "distance");
        }
        Simulation restored = null;
        for (int tick = 1; tick <= 260; tick++)
        {
            runner.Advance(.1f);
            restored?.Step(Array.Empty<Command>());
            if (tick == 50)
            {
                using var bytes = new MemoryStream();
                sim.world.WriteCheckpoint(bytes);
                bytes.Position = 0;
                restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
            }
            bool impact = tick == 40 || tick == 110 || tick == 180 || tick == 250;
            Require(sim.world.IndirectImpacts.Count == (impact ? 1 : 0), "impact tick " + tick);
            for (int site = 0; site < 4; site++)
                Require((runner.Orders.HP(plan.Targets[site, 0]) < 1000000) == (tick >= 40 + 70 * site), "isolated site");
        }
        Require(sim.world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()), "scheduled impact replay");

        CheckAmbush("InfAmbushScene", 8, 115555);
        CheckAmbush("InfAmbushScene6", 6, 92115);
        Console.WriteLine("Combat scenes passed, seed 1234. Four scheduled impacts and both ambush volleys.");
    }

    static void CheckAmbush(string sceneName, int count, int expectedLoss)
    {
        // Use the serialized rifle and target stats, independent of the working directory.
        var rifle = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Ambush", "PulseRifle.asset"));
        var infantry = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Ambush", "Grunt.asset"));
        Require(infantry.Contains("  m_Name: Grunt") && infantry.Contains("  unitClass: infantry"), "Grunt name and infantry class");
        var hull = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Ambush", "IronCurtainTank.asset"));
        static float Stat(string[] asset, string key)
        {
            string prefix = key + ": ";
            string field = asset.Select(line => line.Trim()).Single(line => line.StartsWith(prefix, StringComparison.Ordinal));
            return float.Parse(field.Substring(prefix.Length), CultureInfo.InvariantCulture);
        }
        const float rad = MathF.PI / 180;
        var slot = new SlotArgs {
            damage = (int)Stat(rifle, "damagePerHit"), period = Stat(rifle, "secondsPerShot"),
            maxRange = Stat(rifle, "maximumRangeM"), accuracy1m2At500M = Stat(rifle, "accuracy1m2At500M"),
            traverseHalfRad = Stat(infantry, "freeTraverseDeg") * rad / 2,
            traverseRadS = Stat(infantry, "freeTraverseDegS") * rad,
            limitElevation = true, minElevationRad = Stat(infantry, "minElevationDeg") * rad,
            maxElevationRad = Stat(infantry, "maxElevationDeg") * rad,
            elevationRadS = Stat(infantry, "verticalDegS") * rad,
            movingAccuracyReduction = Stat(infantry, "movingAccuracyReduction")
        };
        Require(slot.damage == 29000 && slot.period == 3 && slot.maxRange == 800 &&
            slot.accuracy1m2At500M == .34f, "Pulse Rifle asset drift");
        var sim = GameplaySim.Flat(400, 400, 1234, count + 1);
        var runner = new MatchRunner(sim.world);
        var plan = new CombatTestPlan(runner);
        plan.StartAmbush(sceneName, (tank, x, z, yaw) =>
        {
            if (!tank)
            {
                int dx = x - CombatTestPlan.TriggerX, dz = z - CombatTestPlan.RoadZ;
                Require(dx < 0 && dz < 0 && Math.Abs(Math.Sqrt(dx*dx + dz*dz) - 100) < 1, "infantry offset");
            }
            var unit = tank ? hull : infantry;
            float width = Stat(unit, "widthM"), length = Stat(unit, "lengthM");
            return sim.Spawn(new SpawnArgs
            {
                x = x, z = z, yaw = yaw, side = tank ? 0 : 1,
                hp = (int)Stat(unit, "health"), armorDirect = (int)Stat(unit, "directArmor"),
                armorMin = tank ? BodyArmor.FrontalArmorMin : 0, armorMax = tank ? BodyArmor.FrontalArmorMax : 0,
                radius = Math.Max(width, length) / 2, hitboxWidth = width, hitboxLength = length,
                topY = Stat(unit, "heightM"), locomotion = tank ? LocomotionClass.Track : LocomotionClass.Leg,
                domain = tank ? DirectFireDomain.Vehicle : DirectFireDomain.Infantry,
                topSpeed = Stat(unit, "topSpeedForwardMS"), forwardAcceleration = Stat(unit, "accelerationForwardMS2"),
                braking = Stat(unit, "brakingMS2"), rotRadS = Stat(unit, "rotationDegS") * rad,
                // Isolate the opening volley from return fire.
                slots = tank ? Array.Empty<SlotArgs>() : new[] { slot }
            });
        });
        float prev = 100;
        for (int tick = 1; tick <= 400; tick++)
        {
            runner.Advance(.1f);
            var view = runner.Orders;
            Require(view.TryGetTrackedUnit(plan.Tank, out var tank), "missing tank");
            bool released = prev >= CombatTestPlan.TriggerX;
            Require(plan.Released == released, "trigger");
            Require(view.GetOrder(plan.Tank) == (released ? UnitOrder.Idle : UnitOrder.Move), "tank order");
            for (int id = 0; id <= count; id++)
                if (id != plan.Tank)
                    Require(view.GetOrder(id) == (released ? UnitOrder.Chase : UnitOrder.HoldFire), "infantry order");
            if (released)
            {
                Require(tank.x > prev && view.FiredShots.Count == count, "firing while tank still moving");
                int loss = view.MaxHP(plan.Tank) - view.HP(plan.Tank);
                Require(view.FiredShots.All(shot => shot.damage == slot.damage) && loss == expectedLoss, "seed 1234 rifle volley damage");
                Console.WriteLine($"Ambush tick {tick}: {view.FiredShots.Count} shots at {slot.damage} milli-HP, tank lost {loss} milli-HP.");
                return;
            }
            Require(view.FiredShots.Count == 0 && tank.x >= prev && tank.z == 240 &&
                view.HP(plan.Tank) == view.MaxHP(plan.Tank), "quiet approach");
            prev = tank.x;
        }
        throw new InvalidOperationException("Missing ambush trigger");
    }
}
