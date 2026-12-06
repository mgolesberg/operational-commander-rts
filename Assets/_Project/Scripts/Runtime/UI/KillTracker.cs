using UnityEngine;

namespace OCP
{
    // Kill tracker: corner readout of destroyed friendlies/foes split by
    // infantry and vehicles. Counts come from the driver's destroy pass.
    public sealed class KillTracker : MonoBehaviour
    {
        public OrdersDriver driver;

        Rect windowRect;
        bool placed;

        void OnGUI()
        {
            if (!placed)
            {
                windowRect = new Rect(Screen.width - 230f, 10f, 220f, 110f);
                placed = true;
            }
            GUI.contentColor = Color.black;
            windowRect = GUI.Window(3, windowRect, DrawKills, "KILLS");
            ClaimClick();
        }

        void ClaimClick()
        {
            var e = Event.current;
            if (e.type == EventType.MouseDown && (e.button == 0 || e.button == 1)
                && windowRect.Contains(e.mousePosition))
                RtsCamera.suppressEmptyClick = true;
        }

        void DrawKills(int id)
        {
            if (driver == null)
            {
                GUILayout.Label("No driver assigned.");
            }
            else
            {
                GUILayout.Label("Us: inf " + driver.killedFriendInf
                    + " / veh " + driver.killedFriendVeh);
                GUILayout.Label("Them: inf " + driver.killedFoeInf
                    + " / veh " + driver.killedFoeVeh);
            }
            GUI.DragWindow();
        }
    }
}
