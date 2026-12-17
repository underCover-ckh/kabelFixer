using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[RequireComponent(typeof(Rigidbody))]
public class MoveablePair : MonoBehaviour {
    public enum TouchTargetType {
        None,
        MinigamePort,
        OtherMoveablePair,
        FixedPairTarget,
        OtherObject
    }

    [Header("Camera & Drag")]
    [SerializeField] private Camera targetCamera;
    [SerializeField] private float dragResponseThreshold = 2f;
    [SerializeField] private float raycastMaxDistance = 200f;

    [Header("Soldering")]
    [SerializeField, Min(0.1f)] private float solderDuration = 1.2f;
    [SerializeField] private bool resetProgressOnRelease = true;

    public event Action<float, bool> OnSolderProgressChanged;
    public event Action OnSolderCompleted;
    public event Action OnSolderReset;
    public event Action<TouchTargetType, Collider> OnTouchEntered;
    public event Action<TouchTargetType, Collider> OnTouchExited;

    private Rigidbody rb;
    private Camera cam;
    private float cameraZDist;

    private Vector3 initialPosition;
    private Quaternion initialRotation;

    private bool connected;
    private bool isDragging;
    private bool isHoldingSolder;
    private bool isSoldered;
    private float solderTimer;

    private MinigamePort snappedPort;
    private MoveablePair touchingOtherPair;
    private MatchEntity ownerMatchEntity;

    public Camera ActiveCamera => cam;
    public bool IsSoldered => isSoldered;
    public float SolderProgress => Mathf.Clamp01(solderTimer / solderDuration);
    public MinigamePort SnappedPort => snappedPort;
    public MoveablePair TouchingOtherPair => touchingOtherPair;

    private void Awake() {
        rb = GetComponent<Rigidbody>();
        ownerMatchEntity = GetComponentInParent<MatchEntity>();

        initialPosition = transform.position;
        initialRotation = transform.rotation;
        ConfigureRigidbody();
    }

    private void ConfigureRigidbody() {
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (rb == null) return;

        rb.useGravity = false;
        rb.isKinematic = true;
    }

    private void Start() {
        ResolveCamera();
        RefreshCameraDistance();
    }

    private void OnEnable() {
        ConfigureRigidbody();
        ResolveCamera();
        RefreshCameraDistance();
    }

    private void ResolveCamera() {
        if (targetCamera != null) {
            cam = targetCamera;
            return;
        }

        if (cam == null || !cam.gameObject.activeInHierarchy) {
            GameObject minigameCamObj = GameObject.Find("MinigameCamera");
            if (minigameCamObj != null && minigameCamObj.TryGetComponent(out Camera foundMinigameCam)) {
                cam = foundMinigameCam;
            } else {
                cam = Camera.main;
            }
        }
    }

    public void RefreshCameraDistance() {
        ResolveCamera();
        if (cam != null) {
            cameraZDist = cam.WorldToScreenPoint(transform.position).z;
        }
    }

    private void Update() {
        HandleDragging();
        HandleSoldering();
    }

    private void HandleDragging() {
        if (!isDragging) return;

        ResolveCamera();
        if (cam == null) return;

        Vector2 mouseScreenPos = GetMousePosition();
        Vector3 screenPosition = new Vector3(mouseScreenPos.x, mouseScreenPos.y, cameraZDist);
        Vector3 newWorldPosition = cam.ScreenToWorldPoint(screenPosition);

        if (!connected) {
            if (TrySnapViaRaycastFromMouse(mouseScreenPos)) {
                return;
            }
            transform.position = newWorldPosition;
        } else if (Vector3.Distance(transform.position, newWorldPosition) > dragResponseThreshold) {
            DisconnectFromPort();
            transform.position = newWorldPosition;
        }
    }

    private bool TrySnapViaRaycastFromMouse(Vector2 mouseScreenPos) {
        if (cam == null) return false;

        Ray ray = cam.ScreenPointToRay(mouseScreenPos);
        RaycastHit[] hits = Physics.RaycastAll(ray, raycastMaxDistance, ~0, QueryTriggerInteraction.Collide);
        if (hits == null || hits.Length == 0) return false;

        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        for (int i = 0; i < hits.Length; i++) {
            Collider hitCol = hits[i].collider;
            if (hitCol == null) continue;
            if (hitCol.transform == transform || hitCol.transform.IsChildOf(transform)) continue;

            MinigamePort port = hitCol.GetComponent<MinigamePort>();
            if (port == null) {
                port = hitCol.GetComponentInParent<MinigamePort>();
            }

            if (port != null && port.CanAcceptMoveable(this)) {
                SnapToPort(port);
                port.SnapFromRaycast(this);
                return true;
            }
        }

        return false;
    }

    public void SnapToPort(MinigamePort port) {
        if (port == null) return;
        if (isSoldered && snappedPort == port) return;

        connected = true;
        isDragging = false;
        snappedPort = port;
        ConfigureRigidbody();
        transform.position = port.transform.position;
        RefreshCameraDistance();
    }

