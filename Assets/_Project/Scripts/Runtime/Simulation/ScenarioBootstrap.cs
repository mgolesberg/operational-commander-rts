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
        public UnitDef battlestarDef;
        public UnitDef bigBrotherDef;
        public UnitDef sovereignDef;
        public UnitDef mortarDef;
        public UnitDef witnessDef;
        public UnitDef retributionDef;
        public UnitDef santiagoDef;
        public UnitDef sharkDef;
        public int playerSide;
        public uint seed = 1234;
        public DemoScenario scenario;
        public int mapSize = 400;
        public float simSpeed = 1f;

        [Header("Development")]
        [SerializeField, Tooltip("Write a CSV timing row for each simulation tick in the Editor or a Development Build.")]
        bool logTickTimings;

        public enum DemoScenario
        {
            OrdersDemo,
            BuggyVsInfantry,
            TrenchRat,
            OrderQueue,
            MortarRange,
            Transport,
            Crucible,
            CrucibleAssault,
            Gettysburg,
            GroundburstTest,
            InfantryAmbush,
            TankDuel,
            BigBrother,
            CrucibleSmall,
            Witness,
            WitnessSovereigns,
            StrategicSymbols,
            InfantrySprint,
            WoundStatus
        }

        public PropelledWeaponDef[] testBursts;
        internal Simulation World => terrainWorld;

        [Header("Presentation")]
        [Min(1f)] public float symbolShowBelowPixels = 14f;
        [Min(1f)] public float symbolModelReturnPixels = 14f;
        [Tooltip("Symbol width in pixels at the 1080p reference height; scales with viewport height.")]
        [Min(1f)] public float symbolWidthPixels = 28f;
        public float tracerLife = 0.8f;
        public float tracerWidth = 0.3f;
        public int tracerPoolSize = 64;
        [Tooltip("Milli-HP per hit at which tracers render heavy")]
        public int heavyTracerDamage = 50000;
        public float heavyTracerScale = 3f;

        public static bool IsCrucible(DemoScenario value) =>
            value == DemoScenario.Crucible || value == DemoScenario.CrucibleSmall ||
            value == DemoScenario.CrucibleAssault;

        public string bakedMapHash;
        internal bool RebuildBakedTerrain { get; private set; }

        public static string LargeMapAssetName(DemoScenario scenario) =>
            scenario == DemoScenario.CrucibleAssault ? "CrucibleAssault"
            : IsCrucible(scenario) || scenario == DemoScenario.Witness || scenario == DemoScenario.WitnessSovereigns ? "Crucible" : "Gettysburg";

        public static string LargeMapPreset(DemoScenario scenario) =>
            scenario == DemoScenario.CrucibleAssault ? "Crucible" : LargeMapAssetName(scenario);

        public static TextAsset LargeMapAsset(DemoScenario scenario)
        {
            string name = LargeMapAssetName(scenario);
            return Resources.Load<TextAsset>("OcpMaps/" + name)
                ?? throw new System.InvalidOperationException("Missing authored map " + name);
        }

        const int MaxUnits = 64;
        readonly Dictionary<WeaponDef, int> weaponIds = new Dictionary<WeaponDef, int>();
        Simulation terrainWorld;
        public MatchRunner Match { get; private set; }
        internal MatchPresentation Presentation { get; private set; }
        internal DemoScenarioScript Script { get; private set; }
        internal TerrainSnapshots Terrain { get; private set; }
        public IndirectBattery Battery => Presentation?.Battery;

        public void SetUnitVisible(int unitId, bool visible) => Presentation?.SetUnitVisible(unitId, visible);

        void Start()
        {
            if (IsCrucible(scenario) || scenario == DemoScenario.Witness || scenario == DemoScenario.WitnessSovereigns)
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
            Match.PresentTick += Presentation.ConsumeTick;
            Match.AfterTick += Script.Tick;
            Script.SpawnForces();
        }

        void Update()
        {
            if (Match == null)
                return;
            if (Debug.isDebugBuild) UpdateTickTimingLog();
            Presentation.Render(Match.Advance(Time.deltaTime * simSpeed));
        }

        void OnDestroy()
        {
            CloseTickTimingLog();
            Presentation?.Dispose();
        }

        System.IO.StreamWriter tickTimingLog;
        int tickTimingRows;

        void UpdateTickTimingLog()
        {
            if (logTickTimings == (tickTimingLog != null)) return;
            if (!logTickTimings)
            {
                CloseTickTimingLog();
                return;
            }

            try
            {
                string directory = System.IO.Path.Combine(Application.persistentDataPath, "TickTimings");
                System.IO.Directory.CreateDirectory(directory);
                string file = System.IO.Path.Combine(directory,
                    System.FormattableString.Invariant($"{scenario}-{System.DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.csv"));
                tickTimingLog = new System.IO.StreamWriter(new System.IO.FileStream(file, System.IO.FileMode.CreateNew,
                    System.IO.FileAccess.Write, System.IO.FileShare.Read));
                tickTimingLog.WriteLine(MatchRunner.TickTimingSample.CsvHeader);
                tickTimingLog.Flush();
                tickTimingRows = 0;
                Match.RecordTickTiming = WriteTickTiming;
                Debug.Log($"OCP tick timing log at {file}", this);
            }
            catch (System.Exception error) when (error is System.IO.IOException || error is System.UnauthorizedAccessException)
            {
                logTickTimings = false;
                CloseTickTimingLog();
                Debug.LogWarning($"OCP tick timing log could not start. {error.Message}", this);
            }
        }

        void WriteTickTiming(MatchRunner.TickTimingSample sample)
        {
            try
            {
                tickTimingLog.WriteLine(sample.ToCsv(Time.frameCount, Presentation.LastTickTimings, Script.LastDeathProcessing));
                if (++tickTimingRows % SimMath.TickRate == 0) tickTimingLog.Flush();
            }
            catch (System.Exception error) when (error is System.IO.IOException || error is System.UnauthorizedAccessException)
            {
                logTickTimings = false;
                CloseTickTimingLog();
                Debug.LogWarning($"OCP tick timing log stopped. {error.Message}", this);
            }
        }

        void CloseTickTimingLog()
        {
            if (Match != null) Match.RecordTickTiming = null;
            var writer = tickTimingLog;
            tickTimingLog = null;
            try { writer?.Dispose(); }
            catch (System.IO.IOException error)
            {
                Debug.LogWarning($"OCP tick timing log could not finish writing. {error.Message}", this);
            }
        }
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
                case DemoScenario.CrucibleSmall:
                case DemoScenario.CrucibleAssault:
                case DemoScenario.Gettysburg:
                case DemoScenario.Witness:
                case DemoScenario.WitnessSovereigns:
                    var asset = LargeMapAsset(scenario);
                    var document = AuthoredMap.Parse(asset.text);
                    if (document.Preset != LargeMapPreset(scenario)) throw new System.FormatException("Mismatched scenario map " + asset.name);
                    int capacity = scenario == DemoScenario.CrucibleSmall ? CrucibleBattle.SmallCapacity :
                        scenario == DemoScenario.Crucible ? CrucibleBattle.Capacity : MaxUnits;
                    terrainWorld = scenario == DemoScenario.Witness
                        ? WitnessPracticePlan.BuildWorld(document, seed, capacity, out movementPaint)
                        : scenario == DemoScenario.CrucibleAssault
                        ? CrucibleAssaultPlan.BuildWorld(document, seed, CrucibleAssaultPlan.Capacity, out movementPaint)
                        : LargeMapPresets.BuildAuthored(document, seed, capacity, out movementPaint);
                    RebuildBakedTerrain = bakedMapHash != Hash128.Compute(asset.text).ToString();
                    break;
                case DemoScenario.OrdersDemo:
                    movementPaint = new MapData(mapSize, mapSize);
                    MapPresets.PaintOrders(movementPaint);
                    break;
                default:
                    terrainWorld = SimTerrainQueries.CreateFlatTerrainWorld(mapSize, mapSize, seed, MaxUnits, null);
                    break;
            }
            if (movementPaint != null && terrainWorld == null)
                terrainWorld = MapPresets.SampleHeightfieldWorld(movementPaint, mapSize, seed, MaxUnits, null);

            Terrain = new TerrainSnapshots(terrainWorld, mapSize, mapSize, terrainPaint ?? movementPaint);
            return new SimTerrainQueries(terrainWorld, mapSize, mapSize, movementPaint);
        }

        internal static SpawnArgs MovementArgs(UnitDef def, int side, float x, float z, float yaw, bool interiorFixture = false,
            float maxTargetZ = 0f)
        {
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.maxTargetZ = maxTargetZ;
            a.yaw = yaw;
            a.side = side;
            a.domain = def.air ? DirectFireDomain.Aircraft
                : def.unitClass == "infantry" ? DirectFireDomain.Infantry : DirectFireDomain.Vehicle;
            a.hp = def.health;
            a.radius = Mathf.Max(def.lengthM, def.widthM) * 0.5f;
            a.hitboxWidth = def.widthM;
            a.hitboxLength = def.lengthM;
            a.topY = def.heightM;
            a.topSpeed = def.topSpeedForwardMS;
            a.locomotion = def.Locomotion;
            a.foldsIntoTwoSeats = def.HasAbility("two_infantry_in_a_trench_coat");
            a.internalSpots = interiorFixture ? 2 : def.InternalCapacity;
            a.externalSpots = interiorFixture ? 0 : def.ExternalCapacity;
            a.reverseSpeed = def.topSpeedReverseMS;
            a.forwardAcceleration = def.accelerationForwardMS2;
            a.reverseAcceleration = def.accelerationReverseMS2;
            a.braking = def.brakingMS2;
            a.reverseMoveDistance = def.reverseMoveDistanceM;
            a.rotRadS = def.rotationDegS * Mathf.Deg2Rad;
            a.turnRadius = def.turnRadiusM;
            if (System.Enum.TryParse(def.engageMode, true, out EngageMode engagement))
                a.engageMode = engagement;
            if (def.air)
            {
                a.airClass = def.airMovementClass?.Trim().ToLowerInvariant() switch
                {
                    "quad-plus" => AirMovementClass.QuadPlus,
                    "basic-helo" => AirMovementClass.BasicHelo,
                    "forward-only" => AirMovementClass.ForwardOnly,
                    "forward-vtol" => AirMovementClass.ForwardVtol,
                    _ => throw new System.ArgumentException($"{def.name} has an invalid air movement class.")
                };
                a.wings = string.IsNullOrWhiteSpace(def.wings)
                    ? a.airClass == AirMovementClass.ForwardOnly
                    : string.Equals(def.wings, "true", System.StringComparison.OrdinalIgnoreCase);
                a.stallSpeedMS = def.stallSpeedMS;
                a.minSpeedMS = def.minimumSpeedForwardMS;
                a.turnRadius = 0f;
                a.maxHeightM = def.maximumHeightM;
                a.minFlightHeightM = def.minimumFlightHeightM;
                a.minLandingDistanceM = def.minimumLandingDistanceM < 0f ? (float?)null : def.minimumLandingDistanceM;
                a.minTakeoffDistanceM = def.minimumTakeoffDistanceM;
                a.takeoffAssist = def.takeoffAssist;
                a.detonates = def.detonates;
                if (System.Enum.TryParse(def.preferredHeight, true, out PreferredHeight preferred))
                    a.preferredHeight = preferred;
                a.hardpoints = def.hardpoints;
                a.gravityBombCapable = def.gravityBombCapable;
                if (def.secondsToTopSpeed > 0f)
                    a.forwardAcceleration = a.topSpeed / def.secondsToTopSpeed;
                if (def.secondsToBrake > 0f)
                    a.braking = a.topSpeed / def.secondsToBrake;
                var payload = def.TerminalWarhead;
                if (payload != null)
                {
                    a.warheadForwardReachCm = Mathf.RoundToInt(payload.forwardDamageReachM * 100f);
                    a.warheadMaxDirectMhp = checked(payload.maxDirectionalDamage * 1000);
                    a.warheadBlastMhp = checked(payload.maxBlastDamage * 1000);
                    a.warheadFragMhp = checked(payload.maxFragDamage * 1000);
                    a.warheadLethalCm = Mathf.RoundToInt(payload.lethalRadiusM * 100f);
                    a.warheadCasualtyCm = Mathf.RoundToInt(payload.casualtyRadiusM * 100f);
                    a.warheadCanTargetAir = payload.canTargetAir;
                }
            }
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
                else if (mount.mountSpot == "right_center")
                    sl.muzzleRightM = def.widthM * PrototypeVehicleGeometry.MechArmOffset;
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

        internal static void ApplyArmor(ref SpawnArgs a, UnitDef def, System.Func<WeaponDef, int> weaponId)
        {
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.armorDirect = def.directArmor;
            a.armorBlast = def.blastArmor;
            // F-045: the hull-facing rule keys off the ability, not the armor
            // values, so future non-frontal armor stays opt-in.
            a.frontalArmor = def.HasAbility("frontal_armor");
            if (a.frontalArmor)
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
                    a.resistedWeaponId = weaponId(ability.resistedWeapon);
                    a.damageReduction = ability.damageReduction;
                    break;
                }
            }
        }

        internal int SpawnUnit(UnitDef def, int side, float x, float z, bool interiorFixture = false,
            int? initialHealth = null, float? initialYaw = null, bool startLanded = false, float initialAltitudeM = 0f,
            float maxTargetZ = 0f, EngageMode? engageMode = null, AutoEngageDistance autoEngageDistance = default)
        {
            var yaw = initialYaw ?? (side == playerSide ? Mathf.PI * 0.5f : -Mathf.PI * 0.5f);
            var a = MovementArgs(def, side, x, z, yaw, interiorFixture, maxTargetZ);
            a.engageMode = engageMode ?? a.engageMode;
            a.autoEngageDistance = autoEngageDistance;
            a.startLanded = startLanded;
            a.spawnAltM = initialAltitudeM;
            ApplyArmor(ref a, def, WeaponId);
            var slotCount = def.weapons.Count;
            if (slotCount > global::Sim.Core.Simulation.GameplayUnits.MaxSlots)
                slotCount = global::Sim.Core.Simulation.GameplayUnits.MaxSlots;
            var slots = new SlotArgs[slotCount];
            for (var s = 0; s < slotCount; s++)
            {
                var w = def.weapons[s];
                if (w == null || s == 0 && a.detonates && w == def.TerminalWarhead)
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
            // Construction (tick 0) uses the ordered registration path; player
            // reinforcements after the start use the post-tick-safe path.
            var id = terrainWorld.Tick == 0
                ? terrainWorld.SpawnGameplayUnit(a, initialHealth)
                : terrainWorld.SpawnReinforcement(a, initialHealth);
            Script.RegisterUnit(id, side, a.domain);
            Presentation.SpawnView(id, def, side, x, z);
            for (var s = 0; s < slotCount; s++)
            {
                if (def.weapons[s] is PropelledWeaponDef propelled && propelled.flight == PropelledFlight.Ballistic &&
                    !(s == 0 && a.detonates && propelled == def.TerminalWarhead))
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
