using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    internal sealed class SelectedUnitPanel
    {
        const float Gap = 4f;
        readonly List<Unit> units = new List<Unit>();
        Vector2 scroll;
        GUIStyle nameStyle;

        public void Refresh()
        {
            UnitSelection.CopySelected(units);
            units.RemoveAll(unit => unit == null || !unit.isActiveAndEnabled || unit.CurrentHealth <= 0f);
            if (units.Count == 0)
                scroll = Vector2.zero;
        }

        public void Draw(Rect bounds)
        {
            if (bounds.width <= 4f || bounds.height <= 20f)
                return;
            nameStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 11, clipping = TextClipping.Clip };
            Fill(bounds, new Color(0.075f, 0.13f, 0.17f));
            var title = units.Count == 0 ? "No units selected" : units.Count + " selected";
            GUI.Label(new Rect(bounds.x + 6f, bounds.y, bounds.width - 12f, 21f), title);
            if (units.Count == 0)
                return;

            var view = new Rect(bounds.x + 4f, bounds.y + 22f, bounds.width - 8f, bounds.height - 26f);
            if (view.width < 26f || view.height < 18f)
                return;
            var tileHeight = Mathf.Min(67f, view.height - Gap);
            var columns = Mathf.Max(1, Mathf.FloorToInt((view.width + Gap) / 86f));
            var rows = (units.Count + columns - 1) / columns;
            if (rows * (tileHeight + Gap) > view.height)
                columns = Mathf.Max(1, Mathf.FloorToInt((view.width - 16f + Gap) / 86f));
            rows = (units.Count + columns - 1) / columns;
            var contentHeight = rows * (tileHeight + Gap);
            var contentWidth = view.width - (contentHeight > view.height ? 16f : 0f);
            var tileWidth = Mathf.Min(108f, (contentWidth - (columns - 1) * Gap) / columns);
            scroll.y = Mathf.Clamp(scroll.y, 0f, Mathf.Max(0f, contentHeight - view.height));
            scroll = GUI.BeginScrollView(view, scroll, new Rect(0f, 0f, contentWidth, contentHeight));
            for (var i = 0; i < units.Count; i++)
            {
                var row = i / columns;
                var y = row * (tileHeight + Gap);
                if (y + tileHeight < scroll.y || y > scroll.y + view.height)
                    continue;
                DrawUnit(new Rect(i % columns * (tileWidth + Gap), y, tileWidth, tileHeight), units[i]);
            }
            GUI.EndScrollView();
        }

        void DrawUnit(Rect rect, Unit unit)
        {
            Fill(rect, new Color(0.12f, 0.20f, 0.26f));
            var name = unit.def != null ? unit.def.name : unit.gameObject.name;
            GUI.Label(new Rect(rect.x + 2f, rect.y, rect.width - 4f, 16f), name, nameStyle);
            var portrait = unit.def != null ? unit.def.billboard : null;
            if (portrait != null && rect.height > 40f)
                GUI.DrawTexture(new Rect(rect.x + 4f, rect.y + 16f, rect.width - 8f, rect.height - 38f), portrait, ScaleMode.ScaleToFit);
            var health = unit.CurrentHealth.ToString("0.#") + " / " + unit.CurrentMaxHealth.ToString("0.#");
            if (rect.height >= 35f)
                GUI.Label(new Rect(rect.x, rect.yMax - 22f, rect.width, 15f), health, nameStyle);
            var track = new Rect(rect.x + 4f, rect.yMax - 6f, rect.width - 8f, 4f);
            Fill(track, new Color(0.025f, 0.04f, 0.05f));
            var fraction = unit.HealthFraction;
            track.width *= fraction;
            Fill(track, Unit.HealthColor(fraction));
        }

        internal static void Fill(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
