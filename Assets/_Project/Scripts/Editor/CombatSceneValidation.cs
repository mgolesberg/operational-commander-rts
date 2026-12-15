using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OCP.Editor
{
    [InitializeOnLoad]
    public static class CombatSceneValidation
    {
        const string Key = "OCP.CombatSceneCheck";
        static ScenarioBootstrap driver;
        static double start;
        static int tank, impacts;
        static float lastX;
        static bool done;
        static CombatSceneValidation() => EditorApplication.playModeStateChanged += Changed;

        public static void Range() => Run("Test_Groundbursts");
        public static void Ambush() => Run("InfAmbushScene");
        public static void AmbushSix() => Run(CombatTestPlan.SixInfantryScene);
        static int AmbushCount => driver.gameObject.scene.name == CombatTestPlan.SixInfantryScene ? 6 : 8;

        static void Run(string name)
        {
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/" + name + ".unity");
            SessionState.SetBool(Key, true);
            EditorApplication.EnterPlaymode();
        }

        static void Changed(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            SessionState.EraseBool(Key);
            driver = Object.FindFirstObjectByType<ScenarioBootstrap>();
            driver.simSpeed = 0;
            start = EditorApplication.timeSinceStartup;
            EditorApplication.update += StartCheck;
        }

        static void StartCheck()
        {
            if (EditorApplication.timeSinceStartup - start > 60) Finish(false, "timeout");
            if (done || driver.Match == null || driver.simSpeed > 0) return;
            var units = Object.FindObjectsByType<Unit>(FindObjectsSortMode.None);
            bool range = driver.scenario == ScenarioBootstrap.DemoScenario.GroundburstTest;
            if (units.Length != (range ? 64 : AmbushCount + 1)) { Finish(false, "spawn count " + units.Length); return; }
            if (!range)
            {
                var rifle = AssetDatabase.LoadAssetAtPath<DirectWeaponDef>("Assets/_Project/Data/Weapons/PulseRifle.asset");
                if (rifle == null || driver.infantryDef.weapons.Count != 1 || driver.infantryDef.weapons[0] != rifle ||
                    rifle.damagePerHit != 29000 || rifle.secondsPerShot != 3 || rifle.maximumRangeM != 800 ||
                    rifle.accuracy1m2At500M != 0.34f)
                { Finish(false, "Unexpected ambush Pulse Rifle asset or stats"); return; }
                tank = -1;
                foreach (var unit in units)
                    if (unit.side == driver.playerSide) tank = unit.unitId;
                if (tank < 0) { Finish(false, "missing tank"); return; }
                lastX = 100;
            }
            driver.Match.AfterTick += range ? CheckRange : CheckAmbush;
            driver.simSpeed = 8;
        }

        static void CheckRange(float time)
        {
            if (done) return;
            int count = driver.Battery.ImpactCount;
            if (count > impacts)
            {
                if (count != impacts + 1 || Mathf.Abs(time - (4 + impacts * 7)) > .01f ||
                    Object.FindFirstObjectByType<IndirectBurstView>() == null)
                { Finish(false, "impact timing or presentation"); return; }
                impacts++;
            }
            for (int site = 0; site < 4; site++)
            {
                int nearest = site * 16;
                var view = driver.Match.Orders;
                if ((view.HP(nearest) < view.MaxHP(nearest)) != (site < impacts))
                { Finish(false, "damage on wrong site " + site); return; }
            }
            if (time >= 26) Finish(count == 4, "range impacts=" + count);
        }

        static void CheckAmbush(float time)
        {
            if (done) return;
            var view = driver.Match.Orders;
            if (!view.TryGetTrackedUnit(tank, out var position)) { Finish(false, "tank lost before trigger"); return; }
            bool released = lastX >= 225;
            if (!released && ((time > 1 && position.x <= lastX) || position.z != 240 || view.HP(tank) != driver.tankDef.health ||
                view.FiredShots.Count != 0 || view.GetOrder(tank) != UnitOrder.Move))
            { Finish(false, $"approach t={time} x={position.x}"); return; }
            for (int id = 0; id <= AmbushCount; id++)
            {
                if (id == tank) continue;
                if (view.GetOrder(id) != (released ? UnitOrder.Idle : UnitOrder.HoldFire))
                { Finish(false, "infantry order " + id); return; }
            }
            if (released)
            {
                int loss = driver.tankDef.health - view.HP(tank);
                foreach (var shot in view.FiredShots)
                    if (shot.damage != driver.infantryDef.weapons[0].damagePerHit)
                    { Finish(false, "Unexpected opening shot damage " + shot.damage); return; }
                Finish(view.GetOrder(tank) == UnitOrder.Idle && position.x > lastX &&
                    view.FiredShots.Count == AmbushCount && loss > 0,
                    $"release t={time:F1} x={lastX:F2} -> {position.x:F2} shots={view.FiredShots.Count} lossMhp={loss}");
            }
            else if (time > 40) Finish(false, "trigger never reached");
            lastX = position.x;
        }

        static void Finish(bool success, string detail)
        {
            done = true;
            EditorApplication.update -= StartCheck;
            Debug.Log("COMBAT SCENE " + (success ? "PASS " : "FAIL ") + detail);
            EditorApplication.delayCall += () => EditorApplication.Exit(success ? 0 : 1);
        }
    }
}
