using UnityEngine;

namespace OCP
{
    // Kill tracker: corner readout of destroyed friendlies/foes split by
    // infantry and vehicles. Counts come from the scenario's Sim tick reads.
    public sealed class KillTracker : MonoBehaviour
    {
        public ScenarioBootstrap driver;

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
            var script = driver != null ? driver.Script : null;
            if (script == null)
            {
                GUILayout.Label("No match running.");
            }
            else
            {
                GUILayout.Label("Us: inf " + script.KilledFriendlyInfantry
                    + " / veh " + script.KilledFriendlyVehicles);
                GUILayout.Label("Them: inf " + script.KilledEnemyInfantry
                    + " / veh " + script.KilledEnemyVehicles);
            }
            GUI.DragWindow();
        }
    }
}
