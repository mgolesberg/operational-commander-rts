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
            Transport
        }

        [Header("Presentation")]
        public bool usePrototypeVehicleViews;
        public float tracerLife = 0.8f;
        public float tracerWidth = 0.15f;
        public int tracerPoolSize = 64;
        public float heavyTracerDamage = 50f;
        public float heavyTracerScale = 3f;

        // Frontal Armor values live as prose in the tank note; these
        // mirror them until abilities carry machine-readable params.
        const int MaxUnits = 64;
        const int LogSize = 8;

        MapData map;
        UnitTracker tracker;
        FlowField flow;
        OrderBook book;
        GameObject[] views;
        YawBillboard[] billboards;
        GameObject[] cellMarkers;
        Unit[] units;
        int[] spawnSide;
        Transform[] prototypeMounts;
        bool[] spawnInf;
        List<int> spawnedIds = new List<int>();
        readonly Dictionary<WeaponDef, int> weaponIds = new Dictionary<WeaponDef, int>();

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

        internal MapData HudMap => map;
        internal Unit[] HudUnits => units;

        public OrderBook Sim
        {
            get { return book; }
        }

        void Start()
        {
            map = new MapData(mapSize, mapSize);
            if (scenario == DemoScenario.MortarRange)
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
            var cells = (mapSize + 7) / 8;
            tracker = new UnitTracker(MaxUnits, 0f, 0f, 8f, cells, cells);
            var coarse = (mapSize + 9) / 10;
            flow = new FlowField(0f, 0f, 10f, coarse, coarse);
            book = new OrderBook(MaxUnits, map, tracker, flow, seed, null, TerrainSpeedData.Load());
            views = new GameObject[MaxUnits];
            billboards = new YawBillboard[MaxUnits];
            cellMarkers = new GameObject[MaxUnits];
            units = new Unit[MaxUnits];
            if (mortarDef != null)
                Battery = new IndirectBattery(map, tracker, book, units, seed);
            spawnSide = new int[MaxUnits];
            prototypeMounts = new Transform[MaxUnits];
            spawnInf = new bool[MaxUnits];
            BuildTracers();
            SpawnForces();
            PushLog("Orders demo start -- seed " + seed);
        }

        void SpawnForces()
        {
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
            var go = usePrototypeVehicleViews && def.prototypeVehicleShape != PrototypeVehicleShape.None
                ? UnitFactory.SpawnPrototypeVehicle(def, position, name, side == playerSide, out prototypeMounts[id])
                : UnitFactory.Spawn(def, position, name);
            var unit = go.GetComponent<Unit>();
            unit.side = side;
            unit.unitId = id;
            TeamMarker.Attach(go.transform, def, side == playerSide);
            views[id] = go;
            billboards[id] = go.GetComponent<YawBillboard>();
            if (billboards[id] != null)
                billboards[id].faceCamera = false;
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
                        Battery = new IndirectBattery(map, tracker, book, units, seed);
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
                    billboards[id] = null;
                    prototypeMounts[id] = null;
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
                // The view yaws with the unit so the fixed front/back
                // plates show the side facing the camera; kneeling swaps
                // to the kneel plates instead of the old squash stand-in.
                var kneeling = book.IsKneeling(id);
                if (billboards[id] != null)
                {
                    billboards[id].subjectYaw = u.yaw;
                    billboards[id].kneeling = kneeling;
                }
                if (prototypeMounts[id] != null)
                    SyncPrototypeMount(id, view.transform, u.yaw);
                // Kneeling infantry read 1x1m: full-height kneel plate at
                // half height (width is already 1m).
                view.transform.localScale = new Vector3(1f, kneeling ? 0.5f : 1f, 1f);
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
                    tracerMaterials[slot].color =
                        DirectFireTracer.CurrentTracerColor(shot.domain);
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
        void SyncPrototypeMount(int id, Transform hull, float hullYaw)
        {
            hull.rotation = Quaternion.Euler(0f, hullYaw * Mathf.Rad2Deg, 0f);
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
            prototypeMounts[id].rotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);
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
            for (var i = 0; i < 2000; i++)
            {
                var t1 = t0 + 2f;
                var x1 = ray.origin.x + ray.direction.x * t1;
                var y1 = ray.origin.y + ray.direction.y * t1;
                var z1 = ray.origin.z + ray.direction.z * t1;
                if (x1 < 0f || z1 < 0f || x1 > map.width || z1 > map.height)
                    return false;
                if (y1 <= map.HeightAt((int)x1, (int)z1))
                {
                    var lo = t0;
                    var hi = t1;
                    for (var b = 0; b < 10; b++)
                    {
                        var mid = (lo + hi) * 0.5f;
                        var mx = ray.origin.x + ray.direction.x * mid;
                        var my = ray.origin.y + ray.direction.y * mid;
                        var mz = ray.origin.z + ray.direction.z * mid;
                        if (my <= map.HeightAt((int)mx, (int)mz))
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
