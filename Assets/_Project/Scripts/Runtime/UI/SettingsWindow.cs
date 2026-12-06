using UnityEngine;

namespace OCP
{
    // Prototype settings panel: tracer color mode + local player color.
    // Immediate-mode UI for the prototype, like CommandWindow. Scenes open
    // clean; toggle with T.
    public sealed class SettingsWindow : MonoBehaviour
    {
        public bool visible = false;

        static readonly PlayerColor[] PlayerColors =
        {
            PlayerColor.Blue,
            PlayerColor.Yellow,
            PlayerColor.Green,
            PlayerColor.Orange,
            PlayerColor.Red,
            PlayerColor.Violet,
            PlayerColor.White
        };

        Rect windowRect;
        bool placed;

        void Start()
        {
            visible = false; // saved scenes may store true; open clean anyway
            Debug.Log("OCP: press T for settings.");
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.T))
                visible = !visible;
        }

        void OnGUI()
        {
            if (!visible)
                return;
            if (!placed)
            {
                windowRect = new Rect(40f, 40f, 260f, 500f);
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
            GUILayout.Label("Tracer color");
            GUILayout.BeginHorizontal();
            ModeButton("By Type", TracerColorMode.Type);
            ModeButton("Player Color", TracerColorMode.PlayerColor);
            GUILayout.EndHorizontal();
            if (GameSettings.tracerColorMode == TracerColorMode.PlayerColor)
            {
                GUILayout.Label("Player color");
                foreach (var color in PlayerColors)
                    PlayerColorButton(color);
            }
            GUILayout.Label("Health bars");
            HealthBarModeButton("Injured + Selected + Hover", HealthBarMode.InjuredAndHover);
            HealthBarModeButton("Always", HealthBarMode.Always);
            HealthBarModeButton("Selected + Hover", HealthBarMode.SelectedAndHover);
            if (GUILayout.Button("Close"))
                visible = false;
            GUI.DragWindow();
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

        static void PlayerColorButton(PlayerColor color)
        {
            GUI.enabled = GameSettings.playerColor != color;
            var oldBackground = GUI.backgroundColor;
            var oldContent = GUI.contentColor;
            GUI.backgroundColor = DirectFireTracer.PlayerColorValue(color);
            GUI.contentColor = Color.black;
            if (GUILayout.Button(color.ToString()))
            {
                GameSettings.playerColor = color;
                GameSettings.Save();
            }
            GUI.backgroundColor = oldBackground;
            GUI.contentColor = oldContent;
            GUI.enabled = true;
        }
    }
}
