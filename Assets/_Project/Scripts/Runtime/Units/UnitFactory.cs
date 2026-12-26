using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    // Battlefield views use the authored 3D geometry. The comparison scene also has a billboard reference.
    public static class UnitFactory
    {
        static readonly Dictionary<Texture2D, Material> materials =
            new Dictionary<Texture2D, Material>();
        static readonly Dictionary<Texture2D, Material> blockMaterials =
            new Dictionary<Texture2D, Material>();
        static Mesh blockMesh;
        static Mesh infantryBody;
        static Mesh infantryLeg, infantryShin;
        static Mesh infantryKneelingBody;
        static Mesh infantryKneelingLower;
        static Material rubber;
        static Material untextured;
        static Material hubs;
        static Material glass;
        static readonly Dictionary<UnitDef, Mesh> runningGear = new();
        static Material playerPanel;
        static Material opponentPanel;
        static TeamColor lastFriendly;
        static TeamColor lastEnemy;

        public static GameObject Spawn(UnitDef def, Vector3 position, string name, bool friendly = true) =>
            Spawn(def, position, name, friendly, out _);

        public static GameObject Spawn(UnitDef def, Vector3 position, string name, bool friendly, out Transform mount)
        {
            if (def.prototypeVehicleShape != PrototypeVehicleShape.None)
                return SpawnPrototypeVehicle(def, position, name, friendly, out mount);
            mount = null;
            return def.Locomotion == LocomotionClass.Leg
                ? SpawnInfantry(def, position, name, friendly)
                : SpawnTexturedBlock(def, position, name, friendly);
        }

        public static GameObject SpawnBillboard(UnitDef def, Vector3 position, string name)
        {
            var width = Mathf.Max(0.5f, Mathf.Max(def.lengthM, def.widthM));
            var height = Mathf.Max(0.5f, def.heightM);
            var root = CreateRoot(def, position, name, new Vector3(width, height, 2f));
            var rear = def.billboardRear != null ? def.billboardRear : def.billboard;
            var hullFront = AddPlate(root.transform, def.billboard, rear,
                width, height, 0f, height / 2f, "Hull");
            if (def.turretBillboard != null)
            {
                var turretWidth = width * 0.55f;
                var aspect = (float)def.turretBillboard.height / def.turretBillboard.width;
                // Ring height is a guess until the art is seen in scene.
                AddPlate(root.transform, def.turretBillboard, def.turretBillboard,
                    turretWidth, turretWidth * aspect, 0.02f, height * 0.7f, "Turret");
            }
            var billboard = root.AddComponent<YawBillboard>();
            var hullBack = hullFront.transform.GetChild(0).GetComponent<MeshRenderer>();
            var kneelFrontTex = def.billboardKneelFront != null ? def.billboardKneelFront : def.billboard;
            var kneelRearTex = def.billboardKneelRear != null ? def.billboardKneelRear : kneelFrontTex;
            billboard.Setup(PlateMaterial(def.billboard), PlateMaterial(rear),
                PlateMaterial(kneelFrontTex), PlateMaterial(kneelRearTex),
                hullFront.GetComponent<MeshRenderer>(), hullBack);
            return root;
        }

        public static GameObject SpawnTexturedBlock(UnitDef def, Vector3 position, string name, bool friendly)
        {
            var size = new Vector3(Mathf.Max(0.5f, def.widthM), Mathf.Max(0.5f, def.heightM),
                Mathf.Max(0.5f, def.lengthM));
            var root = CreateRoot(def, position, name, size);
            if (blockMesh == null) blockMesh = PrototypeVehicleGeometry.BuildInfantryBox();
            var body = AddMesh(root.transform, "Textured hull", blockMesh,
                new[] { BlockMaterial(def.billboard), TeamPanelMaterial(friendly) });
            body.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
            body.localScale = size;
            return root;
        }

        static void InfantryArms(Transform parent, Material uniform, float height, float forward, Transform[] arms = null, Transform[] elbows = null)
        {
            if (blockMesh == null) blockMesh = PrototypeVehicleGeometry.BuildInfantryBox();

            var cloth = new[] { uniform };
            for (int i = 0; i < 2; i++)
            {
                string side = i == 0 ? "Left " : "Right ";
                var shoulder = new GameObject(side + "shoulder").transform;
                shoulder.SetParent(parent, false);
                shoulder.localPosition = new Vector3(i == 0 ? -.41f : .41f, height, forward);
                if (arms != null) arms[i] = shoulder;
                var sleeve = AddMesh(shoulder, "Upper arm", blockMesh, cloth);
                sleeve.localPosition = Vector3.down * .112f;
                sleeve.localScale = new Vector3(.17f,.25f,.22f);
                var elbow = new GameObject(side + "elbow").transform;
                if (elbows != null) elbows[i] = elbow;
                elbow.SetParent(shoulder, false);
                elbow.localPosition = Vector3.down * .225f;
                elbow.localRotation = Quaternion.Euler(i == 0 ? -60f : -90f,0,0);
                var lower = AddMesh(elbow, i == 0 ? "Forearm" : "Laser receiver", blockMesh, cloth);
                lower.localPosition = Vector3.down * .12f;
                lower.localScale = new Vector3(.14f,.26f,.16f);
                if (i == 0) continue;
                var metal = new[] { BlockMaterial(null) };
                var barrel = AddMesh(elbow, "Laser barrel", blockMesh, metal);
                barrel.localPosition = Vector3.down * .37f;
                barrel.localScale = new Vector3(.075f,.29f,.085f);
                var muzzle = AddMesh(elbow, "Laser muzzle", blockMesh, cloth);
                muzzle.localPosition = Vector3.down * .51f;
                muzzle.localScale = new Vector3(.1f,.06f,.11f);
            }
        }

        public static GameObject SpawnInfantry(UnitDef def, Vector3 position, string name, bool friendly)
        {
            var size = new Vector3(Mathf.Max(0.5f, def.widthM), Mathf.Max(0.5f, def.heightM),
                Mathf.Max(0.5f, def.lengthM));
            var root = CreateRoot(def, position, name, size);
            if (infantryBody == null) infantryBody = PrototypeVehicleGeometry.BuildInfantryBody();
            if (infantryShin == null) infantryShin = PrototypeVehicleGeometry.BuildInfantryShin();
            if (infantryLeg == null) infantryLeg = PrototypeVehicleGeometry.BuildInfantryLeg();
            if (infantryKneelingBody == null) infantryKneelingBody = PrototypeVehicleGeometry.BuildInfantryKneelingBody();
            if (infantryKneelingLower == null) infantryKneelingLower = PrototypeVehicleGeometry.BuildInfantryKneelingLower();
            var body = new GameObject("Infantry model").transform;
            body.SetParent(root.transform, false);
            body.localScale = size;
            var uniform = BlockMaterial(def.prototypeVehicleTexture != null ? def.prototypeVehicleTexture : def.billboard);
            var panels = TeamPanelMaterial(friendly);
            var standing = new GameObject("Standing pose").transform;
            standing.SetParent(body, false);
            AddMesh(standing, "Helmet and uniform", infantryBody, new[] { uniform, panels });
            var knees = new Transform[2];
            var legs = new Transform[2];
            for (int i = 0; i < legs.Length; i++)
            {
                legs[i] = AddMesh(standing, i == 0 ? "Left leg" : "Right leg", infantryLeg, new[] { uniform });
                legs[i].localPosition = new Vector3(i == 0 ? -0.17f : 0.17f, 0.46f, 0f);
                knees[i] = AddMesh(legs[i], i == 0 ? "Left knee" : "Right knee", infantryShin, new[] { uniform });
                knees[i].localPosition = Vector3.down * .23f;
            }
            var kneeling = new GameObject("Kneeling pose").transform;
            kneeling.SetParent(body, false);
            AddMesh(kneeling, "Kneeling helmet and uniform", infantryKneelingBody, new[] { uniform, panels });
            AddMesh(kneeling, "Kneeling legs", infantryKneelingLower, new[] { uniform });
            kneeling.gameObject.SetActive(false);
            var locomotion = body.gameObject.AddComponent<UnitLocomotionView>();
            var shoulders = new Transform[2];
            var elbows = new Transform[2];
            InfantryArms(standing, uniform, .78f, 0f, shoulders, elbows);
            InfantryArms(kneeling, uniform, .37f, .03f);
            locomotion.SetInfantryJoints(knees, shoulders, elbows);
            locomotion.SetLegs(legs, size.y);
            locomotion.SetPoses(standing.gameObject, kneeling.gameObject);
            return root;
        }

        public static GameObject SpawnPrototypeVehicle(UnitDef def, Vector3 position, string name,
            bool friendly, out Transform mount)
        {
            var geometry = PrototypeVehicleGeometry.For(def);
            var size = new Vector3(def.widthM, def.heightM, def.lengthM);
            var root = CreateRoot(def, position, name, size);
            var texture = BlockMaterial(def.prototypeVehicleTexture != null ? def.prototypeVehicleTexture : def.billboard);
            var panels = TeamPanelMaterial(friendly);
            var hull = new GameObject("Hull");
            hull.transform.SetParent(root.transform, false);
            hull.AddComponent<MeshFilter>().sharedMesh = geometry.hull;
            hull.AddComponent<MeshRenderer>().sharedMaterials = new[] { texture, panels };
            mount = new GameObject("Weapon mount").transform;
            mount.SetParent(root.transform, false);
            mount.localPosition = geometry.mountOffset;
            mount.gameObject.AddComponent<MeshFilter>().sharedMesh = geometry.mount;
            mount.gameObject.AddComponent<MeshRenderer>().sharedMaterial = texture;
            if (geometry.barrel != null)
            {
                var barrel = new GameObject("Barrel");
                barrel.transform.SetParent(mount, false);
                barrel.transform.localPosition = geometry.barrelOffset;
                barrel.AddComponent<MeshFilter>().sharedMesh = geometry.barrel;
                barrel.AddComponent<MeshRenderer>().sharedMaterial = texture;
            }
            if (rubber == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                rubber = new Material(shader) { color = new Color(0.085f, 0.088f, 0.083f) };
                hubs = new Material(shader) { color = new Color(0.36f, 0.38f, 0.35f) };
                glass = new Material(shader) { color = new Color(0.11f, 0.20f, 0.23f) };
            }
            if (geometry.leg != null)
            {
                var legs = new Transform[2];
                for (int i = 0; i < legs.Length; i++)
                {
                    legs[i] = AddMesh(root.transform, i == 0 ? "Left leg" : "Right leg", geometry.leg, new[] { texture });
                    legs[i].localPosition = new Vector3((i == 0 ? -.21f : .21f) * size.x, .41f * size.y, 0);
                }
                var standing = new GameObject("Standing mech").transform;
                standing.SetParent(root.transform, false);
                hull.transform.SetParent(standing, false);
                mount.SetParent(standing, false);
                foreach (var leg in legs) leg.SetParent(standing, false);
                AddMesh(standing, "Visor", geometry.windscreen, new[] { glass });
                var folded = AddMesh(root.transform, "Folded mech", geometry.folded, new[] { texture, panels });
                folded.gameObject.SetActive(false);
                var gait = root.AddComponent<UnitLocomotionView>();
                gait.SetLegs(legs, size.y);
                gait.SetPoses(standing.gameObject, folded.gameObject, 1f);
            }
            else if (!def.air)
                AddRunningGear(root.transform, def, size);
            if (geometry.deckDetails != null)
                AddMesh(root.transform, "Deck vents and stowage", geometry.deckDetails, new[] { hubs });
            if (geometry.roofMount != null)
            {
                var roof = AddMesh(mount, "Browning Pulsar", geometry.roofMount, new[] { rubber });
                roof.localPosition = geometry.roofOffset;
                AddMesh(roof, "Gun", geometry.roofGun, new[] { rubber }).localPosition = PrototypeVehicleGeometry.RoofGunPivot;
            }
            if (geometry.windscreen != null && geometry.leg == null)
                AddMesh(root.transform, "Windscreen", geometry.windscreen, new[] { glass });
            return root;
        }

        // Yaw is a world heading, while elevation is relative to the pedestal.
        public static void PoseBrowning(Transform gun, float headingDegrees, float elevationDegrees)
        {
            gun.parent.rotation = Quaternion.Euler(0, headingDegrees, 0);
            gun.localRotation = Quaternion.Euler(-elevationDegrees, 0, 0);
        }

        static void AddRunningGear(Transform root, UnitDef def, Vector3 size)
        {
            bool wheeled = def.prototypeVehicleShape == PrototypeVehicleShape.Buggy;
            float radius = Mathf.Min(size.y * (wheeled ? 0.25f : 0.20f), size.z * 0.20f);
            float halfStraight = wheeled ? 0f : size.z * 0.46f - radius;
            float width = size.x * (wheeled ? 0.20f : 0.23f);
            if (!runningGear.TryGetValue(def, out var mesh) || mesh == null)
            {
                mesh = PrototypeVehicleGeometry.BuildRunningGear(wheeled ? "Tire and hub" : "Track and road wheels",
                    radius, halfStraight, width, wheeled ? 1 : 5);
                runningGear[def] = mesh;
            }
            var materials = new[] { rubber, hubs };
            var steering = wheeled ? new Transform[4] : null;
            var wheels = wheeled ? new Transform[4] : null;
            for (int side = 0; side < 2; side++)
            {
                float x = (size.x - width * 1.14f) * (side == 0 ? -0.5f : 0.5f);
                string sideName = side == 0 ? "Left" : "Right";
                if (!wheeled)
                {
                    var track = AddMesh(root, sideName + " track", mesh, materials);
                    track.localPosition = new Vector3(x, radius, 0f);
                    continue;
                }
                for (int axle = 0; axle < 2; axle++)
                {
                    int index = side * 2 + axle;
                    string name = sideName + (axle == 0 ? " front" : " rear");
                    var pivot = new GameObject(name + " steering pivot").transform;
                    pivot.SetParent(root, false);
                    pivot.localPosition = new Vector3(x, radius, size.z * (axle == 0 ? 0.32f : -0.34f));
                    steering[index] = pivot;
                    wheels[index] = AddMesh(pivot, name + " wheel", mesh, materials);
                }
            }
            if (wheeled)
                root.gameObject.AddComponent<UnitLocomotionView>().SetWheels(steering, wheels, radius);
        }

        static Transform AddMesh(Transform parent, string name, Mesh mesh, Material[] materials)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            part.AddComponent<MeshRenderer>().sharedMaterials = materials;
            return part.transform;
        }

        static Material TeamPanelMaterial(bool friendly)
        {
            if (playerPanel == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                playerPanel = new Material(shader) { color = TeamColorPalette.Get(lastFriendly = GameSettings.friendlyTeamColor) };
                opponentPanel = new Material(shader) { color = TeamColorPalette.Get(lastEnemy = GameSettings.enemyTeamColor) };
            }
            UpdateTeamPanelColors();
            return friendly ? playerPanel : opponentPanel;
        }

        internal static void UpdateTeamPanelColors()
        {
            if (playerPanel == null)
                return;
            if (lastFriendly != GameSettings.friendlyTeamColor)
                playerPanel.color = TeamColorPalette.Get(lastFriendly = GameSettings.friendlyTeamColor);
            if (lastEnemy != GameSettings.enemyTeamColor)
                opponentPanel.color = TeamColorPalette.Get(lastEnemy = GameSettings.enemyTeamColor);
        }

        static GameObject CreateRoot(UnitDef def, Vector3 position, string name, Vector3 size)
        {
            var root = new GameObject(name);
            root.transform.position = position;
            var collider = root.AddComponent<BoxCollider>();
            collider.size = size;
            collider.center = new Vector3(0f, size.y / 2f, 0f);
            var unit = root.AddComponent<Unit>();
            unit.def = def;
            return root;
        }

        static Material BlockMaterial(Texture2D texture)
        {
            if (texture == null)
            {
                if (untextured == null)
                    untextured = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                return untextured;
            }
            if (blockMaterials.TryGetValue(texture, out var material) && material != null)
                return material;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            material = new Material(shader) { mainTexture = texture };
            blockMaterials[texture] = material;
            return material;
        }

        // Front quad + back-to-back twin (stock transparent shaders are
        // single-sided). Plate colliders are stripped: the root box is the
        // only collider, so hover/click always reach Unit. Returns the
        // front quad; the twin hangs off its first child slot.
        static GameObject AddPlate(Transform parent, Texture2D frontTexture, Texture2D rearTexture,
            float width, float height, float z, float y, string name)
        {
            var front = GameObject.CreatePrimitive(PrimitiveType.Quad);
            front.name = name;
            front.transform.SetParent(parent, false);
            front.transform.localPosition = new Vector3(0f, y, z);
            front.transform.localScale = new Vector3(width, height, 1f);
            front.GetComponent<MeshRenderer>().sharedMaterial = PlateMaterial(frontTexture);
            Object.Destroy(front.GetComponent<Collider>());
            var back = GameObject.CreatePrimitive(PrimitiveType.Quad);
            back.name = name + "Back";
            back.transform.SetParent(front.transform, false);
            back.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            back.GetComponent<MeshRenderer>().sharedMaterial = PlateMaterial(rearTexture);
            Object.Destroy(back.GetComponent<Collider>());
            return front;
        }

        static Material PlateMaterial(Texture2D texture)
        {
            Material material;
            if (materials.TryGetValue(texture, out material))
                return material;
            var shader = Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Unlit/Transparent");
            if (shader == null)
            {
                Debug.LogWarning("OCP: no transparent shader found.");
                return null;
            }
            material = new Material(shader);
            material.mainTexture = texture;
            if (shader.name == "Universal Render Pipeline/Unlit")
            {
                // URP runtime recipe for a transparent surface (mirrors the
                // scene builder's editor-side MakeTransparent).
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetInt("_SrcBlend", 5); // SrcAlpha
                material.SetInt("_DstBlend", 10); // OneMinusSrcAlpha
                material.SetInt("_ZWrite", 0);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.EnableKeyword("_ALPHABLEND_ON");
                material.renderQueue = 3000;
            }
            materials[texture] = material;
            return material;
        }
    }
}
