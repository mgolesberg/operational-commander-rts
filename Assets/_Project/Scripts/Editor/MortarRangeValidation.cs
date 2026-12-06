using UnityEditor;
using UnityEngine;

namespace OCP.Editor
{
    // Run with -executeMethod OCP.Editor.MortarRangeValidation.Run in batchmode.
    [InitializeOnLoad]
    public static class MortarRangeValidation
    {
        const string Key = "OCP.MortarRangeValidation";
        static OrdersDriver driver;
        static double started;
        static int phase;

        static MortarRangeValidation()
        {
            if (SessionState.GetBool(Key, false))
                EditorApplication.playModeStateChanged += State;
        }

        public static void Run()
        {
            if (!Application.isBatchMode)
                throw new System.InvalidOperationException("Mortar range validation requires batch mode.");
            TestSceneBuilder.BuildMortarRangeScene();
            var weapon = AssetDatabase.LoadAssetAtPath<PropelledWeaponDef>(
                "Assets/_Project/Data/Weapons/Explosives/Mortar81mmGround.asset");
            var ammo = new ProjectileInventory(2);
            if (!ammo.TrySpend() || !ammo.TrySpend() || ammo.TrySpend() || ammo.Refill(3) != 2)
                throw new System.Exception("Projectile inventory bounds failed");
            var cadence = new ProjectileCadence();
            for (var elapsed = 0; elapsed <= 58; elapsed += 2)
            {
                if (!cadence.Ready(elapsed))
                    throw new System.Exception("Rapid cadence failed at " + elapsed);
                cadence.Fired(elapsed, weapon);
            }
            if (cadence.Ready(60f) || !cadence.Ready(62f))
                throw new System.Exception("Sustained transition failed");
            var normalized95 = IndirectTrajectory.ProbabilityRadius(1f, 0.95f);
            if (Mathf.Abs(Mathf.Pow(0.5f, normalized95 * normalized95) - 0.05f) > 1e-5f)
                throw new System.Exception("Incorrect 95% contour");
            SessionState.SetBool(Key, true);
            EditorApplication.playModeStateChanged += State;
            EditorApplication.isPlaying = true;
        }

        static void State(PlayModeStateChange value)
        {
            if (value != PlayModeStateChange.EnteredPlayMode)
                return;
            Application.runInBackground = true;
            Time.captureFramerate = 50;
            started = EditorApplication.timeSinceStartup;
            EditorApplication.update += Check;
        }

        static void Check()
        {
            if (EditorApplication.timeSinceStartup - started > 45)
            {
                Finish(1, "Mortar validation timed out");
                return;
            }
            if (driver == null)
                driver = Object.FindAnyObjectByType<OrdersDriver>();
            if (driver == null || driver.Battery == null)
                return;
            var sim = driver.Sim;
            var battery = driver.Battery;
            var mount = battery.At(0, 0);
            switch (phase)
            {
                case 0:
                    sim.SetAttackGround(0, 95.5f, 157.5f);
                    phase++;
                    break;
                case 1 when battery.LaunchCount == 1:
                    sim.SetHoldFire(0);
                    phase++;
                    break;
                case 2 when battery.ImpactCount == 1:
                    sim.SetChase(0, 2);
                    phase++;
                    break;
                case 3 when battery.LaunchCount == 2:
                    sim.SetHoldFire(0);
                    phase++;
                    break;
                case 4 when battery.ImpactCount == 2:
                    var result = mount.ammo.Rounds == 46 && battery.LaunchCount == 2
                        && !sim.IsAlive(1) && sim.HP(2) < sim.MaxHP(2);
                    Finish(result ? 0 : 1, "Mortar validation: ground and unit orders resolved, "
                        + mount.ammo.Rounds + " rounds remain, buggy HP " + sim.HP(2));
                    break;
            }
        }

        static void Finish(int code, string message)
        {
            Debug.Log(message);
            SessionState.EraseBool(Key);
            EditorApplication.update -= Check;
            EditorApplication.Exit(code);
        }
    }
}

