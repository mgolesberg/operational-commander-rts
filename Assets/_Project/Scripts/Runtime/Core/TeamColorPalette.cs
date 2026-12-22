using UnityEngine;

namespace OCP
{
    internal static class TeamColorPalette
    {
        [System.Serializable]
        struct Rgb
        {
            public int r, g, b;

            internal Color32 Value => new Color32((byte)r, (byte)g, (byte)b, 255);
        }

        [System.Serializable]
        sealed class Palette
        {
            public Rgb[] colors;
        }

        static readonly string[] Labels = System.Enum.GetNames(typeof(TeamColor));
        static readonly Rgb[] Colors = JsonUtility.FromJson<Palette>(
            Resources.Load<TextAsset>("OcpTeamColors").text).colors;

        internal static Color32 Get(TeamColor color) => Colors[(int)color].Value;
        internal static string Label(TeamColor color) => Labels[(int)color];
    }
}
