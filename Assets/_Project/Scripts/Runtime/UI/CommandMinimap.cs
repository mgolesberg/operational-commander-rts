using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    internal sealed class CommandMinimap
    {
        const int Resolution = 128;
        readonly Plane[] planes = new Plane[6];
        List<Vector3> polygon = new List<Vector3>(12);
        List<Vector3> clipped = new List<Vector3>(12);
        Texture2D terrain;
        TerrainSnapshots source;
        uint terrainRevision;

        public void Draw(Rect bounds, ScenarioBootstrap driver, Camera camera, RtsCamera rtsCamera)
        {
            var map = driver.Terrain;
            if (map == null || bounds.width <= 2f)
                return;
            if (source != map || terrainRevision != map.Revision)
                BuildTexture(map);
            var scale = Mathf.Min(bounds.width / map.Width, bounds.height / map.Height);
            var size = new Vector2(map.Width * scale, map.Height * scale);
            var rect = new Rect(bounds.center - size * 0.5f, size);
            GUI.DrawTexture(rect, terrain);
            if (rtsCamera != null && GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                var mouse = Event.current.mousePosition;
                rtsCamera.JumpTo(new Vector3((mouse.x - rect.xMin) / scale, 0f, (rect.yMax - mouse.y) / scale));
            }
            if (Event.current.type != EventType.Repaint)
                return;

            var units = driver.Presentation.Units;
            for (var i = 0; i < units.Length; i++)
            {
                var unit = units[i];
                if (unit == null || !unit.TryGetSelectionPosition(out var position))
                    continue;
                var p = Project(rect, scale, position);
                if (!rect.Contains(p))
                    continue;
                var color = unit.selected ? Color.white : unit.side == driver.playerSide
                    ? new Color(0.23f, 0.9f, 1f) : new Color(1f, 0.46f, 0.22f);
                SelectedUnitPanel.Fill(new Rect(p.x - 1.5f, p.y - 1.5f, 3f, 3f), color);
            }

            if (camera != null)
                DrawCameraFootprint(rect, scale, map, camera);
        }

        static Vector2 Project(Rect rect, float scale, Vector3 point)
        {
            return new Vector2(rect.xMin + point.x * scale, rect.yMax - point.z * scale);
        }

        void BuildTexture(TerrainSnapshots map)
        {
            Release();
            source = map;
            terrainRevision = map.Revision;
            terrain = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var pixels = new Color32[Resolution * Resolution];
            for (var y = 0; y < Resolution; y++)
            {
                for (var x = 0; x < Resolution; x++)
                {
                    var cellX = x * map.Width / Resolution;
                    var cellZ = y * map.Height / Resolution;
                    var cell = map.Read(cellX, cellZ);
                    var ground = cell.Ground;
                    var color = ground == TerrainType.Water1m || ground == TerrainType.WaterDeep
                        ? new Color(0.20f, 0.42f, 0.55f)
                        : MapView.SubmeshColor(MapView.SubmeshAt(cell));
                    var shade = Mathf.Clamp(0.67f + cell.Elevation * 0.028f, 0.40f, 1f);
                    pixels[y * Resolution + x] = new Color(color.r * shade, color.g * shade, color.b * shade, 1f);
                }
            }
            terrain.SetPixels32(pixels);
            terrain.Apply(false, true);
        }

        void DrawCameraFootprint(Rect rect, float scale, TerrainSnapshots map, Camera camera)
        {
            var middle = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
            var ground = map.GroundPoint(middle, camera.farClipPlane, out var hit)
                ? hit.y : map.Read(map.Width / 2, map.Height / 2).Elevation;
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            // Clip the ground projection to the map and to the visible viewport above the HUD.
            var visibleBottom = Mathf.Clamp01((CommandHud.Panel.height - camera.pixelRect.yMin) / camera.pixelHeight);
            if (visibleBottom >= 1f)
                return;
            var left = camera.ViewportToWorldPoint(new Vector3(0f, visibleBottom, camera.nearClipPlane));
            var right = camera.ViewportToWorldPoint(new Vector3(1f, visibleBottom, camera.nearClipPlane));
            var farLeft = camera.ViewportToWorldPoint(new Vector3(0f, visibleBottom, camera.nearClipPlane + 1f));
            var bottom = new Plane(left, right, farLeft);
            var center = camera.ViewportToWorldPoint(new Vector3(0.5f, (1f + visibleBottom) * 0.5f, camera.nearClipPlane + 1f));
            if (!bottom.GetSide(center))
                bottom = bottom.flipped;

            polygon.Clear();
            polygon.Add(new Vector3(0f, ground, 0f));
            polygon.Add(new Vector3(map.Width, ground, 0f));
            polygon.Add(new Vector3(map.Width, ground, map.Height));
            polygon.Add(new Vector3(0f, ground, map.Height));
            foreach (var plane in planes)
                Clip(plane);
            Clip(bottom);

            var previous = GUI.matrix;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = Project(rect, scale, polygon[i]);
                var b = Project(rect, scale, polygon[(i + 1) % polygon.Count]);
                var delta = b - a;
                if (delta.sqrMagnitude < 0.01f)
                    continue;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
                SelectedUnitPanel.Fill(new Rect(a.x, a.y - 0.75f, delta.magnitude, 1.5f), Color.white);
                GUI.matrix = previous;
            }
        }

        void Clip(Plane plane)
        {
            if (polygon.Count == 0)
                return;
            clipped.Clear();
            var previous = polygon[polygon.Count - 1];
            var previousDistance = plane.GetDistanceToPoint(previous);
            foreach (var point in polygon)
            {
                var distance = plane.GetDistanceToPoint(point);
                if ((distance >= 0f) != (previousDistance >= 0f))
                    clipped.Add(Vector3.LerpUnclamped(previous, point, previousDistance / (previousDistance - distance)));
                if (distance >= 0f)
                    clipped.Add(point);
                previous = point;
                previousDistance = distance;
            }
            (polygon, clipped) = (clipped, polygon);
        }

        public void Release()
        {
            if (terrain != null)
                Object.Destroy(terrain);
            terrain = null;
            source = null;
        }
    }
}
