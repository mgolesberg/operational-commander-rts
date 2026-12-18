using UnityEngine;

namespace OCP
{
    public sealed class CommandHud : MonoBehaviour
    {
        const float DeletePopupWidth = 280f;

        static readonly (string label, string icon, string description)[] Commands =
        {
            ("Attack move", ".....#.../....###../...#####./.....#.../.....#.../.......#./..#...#../...#.#.../....#....", "Advance to firing range. Click an enemy to chase."),
            ("Stop", "........./........./..#####../..#####../..#####../..#####../..#####../........./.........", "Stop and fire at will."),
            ("Priority Move", "........./....#..../.....#.../......#../.#######./......#../.....#.../....#..../.........", "Move and fire along the way."),
            ("Hold fire", "........./..##.##../..##.##../..##.##../..##.##../..##.##../..##.##../..##.##../.........", "Hold position and withhold fire."),
            ("Attack ground", "....#..../....#..../..#####../..#...#../###.#.###/..#...#../..#####../....#..../....#....", "Fire at point."),
            ("Quiet Move", "........./........./....#..../.....#.../..#####../.....#.../....#..../........./.........", "Move without firing."),
            ("Hide", "........./....#..../...###.../..#####../.#######./..#...#../..#...#../........./.........", "Seek trench cover and hold fire."),
            ("Unload", "....#..../....#..../....#..../.#..#..#./..#.#.#../...###.../....#..../.#######./.........", "Dismount infantry from selected transports."),
            ("Land", "....#..../....#..../....#..../..#.#.#../...###.../....#..../........./..#####../.........", "Land and stop at the selected point."),
            ("Flight height", "........./....#..../....#..../....#..../..#####../........./........./........./.........", "Cycle preferred flight altitude (H)."),
            ("Delete", "........./.#.....#./..#...#../...#.#.../....#..../...#.#.../..#...#../.#.....#./.........", "Destroy the selected units after confirmation.")
        };

        static string HeightBandName(PreferredHeight band)
        {
            switch (band)
            {
                case PreferredHeight.AsLowAsPossible: return "Lowest";
                case PreferredHeight.Low: return "Low";
                case PreferredHeight.AsHighAsPractical: return "High";
                case PreferredHeight.AsHighAsPossible: return "Max";
                default: return "Medium";
            }
        }

        static Color HeightBandColor(PreferredHeight band)
        {
            switch (band)
            {
                case PreferredHeight.AsLowAsPossible: return new Color(0.62f, 0.44f, 0.20f);
                case PreferredHeight.Low: return new Color(0.35f, 0.75f, 0.35f);
                case PreferredHeight.Medium: return new Color(0.38f, 0.78f, 0.97f);
                case PreferredHeight.AsHighAsPractical: return new Color(1.00f, 0.62f, 0.20f);
                default: return new Color(1.00f, 0.30f, 0.25f);
            }
        }
        static CommandHud active;
        OrderInput input;
        Camera worldCamera;
        RtsCamera rtsCamera;
        Texture2D[] icons;
        GUIStyle keyStyle;
        GUIStyle commandStyle;
        GUIStyle tooltipStyle;
        readonly SelectedUnitPanel selectedUnits = new SelectedUnitPanel();
        readonly CommandMinimap minimap = new CommandMinimap();

        internal static Rect Panel => new Rect(0f, Screen.height * 0.8f, Screen.width, Screen.height * 0.2f);

        public static bool PointerOver
        {
            get
            {
                if (active == null || active.input == null || !active.input.Ready)
                    return false;
                if (active.input.ConfirmingDelete)
                    return true;
                var mouse = RtsInput.MousePosition;
                return Panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
            }
        }

        void OnEnable()
        {
            input = GetComponent<OrderInput>();
            worldCamera = GetComponent<Camera>();
            rtsCamera = GetComponent<RtsCamera>();
            active = this;
        }

        void OnDisable()
        {
            if (active == this)
                active = null;
            minimap.Release();
            if (icons != null)
                foreach (var icon in icons)
                    Destroy(icon);
            keyStyle = null;
        }

        void LateUpdate()
        {
            if (input != null && input.Ready)
                selectedUnits.Refresh();
        }

