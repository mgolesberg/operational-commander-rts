using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OCP.Editor
{
    // Generates the rudimentary battlefield test scene: ground plane, two
    // lines of 5 infantry (1m gaps, lines 20m apart), orbit camera, key light.
    // Works in Built-in and URP projects (transparent shader auto-detected).
    public static class TestSceneBuilder
    {
        const string VehicleTexturePath = "Assets/_Project/Art/Textures/Dark_grey_stainless_steel_heavily_scratched_worn_indented_top_edge_metal_surface_texture.jpg";

        const string ScenePath = "Assets/_Project/Scenes/Test_MarineLines.unity";
        const string InfantryAssetName = "Futuristic_Grayscale_Mech_Infantry_Transparent";
        const string BuggyPortraitName = "300px-Halo_Reach_Warthog";
        const string TankPortraitName = "Futuristic_Tank_Hull_and_Turret_Showcase";

        const int LineCount = 5;
        const float InfantrySpacing = 2f; // 1m-wide infantry with 1m gaps
        const float LineDistance = 20f;

        [MenuItem("OCP/Build Infantry Test Scene")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(4f, 1f, 4f); // 40m x 40m
            ground.transform.position = new Vector3(0f, 0f, LineDistance / 2f);
            ApplyDirtToGroundPlane(ground);

            var infantryTexture = FindTexture(InfantryAssetName);
            if (infantryTexture == null)
                Debug.LogWarning("OCP: infantry texture not found: " + InfantryAssetName);
            var infantryMaterial = MakeTransparent(infantryTexture);
            for (var line = 0; line < 2; line++)
            {
                for (var i = 0; i < LineCount; i++)
                {
                    var x = (i - (LineCount - 1) / 2f) * InfantrySpacing;
                    SpawnInfantry(infantryMaterial, new Vector3(x, 1f, line * LineDistance),
                        "Infantry_L" + line + "_" + i);
                }
            }

            var midpoint = new Vector3(0f, 1f, LineDistance / 2f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.pitch = 30f;
            rts.distance = 18f;
            rts.minDistance = 2f;
            rts.maxDistance = 200f;
            rts.minX = -60f;
            rts.maxX = 60f;
            rts.minZ = -60f;
            rts.maxZ = 60f;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("OCP: saved " + ScenePath);
        }

        static GameObject SpawnInfantry(Material material, Vector3 position, string name)
        {
            var infantry = GameObject.CreatePrimitive(PrimitiveType.Quad);
            infantry.name = name;
            infantry.transform.position = position; // 1m x 2m, feet on ground
            infantry.GetComponent<MeshRenderer>().sharedMaterial = material;
            // Back-to-back quad: stock transparent shaders are single-sided,
            // so this keeps the icon visible from any angle, first frame on.
            var infantryBack = GameObject.CreatePrimitive(PrimitiveType.Quad);
            infantryBack.name = name + "Back";
            infantryBack.transform.SetParent(infantry.transform, false);
            infantryBack.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            infantryBack.GetComponent<MeshRenderer>().sharedMaterial = material;
            // One collider (the front quad's) is enough from every angle;
            // the spare would only swallow hover/click events meant for Unit.
            Object.DestroyImmediate(infantryBack.GetComponent<Collider>());
            infantry.AddComponent<YawBillboard>();
            infantry.AddComponent<Unit>();
            return infantry;
        }

        [MenuItem("OCP/Build Firing Range Scene")]
        public static void BuildFiringRange()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_FiringRange.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(10f, 1f, 54f); // 100m x 540m
            ground.transform.position = new Vector3(30f, 0f, 250f);
            ApplyDirtToGroundPlane(ground);

            var weapon = EnsurePulseRifle();
            var infantryTexture = FindTexture(InfantryAssetName);
            if (infantryTexture == null)
                Debug.LogWarning("OCP: infantry texture not found: " + InfantryAssetName);
            var infantryMaterial = MakeTransparent(infantryTexture);

            var shooter300 = SpawnInfantry(infantryMaterial, new Vector3(0f, 1f, 0f), "Shooter300");
            var shooter100 = SpawnInfantry(infantryMaterial, new Vector3(20f, 1f, 0f), "Shooter100");
            var shooter500 = SpawnInfantry(infantryMaterial, new Vector3(40f, 1f, 0f), "Shooter500");
            var shooter50 = SpawnInfantry(infantryMaterial, new Vector3(60f, 1f, 0f), "Shooter50");
            var target300 = SpawnInfantry(infantryMaterial, new Vector3(0f, 1f, 300f), "Target300");
            var target100 = SpawnInfantry(infantryMaterial, new Vector3(20f, 1f, 100f), "Target100");
            var target500 = SpawnInfantry(infantryMaterial, new Vector3(40f, 1f, 500f), "Target500");
            var target50 = SpawnInfantry(infantryMaterial, new Vector3(60f, 1f, 50f), "Target50");

            var driverObject = new GameObject("FiringRange");
            var driver = driverObject.AddComponent<FiringRangeDriver>();
            driver.weapon = weapon;
            driver.shooters = new Transform[]
                { shooter300.transform, shooter100.transform, shooter500.transform, shooter50.transform };
            driver.targets = new Transform[]
                { target300.transform, target100.transform, target500.transform, target50.transform };
            driver.seed = 1234;

            var commandObject = new GameObject("CommandWindow");
            var command = commandObject.AddComponent<CommandWindow>();
            command.weapons = new DirectWeaponDef[]
                { weapon, EnsureBrowningPulsar(), EnsureTankCannon(),
                  EnsureAsteroidBelt(), EnsureMediumCannon() };
            var placeholder = EnsurePlaceholderPortrait();
            command.portraits = new Texture2D[]
                { infantryTexture, FindTexture(BuggyPortraitName), FindTexture(TankPortraitName),
                  placeholder, placeholder };

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var midpoint = new Vector3(30f, 0f, 250f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            // Behind the targets, looking back toward the shooters.
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.yaw = 180f;
            rts.pitch = 15f;
            rts.distance = 380f;
            rts.maxDistance = 1500f;
            rts.minX = -100f;
            rts.maxX = 170f;
            rts.minZ = -100f;
            rts.maxZ = 700f;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        [MenuItem("OCP/Build Map Test Scene")]
        public static void BuildMapTestScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_Map.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var map = new MapData(200, 200);
            MapPresets.PaintDemo(map);
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var cz = 0; cz < 2; cz++)
            {
                for (var cx = 0; cx < 2; cx++)
                {
                    var chunk = new GameObject("Chunk_" + cx + "_" + cz);
                    chunk.AddComponent<MeshFilter>().sharedMesh =
                        MapView.BuildChunk(map, cx, cz, chunkCells);
                    chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }
            }

            var infantryTexture = FindTexture(InfantryAssetName);
            if (infantryTexture == null)
                Debug.LogWarning("OCP: infantry texture not found: " + InfantryAssetName);
            var infantryMaterial = MakeTransparent(infantryTexture);
            var scattered = new System.Collections.Generic.List<Transform>();
            var rng = new XorShift(99);
            for (var i = 0; i < 40; i++)
            {
                for (var tries = 0; tries < 20; tries++)
                {
                    var sx = 5f + rng.NextUnit() * 190f;
                    var sz = 5f + rng.NextUnit() * 190f;
                    if (!map.IsPassable((int)sx, (int)sz))
                        continue;
                    var infantry = SpawnInfantry(infantryMaterial,
                        new Vector3(sx, map.HeightAt((int)sx, (int)sz) + 1f, sz), "Scout_" + i);
                    scattered.Add(infantry.transform);
                    break;
                }
            }

            var driverObject = new GameObject("MapTest");
            var driver = driverObject.AddComponent<MapTestDriver>();
            driver.units = scattered.ToArray();
            driver.speedTestDef = EnsurePulsarBuggy();
            driver.speedTestViews = new Transform[2];
            for (var lane = 0; lane < driver.speedTestViews.Length; lane++)
            {
                var name = lane == 0 ? "Road Buggy" : "Rough Buggy";
                driver.speedTestViews[lane] = UnitFactory.Spawn(driver.speedTestDef,
                    new Vector3(MapPresets.SpeedLaneStartX, 0f, MapPresets.SpeedLaneZ(lane)), name).transform;
            }

            var midpoint = new Vector3(100f, 0f, 100f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.pitch = 37f;
            rts.distance = 150f;
            rts.maxDistance = 1200f;
            rts.minX = -20f;
            rts.maxX = 220f;
            rts.minZ = -20f;
            rts.maxZ = 220f;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        [MenuItem("OCP/Build Terrain Speed Test Scene")]
        public static void BuildTerrainSpeedTestScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_TerrainSpeed.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var map = TerrainSpeedTestDriver.CreateMap();
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var z = 0; z < map.height / chunkCells; z++)
            {
                for (var x = 0; x < map.width / chunkCells; x++)
                {
                    var chunk = new GameObject($"Terrain_{x}_{z}");
                    chunk.AddComponent<MeshFilter>().sharedMesh = MapView.BuildChunk(map, x, z, chunkCells);
                    chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }
            }

            var stripeMaterial = MakeOpaque(new Color(0.92f, 0.92f, 0.86f));
            AddLine("Start line", TerrainSpeedTestDriver.StartX);
            AddLine("Finish line", TerrainSpeedTestDriver.FinishX);

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var camera = cameraObject.AddComponent<RtsCamera>();
            camera.focus = new Vector3((TerrainSpeedTestDriver.StartX + TerrainSpeedTestDriver.FinishX) * 0.5f, 0f, map.height * 0.5f);
            camera.pitch = 57f;
            camera.distance = 900f;
            camera.maxDistance = 1600f;
            camera.minX = 0f;
            camera.maxX = map.width;
            camera.minZ = 0f;
            camera.maxZ = map.height;

            var lightObject = new GameObject("Key Light");
            lightObject.AddComponent<Light>().type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var driver = new GameObject("Terrain speed test").AddComponent<TerrainSpeedTestDriver>();
            driver.units = new[]
            {
                LoadUnit("Infantry"),
                LoadUnit("PulsarBuggy"),
                LoadUnit("IronCurtainTank"),
                LoadUnit("SelfPropelledMediumMortar")
            };
            driver.courseCamera = camera;
            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);

            static UnitDef LoadUnit(string name)
            {
                var path = $"Assets/_Project/Data/Units/{name}.asset";
                var def = AssetDatabase.LoadAssetAtPath<UnitDef>(path);
                if (def == null)
                    throw new FileNotFoundException("Missing terrain speed test unit definition", path);
                return def;
            }

            void AddLine(string name, float x)
            {
                var line = GameObject.CreatePrimitive(PrimitiveType.Cube);
                line.name = name;
                Object.DestroyImmediate(line.GetComponent<Collider>());
                line.transform.position = new Vector3(x, 0.025f, map.height * 0.5f);
                line.transform.localScale = new Vector3(0.55f, 0.05f, map.height - 16f);
                line.GetComponent<MeshRenderer>().sharedMaterial = stripeMaterial;
            }
        }


        const string DirtAlbedo = "dirt_diff_1k.jpg";
        const float TerrainTileMeters = 4f;

        static Material[] MakeTerrainMaterials()
        {
            var materials = new Material[MapView.SubmeshCount];
            materials[0] = MakeTerrainMaterial(DirtAlbedo);
            materials[1] = MakeTerrainMaterial("tarred_gravel_diff_1k.jpg");
            materials[2] = MakeOpaque(MapView.SubmeshColor(2));
            materials[3] = MakeTerrainMaterial("rock_ground_diff_1k.jpg");
            materials[4] = MakeTerrainMaterial("Ground003_1K-PNG_Color.png");
            materials[5] = MakeTerrainMaterial("Ground037_1K-PNG_Color.png");
            materials[6] = MakeOpaque(MapView.SubmeshColor(6));
            materials[MapView.RoughLightVegetation] = MakeTerrainMaterial("Ground003_Rough_Gray.png");
            materials[MapView.RoughThickVegetation] = MakeTerrainMaterial("Ground037_Rough_Gray.png");
            return materials;
        }

        static Material MakeTerrainMaterial(string filename)
        {
            const string folder = "Assets/_Project/Art/Textures/Terrain/";
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + filename);
            if (texture == null)
                throw new FileNotFoundException("Missing terrain albedo", folder + filename);

            var material = new Material(Shader.Find("Standard"))
            {
                name = Path.GetFileNameWithoutExtension(filename),
                mainTexture = texture,
                mainTextureScale = Vector2.one / TerrainTileMeters
            };
            material.SetFloat("_Glossiness", 0f);
            return material;
        }

        static void ApplyDirtToGroundPlane(GameObject ground)
        {
            var material = MakeTerrainMaterial(DirtAlbedo);
            var size = ground.GetComponent<MeshFilter>().sharedMesh.bounds.size;
            material.mainTextureScale = new Vector2(
                size.x * ground.transform.localScale.x,
                size.z * ground.transform.localScale.z) / TerrainTileMeters;
            ground.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        [MenuItem("OCP/Build Command Card Scene")]
        public static void BuildCommandCardScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_CommandCard.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(2f, 1f, 2f); // 20m x 20m
            ApplyDirtToGroundPlane(ground);

            var weapon = EnsurePulseRifle();
            var infantryTexture = FindTexture(InfantryAssetName);
            if (infantryTexture == null)
                Debug.LogWarning("OCP: infantry texture not found: " + InfantryAssetName);
            var infantryMaterial = MakeTransparent(infantryTexture);
            SpawnInfantry(infantryMaterial, new Vector3(0f, 1f, 0f), "Infantry");

            // Blockout rigs: cylinder infantry (1m x 2m) and box buggy
            // (6m x 3m x 3m per the note), both gently bobbing.
            var cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cylinder.name = "InfantryRig";
            cylinder.transform.position = new Vector3(-3f, 1f, 0f);
            cylinder.GetComponent<MeshRenderer>().sharedMaterial =
                MakeOpaque(new Color(0.7f, 0.65f, 0.55f));
            var infantryBob = cylinder.AddComponent<SimpleBob>();
            infantryBob.amplitude = 0.03f;
            infantryBob.speed = 3f;
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "BuggyRig";
            box.transform.localScale = new Vector3(6f, 3f, 3f);
            box.transform.position = new Vector3(6f, 1.5f, 0f);
            box.GetComponent<MeshRenderer>().sharedMaterial =
                MakeOpaque(new Color(0.3f, 0.35f, 0.3f));
            var buggyBob = box.AddComponent<SimpleBob>();
            buggyBob.amplitude = 0.05f;
            buggyBob.speed = 6f;

            var commandObject = new GameObject("CommandWindow");
            var command = commandObject.AddComponent<CommandWindow>();
            command.weapons = new DirectWeaponDef[]
                { weapon, EnsureBrowningPulsar(), EnsureTankCannon(),
                  EnsureAsteroidBelt(), EnsureMediumCannon() };
            var placeholder = EnsurePlaceholderPortrait();
            command.portraits = new Texture2D[]
                { infantryTexture, FindTexture(BuggyPortraitName), FindTexture(TankPortraitName),
                  placeholder, placeholder };

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var focus = new Vector3(0f, 1f, 0f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = focus;
            rts.pitch = 20f;
            rts.distance = 6f;
            rts.minDistance = 1f;
            rts.maxDistance = 60f;
            rts.minX = -30f;
            rts.maxX = 30f;
            rts.minZ = -30f;
            rts.maxZ = 30f;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        [MenuItem("OCP/Build Vehicle Scene")]
        public static void BuildVehicleScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_Vehicles.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(6f, 1f, 4f); // 60m x 40m
            ApplyDirtToGroundPlane(ground);

            var buggy = EnsurePulsarBuggy();
            var tank = EnsureIronCurtainTank();
            UnitFactory.Spawn(buggy, new Vector3(-8f, 0f, 0f), "PulsarBuggy");
            UnitFactory.Spawn(tank, new Vector3(8f, 0f, 0f), "IronCurtain");

            var midpoint = new Vector3(0f, 0f, 0f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.pitch = 35f;
            rts.distance = 25f;
            rts.minDistance = 2f;
            rts.maxDistance = 150f;
            rts.minX = -40f;
            rts.maxX = 40f;
            rts.minZ = -40f;
            rts.maxZ = 40f;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        [MenuItem("OCP/Build Unit Presentation Scene")]
        public static void BuildUnitPresentationScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_UnitPresentation.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(12f, 1f, 12f);
            ApplyDirtToGroundPlane(ground);

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.distance = 48f;
            rts.pitch = 42f;
            rts.minDistance = 5f;
            rts.maxDistance = 180f;
            rts.minX = rts.minZ = -55f;
            rts.maxX = rts.maxZ = 55f;
            rts.edgePan = false;

            var lighting = new GameObject("Key Light");
            lighting.AddComponent<Light>().type = LightType.Directional;
            lighting.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var fixture = new GameObject("Unit Presentation").AddComponent<UnitPresentationComparison>();
            fixture.infantry = EnsureInfantry();
            fixture.vehicle = EnsurePulsarBuggy();
            fixture.tank = EnsureIronCurtainTank();
            fixture.mortar = EnsureMediumMortarCarrier();
            fixture.rtsCamera = rts;
            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        [MenuItem("OCP/Build Orders Scene")]
        public static void BuildOrdersScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_Orders.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var map = new MapData(400, 400);
            MapPresets.PaintOrders(map);
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var cz = 0; cz < 4; cz++)
            {
                for (var cx = 0; cx < 4; cx++)
                {
                    var chunk = new GameObject("Chunk_" + cx + "_" + cz);
                    chunk.AddComponent<MeshFilter>().sharedMesh =
                        MapView.BuildChunk(map, cx, cz, chunkCells);
                    chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }
            }
            // No MeshColliders: OrderInput ray-marches MapData instead.

            var driverObject = new GameObject("OrdersDriver");
            var driver = driverObject.AddComponent<OrdersDriver>();
            driver.usePrototypeVehicleViews = true;
            driver.infantryDef = EnsureInfantry();
            driver.buggyDef = EnsurePulsarBuggy();
            driver.tankDef = EnsureIronCurtainTank();

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var killObject = new GameObject("KillTracker");
            killObject.AddComponent<KillTracker>().driver = driver;

            var midpoint = new Vector3(200f, 0f, 200f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.pitch = 50f;
            rts.distance = 250f;
            rts.minDistance = 5f;
            rts.maxDistance = 1000f;
            rts.minX = -20f;
            rts.maxX = 420f;
            rts.minZ = -20f;
            rts.maxZ = 420f;
            var input = cameraObject.AddComponent<OrderInput>();
            input.driver = driver;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        [MenuItem("OCP/Build Controls Scene")]
        public static void BuildControlsScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_Controls.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var map = new MapData(400, 400);
            MapPresets.PaintOrders(map);
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var cz = 0; cz < 4; cz++)
            {
                for (var cx = 0; cx < 4; cx++)
                {
                    var chunk = new GameObject("Chunk_" + cx + "_" + cz);
                    chunk.AddComponent<MeshFilter>().sharedMesh =
                        MapView.BuildChunk(map, cx, cz, chunkCells);
                    chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }
            }
            // No MeshColliders: OrderInput ray-marches MapData instead.

            var driverObject = new GameObject("OrdersDriver");
            var driver = driverObject.AddComponent<OrdersDriver>();
            driver.infantryDef = EnsureInfantry();
            driver.buggyDef = EnsurePulsarBuggy();
            driver.tankDef = EnsureIronCurtainTank();

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var helpObject = new GameObject("ControlsHelp");
            helpObject.AddComponent<ControlsHelp>();

            var killObject = new GameObject("KillTracker");
            killObject.AddComponent<KillTracker>().driver = driver;

            var midpoint = new Vector3(200f, 0f, 200f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.pitch = 50f;
            rts.distance = 250f;
            rts.minDistance = 5f;
            rts.maxDistance = 1000f;
            rts.minX = -20f;
            rts.maxX = 420f;
            rts.minZ = -20f;
            rts.maxZ = 420f;
            var input = cameraObject.AddComponent<OrderInput>();
            input.driver = driver;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        [MenuItem("OCP/Build Order Queue Scene")]
        public static void BuildOrderQueueScene()
        {
            BuildOrderScene(false);
        }

        [MenuItem("OCP/Build Mortar Range Scene")]
        public static void BuildMortarRangeScene()
        {
            SyncPropelledDelivery();
            BuildOrderScene(true);
        }

        [MenuItem("OCP/Build Transport Scene")]
        public static void BuildTransportScene()
        {
            BuildOrderScene(false, true);
        }

        static void BuildOrderScene(bool mortar, bool transport = false)
        {
            var scenePath = transport ? "Assets/_Project/Scenes/Test_Transport.unity"
                : mortar ? "Assets/_Project/Scenes/Test_MortarRange.unity"
                : "Assets/_Project/Scenes/Test_OrderQueue.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var map = new MapData(400, 400);
            if (mortar)
                MapPresets.PaintMortarRange(map);
            else if (transport)
                map.FillRect(0, 0, 399, 399, TerrainType.Open, 0);
            else
                MapPresets.PaintOrders(map);
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var cz = 0; cz < 4; cz++)
            {
                for (var cx = 0; cx < 4; cx++)
                {
                    var chunk = new GameObject("Chunk_" + cx + "_" + cz);
                    chunk.AddComponent<MeshFilter>().sharedMesh =
                        MapView.BuildChunk(map, cx, cz, chunkCells);
                    chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }
            }
            // No MeshColliders: OrderInput ray-marches MapData instead.

            var driverObject = new GameObject("OrdersDriver");
            var driver = driverObject.AddComponent<OrdersDriver>();
            driver.scenario = transport ? OrdersDriver.DemoScenario.Transport
                : mortar ? OrdersDriver.DemoScenario.MortarRange : OrdersDriver.DemoScenario.OrderQueue;
            driver.usePrototypeVehicleViews = mortar || transport;
            if (mortar)
                driver.mortarDef = EnsureMediumMortarCarrier();
            driver.infantryDef = EnsureInfantry();
            driver.buggyDef = EnsurePulsarBuggy();
            driver.tankDef = EnsureIronCurtainTank();

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var helpObject = new GameObject("ControlsHelp");
            helpObject.AddComponent<ControlsHelp>();

            var killObject = new GameObject("KillTracker");
            killObject.AddComponent<KillTracker>().driver = driver;

            var midpoint = new Vector3(transport ? 145f : 150f, 0f, 200f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.pitch = 50f;
            rts.distance = transport ? 55f : 250f;
            rts.minDistance = 5f;
            rts.maxDistance = 1000f;
            rts.minX = -20f;
            rts.maxX = 420f;
            rts.minZ = -20f;
            rts.maxZ = 420f;
            var input = cameraObject.AddComponent<OrderInput>();
            input.driver = driver;

            var waypoints = cameraObject.AddComponent<WaypointView>();
            waypoints.driver = driver;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            if (mortar)
                AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
            Debug.Log("OCP: verify F-001 (box-select blue west, Shift+M/A/G legs run in order, S clears;"
                + " walk attack-move/chase/attack-ground onto the Hide tank;"
                + " legs green/blue/red, red X marks attack-ground)"
                + " and F-002 (F1-F4 recall, Ctrl+F1-F4 store, I/J/K/L rotate, ' jumps to selection)");
        }

        [MenuItem("OCP/Build Buggy Vs Infantry Scene")]
        public static void BuildBuggyVsInfantryScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_BuggyVsInfantry.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Flat 1000m field: one plane suffices, the sim map is flat too.
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(100f, 1f, 100f);
            ground.transform.position = new Vector3(500f, 0f, 500f);
            ApplyDirtToGroundPlane(ground);

            var driverObject = new GameObject("OrdersDriver");
            var driver = driverObject.AddComponent<OrdersDriver>();
            driver.scenario = OrdersDriver.DemoScenario.BuggyVsInfantry;
            driver.usePrototypeVehicleViews = true;
            driver.mapSize = 1000;
            driver.simSpeed = 2f;
            driver.infantryDef = EnsureInfantry();
            driver.buggyDef = EnsurePulsarBuggy();
            driver.tankDef = EnsureIronCurtainTank();

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var killObject = new GameObject("KillTracker");
            killObject.AddComponent<KillTracker>().driver = driver;

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = new Vector3(500f, 0f, 100f);
            rts.pitch = 50f;
            rts.distance = 300f;
            rts.minDistance = 5f;
            rts.maxDistance = 2500f;
            rts.minX = -50f;
            rts.maxX = 1050f;
            rts.minZ = -50f;
            rts.maxZ = 1050f;
            var input = cameraObject.AddComponent<OrderInput>();
            input.driver = driver;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        [MenuItem("OCP/Build Trench Rat Scene")]
        public static void BuildTrenchRatScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_TrenchRat.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var map = new MapData(700, 700);
            map.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            map.TrenchLine(250f, 300f, 450f, 300f, true);
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var cz = 0; cz < 7; cz++)
            {
                for (var cx = 0; cx < 7; cx++)
                {
                    var chunk = new GameObject("Chunk_" + cx + "_" + cz);
                    chunk.AddComponent<MeshFilter>().sharedMesh =
                        MapView.BuildChunk(map, cx, cz, chunkCells);
                    chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }
            }

            var driverObject = new GameObject("OrdersDriver");
            var driver = driverObject.AddComponent<OrdersDriver>();
            driver.scenario = OrdersDriver.DemoScenario.TrenchRat;
            driver.mapSize = 700;
            driver.infantryDef = EnsureInfantry();
            driver.buggyDef = EnsurePulsarBuggy();
            driver.tankDef = EnsureIronCurtainTank();

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var killObject = new GameObject("KillTracker");
            killObject.AddComponent<KillTracker>().driver = driver;

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = new Vector3(350f, 0f, 300f);
            rts.pitch = 55f;
            rts.distance = 120f;
            rts.minDistance = 5f;
            rts.maxDistance = 1500f;
            rts.minX = -50f;
            rts.maxX = 750f;
            rts.minZ = -50f;
            rts.maxZ = 750f;
            var input = cameraObject.AddComponent<OrderInput>();
            input.driver = driver;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        // Notes are the source of truth: finds or creates the asset, then
        // syncs every field from the note. Inspector tweaks get overwritten
        // on rebuild — tune stats in the note instead.
        static DirectWeaponDef FindOrCreateWeapon(string assetName, string path)
        {
            var guids = AssetDatabase.FindAssets(assetName);
            foreach (var guid in guids)
            {
                var existing = AssetDatabase.LoadAssetAtPath<DirectWeaponDef>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (existing != null)
                    return existing;
            }
            var created = ScriptableObject.CreateInstance<DirectWeaponDef>();
            AssetDatabase.CreateAsset(created, path);
            AssetDatabase.Refresh();
            return created;
        }

        [MenuItem("OCP/Build Explosives Scene")]
        public static void BuildExplosivesScene()
        {
            BuildExplosivesScene(false);
        }

        [MenuItem("OCP/Build Explosion Cover Scene")]
        public static void BuildExplosionCoverScene()
        {
            BuildExplosivesScene(true);
        }

        static void BuildExplosivesScene(bool compareCover)
        {
            var scenePath = compareCover ? "Assets/_Project/Scenes/Test_ExplosionCover.unity"
                : "Assets/_Project/Scenes/Test_Explosives.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var map = compareCover ? MapPresets.CreateExplosiveCoverDemo() : MapPresets.CreateExplosivesDemo();
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var cz = 0; cz < 4; cz++)
            {
                for (var cx = 0; cx < 4; cx++)
                {
                    var chunk = new GameObject("Chunk_" + cx + "_" + cz);
                    chunk.AddComponent<MeshFilter>().sharedMesh =
                        MapView.BuildChunk(map, cx, cz, chunkCells);
                    chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }
            }

            var infantryDef = EnsureInfantry();
            var buggyDef = EnsurePulsarBuggy();
            var tankDef = EnsureIronCurtainTank();

            var driverObject = new GameObject("ExplosivesDemo");
            var driver = driverObject.AddComponent<ExplosivesDemoDriver>();
            driver.seed = 1234;
            driver.compareCover = compareCover;

            if (compareCover)
                AddCoverComparisons(driver, infantryDef, tankDef);
            else
                AddExplosivesLanes(map, driver, infantryDef, buggyDef, tankDef);

            AddExplosivesSceneView(compareCover);
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        static void AddExplosivesLanes(MapData map, ExplosivesDemoDriver driver,
            UnitDef infantryDef, UnitDef buggyDef, UnitDef tankDef)
        {
            // Lane A: infantry squad in the open, 155mm ground burst.
            AddInfantryLane(map, driver, infantryDef, 60.5f, 44.5f,
                Ensure155mmGround(), 2f);
            // Lane B: infantry squad in a trench, high-arc mortar ground burst.
            AddInfantryLane(map, driver, infantryDef, 140.5f, 124.5f,
                Ensure81mmGround(), 8f);
            // Lane C: infantry in a trench, with the airburst above the opening.
            AddInfantryLane(map, driver, infantryDef, 220.5f, 220.5f,
                Ensure155mmAir(), 14f);
            // Lane D: scripted team spotting on a moving vehicle.
            var trackedIndex = driver.targets.Count + 1;
            var rocket = Ensure227mmGround();
            AddVehicleLane(map, driver, buggyDef, 300f, 3, rocket, 20f);
            var tracked = driver.targets[trackedIndex];
            tracked.invulnerable = true; // Keep the correction demonstration repeatable.
            tracked.groundVelocity = new Vector2(1.5f, 0f);
            var first = driver.shots[driver.shots.Count - 1];
            first.trackingTarget = tracked.unit;
            AddDemoShot(driver, rocket, first.firingPoint, first.burstPoint, 24f, "Lane D volley", tracked.unit, 1);
            AddDemoShot(driver, rocket, first.firingPoint, first.burstPoint, 24.15f, "Lane D volley", tracked.unit, 1);
            AddDemoShot(driver, rocket, first.firingPoint, first.burstPoint, 29f, "Lane D follow-up", tracked.unit);
            // Lane E: tank side-on behind a low wall, Mk82 ground burst.
            AddVehicleLane(map, driver, tankDef, 360f, 1,
                EnsureMk82Ground(), 26f);
        }

        static void AddExplosivesSceneView(bool compareCover)
        {
            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = new Vector3(compareCover ? 222f : 200f, 0f, 200f);
            rts.pitch = 50f;
            rts.distance = 300f;
            rts.minDistance = 5f;
            rts.maxDistance = 1000f;
            rts.minX = -20f;
            rts.maxX = 420f;
            rts.minZ = -20f;
            rts.maxZ = 420f;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        }

        static void AddCoverComparisons(ExplosivesDemoDriver driver, UnitDef infantry, UnitDef tank)
        {
            var weapon = Ensure155mmGround();
            AddCoverComparison(driver, infantry, weapon, -3f, "Infantry at trench bottom");
            AddCoverComparison(driver, infantry, weapon, 0f, "Infantry above trench");
            AddCoverComparison(driver, infantry, weapon, -infantry.heightM - 0.05f, "Infantry head just below lip");
            var tankWeapon = EnsureMk82Ground();
            AddCoverComparison(driver, tank, tankWeapon, 0f, "Tank in the open");
            AddCoverComparison(driver, tank, tankWeapon, 0f, "Tank behind 1 m revetment");
            AddCoverComparison(driver, tank, tankWeapon, 0f, "Tank behind 2 m revetment");
        }

        static void AddCoverComparison(ExplosivesDemoDriver driver, UnitDef def,
            PropelledWeaponDef weapon, float feetY, string label)
        {
            var lane = driver.shots.Count;
            var z = MapPresets.ExplosiveCoverLaneZ(lane);
            var offsetX = MapPresets.ExplosiveCoverLaneOffsetX(lane);
            var target = UnitFactory.Spawn(def,
                new Vector3(MapPresets.ExplosiveCoverTargetX + offsetX, feetY, z), label);
            RegisterDemoTarget(driver, target, def);
            AddDemoShot(driver, weapon, Vector3.zero, new Vector3(MapPresets.ExplosiveCoverBurstXForLane(lane), 0f, z),
                2f + lane * 2f, label);
        }

        static void AddInfantryLane(MapData map, ExplosivesDemoDriver driver,
            UnitDef def, float laneZ, float burstZ, PropelledWeaponDef weapon, float delay)
        {
            for (var i = 0; i < 5; i++)
            {
                var x = 192.5f + i * 4f;
                var gy = map.HeightAt((int)x, (int)laneZ);
                var go = UnitFactory.Spawn(def, new Vector3(x, gy, laneZ),
                    def.name + "_" + laneZ + "_" + i);
                RegisterDemoTarget(driver, go, def);
            }
            AddDemoShot(driver, weapon, new Vector3(30f, 25f, burstZ),
                new Vector3(200.5f, 0f, burstZ), delay, "Lane " + laneZ);
        }

        static void AddVehicleLane(MapData map, ExplosivesDemoDriver driver,
            UnitDef def, float laneZ, int count, PropelledWeaponDef weapon, float delay)
        {
            for (var i = 0; i < count; i++)
            {
                var x = 192f + i * 12f;
                var gy = map.HeightAt((int)x, (int)laneZ);
                var go = UnitFactory.Spawn(def, new Vector3(x, gy, laneZ),
                    def.name + "_" + laneZ + "_" + i);
                RegisterDemoTarget(driver, go, def);
            }
            AddDemoShot(driver, weapon, new Vector3(30f, 25f, laneZ),
                new Vector3(200f, 0f, laneZ), delay, "Lane " + laneZ);
        }

        static void RegisterDemoTarget(ExplosivesDemoDriver driver, GameObject go,
            UnitDef def)
        {
            var unit = go.GetComponent<Unit>();
            unit.maxHealth = def.health;
            unit.health = def.health;
            var billboard = go.GetComponent<YawBillboard>();
            if (billboard != null)
                billboard.faceCamera = true;
            driver.targets.Add(new ExplosivesDemoDriver.TargetConfig
            {
                unit = unit
            });
        }

        static void AddDemoShot(ExplosivesDemoDriver driver, PropelledWeaponDef weapon,
            Vector3 firingPoint, Vector3 burstPoint, float delay, string lane,
            Unit trackingTarget = null, int volley = 0)
        {
            driver.shots.Add(new ExplosivesDemoDriver.ShotConfig
            {
                weapon = weapon,
                firingPoint = firingPoint,
                burstPoint = burstPoint,
                delayS = delay,
                laneName = lane,
                trackingTarget = trackingTarget,
                volley = volley
            });
        }

        static PropelledWeaponDef FindOrCreatePropelledWeapon(string assetName, string path)
        {
            var guids = AssetDatabase.FindAssets(assetName);
            foreach (var guid in guids)
            {
                var existing = AssetDatabase.LoadAssetAtPath<PropelledWeaponDef>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (existing != null)
                    return existing;
            }
            var folder = Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            AssetDatabase.Refresh();
            var created = ScriptableObject.CreateInstance<PropelledWeaponDef>();
            AssetDatabase.CreateAsset(created, path);
            AssetDatabase.Refresh();
            return created;
        }

        // Explosive defs mirror ocp-rts-notes/Weapons, Propelled.md (stats table).
        // Inspector tweaks get overwritten on rebuild — tune stats in the note instead.
        static PropelledWeaponDef EnsureExplosive(string asset, string display, string flavor,
            float tnt, float lethal, float casualty, float maxDmg, float burstH, bool pure,
            float craterR, float craterD, PropelledFlight flight, float speed, float drag,
            float range, float period, GroundBurstProfile profile = GroundBurstProfile.Legacy)
        {
            var def = FindOrCreatePropelledWeapon(asset, "Assets/_Project/Data/Weapons/Explosives/" + asset + ".asset");
            def.weaponName = display;
            def.flavorText = flavor;
            def.maximumRangeM = range;
            def.effectiveRangeM = range;
            def.damagePerHit = maxDmg;
            def.secondsPerShot = period;
            def.avoidInfantry = false;
            def.tntEquivalentKg = tnt;
            def.lethalRadiusM = lethal;
            def.casualtyRadiusM = casualty;
            def.casualtyDamage = ExplosiveDamage.GroundCasualtyPressure(profile);
            def.groundBurstProfile = profile;
            def.maxDamage = maxDmg;
            def.burstHeightM = burstH;
            def.purePressure = pure;
            def.craterRadiusM = craterR;
            def.craterDepthM = craterD;
            def.flight = flight;
            def.highArc = asset.StartsWith("Mortar", System.StringComparison.Ordinal);
            def.launchSpeedMS = speed;
            def.ballisticDrag = drag;
            if (TryDelivery(asset, out var delivery))
                ApplyDelivery(def, delivery);
            EditorUtility.SetDirty(def);
            return def;
        }

        static bool TryDelivery(string name, out (float range, float cep, float rapid, float sustain, float reload) profile)
        {
            if (name.StartsWith("Mortar60mm")) profile = (3490f, 30f, 30f, 20f, 0f);
            else if (name.StartsWith("Mortar81mm")) profile = (5600f, 60f, 30f, 15f, 0f);
            else if (name.StartsWith("Mortar120mm")) profile = (7240f, 76f, 16f, 4f, 0f);
            else if (name.StartsWith("Shell105mm")) profile = (14000f, 37f, 8f, 3f, 0f);
            else if (name.StartsWith("Shell155mm")) profile = (22000f, 267f, 4f, 1f, 0f);
            else if (name.StartsWith("Rocket122mm")) profile = (40000f, 300f, 0f, 0f, 15f);
            else if (name.StartsWith("Rocket227mm")) profile = (70000f, 240f, 0f, 0f, 50f);
            else if (name.StartsWith("Rocket300mm")) profile = (70000f, 210f, 0f, 0f, 100f);
            else if (name == "InfantryGrenadeLauncher") profile = (350f, 12f, 3f, 3f, 0f);
            else
            {
                profile = default;
                return false;
            }
            return true;
        }

        static void ApplyDelivery(PropelledWeaponDef weapon,
            (float range, float cep, float rapid, float sustain, float reload) profile)
        {
            weapon.maximumRangeM = profile.range;
            weapon.effectiveRangeM = weapon.name == "InfantryGrenadeLauncher" ? 150f : profile.range;
            weapon.maximumCepM = profile.cep;
            weapon.secondsPerShot = profile.reload > 0f ? profile.reload : 60f / profile.rapid;
            weapon.sustainedSecondsPerShot = profile.sustain > 0f ? 60f / profile.sustain : 0f;
            weapon.reloadPerTubeS = profile.reload;
            weapon.highArc = weapon.name.StartsWith("Mortar");
        }

        static void SyncPropelledDelivery()
        {
            const string folder = "Assets/_Project/Data/Weapons/Explosives";
            foreach (var guid in AssetDatabase.FindAssets("t:PropelledWeaponDef", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var weapon = AssetDatabase.LoadAssetAtPath<PropelledWeaponDef>(path);
                if (!TryDelivery(weapon.name, out var profile))
                    continue;
                ApplyDelivery(weapon, profile);
                EditorUtility.SetDirty(weapon);
            }
            EnsureExplosive("InfantryGrenadeLauncher", "40 mm Infantry Grenade Launcher", "Squad close support upgrade.",
                0.07f, 5f, 15f, 40f, 0f, false, 0f, 0f,
                PropelledFlight.Ballistic, 0f, 0f, 350f, 20f, GroundBurstProfile.FragmentDominant);
        }

        static PropelledWeaponDef EnsureGrenade()
        {
            return EnsureExplosive("Grenade", "Frag Grenade", "M67 numbers; the belt-fed 40mm shares the stat line.",
                0.25f, 4f, 12f, 1f, 0f, false, 0f, 0f, PropelledFlight.Thrown, 15f, 1e-4f, 35f, 3f, GroundBurstProfile.FragmentDominant);
        }

        static PropelledWeaponDef Ensure60mmGround()
        {
            return EnsureExplosive("Mortar60mmGround", "60mm Mortar (Ground)", "Light mortar, M720.",
                0.25f, 4f, 20f, 1f, 0f, false, 0f, 0f, PropelledFlight.Ballistic, 200f, 1e-4f, 3500f, 4f, GroundBurstProfile.FragmentDominant);
        }

        static PropelledWeaponDef Ensure60mmAir()
        {
            return EnsureExplosive("Mortar60mmAir", "60mm Mortar (Airburst 5m)", "Light mortar, M720, VT fuzed.",
                0.25f, 7.5f, 36f, 40f, 5f, false, 0f, 0f, PropelledFlight.Ballistic, 200f, 1e-4f, 3500f, 4f);
        }

        static PropelledWeaponDef Ensure81mmGround()
        {
            return EnsureExplosive("Mortar81mmGround", "81mm Mortar (Ground)", "Medium mortar, M821.",
                0.95f, 7f, 34f, 40f, 0f, false, 0f, 0f, PropelledFlight.Ballistic, 250f, 1e-4f, 5900f, 5f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef Ensure81mmAir()
        {
            return EnsureExplosive("Mortar81mmAir", "81mm Mortar (Airburst 5m)", "Medium mortar, M821, VT fuzed.",
                0.95f, 13f, 60f, 40f, 5f, false, 0f, 0f, PropelledFlight.Ballistic, 250f, 1e-4f, 5900f, 5f);
        }

        static PropelledWeaponDef Ensure120mmGround()
        {
            return EnsureExplosive("Mortar120mmGround", "120mm Mortar (Ground)", "Heavy mortar, M933.",
                2.1f, 10f, 46f, 84f, 0f, false, 1.25f, 1f, PropelledFlight.Ballistic, 300f, 1e-4f, 7200f, 8f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef Ensure120mmAir()
        {
            return EnsureExplosive("Mortar120mmAir", "120mm Mortar (Airburst 5m)", "Heavy mortar, M933, VT fuzed.",
                2.1f, 18f, 83f, 84f, 5f, false, 0f, 0f, PropelledFlight.Ballistic, 300f, 1e-4f, 7200f, 8f);
        }

        static PropelledWeaponDef Ensure105mmGround()
        {
            return EnsureExplosive("Shell105mmGround", "105mm Shell (Ground)", "Light artillery, M1.",
                2.75f, 9f, 42f, 110f, 0f, false, 0f, 0f, PropelledFlight.Ballistic, 600f, 2e-5f, 14000f, 6f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef Ensure105mmAir()
        {
            return EnsureExplosive("Shell105mmAir", "105mm Shell (Airburst 5m)", "Light artillery, M1, VT fuzed.",
                2.75f, 16.5f, 72f, 110f, 5f, false, 0f, 0f, PropelledFlight.Ballistic, 600f, 2e-5f, 14000f, 6f);
        }

        static PropelledWeaponDef Ensure155mmGround()
        {
            return EnsureExplosive("Shell155mmGround", "155mm Shell (Ground)", "Standard artillery, M795.",
                10f, 14f, 58f, 400f, 0f, false, 2f, 1f, PropelledFlight.Ballistic, 650f, 2e-5f, 22000f, 20f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef Ensure155mmAir()
        {
            return EnsureExplosive("Shell155mmAir", "155mm Shell (Airburst 5m)", "Standard artillery, M795, VT fuzed.",
                10f, 24f, 98f, 400f, 5f, false, 0f, 0f, PropelledFlight.Ballistic, 650f, 2e-5f, 22000f, 20f);
        }

        static PropelledWeaponDef Ensure122mmGround()
        {
            return EnsureExplosive("Rocket122mmGround", "122mm Rocket (Ground)", "Grad.",
                6f, 6f, 20f, 240f, 0f, false, 0f, 0f, PropelledFlight.Ballistic, 800f, 2e-5f, 40000f, 3f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef Ensure122mmAir()
        {
            return EnsureExplosive("Rocket122mmAir", "122mm Rocket (Airburst 5m)", "Grad, airburst.",
                6f, 10.5f, 36f, 240f, 5f, false, 0f, 0f, PropelledFlight.Ballistic, 800f, 2e-5f, 40000f, 3f);
        }

        static PropelledWeaponDef Ensure227mmGround()
        {
            return EnsureExplosive("Rocket227mmGround", "227mm Rocket (Ground)", "GMLRS unitary.",
                26.5f, 10f, 34f, 1060f, 0f, false, 0f, 0f, PropelledFlight.Ballistic, 900f, 2e-5f, 84000f, 30f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef Ensure227mmAir()
        {
            return EnsureExplosive("Rocket227mmAir", "227mm Rocket (Airburst 5m)", "GMLRS unitary, airburst.",
                26.5f, 18f, 60f, 1060f, 5f, false, 0f, 0f, PropelledFlight.Ballistic, 900f, 2e-5f, 84000f, 30f);
        }

        static PropelledWeaponDef Ensure300mmGround()
        {
            return EnsureExplosive("Rocket300mmGround", "300mm Rocket (Ground)", "Smerch unitary.",
                95f, 16f, 48f, 3800f, 0f, false, 3.25f, 1.5f, PropelledFlight.Ballistic, 1000f, 2e-5f, 90000f, 60f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef Ensure300mmAir()
        {
            return EnsureExplosive("Rocket300mmAir", "300mm Rocket (Airburst 5m)", "Smerch unitary, airburst.",
                95f, 28.5f, 83f, 3800f, 5f, false, 0f, 0f, PropelledFlight.Ballistic, 1000f, 2e-5f, 90000f, 60f);
        }

        static PropelledWeaponDef EnsureMk81Ground()
        {
            return EnsureExplosive("Bomb250lbGround", "250lb Bomb (Ground)", "GP bomb Mk81, impact.",
                47f, 10f, 36f, 1880f, 0f, false, 2.5f, 1.5f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef EnsureMk81Air()
        {
            return EnsureExplosive("Bomb250lbAir", "250lb Bomb (Airburst 5m)", "GP bomb Mk81, low airburst.",
                47f, 24f, 86f, 1880f, 5f, false, 0f, 0f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f);
        }

        static PropelledWeaponDef EnsureMk82Ground()
        {
            return EnsureExplosive("Bomb500lbGround", "500lb Bomb (Ground)", "GP bomb Mk82, impact.",
                93f, 14f, 58f, 3720f, 0f, false, 4f, 2.5f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef EnsureMk82Air()
        {
            return EnsureExplosive("Bomb500lbAir", "500lb Bomb (Airburst 5m)", "GP bomb Mk82, low airburst.",
                93f, 34f, 136f, 3720f, 5f, false, 0f, 0f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f);
        }

        static PropelledWeaponDef EnsureMk83Ground()
        {
            return EnsureExplosive("Bomb1000lbGround", "1000lb Bomb (Ground)", "GP bomb Mk83, impact.",
                216f, 20f, 78f, 8640f, 0f, false, 5f, 3.5f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef EnsureMk83Air()
        {
            return EnsureExplosive("Bomb1000lbAir", "1000lb Bomb (Airburst 5m)", "GP bomb Mk83, low airburst.",
                216f, 48f, 186f, 8640f, 5f, false, 0f, 0f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f);
        }

        static PropelledWeaponDef EnsureMk84Ground()
        {
            return EnsureExplosive("Bomb2000lbGround", "2000lb Bomb (Ground)", "GP bomb Mk84, impact.",
                459f, 26f, 100f, 18360f, 0f, false, 6.5f, 5f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f, GroundBurstProfile.Mixed);
        }

        static PropelledWeaponDef EnsureMk84Air()
        {
            return EnsureExplosive("Bomb2000lbAir", "2000lb Bomb (Airburst 5m)", "GP bomb Mk84, low airburst.",
                459f, 64f, 250f, 18360f, 5f, false, 0f, 0f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f);
        }

        static PropelledWeaponDef EnsureWarhead50kg()
        {
            return EnsureExplosive("Warhead50kg", "Generic 50kg Warhead", "Misc warhead, pure pressure per the chart.",
                53.5f, 4f, 18f, 2140f, 0f, true, 2.75f, 1.5f, PropelledFlight.Static, 0f, 0f, 0f, 30f, GroundBurstProfile.PressureOnly);
        }

        static PropelledWeaponDef EnsureWarhead100kg()
        {
            return EnsureExplosive("Warhead100kg", "Generic 100kg Warhead", "Misc warhead, pure pressure per the chart.",
                107f, 6f, 24f, 4280f, 0f, true, 3.75f, 2f, PropelledFlight.Static, 0f, 0f, 0f, 30f, GroundBurstProfile.PressureOnly);
        }

        static DirectWeaponDef EnsurePulseRifle()
        {
            var def = FindOrCreateWeapon("PulseRifle", "Assets/_Project/Data/Weapons/PulseRifle.asset");
            def.weaponName = "Pulse Rifle";
            def.flavorText = "Centuries ago, the grunt had to lug guns and rocket launchers if he wanted to engaged a variety of threats. The pulse rifle carries enough punch to threaten anything at close range. Don't worry, the generals found other weight for his robot back to hump.";
            def.maximumRangeM = 500f;
            def.accuracy1m2At500M = 0.34f;
            def.damagePerHit = 19f;
            def.secondsPerShot = 2f;
            EditorUtility.SetDirty(def);
            return def;
        }

        // Browning Pulsar stats mirror Weapons/Browning Pulsar.md.
        static DirectWeaponDef EnsureBrowningPulsar()
        {
            var def = FindOrCreateWeapon("BrowningPulsar", "Assets/_Project/Data/Weapons/BrowningPulsar.asset");
            def.weaponName = "Browning Pulsar";
            def.flavorText = "Some things never change.";
            def.maximumRangeM = 3000f;
            def.accuracy1m2At500M = 0.24f;
            def.damagePerHit = 13.333333f;
            def.secondsPerShot = 0.75f;
            EditorUtility.SetDirty(def);
            return def;
        }

        // Tank Cannon stats mirror Weapons/Tank Cannon.md.
        static DirectWeaponDef EnsureTankCannon()
        {
            var def = FindOrCreateWeapon("TankCannon", "Assets/_Project/Data/Weapons/TankCannon.asset");
            def.weaponName = "Tank Cannon";
            def.flavorText = "Hits more than you'd think against tank sized targets";
            def.maximumRangeM = 4000f;
            def.accuracy1m2At500M = 0.50f;
            def.damagePerHit = 132f;
            def.secondsPerShot = 8f;
            def.avoidInfantry = true;
            def.freeTraverseDeg = 360f;
            def.freeTraverseDegS = 30f;
            EditorUtility.SetDirty(def);
            return def;
        }

        // Asteroid Belt stats mirror Weapons/Asteroid Belt.md.
        static DirectWeaponDef EnsureAsteroidBelt()
        {
            var def = FindOrCreateWeapon("AsteroidBelt", "Assets/_Project/Data/Weapons/AsteroidBelt.asset");
            def.weaponName = "Asteroid Belt";
            def.flavorText = "Twenty-five millimeters of sustained disagreement.";
            def.maximumRangeM = 2500f;
            def.accuracy1m2At500M = 0.30f;
            def.damagePerHit = 24f;
            def.secondsPerShot = 1f;
            EditorUtility.SetDirty(def);
            return def;
        }

        // Medium Cannon stats mirror Weapons/Medium Cannon.md.
        static DirectWeaponDef EnsureMediumCannon()
        {
            var def = FindOrCreateWeapon("MediumCannon", "Assets/_Project/Data/Weapons/MediumCannon.asset");
            def.weaponName = "Medium Cannon";
            def.flavorText = "Big enough to matter, small enough to bring along.";
            def.maximumRangeM = 3500f;
            def.accuracy1m2At500M = 0.40f;
            def.damagePerHit = 56f;
            def.secondsPerShot = 3f;
            def.avoidInfantry = true;
            def.mountSpot = "top_center";
            def.mountDirectionDeg = 0f;
            def.freeTraverseDeg = 360f;
            def.freeTraverseDegS = 45f;
            def.minElevationDeg = -8f;
            def.maxElevationDeg = 25f;
            def.verticalDegS = 60f;
            def.topSpeedReductionWhenFiringMS = 0f;
            def.movingAccuracyReduction = 0.15f;
            EditorUtility.SetDirty(def);
            return def;
        }

        static UnitDef FindOrCreateUnit(string assetName, string path)
        {
            var guids = AssetDatabase.FindAssets(assetName);
            foreach (var guid in guids)
            {
                var existing = AssetDatabase.LoadAssetAtPath<UnitDef>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (existing != null)
                    return existing;
            }
            var created = ScriptableObject.CreateInstance<UnitDef>();
            AssetDatabase.CreateAsset(created, path);
            AssetDatabase.Refresh();
            return created;
        }

        [MenuItem("OCP/Sync Unit Defs")]
        public static void SyncUnitDefs()
        {
            EnsurePulseRifle();
            EnsureBrowningPulsar();
            EnsureTankCannon();
            EnsureAsteroidBelt();
            EnsureMediumCannon();
            EnsureInfantry();
            EnsurePulsarBuggy();
            EnsureIronCurtainTank();
            EnsureMediumMortarCarrier();
            AssetDatabase.SaveAssets();
            Debug.Log("OCP: unit defs synced from notes.");
        }

        // Apples-to-apples designer readout: every direct weapon's hit
        // chance vs a 1x2m man at 300m and a 10x3m tank at 500/800/1000m.
        // Box approximation of ray-vs-body, flat-on (see HitChanceVsBox).
        [MenuItem("OCP/Print Accuracy Table")]
        public static void PrintAccuracyTable()
        {
            var guids = AssetDatabase.FindAssets("t:DirectWeaponDef");
            var table = new System.Text.StringBuilder();
            table.AppendLine("OCP accuracy (man = 1x2m, tank = 10x3m side profile):");
            foreach (var guid in guids)
            {
                var def = AssetDatabase.LoadAssetAtPath<DirectWeaponDef>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (def == null)
                    continue;
                var sigma = DirectAim.SigmaFromAccuracy(def.accuracy1m2At500M);
                table.Append(def.weaponName);
                table.Append(": man@300 ");
                table.Append((WeaponStats.HitChanceVsBox(sigma, 300f, 0.5f, 1f) * 100f).ToString("F0"));
                table.Append("% tank@500 ");
                table.Append((WeaponStats.HitChanceVsBox(sigma, 500f, 5f, 1.5f) * 100f).ToString("F0"));
                table.Append("% @800 ");
                table.Append((WeaponStats.HitChanceVsBox(sigma, 800f, 5f, 1.5f) * 100f).ToString("F0"));
                table.Append("% @1000 ");
                table.Append((WeaponStats.HitChanceVsBox(sigma, 1000f, 5f, 1.5f) * 100f).ToString("F0"));
                table.AppendLine("%");
            }
            Debug.Log(table.ToString());
        }

        // Pulsar Buggy stats mirror Units/Basic/Pulsar Buggy.md. Health is
        // still the template placeholder (1): real values land later.
        static UnitDef EnsurePulsarBuggy()
        {
            var def = FindOrCreateUnit("PulsarBuggy", "Assets/_Project/Data/Units/PulsarBuggy.asset");
            def.designerNotes = "";
            def.flavorText = "Imagine a toy car with a massive repeating laser strapped to it. Yes, it's just as dangerous to yourself and the enemy as it sounds.";
            def.air = false;
            def.naval = false;
            def.unitClass = "motorized";
            def.specializedClass = "light";
            def.prototypeVehicleShape = PrototypeVehicleShape.Buggy;
            def.prototypeVehicleTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VehicleTexturePath);
            def.health = 48f;
            def.directArmor = 4;
            def.blastArmor = 4;
            def.lengthM = 6f;
            def.widthM = 3f;
            def.heightM = 2f;
            def.sizeClass = "small";
            def.locomotionClass = LocomotionClass.Wheeled;
            def.topSpeedForwardMS = 28f;
            def.cruiseSpeedMS = 28f;
            def.accelerationForwardMS2 = 10f;
            def.topSpeedReverseMS = 20f;
            def.accelerationReverseMS2 = 8f;
            def.brakingMS2 = 70f;
            def.turnRadiusM = 8f;
            def.rotationDegS = 60f;
            def.visionDegRight = 0f;
            def.visionDegLeft = 360f;
            def.standardSignature = 1f;
            def.emSignature = 1f;
            def.commsRangeM = 2000f;
            def.commsDirectional = false;
            def.wings = null;
            def.internalSpots = null;
            def.externalSpots = "4";
            def.carryValue = null;
            def.weapons = new System.Collections.Generic.List<WeaponDef> { EnsureAsteroidBelt() };
            def.directMounts = new System.Collections.Generic.List<DirectWeaponMount>
                { Mount("top_center", 360f, 90f, -10f, 75f, 90f, 0.1f) };
            def.abilities = new System.Collections.Generic.List<UnitAbility>();
            def.vision = new System.Collections.Generic.List<VisionWindow>
            {
                new VisionWindow { facingDeg = 0f, widthDeg = 360f }
            };
            def.billboard = FindTexture("Futuristic_Armored_Buggy_Front");
            def.billboardRear = FindTexture("Futuristic_Armored_Buggy_Rear");
            def.turretBillboard = null;
            EditorUtility.SetDirty(def);
            return def;
        }

        static UnitDef EnsureMediumMortarCarrier()
        {
            var def = FindOrCreateUnit("SelfPropelledMediumMortar",
                "Assets/_Project/Data/Units/SelfPropelledMediumMortar.asset");
            def.unitClass = "vehicle";
            def.specializedClass = "artillery";
            def.prototypeVehicleShape = PrototypeVehicleShape.MortarCarrier;
            def.prototypeVehicleTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VehicleTexturePath);
            def.locomotionClass = LocomotionClass.Track;
            def.sizeClass = "small";
            def.health = 82f;
            def.directArmor = 7;
            def.blastArmor = 10;
            def.lengthM = 5f;
            def.widthM = 3f;
            def.heightM = 2f;
            def.externalSpots = "8";
            def.topSpeedForwardMS = 21f;
            def.cruiseSpeedMS = 16f;
            def.accelerationForwardMS2 = 2.25f;
            def.topSpeedReverseMS = 2.5f;
            def.accelerationReverseMS2 = 1.5f;
            def.brakingMS2 = 48f;
            def.turnRadiusM = 0f;
            def.rotationDegS = 48f;
            def.reverseMoveDistanceM = 15f;
            def.weapons = new System.Collections.Generic.List<WeaponDef> { Ensure81mmGround(), EnsureBrowningPulsar() };
            def.directMounts = new System.Collections.Generic.List<DirectWeaponMount>
            {
                new DirectWeaponMount(),
                Mount("front_center", 30f, 90f, -10f, 45f, 90f, 0.05f)
            };
            def.projectileAmmoCapacity = new System.Collections.Generic.List<int> { 48 };
            def.billboard = FindTexture("Futuristic_Tank_Hull_and_Turret_Showcase"); // Temporary silhouette for the range.
            EditorUtility.SetDirty(def);
            return def;
        }

        // Iron Curtain stats mirror Units/Vehicles/Iron Curtain Tank.md.
        static UnitDef EnsureIronCurtainTank()
        {
            var def = FindOrCreateUnit("IronCurtainTank", "Assets/_Project/Data/Units/IronCurtainTank.asset");
            def.designerNotes = "Modeled after the t72b\nIt's a tank. High health, medium speed, high observability, low detection. Long range high power cannon and a short range rapid fire laser. Tracks provide decent performance in rough terrain. Pair with infantry for a classic combo!";
            def.flavorText = "Mass producible tank. We upgraded the autoloader to an autocrew for when you inevitably lose this. Don't forget to mix with infantry!";
            def.air = false;
            def.naval = false;
            def.unitClass = "vehicle";
            def.specializedClass = "armor";
            def.prototypeVehicleShape = PrototypeVehicleShape.Tank;
            def.prototypeVehicleTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VehicleTexturePath);
            def.health = 180f;
            def.directArmor = 14;
            def.blastArmor = 40;
            def.lengthM = 7f;
            def.widthM = 3f;
            def.heightM = 2f;
            def.gunOverhangM = 3f;
            def.sizeClass = "medium";
            def.locomotionClass = LocomotionClass.Track;
            def.topSpeedForwardMS = 16.67f;
            def.cruiseSpeedMS = 12f;
            def.accelerationForwardMS2 = 1.11f;
            def.topSpeedReverseMS = 3f;
            def.accelerationReverseMS2 = 1f;
            def.brakingMS2 = 35f;
            def.turnRadiusM = 3f;
            def.rotationDegS = 36f;
            def.visionDegRight = 1f;
            def.visionDegLeft = 2f;
            def.standardSignature = 1f;
            def.emSignature = 1f;
            def.commsRangeM = 1f;
            def.commsDirectional = false;
            def.wings = null;
            def.internalSpots = null;
            def.externalSpots = "12";
            def.carryValue = null;
            def.weapons = new System.Collections.Generic.List<WeaponDef>
                { EnsureTankCannon(), EnsureBrowningPulsar() };
            def.directMounts = new System.Collections.Generic.List<DirectWeaponMount>
            {
                Mount("top_center", 360f, 30f, 0f, 180f, 180f, 0.20f),
                Mount("top_center", 360f, 120f, -45f, 135f, 140f, 0.05f)
            };
            def.abilities = new System.Collections.Generic.List<UnitAbility>
            {
                new UnitAbility
                {
                    id = "frontal_armor",
                    displayName = "Frontal Armor",
                    description = "Take 50-90% less damage from frontal attacks (muzzle within +-60 degrees of facing; flat distribution, rolled per hit)."
                }
            };
            def.vision = new System.Collections.Generic.List<VisionWindow>
            {
                new VisionWindow { facingDeg = 0f, widthDeg = 360f }
            };
            def.billboard = FindTexture("Futuristic_T-72_Tank_Front");
            def.billboardRear = FindTexture("Futuristic_T-72_Tank_Rear");
            def.turretBillboard = null;
            EditorUtility.SetDirty(def);
            return def;
        }

        // Shared magenta placeholder portrait (missing-art convention) for
        // weapons with no art yet. Persisted as a real PNG so scene
        // references survive save/load; tagged in the Textures README.
        static Texture2D EnsurePlaceholderPortrait()
        {
            var found = FindTexture("Placeholder");
            if (found != null)
                return found;
            var tex = new Texture2D(128, 128);
            var pixels = new Color32[128 * 128];
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(255, 0, 255, 255);
            tex.SetPixels32(pixels);
            tex.Apply();
            var absolute = Path.Combine(Application.dataPath,
                "_Project/Art/Textures/Placeholder.png");
            File.WriteAllBytes(absolute, tex.EncodeToPNG());
            AssetDatabase.Refresh();
            Object.DestroyImmediate(tex);
            return FindTexture("Placeholder");
        }

        static DirectWeaponMount Mount(string spot, float traverse, float traverseRate,
            float minElevation, float maxElevation, float verticalRate, float movingAccuracyReduction)
        {
            return new DirectWeaponMount
            {
                mountSpot = spot,
                freeTraverseDeg = traverse,
                freeTraverseDegS = traverseRate,
                minElevationDeg = minElevation,
                maxElevationDeg = maxElevation,
                verticalDegS = verticalRate,
                movingAccuracyReduction = movingAccuracyReduction
            };
        }

        static UnitDef EnsureInfantry()
        {
            var def = FindOrCreateUnit("Infantry", "Assets/_Project/Data/Units/Infantry.asset");
            def.designerNotes = "";
            def.flavorText = "\"\" -Snarky Narrator";
            def.air = false;
            def.naval = false;
            def.unitClass = "infantry";
            def.specializedClass = "assault";
            def.health = 10f;
            def.directArmor = 0;
            def.blastArmor = 0;
            def.lengthM = 1f;
            def.widthM = 1f;
            def.heightM = 2f;
            def.sizeClass = "micro";
            def.locomotionClass = LocomotionClass.Leg;
            def.topSpeedForwardMS = 1.67f;
            def.cruiseSpeedMS = 1.67f;
            def.accelerationForwardMS2 = 1f;
            def.topSpeedReverseMS = 0.8f;
            def.accelerationReverseMS2 = 1f;
            def.brakingMS2 = 8f;
            def.turnRadiusM = 0f;
            def.rotationDegS = 120f;
            def.standardSignature = 1f;
            def.emSignature = 5f;
            def.commsRangeM = 500f;
            def.commsDirectional = false;
            def.wings = null;
            def.internalSpots = null;
            def.externalSpots = null;
            def.carryValue = null;
            def.weapons = new System.Collections.Generic.List<WeaponDef> { EnsurePulseRifle() };
            def.directMounts = new System.Collections.Generic.List<DirectWeaponMount>
                { Mount("top_right", 45f, 120f, 0f, 180f, 180f, 0f) };
            def.abilities = new System.Collections.Generic.List<UnitAbility>
            {
                new UnitAbility
                {
                    id = "take_cover",
                    displayName = "Take Cover",
                    description = "Kneels to 1m after 2s stationary (never against a trench edge; by a 1m wall only in Hide). Stands to move; half pace for 1s after standing."
                },
                new UnitAbility
                {
                    id = "sprint",
                    displayName = "Sprint",
                    description = "Once per 60s: when under fire while closing, doubles speed and cannot fire for 5s. Automatic."
                },
                new UnitAbility
                {
                    id = "trench_rat",
                    displayName = "Trench Rat",
                    description = "Climbs in and out of trenches at up to 1 m/s vertically."
                },
                new UnitAbility
                {
                    id = "own_weapon_protection",
                    displayName = "You Dare Use My Own Weapon Against Me?",
                    description = "Takes 9 HP less damage from Pulse Rifle hits, with a minimum of 1 HP per hit.",
                    resistedWeapon = (DirectWeaponDef)def.weapons[0],
                    damageReduction = 9f
                }
            };
            def.vision = new System.Collections.Generic.List<VisionWindow>
            {
                new VisionWindow { facingDeg = 0f, widthDeg = 360f }
            };
            def.billboard = FindTexture("Futuristic_Armored_Soldier_Front");
            def.billboardRear = FindTexture("Futuristic_Armored_Soldier_Rear");
            def.billboardKneelFront = FindTexture("Futuristic_Armored_Soldier_Front_Kneeling");
            def.billboardKneelRear = FindTexture("Futuristic_Armored_Soldier_Rear_Kneeling");
            def.turretBillboard = null;
            EditorUtility.SetDirty(def);
            return def;
        }

        static Texture2D FindTexture(string assetName)
        {
            var guids = AssetDatabase.FindAssets(assetName);
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".png"))
                    continue;
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture != null)
                    return texture;
            }
            return null;
        }

        static Material MakeOpaque(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard");
            if (shader == null)
            {
                Debug.LogWarning("OCP: no opaque shader found.");
                return null;
            }
            var material = new Material(shader) { color = color };
            return material;
        }

        static Material MakeTransparent(Texture2D texture)
        {
            var urp = Shader.Find("Universal Render Pipeline/Unlit");
            var shader = urp ?? Shader.Find("Unlit/Transparent");
            if (shader == null)
            {
                Debug.LogWarning("OCP: no transparent shader found.");
                return null;
            }
            var material = new Material(shader) { mainTexture = texture };
            if (urp != null)
            {
                // URP runtime recipe for a transparent surface.
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetInt("_SrcBlend", 5); // SrcAlpha
                material.SetInt("_DstBlend", 10); // OneMinusSrcAlpha
                material.SetInt("_ZWrite", 0);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.EnableKeyword("_ALPHABLEND_ON");
                material.renderQueue = 3000;
            }
            return material;
        }
    }
}
