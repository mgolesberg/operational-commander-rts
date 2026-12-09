using System;
using System.Collections.Generic;
using Sim.Core;
using Sim.Protocol;
using UnityEngine;

namespace Sim.Unity
{
    // The client owns its interpolation buffers. Stepping and coordinates remain authoritative.
    public sealed class SnapshotPresenter
    {
        private readonly Simulation simulation;
        private Dictionary<uint, UnitSnapshot> previous;
        private Dictionary<uint, UnitSnapshot> current;

        public SnapshotPresenter(Simulation simulation)
        {
            this.simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
            previous = new Dictionary<uint, UnitSnapshot>(simulation.Capacity);
            current = new Dictionary<uint, UnitSnapshot>(simulation.Capacity);
            Capture();
        }

        public void Step(ReadOnlySpan<Command> commands) =>
            Step(commands, ReadOnlySpan<SurfacePatch>.Empty, out _);

        public void Step(ReadOnlySpan<Command> commands, ReadOnlySpan<SurfacePatch> construction,
            out bool constructionAccepted)
        {
            simulation.Step(commands, construction, out constructionAccepted);
            Dictionary<uint, UnitSnapshot> reuse = previous;
            previous = current;
            current = reuse;
            Capture();
        }

        public Vector3 GetSurfacePosition(int x, int y, Vector3Int originCm)
        {
            SurfaceSample sample = simulation.GetSurface(x, y);
            return RelativePosition(x, y, sample.ElevationCm, originCm);
        }

        public bool TryGetPosition(uint id, float fraction, Vector3Int originCm, out Vector3 position)
        {
            if (!current.TryGetValue(id, out UnitSnapshot end))
            {
                position = default;
                return false;
            }
            Vector3 endPosition = RelativePosition(end, originCm);
            position = previous.TryGetValue(id, out UnitSnapshot start)
                ? Vector3.Lerp(RelativePosition(start, originCm), endPosition, fraction)
                : endPosition;
            return true;
        }

        private void Capture()
        {
            current.Clear();
            for (int i = 0; i < simulation.Count; i++)
            {
                UnitSnapshot unit = simulation.GetUnit(i);
                current.Add(unit.Id, unit);
            }
        }

        private static Vector3 RelativePosition(UnitSnapshot unit, Vector3Int originCm) =>
            RelativePosition(unit.X, unit.Y, unit.Z, originCm);

        private static Vector3 RelativePosition(int x, int y, int z, Vector3Int originCm) =>
            new Vector3(((long)x - originCm.x) * 0.01f,
                ((long)z - originCm.y) * 0.01f, ((long)y - originCm.z) * 0.01f);
    }
}
