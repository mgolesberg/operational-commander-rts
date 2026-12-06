using System;
using System.Collections.Generic;

// Headless order-queue + hold-fire checks (F-001). Same CodeDom pattern
// as Tools/TrenchRat: pure-C# sim sources, no Unity. C# 5 only.
// Scenarios: queued legs run in order, shift-from-idle issues at once,
// Stop clears the queue, hold-fire faces the enemy without moving or
// firing. (Full seven-order coverage belongs to F-006.)
namespace OCP
{
    internal sealed class CommandSim
    {
        public MapData map;
        public UnitTracker tracker;
        public FlowField flow;
        public OrderBook book;
        public float clock;
        public int firedTotal;

        public CommandSim()
        {
            map = new MapData(400, 400);
            map.FillRect(0, 0, 399, 399, TerrainType.Open, 0);
            int cells = (400 + 7) / 8;
            tracker = new UnitTracker(64, 0f, 0f, 8f, cells, cells);
            int coarse = (400 + 9) / 10;
            flow = new FlowField(0f, 0f, 10f, coarse, coarse);
            book = new OrderBook(64, map, tracker, flow, 1234u, null);
            clock = 0f;
            firedTotal = 0;
        }

        public void Tick(float dt)
        {
            clock += dt;
            book.Tick(dt, clock);
            firedTotal += book.FiredShots.Count;
        }

        public int SpawnInf(float x, float z, int side, int weaponId = 0, int resistedWeaponId = 0,
            float damage = 8.33f)
        {
            int id = tracker.Add(x, z, 0f, 0.5f);
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
            a.side = side;
            a.domain = DirectFireDomain.Infantry;
            a.hp = 10f;
            a.radius = 0.5f;
            a.topY = 2f;
            a.topSpeed = 1.67f;
            a.rotRadS = 2.0943951f;
            a.turnRadius = 0f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.resistedWeaponId = resistedWeaponId;
            a.damageReduction = 1f;
            SlotArgs[] slots = new SlotArgs[1];
            var sl = new SlotArgs();
            sl.weaponId = weaponId;
            sl.damage = damage;
            sl.period = 2f;
            sl.maxRange = 500f;
            sl.sigma = DirectAim.SigmaFromAccuracy(0.6f, 300f);
            sl.traverseHalfRad = 0.3926991f;
            sl.traverseRadS = 2.0943951f;
            sl.mountDirRad = 0f;
            sl.avoidInfantry = false;
            slots[0] = sl;
            a.slots = slots;
            book.Spawn(id, a);
            return id;
        }

        public int SpawnTank(float x, float z, int side, SlotArgs[] slots = null)
        {
            int id = tracker.Add(x, z, 0f, 3f);
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
            a.side = side;
            a.domain = DirectFireDomain.Vehicle;
            a.hp = 200f;
            a.radius = 3f;
            a.topY = 3f;
            a.topSpeed = 8f;
            a.rotRadS = 1f;
            a.turnRadius = 8f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.slots = slots ?? new SlotArgs[0];
            book.Spawn(id, a);
            return id;
        }
    }

    public static class UnitCommandVerify
    {
        const float Dt = 1f / 30f;
        static int failures;

        public static int Run()
        {
            failures = 0;
            ScenarioQueuedLegsRunInOrder();
            ScenarioQueueFromIdleIssuesAtOnce();
            ScenarioStopClearsQueue();
            ScenarioHoldFire();
            ScenarioIndependentMounts();
            ScenarioMountMovementPenalties();
            ScenarioWeaponProtection();
            ScenarioMortarMobility();
            ScenarioMortarBrowning();
            ScenarioMoveArrival();
            ScenarioPriorityMove();
            ScenarioAttackMoveResume();
            ScenarioChaseTargetDeath();
            ScenarioAttackGroundOverride();
            ScenarioIdleAndHide();
            Console.WriteLine(failures == 0 ? "UNITCOMMANDS OK" : "UNITCOMMANDS FAIL (" + failures + ")");
            return failures;
        }

