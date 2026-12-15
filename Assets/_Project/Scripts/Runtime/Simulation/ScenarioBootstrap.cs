using System.Collections.Generic;
using Sim.Core;
using UnityEngine;

namespace OCP
{
    // Scene-authored configuration and composition root for a prototype match.
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "OCP", "OCP.Runtime", "OrdersDriver")]
    public sealed class ScenarioBootstrap : MonoBehaviour
    {
        public UnitDef infantryDef;
        public UnitDef buggyDef;
        public UnitDef tankDef;
        public UnitDef mortarDef;
        public int playerSide;
        public uint seed = 1234;
        public DemoScenario scenario;
        public int mapSize = 400;
        public float simSpeed = 1f;

        public enum DemoScenario
        {
            OrdersDemo,
            BuggyVsInfantry,
            TrenchRat,
            OrderQueue,
            MortarRange,
            Transport,
            Crucible,
            Gettysburg,
            GroundburstTest,
            InfantryAmbush
        }

        public PropelledWeaponDef[] testBursts;
        internal Simulation World => terrainWorld;

        [Header("Presentation")]
        public float tracerLife = 0.8f;
        public float tracerWidth = 0.15f;
        public int tracerPoolSize = 64;
        [Tooltip("Milli-HP per hit at which tracers render heavy")]
        public int heavyTracerDamage = 50000;
        public float heavyTracerScale = 3f;

        const int MaxUnits = 64;
        readonly Dictionary<WeaponDef, int> weaponIds = new Dictionary<WeaponDef, int>();
        Simulation terrainWorld;
        public MatchRunner Match { get; private set; }
        internal MatchPresentation Presentation { get; private set; }
        internal DemoScenarioScript Script { get; private set; }
        internal TerrainSnapshots Terrain { get; private set; }
        public IndirectBattery Battery => Presentation?.Battery;

        void Start()
        {
            if (scenario == DemoScenario.Crucible)
                mapSize = LargeMapPresets.CrucibleSize;
            else if (scenario == DemoScenario.Gettysburg)
                mapSize = LargeMapPresets.GettysburgSize;
            var map = CreateScenarioWorld();
            terrainWorld.InitializeGameplay(map, TerrainSpeedData.Load());
            Match = new MatchRunner(terrainWorld);
            Presentation = new MatchPresentation(this, terrainWorld);
            if (mortarDef != null)
                Presentation.EnsureBattery();
            Script = new DemoScenarioScript(this);
            Match.BeforeTick += Presentation.CapturePrevPositions;
            Match.AfterTick += Presentation.ConsumeTick;
            Match.AfterTick += Script.Tick;
            Script.SpawnForces();
        }

        void Update()
        {
            if (Match == null)
                return;
            Presentation.Render(Match.Advance(Time.deltaTime * simSpeed));
        }

        void OnDestroy() => Presentation?.Dispose();
        void OnGUI() => Script?.Draw();

        SimTerrainQueries CreateScenarioWorld()
        {
            MapData movementPaint = null;
            MapData terrainPaint = null;
            switch (scenario)
            {
                case DemoScenario.MortarRange:
                    terrainWorld = MapPresets.CreateSimMortarRange(mapSize, seed, MaxUnits);
                    break;
                case DemoScenario.TrenchRat:
                    terrainWorld = MapPresets.CreateSimTrenchRat(mapSize, seed, MaxUnits, out terrainPaint);
                    break;
                case DemoScenario.Crucible:
                    movementPaint = LargeMapPresets.CreateCrucible();
                    break;
                case DemoScenario.Gettysburg:
                    movementPaint = LargeMapPresets.CreateGettysburg();
                    break;
                case DemoScenario.OrdersDemo:
                    movementPaint = new MapData(mapSize, mapSize);
                    MapPresets.PaintOrders(movementPaint);
                    break;
                default:
                    terrainWorld = SimTerrainQueries.CreateFlatTerrainWorld(mapSize, mapSize, seed, MaxUnits, null);
                    break;
            }
            if (movementPaint != null)
                terrainWorld = MapPresets.SampleHeightfieldWorld(movementPaint, mapSize, seed, MaxUnits, null);

            Terrain = new TerrainSnapshots(terrainWorld, mapSize, mapSize, terrainPaint ?? movementPaint);
            return new SimTerrainQueries(terrainWorld, mapSize, mapSize, movementPaint);
        }

        internal static SpawnArgs MovementArgs(UnitDef def, int side, float x, float z, float yaw, bool interiorFixture = false)
        {
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = yaw;
            a.side = side;
            a.domain = def.unitClass == "infantry"
                ? DirectFireDomain.Infantry : DirectFireDomain.Vehicle;
            a.hp = def.health;
            a.radius = Mathf.Max(def.lengthM, def.widthM) * 0.5f;
            a.hitboxWidth = def.widthM;
            a.hitboxLength = def.lengthM;
            a.topY = def.heightM;
            a.topSpeed = def.topSpeedForwardMS;
            a.locomotion = def.Locomotion;
            a.internalSpots = interiorFixture ? 2 : def.InternalCapacity;
            a.externalSpots = interiorFixture ? 0 : def.ExternalCapacity;
            a.reverseSpeed = def.topSpeedReverseMS;
            a.forwardAcceleration = def.accelerationForwardMS2;
            a.reverseAcceleration = def.accelerationReverseMS2;
            a.braking = def.brakingMS2;
            a.reverseMoveDistance = def.reverseMoveDistanceM;
            a.rotRadS = def.rotationDegS * Mathf.Deg2Rad;
            a.turnRadius = def.turnRadiusM;
            return a;
        }

        internal static SlotArgs WeaponSlot(UnitDef def, int s, WeaponDef w, int weaponId)
        {
            var sl = new SlotArgs();
            sl.weaponId = weaponId;
            sl.damage = w.damagePerHit;
            sl.period = w.secondsPerShot;
            sl.maxRange = w.maximumRangeM;
            sl.avoidInfantry = w.avoidInfantry;
            var dw = w as DirectWeaponDef;
            if (dw != null)
            {
                var mount = def.DirectMountAt(s, dw);
                sl.accuracy1m2At500M = dw.accuracy1m2At500M;
                sl.movingAccuracyReduction = mount.movingAccuracyReduction;
                sl.firingSpeedReduction = Mathf.Max(0f, mount.topSpeedReductionWhenFiringMS);
                sl.traverseHalfRad = mount.freeTraverseDeg * 0.5f * Mathf.Deg2Rad;
                sl.traverseRadS = mount.freeTraverseDegS * Mathf.Deg2Rad;
                sl.mountDirRad = mount.mountDirectionDeg * Mathf.Deg2Rad;
                if (mount.mountSpot == "front_center")
                    sl.muzzleForwardM = def.lengthM * 0.5f;
                // The authored 0â€“180 convention represents unrestricted pitch.
                if (mount.minElevationDeg != 0f || mount.maxElevationDeg != 180f)
                {
                    sl.limitElevation = true;
                    sl.minElevationRad = mount.minElevationDeg * Mathf.Deg2Rad;
                    sl.maxElevationRad = mount.maxElevationDeg * Mathf.Deg2Rad;
                    sl.elevationRadS = mount.verticalDegS * Mathf.Deg2Rad;
                }
            }
            else
            {
                // TODO: propelled guidance; ungated until then.
                sl.sigma = 0f;
                sl.traverseHalfRad = Mathf.PI;
                sl.traverseRadS = 1000f;
                sl.mountDirRad = 0f;
            }
            return sl;
        }

        internal int SpawnUnit(UnitDef def, int side, float x, float z, bool interiorFixture = false,
            int? initialHealth = null, float? initialYaw = null)
        {
            var yaw = initialYaw ?? (side == playerSide ? Mathf.PI * 0.5f : -Mathf.PI * 0.5f);
            var a = MovementArgs(def, side, x, z, yaw, interiorFixture);
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.armorDirect = def.directArmor;
            a.armorBlast = def.blastArmor;
            if (def.HasAbility("frontal_armor"))
            {
                a.armorMin = BodyArmor.FrontalArmorMin;
                a.armorMax = BodyArmor.FrontalArmorMax;
            }
            if (def.abilities != null)
            {
                foreach (var ability in def.abilities)
                {
                    if (ability == null || ability.id != "own_weapon_protection" || ability.resistedWeapon == null)
                        continue;
                    a.resistedWeaponId = WeaponId(ability.resistedWeapon);
                    a.damageReduction = ability.damageReduction;
                    break;
                }
            }
            var slotCount = def.weapons.Count;
            if (slotCount > global::Sim.Core.Simulation.GameplayUnits.MaxSlots)
                slotCount = global::Sim.Core.Simulation.GameplayUnits.MaxSlots;
            var slots = new SlotArgs[slotCount];
            for (var s = 0; s < slotCount; s++)
            {
                var w = def.weapons[s];
                if (w == null)
                    continue;
                if (w is PropelledWeaponDef propelled)
                {
                    if (propelled.flight == PropelledFlight.Ballistic)
                        a.indirectRange = Mathf.Max(a.indirectRange, propelled.maximumRangeM);
                    continue;
                }
                slots[s] = WeaponSlot(def, s, w, WeaponId(w));
            }
            a.slots = slots;
            var id = terrainWorld.SpawnGameplayUnit(a, initialHealth);
            Script.RegisterUnit(id, side, a.domain);
            Presentation.SpawnView(id, def, side, x, z);
            for (var s = 0; s < slotCount; s++)
            {
                if (def.weapons[s] is PropelledWeaponDef propelled && propelled.flight == PropelledFlight.Ballistic)
                {
                    Presentation.EnsureBattery();
                    var capacity = s < def.projectileAmmoCapacity.Count ? def.projectileAmmoCapacity[s] : 0;
                    Presentation.Battery.Install(id, s, propelled, capacity);
                }
            }
            return id;
        }

        int WeaponId(WeaponDef weapon)
        {
            int id;
            if (weaponIds.TryGetValue(weapon, out id))
                return id;
            id = weaponIds.Count + 1;
            weaponIds.Add(weapon, id);
            if (weapon is DirectWeaponDef direct && direct.tracerTint.a > 0f)
                Presentation.SetTracerTint(id, direct.tracerTint);
            return id;
        }
    }
}
