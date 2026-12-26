using System.Linq;
using UnityEditor;
using UnityEngine;

internal static partial class EngineeringVehicle
{
    const string CombatFile = "Assets/_Project/Prefabs/Units/CombatEngineer.prefab";
    const string CommandFile = "Assets/_Project/Prefabs/Units/ArmoredCommander.prefab";

    static void Save(string path, bool open)
    {
        root.AddComponent<OCP.EngineeringPaint>().panels = root.GetComponentsInChildren<Renderer>()
            .Where(panel => panel.sharedMaterial.name == "EngineerTeam").ToArray();
        var prefab = PrefabUtility.SaveAsPrefabAsset(root,path);
        if (!open) return;
        Selection.activeObject = prefab;
        AssetDatabase.OpenAsset(prefab);
    }

    static void MachineGun(Transform parent, float x, float y, Material team, Material dark, Material steel, string side = "")
    {
        var mount = Joint(parent,side+"Machine gun yaw Y",x,y,0);
        Part(mount,"Race",steel,0,.08f,0,.62f,.16f,.62f,0,true);
        Part(mount,"Shield",team,0,.29f,0,.55f,.35f,.65f);
        var gun = Joint(mount,side+"Gun pitch X",0,.32f,.3f);
        Part(gun,"Barrel",dark,0,0,.47f,.13f,1,.13f,90,true);
        Part(gun,"Brake",steel,0,0,.94f,.18f,.21f,.18f,90,true);
    }

    static void CombatHull(Transform hull, Transform blade, Material team, Material steel, Material dark, Material light)
    {
        blade.localScale = new Vector3(5f/4.2f,1,1);
        Part(hull,"Rear hull",dark,0,1.88f,-3.85f,3.85f,1.52f,2.8f);
        Part(hull,"Crane bed",team,0,3.09f,-3.62f,3.8f,.92f,2.76f);
        Part(hull,"Glacis",team,0,2.68f,2.21f,3.75f,.74f,1.65f,22);
        foreach(int s in new[]{-1,1})
        {
            Part(hull,"Sponson",dark,s*1.98f,2.14f,-1,.82f,1.46f,7.26f);
            for(int i=0;i<4;i++)
            {
                float z = -4.14f+i*1.88f;
                Part(hull,"Reactive skirt",team,s*2.11f,2.52f,z,.75f,1.14f,1.76f);
                Part(hull,"Rail",steel,s*2.43f,2.25f,z,.12f,.17f,1.58f);
            }
            Part(hull,"Rear lift",dark,s*1.6f,1.25f,-4.22f,1.36f,.5f,1.36f,0,true);
            Part(hull,"Running light",light,s*2.1f,2.66f,2.4f,.48f,.1f,.09f);
        }
        var turret = Joint(hull,"Main turret Y",0,2.57f,.32f);
        Part(turret,"Bearing",steel,0,.27f,0,2.8f,.54f,2.8f,0,true);
        Part(turret,"Bastion",team,0,1,0,3.24f,1.14f,2.9f,0,true);
        Part(turret,"Crown",dark,0,1.58f,0,2.68f,.16f,2.42f,0,true);
        var gun = Joint(turret,"Heavy gun X",0,1.04f,1.24f);
        Part(gun,"Mantlet",steel,0,0,0,1.16f,.86f,1.16f,0,true).localRotation = Quaternion.Euler(0,0,90);
        Part(gun,"Stub barrel",dark,0,0,.94f,.78f,1.44f,.78f,90,true);
        Part(gun,"Muzzle",steel,0,0,1.58f,.95f,.4f,.95f,90,true);
        Part(gun,"Bore",dark,0,0,1.78f,.64f,.012f,.64f,90,true);
        MachineGun(turret,.73f,1.66f,team,dark,steel);
    }

    [MenuItem("OCP/Preview Armored Commander")]
    public static void PreviewCommander() => Commander(true);

