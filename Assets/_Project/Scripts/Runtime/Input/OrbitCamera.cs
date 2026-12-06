using UnityEngine;

namespace OCP
{
    // Legacy inspection camera. New scenes use RtsCamera; this stays so
    // saved scenes referencing it still load. Right-drag orbits, wheel
    // zooms, middle-drag pans.
    public sealed class OrbitCamera : MonoBehaviour
    {
        [Tooltip("World point the camera orbits and zooms toward.")]
        public Vector3 target = new Vector3(0f, 1f, 0f);
        public float mouseSensitivity = 5f;
        public float zoomSpeed = 2f;
        public float panSpeed = 1f;
        public float minDistance = 1f;
        public float maxDistance = 50f;
        public float minPitch = -80f;
        public float maxPitch = 80f;

        float yaw;
        float pitch;
        float distance;

        void Start()
        {
            var offset = transform.position - target;
            distance = Mathf.Clamp(offset.magnitude, minDistance, maxDistance);
            pitch = Mathf.Asin(Mathf.Clamp(offset.y / distance, -1f, 1f)) * Mathf.Rad2Deg;
            yaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
        }

        void LateUpdate()
        {
            if (Input.GetMouseButton(1))
            {
                yaw += Input.GetAxis("Mouse X") * mouseSensitivity;
                pitch -= Input.GetAxis("Mouse Y") * mouseSensitivity;
                pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
            }
            var scroll = Input.GetAxis("Mouse ScrollWheel");
            if (scroll != 0f)
                distance = Mathf.Clamp(distance * (1f - scroll * zoomSpeed), minDistance, maxDistance);
            if (Input.GetMouseButton(2))
            {
                var yawOnly = Quaternion.Euler(0f, yaw, 0f);
                var right = yawOnly * Vector3.right;
                var step = panSpeed * distance * 0.01f;
                target -= right * Input.GetAxis("Mouse X") * step;
                target += Vector3.up * Input.GetAxis("Mouse Y") * step;
            }
            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.position = target + rotation * new Vector3(0f, 0f, -distance);
            transform.LookAt(target);
        }
    }
}
