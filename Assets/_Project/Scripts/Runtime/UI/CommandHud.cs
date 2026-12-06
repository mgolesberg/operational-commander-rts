using UnityEngine;

namespace OCP
{
    public sealed class CommandHud : MonoBehaviour
    {
        static readonly string[] Labels = { "Move", "Attack move", "Attack ground", "Stop", "Hide", "Hold fire" };
        static readonly string[] Icons = { ">>", ">+", "+", "[]", "--", "||" };
        static readonly string[] Descriptions =
        {
            "Move to a point without engaging.",
            "Advance and engage. Click an opponent to chase.",
            "Fire at a point or unit.",
            "Stop and clear queued orders.",
            "Seek cover and hold fire.",
            "Hold position and withhold fire."
        };
        static CommandHud active;
        OrderInput input;
        GUIStyle iconStyle;
        readonly SelectedUnitPanel selectedUnits = new SelectedUnitPanel();

        Rect Panel => new Rect(12f, Screen.height - 110f, Mathf.Min(690f, Screen.width - 24f), 98f);

        public static bool PointerOver
        {
            get
            {
                if (active == null || active.input == null || !active.input.Ready)
                    return false;
                var mouse = Input.mousePosition;
                var point = new Vector2(mouse.x, Screen.height - mouse.y);
                return active.Panel.Contains(point) || active.selectedUnits.Contains(point);
            }
        }

        void OnEnable()
        {
            input = GetComponent<OrderInput>();
            active = this;
        }

        void OnDisable()
        {
            if (active == this)
                active = null;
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
            if (iconStyle == null)
            {
                iconStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
                iconStyle.normal.textColor = new Color(0.53f, 0.92f, 1f);
            }

            var panel = Panel;
            var count = input.GetCommandSelectionCount();
            var previousColor = GUI.color;
            var previousEnabled = GUI.enabled;
            GUI.color = new Color(0.055f, 0.095f, 0.13f, 0.97f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.BeginGroup(panel);
            var title = count > 0 ? "Orders" : "Select a friendly unit";
            GUI.Label(new Rect(10f, 3f, panel.width - 20f, 22f), title);

            var width = (panel.width - 20f) / Labels.Length;
            var description = OrderInput.Targeting ? OrderInput.PendingLabel() : "";
            GUI.enabled = previousEnabled && count > 0;
            for (var i = 0; i < Labels.Length; i++)
            {
                var command = (OrderInput.Command)i;
                var rect = new Rect(10f + i * width, 26f, width - 4f, 46f);
                var text = Labels[i] + " [" + input.CommandKey(command) + "]";
                if (GUI.Button(rect, "\n" + text))
                    input.Activate(command);
                GUI.Label(new Rect(rect.x, rect.y + 2f, rect.width, 20f), Icons[i], iconStyle);
                if (Event.current.type == EventType.Repaint && rect.Contains(Event.current.mousePosition))
                    description = Descriptions[i];
            }
            GUI.enabled = previousEnabled;
            GUI.Label(new Rect(10f, 72f, panel.width - 20f, 22f), description);
            GUI.EndGroup();
            GUI.color = previousColor;
            selectedUnits.Draw();
        }
    }
}
