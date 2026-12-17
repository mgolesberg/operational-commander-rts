using UnityEditor;
using UnityEngine;

namespace OCP.Editor
{
    public sealed class SovereignPreview : EditorWindow
    {
        PreviewRenderUtility preview;
        Transform turret, barrel, browning;
        float orbit = 38f, pitch = 22f, yaw, elevation, browningYaw, browningPitch;
        DirectWeaponMount secondary;
        string measurements;

        [MenuItem("OCP/Preview Sovereign")]
        public static void Open() => GetWindow<SovereignPreview>("Sovereign");

        void OnDisable()
        {
            preview?.Cleanup();
            preview = null;
        }

        void CreatePreview()
        {
            var def = AssetDatabase.LoadAssetAtPath<UnitDef>("Assets/_Project/Data/Models/Sovereign.asset");
            secondary = def.directMounts[1];
            preview = new PreviewRenderUtility();
            var root = UnitFactory.Spawn(def, Vector3.zero, def.name, true, out turret);
            preview.AddSingleGO(root);
            barrel = turret.Find("Barrel");
            browning = turret.Find("Browning Pulsar/Gun");
            var bounds = root.transform.Find("Hull").GetComponent<Renderer>().bounds;
            foreach (var part in root.GetComponentsInChildren<MeshRenderer>())
                if (part.transform != barrel) bounds.Encapsulate(part.bounds);
            var body = bounds.size;
            var tube = barrel.GetComponent<Renderer>().bounds;
            bounds.Encapsulate(tube);
            measurements = $"Body {body.z:F2} x {body.x:F2} x {body.y:F2} m    Barrel {tube.size.z:F2} m    Overall {bounds.size.z:F2} m";
            if ((body - new Vector3(3.9f, 3.3f, 6.2f)).magnitude > .001f ||
                Mathf.Abs(bounds.size.z - 9.7f) > .001f || Mathf.Abs(tube.size.z - 6f) > .001f)
                Debug.LogError("Sovereign dimensions outside 1 mm tolerance. " + measurements);
            preview.camera.fieldOfView = 36f;
            preview.camera.nearClipPlane = .1f;
            preview.camera.farClipPlane = 60f;
            preview.camera.clearFlags = CameraClearFlags.SolidColor;
            preview.camera.backgroundColor = new Color(.12f, .15f, .18f);
            preview.lights[0].transform.rotation = Quaternion.Euler(40, -35, 0);
            preview.lights[0].intensity = 1.5f;
            preview.lights[1].transform.rotation = Quaternion.Euler(20, 140, 0);
            preview.lights[1].intensity = 1f;
        }

        void OnGUI()
        {
            if (preview == null) CreatePreview();
            EditorGUILayout.LabelField("Sovereign", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(measurements);
            orbit = EditorGUILayout.Slider("Camera orbit", orbit, -180, 180);
            pitch = EditorGUILayout.Slider("Camera height", pitch, 0, 90);
            yaw = EditorGUILayout.Slider("Turret", yaw, -180, 180);
            elevation = EditorGUILayout.Slider("Barrel pose", elevation, 0, 60);
            float arc = secondary.freeTraverseDeg * .5f;
            browningYaw = EditorGUILayout.Slider("Browning heading", browningYaw, -arc, arc);
            browningPitch = EditorGUILayout.Slider("Browning elevation", browningPitch, secondary.minElevationDeg, secondary.maxElevationDeg);
            var rect = GUILayoutUtility.GetRect(1, 10000, 1, 10000);
            if (Event.current.type != EventType.Repaint || rect.width < 1 || rect.height < 1) return;
            turret.localRotation = Quaternion.Euler(0, yaw, 0);
            barrel.localRotation = Quaternion.Euler(-elevation, 0, 0);
            UnitFactory.PoseBrowning(browning, browningYaw, browningPitch);
            var center = new Vector3(0, 1.65f, 0) + turret.forward * 1.3f;
            var rotation = Quaternion.Euler(pitch, orbit, 0);
            float distance = 21f * Mathf.Max(1, rect.height / rect.width);
            preview.camera.farClipPlane = distance + 15;
            preview.camera.transform.SetPositionAndRotation(center - rotation * Vector3.forward * distance, rotation);
            preview.BeginPreview(rect, GUIStyle.none);
            preview.Render(true);
            preview.EndAndDrawPreview(rect);
        }
    }
}