        static SlotArgs[] OrderTestWeapon()
        {
            return new[] { new SlotArgs
            {
                damage = 1f, period = 0.1f, maxRange = 50f,
                traverseHalfRad = MathF.PI, traverseRadS = 1000f
            } };
        }

        static TrackedUnit Pose(CommandSim sim, int id)
        {
            TrackedUnit unit;
            if (!sim.tracker.TryGet(id, out unit))
                throw new InvalidOperationException("Expected unit " + id + " in the tracker");
            return unit;
        }

        static void ScenarioMoveArrival()
        {
            var sim = new CommandSim();
            var id = sim.SpawnTank(55f, 55f, 0);
            sim.book.SetMove(id, 55f + OrderBook.ArrivalM - 0.25f, 55f);
            sim.Tick(Dt);
            Check("Move completes inside the arrival radius",
                sim.book.GetOrder(id) == UnitOrder.Idle && Pose(sim, id).x == 55f,
                "inside threshold holds position");
            sim.book.SetMove(id, 55f + OrderBook.ArrivalM + 0.25f, 55f);
            sim.Tick(Dt);
            Check("Move takes a step outside the arrival radius",
                sim.book.GetOrder(id) == UnitOrder.Move && Pose(sim, id).x > 55f,
                "outside threshold moves");
        }

