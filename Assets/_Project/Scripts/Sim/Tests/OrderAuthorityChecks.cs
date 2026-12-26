using System;
using System.IO;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;
using Sim.Runner;

namespace Sim.Tests
{
    // Unit controllability through the Sim command path (F-022): arrival on a
    // group order, sequential orders, direct-velocity override, and removal of
    // a member mid-order. Seed 1234 throughout.
    public static class OrderAuthorityChecks
    {
        private static readonly int[] Speeds = { 20000, 20000, 20000, 20000, 20000 };

        public static void Run(string csv)
        {
            var costs = new TerrainCosts(csv);
            ArrivalAndSequence(costs);
            OverrideAndRemoval(costs);
            TacticalOrderContinuation(costs);
            MixedOrderContinuation(costs);
            GameplayCommandBatch(costs);
            PresentationSnapshots();
            GameplayTargetingAndAccuracy(costs);
            GameplayMovement(new OCP.TerrainSpeedTable(csv));
            GameplayElevation();
            GameplayFlowFields();
            GameplayPortalReplay();
            GameplayCombatMemory();
            GameplayIndirectWeapons();
            GameplayAmmoPolicy();
            GameplayWeaponReplay(new OCP.TerrainSpeedTable(csv));
            Console.WriteLine("Sim order arrival, override and removal checks passed.");
        }

        private static void PresentationSnapshots()
        {
            var world = OCP.SimTerrainQueries.CreateFlatTerrainWorld(40, 40, 1234);
            var paint = new OCP.MapData(40, 40);
            paint.SetCell(8, 8, OCP.TerrainType.Road, 7);
            var surface = new OCP.SimTerrainQueries(world, 40, 40, paint);
            world.InitializeGameplay(surface);
            var snapshots = new OCP.TerrainSnapshots(world, 40, 40, paint);
            var before = snapshots.Read(8, 8);
            if (before.Elevation != 0 || before.Ground != OCP.TerrainType.Road)
                throw new InvalidOperationException("Paint overrode Sim elevation or lost the road.");
            surface.AddHull(8.5f, 8.5f, 2f);
            if (snapshots.Revision != 1 || snapshots.Read(8, 8).Elevation != 1f ||
                Math.Abs(snapshots.Rays.FirstTerrainContact(8.5f, 4, 8.5f, 0, -1, 0, 10, 40, 40) - 3) > 0.001f)
                throw new InvalidOperationException("Terrain snapshot and ground picking disagree after a revision.");
            int id = world.SpawnGameplayUnit(new OCP.SpawnArgs {
                x = 12.5f, z = 15.5f, side = 2, hp = 10000, radius = 0.5f, topY = 2f
            }, 7500);
            var unit = world.GetUnit(0);
            if (unit.Id != id || unit.Health != 7500 || unit.MaxHealth != 10000 || unit.Team != 2 ||
                unit.X != 1250 || unit.Y != 1550 || unit.IsInside || unit.IsRiding)
                throw new InvalidOperationException("Selection or health snapshot disagrees with spawn state.");
            world.ApplyGameplayExplosionDamage(id, 1000, 0);
            if (world.GetUnit(0).Health != 6500 || unit.Health != 7500 || world.GetUnit(0).MaxHealth != 10000)
                throw new InvalidOperationException("Damage did not preserve the previous snapshot and maximum HP.");
            Console.WriteLine("Terrain, ground picking, selection and health snapshots passed.");
        }

