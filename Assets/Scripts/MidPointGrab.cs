using CablePhysics;
using UnityEngine;

// Titik tengah kabel. Dipanggil PlayerInteract.
// Interact: pegang titik. Jarak titik dari kamera dikunci saat diambil.
// Titik bergerak menuju pointer dengan kecepatan terbatas, sehingga tidak menembus kabel lain.
// Titik dilepas otomatis jika ditarik melewati panjang kabel dari salah satu ujung.
// Klik kanan sambil melihat Tie kabel ini: semua titik kabel langsung terpasang ke Tie.
// Lepas (Interact/AlternateInteract) dekat Tie: titik menempel. Di tempat lain: titik jatuh.
public class MidPointGrab : MonoBehaviour {
    public static MidPointGrab Instance { get; private set; }

    [SerializeField] private Camera playerCamera;
    [SerializeField] private PlayerInteract player;

    [Header("Gerak")]
    [Tooltip("Kecepatan maksimum (m/s) titik mengikuti pointer. Mencegah titik menembus kabel lain.")]
    [SerializeField, Min(0f)] private float pointMaxSpeed = 3f;

    [Header("Batas Tarik")]
    [Tooltip("Toleransi (meter) sebelum titik dianggap melewati panjang kabel.")]
    [SerializeField, Min(0f)] private float reachTolerance = 0.05f;

    [Tooltip("Waktu (detik) titik boleh melewati batas sebelum dilepas. Mencegah lepas karena getaran sesaat.")]
    [SerializeField, Min(0f)] private float reachGrace = 0.15f;

    private PhysicsCable _cable;
    private CableTidyController _tidy;
    private Transform _point;
    private float _holdDistance;
    private Vector3 _holdWorld;

    // Panjang kabel dari setiap ujung ke titik yang dipegang, dihitung saat diambil.
    private float _maxReachStart;
    private float _maxReachEnd;
    private float _overTime;

    public bool IsHolding => _point != null;

