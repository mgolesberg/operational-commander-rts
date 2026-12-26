using System.Collections.Generic;
using Sim.Core;
using Sim.Protocol;
using UnityEngine;

namespace OCP
{
    internal sealed class SelectedUnitPanel
    {
        const float Gap = 4f;
        static readonly string[] EngagementModes = { "Engage on Explicit Orders", "Fire at Will" };
        static readonly string[] EngageDistances = { "100%", "75%", "50%" };
        static readonly AutoEngageDistance[] DistanceChoices =
            { AutoEngageDistance.Full, AutoEngageDistance.ThreeQuarters, AutoEngageDistance.Half };
        readonly List<Unit> units = new List<Unit>();
        readonly List<(string Name, string Status)> weaponRows = new List<(string, string)>();
        Unit inspectedUnit;
        Vector2 scroll;
        GUIStyle nameStyle;
        GUIStyle criticalStyle;

        public void Refresh()
        {
            UnitSelection.CopySelected(units);
            units.RemoveAll(unit => unit == null || !unit.isActiveAndEnabled || unit.CurrentHealth <= 0f);
            var single = units.Count == 1 ? units[0] : null;
            if (single != inspectedUnit || units.Count == 0)
                scroll = Vector2.zero;
            inspectedUnit = single;
        }

        public void Draw(Rect bounds, ScenarioBootstrap driver)
        {
            if (bounds.width <= 4f || bounds.height <= 20f)
                return;
            nameStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 11, clipping = TextClipping.Clip };
            criticalStyle ??= new GUIStyle(nameStyle) { fontStyle = FontStyle.Bold };
            Fill(bounds, new Color(0.075f, 0.13f, 0.17f));
            var title = units.Count == 0 ? "No units selected" : units.Count + " selected";
            GUI.Label(new Rect(bounds.x + 6f, bounds.y, bounds.width - 12f, 21f), title);
            if (units.Count == 0)
                return;

