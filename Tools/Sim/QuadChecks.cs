using System;
using System.Globalization;
using System.IO;
using OCP;
using OCP.Editor;
using Sim.Core;
using Sim.Protocol;

// F-038 quad-plus headless fixture. Every test spells out its starting
// state, input, observable result, and threshold; the suite runs through
// the normal entry point (Simulation.Step with Sim.Protocol commands).
internal static class QuadChecks
{
        static readonly AirMovement SantiagoCard = AirMovement.Read("../docs-rts/Units/Air/Shooting Santiago.md");

        public static void Run()
        {
            SantiagoCardParity();
            HoverHold();
            LowestAltitudePersists();
            VerticalSymmetry();
            YawInPlace();
            StrafeNoYaw();
            ReverseFlight();
            PitchRollCaps();
            SantiagoEngage();
            Console.WriteLine("Quad checks passed, seed 1234. Card parity, hover, lowest altitude, vertical symmetry, yaw, strafe, reverse, pose, gunship.");
        }

        static void Require(bool cond, string what)
        {
            if (!cond) throw new InvalidOperationException("Quad: " + what);
        }

        // The card is the contract: parser values must match the authored
        // stats, and the synced asset must carry them once the owner runs
        // OCP/Sync Unit Defs (no Unity on this machine, so the asset leg
        // skips with a notice until Santiago.asset exists).
        static void SantiagoCardParity()
        {
            var movement = SantiagoCard;
            Require(movement.AirClass == "quad-plus", "card is quad-plus");
            Require(Math.Abs(movement.TopSpeedMS - 1000f / 3.6f) < 0.01f, "card top speed");
            Require(Math.Abs(movement.ForwardAcceleration - 1000f / 3.6f / 4f) < 0.01f, "card accel");
            Require(Math.Abs(movement.Braking - movement.ForwardAcceleration) < 0.001f, "quad brake = accel");
            Require(movement.MinSpeedMS == 0f, "quad has no minimum speed");
            Require(movement.TurnRadiusM == 0f, "card zero turn radius");
            Require(Math.Abs(movement.RotationDegS - 120f) < 0.001f, "card yaw rate");
            Require(movement.Health == 200000, "card health");
            Require(movement.DirectArmor == 5000 && movement.BlastArmor == 5000, "card armor");
            Require(Math.Abs(movement.LengthM - 16f) < 0.001f, "card length");
            Require(Math.Abs(movement.WidthM - BalanceMatrix.SantiagoWidthM) < 0.001f, "card width");
            Require(Math.Abs(movement.HeightM - 2.44f) < 0.001f, "card height");
            Require(Math.Abs(movement.MaxHeightM - 10000f) < 0.001f, "card ceiling");
            Require(Math.Abs(movement.MinFlightM - BalanceMatrix.SantiagoMinFlightM) < 0.001f, "card flight floor");
            Require(movement.MinTakeoffM == 0f && movement.MinLandM == 0f, "card vertical takeoff/landing");
            Require(!movement.TakeoffAssist && !movement.Detonates, "no assist, no detonation");
            const string assetPath = "Assets/_Project/Data/Units/Santiago.asset";
            if (!File.Exists(assetPath))
            {
                Console.WriteLine("  Santiago.asset not synced yet (run OCP/Sync Unit Defs in Unity); asset parity skipped.");
                return;
            }
            var lines = File.ReadAllLines(assetPath);
            CheckAsset(lines, "widthM", movement.WidthM, 0.001f);
            CheckAsset(lines, "topSpeedForwardMS", movement.TopSpeedMS, 0.01f);
            CheckAsset(lines, "cruiseSpeedMS", movement.TopSpeedMS, 0.01f);
            CheckAsset(lines, "topSpeedReverseMS", movement.TopSpeedMS, 0.01f);
            CheckAsset(lines, "minimumSpeedForwardMS", 0f, 0.0001f);
            CheckAsset(lines, "maximumHeightM", movement.MaxHeightM, 0.001f);
            CheckAsset(lines, "minimumFlightHeightM", movement.MinFlightM, 0.001f);
            CheckMount(lines, "right_center", 90f);
            CheckMount(lines, "left_center", 270f);
            var airClass = Array.Find(lines, l => l.StartsWith("  airMovementClass:", StringComparison.Ordinal));
            Require(airClass != null && airClass.Contains("quad-plus"), "asset is quad-plus");
            var detonates = Array.Find(lines, l => l.StartsWith("  detonates:", StringComparison.Ordinal));
            Require(detonates != null && detonates.Contains("0"), "asset does not detonate");
            CheckAsset(lines, "prototypeVehicleShape", 7f, 0.001f);
            Console.WriteLine("  Santiago: card parity ok.");
        }