        static void ScenarioPriorityMove()
        {
            var sim = new CommandSim();
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(85f, 55f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetPriorityMove(id, 175f, 55f);
            sim.Tick(Dt);
            Check("Priority Move fires and keeps moving",
                sim.book.GetOrder(id) == UnitOrder.PriorityMove && Pose(sim, id).x > 55f
                && sim.book.FiredShots.Count == 1, "enemy within 50 m");
        }

        static void ScenarioAttackMoveResume()
        {
            var sim = new CommandSim();
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(95f, 55f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetAttackMove(id, 175f, 55f);
            sim.Tick(Dt);
            Check("Attack Move stops and fires on contact",
                sim.book.GetOrderState(id).holding && Pose(sim, id).x == 55f
                && sim.book.FiredShots.Count == 1, "enemy at 40 m");

            var margin = 50f * OrderBook.ResumeMargin;
            sim.tracker.Move(enemy, 55f + (50f + margin) / 2f, 55f, 0f);
            sim.Tick(Dt);
            Check("Attack Move stays stopped within the resume margin",
                sim.book.GetOrderState(id).holding && Pose(sim, id).x == 55f
                && sim.book.FiredShots.Count == 0, "enemy outside weapon range, inside hysteresis");

            sim.tracker.Move(enemy, 56f + margin, 55f, 0f);
            sim.Tick(Dt);
            Check("Attack Move resumes past the margin",
                !sim.book.GetOrderState(id).holding && Pose(sim, id).x > 55f
                && sim.book.GetOrder(id) == UnitOrder.AttackMove, "original destination retained");
        }

        static void ScenarioChaseTargetDeath()
        {
            var sim = new CommandSim();
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(125f, 55f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetChase(id, enemy);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 175f, 55f);
            sim.Tick(Dt);
            Check("Chase advances toward an out-of-range target",
                Pose(sim, id).x > 55f && sim.book.FiredShots.Count == 0, "enemy starts at 70 m");

            sim.tracker.Move(enemy, 85f, 55f, 0f);
            var x = Pose(sim, id).x;
            sim.Tick(Dt);
            Check("Chase holds and fires within its hold distance",
                Pose(sim, id).x == x && sim.book.FiredShots.Count == 1, "enemy inside 45 m");

            sim.book.SetHP(enemy, 0f);
            sim.Tick(Dt);
            Check("Chase advances the queue when its target dies",
                sim.book.GetOrder(id) == UnitOrder.Move && sim.book.GetOrderState(id).destX == 175f,
                "next queued destination becomes active");
        }

        static void ScenarioAttackGroundOverride()
        {
            var sim = new CommandSim();
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(55f, 75f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetChase(id, enemy);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 175f, 55f);
            sim.book.SetAttackGround(id, 125f, 55f);
            sim.Tick(Dt);
            Check("Attack Ground overrides the chase and approaches range",
                sim.book.GetOrder(id) == UnitOrder.AttackGround && Pose(sim, id).x > 55f
                && sim.book.FiredShots.Count == 0 && sim.book.CopyQueue(id, new OrderState[1]) == 0,
                "fresh ground order clears queued move");

            sim.book.SetAttackGround(id, 85f, 55f);
            var x = Pose(sim, id).x;
            sim.Tick(Dt);
            var shots = sim.book.FiredShots;
            Check("Attack Ground fires at the point instead of the nearer enemy",
                Pose(sim, id).x == x && shots.Count == 1 && shots[0].dx > 0.99f
                && Math.Abs(shots[0].dz) < 0.01f, "eastward ground point, enemy north");
        }

        static void ScenarioIdleAndHide()
        {
            var sim = new CommandSim();
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(85f, 55f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetIdle(id);
            sim.Tick(Dt);
            Check("Idle fires without advancing",
                sim.book.GetOrder(id) == UnitOrder.Idle && Pose(sim, id).x == 55f
                && sim.book.FiredShots.Count == 1, "in-range enemy");

            sim.book.SetHide(id);
            var firedBefore = sim.firedTotal;
            for (var tick = 0; tick < 30; tick++)
                sim.Tick(Dt);
            Check("Hide holds and suppresses fire after cooldown",
                sim.book.GetOrder(id) == UnitOrder.Hide && Pose(sim, id).x == 55f
                && sim.firedTotal == firedBefore, "open ground, same in-range enemy");
        }

        static void ScenarioMortarMobility()
        {
            var sim = new CommandSim();
            var id = sim.tracker.Add(55f, 55f, 0f, 2.5f);
            var spawn = new SpawnArgs
            {
                x = 55f, z = 55f, hp = 82f, radius = 2.5f, topY = 2f,
                topSpeed = 21f, reverseSpeed = 2.5f, reverseMoveDistance = 15f,
                rotRadS = 48f * MathF.PI / 180f, turnRadius = 0f,
                domain = DirectFireDomain.Vehicle, slots = new SlotArgs[0]
            };
            sim.book.Spawn(id, spawn);
            sim.book.SetMove(id, 55f, 45f);
            for (var i = 0; i < 30; i++)
                sim.Tick(Dt);
            TrackedUnit unit;
            sim.tracker.TryGet(id, out unit);
            Check("carrier backs up slowly without changing facing",
                Math.Abs(unit.yaw) < 0.001f && Math.Abs(unit.z - 52.5f) < 0.05f,
                "z=" + unit.z.ToString("F2") + ", yaw=" + unit.yaw.ToString("F2"));

            sim.book.SetMove(id, 95f, unit.z);
            sim.Tick(Dt);
            sim.tracker.TryGet(id, out unit);
            Check("carrier pivots without translating before a forward move",
                Math.Abs(unit.x - 55f) < 0.01f && unit.yaw > 0f,
                "x=" + unit.x.ToString("F2") + ", yaw=" + unit.yaw.ToString("F2"));
        }

        static void ScenarioMortarBrowning()
        {
            foreach (var front in new[] { true, false })
            {
                var sim = new CommandSim();
                var id = sim.tracker.Add(55f, 55f, 0f, 2.5f);
                sim.book.Spawn(id, new SpawnArgs
                {
                    x = 55f, z = 55f, hp = 82f, radius = 2.5f, topY = 2f,
                    domain = DirectFireDomain.Vehicle,
                    slots = new[] { new SlotArgs(), new SlotArgs
                    {
                        damage = 13.333333f, period = 0.75f, maxRange = 500f,
                        traverseHalfRad = 15f * MathF.PI / 180f,
                        traverseRadS = 90f * MathF.PI / 180f, muzzleForwardM = 2.5f
                    } }
                });
                var enemy = sim.SpawnInf(front ? 55f : 95f, front ? 95f : 55f, 1);
                sim.book.SetHoldFire(enemy);
                sim.Tick(Dt);
                var shots = sim.book.FiredShots;
                Check(front ? "Browning fires from the front muzzle" : "Browning holds outside its traverse",
                    front ? shots.Count == 1 && Math.Abs(shots[0].oz - 57.5f) < 0.001f : shots.Count == 0,
                    "shots=" + shots.Count);
            }
        }

        static void Check(string name, bool pass, string detail)
        {
            Console.WriteLine("  [" + (pass ? "PASS" : "FAIL") + "] " + name + " -- " + detail);
            if (!pass)
                failures++;
        }

        static void ScenarioIndependentMounts()
        {
            var sim = new CommandSim();
            var fixedGun = new SlotArgs { damage = 150f, period = 8f, maxRange = 500f };
            var browning = new SlotArgs
            {
                damage = 10f, period = 1f, maxRange = 500f,
                traverseHalfRad = (float)Math.PI, traverseRadS = 2.1f,
                limitElevation = true, minElevationRad = -0.785f,
                maxElevationRad = 1.57f, elevationRadS = 2.4f
            };
            var id = sim.SpawnTank(50.5f, 50.5f, 0, new[] { fixedGun, browning });
            sim.book.SetAttackGround(id, 50.5f, 70.5f);
            var sawSecondaryOnly = false;
            for (var i = 0; i < 35; i++)
            {
                sim.Tick(Dt);
                var shots = sim.book.FiredShots;
                if (shots.Count == 1 && shots[0].damage == browning.damage)
                    sawSecondaryOnly = true;
            }
            Check("secondary mount fires before fixed primary aligns", sawSecondaryOnly, "independent slot traverse");

            sim = new CommandSim();
            fixedGun.limitElevation = true;
            fixedGun.minElevationRad = 0f;
            fixedGun.maxElevationRad = 0.5f;
            fixedGun.elevationRadS = 2f;
            id = sim.SpawnTank(50.5f, 50.5f, 0, new[] { fixedGun, browning });
            sim.book.SetAttackGround(id, 65.5f, 50.5f);
            var sawSecondary = false;
            var sawPrimary = false;
            for (var i = 0; i < 20; i++)
            {
                sim.Tick(Dt);
                foreach (var shot in sim.book.FiredShots)
                {
                    sawSecondary |= shot.damage == browning.damage;
                    sawPrimary |= shot.damage == fixedGun.damage;
                }
            }
            Check("depression allows only the secondary to fire below muzzle", sawSecondary && !sawPrimary,
                "shared target, different mount elevation limits");
        }

        static float DamageFromWeapon(int weaponId)
        {
            var sim = new CommandSim();
            var shooter = sim.SpawnInf(50.5f, 50.5f, 0, weaponId, damage: 6f);
            var target = sim.SpawnInf(55.5f, 50.5f, 1, 0, 17);
            sim.book.SetHoldFire(target);
            sim.book.SetChase(shooter, target);
            for (var i = 0; i < 60 && sim.firedTotal == 0; i++)
                sim.Tick(Dt);
            return 10f - sim.book.HP(target);
        }

        static FiredShot FireFromMount(float movingSigma, float speedReduction, bool moving,
            out float continuedTravel)
        {
            var sim = new CommandSim();
            var mount = new SlotArgs
            {
                damage = 1f, period = 2f, maxRange = 200f,
                traverseHalfRad = (float)Math.PI, traverseRadS = 100f,
                movingSigmaIncrease = movingSigma, firingSpeedReduction = speedReduction
            };
            var shooter = sim.SpawnTank(50.5f, 50.5f, 0, new[] { mount });
            sim.tracker.Move(shooter, 50.5f, 50.5f, (float)(Math.PI / 2));
            var target = sim.SpawnTank(150.5f, 50.5f, 1);
            sim.book.SetHoldFire(target);
            if (moving)
                sim.book.SetPriorityMove(shooter, 250.5f, 50.5f);
            else
                sim.book.SetAttackGround(shooter, 150.5f, 50.5f);
            for (var i = 0; i < 120 && sim.firedTotal == 0; i++)
                sim.Tick(Dt);
            if (sim.firedTotal == 0)
            {
                continuedTravel = 0f;
                return default(FiredShot);
            }
            var shot = sim.book.FiredShots[0];
            for (var i = 0; i < 12; i++)
                sim.Tick(Dt);
            TrackedUnit unit;
            sim.tracker.TryGet(shooter, out unit);
            continuedTravel = (unit.x - shot.ox);
            return shot;
        }

        static void ScenarioMountMovementPenalties()
        {
            float freeTravel, reducedTravel, unused;
            var free = FireFromMount(0f, 0f, true, out freeTravel);
            var penalized = FireFromMount(0.05f, 4f, true, out reducedTravel);
            Check("changing mount changes aim while moving", free.damage > 0f && penalized.damage > 0f
                && Math.Abs(free.dz - penalized.dz) > 0.001f, "same weapon and seed");
            Check("firing mount reduces carrier travel while cycling", freeTravel > reducedTravel + 0.5f
                && reducedTravel > 0f, freeTravel.ToString("F2") + " / " + reducedTravel.ToString("F2") + " m");
            var stationary = FireFromMount(0f, 0f, false, out unused);
            var stationaryWithPenalty = FireFromMount(0.05f, 4f, false, out unused);
            Check("stationary accuracy ignores moving penalty", stationary.damage > 0f
                && stationary.dx == stationaryWithPenalty.dx && stationary.dy == stationaryWithPenalty.dy
                && stationary.dz == stationaryWithPenalty.dz, "same seeded shot");
        }

        static void ScenarioWeaponProtection()
        {
            var pulse = DamageFromWeapon(17);
            var other = DamageFromWeapon(19);
            Check("protection applies only to the matching weapon", Math.Abs(other - pulse - 1f) < 0.01f,
                "protected vs other: " + pulse.ToString("F2") + " / " + other.ToString("F2"));
            Check("Pulse protection makes the median landed hit lethal",
                OrderBook.ApplyWeaponProtection(19f, 9f) == 10f
                && OrderBook.ApplyWeaponProtection(18.9f, 9f) < 10f
                && OrderBook.ApplyWeaponProtection(9.5f, 9f) == 1f,
                "9 HP flat protection and the direct-fire chip floor");
        }

        static float DistTo(OrderBook book, UnitTracker tracker, int id, float x, float z)
        {
            TrackedUnit u;
            tracker.TryGet(id, out u);
            float dx = u.x - x;
            float dz = u.z - z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        static float WrapPi(float a)
        {
            while (a > Math.PI)
                a -= (float)(Math.PI * 2.0);
            while (a <= -Math.PI)
                a += (float)(Math.PI * 2.0);
            return a;
        }

        static void ScenarioQueuedLegsRunInOrder()
        {
            Console.WriteLine("A: three queued legs run in order");
            CommandSim sim = new CommandSim();
            int id = sim.SpawnInf(50.5f, 50.5f, 0);
            sim.book.SetMove(id, 150.5f, 50.5f);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 150.5f, 150.5f);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 50.5f, 150.5f);
            Check("two legs queued", sim.book.QueuedCount(id) == 2, "count=" + sim.book.QueuedCount(id));
            float nearFirst = 999f;
            float nearSecond = 999f;
            float t = 0f;
            while (t < 400f && sim.book.GetOrder(id) != UnitOrder.Idle)
            {
                sim.Tick(Dt);
                t += Dt;
                float d1 = DistTo(sim.book, sim.tracker, id, 150.5f, 50.5f);
                if (d1 < nearFirst)
                    nearFirst = d1;
                float d2 = DistTo(sim.book, sim.tracker, id, 150.5f, 150.5f);
                if (d2 < nearSecond)
                    nearSecond = d2;
            }
            Check("queue drains to Idle", sim.book.GetOrder(id) == UnitOrder.Idle, "t=" + t.ToString("F1") + "s");
            Check("first leg visited (<3m)", nearFirst < 3f, nearFirst.ToString("F2") + "m");
            Check("second leg visited (<3m)", nearSecond < 3f, nearSecond.ToString("F2") + "m");
            Check("ends at final dest (<2.5m)", DistTo(sim.book, sim.tracker, id, 50.5f, 150.5f) < 2.5f,
                DistTo(sim.book, sim.tracker, id, 50.5f, 150.5f).ToString("F2") + "m");
        }

        static void ScenarioQueueFromIdleIssuesAtOnce()
        {
            Console.WriteLine("B: queue from Idle issues immediately");
            CommandSim sim = new CommandSim();
            int id = sim.SpawnInf(50.5f, 50.5f, 0);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 150.5f, 50.5f);
            Check("order is Move at once", sim.book.GetOrder(id) == UnitOrder.Move, sim.book.GetOrder(id).ToString());
            Check("nothing queued", sim.book.QueuedCount(id) == 0, "count=" + sim.book.QueuedCount(id));
        }

        static void ScenarioStopClearsQueue()
        {
            Console.WriteLine("C: Stop clears the queue and holds");
            CommandSim sim = new CommandSim();
            int id = sim.SpawnInf(50.5f, 50.5f, 0);
            sim.book.SetMove(id, 150.5f, 50.5f);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 150.5f, 150.5f);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 50.5f, 150.5f);
            sim.book.Stop(id);
            Check("order is Idle", sim.book.GetOrder(id) == UnitOrder.Idle, sim.book.GetOrder(id).ToString());
            Check("queue empty", sim.book.QueuedCount(id) == 0, "count=" + sim.book.QueuedCount(id));
            TrackedUnit start;
            sim.tracker.TryGet(id, out start);
            float t = 0f;
            float drift = 0f;
            while (t < 3f)
            {
                sim.Tick(Dt);
                t += Dt;
                float d = DistTo(sim.book, sim.tracker, id, start.x, start.z);
                if (d > drift)
                    drift = d;
            }
            Check("holds position (<1m)", drift < 1f, drift.ToString("F2") + "m");
        }