            var view = new Rect(bounds.x + 4f, bounds.y + 22f, bounds.width - 8f, bounds.height - 26f);
            DrawEngagement(ref view, driver);
            if (view.width < 26f || view.height < 18f)
                return;
            if (units.Count == 1 && units[0].def != null)
            {
                DrawSingle(view, units[0], driver);
                return;
            }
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
                var tileUnit = units[i];
                DrawUnit(new Rect(i % columns * (tileWidth + Gap), y, tileWidth, tileHeight),
                    tileUnit, tileUnit.side == driver.playerSide);
            }
            GUI.EndScrollView();
        }

        void DrawEngagement(ref Rect view, ScenarioBootstrap driver)
        {
            var match = driver.Match;
            if (view.height < 22f)
                return;

            int modes = 0, distances = 0;
            bool rangeEnabled = false;
            foreach (var unit in units)
            {
                if (unit.side != driver.playerSide ||
                    !match.Orders.TryGetEngagement(unit.unitId, out var mode, out var distance, out var hasDistance))
                    continue;
                modes |= 1 << (int)mode;
                if (hasDistance)
                {
                    distances |= 1 << (int)distance;
                    rangeEnabled |= mode == EngageMode.AnyTarget;
                }
            }
            if (modes == 0)
                return;

            int modeIndex = modes == 1 ? (int)EngageMode.ExplicitOnly : modes == 2 ? (int)EngageMode.AnyTarget : -1;
            int chosen = GUI.Toolbar(new Rect(view.x, view.y, view.width, 21f), modeIndex, EngagementModes);
            if (chosen >= 0 && chosen != modeIndex)
                IssueEngagement(driver, CommandKind.SetEngageMode, chosen);
            view.yMin += 24f;

            if (distances == 0 || view.height < 22f)
                return;
            int distanceIndex = -1;
            for (int i = 0; i < DistanceChoices.Length; i++)
                if (distances == 1 << (int)DistanceChoices[i])
                    distanceIndex = i;
            var enabled = GUI.enabled;
            GUI.enabled = enabled && rangeEnabled;
            float labelWidth = Mathf.Min(145f, view.width * 0.55f);
            GUI.Label(new Rect(view.x, view.y, labelWidth, 21f),
                view.width >= 310f ? "Auto-Engage Distance" : "Auto-Engage");
            chosen = GUI.Toolbar(new Rect(view.x + labelWidth, view.y, view.width - labelWidth, 21f),
                distanceIndex, EngageDistances);
            GUI.enabled = enabled;
            if (chosen >= 0 && chosen != distanceIndex)
                IssueEngagement(driver, CommandKind.SetAutoEngageDistance, (int)DistanceChoices[chosen]);
            view.yMin += 24f;
        }

        void IssueEngagement(ScenarioBootstrap driver, CommandKind kind, int value)
        {
            foreach (var unit in units)
                if (unit.side == driver.playerSide &&
                    driver.Match.Orders.TryGetEngagement(unit.unitId, out _, out _, out var hasDistance) &&
                    (kind == CommandKind.SetEngageMode || hasDistance))
                    driver.Match.IssueAbilityCommand(unit.unitId, kind, value);
        }

        void DrawSingle(Rect view, Unit unit, ScenarioBootstrap driver)
        {
            var def = unit.def;
            var wide = view.width >= 340f;
            var orders = driver.Match.Orders;
            bool isAir = orders.IsAir(unit.unitId);
            weaponRows.Clear();
            for (int slot = 0; slot < Simulation.GameplayUnits.MaxSlots; slot++)
            {
                if (!orders.TryGetPropelledWeaponStatus(unit.unitId, slot, out int rounds, out int capacity,
                    out long? milliseconds))
                    continue;
                var weapon = slot < def.weapons.Count ? def.weapons[slot] as PropelledWeaponDef : null;
                if (slot == 0 && weapon == null)
                    weapon = def.TerminalWarhead;
                string next = rounds == 0 ? "Out of ammo" : milliseconds switch
                {
                    null => "Disabled",
                    0L => "Next shot  Ready",
                    long wait => $"Next shot  {((wait + 99) / 100) / 10d:0.0} s"
                };
                weaponRows.Add((weapon != null ? weapon.name : $"Slot {slot + 1}",
                    $"Ammo  {rounds}/{capacity}    {next}"));
            }

            float weaponHeight = weaponRows.Count * (weaponRows.Count > 1 ? 34f : 17f);
            var content = new Rect(0, 0, view.width - 16f,
                weaponHeight + (wide ? (isAir ? 122f : 86f) : (isAir ? 194f : 160f)));
            scroll = GUI.BeginScrollView(view, scroll, content);
            float weaponY = 0f;
            foreach (var weapon in weaponRows)
            {
                if (weaponRows.Count > 1)
                {
                    GUI.Label(new Rect(0, weaponY, content.width, 17f), weapon.Name, criticalStyle);
                    weaponY += 17f;
                }
                GUI.Label(new Rect(0, weaponY, content.width, 17f), weapon.Status, nameStyle);
                weaponY += 17f;
            }
            DrawUnit(new Rect(0, weaponHeight, wide ? 108f : content.width, 67f),
                unit, unit.side == driver.playerSide);
            float x = wide ? 114f : 0f;
            float y = weaponHeight + (wide ? 0f : 71f);
            void Row(string label, float value, string suffix)
            {
                GUI.Label(new Rect(x, y, content.width - x, 17f), $"{label}  {value:0.####} {suffix}", nameStyle);
                y += 17f;
            }
            if (isAir)
            {
                Row("Altitude AGL", driver.Match.Orders.AltitudeAGL(unit.unitId), "m");
                Row("Speed", driver.Match.Orders.AirSpeed(unit.unitId) * 3.6f, "km/h");
            }
            Row("Forward", def.topSpeedForwardMS * 3.6f, "km/h");
            Row("To full forward", Seconds(def.topSpeedForwardMS, def.accelerationForwardMS2), "s");
            Row("Reverse", def.topSpeedReverseMS * 3.6f, "km/h");
            Row("To full reverse", Seconds(def.topSpeedReverseMS, def.accelerationReverseMS2), "s");
            Row("Stop from full forward", Seconds(def.topSpeedForwardMS, def.brakingMS2), "s");
            GUI.EndScrollView();
        }

        static float Seconds(float speed, float rate) => rate > 0f ? speed / rate : 0f;

        void DrawUnit(Rect rect, Unit unit, bool friendly)
        {
            Fill(rect, new Color(0.12f, 0.20f, 0.26f));
            var name = unit.def != null ? unit.def.name : unit.gameObject.name;
            var line = new Rect(rect.x + 2f, rect.y, rect.width - 4f, 16f);
            GUI.Label(line, name, nameStyle);
            unit.TrySnapshot(out var snapshot);
            var critical = snapshot.Critical;
            if (critical != CriticalCondition.None && rect.height >= 32f)
            {
                line.y += 15f;
                DrawCritical(line, critical);
            }
            var symbol = StrategicSymbolIcons.ResolveUnitSymbol(unit.def);
            var portraitTop = critical == CriticalCondition.None ? 16f : 32f;
            if (!string.IsNullOrEmpty(symbol) && rect.height > portraitTop + 24f)
                StrategicSymbolIcons.Draw(new Rect(rect.x + 4f, rect.y + portraitTop, rect.width - 8f,
                    rect.height - portraitTop - 22f), symbol, friendly,
                    StrategicSymbolIcons.TeamTint(friendly));
            float health = snapshot.Health / 1000f;
            float maximumHealth = unit.CurrentMaxHealth;
            if (rect.height >= (critical == CriticalCondition.None ? 35f : 54f))
                GUI.Label(new Rect(rect.x, rect.yMax - 22f, rect.width, 15f), $"{health:0.#} / {maximumHealth:0.#}", nameStyle);
            var track = new Rect(rect.x + 4f, rect.yMax - 6f, rect.width - 8f, 4f);
            Fill(track, new Color(0.025f, 0.04f, 0.05f));
            var fraction = HealthBars.Fraction(health, maximumHealth);
            track.width *= fraction;
            Fill(track, Unit.HealthColor(fraction));
        }

        void DrawCritical(Rect rect, CriticalCondition critical)
        {
            string label = critical switch
            {
                CriticalCondition.OnFire => "On fire",
                CriticalCondition.WeaponBroken => "Weapon broken",
                CriticalCondition.Lucky => "Lucky",
                _ => "Critical wounds"
            };
            var positive = critical == CriticalCondition.Lucky;
            Fill(rect, positive ? new Color(0.10f, 0.30f, 0.20f) : new Color(0.37f, 0.17f, 0.10f));
            var previous = GUI.contentColor;
            GUI.contentColor = positive ? new Color(0.66f, 1f, 0.75f) : new Color(1f, 0.80f, 0.62f);
            GUI.Label(rect, label, criticalStyle);
            GUI.contentColor = previous;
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
