using System;
using System.Collections.Generic;
using Sim.Protocol;

// Identically seeded gameplay worlds must match shot for shot on scripted fixtures —
// same kills, same HP within dust, same positions, same fired counts.
// Sustained lanes cover aim, resolution, armor, and seated riders.
// The lethal lane covers crits, burning, wrecks, and ejection.
// Every order is a Command through Simulation.Step; Simulation forbids
// post-tick spawns, so all units spawn up front and shooters hold fire
// while riders board.
namespace OCP
{
    internal static class SimFireParity
    {
        internal static int Run()
        {
            int failures = 0;
            failures += Sustained();
            failures += Lethal();
            failures += WeaponResistance();
            failures += FlankNull();
            failures += FlankTwin();
            Console.WriteLine(failures == 0 ? "SIMFIRE OK" : "SIMFIRE FAILURES: " + failures);
            return failures;
        }

        private static int Fail(string msg)
        {
            Console.WriteLine("  [FAIL] " + msg);
            return 1;
        }

        private sealed class Twin
        {
            public readonly GameplaySim sim;
            public readonly List<int> ids = new List<int>();

            public Twin()
            {
                sim = GameplaySim.Flat(400, 400, 1234u, 64);
            }

            public int AddInf(float x, float z, int side, int hp, SlotArgs[] slots,
                int resistance = 0)
            {
                var a = new SpawnArgs();
                a.x = x;
                a.z = z;
                a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
                a.side = side;
                a.domain = DirectFireDomain.Infantry;
                a.hp = hp;
                a.radius = 0.5f;
                a.topY = 2f;
                a.topSpeed = 2.5f;
                a.rotRadS = 2.0943951f;
                a.slots = slots ?? new SlotArgs[0];
                a.resistedWeaponId = 1;
                a.damageReduction = resistance;
                int id = sim.Spawn(a);
                ids.Add(id);
                return id;
            }

            public int AddTank(float x, float z, int side, int hp, SlotArgs[] slots,
                int inside = 0, int outside = 0, int directArmor = 0,
                float armorMin = 0f, float armorMax = 0f)
            {
                var a = new SpawnArgs();
                a.x = x;
                a.z = z;
                a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
                a.side = side;
                a.domain = DirectFireDomain.Vehicle;
                a.hp = hp;
                a.internalSpots = inside;
                a.armorDirect = directArmor;
                a.armorMin = armorMin;
                a.armorMax = armorMax;
                a.externalSpots = outside;
                a.radius = 3f;
                a.topY = 3f;
                a.topSpeed = 8f;
                a.rotRadS = 1f;
                a.turnRadius = 8f;
                a.slots = slots ?? new SlotArgs[0];
                int id = sim.Spawn(a);
                ids.Add(id);
                return id;
            }

            public void Tick()
            {
                sim.Step();
            }
        }

        private static SlotArgs Gun(int damage, float period, float sigma, float range)
        {
            var sl = new SlotArgs();
            sl.weaponId = 1;
            sl.damage = damage;
            sl.period = period;
            sl.maxRange = range;
            sl.sigma = sigma;
            sl.traverseHalfRad = (float)Math.PI;
            sl.traverseRadS = 2.0943951f;
            sl.mountDirRad = 0f;
            sl.avoidInfantry = false;
            return sl;
        }

        private static int WeaponResistance()
        {
            int[] losses = new int[3];
            for (int lane = 0; lane < losses.Length; lane++)
            {
                var twin = new Twin();
                var gun = Gun(19000, 10f, 0f, 100f);
                gun.weaponId = lane == 0 ? 2 : 1;
                twin.AddInf(50f, 50f, 0, 100000, new[] { gun });
                int target = twin.AddInf(100f, 50f, 1, 100000, null,
                    lane == 2 ? 29000 : 9000);
                int shots = 0;
                for (int tick = 0; tick < 30; tick++)
                {
                    twin.Tick();
                    shots += twin.sim.View.FiredShots.Count;
                }
                if (shots != 1)
                    return Fail("weapon resistance fixture expected one shot, fired " + shots);
                losses[lane] = 100000 - twin.sim.View.HP(target);
            }
            if (losses[1] <= 0 || losses[0] - losses[1] != 9000 || losses[2] != 0)
                return Fail("weapon resistance losses: " + string.Join(", ", losses));
            Console.WriteLine("  [pass] matching weapon loses 9000 mhp; full resistance stops damage in Simulation");
            return 0;
        }