        private static void GameplayCommandBatch(TerrainCosts costs)
        {
            var world = World(costs);
            var map = new OCP.SimTerrainQueries(world, 400, 400);
            RejectTerrain(new OCP.MapData(400, 400));
            RejectTerrain(new OCP.SimTerrainQueries(World(costs), 400, 400));
            RejectTerrain(new OCP.SimTerrainQueries(world, 400, 400, new OCP.MapData(399, 400)));
            world.InitializeGameplay(map);
            var book = world.Gameplay;
            int infantry = Spawn(100f, 0, OCP.DirectFireDomain.Infantry, 0);
            int carrier = Spawn(102f, 0, OCP.DirectFireDomain.Vehicle, 1);
            int enemy = Spawn(150f, 1, OCP.DirectFireDomain.Infantry, 0, int.MaxValue);

            var rayStart = new PointCm(9000, 10000, 50);
            var rayTarget = new PointCm(9100, 10000, 50);
            var liveHit = world.TraceRay(rayStart, rayTarget);
            Require(infantry == 0 && liveHit.Object.Kind == RayTerminationKind.Unit &&
                liveHit.Object.Id == 0 && liveHit.Point.X == 9950, "gameplay ray identifies unit zero");
            Require(map.Rays.TryPickUnit(-10, 1, 100, 1, 0, 0, 120, 400, 400, out uint clicked) &&
                clicked == (uint)infantry &&
                !map.Rays.TryPickUnit(-10, 1, 100, 1, 0, 0, 100, 400, 400, out _),
                "gameplay picking enters from outside the map and obeys the finite camera range");
            Require(map.Rays.TryPickUnit(100, 700, 100, 0, -1, 0, 750, 400, 400, out clicked) &&
                clicked == (uint)infantry &&
                map.Rays.FirstTerrainContact(100, 700, 100, 0, -1, 0, 750, 400, 400) == 700 &&
                float.IsPositiveInfinity(map.Rays.FirstTerrainContact(-1, 700, 100, 0, -1, 0, 750, 400, 400)),
                "zoomed-out unit picks and terrain-only ground picks use the playable Sim surface");
            var results = world.Step(new[]
            {
                Order(0, 1, infantry, OCP.UnitOrder.AttackGround, x: 12000, y: 10000, queue: true),
                Order(0, 0, infantry, OCP.UnitOrder.AttackMove, x: 13000, y: 10000),
                Order(1, 0, infantry, OCP.UnitOrder.HoldFire),
                Order(0, 2, infantry, OCP.UnitOrder.Chase, x: carrier, queue: true),
                Order(0, 3, infantry, OCP.UnitOrder.Chase, x: enemy, queue: true)
            });
            Require(world.Tick == 1 && results[0] == CommandResult.Accepted &&
                results[1] == CommandResult.Accepted && results[2] == CommandResult.Invalid &&
                results[3] == CommandResult.Accepted && results[4] == CommandResult.WrongPlayer,
                "gameplay Step validates commands in canonical order and advances once");
            var queue = new OCP.OrderState[2];
            Require(book.GetOrder(infantry) == OCP.UnitOrder.AttackMove &&
                book.CopyQueue(infantry, queue) == 2 && queue[0].order == OCP.UnitOrder.AttackGround &&
                queue[1].order == OCP.UnitOrder.Chase && queue[1].targetId == enemy,
                "gameplay Step preserves mixed queue order");

            var restored = RoundTrip();
            Array.Clear(queue, 0, queue.Length);
            var active = restored.Gameplay.GetOrderState(infantry);
            Require(active.order == OCP.UnitOrder.AttackMove && active.destX == 130f && active.destZ == 100f &&
                restored.Gameplay.CopyQueue(infantry, queue) == 2 &&
                queue[0].order == OCP.UnitOrder.AttackGround && queue[0].attackX == 120f && queue[0].attackZ == 100f &&
                queue[1].order == OCP.UnitOrder.Chase && queue[1].targetId == enemy,
                "live checkpoint restores the active destination and mixed FIFO payloads");

            world.Step(new[] { Order(0, 0, infantry, OCP.UnitOrder.Board, x: carrier) });
            Require(book.IsInside(infantry) && book.QueuedCount(infantry) == 0,
                "Board overrides the queue and places infantry in the carrier");
            Require(map.Rays.TryPickUnit(102, 20, 100, 0, -1, 0, 30, 400, 400, out clicked) &&
                clicked == (uint)carrier, "gameplay picking ignores the passenger inside a carrier");
            restored = RoundTrip();
            Require(restored.Gameplay.IsInside(infantry), "live checkpoint restores occupied transport seats");
            var unload = new[] { new Command(0, 0, CommandKind.Unload, (uint)carrier) };
            world.Step(unload);
            Require(restored.Step(unload)[0] == CommandResult.Accepted && Hash(world) == Hash(restored),
                "restored carrier unloads the same rider to the same position");
            Require(!book.IsRiding(infantry), "Unload returns the rider to the map");
            Require(world.Step(new[] { Order(0, 0, infantry, (OCP.UnitOrder)1) })[0] == CommandResult.Invalid,
                "retired order value is rejected through Step");
            world.Step(new[] { Order(0, 0, infantry, OCP.UnitOrder.HoldFire) });
            Require(book.GetOrder(infantry) == OCP.UnitOrder.HoldFire, "Hold Fire is accepted through Step");
            world.Step(new[]
            {
                Order(0, 0, infantry, OCP.UnitOrder.Move, x: 17000, y: 10000),
                Order(0, 1, infantry, OCP.UnitOrder.PriorityMove, x: 19000, y: 10000, queue: true)
            });
            Require(book.GetOrder(infantry) == OCP.UnitOrder.Move &&
                book.QueuedCount(infantry) == 1, "Move and Priority Move use Simulation gameplay orders");
            world.Step(new[] { Order(0, 0, infantry, OCP.UnitOrder.Idle) });
            Require(book.GetOrder(infantry) == OCP.UnitOrder.Idle && book.QueuedCount(infantry) == 0,
                "Stop cancels the active Move and queued Priority Move");
            Require(book.TryGetTrackedUnit(infantry, out OCP.TrackedUnit position),
                "gameplay view exposes the registered unit position");
            var nearby = new int[world.Capacity];
            int count = world.QueryGameplayUnits(position.x, position.z, 1f, nearby);
            Require(Array.IndexOf(nearby, infantry, 0, count) >= 0,
                "gameplay spatial query sees the current tracked position");
            world.ApplyGameplayExplosionDamage(infantry, 20000, world.Tick / (float)SimMath.TickRate);
            Require(book.HP(infantry) == 80000L, "gameplay explosion damage updates the owner and its read view");

            world.ApplyGameplayExplosionDamage(infantry, 100000, world.Tick / (float)SimMath.TickRate);
            Require(!world.TraceRay(rayStart, rayTarget).Object.Equals(liveHit.Object),
                "gameplay ray immediately ignores the dead unit");
            world.Step(Array.Empty<Command>());
            Require(world.Count == 2 && !world.TryGetUnit((uint)infantry, out _) &&
                world.TryGetUnit((uint)enemy, out var survivor) && survivor.X == 15000,
                "gameplay snapshots retain stable IDs after swap removal");
            count = world.QueryGameplayUnits(150f, 100f, 1f, nearby);
            Require(count == 1 && nearby[0] == enemy, "gameplay spatial query returns the surviving ID, not its dense slot");
            var indexed = new System.Collections.Generic.List<uint>();
            world.QueryUnits(new BoundsCm(15000, 10000, 15000, 10000), indexed, out _);
            Require(indexed.Count == 1 && indexed[0] == (uint)enemy,
                "Simulation bounds queries use the live position index");

            float now = world.Tick / (float)SimMath.TickRate;
            Require(book.HP(enemy) == int.MaxValue, "gameplay health accepts the full Int32 range");
            world.ApplyGameplayExplosionDamage(enemy, 1, now);
            Require(book.HP(enemy) == int.MaxValue - 1, "damage subtracts exactly one milli-HP");
            world.ApplyGameplayExplosionDamage(enemy, int.MaxValue, now);
            Require(book.HP(enemy) == 0 && !book.IsAlive(enemy), "overkill clamps Int32 health to zero");

            world = World(costs);
            world.InitializeGameplay(new OCP.SimTerrainQueries(world, 400, 400));
            book = world.Gameplay;
            carrier = Spawn(101, 0, OCP.DirectFireDomain.Vehicle, 1);
            int rider = Spawn(104, 0, OCP.DirectFireDomain.Infantry, 0);
            int mech = world.SpawnGameplayUnit(new OCP.SpawnArgs {
                x = 102, z = 101, domain = OCP.DirectFireDomain.Vehicle, hp = 30000,
                locomotion = OCP.LocomotionClass.Walker, foldsIntoTwoSeats = true,
                radius = .75f, topY = 3f, topSpeed = 3.3333333f, rotRadS = MathF.PI / 2 });
            int pair = Spawn(103, 0, OCP.DirectFireDomain.Vehicle, 2);
            world.Step(new[] { Order(0, 0, mech, OCP.UnitOrder.Board, x: carrier) });
            Require(!book.IsRiding(mech), "one seat cannot hold a folded mech");
            restored = RoundTrip();
            var board = new[] { Order(0, 0, mech, OCP.UnitOrder.Board, x: pair) };
            world.Step(board);
            restored.Step(board);
            Require(book.IsInside(mech) && Hash(world) == Hash(restored), "folding survives checkpoint");
            world.Step(new[] { Order(0, 0, rider, OCP.UnitOrder.Board, x: pair) });
            Require(!book.IsRiding(rider), "folded mech reserves both seats");
            world.Step(new[] { new Command(0, 0, CommandKind.Unload, (uint)pair) });
            Require(!book.IsRiding(mech), "folded mech exits");
            world.Step(board);
            for (int tick = 0; tick < 6 * SimMath.TickRate && !book.IsRiding(mech); tick++)
                world.Step(Array.Empty<Command>());
            Require(book.IsInside(mech), "both seats released on unload");

            Simulation RoundTrip()
            {
                using var checkpoint = new MemoryStream();
                world.WriteCheckpoint(checkpoint);
                checkpoint.Position = 0;
                var copy = Simulation.ReadCheckpoint(checkpoint, world.BaseTerrain);
                Require(Hash(world) == Hash(copy), "live checkpoint round trip preserves the exact state hash");
                return copy;
            }

            void RejectTerrain(OCP.ITerrainQueries invalidMap)
            {
                try
                {
                    world.InitializeGameplay(invalidMap);
                }
                catch (ArgumentException)
                {
                    return;
                }
                throw new InvalidOperationException("Gameplay accepted a terrain binding it cannot restore.");
            }

            int Spawn(float x, int side, OCP.DirectFireDomain domain, int seats, int? initialHealth = null)
            {
                return world.SpawnGameplayUnit(new OCP.SpawnArgs
                {
                    x = x, z = 100f, side = side, domain = domain, hp = 100000,
                    topSpeed = 2f, radius = 0.5f, topY = 2f, internalSpots = seats
                }, initialHealth);
            }

            static Command Order(byte player, uint sequence, int unit, OCP.UnitOrder order,
                int x = 0, int y = 0, bool queue = false) =>
                new Command(player, sequence, CommandKind.GameplayOrder, (uint)unit, x, y,
                    queue ? 1 : 0, (ushort)order);
        }

