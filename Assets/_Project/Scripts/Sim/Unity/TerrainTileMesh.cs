using System;
using System.Collections.Generic;
using Sim.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sim.Unity
{
    // Builds a single caller-selected tile. All vertices come from the simulation's
    // height lattices. The resulting mesh is presentation data.
    public static class TerrainTileMesh
    {
        private sealed class Builder
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<int> indices = new List<int>();
            private readonly int left, bottom;
            private readonly List<Vector3> polygon = new List<Vector3>(8);
            private readonly List<Vector3> inside = new List<Vector3>(8);
            private readonly List<Vector3> outside = new List<Vector3>(8);

            internal Builder(int left, int bottom)
            {
                this.left = left;
                this.bottom = bottom;
            }

            internal void AddVertex(int x, int y, int height)
            {
                vertices.Add(new Vector3(x - left, height, y - bottom));
            }

            internal void AddBaseTriangle(int a, int b, int c, List<SurfacePatch> patches)
            {
                if (patches == null)
                {
                    AddTriangle(a, b, c);
                    return;
                }
                polygon.Clear();
                polygon.Add(vertices[a]);
                polygon.Add(vertices[b]);
                polygon.Add(vertices[c]);
                SubtractPatches(polygon, patches, 0);
            }

            private void SubtractPatches(List<Vector3> shape, List<SurfacePatch> patches, int index)
            {
                if (shape.Count < 3) return;
                if (index == patches.Count)
                {
                    AddPolygon(shape);
                    return;
                }

                SurfacePatch patch = patches[index];
                Vector3[] input = shape.ToArray();
                // At each edge emit the part outside the rectangle and carry
                // the inside part to the next edge. The last inside is replaced.
                for (int edge = 0; edge < 4 && input.Length >= 3; edge++)
                {
                    inside.Clear();
                    outside.Clear();
                    bool horizontalAxis = edge < 2;
                    float boundary;
                    switch (edge)
                    {
                        case 0: boundary = patch.Left - left; break;
                        case 1: boundary = patch.Right - left; break;
                        case 2: boundary = patch.Bottom - bottom; break;
                        default: boundary = patch.Top - bottom; break;
                    }
                    bool higher = edge == 0 || edge == 2;
                    Split(input, horizontalAxis, boundary, higher, inside, outside);
                    Vector3[] carry = inside.ToArray();
                    // Split uses shared scratch lists, so pass independent input
                    // whenever another patch still needs to clip the outside.
                    if (index + 1 == patches.Count) AddPolygon(outside);
                    else SubtractPatches(new List<Vector3>(outside), patches, index + 1);
                    input = carry;
                }
            }

            private static void Split(Vector3[] input, bool xAxis, float boundary, bool higher,
                List<Vector3> inside, List<Vector3> outside)
            {
                Vector3 last = input[input.Length - 1];
                float lastValue = xAxis ? last.x : last.z;
                bool lastIn = higher ? lastValue >= boundary : lastValue <= boundary;
                foreach (Vector3 point in input)
                {
                    float value = xAxis ? point.x : point.z;
                    bool isIn = higher ? value >= boundary : value <= boundary;
                    if (isIn != lastIn)
                    {
                        float t = (boundary - lastValue) / (value - lastValue);
                        Vector3 crossing = Vector3.LerpUnclamped(last, point, t);
                        inside.Add(crossing);
                        outside.Add(crossing);
                    }
                    (isIn ? inside : outside).Add(point);
                    last = point;
                    lastValue = value;
                    lastIn = isIn;
                }
            }

            private void AddPolygon(List<Vector3> polygon)
            {
                if (polygon.Count < 3) return;
                int first = vertices.Count;
                vertices.AddRange(polygon);
                for (int i = 1; i < polygon.Count - 1; i++)
                {
                    Vector3 normal = Vector3.Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0]);
                    if (normal.y > 0f) AddTriangle(first, first + i, first + i + 1);
                }
            }

            internal void AddTriangle(int a, int b, int c)
            {
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }

            internal void AddPatch(SurfacePatch patch, int right, int top)
            {
                int x0 = Math.Max(left, patch.Left);
                int y0 = Math.Max(bottom, patch.Bottom);
                int x1 = Math.Min(right, patch.Right);
                int y1 = Math.Min(top, patch.Top);
                int spacing = patch.SampleSpacingCm;
                int stride = (x1 - x0) / spacing + 1;
                int rows = (y1 - y0) / spacing + 1;
                int first = vertices.Count;
                for (int y = 0; y < rows; y++)
                for (int x = 0; x < stride; x++)
                {
                    int worldX = x0 + x * spacing;
                    int worldY = y0 + y * spacing;
                    AddVertex(worldX, worldY, patch.VertexElevationCm((worldX - patch.Left) / spacing,
                        (worldY - patch.Bottom) / spacing));
                }
                for (int y = 0; y < rows - 1; y++)
                for (int x = 0; x < stride - 1; x++)
                {
                    int sw = first + y * stride + x;
                    AddTriangle(sw, sw + stride, sw + stride + 1);
                    AddTriangle(sw, sw + stride + 1, sw + 1);
                }
            }

            internal Mesh Finish()
            {
                for (int i = 0; i < vertices.Count; i++) vertices[i] *= 0.01f;
                var mesh = new Mesh { name = "Simulation terrain tile", indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(vertices);
                mesh.SetTriangles(indices, 0);
                mesh.RecalculateNormals();
                return mesh;
            }
        }

        public static Vector3 Position(int tileX, int tileY, Vector3Int originCm) =>
            new Vector3(((long)tileX * Heightfield.TileCm - originCm.x) * 0.01f,
                -(long)originCm.y * 0.01f, ((long)tileY * Heightfield.TileCm - originCm.z) * 0.01f);

        public static Mesh Build(Simulation simulation, int tileX, int tileY)
        {
            Heightfield ground = simulation.BaseTerrain;
            if (ground == null) throw new InvalidOperationException("World has no terrain.");
            if ((uint)tileX >= (uint)ground.TilesX || (uint)tileY >= (uint)ground.TilesY)
                throw new ArgumentOutOfRangeException("Tile coordinates are outside the map.");

            int left = tileX * Heightfield.TileCm;
            int bottom = tileY * Heightfield.TileCm;
            int right = left + Heightfield.TileCm;
            int top = bottom + Heightfield.TileCm;
            var patches = new List<SurfacePatch>();
            simulation.ReadTerrainFeatures(new BoundsCm(left, bottom, right - 1, top - 1), patches);
            const int side = Heightfield.SamplesPerTile;
            const int stride = side + 1;
            const int spacing = Heightfield.SampleCm;
            var edited = new Dictionary<int, List<SurfacePatch>>();
            foreach (SurfacePatch patch in patches)
            {
                int minX = (Math.Max(left, patch.Left) - left) / spacing;
                int minY = (Math.Max(bottom, patch.Bottom) - bottom) / spacing;
                int maxX = (Math.Min(right, patch.Right) - 1 - left) / spacing;
                int maxY = (Math.Min(top, patch.Top) - 1 - bottom) / spacing;
                for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    int cell = y * side + x;
                    if (!edited.TryGetValue(cell, out List<SurfacePatch> overlapping))
                    {
                        overlapping = new List<SurfacePatch>();
                        edited.Add(cell, overlapping);
                    }
                    overlapping.Add(patch);
                }
            }

            var builder = new Builder(left, bottom);
            for (int y = 0; y <= side; y++)
            for (int x = 0; x <= side; x++)
                builder.AddVertex(left + x * spacing, bottom + y * spacing,
                    ground.TileSample(tileX, tileY, x, y) * 10);

            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                edited.TryGetValue(y * side + x, out List<SurfacePatch> overlaps);
                int sw = y * stride + x;
                builder.AddBaseTriangle(sw, sw + stride, sw + stride + 1, overlaps);
                builder.AddBaseTriangle(sw, sw + stride + 1, sw + 1, overlaps);
            }
            foreach (SurfacePatch patch in patches) builder.AddPatch(patch, right, top);
            return builder.Finish();
        }
    }
}
