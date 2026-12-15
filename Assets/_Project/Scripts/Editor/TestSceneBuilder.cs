using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OCP.Editor
{
    // Generates the F-022 gate scenes (OrderQueue, TrenchRat,
    // FiringRange, Map, TerrainSpeed) plus the large-map
    // Crucible/Gettysburg scenes. Works in Built-in and URP projects
    // (transparent shader auto-detected).
    public static class TestSceneBuilder
    {
        const string VehicleTexturePath = "Assets/_Project/Art/Textures/Dark_grey_stainless_steel_heavily_scratched_worn_indented_top_edge_metal_surface_texture.jpg";

        const string InfantryAssetName = "Futuristic_Grayscale_Mech_Infantry_Transparent";
        const string BuggyPortraitName = "300px-Halo_Reach_Warthog";
        const string TankPortraitName = "Futuristic_Tank_Hull_and_Turret_Showcase";

        [MenuItem("OCP/Build All Test Scenes")]
        public static void BuildAllTestScenes()
        {
            BuildFiringRange();
            BuildMapTestScene();
            BuildTerrainSpeedTestScene();
            BuildOrderQueueScene();
            BuildTrenchRatScene();
            BuildCombatTestScenes();
            AssetDatabase.SaveAssets();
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

            var weapon = RequireFixtureAsset<DirectWeaponDef>("Weapons/PulseRifle");
            var infantryTexture = FindTexture(InfantryAssetName);
            if (infantryTexture == null)
                Debug.LogWarning("OCP: infantry texture not found: " + InfantryAssetName);
            var infantryDef = RequireFixtureAsset<UnitDef>("Units/Infantry");

            var shooter300 = UnitFactory.Spawn(infantryDef, new Vector3(0f, 0f, 0f), "Shooter300");
            var shooter100 = UnitFactory.Spawn(infantryDef, new Vector3(20f, 0f, 0f), "Shooter100");
            var shooter500 = UnitFactory.Spawn(infantryDef, new Vector3(40f, 0f, 0f), "Shooter500");
            var shooter50 = UnitFactory.Spawn(infantryDef, new Vector3(60f, 0f, 0f), "Shooter50");
            var target300 = UnitFactory.Spawn(infantryDef, new Vector3(0f, 0f, 300f), "Target300");
            var target100 = UnitFactory.Spawn(infantryDef, new Vector3(20f, 0f, 100f), "Target100");
            var target500 = UnitFactory.Spawn(infantryDef, new Vector3(40f, 0f, 500f), "Target500");
            var target50 = UnitFactory.Spawn(infantryDef, new Vector3(60f, 0f, 50f), "Target50");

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
                {
                    weapon,
                    RequireFixtureAsset<DirectWeaponDef>("Weapons/BrowningPulsar"),
                    RequireFixtureAsset<DirectWeaponDef>("Weapons/TankCannon"),
                    RequireFixtureAsset<DirectWeaponDef>("Weapons/AsteroidBelt"),
                    RequireFixtureAsset<DirectWeaponDef>("Weapons/MediumCannon")
                };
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
            var terrainView = new TerrainSnapshots(MapPresets.SampleHeightfieldWorld(map, 200, 1234), 200, 200, map);
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var cz = 0; cz < 2; cz++)
            {
                for (var cx = 0; cx < 2; cx++)
                {
                    var chunk = new GameObject("Chunk_" + cx + "_" + cz);
                    chunk.AddComponent<MeshFilter>().sharedMesh =
                        MapView.BuildChunk(terrainView, cx, cz, chunkCells);
                    chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }
            }

            var midpoint = new Vector3(100f, 0f, 100f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.previewMap = true;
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
            var world = SimTerrainQueries.CreateFlatTerrainWorld(map.Width, map.Height, 1234);
            var terrainView = new TerrainSnapshots(world, map.Width, map.Height, map);
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var z = 0; z < map.Height / chunkCells; z++)
            {
                for (var x = 0; x < map.Width / chunkCells; x++)
                {
                    var chunk = new GameObject($"Terrain_{x}_{z}");
                    chunk.AddComponent<MeshFilter>().sharedMesh = MapView.BuildChunk(terrainView, x, z, chunkCells);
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
            camera.focus = new Vector3((TerrainSpeedTestDriver.StartX + TerrainSpeedTestDriver.FinishX) * 0.5f, 0f, map.Height * 0.5f);
            camera.pitch = 57f;
            camera.distance = 900f;
            camera.maxDistance = 1600f;
            camera.minX = 0f;
            camera.maxX = map.Width;
            camera.minZ = 0f;
            camera.maxZ = map.Height;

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
                line.transform.position = new Vector3(x, 0.025f, map.Height * 0.5f);
                line.transform.localScale = new Vector3(0.55f, 0.05f, map.Height - 16f);
                line.GetComponent<MeshRenderer>().sharedMaterial = stripeMaterial;
            }
        }

        [MenuItem("OCP/Build Crucible Scene")]
        public static void BuildCrucibleScene()
        {
            BuildLargeMapScene("Assets/_Project/Scenes/Test_Crucible.unity",
                ScenarioBootstrap.DemoScenario.Crucible, LargeMapPresets.CrucibleSize, 20);
        }

        [MenuItem("OCP/Build Gettysburg Scene")]
        public static void BuildGettysburgScene()
        {
            BuildLargeMapScene("Assets/_Project/Scenes/Test_Gettysburg.unity",
                ScenarioBootstrap.DemoScenario.Gettysburg, LargeMapPresets.GettysburgSize, 40);
        }

        // Large-map scenes: Sim-native heightfield sampled from the
        // LargeMapPresets paint (same sampling the driver runs at Start, so
        // nothing huge is serialized), decimated visual chunks (500x500
        // quads each: Crucible 20m stride, Gettysburg 40m), and a
        // friendly-only probe force. Not part of Build All: each map costs
        // a multi-second paint plus ~25MB of mesh data.
        static void BuildLargeMapScene(string scenePath, ScenarioBootstrap.DemoScenario scenario,
            int size, int stride)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var paint = scenario == ScenarioBootstrap.DemoScenario.Crucible
                ? LargeMapPresets.CreateCrucible() : LargeMapPresets.CreateGettysburg();
            var world = MapPresets.SampleHeightfieldWorld(paint, size, 1234);
            var map = new TerrainSnapshots(world, size, size, paint);
            var driver = new GameObject("ScenarioBootstrap").AddComponent<ScenarioBootstrap>();
            var materials = MakeTerrainMaterials();
            const int quads = 100;
            var chunks = (size + quads * stride - 1) / (quads * stride);
            for (var cz = 0; cz < chunks; cz++)
            {
                for (var cx = 0; cx < chunks; cx++)
                {
                    AddSimTerrainChunk(driver, map, materials, cx, cz, quads, stride);
                }
            }
            // Ground picking uses the Sim.Core terrain surface.

            driver.scenario = scenario;
            driver.mapSize = size;
            driver.infantryDef = RequireFixtureAsset<UnitDef>("Units/Infantry");
            driver.buggyDef = RequireFixtureAsset<UnitDef>("Units/PulsarBuggy");
            driver.tankDef = RequireFixtureAsset<UnitDef>("Units/IronCurtainTank");
            driver.mortarDef = RequireFixtureAsset<UnitDef>("Units/SelfPropelledMediumMortar");

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var helpObject = new GameObject("ControlsHelp");
            helpObject.AddComponent<ControlsHelp>();

            var midpoint = new Vector3(size * 0.5f, 0f, size * 0.5f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.pitch = 55f;
            rts.distance = size * 0.6f;
            rts.minDistance = 5f;
            rts.maxDistance = size * 1.5f;
            rts.minX = 0f;
            rts.maxX = size;
            rts.minZ = 0f;
            rts.maxZ = size;
            var input = cameraObject.AddComponent<OrderInput>();
            input.driver = driver;

            var waypoints = cameraObject.AddComponent<WaypointView>();
            waypoints.driver = driver;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("OCP: saved " + scenePath);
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
            materials[MapView.TreeBark] = MakeOpaque(MapView.SubmeshColor(MapView.TreeBark));
            materials[MapView.TreeCanopy] = MakeOpaque(MapView.SubmeshColor(MapView.TreeCanopy));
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

        [MenuItem("OCP/Build Order Queue Scene")]
        public static void BuildOrderQueueScene()
        {
            BuildOrderScene();
        }

        static void AddSimTerrainChunk(ScenarioBootstrap driver, TerrainSnapshots terrain, Material[] materials,
            int x, int z, int quads, int stride)
        {
            var chunk = new GameObject("Chunk_" + x + "_" + z);
            chunk.AddComponent<MeshFilter>().sharedMesh = MapView.BuildChunkDecimated(terrain, x, z, quads, stride);
            chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
            var view = chunk.AddComponent<SimTerrainChunk>();
            view.driver = driver;
            view.chunkX = x;
            view.chunkZ = z;
            view.quads = quads;
            view.stride = stride;
            view.bakedRevision = terrain.Revision;
        }

        const string GroundburstPath = "Assets/_Project/Scenes/Test_Groundbursts.unity";
        const string AmbushPath = "Assets/_Project/Scenes/InfAmbushScene.unity";

        [MenuItem("OCP/Build Combat Test Scenes")]
        public static void BuildCombatTestScenes()
        {
            BuildGroundburstScene();
            BuildAmbushScene();
            BuildSixInfantryAmbushScene();
        }

        [MenuItem("OCP/Build Groundburst Scene")]
        public static void BuildGroundburstScene() =>
            BuildOrderScene(ScenarioBootstrap.DemoScenario.GroundburstTest, GroundburstPath);

        [MenuItem("OCP/Build InfAmbushScene")]
        public static void BuildAmbushScene() =>
            BuildOrderScene(ScenarioBootstrap.DemoScenario.InfantryAmbush, AmbushPath);

        [MenuItem("OCP/Build " + CombatTestPlan.SixInfantryScene)]
        public static void BuildSixInfantryAmbushScene() =>
            BuildOrderScene(ScenarioBootstrap.DemoScenario.InfantryAmbush,
                "Assets/_Project/Scenes/" + CombatTestPlan.SixInfantryScene + ".unity");

        // Scene builds read shared assets. Only the explicit Sync Unit Defs menu should rewrite stats.
        static T RequireFixtureAsset<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>("Assets/_Project/Data/" + path + ".asset")
                ?? throw new FileNotFoundException("Missing test fixture asset", path);

        static void BuildOrderScene(ScenarioBootstrap.DemoScenario scenario = ScenarioBootstrap.DemoScenario.OrderQueue,
            string scenePath = "Assets/_Project/Scenes/Test_OrderQueue.unity")
        {
            bool range = scenario == ScenarioBootstrap.DemoScenario.GroundburstTest;
            bool fixture = scenario != ScenarioBootstrap.DemoScenario.OrderQueue;
            int size = range ? CombatTestPlan.RangeSize : 400;
            if (fixture && !Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            PopulateOrderScene(scenario, range, fixture, size);
            if (!EditorSceneManager.SaveScene(scene, scenePath))
                throw new IOException("Could not save " + scenePath);
            Debug.Log("OCP: saved " + scenePath);
        }

        static void PopulateOrderScene(ScenarioBootstrap.DemoScenario scenario, bool range, bool fixture, int size)
        {
            var terrain = SimTerrainQueries.CreateFlatTerrainWorld(size, size, 1234);
            var map = new TerrainSnapshots(terrain, size, size);
            var driver = new GameObject("ScenarioBootstrap").AddComponent<ScenarioBootstrap>();
            var materials = MakeTerrainMaterials();
            // Both fixtures are flat. A coarser visual mesh leaves Sim geometry unchanged.
            int stride = fixture ? 10 : 1;
            int quads = fixture ? 40 : 100;
            int chunks = size / (quads * stride);
            for (var cz = 0; cz < chunks; cz++)
                for (var cx = 0; cx < chunks; cx++)
                    AddSimTerrainChunk(driver, map, materials, cx, cz, quads, stride);
            // Ground clicks query the same surface used by the scene's orders.

            driver.scenario = scenario;
            driver.mapSize = size;
            driver.seed = 1234;
            driver.infantryDef = RequireFixtureAsset<UnitDef>("Units/Infantry");
            driver.buggyDef = RequireFixtureAsset<UnitDef>("Units/PulsarBuggy");
            driver.tankDef = RequireFixtureAsset<UnitDef>("Units/IronCurtainTank");
            if (range)
            {
                driver.mortarDef = RequireFixtureAsset<UnitDef>("Units/SelfPropelledMediumMortar");
                driver.testBursts = new[]
                {
                    RequireFixtureAsset<PropelledWeaponDef>("Weapons/Explosives/Grenade"),
                    RequireFixtureAsset<PropelledWeaponDef>("Weapons/Explosives/Mortar81mmGround"),
                    RequireFixtureAsset<PropelledWeaponDef>("Weapons/Explosives/Shell155mmGround"),
                    RequireFixtureAsset<PropelledWeaponDef>("Weapons/Explosives/Bomb500lbGround")
                };
            }

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var helpObject = new GameObject("ControlsHelp");
            helpObject.AddComponent<ControlsHelp>();

            var killObject = new GameObject("KillTracker");
            killObject.AddComponent<KillTracker>().driver = driver;

            var midpoint = range ? new Vector3(200, 0, 600)
                : fixture ? new Vector3(180, 0, 195) : new Vector3(150f, 0f, 200f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.pitch = fixture ? 72f : 50f;
            rts.distance = range ? 180f : 250f;
            rts.minDistance = 5f;
            rts.maxDistance = 1000f;
            rts.minX = -20f;
            rts.maxX = size + 20f;
            rts.minZ = -20f;
            rts.maxZ = size + 20f;
            var input = cameraObject.AddComponent<OrderInput>();
            input.driver = driver;

            var waypoints = cameraObject.AddComponent<WaypointView>();
            waypoints.driver = driver;

            var lightObject = new GameObject("Key Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            if (fixture) return;
            Debug.Log("OCP: verify F-001 (box-select blue west, Shift+M/A/G legs run in order, S clears;"
                + " walk attack-move/chase/attack-ground onto the Hide tank;"
                + " legs green/blue/red, red X marks attack-ground)"
                + " and F-002 (F1-F4 recall, Ctrl+F1-F4 store, I/J/K/L rotate, ' jumps to selection)");
        }

        [MenuItem("OCP/Build Trench Rat Scene")]
        public static void BuildTrenchRatScene()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_TrenchRat.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var world = MapPresets.CreateSimTrenchRatWithPaint(700, 1234, out var paint);
            var terrainView = new TerrainSnapshots(world, 700, 700, paint);
            var driver = new GameObject("ScenarioBootstrap").AddComponent<ScenarioBootstrap>();
            var materials = MakeTerrainMaterials();
            const int chunkCells = 100;
            for (var cz = 0; cz < 7; cz++)
            {
                for (var cx = 0; cx < 7; cx++)
                {
                    AddSimTerrainChunk(driver, terrainView, materials, cx, cz, chunkCells, 1);
                }
            }

            driver.scenario = ScenarioBootstrap.DemoScenario.TrenchRat;
            driver.mapSize = 700;
            driver.infantryDef = RequireFixtureAsset<UnitDef>("Units/Infantry");
            driver.buggyDef = RequireFixtureAsset<UnitDef>("Units/PulsarBuggy");
            driver.tankDef = RequireFixtureAsset<UnitDef>("Units/IronCurtainTank");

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
        // on rebuild â€” tune stats in the note instead.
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
        // Inspector tweaks get overwritten on rebuild â€” tune stats in the note instead.
        static PropelledWeaponDef EnsureExplosive(string asset, string display, string flavor,
            float tnt, float lethal, float casualty, int blastHp, int fragHp, float burstH,
            float craterR, float craterD, PropelledFlight flight, float speed, float drag,
            float range, float period)
        {
            var def = FindOrCreatePropelledWeapon(asset, "Assets/_Project/Data/Weapons/Explosives/" + asset + ".asset");
            def.weaponName = display;
            def.flavorText = flavor;
            def.maximumRangeM = range;
            def.effectiveRangeM = range;
            def.damagePerHit = (blastHp + fragHp) * 1000;
            def.secondsPerShot = period;
            def.avoidInfantry = false;
            def.tntEquivalentKg = tnt;
            def.lethalRadiusM = lethal;
            def.casualtyRadiusM = casualty;
            def.maxBlastDamage = blastHp;
            def.maxFragDamage = fragHp;
            def.burstHeightM = burstH;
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
            weapon.effectiveRangeM = profile.range;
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
        }

        static PropelledWeaponDef EnsureGrenade()
        {
            return EnsureExplosive("Grenade", "Frag Grenade", "M67 numbers; the belt-fed 40mm shares the stat line.",
                0.25f, 5f, 15f, 1, 20, 0f, 0f, 0f, PropelledFlight.Thrown, 15f, 1e-4f, 35f, 3f);
        }

        static PropelledWeaponDef Ensure60mmGround()
        {
            return EnsureExplosive("Mortar60mmGround", "60mm Mortar (Ground)", "Light mortar, M720.",
                0.25f, 5f, 20f, 1, 22, 0f, 0f, 0f, PropelledFlight.Ballistic, 200f, 1e-4f, 3500f, 4f);
        }

        static PropelledWeaponDef Ensure81mmGround()
        {
            return EnsureExplosive("Mortar81mmGround", "81mm Mortar (Ground)", "Medium mortar, M821.",
                0.95f, 7f, 34f, 3, 24, 0f, 0f, 0f, PropelledFlight.Ballistic, 250f, 1e-4f, 5900f, 5f);
        }

        static PropelledWeaponDef Ensure120mmGround()
        {
            return EnsureExplosive("Mortar120mmGround", "120mm Mortar (Ground)", "Heavy mortar, M933.",
                2.1f, 10f, 46f, 6, 28, 0f, 1.25f, 1f, PropelledFlight.Ballistic, 300f, 1e-4f, 7200f, 8f);
        }

        static PropelledWeaponDef Ensure105mmGround()
        {
            return EnsureExplosive("Shell105mmGround", "105mm Shell (Ground)", "Light artillery, M1.",
                2.75f, 9f, 42f, 7, 28, 0f, 0f, 0f, PropelledFlight.Ballistic, 600f, 2e-5f, 14000f, 6f);
        }

        static PropelledWeaponDef Ensure155mmGround()
        {
            return EnsureExplosive("Shell155mmGround", "155mm Shell (Ground)", "Standard artillery, M795.",
                10f, 14f, 58f, 165, 36, 0f, 2f, 1f, PropelledFlight.Ballistic, 650f, 2e-5f, 22000f, 20f);
        }

        static PropelledWeaponDef Ensure122mmGround()
        {
            return EnsureExplosive("Rocket122mmGround", "122mm Rocket (Ground)", "Grad.",
                6f, 6f, 20f, 15, 26, 0f, 0f, 0f, PropelledFlight.Ballistic, 800f, 2e-5f, 40000f, 3f);
        }

        static PropelledWeaponDef Ensure227mmGround()
        {
            return EnsureExplosive("Rocket227mmGround", "227mm Rocket (Ground)", "GMLRS unitary.",
                26.5f, 10f, 34f, 200, 32, 0f, 0f, 0f, PropelledFlight.Ballistic, 900f, 2e-5f, 84000f, 30f);
        }

        static PropelledWeaponDef Ensure300mmGround()
        {
            return EnsureExplosive("Rocket300mmGround", "300mm Rocket (Ground)", "Smerch unitary.",
                95f, 16f, 48f, 500, 36, 0f, 3.25f, 1.5f, PropelledFlight.Ballistic, 1000f, 2e-5f, 90000f, 60f);
        }

        static PropelledWeaponDef EnsureMk81Ground()
        {
            return EnsureExplosive("Bomb250lbGround", "250lb Bomb (Ground)", "GP bomb Mk81, impact.",
                47f, 10f, 36f, 250, 32, 0f, 2.5f, 1.5f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f);
        }

        static PropelledWeaponDef EnsureMk82Ground()
        {
            return EnsureExplosive("Bomb500lbGround", "500lb Bomb (Ground)", "GP bomb Mk82, impact.",
                93f, 14f, 58f, 500, 36, 0f, 4f, 2.5f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f);
        }

        static PropelledWeaponDef EnsureMk83Ground()
        {
            return EnsureExplosive("Bomb1000lbGround", "1000lb Bomb (Ground)", "GP bomb Mk83, impact.",
                216f, 20f, 78f, 1000, 40, 0f, 5f, 3.5f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f);
        }

        static PropelledWeaponDef EnsureMk84Ground()
        {
            return EnsureExplosive("Bomb2000lbGround", "2000lb Bomb (Ground)", "GP bomb Mk84, impact.",
                459f, 26f, 100f, 2000, 44, 0f, 6.5f, 5f, PropelledFlight.Dropped, 150f, 2e-5f, 0f, 10f);
        }

        static PropelledWeaponDef EnsureWarhead50kg()
        {
            return EnsureExplosive("Warhead50kg", "Generic 50kg Warhead", "Misc warhead, pure pressure per the chart.",
                53.5f, 4f, 18f, 250, 0, 0f, 2.75f, 1.5f, PropelledFlight.Static, 0f, 0f, 0f, 30f);
        }

        static PropelledWeaponDef EnsureWarhead100kg()
        {
            return EnsureExplosive("Warhead100kg", "Generic 100kg Warhead", "Misc warhead, pure pressure per the chart.",
                107f, 6f, 24f, 268, 0, 0f, 3.75f, 2f, PropelledFlight.Static, 0f, 0f, 0f, 30f);
        }

        static DirectWeaponDef EnsurePulseRifle()
        {
            var def = FindOrCreateWeapon("PulseRifle", "Assets/_Project/Data/Weapons/PulseRifle.asset");
            def.weaponName = "Pulse Rifle";
            def.flavorText = "Centuries ago, the grunt had to lug guns and rocket launchers if he wanted to engaged a variety of threats. The pulse rifle carries enough punch to threaten anything at close range. Don't worry, the generals found other weight for his robot back to hump.";
            def.maximumRangeM = 800f;
            def.accuracy1m2At500M = 0.34f;
            def.damagePerHit = 29000;
            def.secondsPerShot = 3f;
            def.minElevationDeg = -90f;
            def.maxElevationDeg = 90f;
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
            def.damagePerHit = 12000;
            def.freeTraverseDegS = 60f;
            def.maxElevationDeg = 90f;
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
            def.accuracy1m2At500M = 0.20f;
            def.damagePerHit = 132000;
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
            def.damagePerHit = 24000;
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
            def.accuracy1m2At500M = 0.30f;
            def.damagePerHit = 76000;
            def.secondsPerShot = 3f;
            def.avoidInfantry = true;
            def.mountSpot = "top_center";
            def.mountDirectionDeg = 0f;
            def.freeTraverseDeg = 360f;
            def.freeTraverseDegS = 45f;
            def.minElevationDeg = -8f;
            def.maxElevationDeg = 30f;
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

        // Pulsar Buggy stats mirror Units/Basic/Pulsar Buggy.md.
        // Health and damage live in the defs as 32-bit milli-HP integers.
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
            def.health = 48000;
            def.directArmor = 2000;
            def.blastArmor = 2000;
            def.lengthM = 6f;
            def.widthM = 3f;
            def.heightM = 2.5f;
            def.sizeClass = "small";
            def.locomotionClass = LocomotionClass.Wheeled;
            def.topSpeedForwardMS = 34.7f;
            def.cruiseSpeedMS = 34.7f;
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
            def.health = 82000;
            def.directArmor = 7000;
            def.blastArmor = 10000;
            def.lengthM = 4.9f;
            def.widthM = 2.7f;
            def.heightM = 2.2f;
            def.externalSpots = "8";
            def.topSpeedForwardMS = 17.78f;
            def.cruiseSpeedMS = 17.78f;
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
                Mount("front_center", 30f, 45f, -10f, 45f, 90f, 0.05f)
            };
            def.projectileAmmoCapacity = new System.Collections.Generic.List<int> { 114 };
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
            def.health = 180000;
            def.directArmor = 14000;
            def.blastArmor = 24000;
            def.lengthM = 6.86f;
            def.widthM = 3.6f;
            def.heightM = 2.26f;
            def.gunOverhangM = 2.67f;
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
                Mount("top_center", 360f, 30f, -5f, 13f, 5f, 0.20f),
                Mount("top_center", 360f, 60f, -45f, 90f, 140f, 0.05f)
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
            def.health = 10000;
            def.directArmor = 0;
            def.blastArmor = 0;
            def.lengthM = 0.45f;
            def.widthM = 0.5f;
            def.heightM = 2f;
            def.sizeClass = "micro";
            def.locomotionClass = LocomotionClass.Leg;
            def.topSpeedForwardMS = 2.5f;
            def.cruiseSpeedMS = 2.5f;
            def.accelerationForwardMS2 = 1f;
            def.topSpeedReverseMS = 1f;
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
                { Mount("top_right", 45f, 120f, -90f, 90f, 180f, 0.4f) };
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
                    damageReduction = 9000
                }
            };
            def.vision = new System.Collections.Generic.List<VisionWindow>
            {
                new VisionWindow { facingDeg = 0f, widthDeg = 360f }
            };
            def.prototypeVehicleTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VehicleTexturePath);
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
