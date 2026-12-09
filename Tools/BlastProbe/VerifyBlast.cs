using System;
using System.Text;

// Box-damage sim for the explosive schema (see the Propelled Weapon
// template note). Prints the BLAST expectation in concentric boxes around
// every weapon variant (frags are a per-target lottery on top), plus
// focused scenario tables. Deterministic: expectations, fixed seeds.
// Same CodeDom pattern as Tools/BalanceMatrix. C# 5 only.
namespace OCP
{
    internal struct BlastWeapon
    {
        public string name;
        public float lethalR;
        public float casualtyR;
        public float maxDmg;
        public float burstH;
        public bool pure;
        public float craterR;
        public float tntKg;
    }

    public static class BlastProbe
    {
        const float CasualtyDmg = 5f;
        const float TrenchCover = 0.25f;
        const float TrenchSkyline = 15f;
        const float BuggyHP = 40f;
        const float TankHP = 200f;
        static int failures;

        static BlastWeapon W(string name, float lethalR, float casualtyR,
            float maxDmg, float burstH, bool pure, float craterR, float tntKg)
        {
            BlastWeapon w;
            w.name = name;
            w.lethalR = lethalR;
            w.casualtyR = casualtyR;
            w.maxDmg = maxDmg;
            w.burstH = burstH;
            w.pure = pure;
            w.craterR = craterR;
            w.tntKg = tntKg;
            return w;
        }

        static BlastWeapon[] Table()
        {
            return new BlastWeapon[]
            {
                W("grenade", 5f, 15f, 40f, 0f, false, 0f, 0.25f),
                W("60mm-gnd", 5f, 24f, 40f, 0f, false, 0f, 0.25f),
                W("60mm-air", 7.5f, 36f, 40f, 5f, false, 0f, 0.25f),
                W("81mm-gnd", 8.5f, 40f, 40f, 0f, false, 0f, 0.95f),
                W("81mm-air", 13f, 60f, 40f, 5f, false, 0f, 0.95f),
                W("120mm-gnd", 12f, 55f, 84f, 0f, false, 1.25f, 2.1f),
                W("120mm-air", 18f, 83f, 84f, 5f, false, 0f, 2.1f),
                W("105mm-gnd", 11f, 48f, 110f, 0f, false, 0f, 2.75f),
                W("105mm-air", 16.5f, 72f, 110f, 5f, false, 0f, 2.75f),
                W("155mm-gnd", 16f, 65f, 400f, 0f, false, 2f, 10f),
                W("155mm-air", 24f, 98f, 400f, 5f, false, 0f, 10f),
                W("122mm-gnd", 7f, 24f, 240f, 0f, false, 0f, 6f),
                W("122mm-air", 10.5f, 36f, 240f, 5f, false, 0f, 6f),
                W("227mm-gnd", 12f, 40f, 1060f, 0f, false, 0f, 26.5f),
                W("227mm-air", 18f, 60f, 1060f, 5f, false, 0f, 26.5f),
                W("300mm-gnd", 19f, 55f, 3800f, 0f, false, 3.25f, 95f),
                W("300mm-air", 28.5f, 83f, 3800f, 5f, false, 0f, 95f),
                W("Mk81-gnd", 12f, 43f, 1880f, 0f, false, 2.5f, 47f),
                W("Mk81-air", 24f, 86f, 1880f, 5f, false, 0f, 47f),
                W("Mk82-gnd", 17f, 68f, 3720f, 0f, false, 4f, 93f),
                W("Mk82-air", 34f, 136f, 3720f, 5f, false, 0f, 93f),
                W("Mk83-gnd", 24f, 93f, 8640f, 0f, false, 5f, 3.5f),
                W("Mk83-air", 48f, 186f, 8640f, 5f, false, 0f, 216f),
                W("Mk84-gnd", 32f, 125f, 18360f, 0f, false, 6.5f, 459f),
                W("Mk84-air", 64f, 250f, 18360f, 5f, false, 0f, 459f),
                W("W50k-pure", 5f, 21f, 2140f, 0f, true, 2.75f, 53.5f),
                W("W100k-pure", 7.5f, 27f, 4280f, 0f, true, 3.75f, 107f),
            };
        }

        static string F1(float v)
        {
            if (v >= 99999.5f)
                return "  max";
            return v.ToString("F1", System.Globalization.CultureInfo.InvariantCulture).PadLeft(6);
        }

