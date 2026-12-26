using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCP
{
    internal sealed class StrategicSymbolBatch : System.IDisposable
    {
        const string ResourcePath = "StrategicSymbols/";
        const float ReferenceHeight = 1080f;

        [System.Serializable]
        sealed class Layout
        {
            public Entry[] entries;
        }

        [System.Serializable]
        sealed class Entry
        {
            public string name;
            public bool friendly;
            public int x, y, width, height;
        }

        internal readonly struct Symbol
        {
            internal readonly Rect uv;
            internal readonly float aspectHeight;

            internal Symbol(Rect uv, float aspectHeight)
            {
                this.uv = uv;
                this.aspectHeight = aspectHeight;
            }
        }

        readonly Dictionary<(string, bool), Symbol> symbols = new();
        readonly List<Vector3> vertices;
        readonly List<Vector2> uvs;
        readonly List<Color32> colors;
        readonly int[] indices;
        readonly Mesh mesh;
        readonly Material material;

        Rect viewport;
        internal Camera Camera { get; private set; }
        internal float ReferencePixelsPerMeter { get; private set; }

        internal StrategicSymbolBatch(int capacity)
        {
            var atlas = Resources.Load<Texture2D>(ResourcePath + "Atlas");
            var shader = Resources.Load<Shader>(ResourcePath + "Tint");
            var layout = Resources.Load<TextAsset>(ResourcePath + "Layout");
            foreach (var entry in JsonUtility.FromJson<Layout>(layout.text).entries)
            {
                var uv = new Rect((float)entry.x / atlas.width, (float)entry.y / atlas.height,
                    (float)entry.width / atlas.width, (float)entry.height / atlas.height);
                symbols.Add((entry.name, entry.friendly), new Symbol(uv, (float)entry.height / entry.width));
            }
            material = new Material(shader) { mainTexture = atlas };
            mesh = new Mesh { name = "Strategic symbols" };
            if (capacity * 4 > ushort.MaxValue)
                mesh.indexFormat = IndexFormat.UInt32;
            mesh.MarkDynamic();
            vertices = new List<Vector3>(capacity * 4);
            uvs = new List<Vector2>(capacity * 4);
            colors = new List<Color32>(capacity * 4);
            indices = new int[capacity * 6];
            for (int i = 0; i < capacity; i++)
            {
                int v = i * 4, j = i * 6;
                indices[j] = v;
                indices[j + 1] = v + 1;
                indices[j + 2] = v + 2;
                indices[j + 3] = v + 2;
                indices[j + 4] = v + 1;
                indices[j + 5] = v + 3;
            }
        }

        internal Symbol Find(UnitDef def, bool friendly)
        {
            var name = ResolveSymbolName(def, (candidate, side) => symbols.ContainsKey((candidate, side)));
            return name != null && symbols.TryGetValue((name, friendly), out var symbol) ? symbol : default;
        }

        // Shared name resolution for the world batch and the IMGUI portraits:
        // an explicit valid name wins, otherwise fall back to the automatic pick.
        internal static string ResolveSymbolName(UnitDef def, System.Func<string, bool, bool> exists)
        {
            if (def != null && !string.IsNullOrWhiteSpace(def.strategicSymbol))
            {
                var authoredName = def.strategicSymbol.Trim().ToLowerInvariant();
                if (exists(authoredName, true) || exists(authoredName, false))
                    return authoredName;
                Debug.LogWarning($"Unknown strategic symbol '{def.strategicSymbol}' on {def.name}. Using the automatic symbol.", def);
            }

            return def == null ? null : def.prototypeVehicleShape switch
            {
                PrototypeVehicleShape.Tank or PrototypeVehicleShape.Mech => "armor",
                PrototypeVehicleShape.Buggy => "motorized-reconnaissance",
                PrototypeVehicleShape.MortarCarrier => "mortar",
                PrototypeVehicleShape.Sovereign => "field-artillery",
                _ when def.air => def.detonates ? "uav-attack-strike" : "uav",
                _ when def.unitClass == "infantry" => "infantry",
                _ => null
            };
        }

        internal void Begin(Camera camera)
        {
            Camera = camera;
            viewport = camera.pixelRect;
            ReferencePixelsPerMeter = camera.orthographic
                ? ReferenceHeight / (2f * camera.orthographicSize)
                : ReferenceHeight * 0.5f * camera.projectionMatrix.m11;
            vertices.Clear();
            uvs.Clear();
            colors.Clear();
        }

        internal void Add(Vector3 center, Symbol symbol, float widthAtReference, Color32 tint, out Rect hitRect)
        {
            float width = widthAtReference * viewport.height / ReferenceHeight;
            float height = width * symbol.aspectHeight;
            hitRect = new Rect(center.x - width / 2f, center.y - height / 2f, width, height);
            if (!viewport.Overlaps(hitRect))
            {
                hitRect = default;
                return;
            }

            float x0 = 2f * (hitRect.xMin - viewport.xMin) / viewport.width - 1f;
            float y0 = 2f * (hitRect.yMin - viewport.yMin) / viewport.height - 1f;
            float x1 = x0 + 2f * width / viewport.width;
            float y1 = y0 + 2f * height / viewport.height;
            vertices.Add(new Vector3(x0, y0, 0f));
            vertices.Add(new Vector3(x1, y0, 0f));
            vertices.Add(new Vector3(x0, y1, 0f));
            vertices.Add(new Vector3(x1, y1, 0f));
            uvs.Add(new Vector2(symbol.uv.xMin, symbol.uv.yMin));
            uvs.Add(new Vector2(symbol.uv.xMax, symbol.uv.yMin));
            uvs.Add(new Vector2(symbol.uv.xMin, symbol.uv.yMax));
            uvs.Add(new Vector2(symbol.uv.xMax, symbol.uv.yMax));
            for (int i = 0; i < 4; i++)
                colors.Add(tint);
        }

        internal void Draw(Camera camera)
        {
            if (camera != Camera || vertices.Count == 0)
                return;
            // Drop the old triangle indices before shrinking the vertex buffer.
            if (vertices.Count < mesh.vertexCount)
                mesh.Clear();
            mesh.SetVertices(vertices, 0, vertices.Count, MeshUpdateFlags.DontRecalculateBounds);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetIndices(indices, 0, vertices.Count / 4 * 6, MeshTopology.Triangles, 0, false);
            if (material.SetPass(0))
                Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
        }

        public void Dispose()
        {
            Object.Destroy(mesh);
            Object.Destroy(material);
        }
    }
}
