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
        [Tooltip("Inside this, exposed infantry is near-certain dead")]
        public float lethalRadiusM;
        [Tooltip("At this range, a standing infantryman takes ~50% incapacitation")]
        public float casualtyRadiusM = 15f;
        [Tooltip("Expected blast damage at the casualty radius in milli-HP (default 5000 = median roll wounds 10HP infantry)")]
        public int casualtyDamage = 5000;
        [Tooltip("Epicenter cap in milli-HP (default max(40 x tnt, 40))")]
        public int maxDamage = 40000;

        [Header("Burst")]
        public GroundBurstProfile groundBurstProfile;
        [Tooltip("0 = ground burst (craters, frags bury); 5 = airburst (ring footprint, no crater)")]
        public float burstHeightM;
        [Tooltip("True = no fragment tail: damage ends past the casualty radius (generic warheads)")]
        public bool purePressure;
        [Tooltip("Meters")] public float craterRadiusM;
        [Tooltip("Meters")] public float craterDepthM;

        [Header("Unguided indirect fire")]
        [Min(0f)] public float minimumCepM = 1f;
        [Min(0f)] public float maximumCepM = 18f;
        [Min(0.01f)] public float dispersionExponent = 1.5f;
        [Min(1f)] public float alongToCrossRatio = 2f;
        public bool highArc;
        [Min(0f)] public float sustainedSecondsPerShot;
        [Min(0f)] public float reloadPerTubeS;

        [Header("Flight (see Ballistics.cs; damage lives in ExplosiveDamage.cs)")]
        public PropelledFlight flight;
        [Tooltip("m/s launch/release speed")] public float launchSpeedMS;
        [Tooltip("Quadratic drag coefficient (~2e-5 shells, ~1e-4 mortars)")]
        public float ballisticDrag;
    }
}
