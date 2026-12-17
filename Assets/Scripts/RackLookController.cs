using UnityEngine;

public class RackLookController : MonoBehaviour {
    [Header("Batas Putar")]
    [SerializeField] private float maxYaw = 25f;     // derajat kiri-kanan
    [SerializeField] private float maxPitch = 15f;   // derajat atas-bawah

    [Header("Dead Zone (sama seperti Rotation Composer)")]
    [Range(0f, 1f)][SerializeField] private float deadZoneWidth = 0.52f;
    [Range(0f, 1f)][SerializeField] private float deadZoneHeight = 0.72f;

    [Header("Kecepatan")]
    [Tooltip("Kecepatan putar (derajat per detik) saat mouse di tepi layar.")]
    [SerializeField] private float rotateSpeed = 60f;

    private Quaternion baseRotation;
    private float yaw;     // sudut kiri-kanan saat ini
    private float pitch;   // sudut atas-bawah saat ini

    private void Awake() {
        baseRotation = transform.rotation;
        enabled = false;   // hanya aktif saat mode rack
    }

    private void Update() {
        float nx = Mathf.Clamp(Input.mousePosition.x / Screen.width * 2f - 1f, -1f, 1f);
        float ny = Mathf.Clamp(Input.mousePosition.y / Screen.height * 2f - 1f, -1f, 1f);

        float fx = ApplyDeadZone(nx, deadZoneWidth);
        float fy = ApplyDeadZone(ny, deadZoneHeight);

        // Kamera bergerak hanya saat mouse di luar dead zone.
        // Di dalam dead zone, fx dan fy bernilai 0 sehingga sudut tetap di tempat.
        yaw = Mathf.Clamp(yaw + fx * rotateSpeed * Time.deltaTime, -maxYaw, maxYaw);
        pitch = Mathf.Clamp(pitch + fy * rotateSpeed * Time.deltaTime, -maxPitch, maxPitch);

        transform.rotation = baseRotation * Quaternion.Euler(-pitch, yaw, 0f);
    }

    // Di dalam zona: 0. Di luar zona: 0 di tepi zona, 1 di tepi layar.
    private static float ApplyDeadZone(float n, float zone) {
        float a = Mathf.Abs(n);
        if (a <= zone) return 0f;
        return Mathf.Sign(n) * Mathf.InverseLerp(zone, 1f, a);
    }
}