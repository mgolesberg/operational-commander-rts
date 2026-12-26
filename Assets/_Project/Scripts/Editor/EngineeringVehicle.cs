using System.Linq;
using UnityEditor;
using UnityEngine;

internal static partial class EngineeringVehicle
{
    const string File = "Assets/_Project/Prefabs/Units/EngineeringVehicle.prefab";
    static GameObject root;

    [InitializeOnLoadMethod]
    static void Register()
    {
        EditorApplication.delayCall += () =>
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode) return;
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(File);
            if (!existing || !existing.transform.Find("Blade lift X/Side cheek"))
                Generate(false);
            if (!System.IO.File.Exists(CombatFile)) Generate(true);
            if (!System.IO.File.Exists(CommandFile)) Commander(false);
        };
    }

    static Transform Joint(Transform parent, string name, float x, float y, float z)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = new Vector3(x,y,z);
        return t;
    }

    static Transform Part(Transform parent, string name, Material paint, float x, float y, float z,
        float width, float height, float length, float pitch = 0, bool round = false)
    {
        var obj = GameObject.CreatePrimitive(round ? PrimitiveType.Cylinder : PrimitiveType.Cube);
        Object.DestroyImmediate(obj.GetComponent<Collider>());
        obj.name = name;
        obj.GetComponent<Renderer>().sharedMaterial = paint;
        var t = obj.transform;
        t.SetParent(parent,false);
        t.localPosition = new Vector3(x,y,z);
        t.localScale = new Vector3(width,round ? height/2 : height,length);
        t.localRotation = Quaternion.Euler(pitch,0,0);
        return t;
    }

    static Material Paint(string name, string hex)
    {
        string path = "Assets/_Project/Art/Materials/Engineer" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat) return mat;
        mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        ColorUtility.TryParseHtmlString("#" + hex,out var color);
        mat.color = color;
        AssetDatabase.CreateAsset(mat,path);
        return mat;
    }

    static void ConfigureMetal(Material mat)
    {
        mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Project/Art/Textures/Brushedmetal.jpg");
        mat.color = mat.name == "EngineerSteel" ? new Color(.82f,.86f,.9f) : new Color(.33f,.38f,.43f);
        mat.SetFloat("_Metallic",.68f);
        mat.SetFloat("_Smoothness",.42f);
        EditorUtility.SetDirty(mat);
    }

    static void Sensors(Transform hull, Material team, Material steel, Material dark, Material light)
    {
        Part(hull,"Electronics bay",team,0,2.87f,1.32f,2.7f,.6f,2.35f);
        Part(hull,"Slew mast",steel,0,3.52f,-.65f,.65f,1.96f,.65f,0,true);
        Part(hull,"Scanner",dark,0,3.34f,1.58f,1.4f,.38f,.9f);
        Part(hull,"Lidar",light,0,3.58f,1.58f,.73f,.1f,.73f,0,true);
        Part(hull,"Cowl",team,0,3.7f,1.58f,.84f,.14f,.84f,0,true);
        foreach(int s in new[]{-1,1})
        {
            Part(hull,"Optic",light,s*.38f,3.34f,2.05f,.24f,.12f,.24f,90,true);
            Part(hull,"Aerial base",steel,s*1.1f,3.3f,.65f,.22f,.32f,.22f,0,true);
            Part(hull,"Whip",dark,s*1.1f,3.85f,.65f,.045f,s==1 ? 1.3f : .95f,.045f,0,true);
        }
    }

    static void Blade(Transform blade, Material team, Material steel, Material dark)
    {
        // Sweep the face from the lower lip to the spill guard.
        for(int i=0;i<16;i++)
        {
            float angle = (i-7.5f)*5*Mathf.Deg2Rad;
            float y = -.61f + 1.3f*Mathf.Sin(angle);
            float z = 3.74f - 1.3f*Mathf.Cos(angle);
            Part(blade,"Curved plate",team,0,y,z,4,.119f,.15f,angle*Mathf.Rad2Deg);

        }
        foreach(int side in new[]{-1,1})
            Part(blade,"Side cheek",team,side*2.04f,-.62f,2.66f,.12f,1.78f,.66f);
        Part(blade,"Lip",steel,0,.25f,2.77f,3.96f,.13f,.3f,-25);
        for(int i=-2;i<=2;i++)
        {
            float x = i*.79f;
            Part(blade,"Wear plate",steel,x,-1.48f,2.79f,.782f,.24f,.32f);
            Part(blade,"Gusset",dark,x,-.6f,2.28f,.12f,1.46f,.34f);
            foreach(int side in new[]{-1,1})
                Part(blade,"Bolt",dark,x+side*.26f,-1.44f,2.95f,.086f,.04f,.086f,90,true);
        }
    }

    [MenuItem("OCP/Preview Engineering Vehicle")]
    public static void Build() => Generate(false, true);

    [MenuItem("OCP/Preview Combat Engineer")]
    public static void Combat() => Generate(true, true);

    static void Generate(bool combat, bool open = false)
    {
        var team = Paint("Team","2971DC");
        var steel = Paint("Steel","465361");
        var dark = Paint("Carbon","19232D");
        ConfigureMetal(steel);
        ConfigureMetal(dark);
        var light = Paint("Emitter","60F5FF");
        root = new GameObject(combat ? "Combat Engineer" : "Engineering Vehicle");
        try
        {
            var hull = root.transform;
            Part(hull,"Keel",dark,0,1.55f,0,2.8f,1.1f,5);
            Part(hull,"Deck",team,0,2.25f,0,3.6f,.65f,5.4f);
            if (!combat)
            {
                Part(hull,"Power pack",steel,0,2.96f,-1.55f,3,.8f,2);
                for(int i=0;i<7;i++)
                    Part(hull,"Cooling fin",dark,0,3.38f,-2.3f+i*.24f,2.5f,.08f,.12f);
                Sensors(hull,team,steel,dark,light);
            }

            var blade = Joint(hull,"Blade lift X",0,1.6f,1.5f);
            Blade(blade,team,steel,dark);
            Part(blade,"Cutting edge",steel,0,-1.5f,2.8f,3.96f,.2f,.3f);
            foreach(int s in new[]{-1,1})
            {

                Part(hull,"Skirt",steel,s*1.64f,1.65f,0,.8f,.85f,4.9f);
                Part(blade,"Push arm",steel,s*1.46f,-.3f,1,.32f,.38f,2.2f,17);
                foreach(int end in new[]{-1,1})
                {
                    Part(hull,"Hover duct",dark,s*1.54f,1.2f,end*1.64f,1.1f,.4f,1.1f,0,true);
                    Part(hull,"Field ring",light,s*1.54f,1.32f,end*1.64f,1.12f,.07f,1.12f,0,true);
                    Part(hull,"Armour",team,s*1.84f,2.1f,end*1.64f,.46f,.68f,1.55f);
                }
            }
            if (!combat)
            {
                var yaw = Joint(hull,"Backhoe yaw Y",0,2.6f,-2.65f);
                Part(yaw,"Bearing",dark,0,0,0,.85f,.65f,.85f,0,true);
                var boom = Joint(yaw,"Boom X",0,0,0);
                Part(boom,"Lift",team,0,.8f,-.7f,.55f,.48f,2.13f,49);
                var stick = Joint(boom,"Dipper X",0,1.6f,-1.4f);
                Part(stick,"Ram",steel,0,-1.35f,0,.38f,2.7f,.42f);
                var scoop = Joint(stick,"Bucket X",0,-2.7f,0);
                foreach(var pivot in new[]{boom,stick,scoop})
                    Part(pivot,"Pin",dark,0,0,0,.52f,.78f,.52f,0,true).localRotation = Quaternion.Euler(0,0,90);
                Part(scoop,"Bowl",steel,0,-.5f,.2f,1.22f,.2f,1);
                Part(scoop,"Heel",team,0,-.2f,-.2f,1.22f,.72f,.2f);
                foreach(int s in new[]{-1,1})
                    Part(scoop,"Cheek",team,s*.55f,-.25f,.18f,.13f,.58f,.9f,15);
                for(int i=-2;i<=2;i++)
                    Part(scoop,"Tooth",dark,i*.25f,-.55f,.8f,.14f,.15f,.4f);
            }
            if (combat) CombatHull(hull,blade,team,steel,dark,light);
            Crane(hull,team,steel,dark,light,combat);
            Save(combat ? CombatFile : File,open);
        }
        finally { Object.DestroyImmediate(root); }
    }

    static void Crane(Transform hull, Material team, Material steel, Material dark, Material light, bool combat)
    {
            var crane = Joint(hull,"Crane 360 Y",0,combat ? 3.55f : 4.5f,combat ? -3.1f : -.65f);
        if (combat) crane.localRotation = Quaternion.Euler(0,180,0);
            Part(crane,"Turntable",steel,0,.14f,0,1,.28f,1,0,true);
            foreach(int side in new[]{-1,1})
                Part(crane,"Pivot bracket",team,side*.29f,.48f,0,.16f,.56f,.46f);
            var arm = Joint(crane,"Crane elevation X",0,.56f,0);
            Part(arm,"Pivot pin",steel,0,0,0,.36f,.88f,.36f,0,true).localRotation = Quaternion.Euler(0,0,90);
            Part(arm,"Jib hub",dark,0,0,0,.48f,.39f,.48f,0,true).localRotation = Quaternion.Euler(0,0,90);
            Part(arm,"Jib",team,0,.6f,.85f,.32f,.36f,2.1f,-35);
            var laser = Joint(arm,"Laser pitch X",0,1.2f,1.7f);
            Part(laser,"Housing",dark,0,0,.56f,.52f,.5f,1.25f);
            Part(laser,"Lens",light,0,0,1.22f,.34f,.14f,.34f,90,true);
            for(int i=0;i<4;i++)
                Part(laser,"Flux collar",i==2 ? light : steel,0,0,.42f+i*.2f,.68f,.09f,.68f,90,true);
    }
}