        static void Check(string name, bool pass, string detail)
        {
            Console.WriteLine("  [" + (pass ? "PASS" : "FAIL") + "] " + name + " -- " + detail);
            if (!pass)
                failures++;
        }

        static float Exp(BlastWeapon w, float r)
        {
            return ExplosiveDamage.ExpectedDamage(w.lethalR, w.casualtyR,
                CasualtyDmg, w.maxDmg, w.burstH, w.pure, r);
        }

        static float Full(BlastWeapon w, float r, float cover, float skyline, int armor, ref XorShift rng)
        {
            return ExplosiveDamage.ResolveDamage(w.lethalR, w.casualtyR,
                CasualtyDmg, w.maxDmg, w.burstH, w.pure, w.craterR,
                r, cover, skyline, armor, ref rng);
        }

        // Pass a mirror to resolve exposures against authoritative Sim terrain;
        // null samples the spare store directly for the standalone baseline.
        public static int Run(Func<CompositeTerrain, IExplosionTerrain> mirror = null)
        {
            failures = 0;
            var log = new StringBuilder();
            var table = Table();
            log.AppendLine("Boxes: BLAST expectation vs exposed infantry at horizontal meters from the epicenter.");
            log.AppendLine("(Frag lottery on top: ~30% hit at C for 12-armor-0. Lethal anchor 20, casualty anchor 5.)");
            log.AppendLine("r: 0 | L/2 | L | (L+C)/2 | C | 1.5C | 2C. L=lethal C=casualty.");
            foreach (var w in table)
            {
                var rs = new float[]
                {
                    0f, w.lethalR / 2f, w.lethalR,
                    (w.lethalR + w.casualtyR) / 2f, w.casualtyR,
                    w.casualtyR * 1.5f, w.casualtyR * 2f
                };
                var line = new StringBuilder();
                line.Append(w.name.PadRight(10));
                foreach (var r in rs)
                {
                    line.Append("|");
                    line.Append(F1(Exp(w, r)));
                }
                log.AppendLine(line.ToString());
            }
            ScenarioTrench(log, table);
            ScenarioVehicles(log, table);
            ScenarioAirburst(log, table);
            Checks(table, mirror);
            log.AppendLine(failures == 0 ? "BLAST OK" : "BLAST FAILURES: " + failures);
            Console.Write(log.ToString());
            return failures;
        }

        static BlastWeapon Find(BlastWeapon[] table, string name)
        {
            foreach (var w in table)
            {
                if (w.name == name)
                    return w;
            }
            return table[0];
        }

        static void ScenarioTrench(StringBuilder log, BlastWeapon[] table)
        {
            var w = Find(table, "155mm-gnd");
            log.AppendLine("S1: 155mm ground vs infantry, open vs trench (frag blocked, blast x0.25), rolled means, seed 7.");
            var rs = new float[] { 8f, 16f, 40f, 65f, 100f };
            foreach (var r in rs)
            {
                var rng = new XorShift(XorShift.MixSeed(7u));
                var open = Full(w, r, 1f, 0f, 0, ref rng);
                rng = new XorShift(XorShift.MixSeed(7u));
                var trench = Full(w, r, TrenchCover, TrenchSkyline, 0, ref rng);
                log.AppendLine("  r=" + r.ToString("F0").PadLeft(3) + " open=" + F1(open) + " trench=" + F1(trench));
            }
        }

        static void ScenarioVehicles(StringBuilder log, BlastWeapon[] table)
        {
            var w = Find(table, "227mm-gnd");
            log.AppendLine("S2: 227mm ground blast expectation vs buggy (40HP) and tank side (200HP). * = likely, ** = certain min roll. Frags extra.");
            var rs = new float[] { 0f, 6f, 12f, 26f, 40f, 60f, 80f };
            foreach (var r in rs)
            {
                var d = Exp(w, r);
                log.AppendLine("  r=" + r.ToString("F0").PadLeft(3) + " dmg=" + F1(d) + Mark(d, BuggyHP) + "/" + Mark(d, TankHP));
            }
        }

        static string Mark(float d, float hp)
        {
            if (d * 0.5f >= hp)
                return "**";
            if (d >= hp)
                return "* ";
            return "  ";
        }

