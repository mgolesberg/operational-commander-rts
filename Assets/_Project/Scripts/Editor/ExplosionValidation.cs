using System;
using Sim.Core;
using Sim.Protocol;
using UnityEditor;
using UnityEngine;

namespace OCP.Editor
{
    [InitializeOnLoad]
    public static class ExplosionValidation
    {
        const string Key = "OCP.ValidateExplosion";
        static ExplosionValidation() => EditorApplication.playModeStateChanged += Changed;

        // Batch entry point. Do not pass -quit while waiting for Play Mode.
        public static void Run()
        {
            SessionState.SetBool(Key, true);
            EditorApplication.EnterPlaymode();
        }

        static void Changed(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            SessionState.EraseBool(Key);
            try
            {
                Validate();
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        static void Validate()
        {
            var world = SimTerrainQueries.CreateFlatTerrainWorld(400, 400, 1234, 2, null);
            world.InitializeGameplay(new SimTerrainQueries(world, 400, 400));
            int shooter = world.SpawnGameplayUnit(new SpawnArgs
                { x = 100, z = 100, hp = 100000, topY = 2, radius = .5f, indirectRange = 200 });
            int target = world.SpawnGameplayUnit(new SpawnArgs
                { x = 200, z = 100, hp = 100000, topY = 2, radius = .5f });
            var battery = new IndirectBattery(new TerrainSnapshots(world, 400, 400), world);
            var asset = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<PropelledWeaponDef>(
                "Assets/_Project/Data/Weapons/Explosives/Mortar81mmGround.asset"));
            try
            {
                asset.minimumCepM = asset.maximumCepM = 0;
                battery.Install(shooter, 0, asset, 1);
                var order = new Command(0, 0, CommandKind.GameplayOrder, (uint)shooter,
                    20000, 10000, type: (ushort)UnitOrder.AttackGround);
                int changes = 0;
                for (int tick = 1; tick <= 110; tick++)
                {
                    int hp = world.Gameplay.HP(target);
                    world.Step(tick == 1 ? new[] { order } : Array.Empty<Command>());
                    battery.Tick(tick / 10f);
                    if (world.Gameplay.HP(target) == hp) continue;
                    changes++;
                    if (!world.Gameplay.IsKneeling(target) || world.IndirectImpacts.Count != 1)
                        throw new InvalidOperationException("Damage timing or target posture mismatch.");
                }
                uint seed = SimXorShift.MixSeed(SimXorShift.MixSeed(1234u ^ 1u) ^ (uint)target);
                int expected = new ExplosionEquations(700, 3400, 3000, 24000)
                    .ResolveMhp(0, 10000, new int[9], 0, false, false, 0, 0, seed);
                var flashes = UnityEngine.Object.FindObjectsByType<IndirectBurstView>(FindObjectsSortMode.None);
                if (changes != 1 || battery.ImpactCount != 1 || world.Gameplay.HP(target) != 100000 - expected ||
                    flashes.Length != 1 || flashes[0].transform.position != new Vector3(200, 0, 100))
                    throw new InvalidOperationException("Unexpected burst count, position or damage.");
                Debug.Log("EXPLOSION PLAY MODE PASS damageMhp=" + expected);
            }
            finally
            {
                battery.Dispose();
                UnityEngine.Object.Destroy(asset);
            }
        }
    }
}
