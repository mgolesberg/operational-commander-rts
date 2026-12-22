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
        [Tooltip("SVG filename without the extension (e.g. heavy-infantry). Blank uses the prototype defaults.")]
        public string strategicSymbol;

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
        [Tooltip("Ground turn radius in meters. Zero permits turning in place.")] public float turnRadiusM;
        [Tooltip("Degrees/second")] public float rotationDegS = 1f;
        [Tooltip("Maximum short rearward move distance in meters. Zero disables automatic reverse.")]
        public float reverseMoveDistanceM;

        [Header("Air (mirrors Air Unit, Forward-only.md; ground units ignore)")]
        [Tooltip("Note key: air_movement_class (quad-plus, basic-helo, forward-only, forward-vtol)")]
        public string airMovementClass;
        [Tooltip("Note key: maximum_height_m, AGL ceiling, 0 = unbounded")]
        public float maximumHeightM;
        [Tooltip("Note key: minimum_speed_forward, m/s floor while airborne")]
        public float minimumSpeedForwardMS;
        [Tooltip("Wing stall speed in m/s. Zero uses the forward-only minimum speed.")]
        [Min(0f)] public float stallSpeedMS;
        [Tooltip("Note key: s_to_top_speed_forward")]
        public float secondsToTopSpeed;
        [Tooltip("Note key: s_to_break_from_top_speed")]
        public float secondsToBrake;
        [Tooltip("Note key: takeoff_assist")]
        public bool takeoffAssist;
        [Tooltip("Note key: minimum_landing_distance_m. Negative disables landing, zero permits vertical landing.")]
        public float minimumLandingDistanceM = -1f;
        [Tooltip("Note key: minimum_takeoff_distance_m, <=0 vertical (rotary) or no takeoff (forward-only)")]
        public float minimumTakeoffDistanceM;
        [Tooltip("Note key: minimum_flight_height_m, AGL floor")]
        public float minimumFlightHeightM = 15f;
        [Tooltip("Note key: detonates")]
        public bool detonates;
        [Tooltip("Legacy payload for detonating aircraft without a propelled weapon in slot 1.")]
        public PropelledWeaponDef airWarhead;
        [Tooltip("F-036 preferred height preset: Medium, AsLowAsPossible, Low, AsHighAsPractical, AsHighAsPossible")]
        public string preferredHeight = "Medium";
        [Tooltip("Default propelled engagement mode: ExplicitOnly or AnyTarget")]
        public string engageMode = "ExplicitOnly";
        [Tooltip("F-037 placeholder hardpoint count; no behavior yet")]
        public int hardpoints;
        [Tooltip("F-037 placeholder gravity bomb capability; no behavior yet")]
        public bool gravityBombCapable;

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
        public PropelledWeaponDef TerminalWarhead =>
            detonates ? (weapons.Count > 0 ? weapons[0] as PropelledWeaponDef : null) ?? airWarhead : null;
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
        public bool angularTurret;
        [Min(0f)] public float prototypeBarrelLengthM;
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
