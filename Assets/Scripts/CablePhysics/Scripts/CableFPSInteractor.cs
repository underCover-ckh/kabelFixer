#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using UnityEngine;

namespace CablePhysics {
    /// <summary>
    /// Optional Play Mode FPS controller and cable grabber.
    /// Put this on an FPSPlayer with a CharacterController, not on a CablePoint.
    /// The native Scene View uses RMB + WASD, handled by Unity itself.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterController))]
    public sealed class CableFPSInteractor : MonoBehaviour {
        public PhysicsCable FocusedCable {
            get {
                return _isDragging ? _selectedCable : _hoveredCable;
            }
        }

        public int FocusedPointIndex {
            get {
                return _isDragging ? _selectedPoint : _hoveredPointIndex;
            }
        }

        public bool IsDragging {
            get {
                return _isDragging;
            }
        }

        public bool IsCursorLocked {
            get {
                return Cursor.lockState == CursorLockMode.Locked;
            }
        }
        [Header("References")]
        [SerializeField] private Camera _viewCamera;
        [SerializeField] private CharacterController _characterController;

        [Header("Movement")]
        [SerializeField, Min(0.1f)] private float _walkSpeed = 4.5f;
        [SerializeField, Min(0.01f)] private float _mouseSensitivity = 0.12f;

        [Header("Interaction")]
        [SerializeField, Min(0.1f)] private float _reach = 8f;

        private PhysicsCable _selectedCable;
        private PhysicsCable _hoveredCable;
        private PhysicsCable[] _availableCables;
        private int _selectedPoint = -1;
        private int _hoveredPointIndex = -1;
        private bool _isDragging;
        private float _holdDistance;
        private float _verticalSpeed;
        private float _pitch;

        private const float MinimumRayLength = 0.0001f;
        private const float PickPixelsAt1080p = 14f;
        private const float MinimumHoldDistance = 0.5f;
        private const float ScrollSpeed = 0.5f;
        private const float Gravity = 20f;
        private const float SprintMultiplier = 1.7f;

        private bool HasView() {
            return _viewCamera != null && _characterController != null;
        }

