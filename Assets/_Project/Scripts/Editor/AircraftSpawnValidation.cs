using System;
using System.Reflection;
using Sim.Core;
using UnityEditor;
using UnityEngine;

namespace OCP.Editor
{
    public static class AircraftSpawnValidation
    {
        // Uses the same definition-to-Sim adapter as ScenarioBootstrap.SpawnUnit.
        [MenuItem("OCP/Validate Aircraft Spawn Definitions")]
        public static void Run()
        {
            var movementArgs = typeof(ScenarioBootstrap).GetMethod("MovementArgs",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (movementArgs == null)
                throw new InvalidOperationException("The Unity spawn adapter could not be found.");

            var def = ScriptableObject.CreateInstance<UnitDef>();
            try
            {
                var world = SimTerrainQueries.CreateFlatTerrainWorld(400, 400, 1234, 8, null);
                world.InitializeGameplay(new SimTerrainQueries(world, 400, 400), null);
                def.air = true;
                def.maximumHeightM = 150f;
                def.minimumFlightHeightM = 30f;
                def.minimumLandingDistanceM = 0f;
                def.minimumSpeedForwardMS = 20f;
                def.topSpeedForwardMS = 50f;
                def.secondsToTopSpeed = 5f;
                def.secondsToBrake = 10f;
                def.rotationDegS = 90f;
                var classes = new[]
                {
                    ("quad-plus", AirMovementClass.QuadPlus),
                    ("basic-helo", AirMovementClass.BasicHelo),
                    ("forward-only", AirMovementClass.ForwardOnly),
                    ("forward-vtol", AirMovementClass.ForwardVtol)
                };
                foreach (var (label, movement) in classes)
                {
                    def.airMovementClass = label;
                    var args = (SpawnArgs)movementArgs.Invoke(null, new object[] { def, 0, 100f, 100f, 0f, false });
                    if (args.domain != DirectFireDomain.Aircraft || args.airClass != movement ||
                        args.maxHeightM != 150f || args.minSpeedMS != 20f ||
                        args.forwardAcceleration != 10f || args.braking != 5f ||
                        Mathf.Abs(args.rotRadS - Mathf.PI * 0.5f) > 0.001f)
                        throw new InvalidOperationException("Incorrect Unity spawn settings for " + label);
                    int aircraft = world.SpawnGameplayUnit(args);
                    if (!world.Gameplay.IsAir(aircraft) || !world.Gameplay.CanLand(aircraft) ||
                        Mathf.Abs(world.Gameplay.AltitudeAGL(aircraft) - 30f) > 0.01f)
                        throw new InvalidOperationException("Sim did not spawn " + label + " as an aircraft");
                }

                def.air = false;
                def.unitClass = "infantry";
                var ground = (SpawnArgs)movementArgs.Invoke(null, new object[] { def, 0, 100f, 100f, 0f, false });
                if (ground.domain != DirectFireDomain.Infantry || ground.airClass != AirMovementClass.None)
                    throw new InvalidOperationException("Ground definitions must retain ground movement.");
                Debug.Log("Aircraft spawn definitions passed for all four classes and the ground control.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(def);
            }
        }
    }
}
