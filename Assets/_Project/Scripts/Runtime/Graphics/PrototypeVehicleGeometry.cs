using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    public enum PrototypeVehicleShape { None, Tank, Buggy, MortarCarrier }

    internal sealed class PrototypeVehicleGeometry
    {
        static readonly Dictionary<UnitDef, PrototypeVehicleGeometry> cache = new();

        public readonly Mesh hull;
        public readonly Mesh mount;
        public readonly Mesh barrel;
        public readonly Mesh windscreen;
        public readonly Vector3 barrelOffset;
        public readonly Vector3 mountOffset;
        readonly Vector3 authoredSize;
        readonly PrototypeVehicleShape authoredShape;
        readonly float authoredOverhang;

        readonly struct Box
        {
            public readonly Vector3 center;
            public readonly Vector3 size;
            public readonly Quaternion rotation;
            public readonly Vector3 roof;

            public Box(Vector3 center, Vector3 size, float roofWidth, float roofLength, float roofOffset)
                : this(center, size, Quaternion.identity)
            {
                roof = new Vector3(roofWidth, roofLength, roofOffset);
            }

            public Box(Vector3 center, Vector3 size) : this(center, size, Quaternion.identity) { }

            public Box(Vector3 center, Vector3 size, Quaternion rotation)
            {
                this.center = center;
                this.size = size;
                this.rotation = rotation;
                roof = new Vector3(1f, 1f, 0f);
            }
        }

        PrototypeVehicleGeometry(UnitDef def)
        {
            var w = def.widthM;
            var h = def.heightM;
            var l = def.lengthM;
            authoredSize = new Vector3(w, h, l);
            authoredShape = def.prototypeVehicleShape;
            authoredOverhang = def.gunOverhangM;
            Box[] body;
            Box[] weapon;
            switch (def.prototypeVehicleShape)
            {
                case PrototypeVehicleShape.Tank:
                    body = new[]
                    {
                        new Box(new Vector3(0f, h * 0.37f, 0f), new Vector3(w * 0.95f, h * 0.42f, l),
                            0.84f, 0.78f, -0.04f)
                    };
                    mountOffset = new Vector3(0f, h * 0.58f, l * 0.04f);
                    var barrelStart = l * 0.18f;
                    var barrelEnd = l * 0.5f + def.gunOverhangM - mountOffset.z;
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.21f, 0f), new Vector3(w * 0.70f, h * 0.42f, l * 0.40f), 0.73f, 0.74f, -0.05f)
                    };
                    var barrelLength = barrelEnd - barrelStart;
                    barrelOffset = new Vector3(0f, h * 0.23f, barrelStart);
                    barrel = BuildBarrel(def.name + " barrel", barrelLength, h * 0.067f);
                    break;
                case PrototypeVehicleShape.Buggy:
                    body = new[]
                    {
                        new Box(new Vector3(0f, h * 0.32f, 0f), new Vector3(w * 0.61f, h * 0.30f, l),
                            0.92f, 0.83f, -0.06f),
                        new Box(new Vector3(0f, h * 0.54f, -l * 0.08f),
                            new Vector3(w * 0.57f, h * 0.28f, l * 0.62f), 0.78f, 0.60f, -0.12f),
                        new Box(new Vector3(0f, h * 0.73f, -l * 0.30f),
                            new Vector3(w * 0.43f, h * 0.14f, l * 0.22f), 0.84f, 0.88f, 0f)
                    };
                    windscreen = BuildWindscreen(w, h, l);
                    mountOffset = new Vector3(0f, h * 0.80f, -l * 0.30f);
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.095f, l * 0.08f), new Vector3(w * 0.19f, h * 0.21f, l * 0.38f))
                    };
                    break;
                default:
                    body = new[]
                    {
                        new Box(new Vector3(0f, h * 0.37f, 0f), new Vector3(w * 0.90f, h * 0.46f, l),
                            0.89f, 0.84f, -0.025f),
                        new Box(new Vector3(0f, h * 0.64f, l * 0.28f),
                            new Vector3(w * 0.68f, h * 0.22f, l * 0.31f), 0.81f, 0.67f, -0.10f)
                    };
                    mountOffset = new Vector3(0f, h * 0.60f, 0f);
                    var inclination = Quaternion.Euler(-62f, 0f, 0f);
                    var tubeLength = Mathf.Min(l * 0.22f, h * 0.30f);
                    var tubeWidth = Mathf.Min(w * 0.12f, h * 0.16f);
                    var tubeAxis = inclination * Vector3.forward;
                    var tubeHalfHeight = (tubeAxis.y * tubeLength + Mathf.Abs(tubeAxis.z) * tubeWidth) * 0.5f;
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.05f, 0f), new Vector3(w * 0.54f, h * 0.10f, l * 0.32f)),
                        new Box(new Vector3(0f, h * 0.40f - tubeHalfHeight, tubeAxis.z * tubeLength * 0.5f),
                            new Vector3(tubeWidth, tubeWidth, tubeLength), inclination)
                    };
                    break;
            }
            hull = BuildMesh(def.name + " hull", body);
            mount = BuildMesh(def.name + " mount", weapon, teamStrips: false);
        }

        public static PrototypeVehicleGeometry For(UnitDef def)
        {
            if (!cache.TryGetValue(def, out var geometry)
                || geometry.hull == null || geometry.mount == null
                || (def.prototypeVehicleShape == PrototypeVehicleShape.Tank && geometry.barrel == null)
                || geometry.authoredSize != new Vector3(def.widthM, def.heightM, def.lengthM)
                || geometry.authoredShape != def.prototypeVehicleShape || geometry.authoredOverhang != def.gunOverhangM)
            {
                geometry = new PrototypeVehicleGeometry(def);
                cache[def] = geometry;
            }
            return geometry;
        }

        static Mesh BuildWindscreen(float width, float height, float length)
        {
            const float lower = 0.40f;
            const float upper = 0.68f;
            Vector3 Corner(float elevation, float side)
            {
                float t = Mathf.InverseLerp(lower, upper, elevation);
                return new Vector3(side * width * Mathf.Lerp(0.24f, 0.18f, t),
                    height * elevation, length * Mathf.Lerp(0.232f, 0.071f, t));
            }
            var mesh = new Mesh
            {
                name = "Buggy windscreen",
                vertices = new[] { Corner(0.52f, -1f), Corner(0.52f, 1f), Corner(0.66f, 1f), Corner(0.66f, -1f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            mesh.RecalculateNormals();
            return mesh;
        }

        static Mesh BuildBarrel(string name, float length, float radius)
        {
            const int segments = 12;
            float[] lengths = { 0f, length * 0.14f, length * 0.90f, length * 0.94f, length, length, length * 0.97f };
            float[] widths = { 1.2f, 1.2f, 0.80f, 1f, 1f, 0.59f, 0.59f };
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            for (int ring = 0; ring < lengths.Length; ring++)
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * 2f * Mathf.PI / segments;
                vertices.Add(new Vector3(Mathf.Cos(angle) * radius * widths[ring],
                    Mathf.Sin(angle) * radius * widths[ring], lengths[ring]));
                uv.Add(new Vector2(i / (float)segments, lengths[ring] / length));
                if (ring == 0 || i == segments)
                    continue;
                int c = vertices.Count - 1;
                int a = c - segments - 1;
                triangles.Add(a); triangles.Add(a + 1); triangles.Add(c + 1);
                triangles.Add(a); triangles.Add(c + 1); triangles.Add(c);
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        public static Mesh BuildInfantryBox() => BuildMesh("Unit block", new[] { new Box(Vector3.zero, Vector3.one) });

        public static Mesh BuildInfantryBody() => BuildMesh("Infantry upper body", new[]
        {
            new Box(new Vector3(0f, 0.66f, 0f), new Vector3(0.66f, 0.38f, 0.48f), 0.93f, 0.87f, 0f),
            new Box(new Vector3(0f, 0.91f, 0.02f), new Vector3(0.42f, 0.18f, 0.36f), 0.72f, 0.76f, 0f),
            new Box(new Vector3(-0.41f, 0.66f, 0.12f), new Vector3(0.18f, 0.27f, 0.28f), 0.85f, 0.89f, 0f),
            new Box(new Vector3(0.41f, 0.66f, 0.14f), new Vector3(0.18f, 0.24f, 0.32f), 0.85f, 0.89f, 0f)
        });

        public static Mesh BuildInfantryLeg() => BuildMesh("Infantry leg", new[]
        {
            new Box(new Vector3(0f, -0.23f, 0f), new Vector3(0.24f, 0.46f, 0.26f), 1.15f, 1.14f, 0f),
            new Box(new Vector3(0f, -0.43f, 0.07f), new Vector3(0.26f, 0.06f, 0.39f))
        }, teamStrips: false);

        // Separate kneeling pose, not a Y-squish of the standing rig. Deep
        // crouch: head top lands near 0.52 of unit height (~1.04 m on the 2 m
        // infantry def, matching the 1 m sim kneel profile) with one knee
        // down and the other foot planted forward.
        public static Mesh BuildInfantryKneelingBody() => BuildMesh("Infantry kneeling upper body", new[]
        {
            new Box(new Vector3(0f, 0.25f, 0.03f), new Vector3(0.66f, 0.38f, 0.48f), 0.93f, 0.87f, 0f),
            new Box(new Vector3(0f, 0.43f, 0.05f), new Vector3(0.42f, 0.18f, 0.36f), 0.72f, 0.76f, 0f),
            new Box(new Vector3(-0.41f, 0.25f, 0.13f), new Vector3(0.18f, 0.27f, 0.28f), 0.85f, 0.89f, 0f),
            new Box(new Vector3(0.41f, 0.25f, 0.15f), new Vector3(0.18f, 0.24f, 0.32f), 0.85f, 0.89f, 0f)
        });

        public static Mesh BuildInfantryKneelingLower() => BuildMesh("Infantry kneeling legs", new[]
        {
            new Box(new Vector3(-0.17f, 0.17f, -0.06f), new Vector3(0.24f, 0.28f, 0.26f), 1.15f, 1.14f, 0f),
            new Box(new Vector3(-0.17f, 0.04f, -0.22f), new Vector3(0.22f, 0.08f, 0.42f)),
            new Box(new Vector3(0.17f, 0.15f, 0.16f), new Vector3(0.24f, 0.30f, 0.24f), 1.15f, 1.14f, 0f),
            new Box(new Vector3(0.17f, 0.29f, 0.0f), new Vector3(0.24f, 0.18f, 0.44f)),
            new Box(new Vector3(0.17f, 0.03f, 0.22f), new Vector3(0.26f, 0.06f, 0.39f))
        }, teamStrips: false);

        public static Mesh BuildRunningGear(string name, float radius, float halfStraight, float width, int rollers)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var hubs = new List<int>();
            const int segments = 16;
            AddDrum(0f, radius, halfStraight, width, triangles);
            for (var i = 0; i < rollers; i++)
            {
                float z = rollers == 1 ? 0f : Mathf.Lerp(-halfStraight, halfStraight, i / (rollers - 1f));
                AddDrum(z, radius * (rollers == 1 ? 0.59f : 0.69f), 0f, width * 1.08f, hubs);
                AddDrum(z, radius * 0.24f, 0f, width * 1.14f, triangles);
            }
            var mesh = new Mesh { name = name, subMeshCount = 2 };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetTriangles(hubs, 1);
            mesh.RecalculateNormals();
            return mesh;

            void AddDrum(float z, float r, float straight, float span, List<int> indices)
            {
                // Two semicircles and the straight top/bottom of each track loop.
                int count = straight > 0f ? segments + 2 : segments;
                for (int i = 0; i < count; i++)
                {
                    Vector2 a = Profile(i), b = Profile((i + 1) % count);
                    float right = span * 0.5f, left = -right;
                    var al = new Vector3(left, a.x, a.y);
                    var bl = new Vector3(left, b.x, b.y);
                    var ar = new Vector3(right, a.x, a.y);
                    var br = new Vector3(right, b.x, b.y);
                    AddFace(al, bl, br, ar);
                    AddFace(new Vector3(left, 0f, z), bl, al);
                    AddFace(new Vector3(right, 0f, z), ar, br);
                }

                Vector2 Profile(int index)
                {
                    int half = segments / 2;
                    bool rear = index > half;
                    int step = straight > 0f && rear ? index - 1 : index;
                    float angle = step * 2f * Mathf.PI / segments;
                    return new Vector2(r * Mathf.Cos(angle),
                        z + r * Mathf.Sin(angle) + (rear ? -straight : straight));
                }

                void AddFace(Vector3 a, Vector3 b, Vector3 c, Vector3? d = null)
                {
                    int first = vertices.Count;
                    vertices.Add(a); vertices.Add(b); vertices.Add(c);
                    indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
                    if (d.HasValue)
                    {
                        vertices.Add(d.Value);
                        indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
                    }
                }
            }
        }

        static Mesh BuildMesh(string name, Box[] boxes, bool teamStrips = true)
        {
            var vertices = new List<Vector3>(72 * boxes.Length);
            var uv = new List<Vector2>(vertices.Capacity);
            var textured = new List<int>(72 * boxes.Length);
            var strips = new List<int>(36 * boxes.Length);
            var normals = new[]
            {
                Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down
            };
            foreach (var box in boxes)
            {
                for (var face = 0; face < normals.Length; face++)
                {
                    var normal = normals[face];
                    var up = Mathf.Abs(normal.y) > 0.5f ? Vector3.forward : Vector3.up;
                    var right = Vector3.Cross(up, normal);
                    var corner = normal - right - up;
                    const float stripStart = 0.40f;
                    const float stripEnd = 0.60f;
                    if (teamStrips)
                    {
                        AddBand(0f, stripStart, textured);
                        AddBand(stripStart, stripEnd, strips);
                        AddBand(stripEnd, 1f, textured);
                    }
                    else
                    {
                        AddBand(0f, 1f, textured);
                    }

                    void AddBand(float bottom, float top, List<int> indices)
                    {
                        var start = vertices.Count;
                        AddCorner(0f, bottom);
                        AddCorner(1f, bottom);
                        AddCorner(1f, top);
                        AddCorner(0f, top);
                        indices.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
                    }

                    void AddCorner(float u, float v)
                    {
                        var point = corner + 2f * (right * u + up * v);
                        float roofBlend = (point.y + 1f) * 0.5f;
                        point.x *= Mathf.Lerp(1f, box.roof.x, roofBlend);
                        point.z = point.z * Mathf.Lerp(1f, box.roof.y, roofBlend) + box.roof.z * roofBlend;
                        vertices.Add(box.center + box.rotation * Vector3.Scale(point, box.size) * 0.5f);
                        uv.Add(new Vector2(u, v));
                    }
                }
            }
            var mesh = new Mesh { name = name, subMeshCount = teamStrips ? 2 : 1 };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(textured, 0);
            if (teamStrips)
                mesh.SetTriangles(strips, 1);
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
