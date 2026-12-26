using UnityEngine;

namespace OCP
{
    // Command window: draggable panel hosting the selected weapon card,
    // Wargame/Warno style. Immediate-mode UI for the prototype; a UGUI
    // skin comes later. Toggle with C.
    public sealed class CommandWindow : MonoBehaviour
    {
        public DirectWeaponDef[] weapons = new DirectWeaponDef[3];
        // Atlas symbol per weapon slot (e.g. "infantry", "armor"); replaces the deleted AI portraits.
        public string[] portraitSymbols = new string[3];
        public bool visible = true;

        int index;

        Rect windowRect;
        bool placed;

        void Start()
        {
            Debug.Log("OCP: press C for the command window.");
        }

        void Update()
        {
            if (RtsInput.KeyDown(KeyCode.C))
                visible = !visible;
        }

        void OnGUI()
        {
            if (!visible)
                return;
            if (!placed)
            {
                windowRect = new Rect(Screen.width - 330f, 40f, 300f, 640f);
                placed = true;
            }
            GUI.contentColor = Color.black;
            windowRect = GUI.Window(0, windowRect, DrawCard, "COMMAND");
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

        void DrawCard(int id)
        {
            if (weapons != null && weapons.Length > 1)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("< Prev"))
                    index = (index + weapons.Length - 1) % weapons.Length;
                if (GUILayout.Button("Next >"))
                    index = (index + 1) % weapons.Length;
                GUILayout.EndHorizontal();
            }
            var weapon = CurrentWeapon();
            var portrait = CurrentPortraitSymbol();
            if (weapon == null)
            {
                GUILayout.Label("No weapon assigned.");
            }
            else
            {
                var dps = WeaponStats.Dps(weapon.damagePerHit / 1000f, weapon.secondsPerShot);
                var expected = WeaponStats.ExpectedDps(dps, weapon.accuracy1m2At500M);
                var sigma = DirectAim.SigmaFromAccuracy(weapon.accuracy1m2At500M);
                var range90 = WeaponStats.RangeForBoxHit(sigma, 0.5f, 0.9f);
                var range90Text = float.IsPositiveInfinity(range90)
                    ? "any" : range90.ToString("F0") + "m";

                if (!string.IsNullOrEmpty(portrait)
                    && StrategicSymbolIcons.TryGetAspect(portrait, true, out var aspect))
                {
                    var size = 128f;
                    var picture = GUILayoutUtility.GetRect(size, size * aspect);
                    StrategicSymbolIcons.Draw(picture, portrait, true);
                }
                GUILayout.Label(weapon.weaponName.ToUpper());
                GUILayout.Label(weapon.flavorText);
                GUILayout.Label("Damage " + (weapon.damagePerHit / 1000f).ToString("F1"));
                GUILayout.Label("1 shot / " + weapon.secondsPerShot.ToString("F1") + "s");
                GUILayout.Label("Maximum effective range " + weapon.maximumRangeM.ToString("F0") + " m");
                GUILayout.Label("Accuracy "
                    + (weapon.accuracy1m2At500M * 100f).ToString("F1") + "% (1 × 1 m at 500 m)");
                GUILayout.Label("---");
                GUILayout.Label("DPS " + dps.ToString("F1"));
                GUILayout.Label("Expected DPS at 500 m " + expected.ToString("F1"));
                GUILayout.Label("90% hit range " + range90Text);
                GUILayout.Label("vs man@300 "
                    + (WeaponStats.HitChanceVsBox(sigma, 300f, 0.5f, 1f) * 100f).ToString("F0") + "%");
                GUILayout.Label("vs tank@500 "
                    + (WeaponStats.HitChanceVsBox(sigma, 500f, 5f, 1.5f) * 100f).ToString("F0")
                    + "% / @800 "
                    + (WeaponStats.HitChanceVsBox(sigma, 800f, 5f, 1.5f) * 100f).ToString("F0")
                    + "% / @1000 "
                    + (WeaponStats.HitChanceVsBox(sigma, 1000f, 5f, 1.5f) * 100f).ToString("F0") + "%");
                GUI.contentColor = DirectFireTracer.CurrentTracerColor(DirectFireDomain.Infantry);
                GUILayout.Label("TRACER");
                GUI.contentColor = Color.black;
                if (GUILayout.Button("Close"))
                    visible = false;
            }
            GUI.DragWindow();
        }

        DirectWeaponDef CurrentWeapon()
        {
            if (weapons == null || weapons.Length == 0)
                return null;
            return weapons[index % weapons.Length];
        }

        string CurrentPortraitSymbol()
        {
            if (portraitSymbols == null || portraitSymbols.Length == 0)
                return null;
            return portraitSymbols[index % portraitSymbols.Length];
        }
    }
}