        private static void GameplayTargetingAndAccuracy(TerrainCosts costs)
        {
            var right = Fire(false, false, 1f, rightM: .585f);
            Require(MathF.Abs(right.ox - 100.585f) <= .001f && right.dx < 0,
                "right arm fires from its own pivot toward the target");
            var inside = Fire(true, false, 1f, vehicleX: 160f, vehicleHeight: 79f);
            var outside = Fire(true, false, 1f, vehicleX: 160f, vehicleHeight: 81f);
            Require(inside.dx > 0.5f && outside.dz > 0.99f,
                "100 m range admits preferred vehicle 60 m across and 79 m up but excludes it at 81 m up");
            var elevated = Fire(false, false, 1f, vehicleX: 130f, vehicleHeight: 30f);
            Require(elevated.dz > 0.99f, "40 m level infantry outranks a vehicle 30 m across and 30 m up");
            var nearest = Fire(preferVehicles: false, chase: false, authoredAccuracy: 1f);
            var preferred = Fire(preferVehicles: true, chase: false, authoredAccuracy: 1f);
            var fallback = Fire(preferVehicles: true, chase: false, authoredAccuracy: 1f, vehicleX: 201f);
            var ordered = Fire(preferVehicles: true, chase: true, authoredAccuracy: 1f);
            Require(nearest.dz > 0.99f && preferred.dx > 0.99f && fallback.dz > 0.99f && ordered.dz > 0.99f,
                "gameplay firing uses nearest enemy, vehicle preference, and explicit chase override");

            var authored = Fire(preferVehicles: false, chase: false, authoredAccuracy: 0.34f);
            var calibrated = Fire(preferVehicles: false, chase: false, authoredAccuracy: null);
            Require(authored.dx == calibrated.dx && authored.dy == calibrated.dy && authored.dz == calibrated.dz
                && (authored.dx != nearest.dx || authored.dy != nearest.dy),
                "gameplay spawn calibrates authored accuracy to the existing seeded spread");

            OCP.FiredShot Fire(bool preferVehicles, bool chase, float? authoredAccuracy, float vehicleX = 160f, float rightM = 0f, float vehicleHeight = 0f)
            {
                var world = World(costs);
                world.InitializeGameplay(new OCP.SimTerrainQueries(world, 400, 400));
                var weapon = new OCP.SlotArgs
                {
                    damage = 1000, period = 10f, maxRange = 100f,
                    accuracy1m2At500M = authoredAccuracy,
                    sigma = authoredAccuracy.HasValue ? 0f : OCP.DirectAim.SigmaFromAccuracy(0.34f),
                    muzzleRightM = rightM, avoidInfantry = preferVehicles, traverseHalfRad = MathF.PI, traverseRadS = 100f
                };
                int shooter = Spawn(100f, 100f, 0, OCP.DirectFireDomain.Infantry, new[] { weapon });
                Spawn(103f, 110f, 0, OCP.DirectFireDomain.Infantry);
                int infantry = Spawn(100f, 140f, 1, OCP.DirectFireDomain.Infantry);
                Spawn(vehicleX, 100f, 1, OCP.DirectFireDomain.Vehicle, height: vehicleHeight);
                world.Step(chase
                    ? new[] { new Command(0, 0, CommandKind.GameplayOrder, (uint)shooter,
                        infantry, type: (ushort)OCP.UnitOrder.Chase) }
                    : Array.Empty<Command>());
                Require(world.Gameplay.FiredShots.Count == 1, "gameplay target selection fires one shot");
                var fired = world.Gameplay.FiredShots[0];
                Require(fired.shooterId == shooter && fired.weaponSlot == 0, "shot identifies firing mount");
                return fired;

                int Spawn(float x, float z, int side, OCP.DirectFireDomain domain, OCP.SlotArgs[] slots = null, float height = 0f) =>
                    world.SpawnGameplayUnit(new OCP.SpawnArgs
                    {
                        x = x, z = z, side = side, domain = domain, hp = 100000,
                        airClass = height > 0 ? OCP.AirMovementClass.BasicHelo : OCP.AirMovementClass.None,
                        spawnAltM = height, radius = 0.5f, topY = 2f, slots = slots
                    });
            }
        }

