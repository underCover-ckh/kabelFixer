using StarterAssets;
using Unity.Cinemachine;
using UnityEngine;

public class RackServer : MonoBehaviour, IInteractable {
    [Header("Kamera")]
    [SerializeField] private CinemachineCamera cameraFollowPlayer;
    [SerializeField] private CinemachineCamera rackCamera;
    [SerializeField] private MousePosition3D mousePosition3D;

    [Header("Kabel")]
    [SerializeField] private MouseCableGrabber mouseCableGrabber;

    [Header("Player Input")]
    [SerializeField] private StarterAssetsInputs playerInput;

    [Header("Debug")]
    [SerializeField] private bool logIfRackCameraDisabled = true;

    private bool isOnRack = false;
    private bool wasRackCamActive = false;
    private Collider rackCollider;

    // Jumlah rak yang sedang dibuka. Dipakai PlayerInteract supaya highlight di
    // mode rak mengikuti kursor mouse (kursor bebas), bukan tengah kamera.
    private static int activeRackCount;
    private bool rackCounted;

    public static bool AnyRackActive => activeRackCount > 0;

    public bool IsOnRack => isOnRack;
    public CinemachineCamera RackCamera => rackCamera;

    private void Start() {
        rackCollider = GetComponent<Collider>();

        // Referensi di scene bisa kosong walaupun MouseCableGrabber ada di child prefab.
        // Tanpa ini, grabber tetap aktif di mode FPS dan merebut klik kiri kabel dari
        // PlayerInteract/ObjectGrabPoint.
        if (mouseCableGrabber == null) {
            mouseCableGrabber = GetComponentInChildren<MouseCableGrabber>(true);
        }

        if (rackCamera != null) rackCamera.enabled = false;
        if (mouseCableGrabber != null) mouseCableGrabber.enabled = false;
    }

    private void Update() {
        if (isOnRack && Input.GetKeyDown(KeyCode.Escape)) {
            ExitRack();
        }

        // Melacak jika ada skrip lain yang tiba-tiba mematikan rackCamera saat masih di mode rak
        if (logIfRackCameraDisabled && isOnRack && rackCamera != null) {
            if (wasRackCamActive && !rackCamera.enabled) {
                Debug.LogWarning("[RackServer] rackCamera tiba-tiba nonaktif saat isOnRack = true! Cek skrip lain yang mengubah rackCamera.enabled atau SetActive.", this);
            }
            wasRackCamActive = rackCamera.enabled;
        }
    }

    public void Interact() {
        // Hanya masuk ke mode rak; keluar ditangani oleh tombol Escape agar klik kiri tidak memicu ExitRack
        if (!isOnRack) {
            EnterRack();
        }
    }

    private void SetRackCounted(bool active) {
        if (rackCounted == active) {
            return;
        }

        rackCounted = active;
        activeRackCount = Mathf.Max(0, activeRackCount + (active ? 1 : -1));
    }

    private void OnDisable() {
        // Jaga-jaga jika objek rak dinonaktifkan saat masih di mode rak.
        SetRackCounted(false);
    }

    private void EnterRack() {
        isOnRack = true;
        SetRackCounted(true);

        // Nyalakan kamera rak dulu, baru matikan kamera Player
        if (rackCamera != null) {
            rackCamera.enabled = true;
            wasRackCamActive = true;
        }
        if (cameraFollowPlayer != null) cameraFollowPlayer.enabled = false;

        // Bebaskan kursor dan matikan sementara input StarterAssets agar klik kiri tidak mengunci kursor kembali
        if (playerInput != null) {
            playerInput.SetCursorLocked(false);
            playerInput.cursorInputForLook = false;
            playerInput.enabled = false;
        }

        if (rackCollider != null) rackCollider.enabled = false;
        if (mouseCableGrabber != null) mouseCableGrabber.enabled = true;
    }

    private void ExitRack() {
        isOnRack = false;
        SetRackCounted(false);
        wasRackCamActive = false;

        if (rackCamera != null) rackCamera.enabled = false;
        if (cameraFollowPlayer != null) cameraFollowPlayer.enabled = true;

        // Aktifkan kembali input StarterAssets dan kunci kursor
        if (playerInput != null) {
            playerInput.enabled = true;
            playerInput.SetCursorLocked(true);
            playerInput.cursorInputForLook = true;
        }

        if (rackCollider != null) rackCollider.enabled = true;
        if (mouseCableGrabber != null) mouseCableGrabber.enabled = false;
    }
}
