using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OCP;
using Sim.Core;
using Sim.Protocol;

internal static class ArtilleryBurstChecks
{
    const uint Seed = 1234;
    const int Ammo = 200;
    static readonly Command[] NoCommands = Array.Empty<Command>();

    internal static void Run()
    {
        Cadence("Mortar60mmGround", 30, 20);
        Cadence("Mortar81mmGround", 30, 15);
        Cadence("Mortar120mmGround", 16, 4);
        Cadence("Shell105mmGround", 10, 3);
        Cadence("Shell155mmGround", 6, 2);
        AutocastAndReplay();
        MountStatus();
        Console.WriteLine("Artillery Burst checks passed at seed 1234. Cadence, odd-RPM cap, authority, autocast, cooldown and replay.");
    }

    static int Mount(GameplaySim sim, int x, IndirectWeaponSettings settings)
    {
        int id = sim.Spawn(new SpawnArgs { x = x, z = 30, hp = 100000, radius = .5f, topY = 2f,
            locomotion = LocomotionClass.Track, indirectRange = settings.RangeMm / 1000f });
        settings.LethalUm = 1000000;
        settings.CasualtyUm = 2000000;
        sim.world.InstallIndirectWeapon(id, 0, settings, Ammo);
        return id;
    }

    static Command Ability(int id, CommandKind kind, uint sequence = 0, int value = 0, byte player = 0) =>
        new Command(player, sequence, kind, (uint)id, x: value);

    static Command Order(int id, UnitOrder order, uint sequence = 0, int x = 40, int z = 80) =>
        new Command(0, sequence, CommandKind.GameplayOrder, (uint)id, x * 100, z * 100, type: (ushort)order);

    static void RequireStatus(IGameplayOrderView view, int id, int slot, int rounds, int capacity, long? wait)
    {
        Require(view.TryGetPropelledWeaponStatus(id, slot, out int actualRounds, out int actualCapacity,
            out long? actualWait) && (actualRounds, actualCapacity, actualWait) == (rounds, capacity, wait),
            $"slot {slot + 1} shows {rounds}/{capacity} rounds and {wait} ms to ready");
    }

    static void MountStatus()
    {
        var sim = GameplaySim.Flat(250, 250, Seed, 1);
        int gun = Mount(sim, 30, new IndirectWeaponSettings
        {
            RangeMm = 100000, BurstMs = 2000, SustainedMs = 4000, BurstRoundLimit = 1
        });
        Require(!sim.View.TryGetPropelledWeaponStatus(gun, 1, out _, out _, out _), "empty slot has no status");
        sim.world.InstallIndirectWeapon(gun, 1, new IndirectWeaponSettings
        {
            RangeMm = 100000, ReloadMs = 450, LethalUm = 1000000, CasualtyUm = 2000000
        }, 2);
        RequireStatus(sim.View, gun, 0, Ammo, Ammo, 0);
        RequireStatus(sim.View, gun, 1, 2, 2, 0);
        sim.world.Step(new[] { Order(gun, UnitOrder.AttackGround) });
        RequireStatus(sim.View, gun, 0, Ammo - 1, Ammo, 30000);
        RequireStatus(sim.View, gun, 1, 1, 2, 450);
        sim.world.Step(new[] { Order(gun, UnitOrder.HoldFire) });
        sim.Step(4);
        RequireStatus(sim.View, gun, 0, Ammo - 1, Ammo, 29500);
        RequireStatus(sim.View, gun, 1, 1, 2, 0);
        sim.world.Step(new[] { Order(gun, UnitOrder.AttackGround) });
        RequireStatus(sim.View, gun, 1, 0, 2, null);
        Console.WriteLine("  weapon status: independent ammo and countdowns, Burst cap, Hold Fire and depletion.");
    }

    static AbilityState State(Simulation world, int id)
    {
        Require(world.Gameplay.TryGetArtilleryBurst(id, out var state), "mounted tube supports Burst");
        return state;
    }

