using UnityEngine;

namespace OCP
{
    // Controls help: draggable panel listing the camera, selection, and
    // order controls exactly as implemented. Immediate-mode UI like the
    // other windows. Toggle with F12 (F1-F4 are camera bookmarks).
    public sealed class ControlsHelp : MonoBehaviour
    {
        public KeyCode toggleKey = KeyCode.F12;

        // Keep panel state local to each scene instance, ignoring saved visibility.
        bool isOpen;
        Rect windowRect;
        bool placed;
        Vector2 scroll;

        void Update()
        {
            if (RtsInput.KeyDown(toggleKey))
                isOpen = !isOpen;
        }

        void OnGUI()
        {
            if (!isOpen)
                return;
            if (!placed)
            {
                windowRect = new Rect(40f, Screen.height - 560f, 360f, 520f);
                placed = true;
            }
            GUI.contentColor = Color.black;
            windowRect = GUI.Window(2, windowRect, DrawHelp, "CONTROLS (F12)");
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

        void DrawHelp(int id)
        {
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.Label("CAMERA");
            GUILayout.Label("Wheel: zoom toward cursor");
            GUILayout.Label("Right-drag: rotate view");
            GUILayout.Label("J / L or E: turn - R / I: tilt up - K: tilt down");
            GUILayout.Label("Arrows: pan (WASD free for orders)");
            GUILayout.Label("Middle-drag: grab pan");
            GUILayout.Label("Screen edge: pan (Shift = fast)");
            GUILayout.Label("F1-F4: recall view - Ctrl+F1-F4: store");
            GUILayout.Label("': jump to selection");
            GUILayout.Label("---");
            GUILayout.Label("SELECT");
            GUILayout.Label("Yellow marker: selected");
            GUILayout.Label("Left-click: select one unit");
            GUILayout.Label("Shift + left-click: add / remove");
            GUILayout.Label("Left-drag: box select (Shift adds)");
            GUILayout.Label("Double-click: all like units on screen");
            GUILayout.Label("Left-click ground: clear selection");
            GUILayout.Label("---");
            GUILayout.Label("ORDERS (need a selection)");
            GUILayout.Label("Right-click enemy: chase it");
            GUILayout.Label("Right-click ground / ally: move + fire");
            GUILayout.Label("Infantry + right-click friendly transport: board");
            GUILayout.Label("A, click: attack-move (enemy = chase)");
            GUILayout.Label("S: stop and resume the selected engagement mode");
            GUILayout.Label("D, click: priority move (move and fire)");
            GUILayout.Label("F: hold fire. Double-tap F, then click: quiet move.");
            GUILayout.Label("G, click: fire at point");
            GUILayout.Label("U: unload selected transports");
            GUILayout.Label("H: cycle selected aircraft flight height");
            GUILayout.Label("Q: Sprint. Right-click Sprint to toggle autocast.");
            GUILayout.Label("Delete: destroy selected units after clicking Yes");
            GUILayout.Label("Shift + order: queue one leg (S clears)");
            GUILayout.Label("Queue colors: green move - blue priority - red attack");
            GUILayout.Label("Esc / right-click: cancel order mode");
            GUILayout.Label("---");
            GUILayout.Label("C: command cards - T: settings - F12: this panel");
            GUILayout.Label("Drags never issue orders.");
            if (GUILayout.Button("Close"))
                isOpen = false;
            GUILayout.EndScrollView();
            GUI.DragWindow();
        }
    }
}
