using System;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Tests
{
    internal static class LiveTerrainCombatChecks
    {
        internal static void Run()
        {
            const uint seed = 1234;
            var ground = new Heightfield(1, 1, new short[201 * 201]);
            var world = new Simulation(2, 100000, 100000, seed, new[] { new UnitType(100, 100, 200, 100) }, ground);
            var map = new SimTerrainQueries(world, 400, 400);
            world.InitializeGameplay(map);
            world.SpawnGameplayUnit(Unit(100.5f, 0, 1.5707963f, new[] {
                new SlotArgs {
                    damage = 8330, period = 2f, maxRange = 500f,
                    sigma = DirectAim.SigmaFromAccuracy(0.6f, 300f),
                    traverseHalfRad = 0.3926991f, traverseRadS = 1.5707963f
                }
            }));
            int target = world.SpawnGameplayUnit(Unit(150.5f, 1, -1.5707963f, Array.Empty<SlotArgs>()));

            int shots = Drive(world, 20 * SimMath.TickRate, out _);
            int clearHP = world.Gameplay.HP(target);
            Require(shots == 5 && clearHP < 10000000L, "clear Simulation shots damage rectangular hitbox");

            var berm = new SurfacePatch(1, FeatureKind.Berm, 0, 0, SurfaceFlags.BlocksRays,
                12000, 9500, 13000, 10500, 500, new[] { 0, 0, 0, 0, 1200, 0, 0, 0, 0 });
            shots = Drive(world, 20 * SimMath.TickRate, out float blockedDistance, new[] { berm });
            Require(world.TerrainRevision == 1 && map.Rays.HasLineOfSight(100.5f, 1.5f, 100.5f, 150.5f, 1.5f, 100.5f),
                "construction blocks rays independently of visibility");
            Require(shots == 0 && world.Gameplay.HP(target) == clearHP && blockedDistance == 0,
                "the berm inhibits launch as soon as the terrain edit takes effect");
            WallClip();
            Console.WriteLine("Live firing verified against edited Sim terrain.");
        }

        private static SpawnArgs Unit(float x, int side, float yaw, SlotArgs[] slots) =>
            new SpawnArgs {
                x = x, z = 100.5f, yaw = yaw, side = side, radius = 0.5f, hitboxWidth = 1f,
                hitboxLength = 1f, topY = 2f, hp = 10000000, topSpeed = 1.67f, rotRadS = 2.0943951f,
                domain = DirectFireDomain.Infantry, slots = slots
            };

        private static void WallClip()
        {
            // Misses stop at the far map wall instead of flying to weapon
            // range past the edge. The shooter attacks ground near the east
            // wall of a 400 m map with a 500 m weapon: every endpoint must
            // stay inside the rect, and the longest travel must fall short
            // of weapon range.
            const uint seed = 1234;
            var ground = new Heightfield(1, 1, new short[201 * 201]);
            var wall = new Simulation(2, 100000, 100000, seed, new[] { new UnitType(100, 100, 200, 100) }, ground);
            var flat = new SimTerrainQueries(wall, 400, 400);
            wall.InitializeGameplay(flat);
            wall.SpawnGameplayUnit(Unit(100.5f, 0, 1.5707963f, new[] {
                new SlotArgs {
                    damage = 8330, period = 2f, maxRange = 500f,
                    sigma = DirectAim.SigmaFromAccuracy(0.6f, 300f),
                    traverseHalfRad = 0.3926991f, traverseRadS = 1.5707963f
                }
            }));
            var order = new[] { new Command(0, 0, CommandKind.GameplayOrder, 0, 39000, 10050,
                type: (ushort)OCP.UnitOrder.AttackGround) };
            int shots = 0;
            float longest = 0f;
            for (int i = 0; i < 20 * SimMath.TickRate; i++)
            {
                wall.Step(i == 0 ? order : Array.Empty<Command>(), null, out _);
                foreach (var fired in wall.Gameplay.FiredShots)
                {
                    shots++;
                    float endX = fired.ox + fired.dx * fired.dist;
                    float endZ = fired.oz + fired.dz * fired.dist;
                    if (fired.dist > longest) longest = fired.dist;
                    Require(endX >= -0.05f && endX <= 400.05f && endZ >= -0.05f && endZ <= 400.05f,
                        "ray endpoint stays inside the map rect (x=" + endX + ", z=" + endZ + ")");
                }
            }
            Require(shots > 0 && longest < 400f,
                "misses stop at the far wall short of weapon range (" + shots + " shots, longest " + longest + " m)");
        }

        private static int Drive(Simulation world, int ticks, out float lastDistance, SurfacePatch[] edits = null)
        {
            int shots = 0;
            lastDistance = 0f;
            for (int i = 0; i < ticks; i++)
            {
                world.Step(Array.Empty<Command>(), i == 0 ? edits : null, out _);
                var fired = world.Gameplay.FiredShots;
                shots += fired.Count;
                if (fired.Count != 0)
                    lastDistance = fired[fired.Count - 1].dist;
            }
            return shots;
        }

        private static void Require(bool accepted, string message)
        {
            if (!accepted) throw new InvalidOperationException(message);
        }
    }
}