        static void ScenarioAirburst(StringBuilder log, BlastWeapon[] table)
        {
            var g = Find(table, "155mm-gnd");
            var a = Find(table, "155mm-air");
            log.AppendLine("S3: 155mm ground vs 5m airburst, exposed infantry blast expectation.");
            var rs = new float[] { 0f, 16f, 40f, 65f, 98f, 130f };
            foreach (var r in rs)
            {
                log.AppendLine("  r=" + r.ToString("F0").PadLeft(3) + " gnd=" + F1(Exp(g, r)) + " air=" + F1(Exp(a, r)));
            }
        }

        static IExplosionTerrain ResolveTerrain(Func<CompositeTerrain, IExplosionTerrain> mirror, CompositeTerrain map)
        {
            if (mirror == null)
                return map;
            return mirror(map);
        }

        static void Checks(BlastWeapon[] table, Func<CompositeTerrain, IExplosionTerrain> mirror)
        {
            Console.WriteLine("Checks:");
            CheckTerrainShadows(mirror);
            CheckBodyExposure(mirror);
            CheckCoverScene(mirror);
            CheckGroundBurstProfiles();
            CheckDemoAim("155mm ground lane", 200.5f, 0f, 44.5f, 650f);
            CheckDemoAim("155mm trench lane", 200.5f, 0f, 124.5f, 650f);
            CheckDemoAim("155mm overhead lane", 200.5f, 5f, 220.5f, 650f);
            CheckDemoAim("227mm vehicle lane", 200f, 0f, 300f, 900f);
            CheckDemoAim("Mk82 wall lane", 200f, 0f, 360f, 150f);
            foreach (var w in table)
            {
                var prev = float.MaxValue;
                var ok = true;
                var rs = new float[]
                {
                    0f, w.lethalR / 2f, w.lethalR,
                    (w.lethalR + w.casualtyR) / 2f, w.casualtyR,
                    w.casualtyR * 1.5f, w.casualtyR * 2f
                };
                foreach (var r in rs)
                {
                    var d = Exp(w, r);
                    if (d > prev + 0.001f)
                        ok = false;
                    prev = d;
                }
                if (!ok)
                    Check("monotonic " + w.name, false, "rises with range");
            }
            Check("monotonic all", true, table.Length + " weapons fall with range");
            var g155 = Find(table, "155mm-gnd");
            Check("casualty anchor = 5", Math.Abs(Exp(g155, g155.casualtyR) - 5f) < 0.01f,
                Exp(g155, g155.casualtyR).ToString("F2"));
            Check("lethal anchor = 20", Math.Abs(Exp(g155, g155.lethalR) - 20f) < 0.01f,
                Exp(g155, g155.lethalR).ToString("F2"));
            Check("155 at 0m caps at max", Math.Abs(Exp(g155, 0f) - g155.maxDmg) < 0.01f,
                Exp(g155, 0f).ToString("F0") + " >= tank 200HP side-on: mission kill");
            var w100 = Find(table, "W100k-pure");
            Check("pure pressure tail cut", Exp(w100, w100.casualtyR * 1.5f) == 0f, "0 past casualty");
            var a155 = Find(table, "155mm-air");
            Check("airburst outranges ground", Exp(a155, g155.casualtyR) > Exp(g155, g155.casualtyR),
                "air=" + Exp(a155, g155.casualtyR).ToString("F1") + " gnd=5.0");
            var w120 = Find(table, "120mm-gnd");
            var r1 = new XorShift(XorShift.MixSeed(3u));
            var r2 = new XorShift(XorShift.MixSeed(3u));
            var inCraterOpen = Full(w120, 1f, 1f, 0f, 0, ref r1);
            var inCraterTrench = Full(w120, 1f, TrenchCover, TrenchSkyline, 0, ref r2);
            Check("crater ignores cover", inCraterOpen == inCraterTrench,
                inCraterOpen.ToString("F1") + " == " + inCraterTrench.ToString("F1"));
            var r3 = new XorShift(XorShift.MixSeed(7u));
            var r4 = new XorShift(XorShift.MixSeed(7u));
            var outOpen = Full(g155, 40f, 1f, 0f, 0, ref r3);
            var outTrench = Full(g155, 40f, TrenchCover, TrenchSkyline, 0, ref r4);
            Check("trench rewards cover", outTrench < outOpen,
                "trench=" + outTrench.ToString("F1") + " open=" + outOpen.ToString("F1"));
            Check("frag chance ~30% at casualty",
                Math.Abs(ExplosiveDamage.FragHitChance(g155.casualtyR, g155.casualtyR) - 0.3f) < 0.06f,
                ExplosiveDamage.FragHitChance(g155.casualtyR, g155.casualtyR).ToString("F2"));
            var lr = new XorShift(XorShift.MixSeed(11u));
            var minLethal = float.MaxValue;
            for (var i = 0; i < 500; i++)
            {
                var d = Full(g155, g155.lethalR, 1f, 0f, 0, ref lr);
                if (d < minLethal)
                    minLethal = d;
            }
            Check("lethal: all 500 take >= 10", minLethal >= 9.9f, "min=" + minLethal.ToString("F2"));
            var cr = new XorShift(XorShift.MixSeed(13u));
            var wounded = 0;
            for (var i = 0; i < 2000; i++)
            {
                if (Full(g155, g155.casualtyR, 1f, 0f, 0, ref cr) >= 5f)
                    wounded++;
            }
            var frac = wounded / 2000f;
            Check("casualty: ~half take >= 5", frac >= 0.45f && frac <= 0.7f,
                (frac * 100f).ToString("F1") + "%");
            var ar = new XorShift(XorShift.MixSeed(17u));
            var trenchAir = 0f;
            var trenchGnd = 0f;
            for (var i = 0; i < 200; i++)
            {
                trenchAir += Full(a155, 10f, TrenchCover, TrenchSkyline, 0, ref ar);
            }
            ar = new XorShift(XorShift.MixSeed(17u));
            for (var i = 0; i < 200; i++)
            {
                trenchGnd += Full(g155, 10f, TrenchCover, TrenchSkyline, 0, ref ar);
            }
            Check("airburst defeats trench overhead", trenchAir > trenchGnd,
                "air=" + (trenchAir / 200f).ToString("F1") + " gnd=" + (trenchGnd / 200f).ToString("F1"));
            float ix, iz;
            var t = Ballistics.TimeToImpact(0f, 2f, 0f, 150f, 120f, 0f, 1e-4f, 0f, out ix, out iz);
            Check("shell lands", t > 0f && Math.Abs(ix - 0f) > 100f, "t=" + t.ToString("F1") + "s x=" + ix.ToString("F0") + "m");
            float vx, vy, vz;
            Ballistics.SolveLaunch(0f, 2f, 0f, 300f, 0f, 0f, 250f, 1e-4f, out vx, out vy, out vz);
            Ballistics.TimeToImpact(0f, 2f, 0f, vx, vy, vz, 1e-4f, 0f, out ix, out iz);
            var miss = Math.Abs(ix - 300f) + Math.Abs(iz - 0f);
            Check("solver hits mortar target", miss < 5f, "miss=" + miss.ToString("F1") + "m");
            Ballistics.SolveLaunch(0f, 1.5f, 0f, 15f, 0f, 0f, 15f, 1e-4f, out vx, out vy, out vz);
            Ballistics.TimeToImpact(0f, 1.5f, 0f, vx, vy, vz, 1e-4f, 0f, out ix, out iz);
            miss = Math.Abs(ix - 15f) + Math.Abs(iz - 0f);
            Check("solver hits grenade target", miss < 2f, "miss=" + miss.ToString("F1") + "m");
        }

