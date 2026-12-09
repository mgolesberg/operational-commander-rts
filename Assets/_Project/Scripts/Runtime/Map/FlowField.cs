// Coarse flow-field pathfinding for large unit counts (SupCom style).
// One Dijkstra pass per destination over a coarse grid (default 10m
// cells), then every unit steers by O(1) flow lookup per step. Terrain
// costs fold vegetation/rough in; impassable-majority cells block.
// Pure C#, no allocations after setup.
using System;

namespace OCP
{
    public sealed class FlowField
    {
        public const float ClimbCost = 1f; // extra cost per meter climbed
        const float Diagonal = 1.4142135f;

        readonly int cw;
        readonly int ch;
        readonly float cellSize;
        readonly float minX;
        readonly float minZ;

        public float CellSize
        {
            get { return cellSize; }
        }
        readonly byte[] blocked;
        readonly float[] baseCost;
        readonly float[] height;
        readonly float[] dist;
        readonly float[] flowX;
        readonly float[] flowZ;
        readonly int[] heap; // 1-based binary heap of cell indices
        readonly int[] heapPos; // cell -> heap slot, -1 = not queued
        int heapCount;
        readonly int[] wantStamp; // early-exit marks, valid when == wantMark
        int wantMark;

        public int CoarseWidth
        {
            get { return cw; }
        }

        public int CoarseHeight
        {
            get { return ch; }
        }

        public FlowField(float minX, float minZ, float cellSize, int cw, int ch)
        {
            this.minX = minX;
            this.minZ = minZ;
            this.cellSize = cellSize;
            this.cw = cw;
            this.ch = ch;
            var cells = cw * ch;
            blocked = new byte[cells];
            baseCost = new float[cells];
            height = new float[cells];
            dist = new float[cells];
            flowX = new float[cells];
            flowZ = new float[cells];
            heap = new int[cells + 1];
            heapPos = new int[cells];
            wantStamp = new int[cells];
        }

        // Coarse cell index for a world position, clamped to the grid.
        public int CellIndex(float x, float z)
        {
            var ix = (int)((x - minX) / cellSize);
            var iz = (int)((z - minZ) / cellSize);
            if (ix < 0)
                ix = 0;
            else if (ix >= cw)
                ix = cw - 1;
            if (iz < 0)
                iz = 0;
            else if (iz >= ch)
                iz = ch - 1;
            return ix + iz * cw;
        }

        public bool IsBlockedCell(int cell)
        {
            return blocked[cell] != 0;
        }

        // One-time (or per terrain change) coarsening of the full map. A
        // coarse cell blocks when over half its full cells are impassable.
        public void BuildCoarse(ITerrainQueries map)
        {
            var full = (int)cellSize;
            for (var cz = 0; cz < ch; cz++)
            {
                for (var cx = 0; cx < cw; cx++)
                {
                    var x0 = (int)(minX + cx * cellSize);
                    var z0 = (int)(minZ + cz * cellSize);
                    var impassable = 0;
                    var total = 0;
                    var costSum = 0f;
                    var heightSum = 0f;
                    for (var z = z0; z < z0 + full; z++)
                    {
                        for (var x = x0; x < x0 + full; x++)
                        {
                            if (!map.InBounds(x, z))
                                continue;
                            total++;
                            heightSum += map.HeightAt(x, z);
                            if (!map.IsPassable(x, z))
                                impassable++;
                            else
                                costSum += map.MoveCostAt(x, z);
                        }
                    }
                    var c = cx + cz * cw;
                    if (total == 0 || impassable * 2 > total)
                    {
                        blocked[c] = 1;
                        baseCost[c] = float.PositiveInfinity;
                        height[c] = 0f;
                    }
                    else
                    {
                        blocked[c] = 0;
                        baseCost[c] = costSum / total;
                        height[c] = heightSum / total;
                    }
                }
            }
        }

        // Dijkstra from the goal cell, then flow vectors toward the goal.
        // Diagonals never cut blocked corners. Unreached cells get zero flow.
        public void ComputeGoal(float goalX, float goalZ)
        {
            ComputeGoal(goalX, goalZ, null, 0);
        }

