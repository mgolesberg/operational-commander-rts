using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    // Data contract mirrors ocp-rts-notes/_templates_obsidian/Unit.md.
    // Field names keep the note keys (minus _m/_s unit suffixes, which move to tooltips).
    [CreateAssetMenu(menuName = "OCP/Unit Def", fileName = "NewUnitDef")]
    public sealed class UnitDef : ScriptableObject
    {
        [Header("Design")]
        [TextArea] public string designerNotes;
        [TextArea] public string flavorText;

        [Header("Domain")]
        public bool air;
        public bool naval;
        [Tooltip("Note key: unit_class (e.g. infantry)")]
        public string unitClass;
        [Tooltip("Note key: specialized_class (e.g. assault)")]
        public string specializedClass;

        [Header("Body")]
        [Tooltip("Milli-HP (1000 = 1 HP)")]
        public int health = 1000;
        [Header("Armor (flat integer reduction, AoE-style: damage minus armor, minimum 1 chip)")]
        [Tooltip("Note key: direct_armor — flat milli-HP points subtracted from every direct-fire hit")]
        public int directArmor;
        [Tooltip("Note key: blast_armor — flat milli-HP points subtracted from explosive overpressure (F-003)")]
        public int blastArmor;
        [Tooltip("Meters")] public float lengthM = 1f;
        [Tooltip("Meters")] public float widthM = 1f;
        [Tooltip("Meters")] public float heightM = 1f;
        [Tooltip("Meters the primary gun extends past the hull when pointing forward")]
        [Min(0f)] public float gunOverhangM;
        [Tooltip("Note key: size_class (e.g. micro)")]
        public string sizeClass;

        [Header("Movement")]
        [Tooltip("Note key: movement_class")]
        public LocomotionClass locomotionClass;
        [SerializeField, HideInInspector] private string movementClass;

        public LocomotionClass Locomotion
        {
            get
            {
                if (locomotionClass != LocomotionClass.Unspecified)
                    return locomotionClass;
                switch (movementClass)
                {
                    case "foot": return LocomotionClass.Leg;
                    case "track": return LocomotionClass.Track;
                    case "wheel": return LocomotionClass.Wheeled;
                    case "walker": return LocomotionClass.Walker;
                    case "hover": return LocomotionClass.Hover;
                    default: return LocomotionClass.Unspecified;
                }
            }
        }
        [Tooltip("m/s")] public float topSpeedForwardMS = 1f;
        [Tooltip("m/s")] public float cruiseSpeedMS = 1f;
        [Tooltip("m/s^2")] public float accelerationForwardMS2 = 1f;
        [Tooltip("m/s")] public float topSpeedReverseMS = 1f;
        [Tooltip("m/s^2")] public float accelerationReverseMS2 = 1f;
        [Tooltip("m/s^2 in both directions, independent of terrain. Zero uses immediate braking.")]
        [Min(0f)] public float brakingMS2;
        [Tooltip("Meters, 0 = turn in place")] public float turnRadiusM;
        [Tooltip("Degrees/second")] public float rotationDegS = 1f;
        [Tooltip("Maximum short rearward move distance in meters. Zero disables automatic reverse.")]
        public float reverseMoveDistanceM;

        [Header("Sensors")]
        [Tooltip("Degrees right of facing")] public float visionDegRight = 1f;
        [Tooltip("Degrees left of facing")] public float visionDegLeft = 2f;
        public float standardDetection = 1f;
        public float standardSignature = 1f;
        public float emDetection = 1f;
        public float emSignature = 1f;
        [Tooltip("Meters")] public float commsRangeM = 1f;
        public bool commsDirectional;

        [Header("Hardpoints / Transport (TBD in notes)")]
        public string wings;
        public string internalSpots;
        public string externalSpots;

        public int InternalCapacity => ReadCapacity(internalSpots);
        public int ExternalCapacity => ReadCapacity(externalSpots);

        static int ReadCapacity(string spots)
        {
            return int.TryParse(spots, out var capacity) && capacity > 0 ? capacity : 0;
        }
        public string carryValue;

        [Header("Loadout (up to 3 weapon slots per template)")]
        [Tooltip("References to weapon def assets (plain refs: SerializeReference cannot hold ScriptableObjects)")]
        public List<WeaponDef> weapons = new List<WeaponDef>();
        [Tooltip("Onboard projectile capacity by weapon slot.")]
        public List<int> projectileAmmoCapacity = new List<int>();
        [Tooltip("One entry per weapon slot. Legacy assets without an entry use the weapon's original mount.")]
        public List<DirectWeaponMount> directMounts = new List<DirectWeaponMount>();

        public DirectWeaponMount DirectMountAt(int slot, DirectWeaponDef weapon)
        {
            if (directMounts != null && slot < directMounts.Count && directMounts[slot] != null)
                return directMounts[slot];
            return weapon.LegacyMount();
        }

        [Header("Special Abilities")]
        public List<UnitAbility> abilities = new List<UnitAbility>();

        [Header("Vision (up to 5 windows)")]
        [Tooltip("Directional sight arcs; each may traverse with a weapon slot")]
        public List<VisionWindow> vision = new List<VisionWindow>();

        [Header("Art (billboard plates)")]
        [Tooltip("Optional prototype shape for 3D test views.")]
        public PrototypeVehicleShape prototypeVehicleShape;
        public Texture2D prototypeVehicleTexture;
        [Tooltip("Front view; sized from length/height")]
        public Texture2D billboard;
        [Tooltip("Rear view when facing away from the camera; null reuses front")]
        public Texture2D billboardRear;
        [Tooltip("Kneeling front view; null reuses standing front")]
        public Texture2D billboardKneelFront;
        [Tooltip("Kneeling rear view; null reuses kneeling front")]
        public Texture2D billboardKneelRear;
        [Tooltip("Optional second plate stacked above (e.g. tank turret)")]
        public Texture2D turretBillboard;

        public bool HasAbility(string abilityId)
        {
            if (abilities == null)
                return false;
            foreach (var ability in abilities)
            {
                if (ability != null && ability.id == abilityId)
                    return true;
            }
            return false;
        }
    }

    [System.Serializable]
    public sealed class UnitAbility
    {
        [Tooltip("Stable id, e.g. take_cover")]
        public string id;
        public string displayName;
        [TextArea] public string description;
        public DirectWeaponDef resistedWeapon;
        [Min(0)] public int damageReduction;
    }
}
