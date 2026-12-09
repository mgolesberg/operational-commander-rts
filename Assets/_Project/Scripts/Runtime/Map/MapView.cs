using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCP
{
    public static class MapView
    {
        public const int SubmeshCount = 11;
        public const int TreeBark = 9;
        public const int TreeCanopy = 10;
        public const int RoughLightVegetation = 7;
        public const int RoughThickVegetation = 8;

        public static Color SubmeshColor(int index)
        {
            switch (index)
            {
                case TreeBark:
                    return new Color(0.28f, 0.18f, 0.11f);
                case TreeCanopy:
                    return new Color(0.17f, 0.34f, 0.15f);
                case 1:
                    return new Color(0.45f, 0.43f, 0.4f); // road: gray
                case 2:
                    return Color.black; // impassable
                case 3:
                    return new Color(0.55f, 0.38f, 0.22f); // rough
                case 4:
                    return new Color(0.2f, 0.55f, 0.25f); // light veg
                case 5:
                    return new Color(0.1f, 0.35f, 0.15f); // thick veg
                case 6:
                    return new Color(0.4f, 0.25f, 0.12f); // tracks: brown
                default:
                    return new Color(0.76f, 0.7f, 0.5f); // open: tan
            }
        }

        public static int SubmeshAt(ITerrainQueries map, int x, int z)
        {
            var terrain = map.TerrainAt(x, z);
            if (terrain == TerrainType.Road)
                return 1;
            if (terrain == TerrainType.Impassable || terrain == TerrainType.WaterDeep)
                return 2;
            if (terrain == TerrainType.Water1m)
                return 0;

            var veg = map.VegAt(x, z);
            var rough = map.IsRough(x, z);
            if (rough && veg == VegLevel.Thick)
                return RoughThickVegetation;
            if (rough && veg == VegLevel.Light)
                return RoughLightVegetation;
            if (map.HasTracks(x, z))
                return 6;
            if (veg == VegLevel.Thick)
                return 5;
            if (veg == VegLevel.Light)
                return 4;
            return rough ? 3 : 0;
        }

        public static Mesh BuildChunk(ITerrainQueries map, int chunkX, int chunkZ, int chunkCells) =>
            BuildChunkDecimated(map, chunkX, chunkZ, chunkCells, 1);

        // Large maps use fewer ground samples and fewer trees per square meter.
        public static Mesh BuildChunkDecimated(ITerrainQueries map, int chunkX, int chunkZ, int quads, int stride)
        {
            int chunkCells = quads * stride;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var subTris = new List<int>[SubmeshCount];
            for (var i = 0; i < SubmeshCount; i++)
                subTris[i] = new List<int>();
            var x0 = chunkX * chunkCells;
            var z0 = chunkZ * chunkCells;
            var surface = new Dictionary<Vector3, int>();
            for (var z = z0; z < z0 + chunkCells && z < map.Height; z += stride)
            for (var x = x0; x < x0 + chunkCells && x < map.Width; x += stride)
            {
                int right = Mathf.Min(x + stride, map.Width);
                int far = Mathf.Min(z + stride, map.Height);
                int cx = (x + right) / 2;
                int cz = (z + far) / 2;
                var tris = subTris[SubmeshAt(map, cx, cz)];
                var sharp = stride == 1 && map.HasSharpSurface(x, z);
                var h = map.HeightAt(cx, cz);
                var a = new Vector3(x, sharp ? h : CornerHeight(map, x, z), z);
                var b = new Vector3(x, sharp ? h : CornerHeight(map, x, far), far);
                var c = new Vector3(right, sharp ? h : CornerHeight(map, right, far), far);
                var d = new Vector3(right, sharp ? h : CornerHeight(map, right, z), z);
                var i = SurfaceVertex(a);
                var j = SurfaceVertex(b);
                var k = SurfaceVertex(c);
                var l = SurfaceVertex(d);
                var centerHeight = sharp ? h : Mathf.Lerp(h, (a.y + b.y + c.y + d.y) * 0.25f, 0.25f);
                if (a.y == centerHeight && b.y == centerHeight && c.y == centerHeight && d.y == centerHeight)
                {
                    Triangle(tris, i, j, k);
                    Triangle(tris, i, k, l);
                }
                else
                {
                    var m = SurfaceVertex(new Vector3((x + right) * 0.5f, centerHeight, (z + far) * 0.5f));
                    Triangle(tris, i, j, m);
                    Triangle(tris, j, k, m);
                    Triangle(tris, k, l, m);
                    Triangle(tris, l, i, m);
                }
                if (stride == 1)
                {
                    AddCutWall(map, right, z, sharp, d, c, verts, uvs, tris);
                    AddCutWall(map, x, far, sharp, c, b, verts, uvs, tris);
                    AddDenseVegetation(map, x, z, new Vector3(x + 0.5f, centerHeight, z + 0.5f),
                        false, verts, uvs, subTris);
                }
                else if (stride >= 8)
                {
                    // Plant on the four radial edges of the center fan, with each foot on the rendered surface.
                    Vector3 center = new Vector3((x + right) * 0.5f, centerHeight, (z + far) * 0.5f);
                    Plant(a); Plant(b); Plant(c); Plant(d);

                    void Plant(Vector3 corner)
                    {
                        Vector3 foot = Vector3.Lerp(center, corner, 0.5f);
                        AddDenseVegetation(map, (int)foot.x, (int)foot.z, foot, true, verts, uvs, subTris);
                    }
                }
                else
                {
                    AddDenseVegetation(map, cx, cz, new Vector3((x + right) * 0.5f, centerHeight, (z + far) * 0.5f),
                        true, verts, uvs, subTris);
                }
            }

            int SurfaceVertex(Vector3 vertex)
            {
                if (surface.TryGetValue(vertex, out int index))
                    return index;
                index = verts.Count;
                surface.Add(vertex, index);
                verts.Add(vertex);
                uvs.Add(new Vector2(vertex.x, vertex.z));
                return index;
            }

            var mesh = new Mesh();
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = SubmeshCount;
            for (var i = 0; i < SubmeshCount; i++)
                mesh.SetTriangles(subTris[i], i);
            mesh.RecalculateNormals();
            return mesh;
        }

        static float CornerHeight(ITerrainQueries map, int x, int z)
        {
            float sum = 0f;
            int count = 0;
            for (int dz = -1; dz <= 0; dz++)
            for (int dx = -1; dx <= 0; dx++)
            {
                int cx = x + dx, cz = z + dz;
                if (!map.InBounds(cx, cz) || map.HasSharpSurface(cx, cz))
                    continue;
                sum += map.HeightAt(cx, cz);
                count++;
            }
            return count == 0 ? map.HeightAt(x, z) : sum / count;
        }

        static void AddCutWall(ITerrainQueries map, int nx, int nz, bool sharp, Vector3 a, Vector3 b,
            List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            if (!map.InBounds(nx, nz))
                return;
            bool neighborSharp = map.HasSharpSurface(nx, nz);
            if (!sharp && !neighborSharp)
                return;
            float h = map.HeightAt(nx, nz);
            var c = new Vector3(b.x, neighborSharp ? h : CornerHeight(map, (int)b.x, (int)b.z), b.z);
            var d = new Vector3(a.x, neighborSharp ? h : CornerHeight(map, (int)a.x, (int)a.z), a.z);
            if (a.y == d.y && b.y == c.y)
                return;
            // Split at the intersection if the two rim profiles cross.
            if ((a.y - d.y) * (b.y - c.y) < 0f)
            {
                var crossing = Vector3.Lerp(a, b, (a.y - d.y) / (a.y - d.y - b.y + c.y));
                AddWall(a, crossing, crossing, d);
                AddWall(crossing, b, c, crossing);
            }
            else
                AddWall(a, b, c, d);

            void AddWall(Vector3 p, Vector3 q, Vector3 r, Vector3 s)
            {
                int i = verts.Count;
                verts.Add(p); verts.Add(q); verts.Add(r); verts.Add(s);
                bool alongX = p.z == q.z;
                uvs.Add(new Vector2(alongX ? p.x : p.z, p.y));
                uvs.Add(new Vector2(alongX ? q.x : q.z, q.y));
                uvs.Add(new Vector2(alongX ? r.x : r.z, r.y));
                uvs.Add(new Vector2(alongX ? s.x : s.z, s.y));
                if (p.y + q.y < r.y + s.y)
                {
                    Triangle(tris, i, i + 2, i + 1);
                    Triangle(tris, i, i + 3, i + 2);
                }
                else
                {
                    Triangle(tris, i, i + 1, i + 2);
                    Triangle(tris, i, i + 2, i + 3);
                }
            }
        }

        static void AddDenseVegetation(ITerrainQueries map, int x, int z, Vector3 foot, bool coarse,
            List<Vector3> verts, List<Vector2> uvs, List<int>[] subTris)
        {
            if (map.VegAt(x, z) != VegLevel.Thick)
                return;

            // One candidate per 4 m square, with deterministic spacing and height.
            uint hash = unchecked((uint)(x / 4) * 0x9E3779B9u ^ (uint)(z / 4) * 0x85EBCA6Bu);
            hash ^= hash >> 16;
            hash = unchecked(hash * 0x7FEB352Du);
            hash ^= hash >> 15;
            if (!coarse && ((x & 3) != (int)(hash & 3) || (z & 3) != (int)((hash >> 2) & 3)))
                return;
            float scale = 0.8f + ((hash >> 8) & 255) * (0.45f / 255f);
            AddRing(0f, 0.20f, 2.3f, 0.13f, TreeBark);
            if (coarse)
            {
                AddRing(2.0f, 1.20f, 5.2f, 0f, TreeCanopy);
                return;
            }
            AddRing(1.7f, 0.28f, 2.4f, 1.20f, TreeCanopy);
            AddRing(2.4f, 1.20f, 3.6f, 0.80f, TreeCanopy);
            AddRing(3.6f, 0.80f, 5.1f, 0.04f, TreeCanopy);
            AddRing(5.1f, 0.04f, 5.2f, 0f, TreeCanopy);

            void AddRing(float lower, float lowerRadius, float upper, float upperRadius, int submesh)
            {
                int sides = coarse ? 4 : 6;
                for (int side = 0; side < sides; side++)
                {
                    float a = (side + 0.5f) * 2f * Mathf.PI / sides;
                    float b = a + 2f * Mathf.PI / sides;
                    var radialA = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    var radialB = new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b));
                    int i = verts.Count;
                    verts.Add(foot + scale * (radialA * lowerRadius + Vector3.up * lower));
                    verts.Add(foot + scale * (radialA * upperRadius + Vector3.up * upper));
                    verts.Add(foot + scale * (radialB * upperRadius + Vector3.up * upper));
                    verts.Add(foot + scale * (radialB * lowerRadius + Vector3.up * lower));
                    for (int j = 0; j < 4; j++) uvs.Add(Vector2.zero);
                    Triangle(subTris[submesh], i, i + 1, i + 2);
                    Triangle(subTris[submesh], i, i + 2, i + 3);
                }
            }
        }

        static void Triangle(List<int> tris, int a, int b, int c)
        {
            tris.Add(a);
            tris.Add(b);
            tris.Add(c);
        }
    }
}