        static void CheckAsset(string[] lines, string key, float expected, float tolerance)
        {
            var line = Array.Find(lines, l => l.StartsWith("  " + key + ":", StringComparison.Ordinal));
            if (line == null) throw new InvalidOperationException("Quad: Santiago.asset missing " + key);
            float actual = float.Parse(line.Split(':')[1], CultureInfo.InvariantCulture);
            if (Math.Abs(actual - expected) > tolerance)
                throw new InvalidOperationException(
                    "Quad: Santiago.asset " + key + ": asset " + actual + ", card " + expected);
        }

        static void CheckMount(string[] lines, string spot, float direction)
        {
            bool inMount = false;
            foreach (var raw in lines)
            {
                var t = raw.Trim();
                if (t.StartsWith("- mountSpot:", StringComparison.Ordinal))
                    inMount = t == "- mountSpot: " + spot;
                else if (inMount && t.StartsWith("mountDirectionDeg:", StringComparison.Ordinal))
                {
                    float actual = float.Parse(t.Split(':')[1], CultureInfo.InvariantCulture);
                    Require(Math.Abs(actual - direction) < 0.001f, spot + " aims " + direction + "d");
                    return;
                }
            }
            throw new InvalidOperationException("Quad: Santiago.asset missing " + spot + " mount");
        }

        // Shooting Santiago movement values from docs-rts/Units/Air/Shooting Santiago.md.
        internal static SpawnArgs SantiagoArgs(float x, float z, float alt, int side = 0)
        {
            return new SpawnArgs
            {
                x = x, z = z, yaw = 0f, side = side,
                domain = DirectFireDomain.Aircraft,
                hp = SantiagoCard.Health, radius = MathF.Max(SantiagoCard.LengthM, SantiagoCard.WidthM) * 0.5f,
                hitboxWidth = SantiagoCard.WidthM, hitboxLength = SantiagoCard.LengthM, topY = SantiagoCard.HeightM,
                topSpeed = SantiagoCard.TopSpeedMS, forwardAcceleration = SantiagoCard.ForwardAcceleration,
                braking = SantiagoCard.Braking, reverseSpeed = SantiagoCard.TopSpeedMS,
                rotRadS = SantiagoCard.RotationDegS * MathF.PI / 180f, turnRadius = SantiagoCard.TurnRadiusM,
                airClass = AirMovementClass.QuadPlus, minFlightHeightM = SantiagoCard.MinFlightM,
                maxHeightM = SantiagoCard.MaxHeightM, minSpeedMS = SantiagoCard.MinSpeedMS,
                minTakeoffDistanceM = SantiagoCard.MinTakeoffM,
                verticalAccelMS2 = 20f, gravityAssistMS2 = 0f,
                preferredHeight = PreferredHeight.Low, spawnAltM = alt
            };
        }

        static SpawnArgs GroundTank(float x, float z, int side, int hp = 180000)
        {
            return new SpawnArgs
            {
                x = x, z = z, side = side, domain = DirectFireDomain.Vehicle,
                hp = hp, radius = 2f, hitboxWidth = 4f, hitboxLength = 7f, topY = 2f,
                topSpeed = 10f, forwardAcceleration = 5f, braking = 5f, rotRadS = 1f,
                armorDirect = 14000, armorBlast = 24000
            };
        }

        static float WrapPi(float a)
        {
            while (a > MathF.PI) a -= 2f * MathF.PI;
            while (a < -MathF.PI) a += 2f * MathF.PI;
            return a;
        }