        void OnGUI()
        {
            if (input == null || !input.Ready)
                return;
            if (keyStyle == null)
            {
                icons = new Texture2D[Commands.Length];
                for (var i = 0; i < icons.Length; i++)
                    icons[i] = CreateIcon(Commands[i].icon);
                keyStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperRight, fontSize = 11 };
                commandStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontSize = 11, clipping = TextClipping.Clip };
                tooltipStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(10, 10, 6, 6), wordWrap = true };
            }

            var panel = Panel;
            const float gap = 8f;
            var mapSize = Mathf.Min(panel.height - 2f * gap, panel.width * 0.23f);
            var commandWidth = Mathf.Min(420f, panel.width * 0.46f);
            var commandArea = new Rect(panel.xMax - commandWidth - gap, panel.y + gap, commandWidth, panel.height - 2f * gap);
            var center = Rect.MinMaxRect(mapSize + 2f * gap, panel.y + gap, commandArea.xMin - gap, panel.yMax - gap);
            var wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && !input.ConfirmingDelete;
            SelectedUnitPanel.Fill(panel, new Color(0.055f, 0.095f, 0.13f, 0.98f));
            SelectedUnitPanel.Fill(new Rect(panel.x, panel.y, panel.width, 1f), new Color(0.28f, 0.47f, 0.52f));
            minimap.Draw(new Rect(gap, panel.y + gap, mapSize, mapSize), input.driver, worldCamera, rtsCamera);
            selectedUnits.Draw(center, input.driver);
            DrawCommands(commandArea, panel.y);
            GUI.enabled = wasEnabled;
            if (input.ConfirmingDelete)
                DrawDeleteConfirmation();
        }

        void DrawDeleteConfirmation()
        {
            SelectedUnitPanel.Fill(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.55f));
            const float height = 90f;
            var window = new Rect((Screen.width - DeletePopupWidth) * 0.5f, (Screen.height - height) * 0.5f,
                DeletePopupWidth, height);
            GUI.ModalWindow(4, window, DrawDeleteButtons, "Are you sure?");
        }

        void DrawDeleteButtons(int id)
        {
            var e = Event.current;
            if (e.isKey)
                e.Use();

            var click = e.type == EventType.MouseUp && e.button == 0;
            const float buttonWidth = (DeletePopupWidth - 44f) * 0.5f;
            if (GUI.Button(new Rect(16f, 43f, buttonWidth, 28f), "No") && click)
                input.CancelDelete();
            if (GUI.Button(new Rect(DeletePopupWidth * 0.5f + 6f, 43f, buttonWidth, 28f), "Yes") && click)
                input.ConfirmDelete();
        }

        static Texture2D CreateIcon(string mask)
        {
            var rows = mask.Split('/');
            var texture = new Texture2D(rows[0].Length, rows.Length, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point
            };
            for (var y = 0; y < rows.Length; y++)
                for (var x = 0; x < rows[y].Length; x++)
                    texture.SetPixel(x, rows.Length - 1 - y, rows[y][x] == '#' ? Color.white : Color.clear);
            texture.Apply(false, true);
            return texture;
        }

        void DrawCommands(Rect area, float panelTop)
        {
            const float gap = 4f;
            const int ordersPerRow = 5;
            const int columns = ordersPerRow + 1;
            var width = (area.width - (columns - 1) * gap) / columns;
            var canUnload = input.HasSelectedTransport();
            var canLand = input.HasSelectedLandingAircraft();
            var canFly = input.HasSelectedAircraft();
            const int rows = 2;
            var height = Mathf.Min(76f, (area.height - (rows - 1) * gap) / rows);
            var startY = area.center.y - (rows * height + (rows - 1) * gap) * 0.5f;
            var selection = input.GetCommandSelectionCount();
            var previousEnabled = GUI.enabled;
            var hover = -1;
            var iconSize = Mathf.Clamp(height * 0.38f, 9f, 26f);

            for (var i = 0; i < Commands.Length; i++)
            {
                var command = (OrderInput.Command)i;
                if ((command == OrderInput.Command.Unload && !canUnload) ||
                    (command == OrderInput.Command.Land && !canLand) ||
                    (command == OrderInput.Command.FlightHeight && !canFly))
                    continue;
                var row = i / ordersPerRow;
                var column = i % ordersPerRow;
                if (command == OrderInput.Command.Delete)
                {
                    row = 1;
                    column = ordersPerRow;
                }
                var rect = new Rect(area.x + column * (width + gap), startY + row * (height + gap), width, height);
                GUI.enabled = previousEnabled && selection > 0;
                if (GUI.Button(rect, GUIContent.none))
                    input.Activate(command);
                var box = new Rect(rect.x + 3f, rect.y + 2f, rect.width - 6f, rect.height - 4f);
                var key = input.CommandKey(command);
                if (key != KeyCode.None)
                    GUI.Label(box, command == OrderInput.Command.QuietMove ? key + " x2" : key.ToString(), keyStyle);
                var color = GUI.color;
                var label = Commands[i].label;
                if (command == OrderInput.Command.FlightHeight && canFly)
                {
                    var band = input.SelectedAirPreference();
                    GUI.color = HeightBandColor(band);
                    label = "Height: " + HeightBandName(band);
                }
                else
                {
                    GUI.color = selection > 0 ? new Color(0.62f, 0.92f, 0.97f) : new Color(0.40f, 0.53f, 0.58f);
                }
                GUI.DrawTexture(new Rect(rect.center.x - iconSize * 0.5f, rect.center.y - iconSize * 0.5f - 2f,
                    iconSize, iconSize), icons[i]);
                GUI.color = color;
                if (height >= 30f)
                    GUI.Label(box, label, commandStyle);
                if (rect.Contains(Event.current.mousePosition))
                    hover = i;
            }

            GUI.enabled = previousEnabled;
            if (hover >= 0 || OrderInput.Targeting)
            {
                var text = hover >= 0 ? Commands[hover].description : OrderInput.PendingLabel();
                var widthHint = Mathf.Min(330f, Screen.width - 16f);
                var heightHint = tooltipStyle.CalcHeight(new GUIContent(text), widthHint);
                GUI.Box(new Rect(area.xMax - widthHint, panelTop - heightHint - 5f, widthHint, heightHint), text, tooltipStyle);
            }
        }
    }
}
