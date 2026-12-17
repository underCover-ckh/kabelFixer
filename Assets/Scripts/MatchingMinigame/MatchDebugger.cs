using UnityEngine;

public class MatchDebugger : MonoBehaviour {
    [Header("Settings")]
    [SerializeField] private Camera targetCamera;
    [SerializeField] private bool showDebugLogs = true;

    private void Start() {
        if (targetCamera == null) {
            targetCamera = Camera.main;
        }
    }

    private void Update() {
        TrackMouseWorldPosition();
    }

    private void TrackMouseWorldPosition() {
        if (targetCamera == null) return;

        // Mendapatkan posisi mouse di layar
        Vector3 mouseScreenPos = Input.mousePosition;

        // Menggunakan jarak Z kamera atau rata-rata posisi objek kabel
        float zDistance = 10f;
        Vector3 mouseScreenWithZ = new Vector3(mouseScreenPos.x, mouseScreenPos.y, zDistance);
        Vector3 mouseWorldPos = targetCamera.ScreenToWorldPoint(mouseScreenWithZ);

        if (showDebugLogs) {
            // Cetak posisi mouse ke Console Unity untuk pengecekan
            // Debug.Log($"[DEBUG] Mouse Screen: {mouseScreenPos} | Mouse World: {mouseWorldPos}");
        }
    }

    // Fungsi statis untuk memeriksa jarak antara MoveablePair dan MinigamePort secara manual
    public static void CheckPairAndPortDistance(MoveablePair moveablePair, MinigamePort targetPort) {
        if (moveablePair == null || targetPort == null) return;

        float distance = Vector3.Distance(moveablePair.transform.position, targetPort.transform.position);
        Debug.Log($"[DEBUG] Jarak {moveablePair.name} ke MinigamePort {targetPort.name}: {distance}");
    }
}