using UnityEngine;

namespace OCP
{
    [ExecuteAlways]
    public sealed class EngineeringPaint : MonoBehaviour
    {
        public bool opposing;
        public Renderer[] panels;
        MaterialPropertyBlock properties;
        TeamColor? applied;

        void OnEnable() => applied = null;
        void OnValidate() => applied = null;

        void Update()
        {
            var team = opposing ? GameSettings.enemyTeamColor : GameSettings.friendlyTeamColor;
            if (team == applied || panels == null) return;
            properties ??= new MaterialPropertyBlock();
            foreach (var panel in panels)
            {
                if (!panel || !panel.sharedMaterial) continue;
                panel.GetPropertyBlock(properties);
                properties.SetColor(panel.sharedMaterial.HasProperty("_BaseColor") ? "_BaseColor" : "_Color",
                    TeamColorPalette.Get(team));
                panel.SetPropertyBlock(properties);
            }
            applied = team;
        }
    }
}
