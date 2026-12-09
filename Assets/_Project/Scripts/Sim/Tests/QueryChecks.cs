using System;
using Sim.Core;

namespace Sim.Tests
{
    public static class QueryChecks
    {
        private sealed class Passage : INavigationRegion
        {
            private readonly bool open;
            internal Passage(bool open) => this.open = open;
            public ushort EntryCost(int cell) => 1;
            public bool CanCross(int from, int to) =>
                (from % FlowField.Side < 50) == (to % FlowField.Side < 50) ||
                (open && from / FlowField.Side == 20 && to / FlowField.Side == 20);
        }

        public static void Run()
        {
            const int goal = 90;
            var key = new FlowFieldKey(0, 0, goal, 1, 0);
            var cache = new FlowFieldCache(1);
            Require(cache.Request(key, new Passage(true)) && cache.Request(key, new Passage(true)) &&
                cache.Backlog == 1, "shared flow request");
            while (cache.Backlog > 0) Require(cache.Process(17) <= 17, "work quota");
            Require(cache.TryGet(key, out FlowField field), "flow field published");
            for (int row = 0; row < 100; row++)
            {
                int cell = row * FlowField.Side;
                int crossings = 0;
                int steps = 0;
                while (field.TryNext(cell, out int next))
                {
                    if (cell % FlowField.Side == 49 && next % FlowField.Side == 50)
                    {
                        Require(cell / FlowField.Side == 20, "group went through the only authorized transition");
                        crossings++;
                    }
                    cell = next;
                    Require(++steps <= 230, "flow route terminated");
                }
                Require(cell == goal && crossings == 1, "group reached destination");
            }
            cache.Invalidate(1);
            Require(!cache.TryGet(key, out _) && !cache.Request(key, new Passage(true)), "stale revision rejected");
            var closed = new FlowFieldKey(0, 0, goal, 1, 1);
            cache.Request(closed, new Passage(false));
            cache.Process(10001);
            Require(cache.TryGet(closed, out FlowField blocked) && blocked.Cost(0) == uint.MaxValue &&
                !blocked.TryNext(0, out _), "blocked transition remains unreachable");
            var second = new FlowFieldKey(1, 0, goal, 1, 1);
            cache.Request(second, new Passage(false));
            cache.Process(10001);
            Require(cache.PublishedCount == 1 && !cache.TryGet(closed, out _) && cache.TryGet(second, out _),
                "bounded stable eviction");

            var min = new PointCm(100, 60, -50);
            var max = new PointCm(400, 100, 0);
            var rays = new BoxOcclusion(new[] {
                new Occluder(2, min, max, SurfaceFlags.BlocksVision),
                new Occluder(3, min, max, SurfaceFlags.BlocksRays),
                new Occluder(1, min, max, SurfaceFlags.BlocksRays)
            });
            var start = new PointCm(int.MinValue, 100, 0);
            var end = new PointCm(int.MaxValue, 100, 0);
            Require(rays.FirstBlocker(start, end, SurfaceFlags.BlocksRays) == 1, "boundary and stable ray tie");
            Require(rays.FirstBlocker(end, start, SurfaceFlags.BlocksRays, 1) == 3, "reverse ray and exclusion");
            Require(rays.FirstBlocker(start, end, SurfaceFlags.BlocksVision) == 2, "vision material filter");
            Require(rays.FirstBlocker(new PointCm(0, 101, 0), end, SurfaceFlags.BlocksRays) == 0, "clear segment");
        }

        private static void Require(bool condition, string check)
        {
            if (!condition) throw new InvalidOperationException(check);
        }
    }
}