        private static void GameplayMovement(OCP.TerrainSpeedTable speeds)
        {
            const float east = MathF.PI / 2f;
            const float tolerance = 0.0001f;
            var world = Course(OCP.TerrainType.Road, east);
            world.Step(new[] { Order(OCP.UnitOrder.Move, 20000, 10000) });
            CheckX(world, 100.01f, "forward acceleration on the first tick");
            world.Step(Array.Empty<Command>());
            CheckX(world, 100.04f, "forward acceleration on the second tick");
            world.Step(new[] { Order(OCP.UnitOrder.Idle) });
            CheckX(world, 100.07f, "Stop brakes before reaching zero speed");
            for (int tick = 0; tick < 8; tick++)
                world.Step(Array.Empty<Command>());
            CheckX(world, 100.12f, "braking stops the unit after its stopping distance");

            var turning = Course(OCP.TerrainType.Road, 0f);
            turning.Step(new[] { Order(OCP.UnitOrder.Move, 20000, 10000) });
            Require(turning.Gameplay.TryGetTrackedUnit(0, out var unit)
                && Math.Abs(unit.yaw - 0.1f) < tolerance && unit.x == 100f && unit.z == 100f,
                "Simulation limits pivot turn rate and holds translation while turning");

            var reverse = Course(OCP.TerrainType.Road, east);
            reverse.Step(new[] { Order(OCP.UnitOrder.Move, 9000, 10000) });
            CheckX(reverse, 100f, "sub-centimeter reverse motion carries across ticks");
            reverse.Step(Array.Empty<Command>());
            CheckX(reverse, 99.98f, "short reverse move accumulates displacement");
            Require(reverse.Gameplay.TryGetTrackedUnit(0, out unit) && Math.Abs(unit.yaw - east) < tolerance,
                "reverse movement preserves hull facing");

            var water = Course(OCP.TerrainType.Water1m, east);
            water.Step(new[] { Order(OCP.UnitOrder.Move, 20000, 10000) });
            CheckX(water, 100f, "shallow water scales wheeled acceleration");
            water.Step(Array.Empty<Command>());
            CheckX(water, 100.01f, "shallow water preserves both ticks of displacement");
            for (int tick = 2; tick < 40; tick++)
                water.Step(Array.Empty<Command>());
            Require(water.Gameplay.TryGetTrackedUnit(0, out var previous), "water course has a tracked unit");
            water.Step(Array.Empty<Command>());
            Require(water.Gameplay.TryGetTrackedUnit(0, out unit)
                && Math.Abs(unit.x - previous.x - 0.1f) < tolerance,
                "shallow water limits wheeled top speed to 25%");

            var queue = Course(OCP.TerrainType.Road, east);
            queue.Step(new[] { Order(OCP.UnitOrder.Move, 10400, 10000),
                new Command(0, 1, CommandKind.GameplayOrder, 0, 11000, 10000,
                    z: 1, type: (ushort)OCP.UnitOrder.PriorityMove) });
            for (int tick = 1; tick < 100 && queue.Gameplay.GetOrder(0) != OCP.UnitOrder.Idle; tick++)
                queue.Step(Array.Empty<Command>());
            Require(queue.Gameplay.GetOrder(0) == OCP.UnitOrder.Idle && queue.Gameplay.QueuedCount(0) == 0
                && queue.Gameplay.TryGetTrackedUnit(0, out unit)
                && Math.Abs(unit.x - 110f) <= Simulation.GameplayUnits.ArrivalM,
                "gameplay movement completes the queued leg and brakes to Idle");
            Require(queue.TryGetUnit(0, out var arrived), "queued arrival has a snapshot");
            for (int tick = 0; tick < 10; tick++)
                queue.Step(Array.Empty<Command>());
            Require(queue.TryGetUnit(0, out var stopped) && stopped.X == arrived.X && stopped.Y == arrived.Y,
                "queued arrival leaves no residual translation over ten idle ticks");
            Console.WriteLine("Gameplay movement verified acceleration, braking, turning, reverse, terrain speed, and queued arrival.");

            Simulation Course(OCP.TerrainType ground, float yaw)
            {
                var field = OCP.SimTerrainQueries.FlatHeightfield(400, 400);
                var sim = new Simulation(1, field.WidthCm, field.HeightCm, 1234,
                    new[] { new UnitType(100, 100, 200, 10) }, field);
                var paint = new OCP.MapData(400, 400);
                paint.FillRect(0, 0, 399, 399, ground, 0);
                sim.InitializeGameplay(new OCP.SimTerrainQueries(sim, 400, 400, paint), speeds);
                sim.SpawnGameplayUnit(new OCP.SpawnArgs
                {
                    x = 100f, z = 100f, yaw = yaw, hp = 10000, radius = 0.5f, topY = 2f,
                    domain = OCP.DirectFireDomain.Vehicle, locomotion = OCP.LocomotionClass.Wheeled,
                    topSpeed = 4f, reverseSpeed = 2f, reverseMoveDistance = 15f,
                    forwardAcceleration = 2f, reverseAcceleration = 1f, braking = 1f, rotRadS = 1f
                });
                return sim;
            }

            static Command Order(OCP.UnitOrder kind, int x = 0, int z = 0) =>
                new Command(0, 0, CommandKind.GameplayOrder, 0, x, z, type: (ushort)kind);

            void CheckX(Simulation sim, float expected, string message)
            {
                Require(sim.Gameplay.TryGetTrackedUnit(0, out var position)
                    && Math.Abs(position.x - expected) < tolerance, message + " (x=" + position.x + ")");
                Require(sim.TryGetUnit(0, out var snapshot) &&
                    snapshot.X == (int)Math.Round(expected * 100d) && snapshot.Y == 10000 && snapshot.Z == 0,
                    "the gameplay view reads the same centimeter position as the Simulation snapshot");
            }
        }

        private static void GameplayElevation()
        {
            var world = OCP.SimTerrainQueries.CreateFlatTerrainWorld(400, 400, 1234);
            world.InitializeGameplay(new OCP.SimTerrainQueries(world, 400, 400));
            int id = world.SpawnGameplayUnit(new OCP.SpawnArgs
            {
                x = 100.004f, z = 100.006f, hp = 10000, radius = 0.5f,
                topY = 2f, locomotion = OCP.LocomotionClass.Leg
            });
            Require(world.TryGetUnit((uint)id, out var unit) &&
                unit.X == 10000 && unit.Y == 10001 && unit.Z == 0, "gameplay spawn rounds to centimeter coordinates");

            var rise = new SurfacePatch(1, FeatureKind.Berm, 0, 0, SurfaceFlags.None,
                9500, 9500, 10500, 10500, 500, new[] { 0, 0, 0, 0, 300, 0, 0, 0, 0 });
            world.Step(Array.Empty<Command>(), new[] { rise }, out bool placed);
            Require(placed && world.GetUnit(0).Z == 10, "gameplay infantry climbs 10 cm on the construction tick");
            for (int tick = 0; tick < 4; tick++)
                world.Step(Array.Empty<Command>());
            Require(world.GetUnit(0).Z == 50 && world.Gameplay.BaseY(id) == 0.5f,
                "gameplay view exposes the same elevation as the native registry");
        }

        private static void GameplayFlowFields()
        {
            var first = Course();
            var second = Course();
            var moves = new[]
            {
                new Command(0, 0, CommandKind.GameplayOrder, 0, 8500, 4500, type: (ushort)OCP.UnitOrder.Move),
                new Command(0, 1, CommandKind.GameplayOrder, 1, 9500, 5500, type: (ushort)OCP.UnitOrder.PriorityMove)
            };
            first.Step(moves);
            second.Step(moves);
            for (int tick = 0; tick < 450; tick++)
            {
                first.Step(Array.Empty<Command>());
                second.Step(Array.Empty<Command>());
                for (int id = 0; id < moves.Length; id++)
                {
                    Require(first.Gameplay.TryGetTrackedUnit(id, out var a), "flow unit remains tracked");
                    Require(second.Gameplay.TryGetTrackedUnit(id, out var b) &&
                        a.x == b.x && a.z == b.z && a.yaw == b.yaw, "flow movement repeats exactly");
                    Require(a.x < 50f || a.x >= 60f || a.z >= 70f, "flow detours around impassable terrain");
                }
            }
            for (int id = 0; id < moves.Length; id++)
            {
                Require(first.Gameplay.TryGetTrackedUnit(id, out var unit), "arrived flow unit remains tracked");
                float dx = unit.x - moves[id].X / 100f, dz = unit.z - moves[id].Y / 100f;
                var order = first.Gameplay.GetOrder(id);
                Require((order == OCP.UnitOrder.Idle || order == OCP.UnitOrder.HoldFire) && dx * dx + dz * dz <= 4f,
                    "units with distinct flow destinations arrive within 2 m");
            }

            var edited = Course();
            edited.Step(moves);
            Require(edited.Gameplay.TryGetTrackedUnit(0, out var before), "open route starts moving");
            var closure = new SurfacePatch(1, FeatureKind.Obstacle, 0, 0, SurfaceFlags.BlocksMovement,
                5000, 7000, 6000, 12000, 500, new int[33]);
            edited.Step(Array.Empty<Command>(), new[] { closure }, out bool placed);
            Require(placed, "construction closes the remaining passage");
            for (int tick = 0; tick < 30; tick++)
                edited.Step(Array.Empty<Command>());
            Require(edited.Gameplay.TryGetTrackedUnit(0, out var after) &&
                after.x == before.x && after.z == before.z &&
                edited.Gameplay.GetOrder(0) == OCP.UnitOrder.Move,
                "construction invalidates the cached flow and an unreachable Move holds position");
            Console.WriteLine("Gameplay flow fields verified concurrent detours and construction invalidation.");

            static Simulation Course()
            {
                var world = OCP.SimTerrainQueries.CreateFlatTerrainWorld(120, 120, 1234, 2, null);
                var paint = new OCP.MapData(120, 120);
                paint.FillRect(50, 0, 59, 69, OCP.TerrainType.Impassable, 0);
                world.InitializeGameplay(new OCP.SimTerrainQueries(world, 120, 120, paint));
                for (int id = 0; id < 2; id++)
                    world.SpawnGameplayUnit(new OCP.SpawnArgs
                    {
                        x = 25f - 10f * id, z = 45f + 10f * id, hp = 10000,
                        radius = 0.5f, topY = 2f, topSpeed = 5f, rotRadS = 40f
                    });
                return world;
            }
        }