        static void CheckTerrainShadows(Func<CompositeTerrain, IExplosionTerrain> mirror)
        {
            var map = new CompositeTerrain(64, 64);
            map.FillRect(10, 10, 30, 10, TerrainType.Open, -3);
            // The bulk ray benchmark stays on the legacy tracer as a diagnostic;
            // every gate assertion below resolves against the passed terrain.
            var terrain = ResolveTerrain(mirror, map);
            const float limit = ExplosiveDamage.FullShadowDepthM;
            var exposed = terrain.TerrainObstruction(20.5f, 0f, 20.5f, 20.5f, 0.5f, 11.5f, limit);
            var shallow = terrain.TerrainObstruction(20.5f, 0f, 20.5f, 20.5f, -0.5f, 10.5f, limit);
            var deep = terrain.TerrainObstruction(20.5f, 0f, 20.5f, 20.5f, -2.5f, 10.5f, limit);
            Check("trench depth increases obstruction", exposed == 0f && shallow > 0f && deep == limit,
                exposed.ToString("F2") + " / " + shallow.ToString("F2") + " / " + deep.ToString("F2"));
            var overhead = terrain.TerrainObstruction(20.5f, 5f, 10.5f, 20.5f, -2.5f, 10.5f, limit);
            var alongTrench = terrain.TerrainObstruction(12.5f, -3f, 10.5f, 20.5f, -2.5f, 10.5f, limit);
            Check("clear overhead and along-trench paths", overhead == 0f && alongTrench == 0f,
                "overhead=" + overhead.ToString("F2") + " along=" + alongTrench.ToString("F2"));
            map.AddHull(20.5f, 25.5f, 1f);
            terrain = ResolveTerrain(mirror, map);
            var behindHull = terrain.TerrainObstruction(20.5f, 0f, 30.5f, 20.5f, 0.5f, 20.5f, limit);
            Check("raised wreck casts a shadow", behindHull > 0f, behindHull.ToString("F2"));

            var openDamage = ShadowDamage(0f, 0f, false);
            var shallowDamage = ShadowDamage(shallow, 0f, false);
            var deepDamage = ShadowDamage(deep, 0f, false);
            Check("deeper shadow reduces blast", openDamage > shallowDamage && shallowDamage > deepDamage,
                openDamage.ToString("F1") + " / " + shallowDamage.ToString("F1") + " / " + deepDamage.ToString("F1"));
            Check("shadow blocks fragment hits", ShadowDamage(0f, 0f, true) > openDamage
                && ShadowDamage(shallow, 0f, true) == shallowDamage, "same seeded burst");
            Check("crater bypasses terrain shadow", ShadowDamage(deep, 10f, true)
                == ShadowDamage(0f, 10f, true), "same seeded burst");

            var wideMap = new CompositeTerrain(512, 512);
            wideMap.SetCell(0, 0, TerrainType.Open, 10); // Disable the flat-map shortcut.
            const int rays = 100000;
            var checksum = 0f;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < rays; i++)
            {
                var z = 1.5f + i % 200;
                checksum += wideMap.TerrainObstruction(5.5f, 0f, z, 255.5f, 0.5f, z + 120f, limit);
            }
            timer.Stop();
            Console.WriteLine("  Terrain trace benchmark: " + rays + " clear diagonal rays (370 cells each), "
                + timer.Elapsed.TotalMilliseconds.ToString("F1") + " ms; obstruction sum " + checksum);
        }

