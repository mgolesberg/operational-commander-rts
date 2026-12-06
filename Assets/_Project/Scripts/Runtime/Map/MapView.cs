using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCP
{
    // Chunked map rendering: stepped tops + cliff skirts, one submesh per
    // surface look (see SubmeshCount) so plain Standard/URP-Lit
    // materials work in both pipelines. Overlays win over base with
    // rough vegetation > tracks > vegetation > rough. Full map = 250m chunks
    // (20x20); frustum culling handles the rest. LOD comes later.
    public static class MapView
    {
        public const int SubmeshCount = 9;
        public const int RoughLightVegetation = 7;
        public const int RoughThickVegetation = 8;

        public static Color SubmeshColor(int index)
        {
            switch (index)
            {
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

        public static int SubmeshAt(MapData map, int x, int z)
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

        public static Mesh BuildChunk(MapData map, int chunkX, int chunkZ, int chunkCells)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var subTris = new List<int>[SubmeshCount];
            for (var i = 0; i < SubmeshCount; i++)
                subTris[i] = new List<int>();
            var x0 = chunkX * chunkCells;
            var z0 = chunkZ * chunkCells;
            for (var z = z0; z < z0 + chunkCells && z < map.height; z++)
            {
                for (var x = x0; x < x0 + chunkCells && x < map.width; x++)
                {
                    var h = map.HeightAt(x, z);
                    var tris = subTris[SubmeshAt(map, x, z)];
                    AddQuad(verts, uvs, tris,
                        new Vector3(x, h, z), new Vector3(x, h, z + 1),
                        new Vector3(x + 1, h, z + 1), new Vector3(x + 1, h, z), false);
                    SkirtToward(verts, uvs, tris, map, x, z, h, x - 1, z, 0);
                    SkirtToward(verts, uvs, tris, map, x, z, h, x + 1, z, 1);
                    SkirtToward(verts, uvs, tris, map, x, z, h, x, z - 1, 2);
                    SkirtToward(verts, uvs, tris, map, x, z, h, x, z + 1, 3);
                }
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

        // Cliff skirt on the side facing (nx,nz) when that neighbor is lower.
        // Side ids: 0=-X, 1=+X, 2=-Z, 3=+Z. Windings face outward (+Y tops).
        static void SkirtToward(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris, MapData map,
            int x, int z, short h, int nx, int nz, int side)
        {
            if (!map.InBounds(nx, nz))
                return;
            var hn = map.HeightAt(nx, nz);
            if (hn >= h)
                return;
            switch (side)
            {
                case 0:
                    AddQuad(verts, uvs, tris,
                        new Vector3(x, hn, z), new Vector3(x, hn, z + 1),
                        new Vector3(x, h, z + 1), new Vector3(x, h, z), false);
                    break;
                case 1:
                    AddQuad(verts, uvs, tris,
                        new Vector3(x + 1, hn, z), new Vector3(x + 1, hn, z + 1),
                        new Vector3(x + 1, h, z + 1), new Vector3(x + 1, h, z), true);
                    break;
                case 2:
                    AddQuad(verts, uvs, tris,
                        new Vector3(x, hn, z), new Vector3(x + 1, hn, z),
                        new Vector3(x + 1, h, z), new Vector3(x, h, z), true);
                    break;
                default:
                    AddQuad(verts, uvs, tris,
                        new Vector3(x, hn, z + 1), new Vector3(x + 1, hn, z + 1),
                        new Vector3(x + 1, h, z + 1), new Vector3(x, h, z + 1), false);
                    break;
            }
        }

        static void AddQuad(
            List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool flip)
        {
            var baseIndex = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            verts.Add(d);

            // World-space UVs align tiles across chunks. Skirts tile along elevation.
            if (a.y == d.y)
            {
                uvs.Add(new Vector2(a.x, a.z));
                uvs.Add(new Vector2(b.x, b.z));
                uvs.Add(new Vector2(c.x, c.z));
                uvs.Add(new Vector2(d.x, d.z));
            }
            else
            {
                var alongX = a.z == b.z;
                uvs.Add(new Vector2(alongX ? a.x : a.z, a.y));
                uvs.Add(new Vector2(alongX ? b.x : b.z, b.y));
                uvs.Add(new Vector2(alongX ? c.x : c.z, c.y));
                uvs.Add(new Vector2(alongX ? d.x : d.z, d.y));
            }

            if (!flip)
            {
                tris.Add(baseIndex);
                tris.Add(baseIndex + 1);
                tris.Add(baseIndex + 2);
                tris.Add(baseIndex);
                tris.Add(baseIndex + 2);
                tris.Add(baseIndex + 3);
            }
            else
            {
                tris.Add(baseIndex);
                tris.Add(baseIndex + 2);
                tris.Add(baseIndex + 1);
                tris.Add(baseIndex);
                tris.Add(baseIndex + 3);
                tris.Add(baseIndex + 2);
            }
        }
    }
}