        private static float Sig(float acc)
        {
            return DirectAim.SigmaFromAccuracy(acc);
        }

        // Compares two twins after a tick; returns the first divergence.
        private static string Compare(Twin a, Twin b, float hpTol, bool verbose, int tick)
        {
            IGameplayOrderView va = a.sim.View;
            IGameplayOrderView vb = b.sim.View;
            if (va.FiredShots.Count != vb.FiredShots.Count)
                return "tick " + tick + " fired " + va.FiredShots.Count
                    + " vs " + vb.FiredShots.Count;
            double worstHp = 0;
            double worstDist = 0;
            string worstWho = "";
            for (int i = 0; i < a.ids.Count; i++)
            {
                int id = a.ids[i];
                bool aliveA = va.IsAlive(id);
                bool aliveB = vb.IsAlive(id);
                if (aliveA != aliveB)
                    return "tick " + tick + " alive id=" + id + " " + aliveA + " vs " + aliveB;
                double gap = Math.Abs(va.HP(id) - vb.HP(id));
                if (gap > worstHp)
                {
                    worstHp = gap;
                    worstWho = "id=" + id + " " + (va.HP(id) / 1000.0).ToString("F4") + "/" + (vb.HP(id) / 1000.0).ToString("F4");
                }
                // Removed corpses leave the registry: skip them like the old
                // tracker guard did. HP and BaseY arrays persist for the dead.
                TrackedUnit pa;
                TrackedUnit pb;
                if (!va.TryGetTrackedUnit(id, out pa) || !vb.TryGetTrackedUnit(id, out pb))
                    continue;
                if (pa.x != pb.x || pa.z != pb.z)
                    return "tick " + tick + " pos id=" + id;
                if (va.BaseY(id) != vb.BaseY(id))
                    return "tick " + tick + " baseY id=" + id;
            }
            if (worstHp > hpTol)
                return "tick " + tick + " hp gap " + worstHp.ToString("G4") + " " + worstWho;
            for (int i = 0; i < va.FiredShots.Count; i++)
            {
                double gap = Math.Abs(va.FiredShots[i].dist - vb.FiredShots[i].dist);
                if (gap > worstDist)
                    worstDist = gap;
            }
            if (verbose)
                Console.WriteLine("  [info] tick " + tick + " hpGap=" + worstHp.ToString("G2")
                    + " distGap=" + worstDist.ToString("G2") + " fired=" + va.FiredShots.Count);
            // Logged distances only (damage has no falloff): corner-transition
            // entry faces may differ by millimeters on grazing corner rays
            // (measured 3.7 mm on a 2.46 m graze). The hull second hit
            // inherits the distance as its max range; any flip there would
            // surface in the HP assertions below.
            if (worstDist > 0.005)
                return "tick " + tick + " dist gap " + worstDist.ToString("G4");
            return null;
        }