        private static void GameplayPortalReplay()
        {
            var world = OCP.SimTerrainQueries.CreateFlatTerrainWorld(1100, 120, 1234, 2, null);
            var paint = new OCP.MapData(1100, 120);
            paint.FillRect(990, 0, 1009, 69, OCP.TerrainType.Impassable, 0);
            world.InitializeGameplay(new OCP.SimTerrainQueries(world, 1100, 120, paint));
            for (int i = 0; i < 2; i++)
                world.SpawnGameplayUnit(new OCP.SpawnArgs
                {
                    x = 965f, z = 45f, hp = 10000, radius = 1f, topY = 2f,
                    topSpeed = 5f, rotRadS = 40f, forwardAcceleration = 3f, braking = 4f
                });
            world.Step(Array.Empty<Command>());
            Require(world.GetUnit(0).X == 96500 && world.GetUnit(1).X == 96500,
                "overlapping idle units receive no legacy separation push");
            world.Step(new[] { new Command(0, 0, CommandKind.GameplayOrder, 0, 104500, 4500,
                type: (ushort)OCP.UnitOrder.Move) });
            using var state = new MemoryStream();
            world.WriteCheckpoint(state);
            state.Position = 0;
            var copy = Simulation.ReadCheckpoint(state, world.BaseTerrain, null, paint, null);
            for (int tick = 0; tick < 400; tick++)
            {
                world.Step(Array.Empty<Command>());
                copy.Step(Array.Empty<Command>());
                var unit = world.GetUnit(0);
                Require(unit.X < 99000 || unit.X >= 101000 || unit.Y >= 7000,
                    "regional steering avoids the blocked tile boundary");
                Require(unit.X == copy.GetUnit(0).X && unit.Y == copy.GetUnit(0).Y,
                    "regional steering replays centimeter positions exactly");
            }
            var end = world.GetUnit(0);
            long dx = end.X - 104500, dy = end.Y - 4500;
            var arrival = world.Gameplay.GetOrder(0);
            Require((arrival == OCP.UnitOrder.Idle || arrival == OCP.UnitOrder.HoldFire) && dx * dx + dy * dy <= 200L * 200 &&
                Hash(world) == Hash(copy), "detour crosses the region portal and replays to the same final hash");
        }

        private static void GameplayCombatMemory()
        {
            var memory = new Simulation.GameplayCombatMemory(3);
            memory.ResetUnit(0, OCP.DirectFireDomain.Vehicle);
            memory.ResetUnit(1, OCP.DirectFireDomain.Vehicle);
            memory.ResetUnit(2, OCP.DirectFireDomain.Infantry);

            Require(memory.RecordHit(0, 0, 0, 1000) == 1000 &&
                !memory.WouldFlank(0, 100, 0, 1000) &&
                memory.WouldFlank(0, 10000, 1000, 0) &&
                memory.RecordHit(0, 10000, 1000, 0) == 1500 &&
                !memory.WouldFlank(0, 10001, 1000, 0), "flank history includes 10 seconds exactly and then expires");
            Require(!memory.WouldFlank(1, 10000, 1000, 0) &&
                memory.RecordHit(2, 0, 0, 1000) == 1000 &&
                memory.RecordHit(2, 100, 1000, 0) == 1000, "flank history is per vehicle and excludes infantry");

            memory.NoteGround(0, 2000, 1000000L);
            memory.NoteGround(0, 1800, 2000000L);
            memory.NoteGround(0, 2399, 3000000L);
            Require(!memory.IsCrested(0, 3000000L), "climb below 6 m keeps elevation benefits");
            memory.NoteGround(0, 2400, 4000000L);
            Require(memory.IsCrested(0, 4000000L) && memory.IsCrested(0, 13990000L) &&
                !memory.IsCrested(0, 14000000L) && !memory.IsCrested(1, 4000000L), "crest uses the unit's recent low for 10 seconds");
            memory.NoteGround(0, 3000, 8000000L);
            Require(memory.IsCrested(0, 14000000L) && !memory.IsCrested(0, 18000000L), "another 6 m climb refreshes the crest timer");

            memory.ResetUnit(0, OCP.DirectFireDomain.Vehicle);
            Require(!memory.IsCrested(0, 10000000L) && !memory.WouldFlank(0, 10001, 0, 1000),
                "unit registration resets both histories");
            Console.WriteLine("Gameplay flank and crest memory boundaries passed.");
        }