        static float ShadowDamage(float obstruction, float craterR, bool fragments)
        {
            var rng = new XorShift(XorShift.MixSeed(7u));
            return ExplosiveDamage.ResolveShadowedDamage(16f, 65f, 5f, 400f,
                0f, !fragments, craterR, 10f, obstruction, 0, ref rng);
        }

        static void CheckBodyExposure(Func<CompositeTerrain, IExplosionTerrain> mirror)
        {
            var map = new CompositeTerrain(40, 40);
            map.SetCell(20, 20, TerrainType.Open, -1);
            var openGround = ResolveTerrain(mirror, map);
            var standing = ExplosionExposure.Sample(openGround, 10.5f, 0f, 20.5f,
                20.5f, -1f, 20.5f, 2f, 1f, 1f, -1f, 0f, true, false);
            var crouched = ExplosionExposure.Sample(openGround, 10.5f, 0f, 20.5f,
                20.5f, -1f, 20.5f, 1f, 1f, 1f, -1f, 0f, true, false);
            Check("above-lip infantry gets full exposure", standing.blast == 1f
                && standing.fragments == 1f && crouched.blast < 1f && crouched.fragments == 0f,
                "same trench, two body heights");

            map.SetCell(20, 20, TerrainType.Open, 0);
            map.FillRect(15, 16, 15, 24, TerrainType.Open, 1);
            var lowWall = ResolveTerrain(mirror, map);
            var partial = SampleVehicle(lowWall, -1f, true);
            Check("low wall gives partial vehicle exposure", partial.blast > 0.25f
                && partial.blast < 1f && partial.fragments > 0f && partial.fragments < 1f
                && !partial.frontArmor, "blast=" + partial.blast.ToString("F2")
                + " fragments=" + partial.fragments.ToString("F2"));

            map.FillRect(15, 16, 15, 24, TerrainType.Open, 0);
            map.FillRect(18, 16, 18, 24, TerrainType.Open, 3);
            var tallWall = ResolveTerrain(mirror, map);
            var front = SampleVehicle(tallWall, -1f, true);
            var ordinaryVehicle = SampleVehicle(tallWall, -1f, false);
            var rear = SampleVehicle(tallWall, 1f, true);
            Check("only exposed frontal armor qualifies", front.frontArmor && front.fragments == 0.25f
                && !ordinaryVehicle.frontArmor && !rear.frontArmor
                && Math.Abs(front.blast - rear.blast) < 0.001f
                && Math.Abs(front.blast - ordinaryVehicle.blast) < 0.001f,
                "front fa=" + front.frontArmor + " frag=" + front.fragments.ToString("F2")
                + " blast=" + front.blast.ToString("F2") + " ord fa=" + ordinaryVehicle.frontArmor
                + " ord blast=" + ordinaryVehicle.blast.ToString("F2")
                + " rear fa=" + rear.frontArmor + " rear blast=" + rear.blast.ToString("F2"));
            var normalDamage = ExposureDamage(ordinaryVehicle, 0f);
            var armoredDamage = ExposureDamage(front, 0f);
            Check("front plate further reduces the combined hit", armoredDamage < normalDamage
                && armoredDamage <= normalDamage * 0.5f,
                armoredDamage.ToString("F1") + " vs " + normalDamage.ToString("F1"));
            Check("crater bypasses partial cover and front armor", ExposureDamage(front, 10f)
                == ExposureDamage(new ExplosionExposure { blast = 1f, fragments = 1f }, 10f),
                "same seeded burst");
        }