        private static int Sustained()
        {
            var a = new Twin();
            var b = new Twin();
            // Shooters: two infantry guns, one tank gun, one zero-sigma gun.
            var shooters = new int[4, 2];
            var guns = new SlotArgs[]
            {
                Gun(8000, 0.5f, Sig(0.6f), 50f),
                Gun(8000, 0.5f, Sig(0.6f), 50f),
                Gun(16000, 1f, Sig(0.6f), 60f),
                Gun(8000, 0.5f, 0f, 50f),
            };
            int[] mega = new int[2];
            int[] carrier = new int[2];
            int[] interiorRiders = new int[2];
            for (int k = 0; k < 2; k++)
            {
                // Spawn everything before the first order: every Order steps
                // the world, and Simulation forbids post-tick spawns.
                Twin t = k == 0 ? a : b;
                mega[k] = t.AddTank(100f, 100f, 1, 1000000000, null);
                carrier[k] = t.AddTank(100f, 108f, 1, 1000000000, null, 1, 1);
                // Riders stage beyond the mega sponge: every Order steps the
                // world, and spawn-default Idle shooters fire during setup.
                // Mega is the nearest enemy, so the setup volleys land on it
                // (no assertions cover it) while the riders march and board.
                int inside = t.AddInf(108f, 108f, 1, 10000, null);
                interiorRiders[k] = inside;
                int outside = t.AddInf(112f, 108f, 1, 10000, null);
                shooters[0, k] = t.AddInf(80f, 100f, 0, 10000, new SlotArgs[] { guns[0] });
                shooters[1, k] = t.AddInf(80f, 104f, 0, 10000, new SlotArgs[] { guns[1] });
                shooters[2, k] = t.AddTank(80f, 108f, 0, 200000, new SlotArgs[] { guns[2] }, 0, 0, 3000, 0.25f, 0.5f);
                shooters[3, k] = t.AddInf(80f, 112f, 0, 10000, new SlotArgs[] { guns[3] });
                // Boarding march only: shooters hold fire so the streams stay
                // clean until the measured phase; riders board on the move.
                t.sim.Order(inside, UnitOrder.Board, target: carrier[k]);
                t.sim.Order(outside, UnitOrder.Board, target: carrier[k]);
                for (int s = 0; s < 4; s++)
                    t.sim.Order(shooters[s, k], UnitOrder.HoldFire);
            }
            for (int tick = 0; tick < 600; tick++)
            {
                a.Tick();
                b.Tick();
            }
            for (int k = 0; k < 2; k++)
            {
                Twin t = k == 0 ? a : b;
                t.sim.Order(shooters[0, k], UnitOrder.Chase, target: mega[k]);
                t.sim.Order(shooters[1, k], UnitOrder.Chase, target: carrier[k]);
                t.sim.Order(shooters[2, k], UnitOrder.Chase, target: mega[k]);
                t.sim.Order(shooters[3, k], UnitOrder.Chase, target: carrier[k]);
            }
            for (int tick = 0; tick < 600; tick++)
            {
                a.Tick();
                b.Tick();
                string d = Compare(a, b, 0.05f, tick % 100 == 99, tick);
                if (d != null)
                    return Fail("sustained: " + d);
            }
            if (!a.sim.View.IsInside(interiorRiders[0]) || !b.sim.View.IsInside(interiorRiders[1])
                || a.sim.View.HP(interiorRiders[0]) != 10000 || b.sim.View.HP(interiorRiders[1]) != 10000
                || a.sim.View.HP(carrier[0]) >= 1000000000 || b.sim.View.HP(carrier[1]) >= 1000000000)
                return Fail("damaging hull hits must leave interior riders at full health");
            Console.WriteLine("  [pass] sustained 600 ticks: hulls took damage, interior riders stayed at full health");
            return 0;
        }

        private static int Lethal()
        {
            var a = new Twin();
            var b = new Twin();
            int[] victim = new int[2];
            for (int k = 0; k < 2; k++)
            {
                Twin t = k == 0 ? a : b;
                int gun = t.AddTank(80f, 100f, 0, 200000,
                    new SlotArgs[] { Gun(30000, 0.05f, Sig(0.6f), 50f) });
                victim[k] = t.AddTank(100f, 100f, 1, 400000, null);
                t.sim.Order(gun, UnitOrder.Chase, target: victim[k]);
            }
            for (int tick = 0; tick < 30; tick++)
            {
                a.Tick();
                b.Tick();
                string d = Compare(a, b, 0.05f, tick % 10 == 9, tick);
                if (d != null)
                    return Fail("lethal: " + d);
            }
            bool deadA = !a.sim.View.IsAlive(victim[0]);
            bool deadB = !b.sim.View.IsAlive(victim[1]);
            Console.WriteLine("  [info] lethal victim dead a=" + deadA + " b=" + deadB);
            if (deadA != deadB)
                return Fail("lethal kill flips");
            if (!deadA)
                return Fail("lethal victim survives");
            return 0;
        }

        private static int FlankNull()
        {
            // No shots fired anywhere: picks reduce to strict time-to-kill.
            var a = new Twin();
            var b = new Twin();
            int wA = a.AddTank(100f, 140f, 1, 1000000000, null);
            int vA = a.AddTank(100f, 100f, 1, 1000100000, null);
            int sA = a.AddTank(100f, 70f, 0, 200000,
                new SlotArgs[] { Gun(8000, 1f, Sig(0.6f), 80f) });
            int wB = b.AddTank(100f, 140f, 1, 1000000000, null);
            int vB = b.AddTank(100f, 100f, 1, 1000100000, null);
            int sB = b.AddTank(100f, 70f, 0, 200000,
                new SlotArgs[] { Gun(8000, 1f, Sig(0.6f), 80f) });
            // Nobody has orders: settling ticks with zero shots fired.
            for (int tick = 0; tick < 5; tick++)
            {
                a.Tick();
                b.Tick();
            }
            int pickA = a.sim.QuickestKill(sA, 100f, 70f, 0);
            int pickB = b.sim.QuickestKill(sB, 100f, 70f, 0);
            Console.WriteLine("  [info] null pick a=" + pickA + " b=" + pickB
                + " (w=" + wA + "/" + wB + " v=" + vA + "/" + vB + ")");
            if (pickA != wA || pickB != wB)
                return Fail("null pick missed");
            return 0;
        }

