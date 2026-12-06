using UnityEngine;

namespace OCP
{
    // Local player preferences (this machine, not game data, so they live
    // in PlayerPrefs rather than a ScriptableObject asset). Defaults: Type
    // tracers per the Direct Weapons note, blue player color.
    public enum TracerColorMode
    {
        Type,
        PlayerColor
    }

    public enum PlayerColor
    {
        Blue,
        Yellow,
        Green,
        Orange,
        Red,
        Violet,
        White
    }

    public enum HealthBarMode
    {
        InjuredAndHover,
        Always,
        SelectedAndHover
    }

    public static class GameSettings
    {
        public const string TracerModeKey = "ocp.tracer_mode";
        public const string PlayerColorKey = "ocp.player_color";
        public const string HealthBarModeKey = "ocp.healthbars";

        public static TracerColorMode tracerColorMode = TracerColorMode.Type;
        public static PlayerColor playerColor = PlayerColor.Blue;
        public static HealthBarMode healthBarMode = HealthBarMode.InjuredAndHover;

        static GameSettings()
        {
            Load();
        }

        public static void Load()
        {
            var mode = PlayerPrefs.GetInt(TracerModeKey, (int)TracerColorMode.Type);
            tracerColorMode = mode >= (int)TracerColorMode.Type && mode <= (int)TracerColorMode.PlayerColor
                ? (TracerColorMode)mode
                : TracerColorMode.Type;
            var color = PlayerPrefs.GetInt(PlayerColorKey, (int)PlayerColor.Blue);
            playerColor = color >= (int)PlayerColor.Blue && color <= (int)PlayerColor.White
                ? (PlayerColor)color
                : PlayerColor.Blue;
            var bars = PlayerPrefs.GetInt(HealthBarModeKey, (int)HealthBarMode.InjuredAndHover);
            healthBarMode = bars >= (int)HealthBarMode.InjuredAndHover && bars <= (int)HealthBarMode.SelectedAndHover
                ? (HealthBarMode)bars
                : HealthBarMode.InjuredAndHover;
        }

        public static void Save()
        {
            PlayerPrefs.SetInt(TracerModeKey, (int)tracerColorMode);
            PlayerPrefs.SetInt(PlayerColorKey, (int)playerColor);
            PlayerPrefs.SetInt(HealthBarModeKey, (int)healthBarMode);
            PlayerPrefs.Save();
        }
    }
}
