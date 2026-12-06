using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    internal sealed class SelectedUnitPanel
    {
        const float Height = 100f;
        const float Gap = 6f;
        const float CardMinWidth = 112f;
        const float CardMaxWidth = 196f;
        readonly List<Unit> units = new List<Unit>();
        int page;

        Rect Bounds
        {
            get
            {
                var desiredWidth = Mathf.Max(224f, Mathf.Min(720f, 16f + units.Count * (CardMinWidth + Gap)));
                var width = Mathf.Min(desiredWidth, Mathf.Max(1f, Screen.width - 24f));
                return new Rect((Screen.width - width) * 0.5f, Screen.height - 218f, width, Height);
            }
        }

        public bool Contains(Vector2 point)
        {
            return units.Count > 0 && Bounds.Contains(point);
        }

        public void Refresh()
        {
            UnitSelection.CopySelected(units);
            units.RemoveAll(unit => unit == null || !unit.isActiveAndEnabled || unit.health <= 0f);
        }

        public void Draw()
        {
            if (units.Count == 0)
            {
                page = 0;
                return;
            }

            var bounds = Bounds;
            var columns = Mathf.Max(1, Mathf.FloorToInt((bounds.width - 16f + Gap) / (CardMinWidth + Gap)));
            var pages = (units.Count + columns - 1) / columns;
            page = Mathf.Clamp(page, 0, pages - 1);
            var cardWidth = Mathf.Min(CardMaxWidth, (bounds.width - 16f - (columns - 1) * Gap) / columns);
            var previousColor = GUI.color;
            var previousEnabled = GUI.enabled;
            Fill(bounds, new Color(0.055f, 0.095f, 0.13f, 0.97f));
            GUI.color = Color.white;
            GUI.BeginGroup(bounds);
            GUI.Label(new Rect(8f, 2f, bounds.width - 16f, 22f), units.Count + " selected");
            if (pages > 1)
            {
                var right = bounds.width - 8f;
                GUI.enabled = previousEnabled && page > 0;
                if (GUI.Button(new Rect(right - 108f, 3f, 25f, 20f), "<"))
                    page--;
                GUI.enabled = previousEnabled && page < pages - 1;
                if (GUI.Button(new Rect(right - 25f, 3f, 25f, 20f), ">"))
                    page++;
                GUI.enabled = previousEnabled;
                GUI.Label(new Rect(right - 75f, 2f, 47f, 22f), (page + 1) + "/" + pages);
            }
            var first = page * columns;
            var shown = Mathf.Min(columns, units.Count - first);
            var left = (bounds.width - (shown * cardWidth + (shown - 1) * Gap)) * 0.5f;
            for (var i = 0; i < shown; i++)
                DrawUnit(new Rect(left + i * (cardWidth + Gap), 26f, cardWidth, 66f), units[first + i]);
            GUI.EndGroup();
            GUI.color = previousColor;
        }

        static void DrawUnit(Rect rect, Unit unit)
        {
            if (unit == null)
                return;
            Fill(rect, new Color(0.12f, 0.20f, 0.26f));
            var name = unit.def != null ? unit.def.name : unit.gameObject.name;
            GUI.Label(new Rect(rect.x + 5f, rect.y + 1f, rect.width - 10f, 19f), name);
            var portrait = unit.def != null ? unit.def.billboard : null;
            if (portrait != null)
                GUI.DrawTexture(new Rect(rect.x + 5f, rect.y + 21f, 33f, 29f), portrait, ScaleMode.ScaleToFit);
            var health = unit.health.ToString("0.#") + " / " + unit.maxHealth.ToString("0.#");
            var textLeft = portrait != null ? 39f : 5f;
            GUI.Label(new Rect(rect.x + textLeft, rect.y + 23f, rect.width - textLeft - 5f, 22f), health);

            var track = new Rect(rect.x + 5f, rect.y + 53f, rect.width - 10f, 7f);
            Fill(track, new Color(0.025f, 0.04f, 0.05f));
            var fraction = unit.HealthFraction;
            track.width *= fraction;
            Fill(track, Unit.HealthColor(fraction));
        }

        static void Fill(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
