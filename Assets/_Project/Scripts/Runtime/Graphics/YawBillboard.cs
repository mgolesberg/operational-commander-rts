using UnityEngine;

namespace OCP
{
    // Billboard with two jobs. Camera-facing (default): the icon stays
    // upright and rotates around Y to face the camera (health bars, bare
    // test quads). Unit views: the driver sets faceCamera = false and
    // feeds sim yaw, so the root yaws with the unit and the fixed
    // front/back plates show whichever side faces the camera. Near
    // side-on the plates would go edge-on and vanish, so the view falls
    // back to camera-facing with the front icon (hysteresis band stops
    // slow orbits flickering at the boundary). Kneel plates swap in
    // while the sim reports kneeling. Null art disables each swap.
    // subjectYaw follows the sim convention: radians, 0 = +Z,
    // forward = (sin yaw, cos yaw).
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class YawBillboard : MonoBehaviour
    {
        public bool faceCamera = true;
        public float subjectYaw;
        public bool kneeling;
        public Material standFront;
        public Material standRear;
        public Material kneelFront;
        public Material kneelRear;
        public Renderer frontRenderer;
        public Renderer backRenderer;

        bool showedKneel;
        bool edgeOn;

        public void Setup(Material standF, Material standR, Material kneelF, Material kneelR,
            Renderer frontR, Renderer backR)
        {
            standFront = standF;
            standRear = standR;
            kneelFront = kneelF;
            kneelRear = kneelR;
            frontRenderer = frontR;
            backRenderer = backR;
            showedKneel = false;
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam == null)
                return;
            var selfPos = transform.position;
            var camPos = cam.transform.position;
            var dx = camPos.x - selfPos.x;
            var dz = camPos.z - selfPos.z;
            if (dx == 0f && dz == 0f)
                return; // Camera directly overhead; keep last facing.
            if (faceCamera)
            {
                transform.LookAt(new Vector3(camPos.x, selfPos.y, camPos.z));
                return;
            }
            var len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len > 1e-6f)
            {
                var across = Mathf.Abs((Mathf.Sin(subjectYaw) * dx + Mathf.Cos(subjectYaw) * dz) / len);
                if (!edgeOn && across < 0.35f)
                    edgeOn = true;
                else if (edgeOn && across > 0.65f)
                    edgeOn = false;
            }
            if (edgeOn)
                transform.LookAt(new Vector3(camPos.x, selfPos.y, camPos.z));
            else
                transform.rotation = Quaternion.Euler(0f, subjectYaw * Mathf.Rad2Deg, 0f);
            if (frontRenderer == null)
                return;
            var wantKneel = kneeling && kneelFront != null;
            if (wantKneel == showedKneel)
                return;
            showedKneel = wantKneel;
            frontRenderer.sharedMaterial = wantKneel ? kneelFront : standFront;
            if (backRenderer != null)
                backRenderer.sharedMaterial = wantKneel && kneelRear != null ? kneelRear : standRear;
        }
    }
}