    static void Commander(bool open)
    {
        var team = Paint("Team","2971DC");
        var dark = Paint("Carbon","19232D");
        var steel = Paint("Steel","465361");
        var glow = Paint("Emitter","60F5FF");
        var pearl = Paint("Ceramic","E1EBF3");
        var visor = Paint("Canopy","08364C");
        root = new GameObject("Armored Commander");
        try
        {
            var body = root.transform;
            Part(body,"Pelvis",dark,0,4.32f,0,2,.85f,1.48f,0,true);
            var torso = Joint(body,"Waist yaw Y",0,4.55f,0);
            Part(torso,"Spine",steel,0,1.6f,0,1.85f,3.35f,1.6f,0,true);
            Part(torso,"Pressure hull",pearl,0,2.12f,0,2.62f,2.86f,2.12f,0,true);
            Part(torso,"Pilot capsule",visor,0,2.02f,.74f,1.28f,2.26f,1.13f,0,true);
            foreach(int end in new[]{-1,1})
                Part(torso,"Cockpit seal",team,0,2.02f+end*1.18f,.74f,1.45f,.15f,1.28f,0,true);
            var head = Joint(torso,"Sensor array Y",0,3.55f,0);
            Part(head,"Neck",dark,0,.22f,0,.78f,.6f,.78f,0,true);
            Part(head,"Scanner",pearl,0,.85f,0,1.46f,.88f,1.29f,0,true);
            Part(head,"Optical band",visor,0,.9f,0,1.52f,.35f,1.36f,0,true);
            Part(head,"Tracking eye",glow,0,.9f,.68f,.25f,.12f,.25f,90,true);
            Part(head,"Radar cap",team,0,1.37f,0,1.04f,.16f,1.04f,0,true);
            foreach(int s in new[]{-1,1})
            {
                Part(head,"Receiver",steel,s*.55f,1.52f,-.22f,.07f,.76f,.07f,0,true);
                Part(torso,"Breastplate",team,s*.92f,2.35f,.59f,.58f,2.42f,.78f,-9);
                Part(torso,"Jet pack",pearl,s*.72f,2,-1.16f,.99f,2.94f,1.15f,0,true);
                Part(torso,"Exhaust",dark,s*.72f,.54f,-1.16f,.95f,.63f,1,0,true);
                Part(torso,"Ion throat",glow,s*.72f,.23f,-1.16f,.72f,.08f,.76f,0,true);
                Part(torso,"Flight fin",team,s*1.08f,2.38f,-1.42f,.14f,2.66f,.62f,-10);
                string side = s > 0 ? "Right " : "Left ";
                var swivel = Joint(body,side+"Hip yaw Y",s*.69f,4.35f,0);
                Axle(swivel,"Hip bearing",dark,.89f,1.05f);
                var hip = Joint(swivel,side+"Hip pitch X",0,0,0);
                Part(hip,"Thigh",pearl,0,-.92f,.17f,.98f,1.91f,1.06f,-10,true);
                var knee = Joint(hip,side+"Knee X",0,-1.85f,.33f);
                Axle(knee,"Knee axle",steel,.62f,1.1f);
                Part(knee,"Kneecap",team,0,0,0,1.02f,.91f,1.13f,0,true);
                Part(knee,"Shin",steel,0,-.96f,-.22f,.78f,2.05f,.86f,13,true);
                Part(knee,"Greave",pearl,0,-.96f,.05f,1.02f,1.63f,.92f,13,true);
                Part(knee,"Sole",dark,0,-2.32f,.04f,1.15f,.36f,2.04f);
                Part(knee,"Toe",team,0,-2.03f,.38f,1.12f,.42f,1.29f,9);
                Part(torso,"Shoulder spindle",steel,s*1.44f,2.95f,0,.66f,.45f,.45f);
                Part(torso,"Flank armor",steel,s*1.31f,1.73f,0,.19f,1.52f,1.34f);
                for(int rib=0;rib<3;rib++)
                    Part(torso,"Cooling louver",dark,s*1.42f,1.33f+rib*.36f,0,.08f,.15f,.96f,-12);
                var shoulder = Joint(torso,side+"Shoulder yaw Y",s*2.14f,2.95f,0);
                Part(shoulder,"Shoulder socket",dark,0,0,0,1.02f,1.04f,1.14f,0,true);
                Part(shoulder,"Mantle",pearl,0,.19f,0,1.04f,.8f,1.52f,0,true);
                Part(shoulder,"Forward shield",team,0,.09f,.51f,.95f,.77f,.54f,-21);
                for(int i=0;i<3;i++)
                    Part(shoulder,"Vent",dark,s*.48f,.14f,-.44f+i*.23f,.07f,.3f,.11f,-24);
                MachineGun(shoulder,0,.59f,team,dark,steel,side);
                var arm = Joint(shoulder,side+"Shoulder pitch X",0,0,0);
                Axle(arm,"Shoulder disc",steel,.71f,1.05f);
                Part(arm,"Upper arm",dark,0,-.91f,0,.58f,1.84f,.64f,0,true);
                Part(arm,"Triceps plate",pearl,0,-.95f,-.08f,.79f,1.02f,.73f,0,true);
                Part(arm,"Lift piston",steel,s*.25f,-1.27f,.19f,.17f,.86f,.17f,0,true);
                var elbow = Joint(arm,side+"Elbow X",0,-1.84f,0);
                elbow.localRotation = Quaternion.Euler(s>0 ? 32 : 22,0,0);
                Axle(elbow,"Elbow bearing",dark,.79f,.92f);
                Axle(elbow,"Elbow cap",team,.53f,.99f);
                var forearm = Joint(elbow,side+"Forearm roll Z",0,0,0);
                if(s>0) BuilderHand(forearm,team,dark,steel,glow,pearl);
                else LaserCannon(forearm,team,dark,steel,glow,pearl);
            }
            Save(CommandFile,open);
        }
        finally { Object.DestroyImmediate(root); }
    }
    static void Axle(Transform pivot, string name, Material mat, float diameter, float span)
    {
        Part(pivot,name,mat,0,0,0,diameter,span,diameter,0,true).localRotation = Quaternion.Euler(0,0,90);
    }

