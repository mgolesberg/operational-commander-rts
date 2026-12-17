using System;
using System.Collections.Generic;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

// Simulation-backed headless gameplay fixture. Replaces the retired direct
// GameplayUnits drivers (the old CommandSim/TrenchSim/ArmorSim/Twin wrappers):
// every order is issued as a Sim.Protocol Command through Simulation.Step on
// the fixed 0.1 s tick, and every read goes through IGameplayOrderView. The
// direct GameplayUnits construction and variable-dt Tick path is deleted, so
// harnesses cannot bypass the Simulation command path.
namespace OCP
{
    internal sealed class GameplaySim
    {
        public readonly Simulation world;
        public readonly SimTerrainQueries map;
        public readonly MapData paint;
        public int firedTotal;
        public float maxShotDist;
        private readonly Dictionary<int, int> sides = new Dictionary<int, int>();
        private uint sequence;

        public GameplaySim(Simulation world, SimTerrainQueries map, MapData paint, TerrainSpeedTable speeds)
        {
            this.world = world;
            this.map = map;
            this.paint = paint;
            world.InitializeGameplay(map, speeds);
        }

        public static GameplaySim Flat(int width, int height, uint seed, int capacity,
            TerrainSpeedTable speeds = null, MapData paint = null)
        {
            Heightfield field = SimTerrainQueries.FlatHeightfield(width, height);
            var world = new Simulation(capacity, field.WidthCm, field.HeightCm, seed,
                new[] { new UnitType(1, 1, 1, 1) }, field);
            return new GameplaySim(world, new SimTerrainQueries(world, width, height, paint), paint, speeds);
        }

        public static GameplaySim TrenchRat(uint seed, int capacity)
        {
            Simulation world = MapPresets.CreateSimTrenchRat(700, seed, capacity, null);
            return new GameplaySim(world, new SimTerrainQueries(world, 700, 700), null, null);
        }

        public IGameplayOrderView View
        {
            get { return world.Gameplay; }
        }

        public float Clock
        {
            get { return world.Tick / (float)SimMath.TickRate; }
        }

        public int Spawn(SpawnArgs args)
        {
            int id = world.SpawnGameplayUnit(args);
            sides[id] = args.side;
            return id;
        }

        // Issues one order and steps a single fixed tick, returning the
        // Simulation verdict. Mirrors MatchRunner: one command per unit side
        // per call, canonical ordering inside Step.
        public CommandResult Order(int id, UnitOrder order, float x = 0f, float z = 0f,
            int target = -1, bool queue = false)
        {
            bool chaseOrBoard = order == UnitOrder.Chase || order == UnitOrder.Board;
            var command = new Command((byte)(int)sides[id], sequence++,
                CommandKind.GameplayOrder, (uint)id,
                chaseOrBoard ? target : (int)Math.Round(x * 100f),
                chaseOrBoard ? 0 : (int)Math.Round(z * 100f),
                queue ? 1 : 0, (ushort)order);
            CommandResult[] results = world.Step(new[] { command }).ToArray();
            AfterStep();
            return results[0];
        }

        public CommandResult PreferHeight(int id, PreferredHeight band)
        {
            var command = new Command((byte)(int)sides[id], sequence++,
                CommandKind.SetAirPreference, (uint)id, (int)band, 0, 0, 0);
            CommandResult[] results = world.Step(new[] { command }).ToArray();
            AfterStep();
            return results[0];
        }

        public CommandResult Unload(int vehicle)
        {
            var command = new Command((byte)(int)sides[vehicle], sequence++,
                CommandKind.Unload, (uint)vehicle);
            CommandResult[] results = world.Step(new[] { command }).ToArray();
            AfterStep();
            return results[0];
        }

        public void Damage(int id, int damageMhp)
        {
            world.ApplyGameplayExplosionDamage(id, damageMhp, Clock);
        }

        public void Step(int ticks = 1)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.Step(Array.Empty<Command>());
                AfterStep();
            }
        }

        // Live terrain construction on the gameplay world (ridges, plateaus).
        // Construction-only: patches must not overlap, per D-068.
        public bool Construct(params SurfacePatch[] patches)
        {
            world.Step(Array.Empty<Command>(), patches, out bool accepted);
            if (accepted)
                world.PublishNavigation(world.TerrainRevision);
            AfterStep();
            return accepted;
        }

        public int QuickestKill(int id, float x, float z, int slot)
        {
            return View.QuickestKill(id, x, z, slot, Clock);
        }

        public TrackedUnit Pose(int id)
        {
            TrackedUnit unit;
            if (!View.TryGetTrackedUnit(id, out unit))
                throw new InvalidOperationException("Expected unit " + id + " in the Simulation registry");
            return unit;
        }

        private void AfterStep()
        {
            IReadOnlyList<FiredShot> fired = View.FiredShots;
            firedTotal += fired.Count;
            for (int i = 0; i < fired.Count; i++)
            {
                if (fired[i].dist > maxShotDist)
                    maxShotDist = fired[i].dist;
            }
        }
    }
}
