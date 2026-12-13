using UnityEngine;

namespace OCP
{
    // Full-map RTS camera. Wheel zooms toward the cursor, right-drag,
    // Q/E or J/L turn, R/I tilt up, K tilts down, arrows/middle-drag/
    // edge pan (WASD and F stay free for order hotkeys). The focus stays on the
    // ground plane inside the map rect,
    // and pan speed scales with distance so the feel is constant from
    // close-ups to full-map views. Left button is deliberately free
    // for future selection.
    public sealed class RtsCamera : MonoBehaviour
    {
        [Header("Focus (ground point)")]
        public Vector3 focus = new Vector3(2500f, 0f, 2500f);
        [Tooltip("Ground plane height for cursor math (plateaus read ~0).")]
        public float groundY;
        public float minX;
        public float maxX = 5000f;
        public float minZ;
        public float maxZ = 5000f;

        [Header("Orbit")]
        public float yaw;
        public float pitch = 55f;
        public float distance = 1500f;
        public float minDistance = 5f;
        public float maxDistance = 8000f;
        public float minPitch = 15f;
        public float maxPitch = 85f;

        [Header("Speeds")]
        public float zoomSpeed = 2.5f;
        public float rotateSpeed = 5f;
        public float keyYawSpeed = 90f;
        public float keyPitchSpeed = 60f;
        [Tooltip("Fraction of distance per second.")]
        public float keyPanSpeed = 0.6f;
        [Tooltip("Fraction of distance per second.")]
        public float edgePanSpeed = 0.6f;
        public float edgeMargin = 8f;
        public bool edgePan = true;
        [Tooltip("Shift multiplier for keys and edge pan.")]
        public float fastMultiplier = 3f;
        [Tooltip("Releases past this travel count as drags, not clicks.")]
        public float clickThresholdPx = 5f;

        // Set by IMGUI windows when a left press lands inside them, so UI
        // clicks never deselect. Read and cleared on release.
        public static bool suppressEmptyClick;

        // Location bookmarks: F1-F4 recall a stored view, Ctrl+F1-F4
        // stores focus, zoom, yaw and pitch. JumpTo centers on a point
        // (used for jump-to-selection); clamping happens in
        // ApplyTransform.
        static readonly KeyCode[] BookmarkKeys =
        {
            KeyCode.F1, KeyCode.F2, KeyCode.F3, KeyCode.F4
        };
        readonly Vector3[] bookmarkFocus = new Vector3[BookmarkKeys.Length];
        readonly float[] bookmarkDistance = new float[BookmarkKeys.Length];
        readonly float[] bookmarkYaw = new float[BookmarkKeys.Length];
        readonly float[] bookmarkPitch = new float[BookmarkKeys.Length];
        readonly bool[] bookmarkSet = new bool[BookmarkKeys.Length];

        public bool previewMap;
        internal TerrainSnapshots Terrain { get; set; }
        Camera cam;
        OrderInput orderInput;
        bool grabPanning;
        Vector3 lastPanMouse;
        bool clickArmed;
        Vector3 clickDownPos;
        Vector3 rightDownPos;
        bool rightRotating;
        bool rightStartedOnHud;

        void Start()
        {
            cam = GetComponent<Camera>();
            if (previewMap)
            {
                var paint = new MapData(200, 200);
                MapPresets.PaintDemo(paint);
                Terrain = new TerrainSnapshots(MapPresets.SampleHeightfieldWorld(paint, 200, 1234), 200, 200, paint);
            }
            orderInput = GetComponent<OrderInput>();
            if (cam != null)
            {
                var w = maxX - minX;
                var d = maxZ - minZ;
                var diag = Mathf.Sqrt(w * w + d * d);
                if (cam.farClipPlane < maxDistance + diag)
                    cam.farClipPlane = maxDistance + diag;
            }
            ApplyTransform();
        }

        void LateUpdate()
        {
            var fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)
                ? fastMultiplier : 1f;
            if (Input.GetMouseButtonDown(1))
            {
                rightDownPos = Input.mousePosition;
                rightRotating = false;
                rightStartedOnHud = CommandHud.PointerOver;
            }
            if (Input.GetMouseButton(1) && !rightStartedOnHud)
            {
                if (!rightRotating
                    && (Input.mousePosition - rightDownPos).magnitude >= clickThresholdPx)
                    rightRotating = true;
                if (rightRotating)
                {
                    yaw += Input.GetAxis("Mouse X") * rotateSpeed;
                    pitch -= Input.GetAxis("Mouse Y") * rotateSpeed;
                }
            }
            if (Input.GetKey(KeyCode.Q) || Input.GetKey(KeyCode.J))
                yaw -= keyYawSpeed * fast * Time.deltaTime;
            if (Input.GetKey(KeyCode.E) || Input.GetKey(KeyCode.L))
                yaw += keyYawSpeed * fast * Time.deltaTime;
            if (Input.GetKey(KeyCode.R) || Input.GetKey(KeyCode.I))
                pitch += keyPitchSpeed * fast * Time.deltaTime;
            if (Input.GetKey(KeyCode.K))
                pitch -= keyPitchSpeed * fast * Time.deltaTime;

