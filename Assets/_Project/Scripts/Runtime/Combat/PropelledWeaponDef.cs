using UnityEngine;

namespace OCP
{
    public enum PropelledFlight : byte
    {
        Ballistic, // mortars, shells, rockets after burnout
        Thrown, // grenades
        Dropped, // gravity bombs, released with aircraft velocity
        Static // misc warheads, no flight
    }

    // Data contract mirrors ocp-rts-notes/_templates_obsidian/Propelled Weapon.md.
    [CreateAssetMenu(menuName = "OCP/Propelled Weapon Def", fileName = "NewPropelledWeaponDef")]
    public sealed class PropelledWeaponDef : WeaponDef
    {
        [Tooltip("Meters")] public float effectiveRangeM;
        [Tooltip("Mount hardpoint id, e.g. top_right")]
        public string mountSpot;
        [Tooltip("Mount facing, degrees clockwise from hull forward")]
        public float mountDirectionDeg;
        [Header("Charge")]
        [Tooltip("Note key: tnt_equivalent_kg")]
        public float tntEquivalentKg;
        [Tooltip("Fragmentation lethal reference radius in meters")]
        public float lethalRadiusM;
        [Tooltip("Fragmentation casualty reference radius in meters")]
        public float casualtyRadiusM = 15f;
        [Min(0), Tooltip("Blast base in whole HP")] public int maxBlastDamage;
        [Min(0), Tooltip("Fragment base in whole HP")] public int maxFragDamage;
        [Min(0), Tooltip("Meters above impact surface")] public float burstHeightM;
        [Tooltip("Meters")] public float craterRadiusM;
        [Tooltip("Meters")] public float craterDepthM;

        [Header("Directional warhead")]
        [Min(0f), Tooltip("Forward ray length in meters. Zero selects blast and fragmentation.")]
        public float forwardDamageReachM;
        [Min(0), Tooltip("Maximum direct damage in whole HP")]
        public int maxDirectionalDamage;

        [Header("Unguided indirect fire")]
        [Min(0f)] public float minimumCepM = 1f;
        [Min(0f)] public float maximumCepM = 18f;
        [Min(0.01f)] public float dispersionExponent = 1.5f;
        [Min(1f)] public float alongToCrossRatio = 2f;
        public bool highArc;
        [Min(0f)] public float sustainedSecondsPerShot;
        [Min(0f)] public float burstSecondsPerShot;
        [Min(0)] public int burstRoundLimit;
        [Min(0f)] public float reloadPerTubeS;

        [Header("Flight (see Ballistics.cs; damage lives in ExplosionEquations.cs)")]
        public PropelledFlight flight;
        [Tooltip("Note key: can_target_air. Permits targeting aircraft.")]
        public bool canTargetAir;
        [Tooltip("m/s launch/release speed")] public float launchSpeedMS;
        [Tooltip("Quadratic drag coefficient (~2e-5 shells, ~1e-4 mortars)")]
        public float ballisticDrag;
    }
}