        static ExplosionExposure SampleVehicle(IExplosionTerrain terrain, float facingX, bool frontalArmor)
        {
            return ExplosionExposure.Sample(terrain, 10.5f, 0f, 20.5f, 20.5f, 0f, 20.5f,
                3f, 3f, 8f, facingX, 0f, false, frontalArmor);
        }

        static void CheckCoverScene(Func<CompositeTerrain, IExplosionTerrain> mirror)
        {
            var map = MapPresets.CreateExplosiveCoverDemo();
            var terrain = ResolveTerrain(mirror, map);
            var damage = new float[6];
            var feet = new float[] { -3f, 0f, -2.05f, 0f, 0f, 0f };
            for (var lane = 0; lane < damage.Length; lane++)
            {
                var infantry = lane < 3;
                var z = MapPresets.ExplosiveCoverLaneZ(lane);
                var offsetX = MapPresets.ExplosiveCoverLaneOffsetX(lane);
                var burstX = MapPresets.ExplosiveCoverBurstXForLane(lane);
                var exposure = ExplosionExposure.Sample(terrain, burstX, 0f, z,
                    MapPresets.ExplosiveCoverTargetX + offsetX, feet[lane], z, infantry ? 2f : 3f,
                    infantry ? 1f : 7f, infantry ? 1f : 10f, 0f, 1f, infantry, !infantry);
                var rng = new XorShift(1234u);
                damage[lane] = ExplosiveDamage.ResolveGroundBurst(GroundBurstProfile.Mixed, 14f, 58f,
                    ExplosiveDamage.GroundCasualtyPressure(GroundBurstProfile.Mixed), infantry ? 400f : 3720f,
                    0f, infantry ? 2f : 4f, MapPresets.ExplosiveCoverTargetX + offsetX - burstX,
                    exposure.blast, exposure.fragments, infantry ? 0 : 40, infantry ? 0 : 14,
                    exposure.frontArmor, ref rng);
            }
            Check("cover scene infantry damage order", damage[0] < damage[2] && damage[2] < damage[1],
                "bottom " + F1(damage[0]) + ", head below lip " + F1(damage[2]) + ", above " + F1(damage[1]));
            Check("cover scene revetment damage order", damage[5] < damage[4] && damage[4] < damage[3],
                "2m " + F1(damage[5]) + ", 1m " + F1(damage[4]) + ", open " + F1(damage[3]));
        }