        static void ScenarioHoldFire()
        {
            Console.WriteLine("D: hold fire faces the enemy, never shoots");
            CommandSim sim = new CommandSim();
            int id = sim.SpawnInf(100.5f, 100.5f, 0);
            int tank = sim.SpawnTank(150f, 100f, 1);
            sim.book.SetIdle(tank);
            sim.book.SetHoldFire(id);
            TrackedUnit start;
            sim.tracker.TryGet(id, out start);
            float t = 0f;
            float drift = 0f;
            while (t < 6f)
            {
                sim.Tick(Dt);
                t += Dt;
                float d = DistTo(sim.book, sim.tracker, id, start.x, start.z);
                if (d > drift)
                    drift = d;
            }
            Check("never fires", sim.firedTotal == 0, sim.firedTotal + " shots");
            Check("never moves (<0.5m)", drift < 0.5f, drift.ToString("F2") + "m");
            Check("order still HoldFire", sim.book.GetOrder(id) == UnitOrder.HoldFire, sim.book.GetOrder(id).ToString());
            TrackedUnit u;
            sim.tracker.TryGet(id, out u);
            TrackedUnit e;
            sim.tracker.TryGet(tank, out e);
            float err = WrapPi((float)Math.Atan2(e.x - u.x, e.z - u.z) - u.yaw);
            if (err < 0f)
                err = -err;
            Check("faces the enemy (<0.2rad)", err < 0.2f, err.ToString("F3") + "rad");
        }
    }
}
