using UnityEngine;

public class MatchEntity : MonoBehaviour {
    [Header("Pair References")]
    [SerializeField] private MoveablePair moveablePair;
    [SerializeField] private Transform fixedPair;
    [SerializeField] private MinigamePort port;

    [Header("Moveable Pair Layout")]
    [Tooltip("Paksa MoveablePair berada di posisi tetap relatif ke FixedPair saat mulai.")]
    [SerializeField] private bool autoAlignMoveablePair = true;
    [Tooltip("Offset tambahan lokal dari posisi awal MoveablePair. X = kiri/kanan, Y = atas/bawah. Z diabaikan.")]
    [SerializeField] private Vector3 moveablePairLayoutOffset = Vector3.zero;

    private bool isConnected;
    private bool isCorrectPair;
    private bool isSoldered;

    private Vector3 cachedLocalResetPosition;
    private Quaternion cachedLocalResetRotation;
    private bool hasCachedResetState;

    private void Awake() {
        if (moveablePair == null) {
            moveablePair = GetComponentInChildren<MoveablePair>(true);
        }
        if (port == null) {
            port = GetComponentInChildren<MinigamePort>(true);
        }

        if (autoAlignMoveablePair) {
            AlignMoveablePairToFixed();
        }
    }

    [ContextMenu("Align Moveable Pair To Fixed")]
    public void AlignMoveablePairToFixed() {
        if (moveablePair == null || fixedPair == null) return;

        // Pertahankan jarak X/Y yang sudah diatur di editor, tetapi samakan
        // kedalaman Z dengan FixedPair. Offset Z yang jauh (-0.772) inilah
        // yang membuat MoveablePair terlihat melayang di kiri papan.
        Vector3 currentOffset = moveablePair.transform.localPosition - fixedPair.localPosition;
        currentOffset.z = 0f;

        Vector3 targetLocalPosition = fixedPair.localPosition
            + currentOffset
            + new Vector3(moveablePairLayoutOffset.x, moveablePairLayoutOffset.y, 0f);

        moveablePair.transform.localPosition = targetLocalPosition;
        moveablePair.transform.localRotation = fixedPair.localRotation;

        // Segarkan cache posisi awal MoveablePair agar reset tidak kembali
        // ke posisi lama yang melayang.
        moveablePair.SetPose(moveablePair.transform.position, moveablePair.transform.rotation);
    }

    private void OnEnable() {
        if (moveablePair != null) {
            moveablePair.OnSolderCompleted += HandleSolderCompleted;
            moveablePair.OnSolderReset += HandleSolderReset;
        }
    }

    private void OnDisable() {
        if (moveablePair != null) {
            moveablePair.OnSolderCompleted -= HandleSolderCompleted;
            moveablePair.OnSolderReset -= HandleSolderReset;
        }
    }

    public void SetMaterialToPairs(Material mat) {
        if (mat == null) return;

        ApplyMaterial(moveablePair != null ? moveablePair.transform : null, mat);
        ApplyMaterial(fixedPair, mat);
    }

    private static void ApplyMaterial(Transform target, Material mat) {
        if (target == null) return;

        Renderer rend = target.GetComponent<Renderer>();
        if (rend != null) {
            rend.sharedMaterial = mat;
        }
    }

    public Vector3 GetMoveablePairLocalPosition() {
        return moveablePair != null ? moveablePair.transform.localPosition : Vector3.zero;
    }

    public Quaternion GetMoveablePairLocalRotation() {
        return moveablePair != null ? moveablePair.transform.localRotation : Quaternion.identity;
    }

    public void SetMoveablePairLocalPose(Vector3 localPosition, Quaternion localRotation) {
        if (moveablePair == null) return;

        Transform parentTransform = moveablePair.transform.parent;
        Vector3 worldPosition = parentTransform != null
            ? parentTransform.TransformPoint(localPosition)
            : localPosition;
        Quaternion worldRotation = parentTransform != null
            ? parentTransform.rotation * localRotation
            : localRotation;

        moveablePair.SetPose(worldPosition, worldRotation);
        moveablePair.transform.localPosition = localPosition;
        moveablePair.transform.localRotation = localRotation;
        moveablePair.RefreshCameraDistance();
    }

    public void CacheResetState() {
        if (moveablePair == null) return;
        cachedLocalResetPosition = moveablePair.transform.localPosition;
        cachedLocalResetRotation = moveablePair.transform.localRotation;
        hasCachedResetState = true;
    }

    public void PairObjectInteraction(bool isEntering, MoveablePair collidedMoveable) {
        if (collidedMoveable == null) return;

        if (!isEntering) {
            collidedMoveable.SetConnected(false);
            isConnected = false;
            isCorrectPair = false;
            isSoldered = false;
            NotifySystem();
            return;
        }

        isConnected = true;
        isCorrectPair = (collidedMoveable == moveablePair);
        isSoldered = collidedMoveable.IsSoldered;

        NotifySystem();
    }

    public void NotifySolderCompletedFromPort(MoveablePair collidedMoveable) {
        if (collidedMoveable == null) return;

        isConnected = true;
        isCorrectPair = (collidedMoveable == moveablePair);
        isSoldered = collidedMoveable.IsSoldered;
        NotifySystem();
    }

    public void NotifySolderResetFromPort() {
        isSoldered = false;
        NotifySystem();
    }

    private void HandleSolderCompleted() {
        isSoldered = (moveablePair != null && moveablePair.IsSoldered);
        NotifySystem();
    }

    private void HandleSolderReset() {
        isSoldered = false;
        NotifySystem();
    }

    private void NotifySystem() {
        if (MatchSystemManager.Instance != null) {
            MatchSystemManager.Instance.CheckGameState();
        }
    }

    public bool IsConnected() {
        return isConnected && isSoldered;
    }

    public bool IsMatched() {
        return isConnected && isCorrectPair && isSoldered;
    }

    public void ResetEntityAndPair() {
        isConnected = false;
        isCorrectPair = false;
        isSoldered = false;

        if (port != null) {
            port.ClearOccupant();
        }

        if (moveablePair != null) {
            if (hasCachedResetState) {
                Transform parentTransform = moveablePair.transform.parent;
                Vector3 worldPosition = parentTransform != null
                    ? parentTransform.TransformPoint(cachedLocalResetPosition)
                    : cachedLocalResetPosition;
                Quaternion worldRotation = parentTransform != null
                    ? parentTransform.rotation * cachedLocalResetRotation
                    : cachedLocalResetRotation;

                moveablePair.ResetToPose(worldPosition, worldRotation);
                moveablePair.transform.localPosition = cachedLocalResetPosition;
                moveablePair.transform.localRotation = cachedLocalResetRotation;
                moveablePair.RefreshCameraDistance();
            } else {
                moveablePair.ResetToInitialPose();
            }
        }
    }
}