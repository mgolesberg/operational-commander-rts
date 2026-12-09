using System;
using System.Collections.Generic;
using Sim.Core;
using Sim.Content;
using Sim.Protocol;

namespace Sim.Tests
{
    public static class SpatialChecks
    {
        public static void Run()
        {
            CheckLayout(200000);
            CheckLayout(2000);
            CheckCommittedWorld();
        }

        private static void CheckCommittedWorld()
        {
            var world = new Simulation(2, 100000, 100000, 1234, new[] { new UnitType(80, 100, 180, 10) });
            var results = new List<uint>();
            var area = new BoundsCm(9990, 9990, 10000, 10000);
            world.QueryUnits(area, results, out _);
            if (results.Count != 0) throw new InvalidOperationException("Empty simulation returned a candidate.");
            world.Step(new[] { new Command(0, 0, CommandKind.Spawn, x: 9800, y: 10000) });
            world.QueryUnits(area, results, out _);
            if (results.Count != 0) throw new InvalidOperationException("Unit is outside the query.");
            world.Step(new[] { new Command(0, 1, CommandKind.SetVelocity, 1, x: 12000) });
            world.QueryUnits(area, results, out int candidates);
            if (results.Count != 1 || results[0] != 1 || candidates != 1 ||
                !world.TryGetUnit(1, out UnitSnapshot moved) || moved.X != 9920)
                throw new InvalidOperationException("Spatial index did not see the committed bounds.");
            world.Step(new[] { new Command(0, 2, CommandKind.Remove, 1) });
            world.QueryUnits(area, results, out _);
            if (results.Count != 0) throw new InvalidOperationException("Destroyed unit remained in the index.");
        }

        private static void CheckLayout(int extent)
        {
            const int population = 1000;
            var random = new Pcg32(1234, 1);
            var bounds = new BoundsCm[population];
            var index = new SpatialIndex();
            for (int i = population - 1; i >= 0; i--)
            {
                int x = (int)(random.Next() % extent) - extent / 2;
                int y = (int)(random.Next() % extent) - extent / 2;
                int size = i % 20 == 0 ? 9000 : 200;
                bounds[i] = new BoundsCm(x, y, x + size, y + size);
                index.Upsert((uint)(i + 1), bounds[i]);
            }

            bounds[0] = new BoundsCm(-500, -500, 500, 500);
            index.Upsert(1, bounds[0]);
            index.Remove(2);
            var actual = new List<uint>();
            for (int q = 0; q < 200; q++)
            {
                int x = (int)(random.Next() % extent) - extent / 2;
                int y = (int)(random.Next() % extent) - extent / 2;
                int size = q % 2 == 0 ? 800 : 150000;
                var query = new BoundsCm(x - size, y - size, x + size, y + size);
                index.Query(query, actual);
                int position = 0;
                for (int i = 0; i < population; i++)
                {
                    if (i == 1 || !bounds[i].Intersects(query)) continue;
                    if (position >= actual.Count || actual[position++] != i + 1)
                        throw new InvalidOperationException("Index differs from canonical brute-force results.");
                }
                if (position != actual.Count)
                    throw new InvalidOperationException("Unexpected or duplicate spatial result.");
            }
        }
    }
}
