using UnityEngine;

namespace OCP
{
    // Prototype settings panel for team colors, tracers, and health bars.
    // Immediate-mode UI for the prototype, like CommandWindow. Scenes open
    // clean; toggle with T.
    public sealed class SettingsWindow : MonoBehaviour
    {
        public bool visible = false;

        Rect windowRect;
        bool placed;

        void Start()
        {
            visible = false; // saved scenes may store true; open clean anyway
            Debug.Log("OCP: press T for settings.");
        }

        void Update()
        {
            if (RtsInput.KeyDown(KeyCode.T))
                visible = !visible;
        }

        void OnGUI()
        {
            if (!visible)
                return;
            if (!placed)
            {
                windowRect = new Rect(40f, 40f, 280f, 320f);
                placed = true;
            }
            GUI.contentColor = Color.black;
            windowRect = GUI.Window(1, windowRect, DrawSettings, "SETTINGS");
            ClaimClick();
        }

        // Presses starting here must not reach the world (see RtsCamera):
        // left would deselect, right would order or cancel targeting.
        void ClaimClick()
        {
            var e = Event.current;
            if (e.type == EventType.MouseDown && (e.button == 0 || e.button == 1)
                && windowRect.Contains(e.mousePosition))
                RtsCamera.suppressEmptyClick = true;
        }

        void DrawSettings(int id)
        {
            DrawTeamColors("Our team color", ref GameSettings.friendlyTeamColor);
            DrawTeamColors("Enemy team color", ref GameSettings.enemyTeamColor);

            GUILayout.Label("Tracer color");
            GUILayout.BeginHorizontal();
            ModeButton("By Type", TracerColorMode.Type);
            ModeButton("By Team", TracerColorMode.Team);
            GUILayout.EndHorizontal();
            GUILayout.Label("Health bars");
            HealthBarModeButton("Injured + Selected + Hover", HealthBarMode.InjuredAndHover);
            HealthBarModeButton("Always", HealthBarMode.Always);
            HealthBarModeButton("Selected + Hover", HealthBarMode.SelectedAndHover);
            if (GUILayout.Button("Close"))
                visible = false;
            GUI.DragWindow();
        }

        static void DrawTeamColors(string label, ref TeamColor current)
        {
            GUILayout.Label(label);
            var background = GUI.backgroundColor;
            for (int row = 0; row < 2; row++)
            {
                GUILayout.BeginHorizontal();
                for (int column = 0; column < 3; column++)
                {
                    var color = (TeamColor)(row * 3 + column);
                    GUI.backgroundColor = TeamColorPalette.Get(color);
                    GUI.enabled = current != color;
                    if (GUILayout.Button(TeamColorPalette.Label(color), GUILayout.Width(80f)))
                    {
                        current = color;
                        GameSettings.Save();
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUI.backgroundColor = background;
            GUI.enabled = true;
        }

        static void ModeButton(string label, TracerColorMode mode)
        {
            GUI.enabled = GameSettings.tracerColorMode != mode;
            if (GUILayout.Button(label))
            {
                GameSettings.tracerColorMode = mode;
                GameSettings.Save();
            }
            GUI.enabled = true;
        }

        static void HealthBarModeButton(string label, HealthBarMode mode)
        {
            GUI.enabled = GameSettings.healthBarMode != mode;
            if (GUILayout.Button(label))
            {
                GameSettings.healthBarMode = mode;
                GameSettings.Save();
            }
            GUI.enabled = true;
        }
    }
}
