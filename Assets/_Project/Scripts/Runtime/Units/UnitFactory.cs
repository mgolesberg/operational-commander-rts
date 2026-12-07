using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    // Builds a unit's battlefield model from its UnitDef: root at ground
    // level, billboard plates sized from the def, one YawBillboard on the
    // root, Unit, and a root box collider for hover/click. Units with
    // turretBillboard (tanks) stack a second plate above the hull. The
    // hull plate carries front + rear views (rear null reuses front)
    // plus optional kneel views; the driver locks the view to sim yaw
    // and reports kneeling, so the fixed plates show the side facing
    // the camera. Replaces hand-made prefabs: defs + art are truth.
    public static class UnitFactory
    {
        static readonly Dictionary<Texture2D, Material> materials =
            new Dictionary<Texture2D, Material>();
        static readonly Dictionary<Texture2D, Material> blockMaterials =
            new Dictionary<Texture2D, Material>();
        static Mesh blockMesh;
        static Material playerPanel;
        static Material opponentPanel;

        public static GameObject Spawn(UnitDef def, Vector3 position, string name)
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
            if (blockMesh == null)
                blockMesh = PrototypeVehicleGeometry.BuildInfantryBox();
            var body = new GameObject("Textured hull");
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
            body.transform.localScale = size;
            body.AddComponent<MeshFilter>().sharedMesh = blockMesh;
            var front = BlockMaterial(def.billboard);
            body.AddComponent<MeshRenderer>().sharedMaterials = new[] { front, TeamPanelMaterial(friendly) };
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
            return root;
        }

        static Material TeamPanelMaterial(bool friendly)
        {
            if (playerPanel == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                playerPanel = new Material(shader) { color = new Color(0.10f, 0.33f, 0.92f) };
                opponentPanel = new Material(shader) { color = new Color(0.87f, 0.13f, 0.10f) };
            }
            return friendly ? playerPanel : opponentPanel;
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
            if (def.health > 0f)
                unit.maxHealth = def.health;
            return root;
        }

        static Material BlockMaterial(Texture2D texture)
        {
            if (blockMaterials.TryGetValue(texture, out var material))
                return material;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            material = new Material(shader) { mainTexture = texture };
            blockMaterials.Add(texture, material);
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