        // Same flood, but stops as soon as every wanted cell is popped.
        // Popped cells are final, so their distances and flow vectors are
        // identical to a full run; unsettled cells keep zero flow. Pass an
        // empty set for the legacy full flood. Wanted cells must be unique;
        // blocked ones are skipped for termination (they never pop).
        public void ComputeGoal(float goalX, float goalZ, int[] wanted, int wantCount)
        {
            var cells = cw * ch;
            for (var i = 0; i < cells; i++)
            {
                dist[i] = float.PositiveInfinity;
                flowX[i] = 0f;
                flowZ[i] = 0f;
                heapPos[i] = -1;
            }
            heapCount = 0;
            var gx = (int)((goalX - minX) / cellSize);
            var gz = (int)((goalZ - minZ) / cellSize);
            if (gx < 0)
                gx = 0;
            else if (gx >= cw)
                gx = cw - 1;
            if (gz < 0)
                gz = 0;
            else if (gz >= ch)
                gz = ch - 1;
            var goal = gx + gz * cw;
            if (blocked[goal] != 0)
                return; // goal inside a wall: everything stays unreachable
            wantMark++;
            if (wantMark == int.MaxValue)
            {
                Array.Clear(wantStamp, 0, wantStamp.Length);
                wantMark = 1;
            }
            var remaining = 0;
            if (wanted != null)
            {
                for (var i = 0; i < wantCount; i++)
                {
                    var w = wanted[i];
                    if (w < 0 || w >= cells || blocked[w] != 0 || wantStamp[w] == wantMark)
                        continue;
                    wantStamp[w] = wantMark;
                    remaining++;
                }
            }
            dist[goal] = 0f;
            Push(goal);
            while (heapCount > 0)
            {
                var c = Pop();
                if (wantStamp[c] == wantMark)
                {
                    wantStamp[c] = 0;
                    remaining--;
                    if (remaining == 0)
                        break;
                }
                var cx = c % cw;
                var cz = c / cw;
                for (var dz = -1; dz <= 1; dz++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0)
                            continue;
                        var nx = cx + dx;
                        var nz = cz + dz;
                        if (nx < 0 || nz < 0 || nx >= cw || nz >= ch)
                            continue;
                        var n = nx + nz * cw;
                        if (blocked[n] != 0)
                            continue;
                        if (dx != 0 && dz != 0
                            && (blocked[cx + dx + cz * cw] != 0
                                || blocked[cx + (cz + dz) * cw] != 0))
                            continue; // no corner cutting
                        var step = (dx == 0 || dz == 0) ? 1f : Diagonal;
                        var climb = height[n] - height[c];
                        if (climb < 0f)
                            climb = 0f;
                        var through = dist[c]
                            + (baseCost[c] + baseCost[n]) * 0.5f * step * cellSize
                            + climb * ClimbCost;
                        if (through < dist[n])
                        {
                            dist[n] = through;
                            if (heapPos[n] < 0)
                                Push(n);
                            else
                                SiftUp(heapPos[n]);
                        }
                    }
                }
            }
            // Only settled (popped) cells vote or carry flow: after an early
            // exit, unpopped cells keep zero flow, so no unit can sample a
            // gradient built from non-final distances. A full flood pops
            // everything, so this pass is unchanged there. Popped cells keep
            // their exact full-run vectors: their best neighbor settled
            // strictly before them.
            for (var cz = 0; cz < ch; cz++)
            {
                for (var cx = 0; cx < cw; cx++)
                {
                    var c = cx + cz * cw;
                    if (blocked[c] != 0 || dist[c] == float.PositiveInfinity || heapPos[c] >= 0)
                        continue;
                    var bestDx = 0;
                    var bestDz = 0;
                    var best = dist[c];
                    for (var dz = -1; dz <= 1; dz++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dz == 0)
                                continue;
                            var nx = cx + dx;
                            var nz = cz + dz;
                            if (nx < 0 || nz < 0 || nx >= cw || nz >= ch)
                                continue;
                            var n = nx + nz * cw;
                            if (heapPos[n] >= 0 || dist[n] == float.PositiveInfinity)
                                continue;
                            if (dist[n] < best)
                            {
                                best = dist[n];
                                bestDx = dx;
                                bestDz = dz;
                            }
                        }
                    }
                    if (bestDx != 0 || bestDz != 0)
                    {
                        var len = MathF.Sqrt(bestDx * bestDx + bestDz * bestDz);
                        flowX[c] = bestDx / len;
                        flowZ[c] = bestDz / len;
                    }
                }
            }
        }

        // Nearest-cell flow direction; (0,0) when blocked or unreached.
        public void SampleDir(float x, float z, out float dx, out float dz)
        {
            var ix = (int)((x - minX) / cellSize);
            var iz = (int)((z - minZ) / cellSize);
            if (ix < 0)
                ix = 0;
            else if (ix >= cw)
                ix = cw - 1;
            if (iz < 0)
                iz = 0;
            else if (iz >= ch)
                iz = ch - 1;
            var c = ix + iz * cw;
            dx = flowX[c];
            dz = flowZ[c];
        }

        void Push(int cell)
        {
            heapCount++;
            heap[heapCount] = cell;
            heapPos[cell] = heapCount;
            SiftUp(heapCount);
        }

        int Pop()
        {
            var top = heap[1];
            heapPos[top] = -1;
            if (heapCount > 1)
            {
                heap[1] = heap[heapCount];
                heapPos[heap[1]] = 1;
            }
            heapCount--;
            var i = 1;
            while (true)
            {
                var left = i * 2;
                var right = left + 1;
                var smallest = i;
                if (left <= heapCount && dist[heap[left]] < dist[heap[smallest]])
                    smallest = left;
                if (right <= heapCount && dist[heap[right]] < dist[heap[smallest]])
                    smallest = right;
                if (smallest == i)
                    break;
                Swap(i, smallest);
                i = smallest;
            }
            return top;
        }

        void SiftUp(int i)
        {
            while (i > 1 && dist[heap[i]] < dist[heap[i / 2]])
            {
                Swap(i, i / 2);
                i /= 2;
            }
        }

        void Swap(int a, int b)
        {
            var tmp = heap[a];
            heap[a] = heap[b];
            heap[b] = tmp;
            heapPos[heap[a]] = a;
            heapPos[heap[b]] = b;
        }
    }
}