            var scroll = Input.GetAxis("Mouse ScrollWheel");
            if (scroll != 0f && !CommandHud.PointerOver)
            {
                Vector3 before;
                var anchored = GroundPoint(Input.mousePosition, out before);
                distance = Mathf.Clamp(
                    distance * Mathf.Exp(-scroll * zoomSpeed), minDistance, maxDistance);
                ApplyTransform();
                Vector3 after;
                if (anchored && GroundPoint(Input.mousePosition, out after))
                    focus += before - after;
            }

            var yawOnly = Quaternion.Euler(0f, yaw, 0f);
            // Arrows only: the WASD letters belong to order hotkeys, and
            // sharing the axes made A/S both pan the camera and issue.
            var kx = (Input.GetKey(KeyCode.RightArrow) ? 1f : 0f)
                - (Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f);
            var kz = (Input.GetKey(KeyCode.UpArrow) ? 1f : 0f)
                - (Input.GetKey(KeyCode.DownArrow) ? 1f : 0f);
            if (kx != 0f || kz != 0f)
            {
                var step = yawOnly * new Vector3(kx, 0f, kz);
                focus += step * distance * keyPanSpeed * fast * Time.deltaTime;
            }
            PanEdge(yawOnly, fast);
            PanGrab();
            SelectStandalone();
            TickBookmarks();
            ApplyTransform();
        }

        public void JumpTo(Vector3 point)
        {
            focus = point;
        }

        void TickBookmarks()
        {
            var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            for (var i = 0; i < BookmarkKeys.Length; i++)
            {
                if (!Input.GetKeyDown(BookmarkKeys[i]))
                    continue;
                if (ctrl)
                {
                    bookmarkFocus[i] = focus;
                    bookmarkDistance[i] = distance;
                    bookmarkYaw[i] = yaw;
                    bookmarkPitch[i] = pitch;
                    bookmarkSet[i] = true;
                }
                else if (bookmarkSet[i])
                {
                    focus = bookmarkFocus[i];
                    distance = bookmarkDistance[i];
                    yaw = bookmarkYaw[i];
                    pitch = bookmarkPitch[i];
                }
            }
        }

        void SelectStandalone()
        {
            if (orderInput != null && orderInput.isActiveAndEnabled && orderInput.Ready)
                return;
            if (Input.GetMouseButtonDown(0))
            {
                clickArmed = !CommandHud.PointerOver;
                clickDownPos = Input.mousePosition;
                return;
            }
            if (!Input.GetMouseButtonUp(0) || !clickArmed)
                return;
            clickArmed = false;
            var suppressed = suppressEmptyClick;
            suppressEmptyClick = false;
            if (suppressed || CommandHud.PointerOver)
                return;
            if ((Input.mousePosition - clickDownPos).magnitude >= clickThresholdPx)
                return;
            var picked = UnitSelection.PickLocal(cam.ScreenPointToRay(Input.mousePosition), cam.farClipPlane);
            if (picked != null) picked.SelectFromClick();
            else UnitSelection.Clear();
        }

        void PanEdge(Quaternion yawOnly, float fast)
        {
            if (!edgePan || CommandHud.PointerOver)
                return;
            if (Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2))
                return;
            var m = Input.mousePosition;
            if (m.x < 0f || m.y < 0f || m.x > Screen.width || m.y > Screen.height)
                return;
            var ex = 0f;
            var ey = 0f;
            if (m.x < edgeMargin)
                ex = -1f;
            else if (m.x > Screen.width - edgeMargin)
                ex = 1f;
            if (m.y < edgeMargin)
                ey = -1f;
            else if (m.y > Screen.height - edgeMargin)
                ey = 1f;
            if (ex == 0f && ey == 0f)
                return;
            var step = yawOnly * new Vector3(ex, 0f, ey);
            focus += step * distance * edgePanSpeed * fast * Time.deltaTime;
        }

        void PanGrab()
        {
            if (Input.GetMouseButtonDown(2))
            {
                grabPanning = !CommandHud.PointerOver;
                lastPanMouse = Input.mousePosition;
                return;
            }
            if (Input.GetMouseButtonUp(2))
            {
                grabPanning = false;
                return;
            }
            if (!grabPanning)
                return;
            var now = Input.mousePosition;
            Vector3 a;
            Vector3 b;
            if (GroundPoint(lastPanMouse, out a) && GroundPoint(now, out b))
                focus += a - b;
            lastPanMouse = now;
        }

        TerrainSnapshots ActiveTerrain => orderInput != null && orderInput.Ready ? orderInput.driver.Terrain : Terrain;

        bool GroundPoint(Vector3 screen, out Vector3 ground)
        {
            ground = default;
            var source = ActiveTerrain;
            return source != null && source.GroundPoint(cam.ScreenPointToRay(screen), cam.farClipPlane, out ground);
        }

        void ApplyTransform()
        {
            pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
            distance = Mathf.Clamp(distance, minDistance, maxDistance);
            focus.x = Mathf.Clamp(focus.x, minX, maxX);
            focus.z = Mathf.Clamp(focus.z, minZ, maxZ);
            var source = ActiveTerrain;
            focus.y = source == null ? groundY : source.Read(Mathf.Clamp((int)focus.x, 0, source.Width - 1),
                Mathf.Clamp((int)focus.z, 0, source.Height - 1)).Elevation;
            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.position = focus + rotation * new Vector3(0f, 0f, -distance);
            transform.LookAt(focus);
        }
    }
}