        private static void GameplayIndirectWeapons()
        {
            var world = OCP.SimTerrainQueries.CreateFlatTerrainWorld(400, 400, 1234, 2, null);
            world.InitializeGameplay(new OCP.SimTerrainQueries(world, 400, 400));
            int shooter = world.SpawnGameplayUnit(new OCP.SpawnArgs
            {
                x = 100f, z = 100f, hp = 100000, topY = 2f, radius = 0.5f, indirectRange = 200f
            });
            int target = world.SpawnGameplayUnit(new OCP.SpawnArgs
            {
                x = 200f, z = 100f, side = 1, hp = 100000, topY = 2f, radius = 0.5f
            });
            // Near wall 2 m from the ordered point, center beyond the 25 m search radius.
            world.RegisterGameplayBuilding(new Occluder(7, new PointCm(19900, 10200, 0),
                new PointCm(20100, 17000, 300), SurfaceFlags.BlocksRays), 100000, 0, 0);
            world.InstallIndirectWeapon(shooter, 0, new IndirectWeaponSettings
            {
                RangeMm = 200000, RapidMs = 300, ExponentQ30 = SimFixed.OneQ30, AspectQ30 = SimFixed.OneQ30,
                LethalUm = 1000000, CasualtyUm = 5000000,
                BlastMhp = 20000, FragMhp = 20000
            }, 2);
            world.Step(new[] { new Command(0, 0, CommandKind.GameplayOrder, (uint)shooter,
                20000, 10000, type: (ushort)OCP.UnitOrder.AttackGround) });
            Require(world.IndirectLaunches.Count == 1 && world.IndirectAmmo(shooter, 0) == 1,
                "Attack Ground launches and spends one round inside Simulation.Step");
            var first = world.IndirectLaunches[0];
            Require(first.FiredAtMs == 100 && first.Impact.X == 200000 && first.Impact.Y == 100000,
                "zero-dispersion indirect launch records the ordered point");
            for (int tick = 2; tick <= 80; tick++)
            {
                world.Step(Array.Empty<Command>());
                Require(world.IndirectLaunches.Count == (tick == 4 ? 1 : 0), "indirect cadence is 300 ms with two rounds");
                if (tick * 100L < first.FiredAtMs + first.DurationMs)
                    Require(world.Gameplay.HP(target) == 100000, "indirect rounds deal damage only at impact");
            }
            Require(world.IndirectLaunchCount == 2 && world.IndirectImpactCount == 2 &&
                world.IndirectAmmo(shooter, 0) == 0 && world.Gameplay.HP(target) < 100000,
                "Simulation owns ammo exhaustion, in-flight timing, and damage");
            Require(world.BuildingHealthMhp(7) < 100000, "indirect order reaches a distant building center via the near wall");
            Console.WriteLine("Gameplay indirect cadence, in-flight rounds, and unit and building damage passed.");
        }

        private static void GameplayAmmoPolicy()
        {
            foreach (var order in new[] { OCP.UnitOrder.Idle, OCP.UnitOrder.AttackMove, OCP.UnitOrder.PriorityMove,
                OCP.UnitOrder.Move, OCP.UnitOrder.HoldFire, OCP.UnitOrder.Chase, OCP.UnitOrder.AttackGround })
            foreach (bool save in new[] { false, true })
            {
                var world = OCP.SimTerrainQueries.CreateFlatTerrainWorld(400, 400, 1234, 3, null);
                world.InitializeGameplay(new OCP.SimTerrainQueries(world, 400, 400));
                int gun = world.SpawnGameplayUnit(new OCP.SpawnArgs
                    { x = 100, z = 100, hp = 100000, radius = 1, topY = 2, indirectRange = 200 });
                int enemy = world.SpawnGameplayUnit(new OCP.SpawnArgs
                    { x = 150, z = 100, side = 1, hp = 100000, radius = 1, topY = 2 });
                world.SpawnGameplayUnit(new OCP.SpawnArgs
                    { x = 120, z = 100, hp = 100000, radius = 1, topY = 2 });
                world.InstallIndirectWeapon(gun, 0, new IndirectWeaponSettings
                {
                    RangeMm = 200000, RapidMs = 300, ExponentQ30 = SimFixed.OneQ30,
                    LethalUm = 1000000, CasualtyUm = 5000000, BlastMhp = 20000, FragMhp = 20000
                }, 2);

                var results = world.Step(new[]
                {
                    new Command(0, 0, CommandKind.SetAmmoPolicy, (uint)gun, x: save ? 1 : 0),
                    new Command(0, 1, CommandKind.GameplayOrder, (uint)gun,
                        order == OCP.UnitOrder.Chase ? enemy : 15000, 10000, type: (ushort)order)
                });
                bool automatic = order == OCP.UnitOrder.Idle || order == OCP.UnitOrder.PriorityMove;
                bool expected = order == OCP.UnitOrder.Chase || order == OCP.UnitOrder.AttackGround ||
                    order == OCP.UnitOrder.AttackMove || (automatic && !save);
                Require(results[0] == CommandResult.Accepted && results[1] == CommandResult.Accepted,
                    "policy and order use authoritative commands");
                Require(world.IndirectLaunches.Count == (expected ? 1 : 0) &&
                    world.IndirectAmmo(gun, 0) == (expected ? 1 : 2), $"ammo policy for {order}, save={save}");
                if (automatic || order == OCP.UnitOrder.AttackMove)
                {
                    bool aimed = world.TryReadIndirectAim(gun, 0, out var aim);
                    Require(aimed == expected && (!aimed || aim.Aim.X == 150000),
                        $"retained visual aim for {order}, save={save}");
                }
                if (expected)
                    Require(world.IndirectLaunches[0].Impact.X == 150000 && world.IndirectLaunches[0].IsGroundBurst,
                        "ammo acquisition ignores closer friendlies and reports a ground burst");
                using var state = new MemoryStream();
                world.WriteCheckpoint(state);
                state.Position = 0;
                var restored = Simulation.ReadCheckpoint(state, world.BaseTerrain);
                Require(restored.SavesAmmo(gun) == save && Hash(world) == Hash(restored),
                    "ammo policy survives save and restore");
            }
            Console.WriteLine("Ammo policy passed across all seven tested orders and checkpoint restore.");
        }

