using UnityEngine;

namespace OCP
{
    // Local presentation preferences stored in PlayerPrefs.
    public enum TracerColorMode
    {
        Type = 0,
        Team = 1
    }

    public enum TeamColor
    {
        Blue,
        Yellow,
        Green,
        Orange,
        Red,
        Violet
    }

    public static class GameSettings
    {
        public const string TracerModeKey = "ocp.tracer_mode";
        public const string FriendlyTeamColorKey = "ocp.friendly_team_color";
        public const string EnemyTeamColorKey = "ocp.enemy_team_color";
        public const string HealthBarModeKey = "ocp.healthbars";

        public static TracerColorMode tracerColorMode = TracerColorMode.Team;
        public static TeamColor friendlyTeamColor = TeamColor.Blue;
        public static TeamColor enemyTeamColor = TeamColor.Red;
        public static HealthBarMode healthBarMode = HealthBarMode.InjuredAndHover;

        static GameSettings()
        {
            Load();
        }

        public static void Load()
        {
            var mode = PlayerPrefs.GetInt(TracerModeKey, (int)TracerColorMode.Team);
            tracerColorMode = mode == (int)TracerColorMode.Type ? TracerColorMode.Type : TracerColorMode.Team;
            friendlyTeamColor = LoadTeamColor(FriendlyTeamColorKey, TeamColor.Blue);
            enemyTeamColor = LoadTeamColor(EnemyTeamColorKey, TeamColor.Red);
            var bars = PlayerPrefs.GetInt(HealthBarModeKey, (int)HealthBarMode.InjuredAndHover);
            healthBarMode = bars >= (int)HealthBarMode.InjuredAndHover && bars <= (int)HealthBarMode.SelectedAndHover
                ? (HealthBarMode)bars
                : HealthBarMode.InjuredAndHover;
        }

        static TeamColor LoadTeamColor(string key, TeamColor fallback)
        {
            int value = PlayerPrefs.GetInt(key, (int)fallback);
            return value >= (int)TeamColor.Blue && value <= (int)TeamColor.Violet ? (TeamColor)value : fallback;
        }

        public static void Save()
        {
            PlayerPrefs.SetInt(TracerModeKey, (int)tracerColorMode);
            PlayerPrefs.SetInt(FriendlyTeamColorKey, (int)friendlyTeamColor);
            PlayerPrefs.SetInt(EnemyTeamColorKey, (int)enemyTeamColor);
            PlayerPrefs.SetInt(HealthBarModeKey, (int)healthBarMode);
            PlayerPrefs.Save();
        }
    }
}
