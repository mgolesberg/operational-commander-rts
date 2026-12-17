using System;
using OCP;
using Sim.Content;
using Sim.Runner;

namespace Sim.Tests
{
    internal static class SpeedLaneChecks
    {
        internal static void Run(TerrainCosts costs, TerrainSpeedTable table)
        {
            var buggy = new UnitType(300, 600, 250, 48);
            var road = new TerrainProfile(GroundKind.Road);
            var rough = new TerrainProfile(GroundKind.Rough);
            var shortMap = new MapData(200, 200);
            var shortCourse = new[] {
                Lane(shortMap, 2050, 8050, 3000, 34722, 9921, 17361, buggy, Locomotion.Wheeled, road),
                Lane(shortMap, 2050, 8050, 6000, 34722, 9921, 17361, buggy, Locomotion.Wheeled, rough)
            };
            var shortRun = RunCourse(shortCourse, shortMap, table);
            // 60 m road run has a triangular speed profile. Rough reaches its cap.
            CheckNear(shortRun.ArrivalTick(0) / 10d, Math.Sqrt(2 * 60 * (1 / 9.921 + 1 / 17.361)), 0.15d);
            CheckNear(shortRun.ArrivalTick(1) / 10d, 60 / (34.722 * 0.64) + 1.75 + 0.64, 0.15d);

            // Change terrain after 10 m, before braking starts. The same Move must pick up
            // the new terrain as it crosses the boundary.
            shortMap.FillRect(30, 25, 199, 34, TerrainType.Rough, 0);
            var mixed = RunCourse(shortCourse, shortMap, table);
            if (mixed.ArrivalTick(0) <= shortRun.ArrivalTick(0) || mixed.ArrivalTick(0) >= shortRun.ArrivalTick(1))
                throw new InvalidOperationException("Mid-course road to rough transition did not change travel time.");

            var terrains = new[] {
                new TerrainProfile(GroundKind.Even), road, rough,
                new TerrainProfile(GroundKind.Even, Vegetation.VegLight),
                new TerrainProfile(GroundKind.Even, Vegetation.VegThick),
                new TerrainProfile(GroundKind.Even, Vegetation.Clear, true, true),
                new TerrainProfile(GroundKind.Rough, Vegetation.VegLight, true, true),
                new TerrainProfile(GroundKind.Water1m)
            };
            var types = new[] { new UnitType(100, 100, 200, 10), buggy, new UnitType(360, 686, 226, 180),
                new UnitType(270, 490, 220, 82) };
            var speed = new[] { 2500, 34722, 16667, 18056 };
            var acceleration = new[] { 1250, 9921, 1111, 2257 };
            var brakes = new[] { 8333, 17361, 3333, 4514 };
            var movement = new[] { Locomotion.Leg, Locomotion.Wheeled, Locomotion.Track, Locomotion.Track };
            var longMap = new MapData(1100, 400);
            var longCourse = new SpeedLane[32];
            for (int i = 0; i < longCourse.Length; i++)
            {
                int unit = i % 4;
                longCourse[i] = Lane(longMap, 4550, 104550, 1400 + i * 1200, speed[unit], acceleration[unit],
                    brakes[unit], types[unit], movement[unit], terrains[i / 4]);
            }
            var first = RunCourse(longCourse, longMap, table);
            var restart = RunCourse(longCourse, longMap, table);
            if (!first.World.ComputeStateHash().AsSpan().SequenceEqual(restart.World.ComputeStateHash()))
                throw new InvalidOperationException("Terrain course restart diverged.");
            for (int i = 0; i < longCourse.Length; i++)
            {
                int unit = i % 4;
                int percent = costs.SpeedPercent(terrains[i / 4], movement[unit]);
                int cruise = speed[unit] * percent / 100;
                int ramp = acceleration[unit] * percent / 100;
                // The simple full-cruise model aims exactly at the destination.
                // Allow the timing contribution of the 2 m arrival radius and two ticks.
                double expected = 1000000d / cruise + cruise / (2d * ramp)
                    + cruise / (2d * brakes[unit]);
                CheckNear(first.ArrivalTick(i) / 10d, expected, 2000d / cruise + 0.2d);
                if (first.ArrivalTick(i) != restart.ArrivalTick(i))
                    throw new InvalidOperationException("Arrival tick changed after restart.");
            }
            Console.WriteLine($"Sim road/rough ticks {shortRun.ArrivalTick(0)}/{shortRun.ArrivalTick(1)}; " +
                $"32 terrain courses and restart passed. Buggy road/rough/water ticks " +
                $"{first.ArrivalTick(5)}/{first.ArrivalTick(9)}/{first.ArrivalTick(29)}.");
        }

        private static SpeedLane Lane(MapData paint, int start, int end, int y, int speed, int acceleration,
            int braking, UnitType type, Locomotion movement, TerrainProfile profile)
        {
            var ground = Enum.Parse<TerrainType>(profile.Ground.ToString());
            for (int z = y / 100 - 5; z < y / 100 + 5; z++)
                for (int x = 0; x < paint.Width; x++)
                {
                    paint.SetCell(x, z, ground, 0, profile.Soft, profile.Wet);
                    paint.SetOverlays(x, z, ground == TerrainType.Rough, (VegLevel)profile.Vegetation, false);
                }
            return new SpeedLane(new SpawnArgs {
                x = start / 100f, z = y / 100f, yaw = MathF.PI / 2, hp = (int)type.Health * 1000,
                radius = Math.Max(type.WidthCm, type.LengthCm) / 200f, topY = type.HeightCm / 100f,
                hitboxWidth = type.WidthCm / 100f, hitboxLength = type.LengthCm / 100f,
                topSpeed = speed / 1000f, forwardAcceleration = acceleration / 1000f, braking = braking / 1000f,
                locomotion = Enum.Parse<LocomotionClass>(movement.ToString()), rotRadS = 2f
            }, end);
        }

        private static SpeedLaneCourse RunCourse(SpeedLane[] lanes, MapData paint, TerrainSpeedTable table)
        {
            var course = new SpeedLaneCourse(lanes, paint, table);
            course.Step();
            for (int i = 0; i < lanes.Length; i++)
                if (course.World.Gameplay.GetOrder((int)course.UnitId(i)) != UnitOrder.Move)
                    throw new InvalidOperationException($"Lane {i} did not receive a gameplay Move.");
            for (int i = 0; i < 12000 && course.Remaining > 0; i++) course.Step();
            if (course.Remaining != 0) throw new InvalidOperationException("Terrain course did not finish.");
            for (int i = 0; i < lanes.Length; i++)
                if (Math.Abs(course.World.GetUnit(i).X - lanes[i].EndX) > 200)
                    throw new InvalidOperationException($"Terrain course stopped outside arrival radius, lane {i}.");
            return course;
        }

        private static void CheckNear(double actual, double expected, double tolerance)
        {
            if (Math.Abs(actual - expected) > tolerance)
                throw new InvalidOperationException($"Terrain arrival {actual:F2}s differs from {expected:F2}s by more than {tolerance:F2}s.");
        }
    }
}
