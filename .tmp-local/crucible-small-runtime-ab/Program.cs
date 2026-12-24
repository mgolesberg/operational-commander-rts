using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

internal static class RayBench
{
    internal static int Mode;
    internal static bool Counts;
    internal static long Rays, UpperRays, BodyRays, Queries, Cells, Gathered, BodyTests;
    internal static long TerrainTime, BodyTime, UpperBodyRays;

    static readonly string[] Units = { "Grunt", "BigBrother", "PulsarBuggy", "IronCurtainTank",
        "SubOrbitalSPG", "Sovereign", "BattlestarTank" };
    static readonly string Data = "Assets/_Project/Data";
    static readonly Dictionary<string, string> Weapons = new Dictionary<string, string>();
    static readonly Dictionary<string, int> Ids = new Dictionary<string, int>();

    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Mode = Array.IndexOf(new[] { "current", "walk", "shared" }, args[0]);
        if (Mode < 0) throw new ArgumentException("Unknown mode.");
        Counts = args.Contains("counts");
        int length = int.Parse(args[1]);
        int warmup = int.Parse(args[2]);
        const uint seed = 1234;
        foreach (string file in Directory.GetFiles(Path.Combine(Data, "Weapons"), "*.asset", SearchOption.AllDirectories))
        {
            var guid = Field(File.ReadAllText(file + ".meta"), "guid");
            Weapons.Add(guid, File.ReadAllText(file));
        }
        var document = AuthoredMap.Parse(File.ReadAllText(Path.Combine(Data, "Maps/Resources/OcpMaps/Crucible.txt")));
        var world = LargeMapPresets.BuildAuthored(document, seed, CrucibleBattle.SmallCapacity, out var paint);
        world.InitializeGameplay(new SimTerrainQueries(world, CrucibleBattle.Width, CrucibleBattle.Width, paint));

        var configs = Units.Select(name => ReadUnit(name)).ToArray();
        CrucibleBattle.Deploy(seed, 0, (kind, side, x, z) =>
        {
            var unit = configs[(int)kind];
            unit.x = x;
            unit.z = z;
            unit.side = side;
            unit.yaw = MathF.Atan2(CrucibleBattle.Center - x, CrucibleBattle.Center - z);
            world.SpawnGameplayUnit(unit);
        }, divisor: CrucibleBattle.SmallDivisor);
        if (world.Count != 2158) throw new InvalidOperationException("Wrong Crucible Small roster.");

