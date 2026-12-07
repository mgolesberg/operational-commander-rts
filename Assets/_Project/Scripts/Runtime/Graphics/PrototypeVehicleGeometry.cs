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
        public readonly Vector3 mountOffset;

        readonly struct Box
        {
            public readonly Vector3 center;
            public readonly Vector3 size;
            public readonly Quaternion rotation;

            public Box(Vector3 center, Vector3 size) : this(center, size, Quaternion.identity) { }

            public Box(Vector3 center, Vector3 size, Quaternion rotation)
            {
                this.center = center;
                this.size = size;
                this.rotation = rotation;
            }
        }

        PrototypeVehicleGeometry(UnitDef def)
        {
            var w = def.widthM;
            var h = def.heightM;
            var l = def.lengthM;
            Box[] body;
            Box[] weapon;
            switch (def.prototypeVehicleShape)
            {
                case PrototypeVehicleShape.Tank:
                    body = new[] { new Box(new Vector3(0f, h * 0.29f, 0f), new Vector3(w, h * 0.58f, l)) };
                    mountOffset = new Vector3(0f, h * 0.58f, l * 0.04f);
                    var barrelStart = l * 0.18f;
                    var barrelEnd = l * 0.5f + def.gunOverhangM - mountOffset.z;
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.21f, 0f), new Vector3(w * 0.70f, h * 0.42f, l * 0.40f)),
                        new Box(new Vector3(0f, h * 0.23f, (barrelStart + barrelEnd) * 0.5f),
                            new Vector3(w * 0.10f, h * 0.12f, barrelEnd - barrelStart))
                    };
                    break;
                case PrototypeVehicleShape.Buggy:
                    body = new[] { new Box(new Vector3(0f, h * 0.40f, 0f), new Vector3(w, h * 0.80f, l)) };
                    mountOffset = new Vector3(0f, h * 0.80f, -l * 0.30f);
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.095f, l * 0.08f), new Vector3(w * 0.19f, h * 0.21f, l * 0.38f))
                    };
                    break;
                default:
                    body = new[] { new Box(new Vector3(0f, h * 0.30f, 0f), new Vector3(w, h * 0.60f, l)) };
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
            if (!cache.TryGetValue(def, out var geometry))
            {
                geometry = new PrototypeVehicleGeometry(def);
                cache.Add(def, geometry);
            }
            return geometry;
        }

        public static Mesh BuildInfantryBox()
        {
            return BuildMesh("Infantry block", new[] { new Box(Vector3.zero, Vector3.one) });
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
