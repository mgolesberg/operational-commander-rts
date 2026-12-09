using UnityEngine;
using UnityEngine.Serialization;

namespace OCP
{
    // Data contract mirrors ocp-rts-notes/_templates_obsidian/Direct Weapon.md.
    [CreateAssetMenu(menuName = "OCP/Direct Weapon Def", fileName = "NewDirectWeaponDef")]
    public sealed class DirectWeaponDef : WeaponDef
    {
        [Range(0f, 1f)]
        [FormerlySerializedAs("accuracy1m2AtEffective")]
        [Tooltip("Hit chance against a 1 × 1 m target at 500 m")]
        public float accuracy1m2At500M = 0.6f;
        [Tooltip("Tracer tint in By Type mode. Zero alpha uses the firing unit type color.")]
        public Color tracerTint;

        // Serialized for older weapon assets whose unit slots have no mount yet.
        [HideInInspector] public string mountSpot;
        [HideInInspector] public float mountDirectionDeg;
        [HideInInspector] public float freeTraverseDeg;
        [HideInInspector] public float freeTraverseDegS;
        [HideInInspector] public float minElevationDeg;
        [HideInInspector] public float maxElevationDeg = 180f;
        [HideInInspector] public float verticalDegS = 180f;
        [HideInInspector] public float topSpeedReductionWhenFiringMS;
        [HideInInspector] public float movingAccuracyReduction;

        public DirectWeaponMount LegacyMount()
        {
            return new DirectWeaponMount
            {
                mountSpot = mountSpot, mountDirectionDeg = mountDirectionDeg,
                freeTraverseDeg = freeTraverseDeg, freeTraverseDegS = freeTraverseDegS,
                minElevationDeg = minElevationDeg, maxElevationDeg = maxElevationDeg,
                verticalDegS = verticalDegS,
                topSpeedReductionWhenFiringMS = topSpeedReductionWhenFiringMS,
                movingAccuracyReduction = movingAccuracyReduction
            };
        }
    }

    [System.Serializable]
    public sealed class DirectWeaponMount
    {
        public string mountSpot;
        public float mountDirectionDeg;
        [Range(0f, 360f)] public float freeTraverseDeg;
        public float freeTraverseDegS;
        public float minElevationDeg;
        public float maxElevationDeg = 180f;
        public float verticalDegS = 180f;
        [Min(0f)] public float topSpeedReductionWhenFiringMS;
        [Range(0f, 1f)] public float movingAccuracyReduction;
    }
}