        static void CheckGroundBurstProfiles()
        {
            CheckGroundBurst("Grenade", GroundBurstProfile.FragmentDominant, 4f, 12f, 1f);
            CheckGroundBurst("Mortar60mmGround", GroundBurstProfile.FragmentDominant, 4f, 20f, 1f);
            CheckGroundBurst("Mortar81mmGround", GroundBurstProfile.Mixed, 7f, 34f, 40f);
            CheckGroundBurst("Mortar120mmGround", GroundBurstProfile.Mixed, 10f, 46f, 84f);
            CheckGroundBurst("Shell105mmGround", GroundBurstProfile.Mixed, 9f, 42f, 110f);
            CheckGroundBurst("Shell155mmGround", GroundBurstProfile.Mixed, 14f, 58f, 400f);
            CheckGroundBurst("Rocket122mmGround", GroundBurstProfile.Mixed, 6f, 20f, 240f);
            CheckGroundBurst("Rocket227mmGround", GroundBurstProfile.Mixed, 10f, 34f, 1060f);
            CheckGroundBurst("Rocket300mmGround", GroundBurstProfile.Mixed, 16f, 48f, 3800f);
            CheckGroundBurst("Bomb250lbGround", GroundBurstProfile.Mixed, 10f, 36f, 1880f);
            CheckGroundBurst("Bomb500lbGround", GroundBurstProfile.Mixed, 14f, 58f, 3720f);
            CheckGroundBurst("Bomb1000lbGround", GroundBurstProfile.Mixed, 20f, 78f, 8640f);
            CheckGroundBurst("Bomb2000lbGround", GroundBurstProfile.Mixed, 26f, 100f, 18360f);
            CheckGroundBurst("Warhead50kg", GroundBurstProfile.PressureOnly, 4f, 18f, 2140f);
            CheckGroundBurst("Warhead100kg", GroundBurstProfile.PressureOnly, 6f, 24f, 4280f);
            var rng = new XorShift(1234u);
            var minTankDamage = float.MaxValue;
            for (var i = 0; i < 4000; i++)
            {
                var damage = ExplosiveDamage.ResolveGroundBurst(GroundBurstProfile.Mixed, 14f, 58f,
                    ExplosiveDamage.GroundCasualtyPressure(GroundBurstProfile.Mixed), 400f,
                    0f, 2f, 0f, 1f, 1f, 40, 14, false, ref rng);
                minTankDamage = Math.Min(minTankDamage, damage);
            }
            Check("155 mm center burst mission-kills tank", minTankDamage >= 160f,
                "minimum " + F1(minTankDamage));
            var stopped = ExplosiveDamage.ResolveGroundBurst(GroundBurstProfile.FragmentDominant, 4f,
                12f, 0.25f, 1f, 0f, 0f, 1f, 1f, 1f, 2, 11, false, ref rng);
            Check("direct armor stops fragments without chip damage", stopped == 0f, F1(stopped));
        }

        static void CheckGroundBurst(string name, GroundBurstProfile profile, float lethal, float casualty, float peak)
        {
            var rng = new XorShift(1234u);
            var anchor = ExplosiveDamage.GroundCasualtyPressure(profile);
            var casualties = 0;
            var guaranteed = true;
            const int trials = 10000;
            for (var i = 0; i < trials; i++)
            {
                var lethalDamage = ExplosiveDamage.ResolveGroundBurst(profile, lethal, casualty, anchor, peak,
                    0f, 0f, lethal, 1f, 1f, 0, 0, false, ref rng);
                guaranteed &= lethalDamage >= 10f;
                var casualtyDamage = ExplosiveDamage.ResolveGroundBurst(profile, lethal, casualty, anchor, peak,
                    0f, 0f, casualty, 1f, 1f, 0, 0, false, ref rng);
                if (casualtyDamage >= 5f)
                    casualties++;
            }
            var probability = (float)casualties / trials;
            Check(name + " ground-burst anchors", guaranteed && Math.Abs(probability - 0.5f) < 0.02f,
                "lethal " + guaranteed + ", casualty " + probability.ToString("P1"));
        }

        static float ExposureDamage(ExplosionExposure exposure, float craterR)
        {
            var rng = new XorShift(XorShift.MixSeed(7u));
            return ExplosiveDamage.ResolveExposedDamage(16f, 65f, 5f, 400f, 0f, false,
                craterR, 10f, exposure.blast, exposure.fragments, 0, exposure.frontArmor, ref rng);
        }

        static void CheckDemoAim(string name, float x, float y, float z, float speed)
        {
            float vx, vy, vz, ix, iz;
            const float drag = 2e-5f;
            Ballistics.SolveLaunch(30f, 25f, z, x, z, y, speed, drag, out vx, out vy, out vz);
            Ballistics.TimeToImpact(30f, 25f, z, vx, vy, vz, drag, y, out ix, out iz);
            var miss = Math.Abs(ix - x) + Math.Abs(iz - z);
            Check(name + " reaches its burst marker", miss < 0.25f, miss.ToString("F3") + " m miss");
        }
    }
}