    private Camera Cam => playerCamera != null ? playerCamera : (playerCamera = Camera.main);
    private PlayerInteract Player => player != null ? player : (player = PlayerInteract.Instance);

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(this);
            return;
        }

        Instance = this;
    }

    private void OnDestroy() {
        if (Instance == this) {
            Instance = null;
        }
    }

    private void Update() {
        if (_point == null) {
            return;
        }

        if (_cable == null) {
            ClearHold();
            return;
        }

        Camera cam = Cam;

        if (cam == null) {
            return;
        }

        // Jarak dari kamera tetap sama dengan saat titik diambil.
        _holdWorld = cam.transform.position + cam.transform.forward * _holdDistance;
        _cable.HoldPointSoft(_point, _holdWorld, pointMaxSpeed);

        // Cek jangkauan memakai posisi aktual titik, bukan target pointer.
        if (IsOverReach(out float excess)) {
            _overTime += Time.deltaTime;

            if (_overTime >= reachGrace) {
                Debug.Log($"[MidPoint] '{_point.name}' ditarik melewati panjang kabel " +
                          $"(lebih {excess:F2} m). Titik dilepas.", _cable);
                Drop();
            }
        } else {
            _overTime = 0f;
        }
    }

    // Dipanggil PlayerInteract. Mengembalikan true jika aksi sudah ditangani di sini.
    public bool TryHandleInteract(RaycastHit hit) {
        PlayerInteract p = Player;

        // Tangan berisi objek lain: biarkan PlayerInteract melakukan drop.
        if (p != null && p.IsHoldingSomething) {
            return false;
        }

        // Ujung kabel ditangani CableAttachment.
        if (hit.transform.GetComponentInParent<CableAttachment>() != null) {
            return false;
        }

        PhysicsCable cable = hit.transform.GetComponentInParent<PhysicsCable>();

        if (cable == null) {
            return false;
        }

        int index = cable.FindPointIndex(hit.transform);

        // Hanya titik tengah. Ujung pertama dan terakhir dilewati.
        if (index <= 0 || index >= cable.PointCount - 1) {
            return false;
        }

        Transform point = cable.GetPoint(index);
        CableTidyController tidy = cable.GetComponent<CableTidyController>();

        if (tidy != null && tidy.IsTidied) {
            Debug.Log($"[MidPoint] '{cable.name}' sedang dirapikan. Titik tidak bisa diambil.", cable);
            return true;
        }

        // Titik yang menempel per titik dilepas dulu dari Tie, supaya bisa dipindah.
        if (tidy != null) {
            tidy.Unsnap(point);
        }

        Transform[] pts = cable.GetPointsCached();

        _cable = cable;
        _tidy = tidy;
        _point = point;
        _holdDistance = hit.distance;
        _holdWorld = point.position;
        _overTime = 0f;

        // Panjang kabel dari kedua ujung ke titik ini. Ini batas tarik titik.
        _maxReachStart = PolylineArc(pts, 0, index);
        _maxReachEnd = PolylineArc(pts, index, pts.Length - 1);

        // Mulai dari posisi sekarang, tanpa lonjakan.
        cable.HoldPointSoft(point, _holdWorld, pointMaxSpeed);
        return true;
    }

    // Dipanggil PlayerInteract saat klik kanan dan sedang memegang titik.
    // Jika pemain melihat salah satu Tie kabel ini, semua titik langsung terpasang ke Tie.
    public bool TrySnapAllToAimedTie(Vector3 origin, Vector3 dir, float maxDistance) {
        if (_cable == null || _tidy == null || _point == null) {
            return false;
        }

        if (!_tidy.TryGetAimedTie(origin, dir, maxDistance, out Transform tie)) {
            return false;
        }

        // Lepas hold pointer dulu, supaya tidak menimpa hasil snap.
        // Jika snap gagal, Update memasang hold lagi di frame berikutnya.
        _cable.ReleasePoint(_point);

        if (!_tidy.SnapAllToTies(tie)) {
            return false;
        }

        Debug.Log($"[MidPoint] Semua titik '{_cable.name}' terpasang ke Tie '{tie.name}'.", _cable);
        ClearHold();
        return true;
    }

    // Lepas biasa: menempel ke Tie jika dekat, jika tidak jatuh.
    public void Release() {
        if (_cable == null || _point == null) {
            ClearHold();
            return;
        }

        // Lepas hold pointer dulu. Jika menempel, TrySnap memasang hold baru di posisi Tie.
        _cable.ReleasePoint(_point);

        float nearest = float.MaxValue;
        bool attached = false;

        if (_tidy != null) {
            attached = _tidy.TrySnap(_point, _holdWorld, out nearest);
        }

        if (attached) {
            Debug.Log($"[MidPoint] '{_point.name}' menempel ke Tie.", _cable);
        } else if (_tidy != null && nearest < float.MaxValue) {
            Debug.Log($"[MidPoint] Tie terdekat {nearest:F2} m, di luar Snap Radius " +
                      $"({_tidy.SnapRadius:F2} m). Titik jatuh.", _cable);
        }

        ClearHold();
    }

    // Lepas paksa karena ditarik terlalu jauh: tidak menempel, langsung jatuh.
    private void Drop() {
        if (_cable != null && _point != null) {
            _cable.ReleasePoint(_point);
        }

        ClearHold();
    }

    // Titik melewati panjang kabel jika jaraknya dari salah satu ujung lebih besar dari panjang kabel ke situ.
    private bool IsOverReach(out float excess) {
        excess = 0f;

        Transform[] pts = _cable.GetPointsCached();

        if (pts == null || pts.Length < 2 || _point == null) {
            return false;
        }

        int last = pts.Length - 1;
        Vector3 actual = _point.position;
        float fromStart = Vector3.Distance(actual, pts[0].position) - _maxReachStart;
        float fromEnd = Vector3.Distance(actual, pts[last].position) - _maxReachEnd;

        excess = Mathf.Max(fromStart, fromEnd);
        return excess > reachTolerance;
    }

    private static float PolylineArc(Transform[] pts, int from, int to) {
        float total = 0f;

        for (int i = from; i < to; i++) {
            total += Vector3.Distance(pts[i].position, pts[i + 1].position);
        }

        return total;
    }

    private void ClearHold() {
        _cable = null;
        _tidy = null;
        _point = null;
        _overTime = 0f;
    }
}