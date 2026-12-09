using UnityEngine;

namespace OCP
{
    // Tracer colors per Direct Weapons.md: infantry blue, vehicle red,
    // shrapnel black, aircraft green. Kept separate from DirectFire.cs so
    // the resolver stays Unity-free (benchmarkable, Burst-migratable).
    // PlayerColor mode overrides all of that with the local player's bold
    // laser-like color (see PlayerColorValue).
    public static class DirectFireTracer
    {
        public static Color TracerColor(DirectFireDomain domain)
        {
            switch (domain)
            {
                case DirectFireDomain.Infantry:
                    return Color.blue;
                case DirectFireDomain.Vehicle:
                    return Color.red;
                case DirectFireDomain.Shrapnel:
                    return Color.black;
                default:
                    return Color.green; // Aircraft
            }
        }

        // Bold player colors, kept near real laser lines: blue ~473nm,
        // green ~532nm, yellow ~589nm, orange ~594nm, red ~650nm,
        // violet ~405nm (brightened: the real line reads nearly black).
        public static Color PlayerColorValue(PlayerColor color)
        {
            switch (color)
            {
                case PlayerColor.Yellow:
                    return new Color(1f, 0.8f, 0.1f);
                case PlayerColor.Green:
                    return new Color(0.15f, 1f, 0.25f);
                case PlayerColor.Orange:
                    return new Color(1f, 0.45f, 0.05f);
                case PlayerColor.Red:
                    return new Color(1f, 0.08f, 0.08f);
                case PlayerColor.Violet:
                    return new Color(0.55f, 0.2f, 1f);
                case PlayerColor.White:
                    return Color.white;
                default:
                    return new Color(0.2f, 0.45f, 1f); // Blue
            }
        }

        public static Color TracerColor(
            DirectFireDomain domain, TracerColorMode mode, PlayerColor player)
        {
            if (mode == TracerColorMode.PlayerColor)
                return PlayerColorValue(player);
            return TracerColor(domain);
        }

        public static Color CurrentTracerColor(DirectFireDomain domain, Color weaponTint = default)
        {
            if (GameSettings.tracerColorMode == TracerColorMode.Type && weaponTint.a > 0f)
                return weaponTint;
            return TracerColor(domain, GameSettings.tracerColorMode, GameSettings.playerColor);
        }
    }
}
