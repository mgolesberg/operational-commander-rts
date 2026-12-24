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
            ground.transform.localScale = new Vector3(12f, 1f, 54f); // 120m x 540m
            ground.transform.position = new Vector3(30f, 0f, 250f);
            ApplyDirtToGroundPlane(ground);

            var weapon = RequireFixtureAsset<DirectWeaponDef>("Weapons/PulseRifle");
            var infantryTexture = FindTexture(InfantryAssetName);
            if (infantryTexture == null)
                Debug.LogWarning("OCP: infantry texture not found: " + InfantryAssetName);
            var infantryDef = RequireFixtureAsset<UnitDef>("Units/Grunt");

            var shooter300 = UnitFactory.Spawn(infantryDef, new Vector3(0f, 0f, 0f), "Shooter300");
            var shooter100 = UnitFactory.Spawn(infantryDef, new Vector3(20f, 0f, 0f), "Shooter100");
            var shooter500 = UnitFactory.Spawn(infantryDef, new Vector3(40f, 0f, 0f), "Shooter500");
            var shooter50 = UnitFactory.Spawn(infantryDef, new Vector3(60f, 0f, 0f), "Shooter50");
            var target300 = UnitFactory.Spawn(infantryDef, new Vector3(0f, 0f, 300f), "Target300");
            var target100 = UnitFactory.Spawn(infantryDef, new Vector3(20f, 0f, 100f), "Target100");
            var target500 = UnitFactory.Spawn(infantryDef, new Vector3(40f, 0f, 500f), "Target500");
            var target50 = UnitFactory.Spawn(infantryDef, new Vector3(60f, 0f, 50f), "Target50");
            var wounded = UnitFactory.Spawn(infantryDef, new Vector3(80f, 0f, 0f), "Wounded Grunt");
            var fresh = UnitFactory.Spawn(infantryDef, new Vector3(80f, 0f, 100f), "Fresh Grunt");

            var driverObject = new GameObject("FiringRange");
            var driver = driverObject.AddComponent<FiringRangeDriver>();
            driver.weapon = weapon;
            driver.shooters = new Transform[]
                { shooter300.transform, shooter100.transform, shooter500.transform, shooter50.transform, wounded.transform };
            driver.targets = new Transform[]
                { target300.transform, target100.transform, target500.transform, target50.transform, fresh.transform };
            driver.woundedExchangeLane = 4;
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

        [MenuItem("OCP/Preview Authored Map")]
        public static void PreviewAuthoredMap()
        {
            string path = EditorUtility.OpenFilePanel("Open OCP map", "Assets/_Project/Data/Maps", "txt");
            if (string.IsNullOrEmpty(path)) return;
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(FileUtil.GetProjectRelativePath(path));
            if (asset == null)
            {
                EditorUtility.DisplayDialog("Open OCP map", "Choose a map text file inside this project's Assets folder.", "OK");
                return;
            }
            try { AuthoredMap.Parse(asset.text); }
            catch (System.FormatException error)
            {
                EditorUtility.DisplayDialog("Open OCP map", error.Message, "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            CreateAuthoredMapPreview(asset);
        }

        internal static void CreateAuthoredMapPreview(TextAsset asset)
        {
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var camera = Camera.main.gameObject;
            camera.AddComponent<RtsCamera>();
            var preview = camera.AddComponent<AuthoredMapPreview>();
            preview.mapFile = asset;
            preview.materials = MakeTerrainMaterials();
            EditorSceneManager.MarkSceneDirty(camera.scene);
            Debug.Log("Enter Play Mode to preview " + asset.name);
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
                LoadUnit("Grunt"),
                LoadUnit("PulsarBuggy"),
                LoadUnit("IronCurtainTank"),
                LoadUnit("SubOrbitalSPG")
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
            // Trees out for now (1.49 GB scene): same no-vegetation bake as the small scene.
            BuildLargeMapScene("Assets/_Project/Scenes/Test_Crucible.unity",
                ScenarioBootstrap.DemoScenario.Crucible, LargeMapPresets.CrucibleSize, 20,
                renderVegetation: false);
        }

        [MenuItem("OCP/Build Small Crucible Scene")]
        public static void BuildSmallCrucibleScene()
        {
            BuildLargeMapScene("Assets/_Project/Scenes/Test_CrucibleSmall.unity",
                ScenarioBootstrap.DemoScenario.CrucibleSmall, LargeMapPresets.CrucibleSize, 20,
                renderVegetation: false);
        }

        [MenuItem("OCP/Build Crucible Assault Scene")]
        public static void BuildCrucibleAssaultScene()
        {
            BuildLargeMapScene("Assets/_Project/Scenes/Test_CrucibleAssault.unity",
                ScenarioBootstrap.DemoScenario.CrucibleAssault, LargeMapPresets.CrucibleSize, 20,
                renderVegetation: false);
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
            int size, int stride, bool renderVegetation = true)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var asset = ScenarioBootstrap.LargeMapAsset(scenario);
            var document = AuthoredMap.Parse(asset.text);
            Sim.Core.Simulation world;
            MapData paint;
            if (scenario == ScenarioBootstrap.DemoScenario.Witness)
                world = WitnessPracticePlan.BuildWorld(document, 1234, 1, out paint);
            else if (scenario == ScenarioBootstrap.DemoScenario.CrucibleAssault)
                world = CrucibleAssaultPlan.BuildWorld(document, 1234, 1, out paint);
            else
                world = LargeMapPresets.BuildAuthored(document, 1234, 1, out paint);
            var map = new TerrainSnapshots(world, size, size, paint);
            var driver = new GameObject("ScenarioBootstrap").AddComponent<ScenarioBootstrap>();
            driver.scenario = scenario;
            var materials = MakeTerrainMaterials();
            const int quads = 100;
            var chunks = (size + quads * stride - 1) / (quads * stride);
            for (var cz = 0; cz < chunks; cz++)
            {
                for (var cx = 0; cx < chunks; cx++)
                {
                    AddSimTerrainChunk(driver, map, materials, cx, cz, quads, stride, renderVegetation);
                }
            }
            // Ground picking uses the Sim.Core terrain surface.

            driver.bakedMapHash = Hash128.Compute(asset.text).ToString();
            driver.mapSize = size;
            driver.infantryDef = RequireFixtureAsset<UnitDef>("Units/Grunt");
            driver.buggyDef = RequireFixtureAsset<UnitDef>("Units/PulsarBuggy");
            driver.tankDef = RequireFixtureAsset<UnitDef>("Units/IronCurtainTank");
            driver.mortarDef = RequireFixtureAsset<UnitDef>("Units/SubOrbitalSPG");
            if (ScenarioBootstrap.IsCrucible(scenario) || scenario == ScenarioBootstrap.DemoScenario.WitnessSovereigns)
            {
                driver.bigBrotherDef = RequireFixtureAsset<UnitDef>("Units/BigBrother");
                driver.battlestarDef = RequireFixtureAsset<UnitDef>("Units/BattlestarTank");
                driver.sovereignDef = RequireFixtureAsset<UnitDef>("Models/Sovereign");
            }
            if (scenario == ScenarioBootstrap.DemoScenario.Witness ||
                scenario == ScenarioBootstrap.DemoScenario.CrucibleAssault)
            {
                driver.witnessDef = RequireFixtureAsset<UnitDef>("Units/Witness");
                driver.retributionDef = RequireFixtureAsset<UnitDef>("Units/Retribution");
                driver.santiagoDef = RequireFixtureAsset<UnitDef>("Units/Santiago");
                driver.sharkDef = RequireFixtureAsset<UnitDef>("Units/Shark");
            }
            if (scenario == ScenarioBootstrap.DemoScenario.WitnessSovereigns)
            {
                driver.witnessDef = RequireFixtureAsset<UnitDef>("Units/Witness");
                driver.retributionDef = RequireFixtureAsset<UnitDef>("Units/Retribution");
            }

            var settingsObject = new GameObject("SettingsWindow");
            settingsObject.AddComponent<SettingsWindow>();

            var helpObject = new GameObject("ControlsHelp");
            helpObject.AddComponent<ControlsHelp>();

            var witnessScene = scenario == ScenarioBootstrap.DemoScenario.Witness;
            var sovereignsScene = scenario == ScenarioBootstrap.DemoScenario.WitnessSovereigns;
            var midpoint = witnessScene ? new Vector3(5000f, 0f, 4700f)
                : sovereignsScene ? new Vector3(5200f, 0f, 3200f) : new Vector3(size * 0.5f, 0f, size * 0.5f);
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            var rts = cameraObject.AddComponent<RtsCamera>();
            rts.focus = midpoint;
            rts.pitch = 55f;
            rts.distance = witnessScene ? 1200f : sovereignsScene ? 7200f : size * 0.6f;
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

        [MenuItem("OCP/Build Infantry Sprint Scene")]
        public static void BuildInfantrySprintScene() =>
            BuildOrderScene(ScenarioBootstrap.DemoScenario.InfantrySprint, "Assets/_Project/Scenes/Test_InfantrySprint.unity");

        [MenuItem("OCP/Build Wound Status Scene")]
        public static void BuildWoundStatusScene() =>
            BuildOrderScene(ScenarioBootstrap.DemoScenario.WoundStatus, "Assets/_Project/Scenes/Test_WoundStatus.unity");

        static void AddSimTerrainChunk(ScenarioBootstrap driver, TerrainSnapshots terrain, Material[] materials,
            int x, int z, int quads, int stride, bool renderVegetation = true)
        {
            var chunk = new GameObject("Chunk_" + x + "_" + z);
            var mesh = MapView.BuildChunkDecimated(terrain, x, z, quads, stride, renderVegetation,
                detailTrenches: driver.scenario == ScenarioBootstrap.DemoScenario.Witness ||
                driver.scenario == ScenarioBootstrap.DemoScenario.CrucibleAssault);
            if (!renderVegetation && (mesh.GetIndexCount(MapView.TreeBark) != 0 ||
                mesh.GetIndexCount(MapView.TreeCanopy) != 0))
                throw new InvalidDataException("Tree geometry was emitted for a scene with vegetation rendering disabled.");
            chunk.AddComponent<MeshFilter>().sharedMesh = mesh;
            chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
            var view = chunk.AddComponent<SimTerrainChunk>();
            view.driver = driver;
            view.chunkX = x;
            view.chunkZ = z;
            view.quads = quads;
            view.stride = stride;
            view.hideVegetation = !renderVegetation;
            view.bakedRevision = terrain.Revision;
        }

        const string GroundburstPath = "Assets/_Project/Scenes/Test_Groundbursts.unity";
        const string AmbushPath = "Assets/_Project/Scenes/InfAmbushScene.unity";

        [MenuItem("OCP/Build Combat Test Scenes")]
        public static void BuildCombatTestScenes()
        {
            BuildTankDuel();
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

        [MenuItem("OCP/Build Big Brother Scene")]
        public static void BuildBigBrother()
        {
            var def = RequireFixtureAsset<UnitDef>("Units/BigBrother");
            var root = UnitFactory.SpawnPrototypeVehicle(def, Vector3.zero, def.name, true, out var mount);
            try
            {
                var bounds = mount.GetComponent<MeshRenderer>().bounds;
                foreach (var part in root.GetComponentsInChildren<MeshRenderer>()) bounds.Encapsulate(part.bounds);
                if ((bounds.size - new Vector3(1.5f, 3f, 1.5f)).magnitude > .001f ||
                    mount.localPosition.x <= 0 || root.transform.Find("Standing mech/Left leg") == null ||
                    root.transform.Find("Standing mech/Right leg") == null)
                    throw new InvalidDataException($"Big Brother geometry mismatch {bounds.size:F3}");
            }
            finally { Object.DestroyImmediate(root); }
            BuildOrderScene(ScenarioBootstrap.DemoScenario.BigBrother, "Assets/_Project/Scenes/Test_BigBrother.unity");
        }

        [MenuItem("OCP/Build Tank Duel Scene")]
        public static void BuildTankDuel()
        {
            CheckTankSize("IronCurtainTank", 6.86f, 3.6f, 2.26f, 9.53f);
            CheckTankSize("BattlestarTank", 7.5f, 3.6f, 2.4f, 10.8f);
            BuildOrderScene(ScenarioBootstrap.DemoScenario.TankDuel, "Assets/_Project/Scenes/Test_TankDuel.unity");
        }

        [MenuItem("OCP/Build Witness Scene")]
        public static void BuildWitnessScene()
        {
            CheckDroneSize("Witness", 2.5f, 0.5f, 3.5f, 0.8f);
            CheckDroneSize("Retribution", 2.5f, 0.8f, 3.5f, 1.4f);
            CheckSantiagoSize("Santiago", 5f, 3.4f, 2.44f, 16f);
            CheckSharkSize("Shark", 0.35f, 0.21f, 0.11f, 0.22f);
            BuildLargeMapScene("Assets/_Project/Scenes/Test_Witness.unity",
                ScenarioBootstrap.DemoScenario.Witness, LargeMapPresets.CrucibleSize, 20,
                renderVegetation: false);
        }

        [MenuItem("OCP/Build Witness Sovereigns Scene")]
        public static void BuildWitnessSovereignsScene()
        {
            CheckDroneSize("Witness", 2.5f, 0.5f, 3.5f, 0.8f);
            CheckDroneSize("Retribution", 2.5f, 0.8f, 3.5f, 1.4f);
            BuildLargeMapScene("Assets/_Project/Scenes/Test_WitnessSovereigns.unity",
                ScenarioBootstrap.DemoScenario.WitnessSovereigns, LargeMapPresets.CrucibleSize, 20,
                renderVegetation: false);
        }

        static void CheckSantiagoSize(string key, float width, float fuselageWidth, float height, float length)
        {
            var def = RequireFixtureAsset<UnitDef>("Units/" + key);
            if (def.prototypeVehicleShape != PrototypeVehicleShape.Quad)
                throw new InvalidDataException(key + " must use the Quad prototype shape");
            if (def.directMounts.Count != 2 ||
                def.directMounts[0].mountSpot != "right_center" ||
                Mathf.Abs(def.directMounts[0].mountDirectionDeg - 90f) > 0.001f ||
                def.directMounts[1].mountSpot != "left_center" ||
                Mathf.Abs(def.directMounts[1].mountDirectionDeg - 270f) > 0.001f)
                throw new InvalidDataException(key + " needs right/left door mounts at 90/270 deg");
            var root = UnitFactory.SpawnPrototypeVehicle(def, Vector3.zero, key, true, out var mount);
            try
            {
                var hull = root.transform.Find("Hull");
                var bounds = hull.GetComponent<Renderer>().bounds;
                foreach (var part in root.GetComponentsInChildren<MeshRenderer>())
                    bounds.Encapsulate(part.bounds);
                var body = bounds.size;
                if (Mathf.Abs(body.x - width) > 0.06f || body.y <= 0.05f || body.y > height ||
                    body.z < length - 0.3f || body.z > length + 0.05f)
                    throw new InvalidDataException($"{key} body {body:F3}, expected span ~{width}, airframe ~{length}, flat under {height}");
                if (mount == null)
                    throw new InvalidDataException(key + " is missing its door-gun mount");
                // Sample the middle of the hull between the forward and rear spars.
                float halfFuselageWidth = 0f;
                foreach (var vertex in hull.GetComponent<MeshFilter>().sharedMesh.vertices)
                    if (vertex.z >= 0f && vertex.z <= length * 0.2f)
                        halfFuselageWidth = Mathf.Max(halfFuselageWidth, Mathf.Abs(vertex.x));
                float measuredFuselage = 2f * halfFuselageWidth;
                if (Mathf.Abs(measuredFuselage - fuselageWidth) > 0.01f)
                    throw new InvalidDataException($"{key} fuselage {measuredFuselage:F3} m, expected {fuselageWidth} m");
                Debug.Log($"{key} body {body:F3}, fuselage {measuredFuselage:F3} m, door mounts ok");
            }
            finally { Object.DestroyImmediate(root); }
        }

        static void CheckSharkSize(string key, float width, float fuselageWidth, float height, float length)
        {
            var def = RequireFixtureAsset<UnitDef>("Units/" + key);
            if (def.prototypeVehicleShape != PrototypeVehicleShape.BlockyQuad)
                throw new InvalidDataException(key + " must use the BlockyQuad prototype shape");
            if (def.directMounts.Count != 0 || def.weapons.Count > 1 ||
                (def.weapons.Count == 1 && !(def.weapons[0] is PropelledWeaponDef)))
                throw new InvalidDataException(key + " loadout must contain only its terminal warhead");
            if (!def.detonates || def.TerminalWarhead == null)
                throw new InvalidDataException(key + " must detonate its air warhead");
            var root = UnitFactory.SpawnPrototypeVehicle(def, Vector3.zero, key, true, out _);
            try
            {
                var bounds = root.transform.Find("Hull").GetComponent<Renderer>().bounds;
                foreach (var part in root.GetComponentsInChildren<MeshRenderer>())
                    bounds.Encapsulate(part.bounds);
                var body = bounds.size;
                if (Mathf.Abs(body.x - width) > 0.06f || body.y <= 0.01f || body.y > height + 0.06f ||
                    body.z < length - 0.1f || body.z > length + 0.05f)
                    throw new InvalidDataException($"{key} body {body:F3}, expected span ~{width}, airframe ~{length}, flat under {height}");
                var mesh = root.transform.Find("Hull").GetComponent<MeshFilter>().sharedMesh;
                var vertices = mesh.vertices;
                var normals = mesh.normals;
                foreach (int side in new[] { -1, 1 })
                foreach (int end in new[] { -1, 1 })
                {
                    var corner = new Vector3(side * fuselageWidth * 0.5f, height * 0.9f, end * length * 0.5f);
                    bool hasFlatRoofCorner = false;
                    for (int i = 0; i < vertices.Length; i++)
                        if ((vertices[i] - corner).sqrMagnitude < 0.000001f && normals[i].y > 0.99f)
                        {
                            hasFlatRoofCorner = true;
                            break;
                        }
                    if (!hasFlatRoofCorner)
                        throw new InvalidDataException($"{key} is missing a square fuselage corner at {corner:F3}");
                }
                Debug.Log($"{key} body {body:F3}, micro quad ok");
            }
            finally { Object.DestroyImmediate(root); }
        }

        static void CheckDroneSize(string key, float width, float height, float length, float rocket)
        {
            var def = RequireFixtureAsset<UnitDef>("Units/" + key);
            if (def.prototypeVehicleShape != PrototypeVehicleShape.DeltaDrone)
                throw new InvalidDataException(key + " must use the DeltaDrone prototype shape");
            var root = UnitFactory.SpawnPrototypeVehicle(def, Vector3.zero, key, true, out var mount);
            try
            {
                var bounds = root.transform.Find("Hull").GetComponent<Renderer>().bounds;
                foreach (var part in root.GetComponentsInChildren<MeshRenderer>())
                    if (part.transform != mount) bounds.Encapsulate(part.bounds);
                var body = bounds.size;
                if (Mathf.Abs(body.x - width) > 0.06f || body.y <= 0.05f || body.y > height ||
                    body.z < length - 0.3f || body.z > length + 0.05f)
                    throw new InvalidDataException($"{key} body {body:F3}, expected span ~{width}, airframe ~{length}, flat under {height}");
                var nozzle = mount.GetComponent<Renderer>().bounds;
                if (nozzle.size.z < rocket * 0.9f)
                    throw new InvalidDataException($"{key} rocket {nozzle.size.z:F3}, expected at least {rocket * 0.9f:F3}");
                Debug.Log($"{key} body {body:F3}, rocket {nozzle.size.z:F3} m");
            }
            finally { Object.DestroyImmediate(root); }
        }

        static void CheckTankSize(string key, float length, float width, float height, float overall)
        {
            var def = RequireFixtureAsset<UnitDef>("Units/" + key);
            var root = UnitFactory.SpawnPrototypeVehicle(def, Vector3.zero, key, true, out var mount);
            try
            {
                var roof = mount.Find("Browning Pulsar");
                if (roof == null || roof.Find("Gun") == null || def.directMounts[1].freeTraverseDeg != 360f)
                    throw new InvalidDataException(key + " requires a full-traverse Browning");
                // The tank cards measure the vehicle up to the turret roof.
                var bounds = root.transform.Find("Hull").GetComponent<Renderer>().bounds;
                foreach (var part in root.GetComponentsInChildren<MeshRenderer>())
                    if (part.transform != mount.GetChild(0) && !part.transform.IsChildOf(roof)) bounds.Encapsulate(part.bounds);
                var body = bounds.size;
                bounds.Encapsulate(mount.GetChild(0).GetComponent<Renderer>().bounds);
                if ((body - new Vector3(width, height, length)).magnitude > 0.001f ||
                    Mathf.Abs(bounds.size.z - overall) > 0.001f)
                    throw new InvalidDataException($"{key} body {body:F3}, overall {bounds.size.z:F3}");
                Debug.Log($"{key} body {body:F3}, overall {bounds.size.z:F3} m");
            }
            finally { Object.DestroyImmediate(root); }
        }

        [MenuItem("OCP/Build Strategic Symbols Scene")]
        public static void BuildStrategicSymbolsScene() =>
            BuildOrderScene(ScenarioBootstrap.DemoScenario.StrategicSymbols, "Assets/_Project/Scenes/Test_StrategicSymbols.unity");

        static void BuildOrderScene(ScenarioBootstrap.DemoScenario scenario = ScenarioBootstrap.DemoScenario.OrderQueue,
            string scenePath = "Assets/_Project/Scenes/Test_OrderQueue.unity", int size = 400)
        {
            bool range = scenario == ScenarioBootstrap.DemoScenario.GroundburstTest;
            bool fixture = scenario != ScenarioBootstrap.DemoScenario.OrderQueue;
            if (range) size = CombatTestPlan.RangeSize;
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
            driver.infantryDef = RequireFixtureAsset<UnitDef>("Units/Grunt");
            driver.buggyDef = RequireFixtureAsset<UnitDef>("Units/PulsarBuggy");
            driver.tankDef = RequireFixtureAsset<UnitDef>("Units/IronCurtainTank");
            bool mech = scenario == ScenarioBootstrap.DemoScenario.BigBrother;
            if (mech) driver.bigBrotherDef = RequireFixtureAsset<UnitDef>("Units/BigBrother");
            bool duel = scenario == ScenarioBootstrap.DemoScenario.TankDuel;
            if (duel) driver.battlestarDef = RequireFixtureAsset<UnitDef>("Units/BattlestarTank");
            bool symbols = scenario == ScenarioBootstrap.DemoScenario.StrategicSymbols;
            bool sprint = scenario == ScenarioBootstrap.DemoScenario.InfantrySprint;
            bool wounds = scenario == ScenarioBootstrap.DemoScenario.WoundStatus;
            if (symbols) driver.santiagoDef = RequireFixtureAsset<UnitDef>("Units/Santiago");
            if (range)
            {
                driver.mortarDef = RequireFixtureAsset<UnitDef>("Units/SubOrbitalSPG");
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
            rts.focus = duel || mech || symbols || sprint || wounds ? new Vector3(200, 0, 200) : midpoint;
            rts.pitch = duel ? 48f : fixture ? 72f : 50f;
            rts.distance = mech || wounds ? 24f : sprint ? 65f : duel || symbols ? 95f : range ? 180f : 250f;
            rts.minDistance = 5f;
            rts.maxDistance = symbols ? 1500f : 1000f;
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
                + " walk attack-move/chase/attack-ground onto the tank on Hold Fire;"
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
            driver.infantryDef = RequireFixtureAsset<UnitDef>("Units/Grunt");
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

        static bool TryDelivery(string name, out (float range, float cep, string card, float reload) profile)
        {
            if (name.StartsWith("Mortar60mm")) profile = (3490f, 30f, "60 mm Light Mortar Ground Burst.md", 0f);
            else if (name.StartsWith("Mortar81mm")) profile = (5600f, 60f, "81 mm Medium Mortar Ground Burst.md", 0f);
            else if (name.StartsWith("Mortar120mm")) profile = (7240f, 76f, "120 mm Heavy Mortar Ground Burst.md", 0f);
            else if (name.StartsWith("Shell105mm")) profile = (14000f, 37f, "105 mm Light Howitzer Ground Burst.md", 0f);
            else if (name.StartsWith("Shell155mm")) profile = (22000f, 267f, "155 mm Heavy Howitzer Ground Burst.md", 0f);
            else if (name.StartsWith("Rocket122mm")) profile = (40000f, 300f, null, 15f);
            else if (name.StartsWith("Rocket227mm")) profile = (70000f, 240f, null, 50f);
            else if (name.StartsWith("Rocket300mm")) profile = (70000f, 210f, null, 100f);
            else
            {
                profile = default;
                return false;
            }
            return true;
        }

        static void ApplyDelivery(PropelledWeaponDef weapon,
            (float range, float cep, string card, float reload) profile)
        {
            weapon.maximumRangeM = profile.range;
            weapon.effectiveRangeM = profile.range;
            weapon.maximumCepM = profile.cep;
            weapon.reloadPerTubeS = profile.reload;
            weapon.highArc = weapon.name.StartsWith("Mortar");
            if (profile.card == null)
            {
                weapon.secondsPerShot = profile.reload;
                weapon.sustainedSecondsPerShot = 0f;
                weapon.burstSecondsPerShot = 0f;
                weapon.burstRoundLimit = 0;
                return;
            }

            var path = Path.Combine(Application.dataPath, "../../docs-rts/Weapons/Propelled/Ground Burst", profile.card);
            var lines = File.ReadAllLines(path);
            int maximum = ReadTubeRate(lines, path, "max_rounds_per_minute::");
            int sustained = ReadTubeRate(lines, path, "sustained_rounds_per_minute::");
            if (maximum < sustained)
                throw new InvalidDataException($"{path}: maximum RPM is less than sustained RPM.");
            weapon.secondsPerShot = weapon.sustainedSecondsPerShot = 60f / sustained;
            weapon.burstRoundLimit = maximum / 2;
            weapon.burstSecondsPerShot = weapon.burstRoundLimit > 0 ? 60f / maximum : 0f;
        }

        static int ReadTubeRate(string[] lines, string path, string key)
        {
            int rate = 0;
            foreach (var line in lines)
            {
                if (!line.StartsWith(key, System.StringComparison.Ordinal)) continue;
                if (rate != 0 || !int.TryParse(line.Substring(key.Length).Split('#')[0], out rate) || rate <= 0)
                    throw new InvalidDataException($"{path}: invalid or duplicate {key}");
            }
            if (rate == 0) throw new InvalidDataException($"{path}: missing {key}");
            return rate;
        }

        static void SyncArtilleryDelivery()
        {
            const string folder = "Assets/_Project/Data/Weapons/Explosives";
            foreach (var guid in AssetDatabase.FindAssets("t:PropelledWeaponDef", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var weapon = AssetDatabase.LoadAssetAtPath<PropelledWeaponDef>(path);
                if (!TryDelivery(weapon.name, out var profile) || profile.card == null)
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

        static void ApplyMovement(UnitDef def, GroundMovement movement)
        {
            def.strategicSymbol = movement.StrategicSymbol ?? def.strategicSymbol;
            def.topSpeedForwardMS = movement.Forward;
            def.accelerationForwardMS2 = movement.ForwardAcceleration;
            def.topSpeedReverseMS = movement.Reverse;
            def.accelerationReverseMS2 = movement.ReverseAcceleration;
            def.brakingMS2 = movement.Braking;
        }

        static void EnsureOwa(string assetName, string assetPath, AirMovement movement,
            string flavorText, string designerNotes, float rocketM, string warheadPath)
        {
            var def = FindOrCreateUnit(assetName, assetPath);
            def.strategicSymbol = movement.StrategicSymbol ?? def.strategicSymbol;
            def.designerNotes = designerNotes;
            def.flavorText = flavorText;
            def.air = true;
            def.naval = false;
            def.unitClass = null;
            def.specializedClass = null;
            def.health = movement.Health;
            def.directArmor = movement.DirectArmor;
            def.blastArmor = movement.BlastArmor;
            def.lengthM = movement.LengthM;
            def.widthM = movement.WidthM;
            def.heightM = movement.HeightM;
            def.gunOverhangM = 0f;
            def.sizeClass = "micro";
            def.locomotionClass = LocomotionClass.Unspecified;
            def.topSpeedForwardMS = movement.TopSpeedMS;
            def.cruiseSpeedMS = movement.TopSpeedMS;
            def.accelerationForwardMS2 = movement.ForwardAcceleration;
            def.topSpeedReverseMS = 0f;
            def.accelerationReverseMS2 = 0f;
            def.brakingMS2 = movement.Braking;
            def.turnRadiusM = movement.TurnRadiusM;
            def.rotationDegS = movement.RotationDegS;
            def.reverseMoveDistanceM = 0f;
            def.airMovementClass = movement.AirClass;
            def.maximumHeightM = movement.MaxHeightM;
            def.minimumSpeedForwardMS = movement.MinSpeedMS;
            def.secondsToTopSpeed = movement.TopSpeedMS / movement.ForwardAcceleration;
            def.secondsToBrake = movement.TopSpeedMS / movement.Braking;
            def.takeoffAssist = movement.TakeoffAssist;
            def.minimumLandingDistanceM = movement.MinLandM;
            def.minimumTakeoffDistanceM = movement.MinTakeoffM;
            def.minimumFlightHeightM = movement.MinFlightM;
            def.detonates = movement.Detonates;
            var payload = AssetDatabase.LoadAssetAtPath<PropelledWeaponDef>(warheadPath);
            def.airWarhead = null;
            def.preferredHeight = "Medium";
            def.engageMode = "ExplicitOnly";
            def.hardpoints = 0;
            def.gravityBombCapable = false;
            def.standardDetection = 0f;
            def.standardSignature = 1f;
            def.emDetection = 0f;
            def.emSignature = 1f;
            def.commsRangeM = 1f;
            def.commsDirectional = false;
            def.wings = movement.Wings ? "true" : "false";
            def.stallSpeedMS = movement.StallSpeedMS;
            def.internalSpots = null;
            def.externalSpots = null;
            def.carryValue = null;
            def.weapons = new System.Collections.Generic.List<WeaponDef> { payload };
            def.projectileAmmoCapacity = new System.Collections.Generic.List<int>();
            def.directMounts = new System.Collections.Generic.List<DirectWeaponMount>();
            def.abilities = new System.Collections.Generic.List<UnitAbility>();
            def.vision = new System.Collections.Generic.List<VisionWindow>();
            def.prototypeVehicleShape = PrototypeVehicleShape.DeltaDrone;
            def.angularTurret = false;
            def.prototypeBarrelLengthM = rocketM;
            def.prototypeVehicleTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VehicleTexturePath);
            def.billboard = null;
            def.billboardRear = null;
            def.billboardKneelFront = null;
            def.billboardKneelRear = null;
            def.turretBillboard = null;
            EditorUtility.SetDirty(def);
        }

        // Shooting Santiago stats mirror Units/Air/Shooting Santiago.md.
        // Quad-plus gunship: 2x Asteroid Belt door guns (right 90d, left 270d,
        // 90d traverse, -60..30 elevation). Card internal_spots:: 1 stays null until
        // the capacity/hardpoint system
        // lands; the 6-bomb load is explicitly later per the card.
        static void EnsureSantiago(AirMovement movement)
        {
            var def = FindOrCreateUnit("Santiago", "Assets/_Project/Data/Units/Santiago.asset");
            def.strategicSymbol = movement.StrategicSymbol ?? def.strategicSymbol;
            def.designerNotes = "High speed stealth hovercraft gunship. 2x Asteroid Belt door guns; bomb load later.";
            def.flavorText = "Bonnie plans a party. *Cocks chaingun*";
            def.air = true;
            def.naval = false;
            def.unitClass = null;
            def.specializedClass = null;
            def.health = movement.Health;
            def.directArmor = movement.DirectArmor;
            def.blastArmor = movement.BlastArmor;
            def.lengthM = movement.LengthM;
            def.widthM = movement.WidthM;
            def.heightM = movement.HeightM;
            def.gunOverhangM = 0f;
            def.sizeClass = "medium";
            def.locomotionClass = LocomotionClass.Unspecified;
            def.topSpeedForwardMS = movement.TopSpeedMS;
            def.cruiseSpeedMS = movement.TopSpeedMS;
            def.accelerationForwardMS2 = movement.ForwardAcceleration;
            def.topSpeedReverseMS = movement.TopSpeedMS;
            def.accelerationReverseMS2 = movement.ForwardAcceleration;
            def.brakingMS2 = movement.Braking;
            def.turnRadiusM = movement.TurnRadiusM;
            def.rotationDegS = movement.RotationDegS;
            def.reverseMoveDistanceM = 0f;
            def.airMovementClass = movement.AirClass;
            def.maximumHeightM = movement.MaxHeightM;
            def.minimumSpeedForwardMS = movement.MinSpeedMS;
            def.secondsToTopSpeed = movement.TopSpeedMS / movement.ForwardAcceleration;
            def.secondsToBrake = movement.TopSpeedMS / movement.Braking;
            def.takeoffAssist = movement.TakeoffAssist;
            def.minimumLandingDistanceM = movement.MinLandM;
            def.minimumTakeoffDistanceM = movement.MinTakeoffM;
            def.minimumFlightHeightM = movement.MinFlightM;
            def.detonates = movement.Detonates;
            def.preferredHeight = "Medium";
            def.hardpoints = 0;
            def.gravityBombCapable = false;
            def.standardDetection = 0f;
            def.standardSignature = 1f;
            def.emDetection = 0f;
            def.emSignature = 1f;
            def.commsRangeM = 1f;
            def.commsDirectional = false;
            def.wings = movement.Wings ? "true" : "false";
            def.stallSpeedMS = movement.StallSpeedMS;
            def.internalSpots = null;
            def.externalSpots = null;
            def.carryValue = null;
            def.weapons = new System.Collections.Generic.List<WeaponDef>
                { EnsureAsteroidBelt(), EnsureAsteroidBelt() };
            def.projectileAmmoCapacity = new System.Collections.Generic.List<int>();
            def.directMounts = new System.Collections.Generic.List<DirectWeaponMount>
            {
                Mount("right_center", 90f, 45f, -60f, 30f, 45f, 0.1f, 90f),
                Mount("left_center", 90f, 45f, -60f, 30f, 45f, 0.1f, 270f)
            };
            def.abilities = new System.Collections.Generic.List<UnitAbility>();
            def.vision = new System.Collections.Generic.List<VisionWindow>();
            def.visionDegRight = 0f;
            def.visionDegLeft = 0f;
            def.prototypeVehicleShape = PrototypeVehicleShape.Quad;
            def.angularTurret = false;
            def.prototypeBarrelLengthM = 0f;
            def.prototypeVehicleTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VehicleTexturePath);
            def.billboard = null;
            def.billboardRear = null;
            def.billboardKneelFront = null;
            def.billboardKneelRear = null;
            def.turretBillboard = null;
            EditorUtility.SetDirty(def);
        }

        // Shark stats mirror Units/Basic/Shark, Tiger Shark, s-UAS and OWA.md.
        // Micro quad-plus OWA: no guns, detonates with the Small Shaped
        // Charge directional warhead (1 m forward reach, 29 HP cap). The
        // The micro quad has a rectangular center and four spars.
        static void EnsureShark(AirMovement movement)
        {
            var def = FindOrCreateUnit("Shark", "Assets/_Project/Data/Units/Shark.asset");
            def.strategicSymbol = movement.StrategicSymbol ?? def.strategicSymbol;
            def.designerNotes = "Tiger Shark carries an armor piercing warhead. Very fragile (defense is being small/fast), loud and easy to spot.";
            def.flavorText = "You don't like how common these are? I have bad news about your world.";
            def.air = true;
            def.naval = false;
            def.unitClass = null;
            def.specializedClass = null;
            def.health = movement.Health;
            def.directArmor = movement.DirectArmor;
            def.blastArmor = movement.BlastArmor;
            def.lengthM = movement.LengthM;
            def.widthM = movement.WidthM;
            def.heightM = movement.HeightM;
            def.gunOverhangM = 0f;
            def.sizeClass = "micro";
            def.locomotionClass = LocomotionClass.Unspecified;
            def.topSpeedForwardMS = movement.TopSpeedMS;
            def.cruiseSpeedMS = movement.TopSpeedMS;
            def.accelerationForwardMS2 = movement.ForwardAcceleration;
            def.topSpeedReverseMS = 0f;
            def.accelerationReverseMS2 = 0f;
            def.brakingMS2 = movement.Braking;
            def.turnRadiusM = movement.TurnRadiusM;
            def.rotationDegS = movement.RotationDegS;
            def.reverseMoveDistanceM = 0f;
            def.airMovementClass = movement.AirClass;
            def.maximumHeightM = movement.MaxHeightM;
            def.minimumSpeedForwardMS = movement.MinSpeedMS;
            def.secondsToTopSpeed = movement.TopSpeedMS / movement.ForwardAcceleration;
            def.secondsToBrake = movement.TopSpeedMS / movement.Braking;
            def.takeoffAssist = movement.TakeoffAssist;
            def.minimumLandingDistanceM = movement.MinLandM;
            def.minimumTakeoffDistanceM = movement.MinTakeoffM;
            def.minimumFlightHeightM = movement.MinFlightM;
            def.detonates = movement.Detonates;
            var payload = AssetDatabase.LoadAssetAtPath<PropelledWeaponDef>(
                "Assets/_Project/Data/Weapons/Explosives/SmallShapedCharge.asset");
            def.airWarhead = null;
            def.preferredHeight = "Low";
            def.engageMode = "ExplicitOnly";
            def.hardpoints = 0;
            def.gravityBombCapable = false;
            def.standardDetection = 0f;
            def.standardSignature = 1f;
            def.emDetection = 0f;
            def.emSignature = 1f;
            def.commsRangeM = 1f;
            def.commsDirectional = false;
            def.wings = movement.Wings ? "true" : "false";
            def.stallSpeedMS = movement.StallSpeedMS;
            def.internalSpots = null;
            def.externalSpots = null;
            def.carryValue = null;
            def.weapons = new System.Collections.Generic.List<WeaponDef> { payload };
            def.projectileAmmoCapacity = new System.Collections.Generic.List<int>();
            def.directMounts = new System.Collections.Generic.List<DirectWeaponMount>();
            def.abilities = new System.Collections.Generic.List<UnitAbility>();
            def.vision = new System.Collections.Generic.List<VisionWindow>();
            def.visionDegRight = 0f;
            def.visionDegLeft = 0f;
            def.prototypeVehicleShape = PrototypeVehicleShape.BlockyQuad;
            def.angularTurret = false;
            def.prototypeBarrelLengthM = 0f;
            def.prototypeVehicleTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VehicleTexturePath);
            def.billboard = null;
            def.billboardRear = null;
            def.billboardKneelFront = null;
            def.billboardKneelRear = null;
            def.turretBillboard = null;
            EditorUtility.SetDirty(def);
        }

        [MenuItem("OCP/Sync Unit Defs")]
        public static void SyncUnitDefs()
        {
            var units = Path.GetFullPath(Path.Combine(Application.dataPath, "../../docs-rts/Units"));
            var grunt = GroundMovement.Read(Path.Combine(units, "Basic/Grunt_Infantry_Base.md"));
            var pulsarBuggy = GroundMovement.Read(Path.Combine(units, "Basic/Pulsar Buggy.md"));
            var ironCurtainTank = GroundMovement.Read(Path.Combine(units, "Vehicles/Tank, Iron Curtain.md"));
            var mediumMortarCarrier = GroundMovement.Read(Path.Combine(units, "Basic/Sub-Orbital SPG.md"));

            EnsurePulseRifle();
            EnsureBrowningPulsar();
            EnsureTankCannon();
            EnsureAsteroidBelt();
            EnsureMediumCannon();
            EnsureGrunt(grunt);
            EnsurePulsarBuggy(pulsarBuggy);
            EnsureBigBrother(GroundMovement.Read(Path.Combine(units, "Vehicles/Big Brother.md")));
            EnsureTank(ironCurtainTank, false);
            EnsureTank(GroundMovement.Read(Path.Combine(units, "Vehicles/Tank, Battlestar.md")), true);
            EnsureMediumMortarCarrier(mediumMortarCarrier);
            EnsureOwa("Witness", "Assets/_Project/Data/Units/Witness.asset",
                AirMovement.Read(Path.Combine(units, "Air/Medium OWA, Witness.md")),
                "If you're shooting these down with missiles, you're losing.",
                "Shahed like. No signal signature, but loud and slow. Packs a big punch for a cheap cost! A cheap flying bomb. Not very good at hitting moving targets.",
                0.8f, "Assets/_Project/Data/Weapons/Explosives/Warhead100kg.asset");
            EnsureOwa("Retribution", "Assets/_Project/Data/Units/Retribution.asset",
                AirMovement.Read(Path.Combine(units, "Air/Medium OWA, Retribution.md")),
                "An autonomous cruise missile. A weapon of terror.",
                "Trades warhead size for speed.",
                1.4f, "Assets/_Project/Data/Weapons/Explosives/Warhead50kg.asset");
            EnsureSantiago(AirMovement.Read(Path.Combine(units, "Air/Shooting Santiago.md")));
            EnsureShark(AirMovement.Read(Path.Combine(units, "Basic/Shark, Tiger Shark, s-UAS and OWA.md")));
            SyncArtilleryDelivery();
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
        static void EnsureBigBrother(GroundMovement movement)
        {
            var def = FindOrCreateUnit("BigBrother", "Assets/_Project/Data/Units/BigBrother.asset");
            def.designerNotes = "Like the loading suit from Alien or a suit of power armor.";
            def.flavorText = "An infantry support mech designed to shrug off the light lasers and explosives which terrorize grunts.";
            def.prototypeVehicleShape = PrototypeVehicleShape.Mech;
            def.prototypeVehicleTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VehicleTexturePath);
            def.health = 30000;
            def.directArmor = 8000;
            def.blastArmor = 5000;
            def.widthM = def.lengthM = 1.5f;
            def.heightM = 3f;
            def.sizeClass = "small";
            def.locomotionClass = LocomotionClass.Walker;
            ApplyMovement(def, movement);
            def.cruiseSpeedMS = movement.Forward;
            def.turnRadiusM = def.reverseMoveDistanceM = 0f;
            def.rotationDegS = 90f;
            def.standardSignature = def.emSignature = def.commsRangeM = 1;
            def.standardDetection = def.emDetection = 0;
            def.visionDegLeft = def.visionDegRight = 0f;
            def.vision.Clear();
            def.weapons = new System.Collections.Generic.List<WeaponDef> { EnsureAsteroidBelt() };
            def.directMounts = new System.Collections.Generic.List<DirectWeaponMount>
                { Mount("right_center", 45f, 45f, -45f, 45f, 45f, .4f) };
            def.abilities = new System.Collections.Generic.List<UnitAbility>
            {
                new UnitAbility {
                    id = "two_infantry_in_a_trench_coat", displayName = "Two Infantry in a Trench Coat",
                    description = "With advanced folding capabilities, this mech can fit in the travel spot of two infantry."
                }
            };
            EditorUtility.SetDirty(def);
        }

        static UnitDef EnsurePulsarBuggy(GroundMovement movement)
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
            ApplyMovement(def, movement);
            def.cruiseSpeedMS = movement.Forward;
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

        static UnitDef EnsureMediumMortarCarrier(GroundMovement movement)
        {
            var def = FindOrCreateUnit("SubOrbitalSPG",
                "Assets/_Project/Data/Units/SubOrbitalSPG.asset");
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
            ApplyMovement(def, movement);
            def.cruiseSpeedMS = movement.Forward;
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

        static UnitDef EnsureTank(GroundMovement movement, bool battlestar)
        {
            var key = battlestar ? "BattlestarTank" : "IronCurtainTank";
            var def = FindOrCreateUnit(key, "Assets/_Project/Data/Units/" + key + ".asset");
            def.designerNotes = battlestar ? "Designed after the black panther with some benefits from the abrams, leopard, merkava, t-14, type-100 and black panther tank." : "Modeled after the t72b\nIt's a tank. High health, medium speed, high observability, low detection. Long range high power cannon and a short range rapid fire laser. Tracks provide decent performance in rough terrain. Pair with infantry for a classic combo!";
            def.flavorText = battlestar ? "Exquisite mobile protected firepower. Looks like a spaceship inside." : "Mass producible tank. We upgraded the autoloader to an autocrew for when you inevitably lose this. Don't forget to mix with infantry!";
            def.air = false;
            def.naval = false;
            def.unitClass = "vehicle";
            def.specializedClass = "armor";
            def.angularTurret = battlestar;
            def.prototypeVehicleShape = PrototypeVehicleShape.Tank;
            def.prototypeVehicleTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VehicleTexturePath);
            def.health = battlestar ? 200000 : 180000;
            def.directArmor = battlestar ? 17000 : 14000;
            def.blastArmor = battlestar ? 30000 : 24000;
            def.lengthM = battlestar ? 7.5f : 6.86f;
            def.widthM = 3.6f;
            def.heightM = battlestar ? 2.4f : 2.26f;
            def.gunOverhangM = battlestar ? 3.3f : 2.67f;
            def.sizeClass = "medium";
            def.locomotionClass = LocomotionClass.Track;
            ApplyMovement(def, movement);
            def.cruiseSpeedMS = 12f;
            // F-045: the Battlestar pivots its hull in place (card turn_radius_m 0).
            def.turnRadiusM = battlestar ? 0f : 3f;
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
            float minElevation, float maxElevation, float verticalRate, float movingAccuracyReduction,
            float direction = 0f)
        {
            return new DirectWeaponMount
            {
                mountSpot = spot,
                mountDirectionDeg = direction,
                freeTraverseDeg = traverse,
                freeTraverseDegS = traverseRate,
                minElevationDeg = minElevation,
                maxElevationDeg = maxElevation,
                verticalDegS = verticalRate,
                movingAccuracyReduction = movingAccuracyReduction
            };
        }

        static UnitDef EnsureGrunt(GroundMovement movement)
        {
            var def = FindOrCreateUnit("Grunt", "Assets/_Project/Data/Units/Grunt.asset");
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
            ApplyMovement(def, movement);
            def.cruiseSpeedMS = movement.Forward;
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
                    description = "Kneels to 1m after 2s stationary in the open. Stands near a 1m wall and to move; half pace for 1s after standing."
                },
                new UnitAbility
                {
                    id = "sprint",
                    displayName = "Sprint",
                    description = "Every 60s: triple top speed, acceleration and braking for 5s. Cannot fire during Sprint. Autocast on point moves farther than 20m."
                },
                new UnitAbility
                {
                    id = "trench_rat",
                    displayName = "Trench Rat",
                    description = "Climbs at up to 1 m/s vertically. Idle exposes 36 cm above the rim. Hold Fire and Quiet Move along the trench lower the unit to the floor. Attack Move checks for a clear shot before leaving."
                },
                new UnitAbility
                {
                    id = "own_weapon_protection",
                    displayName = "You Dare Use My Own Weapon Against Me?",
                    description = "Subtract 20 HP from rolled Pulse Rifle damage before elevation and other damage multipliers.",
                    resistedWeapon = (DirectWeaponDef)def.weapons[0],
                    damageReduction = 20000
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