        private static void GameplayWeaponReplay(OCP.TerrainSpeedTable speeds)
        {
            var world = OCP.SimTerrainQueries.CreateFlatTerrainWorld(400, 400, 1234, 3, null);
            var paint = new OCP.MapData(400, 400);
            world.InitializeGameplay(new OCP.SimTerrainQueries(world, 400, 400, paint), speeds);
            int gun = world.SpawnGameplayUnit(new OCP.SpawnArgs
            {
                x = 140f, z = 100f, hp = int.MaxValue, topY = 2f, radius = 0.5f, yaw = MathF.PI / 2f,
                slots = new[] { new OCP.SlotArgs
                {
                    maxRange = 100f, period = 0.75f, damage = 4000, sigma = 0.001f,
                    traverseHalfRad = MathF.PI, traverseRadS = 1f, limitElevation = true,
                    minElevationRad = -0.2f, maxElevationRad = 0.2f, elevationRadS = 0.2f
                } }
            });
            int mortar = world.SpawnGameplayUnit(new OCP.SpawnArgs
            {
                x = 100f, z = 100f, hp = 100000, topY = 2f, radius = 0.5f, indirectRange = 200f
            });
            int target = world.SpawnGameplayUnit(new OCP.SpawnArgs
            {
                x = 200f, z = 100f, side = 1, hp = int.MaxValue, topY = 2f, radius = 0.5f,
                domain = OCP.DirectFireDomain.Vehicle
            });
            world.InstallIndirectWeapon(mortar, 0, new IndirectWeaponSettings
            {
                RangeMm = 200000, RapidMs = 500, MinCepMm = 100, MaxCepMm = 100,
                LaunchSpeedMmPerSecond = 250000, ExplosiveYieldGrams = 950,
                AspectQ30 = SimFixed.OneQ30, ExponentQ30 = SimFixed.OneQ30,
                LethalUm = 1000000, CasualtyUm = 5000000,
                BlastMhp = 20000, FragMhp = 20000
            }, 3);
            var header = new MatchHeader(1, SimMath.TickRate, world.Seed, "weapon-checkpoint", "map", "units", "gameplay");
            using var bytes = new MemoryStream();
            int directShots = 0;
            byte[] checkpointHash = null;
            using (var recorder = new ReplayRecorder(bytes, world, header))
            {
                for (int tick = 1; tick <= 660; tick++)
                {
                    recorder.Step(tick == 1
                        ? new[] { new Command(0, 0, CommandKind.SetAmmoPolicy, (uint)mortar, x: 1) }
                        : tick == 595 ? new[]
                    {
                        new Command(0, 0, CommandKind.GameplayOrder, (uint)mortar, target,
                            type: (ushort)OCP.UnitOrder.Chase),
                        new Command(0, 1, CommandKind.GameplayOrder, (uint)mortar, 11000, 12000,
                            z: 1, type: (ushort)OCP.UnitOrder.PriorityMove)
                    } : Array.Empty<Command>());
                    directShots += world.Gameplay.FiredShots.Count;
                    if (tick == 600)
                    {
                        Require(world.IndirectLaunchCount == 2 && world.IndirectImpactCount == 0 &&
                            world.IndirectAmmo(mortar, 0) == 1, "replay checkpoint captures an active cadence and two rounds in flight");
                        checkpointHash = world.ComputeStateHash();
                    }
                }
            }
            bytes.Position = 0;
            using var replay = new ReplayReader(bytes, header, world.BaseTerrain, null, paint, speeds);
            replay.VerifyContinuously();
            var restored = replay.Seek(600);
            var queue = new OCP.OrderState[1];
            Require(restored.Gameplay.GetOrderState(mortar).targetId == target &&
                restored.Gameplay.GetOrder(mortar) == OCP.UnitOrder.Chase &&
                restored.Gameplay.CopyQueue(mortar, queue) == 1 && queue[0].order == OCP.UnitOrder.PriorityMove &&
                queue[0].destX == 110f && queue[0].destZ == 120f,
                "replay seek restores the live Chase and queued Priority Move");
            Require(restored.ComputeStateHash().AsSpan().SequenceEqual(checkpointHash) &&
                restored.Gameplay.VisualMountYaw(gun, 0, MathF.PI / 2f) == world.Gameplay.VisualMountYaw(gun, 0, MathF.PI / 2f),
                "replay restores the active direct mount and integer weapon state");
            var final = replay.Seek(660);
            Require(directShots == 17 && final.IndirectLaunchCount == 3 && final.IndirectImpactCount == 3 &&
                final.IndirectAmmo(mortar, 0) == 0 && final.IndirectAmmoCapacity(mortar, 0) == 3 &&
                final.Gameplay.HP(target) == world.Gameplay.HP(target) &&
                world.FindFirstDifference(final) == null, "replay seek matches the live weapons and target damage");
            Console.WriteLine("Gameplay weapon replay and in-flight checkpoint continuation passed.");
        }

        private static void MixedOrderContinuation(TerrainCosts costs)
        {
            var world = World(costs);
            world.Step(new[]
            {
                new Command(0, 0, CommandKind.Spawn, x: 10000, y: 10000),
                new Command(1, 0, CommandKind.Spawn, x: 13000, y: 10000),
                new Command(1, 1, CommandKind.Spawn, x: 14000, y: 10000)
            });
            using var replay = new MemoryStream();
            var header = new MatchHeader(1, SimMath.TickRate, world.Seed, "orders", "ground", "units", "navigation");
            using (var recorder = new ReplayRecorder(replay, world, header))
            {
                recorder.Step(new[]
                {
                    new Command(0, 0, CommandKind.DirectMove, 1, x: 10800, y: 10000),
                    Command.QueueChase(0, 1, 1, 2, 300),
                    new Command(0, 2, CommandKind.QueueDirectMove, 1, x: 15500, y: 10000),
                    Command.QueueChase(0, 3, 1, 3, 300),
                    new Command(0, 4, CommandKind.QueueDirectMove, 1, x: 17000, y: 10000)
                });
                Require(world.TryGetDirectTarget(1, out int destination, out _) && destination == 10800,
                    "mixed queue leaves the first Move in control");
                for (int tick = 0; tick < 10; tick++) recorder.Step(Array.Empty<Command>());
                Require(world.TryGetTacticalOrder(1, out TacticalOrder chase) && chase.Target == 2,
                    "arrival activates the queued Chase");
                recorder.Step(new[] { new Command(1, 0, CommandKind.Remove, 3) });
                using var state = new MemoryStream();
                world.WriteCheckpoint(state);
                state.Position = 0;
                var restored = Simulation.ReadCheckpoint(state, world.BaseTerrain, Binding(costs));
                Require(world.FindFirstDifference(restored) == null && Hash(world) == Hash(restored),
                    "checkpoint preserves a mixed queue with a removed target");
                var remove = new[] { new Command(1, 0, CommandKind.Remove, 2) };
                recorder.Step(remove);
                restored.Step(remove);
                Require(world.TryGetDirectTarget(1, out destination, out _) && destination == 15500,
                    "Chase target removal activates the next Move");
                for (int tick = 0; tick < 40; tick++)
                {
                    recorder.Step(Array.Empty<Command>());
                    restored.Step(Array.Empty<Command>());
                }
                Require(world.TryGetUnit(1, out UnitSnapshot unit) && unit.X >= 16800 &&
                    world.RemainingDirectLegs(1) == 0 && Hash(world) == Hash(restored),
                    "the queue skips the missing Chase target and completes the last Move");
                recorder.Step(new[] { new Command(1, 0, CommandKind.Spawn, x: 19000, y: 10000) });
                recorder.Step(new[]
                {
                    Command.QueueChase(0, 0, 1, 4, 300),
                    new Command(0, 1, CommandKind.QueueDirectMove, 1, x: 18000, y: 10000),
                    new Command(0, 2, CommandKind.Stop, 1)
                });
                recorder.Step(new[] { new Command(1, 0, CommandKind.Remove, 4) });
                Require(!world.TryGetTacticalOrder(1, out _) && world.RemainingDirectLegs(1) == 0,
                    "Stop clears both the active Chase and its queued Move");
            }
            replay.Position = 0;
            using var reader = new ReplayReader(replay, header, world.BaseTerrain, Binding(costs));
            reader.VerifyContinuously();
            Require(Hash(reader.Seek(world.Tick)) == Hash(world), "mixed orders survive replay seek");
        }

