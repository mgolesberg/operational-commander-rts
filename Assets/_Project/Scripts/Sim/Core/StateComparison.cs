using System;
using System.IO;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        // Intended for diagnostics after a hash mismatch, outside the authoritative tick.
        public string FindFirstDifference(Simulation other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            if (gameplayOrders != null || other.gameplayOrders != null)
            {
                if ((gameplayOrders == null) != (other.gameplayOrders == null)) return "simulation mode";
                return ComputeStateHash().AsSpan().SequenceEqual(other.ComputeStateHash()) ? null : "gameplay state";
            }
            if (Tick != other.Tick) return "tick";
            if (Seed != other.Seed || WidthCm != other.WidthCm || HeightCm != other.HeightCm ||
                Capacity != other.Capacity || !types.AsSpan().SequenceEqual(other.types))
                return "match configuration or unit content";
            if (nextId != other.nextId || !free.AsSpan(0, freeCount).SequenceEqual(other.free.AsSpan(0, other.freeCount)))
                return "unit allocator";
            if (Count != other.Count) return "active unit count";
            if (!active.AsSpan(0, Count).SequenceEqual(other.active.AsSpan(0, other.Count)))
                return "active slot order";
            for (int i = 0; i < Count; i++)
            {
                int s = active[i];
                string unit = $"unit {ids[s]}";
                if (ids[s] != other.ids[s] || type[s] != other.type[s] || team[s] != other.team[s]) return unit + " identity";
                if (x[s] != other.x[s] || y[s] != other.y[s] || z[s] != other.z[s]) return unit + " position";
                if (yaw[s] != other.yaw[s]) return unit + " orientation";
                if (vx[s] != other.vx[s] || vy[s] != other.vy[s] || vz[s] != other.vz[s]) return unit + " velocity";
                if (rx[s] != other.rx[s] || ry[s] != other.ry[s] || rz[s] != other.rz[s]) return unit + " movement residual";
                if (surfaceIds[s] != other.surfaceIds[s]) return unit + " surface";
                if (health[s] != other.health[s]) return unit + " health";
            }
            for (int i = 0; i < random.Length; i++)
                if (random[i].Increment != other.random[i].Increment || random[i].State != other.random[i].State)
                    return $"PRNG stream {i}";
            if ((terrain == null) != (other.terrain == null)) return "base heightfield";
            if (terrain != null)
            {
                using var left = new MemoryStream();
                using var right = new MemoryStream();
                using var leftWriter = new BinaryWriter(left);
                using var rightWriter = new BinaryWriter(right);
                terrain.WriteState(leftWriter);
                other.terrain.WriteState(rightWriter);
                if (!left.ToArray().AsSpan().SequenceEqual(right.ToArray())) return "terrain";
            }
            string groups = CompareGroups(other);
            if (groups != null) return groups;
            return CompareTacticalOrders(other) ?? CompareMixedOrderQueues(other);
        }
    }
}
