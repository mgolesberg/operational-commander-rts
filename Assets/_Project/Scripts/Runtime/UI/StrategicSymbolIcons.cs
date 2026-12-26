using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    // IMGUI portraits backed by the StrategicSymbols atlas (SVG source in
    // docs-rts/symbols/). Replaces the deleted AI billboard/portrait textures
    // in the HUD roster and the command weapon cards.
    internal static class StrategicSymbolIcons
    {
        const string ResourcePath = "StrategicSymbols/";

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

        readonly struct Icon
        {
            internal readonly Rect uv;
            internal readonly float aspectHeight;

            internal Icon(Rect uv, float aspectHeight)
            {
                this.uv = uv;
                this.aspectHeight = aspectHeight;
            }
        }

        static readonly Dictionary<(string, bool), Icon> icons = new();
        static readonly HashSet<string> warnedMissing = new();
        static Texture2D atlas;
        static bool loaded;

        static bool EnsureLoaded()
        {
            if (loaded)
                return atlas != null;
            loaded = true;
            atlas = Resources.Load<Texture2D>(ResourcePath + "Atlas");
            var layout = Resources.Load<TextAsset>(ResourcePath + "Layout");
            if (atlas == null || layout == null)
            {
                Debug.LogWarning("OCP: StrategicSymbols atlas or layout missing from Resources.");
                return false;
            }
            foreach (var entry in JsonUtility.FromJson<Layout>(layout.text).entries)
            {
                var uv = new Rect((float)entry.x / atlas.width, (float)entry.y / atlas.height,
                    (float)entry.width / atlas.width, (float)entry.height / atlas.height);
                icons[(entry.name, entry.friendly)] = new Icon(uv, (float)entry.height / entry.width);
            }
            return true;
        }

        internal static bool HasSymbol(string name, bool friendly)
        {
            if (!EnsureLoaded() || string.IsNullOrWhiteSpace(name))
                return false;
            return icons.ContainsKey((name.Trim().ToLowerInvariant(), friendly));
        }

        internal static string ResolveUnitSymbol(UnitDef def) =>
            StrategicSymbolBatch.ResolveSymbolName(def, HasSymbol);

        internal static bool TryGetAspect(string name, bool friendly, out float aspectHeight)
        {
            aspectHeight = 1f;
            if (!EnsureLoaded() || string.IsNullOrWhiteSpace(name))
                return false;
            if (icons.TryGetValue((name.Trim().ToLowerInvariant(), friendly), out var icon))
            {
                aspectHeight = icon.aspectHeight;
                return true;
            }
            return false;
        }

        // Team tint matching the world icons: white fill takes the team color,
        // black glyphs stay black.
        internal static Color TeamTint(bool friendly)
        {
            var tint = (Color)TeamColorPalette.Get(
                friendly ? GameSettings.friendlyTeamColor : GameSettings.enemyTeamColor);
            if (QualitySettings.activeColorSpace == ColorSpace.Linear)
                tint = tint.linear;
            return tint;
        }

        // Draws the symbol upright, aspect-preserved and centered in rect.
        // Returns false (drawing nothing) when the atlas or entry is missing.
        internal static bool Draw(Rect rect, string name, bool friendly) =>
            Draw(rect, name, friendly, Color.white);

        internal static bool Draw(Rect rect, string name, bool friendly, Color tint)
        {
            if (!EnsureLoaded() || string.IsNullOrWhiteSpace(name))
                return false;
            var key = name.Trim().ToLowerInvariant();
            if (!icons.TryGetValue((key, friendly), out var icon))
            {
                if (warnedMissing.Add(key + (friendly ? "|F" : "|H")))
                    Debug.LogWarning($"OCP: no {(friendly ? "friendly" : "hostile")} strategic symbol '{key}' in the atlas.");
                return false;
            }
            var fitted = rect;
            var wantHeight = rect.width * icon.aspectHeight;
            if (wantHeight <= rect.height)
            {
                fitted.height = wantHeight;
                fitted.y += (rect.height - wantHeight) * 0.5f;
            }
            else
            {
                fitted.width = rect.height / icon.aspectHeight;
                fitted.x += (rect.width - fitted.width) * 0.5f;
                fitted.height = rect.height;
            }
            var previous = GUI.color;
            GUI.color = tint;
            GUI.DrawTextureWithTexCoords(fitted, atlas, icon.uv, true);
            GUI.color = previous;
            return true;
        }
    }
}
