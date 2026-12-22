using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCP
{
    internal static class TeamMarker
    {
        static Mesh friendlyMesh;
        static Mesh opposingMesh;
        static Material friendlyMaterial;
        static Material opposingMaterial;

        public static void Attach(Transform unit, UnitDef def, bool friendly)
        {
            if (friendlyMesh == null)
            {
                friendlyMesh = BuildMesh(false);
                opposingMesh = BuildMesh(true);
                friendlyMaterial = BuildMaterial(TeamColorPalette.Get(lastFriendly = GameSettings.friendlyTeamColor));
                opposingMaterial = BuildMaterial(TeamColorPalette.Get(lastEnemy = GameSettings.enemyTeamColor));
            }
            var marker = new GameObject("Team marker");
            marker.transform.SetParent(unit, false);
            marker.transform.localPosition = new Vector3(0f, 0.12f, 0f);
            var size = Mathf.Max(1f, def.lengthM, def.widthM) + 0.6f;
            marker.transform.localScale = new Vector3(size, 1f, size);
            marker.AddComponent<MeshFilter>().sharedMesh = friendly ? friendlyMesh : opposingMesh;
            var renderer = marker.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = friendly ? friendlyMaterial : opposingMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        static TeamColor lastFriendly, lastEnemy;

        internal static void UpdateColors()
        {
            if (friendlyMaterial == null)
                return;
            if (lastFriendly != GameSettings.friendlyTeamColor)
                SetColor(friendlyMaterial, TeamColorPalette.Get(lastFriendly = GameSettings.friendlyTeamColor));
            if (lastEnemy != GameSettings.enemyTeamColor)
                SetColor(opposingMaterial, TeamColorPalette.Get(lastEnemy = GameSettings.enemyTeamColor));
        }

        static Mesh BuildMesh(bool split)
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            for (var side = -1; side <= 1; side += 2)
            {
                var x = side * 0.65f;
                if (split)
                {
                    AddBar(vertices, indices, x, -0.46f, -0.10f);
                    AddBar(vertices, indices, x, 0.10f, 0.46f);
                }
                else
                    AddBar(vertices, indices, x, -0.46f, 0.46f);
            }
            var mesh = new Mesh { name = split ? "Split team marker" : "Solid team marker" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            return mesh;
        }

        static void AddBar(List<Vector3> vertices, List<int> indices, float x, float start, float end)
        {
            var i = vertices.Count;
            vertices.Add(new Vector3(x - 0.06f, 0f, start));
            vertices.Add(new Vector3(x - 0.06f, 0f, end));
            vertices.Add(new Vector3(x + 0.06f, 0f, end));
            vertices.Add(new Vector3(x + 0.06f, 0f, start));
            indices.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }

        static Material BuildMaterial(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Unlit/Color");
            var material = new Material(shader);
            SetColor(material, color);
            return material;
        }

        static void SetColor(Material material, Color color) =>
            material.SetColor(material.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", color);
    }
}