    private void HandleSoldering() {
        if (!connected || isSoldered) return;

        if (isHoldingSolder) {
            solderTimer += Time.deltaTime;
            float progress = SolderProgress;
            OnSolderProgressChanged?.Invoke(progress, false);

            if (solderTimer >= solderDuration) {
                solderTimer = solderDuration;
                isSoldered = true;
                isHoldingSolder = false;
                OnSolderProgressChanged?.Invoke(1f, true);
                OnSolderCompleted?.Invoke();
            }
        }
    }

    public void CompleteSolderFromPort() {
        if (isSoldered) return;

        solderTimer = solderDuration;
        isSoldered = true;
        isHoldingSolder = false;
        OnSolderProgressChanged?.Invoke(1f, true);
        OnSolderCompleted?.Invoke();
    }

    private void OnMouseDown() {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        ConfigureRigidbody();
        RefreshCameraDistance();

        if (connected && !isSoldered) {
            isHoldingSolder = true;
            return;
        }

        isDragging = true;
    }

    private void OnMouseUp() {
        if (isHoldingSolder && !isSoldered) {
            isHoldingSolder = false;
            if (resetProgressOnRelease) {
                solderTimer = 0f;
                OnSolderProgressChanged?.Invoke(0f, false);
            }
        }

        if (isDragging) {
            isDragging = false;
            if (!connected) {
                ResetToPose(initialPosition, initialRotation);
            }
        }
    }

    private Vector2 GetMousePosition() {
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null) {
            return Mouse.current.position.ReadValue();
        }
#endif
        return Input.mousePosition;
    }

    public void SetPose(Vector3 position, Quaternion rotation) {
        ConfigureRigidbody();
        transform.SetPositionAndRotation(position, rotation);
        initialPosition = position;
        initialRotation = rotation;
        RefreshCameraDistance();
    }

    public void ResetToPose(Vector3 position, Quaternion rotation) {
        ResetSolderState(notify: true);
        connected = false;
        isDragging = false;
        snappedPort = null;
        touchingOtherPair = null;

        ConfigureRigidbody();
        initialPosition = position;
        initialRotation = rotation;
        transform.SetPositionAndRotation(position, rotation);
        RefreshCameraDistance();
    }

    public void ResetToInitialPose() {
        ResetSolderState(notify: true);
        connected = false;
        isDragging = false;
        snappedPort = null;
        touchingOtherPair = null;

        ConfigureRigidbody();
        transform.SetPositionAndRotation(initialPosition, initialRotation);
        RefreshCameraDistance();
    }

    public void ResetSolderState(bool notify = true) {
        solderTimer = 0f;
        isSoldered = false;
        isHoldingSolder = false;
        OnSolderProgressChanged?.Invoke(0f, false);
        if (notify) {
            OnSolderReset?.Invoke();
        }
    }

    public void SetConnected(bool value) {
        connected = value;
        if (!connected) {
            snappedPort = null;
            ResetSolderState(notify: true);
        }
    }

    private void DisconnectFromPort() {
        connected = false;
        snappedPort = null;
        ResetSolderState(notify: true);
    }

    private TouchTargetType ClassifyCollider(Collider other, out MinigamePort port, out MoveablePair otherPair) {
        port = null;
        otherPair = null;

        if (other == null) {
            return TouchTargetType.None;
        }

        if (other.TryGetComponent(out port) || other.GetComponentInParent<MinigamePort>() != null) {
            if (port == null) {
                port = other.GetComponentInParent<MinigamePort>();
            }
            return TouchTargetType.MinigamePort;
        }

        if (other.TryGetComponent(out otherPair) || other.GetComponentInParent<MoveablePair>() != null) {
            if (otherPair == null) {
                otherPair = other.GetComponentInParent<MoveablePair>();
            }
            if (otherPair != null && otherPair != this) {
                return TouchTargetType.OtherMoveablePair;
            }
        }

        if (ownerMatchEntity != null && other.transform.IsChildOf(ownerMatchEntity.transform) && other.GetComponent<MoveablePair>() == null && other.GetComponent<MinigamePort>() == null) {
            return TouchTargetType.FixedPairTarget;
        }

        return TouchTargetType.OtherObject;
    }

    private void OnTriggerEnter(Collider other) {
        TouchTargetType touchedType = ClassifyCollider(other, out MinigamePort port, out MoveablePair otherPair);
        OnTouchEntered?.Invoke(touchedType, other);

        switch (touchedType) {
            case TouchTargetType.MinigamePort:
                if (port == null) return;
                if (isSoldered && snappedPort == port) return;
                if (!port.CanAcceptMoveable(this)) return;

                SnapToPort(port);
                break;

            case TouchTargetType.OtherMoveablePair:
                touchingOtherPair = otherPair;
                break;

            case TouchTargetType.FixedPairTarget:
            case TouchTargetType.OtherObject:
                break;
        }
    }

    private void OnTriggerExit(Collider other) {
        TouchTargetType exitedType = ClassifyCollider(other, out MinigamePort port, out MoveablePair otherPair);

        if (exitedType == TouchTargetType.OtherMoveablePair && touchingOtherPair == otherPair) {
            touchingOtherPair = null;
        }

        if (exitedType == TouchTargetType.MinigamePort && snappedPort == port) {
            snappedPort = null;
        }

        OnTouchExited?.Invoke(exitedType, other);
    }
}