    static void LaserCannon(Transform arm, Material team, Material dark, Material steel, Material glow, Material pearl)
    {
        Part(arm,"Capacitor",dark,0,0,.69f,.86f,1.42f,.86f,90,true);
        Part(arm,"Dorsal casing",team,0,.39f,.72f,.61f,.22f,1.23f);
        foreach(int s in new[]{-1,1})
        {
            Part(arm,"Split shroud",pearl,s*.38f,0,.73f,.21f,.65f,1.12f);
            Part(arm,"Charge line",glow,s*.49f,.09f,.73f,.035f,.07f,.82f);
        }
        for(int i=0;i<3;i++)
            Part(arm,"Heat sink",steel,0,.51f,.41f+i*.2f,.45f,.06f,.09f);
        var barrel = Joint(arm,"Left cannon pitch X",0,0,1.32f);
        Part(barrel,"Gimbal",steel,0,0,0,.78f,.55f,.78f,90,true);
        Part(barrel,"Resonator",dark,0,0,.39f,.69f,.6f,.69f,90,true);
        Part(barrel,"Focusing band",glow,0,0,.38f,.76f,.1f,.76f,90,true);
        Part(barrel,"Muzzle shield",team,0,0,.61f,.88f,.28f,.88f,90,true);
        Part(barrel,"Recess",dark,0,0,.75f,.7f,.05f,.7f,90,true);
        Part(barrel,"Laser lens",glow,0,0,.78f,.46f,.04f,.46f,90,true);
    }

    static void BuilderHand(Transform arm, Material team, Material dark, Material steel, Material glow, Material pearl)
    {
        Part(arm,"Tool carrier",steel,0,0,.56f,.58f,1.14f,.62f,90,true);
        Part(arm,"Wrist guard",pearl,0,.22f,.57f,.73f,.36f,1.01f);
        foreach(int side in new[]{-1,1})
            Part(arm,"Actuator",dark,side*.31f,-.1f,.57f,.16f,.86f,.16f,90,true);
        var wrist = Joint(arm,"Right wrist X",0,0,1.12f);
        Axle(wrist,"Wrist pin",steel,.47f,.77f);
        var hand = Joint(wrist,"Construction tool Z",0,0,.16f);
        Part(hand,"Palm",team,0,0,.12f,.76f,.39f,.76f,90,true);
        Part(hand,"Projector",dark,0,0,.37f,.44f,.38f,.44f,90,true);
        Part(hand,"Construction laser",glow,0,0,.57f,.31f,.06f,.31f,90,true);
        for(int i=0;i<3;i++)
        {
            var socket = Joint(hand,"Finger mount",0,0,.21f);
            socket.localRotation = Quaternion.Euler(0,0,120*i);
            var finger = Joint(socket,"Grip X",0,.32f,0);
            Axle(finger,"Knuckle",steel,.18f,.24f);
            Part(finger,"Finger",pearl,0,.06f,.21f,.2f,.17f,.46f,-16);
            Part(finger,"Tip",dark,0,.035f,.54f,.17f,.15f,.32f,31);
            Part(finger,"Targeting diode",glow,0,-.04f,.68f,.1f,.05f,.1f,59,true);
        }
    }
}
