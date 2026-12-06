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
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.19f, 0f), new Vector3(w * 0.70f, h * 0.38f, l * 0.40f)),
                        new Box(new Vector3(0f, h * 0.23f, l * 0.43f), new Vector3(w * 0.10f, h * 0.12f, l * 0.62f))
                    };
                    break;
                case PrototypeVehicleShape.Buggy:
                    body = new[]
                    {
                        new Box(new Vector3(0f, h * 0.22f, 0f), new Vector3(w, h * 0.44f, l)),
                        new Box(new Vector3(0f, h * 0.63f, l * 0.18f), new Vector3(w * 0.78f, h * 0.38f, l * 0.46f))
                    };
                    mountOffset = new Vector3(0f, h * 0.62f, -l * 0.30f);
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.08f, l * 0.08f), new Vector3(w * 0.19f, h * 0.20f, l * 0.38f))
                    };
                    break;
                default:
                    body = new[] { new Box(new Vector3(0f, h * 0.30f, 0f), new Vector3(w, h * 0.60f, l)) };
                    mountOffset = new Vector3(0f, h * 0.60f, 0f);
                    var inclination = Quaternion.Euler(-62f, 0f, 0f);
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.05f, 0f), new Vector3(w * 0.54f, h * 0.10f, l * 0.32f)),
                        new Box(new Vector3(0f, h * 0.10f, 0f) + inclination * Vector3.forward * (l * 0.11f),
                            new Vector3(w * 0.12f, w * 0.12f, l * 0.22f), inclination)
                    };
                    break;
            }
            hull = BuildMesh(def.name + " hull", body, true);
            mount = BuildMesh(def.name + " mount", weapon, false);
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
            return BuildMesh("Infantry block", new[] { new Box(Vector3.zero, Vector3.one) }, true);
        }

        static Mesh BuildMesh(string name, Box[] boxes, bool teamPanels)
        {
            var vertices = new List<Vector3>(24 * boxes.Length);
            var uv = new List<Vector2>(vertices.Capacity);
            var textured = new List<int>(36 * boxes.Length);
            var panels = new List<int>();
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
                    var start = vertices.Count;
                    vertices.Add(box.center + box.rotation * Vector3.Scale(corner, box.size) * 0.5f);
                    vertices.Add(box.center + box.rotation * Vector3.Scale(corner + 2f * right, box.size) * 0.5f);
                    vertices.Add(box.center + box.rotation * Vector3.Scale(normal + right + up, box.size) * 0.5f);
                    vertices.Add(box.center + box.rotation * Vector3.Scale(corner + 2f * up, box.size) * 0.5f);
                    uv.AddRange(new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up });
                    var indices = teamPanels && face >= 2 && face <= 4 ? panels : textured;
                    indices.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
                }
            }
            var mesh = new Mesh { name = name, subMeshCount = teamPanels ? 2 : 1 };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(textured, 0);
            if (teamPanels)
                mesh.SetTriangles(panels, 1);
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