        static void HoverHold()
        {
            // Hover: starting at the preferred band with no orders, the quad
            // holds position and altitude with ~zero vertical speed.
            var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
            int quad = sim.Spawn(SantiagoArgs(1000, 1000, 250));
            Require(sim.Order(quad, UnitOrder.HoldFire) == CommandResult.Accepted, "hover hold");
            float drift = 0f;
            for (int t = 0; t < 300; t++)
            {
                sim.Step(1);
                var u = sim.Pose(quad);
                drift = Math.Max(drift, MathF.Sqrt((u.x - 1000f) * (u.x - 1000f) + (u.z - 1000f) * (u.z - 1000f)));
            }
            var end = sim.Pose(quad);
            Require(drift < 5f, "hover drift < 5m, got " + drift);
            Require(Math.Abs(sim.View.AltitudeAGL(quad) - 250f) < 3f, "hover holds band");
            Require(sim.View.AirSpeed(quad) < 1.5f, "hover settles vertical speed");
            Require(Math.Abs(sim.View.AirPitch(quad)) < 0.05f && Math.Abs(sim.View.AirRoll(quad)) < 0.05f,
                "hover levels the pose");
            Require(end.id == quad, "hover keeps unit alive");
        }

        static void LowestAltitudePersists()
        {
            foreach (float floor in new[] { SantiagoCard.MinFlightM, 30f })
            {
                var sim = GameplaySim.Flat(5000, 2000, 1234, 8);
                int tank = sim.Spawn(GroundTank(4000, 1000, 1, 10_000_000));
                var args = SantiagoArgs(1000, 1000, 250);
                args.minFlightHeightM = floor;
                args.verticalAccelMS2 = 0f; // Use the authored acceleration as the Unity spawn does.
                args.slots = BeltSlots();
                int quad = sim.Spawn(args);
                Require(sim.PreferHeight(quad, PreferredHeight.AsLowAsPossible) == CommandResult.Accepted, "select Lowest");
                sim.Step(150);
                CheckAltitude("idle");

                Require(sim.Order(quad, UnitOrder.Move, 1200, 1000) == CommandResult.Accepted, "lowest move");
                sim.Step(150);
                Require(sim.View.GetOrder(quad) == UnitOrder.HoldFire, "move reaches its holding point");
                CheckAltitude("after arrival");

                Require(sim.Order(quad, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "lowest chase");
                sim.Step(200);
                Require(sim.View.GetOrder(quad) == UnitOrder.Chase && sim.Pose(quad).x > 1750f &&
                    sim.View.AirSpeed(quad) < 0.1f, "chase closes into range and settles into hover");
                for (int tick = 0; tick < 50; tick++)
                {
                    sim.Step();
                    CheckAltitude("in-range combat hover");
                }
                Console.WriteLine($"  lowest: {sim.View.AltitudeAGL(quad):F2} m AGL at a {floor:F0} m flight floor.");

                void CheckAltitude(string phase)
                {
                    Require(sim.View.IsAlive(quad) && !sim.View.IsLanded(quad), phase + " stays airborne");
                    float agl = sim.View.AltitudeAGL(quad);
                    Require(Math.Abs(agl - floor) <= 0.05f, $"{phase} altitude {agl:F2} m, expected {floor:F2} m");
                }
            }
        }

        static void VerticalSymmetry()
        {
            // No gravity tax on quads: climbing 190 m and descending 190 m
            // take the same time within 25%.
            var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
            int quad = sim.Spawn(SantiagoArgs(1000, 1000, 50));
            int climbTicks = -1, descendTicks = -1, t = 0;
            float maxPitchClimb = 0f;
            for (; t < 600 && climbTicks < 0; t++)
            {
                sim.Step(1);
                maxPitchClimb = Math.Max(maxPitchClimb, Math.Abs(sim.View.AirPitch(quad)));
                if (sim.View.AltitudeAGL(quad) >= 240f) climbTicks = t;
            }
            Require(climbTicks > 0, "quad climbs to the band");
            Require(maxPitchClimb < 0.5f, "pure climb stays near level, got " + maxPitchClimb);
            Require(sim.PreferHeight(quad, PreferredHeight.AsLowAsPossible) == CommandResult.Accepted, "deck band");
            t = 0;
            for (; t < 600 && descendTicks < 0; t++)
            {
                sim.Step(1);
                if (sim.View.AltitudeAGL(quad) <= 50f) descendTicks = t;
            }
            Require(descendTicks > 0, "quad descends to the deck");
            float ratio = descendTicks / (float)climbTicks;
            Require(ratio > 0.75f && ratio < 1.33f, "symmetric climb/descent, ratio " + ratio);
            Console.WriteLine("  quad vertical: climb " + climbTicks + " ticks, descend " + descendTicks + " ticks.");
        }

        static void YawInPlace()
        {
            // Yaw in place: chasing a target off the nose turns the yaw
            // onto it without translating there.
            YawCase(1100f, 1000f, MathF.PI / 2f, "90-degree");
            YawCase(1000f, 900f, MathF.PI, "180-degree");
        }

        static void YawCase(float tx, float tz, float want, string name)
        {
            // Chasing needs a ranged slot: with zero range the engage-close
            // parks at the travel-arrival radius and never faces. A single
            // token-damage gun mirrors the armed Santiago.
            var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
            int tank = sim.Spawn(GroundTank(tx, tz, 1));
            var args = SantiagoArgs(1000, 1000, 100);
            args.slots = new[] { new SlotArgs
            {
                weaponId = 701, damage = 1, period = 1f, maxRange = 2500f,
                traverseHalfRad = MathF.PI, traverseRadS = 1.5f
            } };
            int quad = sim.Spawn(args);
            Require(sim.Order(quad, UnitOrder.Chase, target: tank) == CommandResult.Accepted, name + " chase");
            bool faced = false;
            float drift = 0f;
            for (int t = 0; t < 300 && !faced; t++)
            {
                sim.Step(1);
                var u = sim.Pose(quad);
                drift = Math.Max(drift, MathF.Sqrt((u.x - 1000f) * (u.x - 1000f) + (u.z - 1000f) * (u.z - 1000f)));
                if (Math.Abs(WrapPi(u.yaw - want)) < 0.1f && sim.View.AirSpeed(quad) < 3f) faced = true;
            }
            Require(faced, name + " yaw faces the target in place");
            Require(drift < 12f, name + " yaw holds position, drift " + drift);
        }

        static void StrafeNoYaw()
        {
            // True forward is independent of travel: a pure lateral move
            // arrives on a near-direct path with the nose unchanged.
            var sim = GameplaySim.Flat(3000, 3000, 1234, 8);
            int quad = sim.Spawn(SantiagoArgs(1000, 1000, 250));
            Require(sim.Order(quad, UnitOrder.Move, 1200, 1000) == CommandResult.Accepted, "strafe order");
            float maxYaw = 0f, path = 0f, px = 1000f, pz = 1000f;
            int arrival = -1;
            for (int t = 0; t < 300; t++)
            {
                sim.Step(1);
                var u = sim.Pose(quad);
                maxYaw = Math.Max(maxYaw, Math.Abs(u.yaw));
                path += MathF.Sqrt((u.x - px) * (u.x - px) + (u.z - pz) * (u.z - pz));
                px = u.x; pz = u.z;
                if (arrival < 0 && sim.View.GetOrder(quad) == UnitOrder.HoldFire) arrival = t;
                if (arrival >= 0) break;
            }
            Require(arrival > 0 && arrival <= 40, "strafe arrives fast, tick " + arrival);
            Require(maxYaw < 0.05f, "strafe keeps the nose, yaw " + maxYaw);
            Require(path < 260f, "strafe flies near-direct, path " + path);
        }

        static void ReverseFlight()
        {
            // Negative speeds relative to the forward axis: backing up to
            // a point directly behind without turning around.
            var sim = GameplaySim.Flat(3000, 3000, 1234, 8);
            int quad = sim.Spawn(SantiagoArgs(1000, 1000, 250));
            Require(sim.Order(quad, UnitOrder.Move, 1000, 800) == CommandResult.Accepted, "reverse order");
            float maxYaw = 0f, path = 0f, px = 1000f, pz = 1000f;
            int arrival = -1;
            for (int t = 0; t < 300; t++)
            {
                sim.Step(1);
                var u = sim.Pose(quad);
                maxYaw = Math.Max(maxYaw, Math.Abs(u.yaw));
                path += MathF.Sqrt((u.x - px) * (u.x - px) + (u.z - pz) * (u.z - pz));
                px = u.x; pz = u.z;
                if (arrival < 0 && sim.View.GetOrder(quad) == UnitOrder.HoldFire) arrival = t;
                if (arrival >= 0) break;
            }
            Require(arrival > 0 && arrival <= 40, "reverse arrives fast, tick " + arrival);
            Require(maxYaw < 0.05f, "reverse keeps the nose, yaw " + maxYaw);
            Require(path < 260f, "reverse flies near-direct, path " + path);
        }

        static void PitchRollCaps()
        {
            // Thrust-vector tilt: hard clamp below inversion, and the roll
            // axis responds to lateral acceleration.
            var sim = GameplaySim.Flat(3000, 3000, 1234, 8);
            int quad = sim.Spawn(SantiagoArgs(1000, 1000, 250));
            Require(sim.Order(quad, UnitOrder.Move, 1200, 1000) == CommandResult.Accepted, "tilt run");
            float maxAbs = 0f, maxRoll = 0f;
            for (int t = 0; t < 120; t++)
            {
                sim.Step(1);
                maxAbs = Math.Max(maxAbs, Math.Abs(sim.View.AirPitch(quad)));
                maxAbs = Math.Max(maxAbs, Math.Abs(sim.View.AirRoll(quad)));
                maxRoll = Math.Max(maxRoll, Math.Abs(sim.View.AirRoll(quad)));
            }
            Require(maxAbs <= 1.52f, "tilt never inverts, max " + maxAbs);
            Require(maxRoll > 0.08f, "roll answers lateral accel, max " + maxRoll);
        }

        static void SantiagoEngage()
        {
            // Gunship loop: chasing a tank in gun range faces it, holds,
            // and the door guns damage it without crashing.
            var sim = GameplaySim.Flat(3000, 3000, 1234, 8);
            int tank = sim.Spawn(GroundTank(1800, 1050, 1));
            var args = SantiagoArgs(1000, 1000, 250);
            args.slots = BeltSlots();
            int quad = sim.Spawn(args);
            Require(sim.Order(quad, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "santiago chase");
            for (int t = 0; t < 900; t++)
            {
                sim.Step(1);
                if (!sim.View.IsAlive(quad)) break;
                if (sim.View.HP(tank) < 180000) break;
            }
            Require(sim.View.HP(tank) < 180000, "door guns damage the target");
            Require(sim.View.IsAlive(quad), "gunship survives its run");
            Require(sim.View.AltitudeAGL(quad) > 5f, "gunship never hits the deck");
        }

        // Two door Asteroid Belts on wide side arcs (fixture mirrors the
        // first-pass mount intent: each gun covers its own side with
        // forward overlap so a faced target is engageable).
        static SlotArgs[] BeltSlots()
        {
            var slots = new SlotArgs[2];
            for (int s = 0; s < 2; s++)
            {
                slots[s] = new SlotArgs
                {
                    weaponId = 700 + s,
                    damage = 24000,
                    period = 1f,
                    maxRange = 2500f,
                    accuracy1m2At500M = 0.3f,
                    traverseHalfRad = MathF.PI * 0.75f,
                    traverseRadS = 1.5f,
                    mountDirRad = s == 0 ? MathF.PI / 2f : -MathF.PI / 2f,
                    limitElevation = true,
                    minElevationRad = -10f * MathF.PI / 180f,
                    maxElevationRad = 75f * MathF.PI / 180f,
                    elevationRadS = 90f * MathF.PI / 180f
                };
            }
            return slots;
        }
}
