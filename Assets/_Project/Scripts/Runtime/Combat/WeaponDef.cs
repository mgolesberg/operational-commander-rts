using UnityEngine;

namespace OCP
{
    // Shared fields for Direct Weapon and Propelled Weapon templates.
    public abstract class WeaponDef : ScriptableObject
    {
        public string weaponName;
        [TextArea] public string flavorText;
        [Tooltip("Meters")] public float maximumRangeM;
        [Tooltip("Milli-HP per hit (1000 = 1 HP)")]
        public int damagePerHit;
        [Tooltip("Note key: 'seconds per shot'")]
        public float secondsPerShot;
        [Tooltip("Auto-targeting skips infantry unless nothing else is in range (explicit orders override)")]
        public bool avoidInfantry;
    }
}
