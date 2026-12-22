using UnityEngine;

namespace OCP
{
    // Presentation colors for direct fire, shared by matches and test scenes.
    public static class DirectFireTracer
    {
        public static Color TracerColor(DirectFireDomain domain)
        {
            switch (domain)
            {
                case DirectFireDomain.Infantry:
                    return Color.blue;
                case DirectFireDomain.Vehicle:
                    return TeamColorPalette.Get(TeamColor.Red);
                case DirectFireDomain.Shrapnel:
                    return Color.black;
                default:
                    return TeamColorPalette.Get(TeamColor.Green); // Aircraft
            }
        }

        internal static Shader TracerShader() =>
            Shader.Find("Unlit/Color") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Standard");

        public static Color CurrentTracerColor(DirectFireDomain domain, Color weaponTint = default, bool friendly = true)
        {
            if (GameSettings.tracerColorMode == TracerColorMode.Team)
                return TeamColorPalette.Get(friendly ? GameSettings.friendlyTeamColor : GameSettings.enemyTeamColor);
            return weaponTint.a > 0f ? weaponTint : TracerColor(domain);
        }
    }
}