        private static void TacticalOrderContinuation(TerrainCosts costs)
        {
            var world = World(costs);
            world.Step(new[]
            {
                new Command(0, 0, CommandKind.Spawn, x: 10000, y: 10000),
                new Command(0, 1, CommandKind.Spawn, x: 10000, y: 12000),
                new Command(1, 0, CommandKind.Spawn, x: 11600, y: 10000)
            });
            var results = world.Step(new[]
            {
                Command.Chase(0, 0, 1, 3, 300),
                new Command(0, 1, CommandKind.DirectMove, 2, x: 14000, y: 12000),
                new Command(0, 2, CommandKind.QueueDirectMove, 2, x: 16000, y: 12000),
                new Command(1, 0, CommandKind.HoldFire, 1)
            });
            Require(results[0] == CommandResult.Accepted && results[3] == CommandResult.WrongPlayer,
                "chase accepts an enemy and rejects overrides from another player");
            Require(world.TryGetUnit(1, out UnitSnapshot moving) && moving.X > 10000,
                "chase advances toward the target");

            using var checkpoint = new MemoryStream();
            world.WriteCheckpoint(checkpoint);
            checkpoint.Position = 0;
            var restored = Simulation.ReadCheckpoint(checkpoint, world.BaseTerrain, Binding(costs));
            Require(world.FindFirstDifference(restored) == null && Hash(world) == Hash(restored) &&
                restored.RemainingDirectLegs(2) == 2 &&
                restored.TryGetTacticalOrder(1, out TacticalOrder chase) && chase.Target == 3,
                "checkpoint preserves Chase and the other unit's pending Move");

            using var replay = new MemoryStream();
            var header = new MatchHeader(1, SimMath.TickRate, world.Seed, "orders", "ground", "units", "navigation");
            using (var recorder = new ReplayRecorder(replay, world, header))
            {
                for (int tick = 0; tick < 12; tick++)
                {
                    recorder.Step(Array.Empty<Command>());
                    restored.Step(Array.Empty<Command>());
                }
                Require(world.TryGetUnit(1, out UnitSnapshot held) && held.X > moving.X &&
                    11600 - held.X <= 300 && held.X < 11600, "chase holds short of the target");
                var overrideBatch = new[]
                {
                    new Command(0, 0, CommandKind.HoldFire, 2),
                    new Command(1, 0, CommandKind.Remove, 3)
                };
                recorder.Step(overrideBatch);
                restored.Step(overrideBatch);
                Require(!world.TryGetTacticalOrder(1, out _) && world.RemainingDirectLegs(2) == 0 &&
                    world.TryGetTacticalOrder(2, out TacticalOrder hold) && hold.Kind == CommandKind.HoldFire,
                    "target removal ends Chase and Hold Fire clears Move and its queue");
                Require(Hash(world) == Hash(restored), "checkpointed tactical continuation agrees");
            }

            replay.Position = 0;
            using var reader = new ReplayReader(replay, header, world.BaseTerrain, Binding(costs));
            reader.VerifyContinuously();
            Require(Hash(reader.Seek(world.Tick)) == Hash(world), "tactical commands survive replay seek");
        }

        private static GroupNavigationBinding Binding(TerrainCosts costs) =>
            new GroupNavigationBinding(costs, (x, y) => new TerrainProfile(GroundKind.Even),
                (loco, from, to) => true, Speeds);

        private static Simulation World(TerrainCosts costs)
        {
            var field = new Heightfield(1, 1, new short[201 * 201]);
            var world = new Simulation(8, field.WidthCm, field.HeightCm, 1234,
                new[] { new UnitType(100, 100, 200, 10, (ushort)Locomotion.Leg, true) }, field);
            world.BindGroupNavigation(Binding(costs));
            return world;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static string Hash(Simulation world) =>
            BitConverter.ToString(world.ComputeStateHash()).Replace("-", "");

        private static void StepUntilGone(Simulation world, byte player, int groupId, int cap)
        {
            int ticks = 0;
            while (ticks++ < cap)
            {
                world.Step(Array.Empty<Command>());
                if (world.GetGroupStatus(player, groupId) == GroupStatus.Gone) return;
            }
            throw new InvalidOperationException("Group order did not arrive.");
        }

        // A single unit arrives on a same-region order and a follow-up order
        // for another destination arrives too, proving sequential authority.
        private static void ArrivalAndSequence(TerrainCosts costs)
        {
            var world = World(costs);
            world.Step(new[] { new Command(0, 0, CommandKind.Spawn, x: 10000, y: 10000) });
            world.Step(new[] { new Command(0, 1, CommandKind.GroupMove, 1, 80000, 80000, 7) });
            StepUntilGone(world, 0, 7, 2000);
            Require(world.TryGetUnit(1, out UnitSnapshot first), "ordered unit survives arrival");
            Require(Math.Abs(first.X - 80000) <= 200 && Math.Abs(first.Y - 80000) <= 200,
                "arrival stops inside the order radius");
            world.Step(new[] { new Command(0, 2, CommandKind.GroupMove, 1, 20000, 70000, 8) });
            StepUntilGone(world, 0, 8, 2000);
            Require(world.TryGetUnit(1, out UnitSnapshot second), "unit survives its second order");
            Require(Math.Abs(second.X - 20000) <= 200 && Math.Abs(second.Y - 70000) <= 200,
                "sequential orders execute in turn");
        }

        // A direct velocity overrides group steering for one member and a
        // removal drops another; the rest still arrive. A twin world proves
        // the command stream decides the outcome deterministically.
        private static void OverrideAndRemoval(TerrainCosts costs)
        {
            string RunScenario()
            {
                var world = World(costs);
                world.Step(new[] {
                    new Command(0, 0, CommandKind.Spawn, x: 10000, y: 10000),
                    new Command(0, 1, CommandKind.Spawn, x: 11000, y: 10000),
                    new Command(0, 2, CommandKind.Spawn, x: 12000, y: 10000)
                });
                world.Step(new[] {
                    new Command(0, 3, CommandKind.GroupMove, 1, 80000, 80000, 7),
                    new Command(0, 4, CommandKind.GroupMove, 2, 80000, 80000, 7),
                    new Command(0, 5, CommandKind.GroupMove, 3, 80000, 80000, 7)
                });
                for (int i = 0; i < 20; i++) world.Step(Array.Empty<Command>());
                world.GetGroupCounts(0, 7, out int travelling, out _);
                Require(travelling == 3, "group holds three members");
                world.Step(new[] { new Command(0, 6, CommandKind.SetVelocity, 2, x: -20000) });
                world.Step(new[] { new Command(0, 7, CommandKind.Remove, 3) });
                StepUntilGone(world, 0, 7, 2000);
                Require(!world.TryGetUnit(3, out _), "removed member leaves the world");
                Require(world.TryGetUnit(2, out UnitSnapshot overridden), "overridden member survives");
                Require(overridden.X < 11000, "direct velocity wins over group steering");
                Require(world.TryGetUnit(1, out UnitSnapshot arrived), "remaining member arrives");
                Require(Math.Abs(arrived.X - 80000) <= 200 && Math.Abs(arrived.Y - 80000) <= 200,
                    "override and removal spare the rest of the group");
                return Hash(world);
            }
            Require(RunScenario() == RunScenario(), "order scenarios replay identically");
        }
    }
}