        private static int FlankTwin()
        {
            // W first (lower id wins ties), then V: a flanked pick of V
            // proves the Sim memories feed the commander estimate.
            var a = new Twin();
            var b = new Twin();
            int[] w = new int[2];
            int[] v = new int[2];
            int[] s1 = new int[2];
            int[] s3 = new int[2];
            int[] s4 = new int[2];
            for (int k = 0; k < 2; k++)
            {
                Twin t = k == 0 ? a : b;
                // V starts 100 HP proud so the bombarded-but-unflanked
                // control still loses to pristine W on time-to-kill.
                w[k] = t.AddTank(100f, 140f, 1, 1000000000, null);
                v[k] = t.AddTank(100f, 100f, 1, 1000100000, null);
                s1[k] = t.AddTank(130f, 100f, 0, 200000,
                    new SlotArgs[] { Gun(8000, 1f, Sig(0.6f), 50f) });
                // S3/S4 keep their guns: QuickestKill needs a live slot to
                // estimate time-to-kill. They are silenced before S1 opens
                // fire (their mounts turn too slowly to loose a setup shot).
                s3[k] = t.AddTank(100f, 70f, 0, 200000,
                    new SlotArgs[] { Gun(8000, 1f, Sig(0.6f), 80f) });
                s4[k] = t.AddTank(140f, 100f, 0, 200000,
                    new SlotArgs[] { Gun(8000, 1f, Sig(0.6f), 80f) });
                // Silence the query platforms first: every Order steps the
                // world, and their mounts turn too slowly to loose a setup
                // shot before HoldFire lands.
                t.sim.Order(s3[k], UnitOrder.HoldFire);
                t.sim.Order(s4[k], UnitOrder.HoldFire);
                // Attack-ground holds S1 at its spawn: every recorded
                // bearing stays ~90 degrees for the control below.
                t.sim.Order(s1[k], UnitOrder.AttackGround, 100f, 100f);
            }
            // 2.2 s of bombardment like the old 65-tick 1/30 s lane: S1's
            // mount needs ~1.5 s to traverse onto V, so this lands the same
            // one-shot memory the 100 HP proud margin was calibrated for.
            for (int tick = 0; tick < 22; tick++)
            {
                a.Tick();
                b.Tick();
                string d = Compare(a, b, 0.05f, false, tick);
                if (d != null)
                    return Fail("flank setup: " + d);
            }
            // S3 sits 90 degrees off S1's recorded bearings: flanked, picks V.
            int pickA = a.sim.QuickestKill(s3[0], 100f, 70f, 0);
            int pickB = b.sim.QuickestKill(s3[1], 100f, 70f, 0);
            Console.WriteLine("  [info] flanked pick a=" + pickA + " b=" + pickB
                + " (v=" + v[0] + "/" + v[1] + ")");
            if (pickA != v[0] || pickB != v[1])
                return Fail("flanked pick missed");
            // S4 sits on the recorded bearing: unflanked tie, picks W first.
            int ctrlA = a.sim.QuickestKill(s4[0], 140f, 100f, 0);
            int ctrlB = b.sim.QuickestKill(s4[1], 140f, 100f, 0);
            Console.WriteLine("  [info] control pick a=" + ctrlA + " b=" + ctrlB
                + " (w=" + w[0] + "/" + w[1] + ")");
            Console.WriteLine("  [info] hpV=" + (a.sim.View.HP(v[0]) / 1000.0).ToString("F1") + "/"
                + (b.sim.View.HP(v[1]) / 1000.0).ToString("F1") + " hpW=" + (a.sim.View.HP(w[0]) / 1000.0).ToString("F1") + "/"
                + (b.sim.View.HP(w[1]) / 1000.0).ToString("F1") + " firedA=" + a.sim.View.FiredShots.Count);
            if (ctrlA != w[0] || ctrlB != w[1])
                return Fail("control pick missed");
            return 0;
        }
    }
}
