using System;
using Sim.Content;
using Sim.Runner;

namespace Sim.Tests
{
    internal static class SpeedLaneChecks
    {
        internal static void Run(TerrainCosts costs)
        {
            var buggy = new UnitType(300, 600, 250, 48);
            var road = new TerrainProfile(GroundKind.Road);
            var rough = new TerrainProfile(GroundKind.Rough);
            var shortCourse = new[] {
                Lane(2050, 8050, 3000, 34700, 10000, 70000, buggy, Locomotion.Wheeled, road, costs),
                Lane(2050, 8050, 6000, 34700, 10000, 70000, buggy, Locomotion.Wheeled, rough, costs)
            };
            var shortRun = RunCourse(shortCourse, 20000, 20000);
            // Existing 30 Hz terrain probe, rerun against the authored 34.7 m/s.
            CheckNear(shortRun.ArrivalTick(0) / 10d, 111d / 30d, 0.15d);
            CheckNear(shortRun.ArrivalTick(1) / 10d, 137d / 30d, 0.15d);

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
            var speed = new[] { 2500, 34700, 16670, 17780 };
            var acceleration = new[] { 1000, 10000, 1110, 2250 };
            var brakes = new[] { 8000, 70000, 35000, 48000 };
            var movement = new[] { Locomotion.Leg, Locomotion.Wheeled, Locomotion.Track, Locomotion.Track };
            var longCourse = new SpeedLane[32];
            for (int i = 0; i < longCourse.Length; i++)
            {
                int unit = i % 4;
                longCourse[i] = Lane(4550, 104550, 1400 + i * 1200, speed[unit], acceleration[unit],
                    brakes[unit], types[unit], movement[unit], terrains[i / 4], costs);
            }
            var first = RunCourse(longCourse, 110000, 40000);
            var restart = RunCourse(longCourse, 110000, 40000);
            if (!first.World.ComputeStateHash().AsSpan().SequenceEqual(restart.World.ComputeStateHash()))
                throw new InvalidOperationException("Terrain course restart diverged.");
            for (int i = 0; i < longCourse.Length; i++)
            {
                SpeedLane lane = longCourse[i];
                // The simple full-cruise model aims exactly at the destination.
                // Allow the timing contribution of the 2 m arrival radius and two ticks.
                double expected = 1000000d / lane.Speed + lane.Speed / (2d * lane.Acceleration)
                    + lane.Speed / (2d * lane.Braking);
                CheckNear(first.ArrivalTick(i) / 10d, expected, 2000d / lane.Speed + 0.2d);
                if (first.ArrivalTick(i) != restart.ArrivalTick(i))
                    throw new InvalidOperationException("Arrival tick changed after restart.");
            }
            Console.WriteLine($"Sim road/rough ticks {shortRun.ArrivalTick(0)}/{shortRun.ArrivalTick(1)}; " +
                $"32 terrain courses and restart passed. Buggy road/rough/water ticks " +
                $"{first.ArrivalTick(5)}/{first.ArrivalTick(9)}/{first.ArrivalTick(29)}.");
        }

        private static SpeedLane Lane(int start, int end, int y, int speed, int acceleration, int braking,
            UnitType type, Locomotion movement, TerrainProfile profile, TerrainCosts costs) =>
            new SpeedLane(start, end, y, 0, speed, acceleration, braking, costs.SpeedPercent(profile, movement), type);

        private static SpeedLaneCourse RunCourse(SpeedLane[] lanes, int width, int depth)
        {
            var course = new SpeedLaneCourse(lanes, width, depth);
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
