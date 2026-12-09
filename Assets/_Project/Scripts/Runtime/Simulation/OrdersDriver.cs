using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    // Demo driver for unit orders: builds the sim (tracker + order book)
    // on a repainted orders map, spawns two scripted forces, syncs views,
    // draws tracers, and shows a readout. Click units to select;
    // right-click / A/S/D/F/G issue orders through OrderInput.
    public sealed class OrdersDriver : MonoBehaviour
    {
        public UnitDef infantryDef;
        public UnitDef buggyDef;
        public UnitDef tankDef;
        public UnitDef mortarDef;
        public IndirectBattery Battery { get; private set; }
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
            Gettysburg
        }

        [Header("Presentation")]
        public float tracerLife = 0.8f;
        public float tracerWidth = 0.15f;
        public int tracerPoolSize = 64;
        public float heavyTracerDamage = 50f;
        public float heavyTracerScale = 3f;

        // Frontal Armor values live as prose in the tank note; these
        // mirror them until abilities carry machine-readable params.
        const int MaxUnits = 64;
        const int LogSize = 8;

        CompositeTerrain map;
        SimTerrainShotOcclusion authoritativeRays;

        public void BindAuthoritativeTerrain(global::Sim.Core.Simulation terrain)
        {
            if (book != null) throw new System.InvalidOperationException("Bind terrain before initializing orders.");
            authoritativeRays = new SimTerrainShotOcclusion(terrain);
        }

        public bool HasTerrainLineOfSight(Vector3 from, Vector3 to)
        {
            if (authoritativeRays != null) return authoritativeRays.HasLineOfSight(from.x, from.y, from.z, to.x, to.y, to.z);
            return Vision.HasLineOfSight(map, from.x, from.y, from.z, to.x, to.y, to.z);
        }
        UnitTracker tracker;
        FlowField flow;
        OrderBook book;
        GameObject[] views;
        GameObject[] cellMarkers;
        Unit[] units;
        int[] spawnSide;
        Transform[] prototypeMounts;
        UnitLocomotionView[] locomotionViews;
        bool[] spawnInf;
        List<int> spawnedIds = new List<int>();
        readonly Dictionary<WeaponDef, int> weaponIds = new Dictionary<WeaponDef, int>();
        readonly Dictionary<int, Color> tracerTints = new Dictionary<int, Color>();

        [HideInInspector]
        public int killedFriendInf;
        [HideInInspector]
        public int killedFriendVeh;
        [HideInInspector]
        public int killedFoeInf;
        [HideInInspector]
        public int killedFoeVeh;

        GameObject[] tracerObjects;
        Material[] tracerMaterials;
        float[] tracerAge;
        float[] tracerBaseWidth;
        int tracerNext;

        int redBuggy = -1;
        bool pingFlip;
        float clock;
        List<int> trenchIds = new List<int>();
        int trenchTank = -1;
        bool trenchEngaged;
        float trenchWaitUntil = -1f;

        string[] log = new string[LogSize];
        int logCount;

        internal ITerrainQueries HudMap => map;
        internal Unit[] HudUnits => units;

        public OrderBook Sim
        {
            get { return book; }
        }

        void Start()
        {
            // Large maps own their full-size grid; the builder paints the same
            // preset for visuals, so no array is serialized in the scene.
            if (scenario == DemoScenario.Crucible)
                mapSize = LargeMapPresets.CrucibleSize;
            else if (scenario == DemoScenario.Gettysburg)
                mapSize = LargeMapPresets.GettysburgSize;
            map = new CompositeTerrain(mapSize, mapSize);
            if (scenario == DemoScenario.Crucible)
                LargeMapPresets.PaintCrucible(map);
            else if (scenario == DemoScenario.Gettysburg)
                LargeMapPresets.PaintGettysburg(map);
            else if (scenario == DemoScenario.MortarRange)
                MapPresets.PaintMortarRange(map);
            else if (scenario == DemoScenario.OrdersDemo)
            {
                MapPresets.PaintOrders(map);
            }
            else
            {
                map.FillRect(0, 0, mapSize - 1, mapSize - 1, TerrainType.Open, 0);
                if (scenario == DemoScenario.TrenchRat)
                    map.TrenchLine(250f, 300f, 450f, 300f, true);
            }
            // Large maps use coarser tracker cells: a 64-unit probe needs no
            // 8m buckets at 10km+. Queries stay correct, just less selective.
            var trackerCell = mapSize > 2000 ? 64f : 8f;
            var cells = (int)((mapSize + trackerCell - 1f) / trackerCell);
            tracker = new UnitTracker(MaxUnits, 0f, 0f, trackerCell, cells, cells);
            var coarse = (mapSize + 9) / 10;
            flow = new FlowField(0f, 0f, 10f, coarse, coarse);
            book = new OrderBook(MaxUnits, map, tracker, flow, seed, null, TerrainSpeedData.Load(),
                authoritativeRays == null ? null : new OccludedDirectRayResolver(authoritativeRays));
            views = new GameObject[MaxUnits];
            cellMarkers = new GameObject[MaxUnits];
            units = new Unit[MaxUnits];
            if (mortarDef != null)
                Battery = new IndirectBattery(map, tracker, book, units, seed, authoritativeRays);
            spawnSide = new int[MaxUnits];
            prototypeMounts = new Transform[MaxUnits];
            locomotionViews = new UnitLocomotionView[MaxUnits];
            spawnInf = new bool[MaxUnits];
            BuildTracers();
            SpawnForces();
            PushLog("Orders demo start -- seed " + seed);
        }

        void SpawnForces()
        {
            // Large-map probe scenes are friendly-only: a small combined-arms
            // group the player can move around, no enemies, nothing scripted.
            if (scenario == DemoScenario.Crucible || scenario == DemoScenario.Gettysburg)
            {
                SpawnFriendlyProbe();
                return;
            }
            if (scenario == DemoScenario.Transport)
            {
                SpawnUnit(buggyDef, playerSide, 137f, 192f);
                var fixture = SpawnUnit(buggyDef, playerSide, 137f, 208f, interiorFixture: true);
                views[fixture].name = "Interior transport fixture";
                for (var i = 0; i < 6; i++)
                    SpawnUnit(infantryDef, playerSide, 150f + i * 2f, 200f);
                return;
            }
            if (scenario == DemoScenario.MortarRange)
            {
                var mortar = SpawnUnit(mortarDef, playerSide, 25f, 200f);
                units[mortar].selected = true;
                book.SetHoldFire(mortar);
                var enemySide = 1 - playerSide;
                foreach (var x in new[] { 95.5f, 185.5f, 325.5f })
                {
                    var infantry = SpawnUnit(infantryDef, enemySide, x, 157.5f);
                    var buggy = SpawnUnit(buggyDef, enemySide, x, 242.5f);
                    book.SetHoldFire(infantry);
                    book.SetHoldFire(buggy);
                }
                return;
            }
            if (scenario == DemoScenario.BuggyVsInfantry)
            {
                SpawnBuggyVsInfantry();
                return;
            }
            if (scenario == DemoScenario.TrenchRat)
            {
                SpawnTrenchRat();
                return;
            }
            if (scenario == DemoScenario.OrderQueue)
            {
                SpawnOrderQueue();
                return;
            }
            // Blue assault group: attack-move across the reds.
            for (var i = 0; i < 4; i++)
            {
                var id = SpawnUnit(infantryDef, 0, 80f, 170f + i * 20f);
                book.SetAttackMove(id, 330f, 200f);
            }
            // Blue flankers: priority past the fight.
            var f1 = SpawnUnit(infantryDef, 0, 80f, 120f);
            book.SetPriorityMove(f1, 330f, 120f);
            var f2 = SpawnUnit(infantryDef, 0, 80f, 280f);
            book.SetPriorityMove(f2, 330f, 280f);
            // Blue specialists.
            var tank = SpawnUnit(tankDef, 0, 120f, 200f);
            book.SetIdle(tank);
            var hider = SpawnUnit(infantryDef, 0, 120f, 160f);
            book.SetHide(hider);
            var gunner = SpawnUnit(infantryDef, 0, 120f, 240f);
            book.SetAttackGround(gunner, 320f, 200f);
            // Red holders.
            for (var i = 0; i < 4; i++)
            {
                var id = SpawnUnit(infantryDef, 1, 320f, 170f + i * 20f);
                book.SetIdle(id);
            }
            var redTank = SpawnUnit(tankDef, 1, 360f, 200f);
            book.SetIdle(redTank);
            redBuggy = SpawnUnit(buggyDef, 1, 340f, 200f);
            book.SetPriorityMove(redBuggy, 340f, 120f);
            // Blue chaser last (needs the red buggy's id).
            var chaser = SpawnUnit(buggyDef, 0, 100f, 200f);
            book.SetChase(chaser, redBuggy);
        }

        // Trench Rat test: 5 infantry start on the trench floor with an
        // enemy tank 300m north. The trench is open on the south
        // (friendly) side via a -1m ramp step; the north lip stays a
        // full wall. They wait 5s in the trench on Hide (feet on -3,
        // head below -1) so the hold is visible, then swap to Idle and
        // rise to the sit (rim-1, head out) to fire from the trench.
        // Nobody leaves: the cell markers stay over the trench.
        void SpawnTrenchRat()
        {
            var enemy = playerSide == 0 ? 1 : 0;
            trenchTank = SpawnUnit(tankDef, enemy, 350f, 600f);
            book.SetIdle(trenchTank);
            var placed = 0;
            for (var x = 340; x <= 360 && placed < 5; x += 5)
            {
                var floor = FindTrenchFloor(x);
                if (floor < 0)
                    continue;
                var id = SpawnUnit(infantryDef, playerSide, x + 0.5f, floor + 0.5f);
                trenchIds.Add(id);
                book.SetHide(id);
                placed++;
            }
        }

        int FindTrenchFloor(int x)
        {
            for (var z = 294; z <= 306; z++)
            {
                if (map.HeightAt(x, z) <= -2)
                    return z;
            }
            return -1;
        }

        void TickTrenchRat()
        {
            if (trenchEngaged || trenchTank < 0)
                return;
            TrackedUnit t;
            if (!book.IsAlive(trenchTank) || !tracker.TryGet(trenchTank, out t))
                return;
            if (trenchWaitUntil < 0f)
            {
                trenchWaitUntil = clock + 5f;
                PushLog("Trench team holding 5s in the trench before rising");
            }
            if (clock < trenchWaitUntil)
                return;
            trenchEngaged = true;
            for (var i = 0; i < trenchIds.Count; i++)
            {
                var id = trenchIds[i];
                if (book.IsAlive(id))
                    book.SetIdle(id);
            }
            PushLog("Trench team rising to the sit, weapons free");
        }

        // Order Queue verification (F-001 + F-002): a blue idle squad
        // west, one silent enemy tank east. Nothing is ordered for the
        // player and nothing shoots back: select blue, queue legs with
        // Shift+M/A/G or shift+right-click, S clears the queue, and
        // walk the attack modes (attack-move, chase, attack-ground)
        // onto the Hide tank. Camera: F1-F4 recall views, Ctrl+F1-F4
        // stores, I/J/K/L rotates right-handed, ' jumps to selection.
        // Friendly-only probe for the large maps: five infantry, a buggy, a
        // tank, and the mortar carrier when the builder assigned its def.
        // Everyone holds position on playerSide; the squad leader starts
        // selected so right-click / A / D / G move the group immediately.
        void SpawnFriendlyProbe()
        {
            var c = mapSize * 0.5f;
            var leader = -1;
            for (var i = 0; i < 5; i++)
            {
                var id = SpawnUnit(infantryDef, playerSide, c - 100f + (i - 2) * 3f, c - 100f);
                book.SetIdle(id);
                if (i == 0)
                    leader = id;
            }
            var buggy = SpawnUnit(buggyDef, playerSide, c - 90f, c - 90f);
            book.SetIdle(buggy);
            var tank = SpawnUnit(tankDef, playerSide, c - 110f, c - 90f);
            book.SetIdle(tank);
            if (mortarDef != null)
            {
                var mortar = SpawnUnit(mortarDef, playerSide, c - 100f, c - 110f);
                book.SetIdle(mortar);
            }
            if (leader >= 0 && leader < units.Length && units[leader] != null)
                units[leader].selected = true;
            PushLog("Friendly probe -- select units, right-click or A/S/D/F/G to move them");
        }

        void SpawnOrderQueue()
        {
            var enemy = playerSide == 0 ? 1 : 0;
            for (var i = 0; i < 4; i++)
                SpawnUnit(infantryDef, playerSide, 100f, 170f + i * 20f);
            SpawnUnit(buggyDef, playerSide, 100f, 140f);
            var t1 = SpawnUnit(tankDef, enemy, 300f, 200f);
            book.SetHide(t1);
            book.SetHP(t1, 1e9f); // effectively invincible target dummy
        }

        void SpawnBuggyVsInfantry()
        {
            var cx = mapSize * 0.5f;
            var buggyZ = 100f;
            var buggy = SpawnUnit(buggyDef, playerSide, cx, buggyZ);
            book.SetIdle(buggy);
            var enemy = playerSide == 0 ? 1 : 0;
            for (var i = 0; i < 40; i++)
            {
                var col = i % 5;
                var row = i / 5;
                var id = SpawnUnit(infantryDef, enemy,
                    cx + (col - 2) * 5f, buggyZ + 800f + (row - 3.5f) * 5f);
                book.SetAttackMove(id, cx, buggyZ);
            }
        }

        int SpawnUnit(UnitDef def, int side, float x, float z, bool interiorFixture = false)
        {
            var id = tracker.Add(x, z, 0f, Mathf.Max(def.lengthM, def.widthM) * 0.5f);
            var ground = map.HeightAt((int)x, (int)z);
            var position = new Vector3(x, ground, z);
            var name = def.name + "_" + id;
            var go = UnitFactory.Spawn(def, position, name, side == playerSide, out prototypeMounts[id]);
            var unit = go.GetComponent<Unit>();
            unit.side = side;
            unit.unitId = id;
            TeamMarker.Attach(go.transform, def, side == playerSide);
            views[id] = go;
            locomotionViews[id] = go.GetComponentInChildren<UnitLocomotionView>();
            units[id] = unit;
            if (scenario == DemoScenario.TrenchRat)
                cellMarkers[id] = BuildCellMarker(id);
            spawnSide[id] = side;
            spawnInf[id] = def.unitClass == "infantry";
            spawnedIds.Add(id);
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = side == playerSide ? Mathf.PI * 0.5f : -Mathf.PI * 0.5f;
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
            if (slotCount > OrderBook.MaxSlots)
                slotCount = OrderBook.MaxSlots;
            var slots = new SlotArgs[slotCount];
            for (var s = 0; s < slotCount; s++)
            {
                var w = def.weapons[s];
                var sl = new SlotArgs();
                if (w == null)
                    continue;
                if (w is PropelledWeaponDef propelled)
                {
                    var capacity = s < def.projectileAmmoCapacity.Count ? def.projectileAmmoCapacity[s] : 0;
                    if (Battery == null)
                        Battery = new IndirectBattery(map, tracker, book, units, seed, authoritativeRays);
                    Battery.Install(id, s, propelled, capacity);
                    if (Battery.At(id, s) != null)
                        a.indirectRange = Mathf.Max(a.indirectRange, propelled.maximumRangeM);
                    continue;
                }
                sl.weaponId = WeaponId(w);
                sl.damage = w.damagePerHit;
                sl.period = w.secondsPerShot;
                sl.maxRange = w.maximumRangeM;
                sl.avoidInfantry = w.avoidInfantry;
                var dw = w as DirectWeaponDef;
                if (dw != null)
                {
                    var mount = def.DirectMountAt(s, dw);
                    sl.sigma = DirectAim.SigmaFromAccuracy(dw.accuracy1m2At500M);
                    var movingPenalty = Mathf.Clamp01(mount.movingAccuracyReduction);
                    if (movingPenalty > 0f)
                    {
                        sl.movingSigmaIncrease = Mathf.Max(0f, DirectAim.SigmaFromAccuracy(
                            dw.accuracy1m2At500M * (1f - movingPenalty)) - sl.sigma);
                    }
                    sl.firingSpeedReduction = Mathf.Max(0f, mount.topSpeedReductionWhenFiringMS);
                    sl.traverseHalfRad = mount.freeTraverseDeg * 0.5f * Mathf.Deg2Rad;
                    sl.traverseRadS = mount.freeTraverseDegS * Mathf.Deg2Rad;
                    sl.mountDirRad = mount.mountDirectionDeg * Mathf.Deg2Rad;
                    if (mount.mountSpot == "front_center")
                        sl.muzzleForwardM = def.lengthM * 0.5f;
                    // The authored 0–180 convention represents unrestricted pitch.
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
                slots[s] = sl;
            }
            a.slots = slots;
            book.Spawn(id, a);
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
                tracerTints.Add(id, direct.tracerTint);
            return id;
        }

        void Update()
        {
            var dt = Time.deltaTime * simSpeed;
            clock += dt;
            book.Tick(dt, clock);
            Battery?.Tick(clock, dt);
            SyncViews();
            SpawnFiredTracers();
            PingPongRedBuggy();
            if (scenario == DemoScenario.TrenchRat)
                TickTrenchRat();
            TickTracers();
        }

        // Small flat quad marking the 1m cell a unit stands on (snapped
        // in SyncViews). TrenchRat only: verifies team movement.
        GameObject BuildCellMarker(int id)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.name = "CellMarker_" + id;
            marker.transform.SetParent(transform, false);
            Object.Destroy(marker.GetComponent<Collider>());
            marker.transform.localScale = new Vector3(0.9f, 0.06f, 0.9f);
            var mat = MarkerMaterial();
            var renderer = marker.GetComponent<MeshRenderer>();
            if (renderer != null && mat != null)
                renderer.sharedMaterial = mat;
            return marker;
        }

        static Material markerMaterial;
        static bool markerMaterialTried;

        static Material MarkerMaterial()
        {
            if (!markerMaterialTried)
            {
                markerMaterialTried = true;
                var shader = Shader.Find("Standard")
                    ?? Shader.Find("Universal Render Pipeline/Lit");
                if (shader != null)
                {
                    markerMaterial = new Material(shader);
                    markerMaterial.color = Color.yellow;
                }
            }
            return markerMaterial;
        }

        void SyncViews()
        {
            for (var i = 0; i < spawnedIds.Count; i++)
            {
                var id = spawnedIds[i];
                var view = views[id];
                if (view == null)
                    continue;
                if (!book.IsAlive(id))
                {
                    PushLog("Unit " + id + " destroyed");
                    if (spawnSide[id] == playerSide)
                    {
                        if (spawnInf[id])
                            killedFriendInf++;
                        else
                            killedFriendVeh++;
                    }
                    else if (spawnInf[id])
                        killedFoeInf++;
                    else
                        killedFoeVeh++;
                    Object.Destroy(view);
                    views[id] = null;
                    prototypeMounts[id] = null;
                    locomotionViews[id] = null;
                    units[id] = null;
                    if (cellMarkers[id] != null)
                    {
                        Object.Destroy(cellMarkers[id]);
                        cellMarkers[id] = null;
                    }
                    continue;
                }
                TrackedUnit u;
                if (!tracker.TryGet(id, out u))
                    continue;
                var inside = book.IsInside(id);
                if (inside)
                    units[id].selected = false;
                view.SetActive(!inside);
                var gy = book.BaseY(id);
                view.transform.position = new Vector3(u.x, gy, u.z);
                if (cellMarkers[id] != null)
                    cellMarkers[id].transform.position = new Vector3(
                        Mathf.Floor(u.x) + 0.5f, gy + 0.08f, Mathf.Floor(u.z) + 0.5f);
                units[id].health = book.HP(id);
                var kneeling = book.IsKneeling(id);
                view.transform.rotation = Quaternion.Euler(0f, u.yaw * Mathf.Rad2Deg, 0f);
                if (prototypeMounts[id] != null)
                    SyncPrototypeMount(id, u.yaw);
                if (locomotionViews[id] != null)
                    locomotionViews[id].SetKneeling(kneeling);
            }
        }

        void SpawnFiredTracers()
        {
            var fired = book.FiredShots;
            for (var i = 0; i < fired.Count; i++)
            {
                var shot = fired[i];
                var distance = shot.dist;
                if (distance > 1000f)
                    distance = 1000f;
                if (distance < 0.01f)
                    distance = 0.01f;
                var slot = tracerNext;
                tracerNext = (tracerNext + 1) % tracerPoolSize;
                if (tracerMaterials[slot] != null)
                {
                    tracerTints.TryGetValue(shot.weaponId, out var tint);
                    tracerMaterials[slot].color = DirectFireTracer.CurrentTracerColor(shot.domain, tint);
                }
                var rod = tracerObjects[slot];
                var from = new Vector3(shot.ox, shot.oy, shot.oz);
                var dir = new Vector3(shot.dx, shot.dy, shot.dz);
                rod.transform.position = from + dir * (distance / 2f);
                rod.transform.LookAt(from + dir * distance);
                var w = tracerWidth * (shot.damage >= heavyTracerDamage ? heavyTracerScale : 1f);
                rod.transform.localScale = new Vector3(w, w, distance);
                rod.SetActive(true);
                tracerAge[slot] = 0f;
                tracerBaseWidth[slot] = w;
            }
        }

        void PingPongRedBuggy()
        {
            if (redBuggy < 0 || !book.IsAlive(redBuggy))
                return;
            if (book.GetOrder(redBuggy) != UnitOrder.Idle)
                return;
            pingFlip = !pingFlip;
            book.SetPriorityMove(redBuggy, 340f, pingFlip ? 280f : 120f);
        }

        void TickTracers()
        {
            for (var i = 0; i < tracerPoolSize; i++)
            {
                if (tracerAge[i] > tracerLife)
                    continue;
                tracerAge[i] += Time.deltaTime;
                var f = 1f - tracerAge[i] / tracerLife;
                if (f <= 0f)
                {
                    tracerObjects[i].SetActive(false);
                    tracerAge[i] = float.MaxValue;
                    continue;
                }
                var rod = tracerObjects[i];
                var s = rod.transform.localScale;
                s.x = tracerBaseWidth[i] * f;
                s.y = tracerBaseWidth[i] * f;
                rod.transform.localScale = s;
            }
        }

        void BuildTracers()
        {
            tracerObjects = new GameObject[tracerPoolSize];
            tracerMaterials = new Material[tracerPoolSize];
            tracerAge = new float[tracerPoolSize];
            tracerBaseWidth = new float[tracerPoolSize];
            var shader = Shader.Find("Standard")
                ?? Shader.Find("Universal Render Pipeline/Lit");
            for (var i = 0; i < tracerPoolSize; i++)
            {
                var rod = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rod.name = "Tracer";
                rod.transform.SetParent(transform, false);
                if (shader != null)
                    rod.GetComponent<MeshRenderer>().sharedMaterial = new Material(shader);
                rod.SetActive(false);
                tracerObjects[i] = rod;
                tracerMaterials[i] = rod.GetComponent<MeshRenderer>().sharedMaterial;
                tracerAge[i] = float.MaxValue; // idle
            }
        }

        // Ray-march against the heightfield: exact clicks on hills with no
        // terrain colliders (an RTS staple). Returns false past the map.
        void SyncPrototypeMount(int id, float hullYaw)
        {
            var yaw = book.VisualMountYaw(id, 0, hullYaw);
            if (units[id].def.prototypeVehicleShape == PrototypeVehicleShape.MortarCarrier && Battery != null)
            {
                var order = book.GetOrderState(id);
                var slot = Battery.At(id, 0);
                if (slot != null && (order.order == UnitOrder.AttackGround || order.order == UnitOrder.Chase))
                {
                    var point = new Vector3(order.attackX, 0f, order.attackZ);
                    var target = order.order == UnitOrder.Chase ? order.targetId : -1;
                    if (Battery.Forecast(id, slot, point, target, out var origin, out var aim, out _))
                    {
                        var delta = aim - origin;
                        if (delta.x != 0f || delta.z != 0f)
                            yaw = Mathf.Atan2(delta.x, delta.z);
                    }
                }
            }
            Transform mount = prototypeMounts[id];
            mount.rotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);
            if (units[id].def.prototypeVehicleShape == PrototypeVehicleShape.Tank && mount.childCount != 0)
                mount.GetChild(0).localRotation = Quaternion.Euler(-book.VisualMountPitch(id, 0) * Mathf.Rad2Deg, 0f, 0f);
        }

        public bool GroundPoint(Camera cam, Vector3 screen, out Vector3 point)
        {
            point = new Vector3();
            if (cam == null || map == null)
                return false;
            var ray = cam.ScreenPointToRay(screen);
            if (ray.direction.y >= -1e-6f)
                return false;
            var t0 = 0f;
            // 2m steps must span the camera-to-ground distance: 2000 covers
            // the 400m scenes, full-map diagonals cover the 10/20km maps.
            // Samples outside the map rect are skipped, not fatal: zoomed-out
            // cameras sit outside the rect, so their rays only enter the map
            // after travelling. The loop still fails when the ray never
            // touches terrain inside the rect.
            var steps = System.Math.Max(2000, map.Width + map.Height);
            for (var i = 0; i < steps; i++)
            {
                var t1 = t0 + 2f;
                var x1 = ray.origin.x + ray.direction.x * t1;
                var y1 = ray.origin.y + ray.direction.y * t1;
                var z1 = ray.origin.z + ray.direction.z * t1;
                if (x1 >= 0f && z1 >= 0f && x1 <= map.Width && z1 <= map.Height
                    && y1 <= map.HeightAt((int)x1, (int)z1))
                {
                    var lo = t0;
                    var hi = t1;
                    for (var b = 0; b < 10; b++)
                    {
                        var mid = (lo + hi) * 0.5f;
                        var mx = ray.origin.x + ray.direction.x * mid;
                        var my = ray.origin.y + ray.direction.y * mid;
                        var mz = ray.origin.z + ray.direction.z * mid;
                        // Outside the rect there is no terrain, so the ray is
                        // still above ground: keep marching toward the hit.
                        if (mx < 0f || mz < 0f || mx > map.Width || mz > map.Height)
                            lo = mid;
                        else if (my <= map.HeightAt((int)mx, (int)mz))
                            hi = mid;
                        else
                            lo = mid;
                    }
                    point = ray.origin + ray.direction * hi;
                    return true;
                }
                t0 = t1;
            }
            return false;
        }

        void PushLog(string line)
        {
            log[logCount % LogSize] = line;
            logCount++;
            Debug.Log("OCP " + line);
        }

        void OnDestroy()
        {
            Battery?.Dispose();
        }

        void OnGUI()
        {
            GUI.contentColor = Color.black;
            var y = 10f;
            var title = "Orders demo";
            if (scenario == DemoScenario.MortarRange)
            {
                var mount = Battery?.At(0, 0);
                var ammo = mount == null ? "" : " | " + mount.ammo.Rounds + "/" + mount.ammo.Capacity + " rounds";
                title = "Mortar range | Open, trench, revetment" + ammo;
            }
            else if (scenario == DemoScenario.BuggyVsInfantry)
                title = "Buggy vs infantry";
            else if (scenario == DemoScenario.TrenchRat)
                title = "Trench rat";
            else if (scenario == DemoScenario.Crucible)
                title = "The Crucible (10km bowl, friendlies only)";
            else if (scenario == DemoScenario.Gettysburg)
                title = "Gettysburg 1863 terrain (10km, friendlies only)";
            GUI.Label(new Rect(10f, y, 800f, 20f),
                title + " -- t=" + clock.ToString("F1") + "s (A/D/G + click, S stop, F hold fire, RMB smart)");
            y += 22f;
            var pending = OrderInput.PendingLabel();
            if (pending.Length > 0)
            {
                GUI.Label(new Rect(10f, y, 800f, 20f), pending);
                y += 22f;
            }
            var blue = 0;
            var red = 0;
            for (var i = 0; i < spawnedIds.Count; i++)
            {
                var id = spawnedIds[i];
                if (!book.IsAlive(id))
                    continue;
                if (units[id] != null && units[id].side == playerSide)
                    blue++;
                else
                    red++;
            }
            GUI.Label(new Rect(10f, y, 800f, 20f),
                "Alive -- blue " + blue + ", red " + red);
            y += 30f;
            var first = logCount > LogSize ? logCount - LogSize : 0;
            for (var i = first; i < logCount; i++)
            {
                GUI.Label(new Rect(10f, y, 1200f, 20f), log[i % LogSize]);
                y += 20f;
            }
        }
    }
}