        world.MeasureGameplayTicks = true;
        Console.WriteLine("tick,units,shots,simulation_ms,targeting_ms,unit_actions_ms,rays,upper_rays,body_rays,queries,cells,gathered,body_tests,upper_body_rays,terrain_ms,body_ms");
        long totalShots = 0;
        using var shotBytes = new MemoryStream();
        using var shotWriter = new BinaryWriter(shotBytes);
        for (int tick = 1; tick <= warmup + length; tick++)
        {
            Rays = UpperRays = BodyRays = Queries = Cells = Gathered = BodyTests = 0;
            TerrainTime = BodyTime = UpperBodyRays = 0;
            long start = Stopwatch.GetTimestamp();
            world.Step(Array.Empty<Command>());
            double ms = Milliseconds(Stopwatch.GetTimestamp() - start);
            var timing = world.LastGameplayTickTimings;
            int shots = world.Gameplay.FiredShots.Count;
            totalShots += shots;
            shotWriter.Write(tick);
            shotWriter.Write(shots);
            foreach (var shot in world.Gameplay.FiredShots)
            {
                shotWriter.Write(shot.shooterId);
                shotWriter.Write(shot.weaponSlot);
                shotWriter.Write(shot.weaponId);
                shotWriter.Write(shot.damage);
                shotWriter.Write(shot.ox);
                shotWriter.Write(shot.oy);
                shotWriter.Write(shot.oz);
                shotWriter.Write(shot.dx);
                shotWriter.Write(shot.dy);
                shotWriter.Write(shot.dz);
                shotWriter.Write(shot.dist);
            }
            if (tick > warmup)
                Console.WriteLine($"{tick},{world.Count},{shots},{ms:F6},{Milliseconds(timing.DirectTargeting):F6}," +
                    $"{Milliseconds(timing.UnitActions):F6},{Rays},{UpperRays},{BodyRays},{Queries},{Cells},{Gathered},{BodyTests}," +
                    $"{UpperBodyRays},{Milliseconds(TerrainTime):F6},{Milliseconds(BodyTime):F6}");
        }
        using var sha = System.Security.Cryptography.SHA256.Create();
        Console.WriteLine($"# shots,{BitConverter.ToString(sha.ComputeHash(shotBytes.ToArray())).Replace("-", "")}");
        Console.WriteLine($"# final,{world.Count},{totalShots},{BitConverter.ToString(world.ComputeStateHash()).Replace("-", "")}");
    }

    static double Milliseconds(long timestamps) => timestamps * (1000d / Stopwatch.Frequency);

    internal static long StartPhase() => Counts ? Stopwatch.GetTimestamp() : 0;

    internal static void EndPhase(long start, ref long elapsed)
    {
        if (start != 0) elapsed += Stopwatch.GetTimestamp() - start;
    }

    static string Field(string record, string key, string fallback = "")
    {
        var match = Regex.Match(record, @"^\s*(?:-\s+|)"+ Regex.Escape(key) + @":[ \t]*([^\r\n]*)", RegexOptions.Multiline);
        return match.Success ? match.Groups[1].Value.Trim() : fallback;
    }

    static float Number(string record, string key, float fallback = 0) =>
        float.TryParse(Field(record, key), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : fallback;

    static int WeaponId(string guid)
    {
        if (!Ids.TryGetValue(guid, out int id)) Ids.Add(guid, id = Ids.Count + 1);
        return id;
    }

    static SpawnArgs ReadUnit(string filename)
    {
        const float degrees = MathF.PI / 180;
        string folder = filename == "Sovereign" ? "Models" : "Units";
        string record = File.ReadAllText(Path.Combine(Data, folder, filename + ".asset"));
        float width = Number(record, "widthM"), length = Number(record, "lengthM");
        bool infantry = Field(record, "unitClass") == "infantry";
        bool frontal = record.Contains("- id: frontal_armor");
        var unit = new SpawnArgs
        {
            domain = infantry ? DirectFireDomain.Infantry : DirectFireDomain.Vehicle,
            hp = (int)Number(record, "health"), radius = Math.Max(width, length) / 2,
            hitboxWidth = width, hitboxLength = length, topY = Number(record, "heightM"),
            topSpeed = Number(record, "topSpeedForwardMS"),
            locomotion = (LocomotionClass)Number(record, "locomotionClass"),
            reverseSpeed = Number(record, "topSpeedReverseMS"),
            forwardAcceleration = Number(record, "accelerationForwardMS2"),
            reverseAcceleration = Number(record, "accelerationReverseMS2"),
            braking = Number(record, "brakingMS2"), rotRadS = Number(record, "rotationDegS") * degrees,
            reverseMoveDistance = Number(record, "reverseMoveDistanceM"), turnRadius = Number(record, "turnRadiusM"),
            armorDirect = (int)Number(record, "directArmor"), armorBlast = (int)Number(record, "blastArmor"),
            frontalArmor = frontal, armorMin = frontal ? BodyArmor.FrontalArmorMin : 0,
            armorMax = frontal ? BodyArmor.FrontalArmorMax : 0
        };
        var ability = Regex.Match(record,
            @"- id: own_weapon_protection[\s\S]*?resistedWeapon: \{[^}]*guid: ([a-f0-9]+)[^}]*\}[\s\S]*?damageReduction: (\d+)");
        if (ability.Success)
        {
            unit.resistedWeaponId = WeaponId(ability.Groups[1].Value);
            unit.damageReduction = int.Parse(ability.Groups[2].Value);
        }
        string refs = Section(record, "weapons");
        var mounts = Regex.Split(Section(record, "directMounts"), @"(?m)^  - ").Skip(1).ToArray();
        var weaponRefs = Regex.Matches(refs, @"(?m)^  - \{[^\r\n]*");
        unit.slots = new SlotArgs[weaponRefs.Count];
        for (int slot = 0; slot < unit.slots.Length; slot++)
        {
            var match = Regex.Match(weaponRefs[slot].Value, "guid: ([a-f0-9]+)");
            if (!match.Success) continue;
            string guid = match.Groups[1].Value;
            string weapon = Weapons[guid];
            if (!weapon.Contains("OCP.DirectWeaponDef")) continue;
            string mount = slot < mounts.Length ? mounts[slot] : weapon;
            string spot = Field(mount, "mountSpot");
            float minElevation = Number(mount, "minElevationDeg");
            float maxElevation = Number(mount, "maxElevationDeg", 180);
            unit.slots[slot] = new SlotArgs
            {
                weaponId = WeaponId(guid), damage = (int)Number(weapon, "damagePerHit"),
                period = Number(weapon, "secondsPerShot"), maxRange = Number(weapon, "maximumRangeM"),
                avoidInfantry = Number(weapon, "avoidInfantry") != 0,
                accuracy1m2At500M = Number(weapon, "accuracy1m2At500M"),
                movingAccuracyReduction = Number(mount, "movingAccuracyReduction"),
                firingSpeedReduction = Number(mount, "topSpeedReductionWhenFiringMS"),
                traverseHalfRad = Number(mount, "freeTraverseDeg") * .5f * degrees,
                traverseRadS = Number(mount, "freeTraverseDegS") * degrees,
                mountDirRad = Number(mount, "mountDirectionDeg") * degrees,
                muzzleForwardM = spot == "front_center" ? length * .5f : 0,
                muzzleRightM = spot == "right_center" ? width * .39f : 0,
                limitElevation = minElevation != 0 || maxElevation != 180,
                minElevationRad = minElevation * degrees, maxElevationRad = maxElevation * degrees,
                elevationRadS = Number(mount, "verticalDegS") * degrees
            };
        }
        return unit;
    }

    static string Section(string record, string key) =>
        Regex.Match(record, @"(?m)^  " + key + @":[^\r\n]*\r?\n([\s\S]*?)(?=^  \w|\z)").Groups[1].Value;
}