        private bool TryPickPoint(Ray ray, out PhysicsCable selectedCable,
            out int selectedIndex, out float selectedDistance) {
            selectedCable = null;
            selectedIndex = -1;
            selectedDistance = 0f;

            // The center of the Game View is the actual crosshair position.
            // A small pixel tolerance prevents selecting points at the ring's edge.
            Vector2 center = _viewCamera.pixelRect.center;
            float pickPixels = Mathf.Max(8f,
                PickPixelsAt1080p * _viewCamera.pixelHeight / 1080f);
            float bestPixelDistance = pickPixels * pickPixels;
            float nearestDepth = _reach;

            if (_availableCables == null || _availableCables.Length == 0) {
                _availableCables = FindObjectsOfType<PhysicsCable>();
            }

            for (int cableIndex = 0; cableIndex < _availableCables.Length; cableIndex++) {
                PhysicsCable cable = _availableCables[cableIndex];

                if (cable == null || !cable.isActiveAndEnabled) {
                    continue;
                }

                for (int pointIndex = 0; pointIndex < cable.PointCount; pointIndex++) {
                    Transform point = cable.GetPoint(pointIndex);

                    if (point == null) {
                        continue;
                    }

                    Vector3 pointScreen = _viewCamera.WorldToScreenPoint(point.position);
                    float depth = Vector3.Dot(point.position - ray.origin, ray.direction);

                    if (pointScreen.z <= 0f || depth <= MinimumRayLength || depth > _reach) {
                        continue;
                    }

                    float pixelDistance = ((Vector2)pointScreen - center).sqrMagnitude;

                    if (pixelDistance > bestPixelDistance) {
                        continue;
                    }

                    // If points visually overlap, prefer the one closest to the
                    // crosshair center. Use depth only when their centers coincide.
                    if (selectedCable != null && Mathf.Approximately(
                        pixelDistance, bestPixelDistance) && depth >= nearestDepth) {
                        continue;
                    }

                    Vector3 direction = point.position - ray.origin;
                    float hitDistance = direction.magnitude;

                    // Test the exact point's direction (not an approximate edge ray).
                    if (Physics.Raycast(ray.origin, direction / hitDistance,
                        out RaycastHit hit, Mathf.Max(0f, hitDistance - 0.02f),
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) {
                        if (!hit.transform.IsChildOf(cable.transform)
                            && !hit.transform.IsChildOf(transform)) {
                            continue;
                        }
                    }

                    bestPixelDistance = pixelDistance;
                    nearestDepth = depth;
                    selectedCable = cable;
                    selectedIndex = pointIndex;
                    selectedDistance = depth;
                }
            }

            return selectedCable != null;
        }

        private void Awake() {
            _availableCables = FindObjectsOfType<PhysicsCable>();

            if (_characterController == null) {
                _characterController = GetComponent<CharacterController>();
            }

            if (_viewCamera == null) {
                _viewCamera = GetComponentInChildren<Camera>();
            }

            if (_viewCamera != null) {
                _pitch = Mathf.DeltaAngle(0f, _viewCamera.transform.localEulerAngles.x);
            }
        }

        private void OnEnable() {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void OnDisable() {
            ReleaseGrab();
            _hoveredCable = null;
            _hoveredPointIndex = -1;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void OnValidate() {
            _walkSpeed = Mathf.Max(0.1f, _walkSpeed);
            _mouseSensitivity = Mathf.Max(0.01f, _mouseSensitivity);
            _reach = Mathf.Max(0.1f, _reach);
        }

        private void Update() {
            if (!HasView()) {
                return;
            }

            if (GetUnlockKeyDown()) {
                _hoveredCable = null;
                _hoveredPointIndex = -1;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                ReleaseGrab();
                return;
            }

            if (Cursor.lockState != CursorLockMode.Locked) {
                _hoveredCable = null;
                _hoveredPointIndex = -1;

                if (GetGrabDown()) {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }

                return;
            }

            UpdateMovement();
            UpdateInteraction();
        }

        public void ReleaseGrab() {
            if (_selectedCable != null) {
                _selectedCable.ReleaseGrab();
            }

            _isDragging = false;
        }

        private void UpdateMovement() {
            Vector2 look = GetLookDelta() * _mouseSensitivity;
            transform.Rotate(Vector3.up, look.x, Space.Self);
            _pitch = Mathf.Clamp(_pitch - look.y, -85f, 85f);
            _viewCamera.transform.localRotation = Quaternion.Euler(_pitch, 0f, 0f);

            Vector2 move = Vector2.ClampMagnitude(GetMovement(), 1f);
            float speed = _walkSpeed * (GetSprintHeld() ? SprintMultiplier : 1f);
            Vector3 horizontal = (transform.right * move.x + transform.forward * move.y) * speed;

            if (_characterController.isGrounded && _verticalSpeed < 0f) {
                _verticalSpeed = -1f;
            }

            _verticalSpeed -= Gravity * Time.deltaTime;
            _characterController.Move((horizontal + Vector3.up * _verticalSpeed) * Time.deltaTime);
        }

        private void UpdateInteraction() {
            Ray ray = new Ray(_viewCamera.transform.position, _viewCamera.transform.forward);
            float hoveredDistance;

            TryPickPoint(ray, out _hoveredCable, out _hoveredPointIndex, out hoveredDistance);

            if (GetGrabDown()) {
                ReleaseGrab();
                _selectedCable = null;
                _selectedPoint = -1;

                if (_hoveredCable != null) {
                    _selectedCable = _hoveredCable;
                    _selectedPoint = _hoveredPointIndex;
                    _holdDistance = Mathf.Clamp(hoveredDistance, MinimumHoldDistance, _reach);
                    _isDragging = true;
                    _selectedCable.SetGrabPoint(_selectedPoint, ray.GetPoint(_holdDistance));
                }
            }

            if (GetGrabUp()) {
                ReleaseGrab();
            }

            // Snap and detach work on the point currently aimed at.
            // While holding a point, keep controlling that point even if the camera moves.
            PhysicsCable targetCable = _isDragging ? _selectedCable : _hoveredCable;
            int targetPointIndex = _isDragging ? _selectedPoint : _hoveredPointIndex;

            if (targetCable != null) {
                if (GetSnapDown()) {
                    targetCable.SnapEndpoint(targetPointIndex);
                }

                if (GetDetachDown()) {
                    targetCable.DetachEndpoint(targetPointIndex);
                }
            }

            if (!_isDragging || _selectedCable == null) {
                return;
            }

            _holdDistance = Mathf.Clamp(_holdDistance + GetScrollDelta() * ScrollSpeed,
                MinimumHoldDistance, _reach);
            _selectedCable.UpdateGrabTarget(ray.GetPoint(_holdDistance));
        }

        private static Vector2 GetMovement() {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;

            if (keyboard == null) {
                return Vector2.zero;
            }

            float x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
            float y = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
            return new Vector2(x, y);
#elif ENABLE_LEGACY_INPUT_MANAGER
            return new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
#else
            return Vector2.zero;
#endif
        }

        private static Vector2 GetLookDelta() {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            return mouse != null ? mouse.delta.ReadValue() : Vector2.zero;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return new Vector2(Input.GetAxis("Mouse X") * 15f, Input.GetAxis("Mouse Y") * 15f);
#else
            return Vector2.zero;
#endif
        }

        private static float GetScrollDelta() {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            return mouse != null ? mouse.scroll.ReadValue().y / 120f : 0f;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.mouseScrollDelta.y;
#else
            return 0f;
#endif
        }

        private static bool GetGrabDown() {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetMouseButtonDown(0);
#else
            return false;
#endif
        }

        private static bool GetGrabUp() {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasReleasedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetMouseButtonUp(0);
#else
            return false;
#endif
        }

        private static bool GetSprintHeld() {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKey(KeyCode.LeftShift);
#else
            return false;
#endif
        }

        private static bool GetSnapDown() {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.E);
#else
            return false;
#endif
        }

        private static bool GetDetachDown() {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.qKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Q);
#else
            return false;
#endif
        }

        private static bool GetUnlockKeyDown() {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Escape);
#else
            return false;
#endif
        }
    }
}