    static void Cadence(string asset, int maximum, int sustained)
    {
        var fields = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Artillery", asset + ".asset"));
        double Stat(string name)
        {
            string prefix = "  " + name + ": ";
            string field = fields.Single(line => line.StartsWith(prefix, StringComparison.Ordinal));
            return double.Parse(field.Substring(prefix.Length), CultureInfo.InvariantCulture);
        }

        var settings = new IndirectWeaponSettings { RangeMm = 100000, SustainedMs = (long)Math.Round(Stat("sustainedSecondsPerShot") * 1000),
            BurstMs = (long)Math.Round(Stat("burstSecondsPerShot") * 1000), BurstRoundLimit = (int)Stat("burstRoundLimit") };
        Require(settings.SustainedMs == 60000 / sustained && Stat("secondsPerShot") == Stat("sustainedSecondsPerShot") &&
            settings.BurstMs == 60000 / maximum && settings.BurstRoundLimit == maximum / 2, asset + " authored rates");

        var sim = GameplaySim.Flat(250, 250, Seed, 2);
        int bursting = Mount(sim, 30, settings), control = Mount(sim, 50, settings);
        foreach (var result in sim.world.Step(new[]
        {
            Ability(bursting, CommandKind.SetArtilleryBurstAutocast),
            Ability(control, CommandKind.SetArtilleryBurstAutocast, 1),
            Ability(bursting, CommandKind.ArtilleryBurst, 2),
            Order(bursting, UnitOrder.AttackGround, 3), Order(control, UnitOrder.AttackGround, 4)
        })) Require(result == CommandResult.Accepted, "manual activation and both Attack Ground orders");
        Require(State(sim.world, bursting).ActiveSeconds == 30f && State(sim.world, bursting).CooldownSeconds == 300f,
            "exact active time and cooldown at activation");
        RequireStatus(sim.View, bursting, 0, Ammo - 1, Ammo, settings.BurstMs);
        RequireStatus(sim.View, control, 0, Ammo - 1, Ammo, settings.SustainedMs);

        var burstShots = new List<long>();
        var controlShots = new List<long>();
        for (int tick = 1; tick <= 700; tick++)
        {
            foreach (var shot in sim.world.IndirectLaunches)
                (shot.Origin.X == 30000 ? burstShots : controlShots).Add(shot.FiredAtMs);
            if (tick == 300) Require(State(sim.world, bursting).ActiveSeconds == .1f, "active on final tick");
            if (tick == 301) Require(State(sim.world, bursting).ActiveSeconds == 0f, "expired at exactly 30 seconds");
            if (tick < 700) sim.Step();
        }
        int activeShots = burstShots.Count(t => t < 30100);
        Require(activeShots == maximum / 2 && burstShots[0] == 100 && controlShots[0] == 100 &&
            burstShots.Count > activeShots, asset + " rounds in the 30-second window and sustained continuation");
        for (int i = 1; i < burstShots.Count; i++)
        {
            if (i < activeShots)
            {
                long lag = burstShots[i] - burstShots[0] - i * settings.BurstMs;
                Require(lag >= 0 && lag < 100, asset + " Burst launch within one tick of scheduled cadence");
            }
            else Require(burstShots[i] - burstShots[i - 1] == settings.SustainedMs, asset + " sustained launch spacing after Burst");
        }
        for (int i = 1; i < controlShots.Count; i++)
            Require(controlShots[i] - controlShots[i - 1] == settings.SustainedMs, asset + " normal launch spacing");
        Require(sim.world.IndirectAmmo(bursting, 0) == Ammo - burstShots.Count &&
            sim.world.IndirectAmmo(control, 0) == Ammo - controlShots.Count, "one round spent per launch");
        Console.WriteLine($"  {asset}: {activeShots} rounds in Burst, {settings.BurstMs} ms nominal burst spacing, {settings.SustainedMs} ms sustained spacing.");
    }

    static void AutocastAndReplay()
    {
        var sim = GameplaySim.Flat(250, 250, Seed, 3);
        var settings = new IndirectWeaponSettings { RangeMm = 100000, BurstMs = 8571, SustainedMs = 20000, BurstRoundLimit = 3 };
        int gun = Mount(sim, 30, settings);
        int rocket = Mount(sim, 50, new IndirectWeaponSettings { RangeMm = 100000, ReloadMs = 15000 });
        Require(!sim.View.TryGetArtilleryBurst(rocket, out _), "rocket keeps independent reload");
        Require(sim.world.Step(new[] { Order(gun, UnitOrder.HoldFire), Ability(rocket, CommandKind.ArtilleryBurst, 1),
            Ability(gun, CommandKind.SetArtilleryBurstAutocast, 2, 2), Ability(gun, CommandKind.ArtilleryBurst, player: 1) })
            .SequenceEqual(new[] { CommandResult.Accepted, CommandResult.Invalid, CommandResult.Invalid, CommandResult.WrongPlayer }),
            "authority, eligible weapon and toggle argument validation");
        sim.world.Step(new[] { Order(gun, UnitOrder.AttackGround, x: 240, z: 240) });
        Require(State(sim.world, gun).Autocast && State(sim.world, gun).CooldownSeconds == 0f &&
            sim.world.IndirectLaunchCount == 0, "Hold Fire and out-of-range orders do not spend Burst");

        sim.world.Step(new[] { Order(gun, UnitOrder.AttackGround) });
        Require(State(sim.world, gun).ActiveSeconds == 30f && sim.world.IndirectLaunchCount == 1,
            "default autocast activates on the first valid launch");
        sim.world.Step(new[] { Ability(gun, CommandKind.SetArtilleryBurstAutocast) });
        sim.Step(100);
        Require(sim.world.IndirectLaunchCount == 2, "two rounds spent before checkpoint");
        using var bytes = new MemoryStream();
        sim.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
        Require(!State(restored, gun).Autocast && State(restored, gun).ActiveSeconds == State(sim.world, gun).ActiveSeconds,
            "restored Burst timer and toggle");

        while (sim.world.Tick < 3001)
        {
            sim.Step();
            restored.Step(NoCommands);
            if (sim.world.Tick == 302)
                Require(sim.world.IndirectLaunchCount == 3 && restored.IndirectLaunchCount == 3,
                    "odd RPM caps at three rounds despite time for a fourth shot");
        }
        var retry = new[] { Ability(gun, CommandKind.ArtilleryBurst) };
        Require(sim.world.Step(retry)[0] == CommandResult.Invalid && restored.Step(retry)[0] == CommandResult.Invalid,
            "activation rejected one tick before the cooldown ends");
        Require(sim.world.Step(retry)[0] == CommandResult.Accepted && restored.Step(retry)[0] == CommandResult.Accepted &&
            State(sim.world, gun).ActiveSeconds == 30f, "activation accepted exactly five minutes after the first launch");
        Require(sim.world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()), "Burst checkpoint continuation");
    }

    static void Require(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
