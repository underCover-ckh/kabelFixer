using System.Collections.Generic;
using CablePhysics;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

// Satu kabel, dua state:
//   Hanging (awal): menjuntai di Rest Pose.
//   Tied: rapi di Tied Pose.
// Perpindahan state seketika (snap): setiap Point langsung ke posisi rekamannya masing-masing.
// Pose direkam di editor lewat menu konteks komponen.
// Jika Tied Pose belum ada, dipakai cadangan: interpolasi di antara TieSpot.
// Pengikatan tidak lagi terjadi lewat klik. Titik ditempel satu per satu (OwnTieDrag)
// atau semua titik sekaligus lewat SnapAllOwnTies / TidyForced.
public class CableTidyController : MonoBehaviour, IInteractable {
    [System.Serializable]
    public struct TieSpot {
        [Tooltip("Point kabel yang diikat.")]
        public Transform point;
        [Tooltip("GameObject kosong di posisi cable tie pada tray.")]
        public Transform tie;
    }

    private enum State { Hanging, Tied }

    [Header("Referensi")]
    [SerializeField] private PhysicsCable cable;

    [Header("Pose (pakai tombol Rekam di Inspector, mode Edit)")]
    [Tooltip("Posisi setiap Point saat menjuntai. Disimpan relatif terhadap root kabel.")]
    [SerializeField, HideInInspector] private Vector3[] restPose;
    [Tooltip("Posisi setiap Point saat rapi. Disimpan relatif terhadap root kabel.")]
    [SerializeField, HideInInspector] private Vector3[] tiedPose;

    [Header("Cadangan: Cable Tie (dipakai jika Tied Pose belum direkam)")]
    [Tooltip("Parent dari semua GameObject Tie. Dipakai untuk mengisi daftar Tie otomatis.")]
    [SerializeField] private Transform tieRoot;
    [Tooltip("Jarak maksimum (meter) antara Tie dan Point saat Auto Pasangkan.")]
    [SerializeField, Min(0.001f)] private float maxPairDistance = 0.1f;
    [Tooltip("Daftar pasangan Point kabel dan Tie. Bisa diisi otomatis lewat tombol di Inspector.")]
    [SerializeField] private TieSpot[] ties;
    [Tooltip("Geser posisi semua Tie saat Point menempel (meter).")]
    [SerializeField] private Vector3 tieOffset = Vector3.zero;
    [Tooltip("Seberapa jauh kabel melengkung ke bawah di antara dua Tie (meter).")]
    [SerializeField, Min(0f)] private float sagAmount = 0f;
    [Tooltip("Arah lengkungan kabel di antara dua Tie.")]
    [SerializeField] private Vector3 sagDirection = Vector3.down;

    [Header("Menempel per titik")]
    [Tooltip("Titik yang dilepas dalam jarak ini dari Tie akan menempel ke Tie tersebut (meter).")]
    [SerializeField, Min(0.01f)] private float snapRadius = 0.25f;
    [Tooltip("Seberapa dekat (meter) garis pandang harus ke Tie agar Tie itu dianggap sedang dilihat.")]
    [SerializeField, Min(0.01f)] private float aimRadius = 0.15f;

    [Header("Alternate Interact")]
    [Tooltip("Kedalaman tumpang-tindih minimum (meter) agar dua kabel dianggap menempel. " +
             "Jika menempel, CableTidy tidak bisa diaktifkan lewat AlternateInteract.")]
    [SerializeField, Min(0f)] private float touchTolerance = 0.001f;

    [Header("Uji Coba (Play)")]
    [Tooltip("Jika aktif, saat Play dimulai semua Point yang sudah dipasangkan ke Tie ditahan di posisi Tie-nya " +
             "sehingga tidak bisa bergerak/jatuh. Point lain tetap mengikuti fisika.")]
    [SerializeField, HideInInspector] private bool holdAtTiesOnPlay;

    private Transform[] _points;
    private Vector3[] _scenePositions;   // posisi Hanging (Rest Pose, atau posisi scene jika belum direkam)
    private float[] _sceneArc;           // jarak dari ujung 0 sepanjang kabel menjuntai
    private Vector3[] _targets;          // tujuan setiap Point untuk transisi terakhir

    // Titik yang menempel per titik: indeks Point -> posisi, dan indeks Point -> Tie-nya.
    private readonly Dictionary<int, Vector3> _snapped = new Dictionary<int, Vector3>();
    private readonly Dictionary<int, Transform> _snapTie = new Dictionary<int, Transform>();

    // Indeks Point yang sedang ditahan di posisi Tie oleh opsi "Tahan ... saat Play".
    private readonly HashSet<int> _playHeld = new HashSet<int>();

    private State _state = State.Hanging;

    // Dipanggil setiap kabel berpindah antara Hanging dan Tied.
    // Dipakai untuk menyinkronkan visual pita pengikat.
    public event System.Action<CableTidyController> OnStateChanged;

    public bool IsTidied => _state == State.Tied;
    public string StateName => _state.ToString();
    public int TieTotal => ties != null ? ties.Length : 0;
    public float SnapRadius => snapRadius;
    public Transform TieRoot => tieRoot;
    public Vector3 TieOffset => tieOffset;
    public bool HoldAtTiesOnPlay => holdAtTiesOnPlay;

    // Ringkasan untuk Inspector dan skrip lain.
    public PhysicsCable Cable => cable != null ? cable : GetComponent<PhysicsCable>();
    public int PointCount => Cable != null ? Cable.PointCount : 0;
    public int SnappedPointCount => _snapped.Count;
    public int PlayHeldPointCount => _playHeld.Count;
    public int RestPosePointCount => restPose != null ? restPose.Length : 0;
    public int TiedPosePointCount => tiedPose != null ? tiedPose.Length : 0;
    public bool HasTies => ties != null && ties.Length > 0;

    public bool HasRestPose => restPose != null && cable != null
                               && restPose.Length > 0 && restPose.Length == cable.PointCount;

    public bool HasTiedPose => tiedPose != null && cable != null
                               && tiedPose.Length > 0 && tiedPose.Length == cable.PointCount;

    public int ValidTieCount {
        get {
            if (cable == null || ties == null) {
                return 0;
            }

            int n = 0;

            foreach (TieSpot t in ties) {
                if (t.point != null && t.tie != null && cable.FindPointIndex(t.point) >= 0) {
                    n++;
                }
            }

            return n;
        }
    }

    // True jika ada kabel lain yang menempel/menyentuh kabel ini.
    // Dipakai untuk mencegah CableTidy diaktifkan saat kabel masih kusut/menempel.
    public bool IsTouchingAnotherCable() {
        PhysicsCable target = Cable;

        if (target == null) {
            return false;
        }

        CableSimulationManager manager = CableSimulationManager.Instance;

        return manager != null && manager.IsTouchingOtherCable(target, touchTolerance);
    }

    private void Reset() {
        if (cable == null) {
            cable = GetComponent<PhysicsCable>();
        }
    }

    private void Awake() {
        if (cable == null) {
            cable = GetComponent<PhysicsCable>();
        }

        if (cable == null) {
            Debug.LogError("[CableTidy] Cable belum diisi.", this);
            enabled = false;
            return;
        }

        _points = cable.GetPointsCached();

        if (_points == null || _points.Length < 2) {
            Debug.LogError("[CableTidy] Kabel minimal punya 2 Point.", this);
            enabled = false;
            return;
        }

        int n = _points.Length;
        _scenePositions = new Vector3[n];
        _sceneArc = new float[n];
        _targets = new Vector3[n];

        bool useRest = HasRestPose;

        if (restPose != null && restPose.Length != n) {
            Debug.LogWarning($"[CableTidy] Rest Pose berisi {restPose.Length} posisi, tetapi kabel punya {n} Point. " +
                             "Rekam ulang Rest Pose.", this);
        }

        for (int i = 0; i < n; i++) {
            _scenePositions[i] = useRest
                ? cable.transform.TransformPoint(restPose[i])
                : _points[i].position;
        }

        if (useRest) {
            for (int i = 0; i < n; i++) {
                if (Vector3.Distance(_points[i].position, _scenePositions[i]) > 0.01f) {
                    Debug.LogWarning("[CableTidy] Posisi Point di scene berbeda dari Rest Pose. " +
                                     "Jalankan 'Apply Rest Pose ke Point' di editor sebelum menyimpan scene.", this);
                    break;
                }
            }
        }

        float arc = 0f;

        for (int i = 0; i < n; i++) {
            if (i > 0) {
                arc += Vector3.Distance(_scenePositions[i - 1], _scenePositions[i]);
            }

            _sceneArc[i] = arc;
        }
    }

    private void Start() {
        if (holdAtTiesOnPlay) {
            HoldPairedPointsNow();
        }
    }

    // IInteractable. Klik tidak lagi mengikat kabel.
    // Pengikatan hanya terjadi lewat drag per titik (OwnTieDrag) atau RackTieCompletion.
    public void Interact() {
        // Sengaja kosong.
    }

    // Mencari kabel tray yang paling dekat dengan garis pandang. Dipakai saat raycast
    // mengenai tray atau mesh kabel, bukan Point kabel, supaya AlternateInteract tetap
    // mengenai kabel yang sedang dilihat.
    public static bool TryFindClosestToRay(Vector3 origin, Vector3 direction, float maxDistance,
        float maxRadius, out CableTidyController closest) {
        closest = null;

        if (direction.sqrMagnitude < 0.000001f) {
            return false;
        }

        direction.Normalize();
        float best = maxRadius;

        foreach (CableTidyController tidy in FindObjectsByType<CableTidyController>(FindObjectsSortMode.None)) {
            if (tidy == null || !tidy.isActiveAndEnabled) {
                continue;
            }

            PhysicsCable targetCable = tidy.Cable;

            if (targetCable == null) {
                continue;
            }

            Transform[] pts = targetCable.GetPointsCached();

            if (pts == null) {
                continue;
            }

            foreach (Transform point in pts) {
                if (point == null) {
                    continue;
                }

                Vector3 to = point.position - origin;
                float along = Vector3.Dot(to, direction);

                if (along < 0f || along > maxDistance) {
                    continue;
                }

                float perpendicular = Vector3.Cross(direction, to).magnitude;

                if (perpendicular < best) {
                    best = perpendicular;
                    closest = tidy;
                }
            }
        }

        return closest != null;
    }

    // Hanging -> Tied: seketika. Setiap Point langsung ke posisi rapinya.
    public void Tidy() {
        if (IsTidied) {
            return;
        }

        if (IsTouchingAnotherCable()) {
            Debug.LogWarning($"[CableTidy] '{name}' tidak bisa dirapikan karena menempel dengan kabel lain.", this);
            return;
        }

        ApplyTied("Tied Pose / TieSpot");
    }

    // Hanging -> Tied tanpa cek "menempel kabel lain".
    // Dipakai RackTieCompletion dan OwnTieDrag: kabel sudah dipastikan siap diikat.
    public bool TidyForced() {
        if (IsTidied) {
            return true;
        }

        return ApplyTied("dipaksa");
    }

    // Menahan semua Point yang sudah dipasangkan ke Tie (pasangan valid di daftar ties)
    // di posisi tie.position + tieOffset, tanpa mengubah state Hanging/Tied.
    // Point lain tidak disentuh dan tetap disimulasikan bebas oleh PhysicsCable.
    // Dipakai opsi "Tahan Point yang dipasangkan saat Play" dan tombol di Inspector.
    public int HoldPairedPointsNow() {
        PhysicsCable c = Cable;

        if (c == null || ties == null) {
            return 0;
        }

        Transform[] pts = c.GetPointsCached();

        if (pts == null || pts.Length < 3) {
            return 0;
        }

        int held = 0;

        foreach (TieSpot t in ties) {
            if (t.point == null || t.tie == null) {
                continue;
            }

            int idx = c.FindPointIndex(t.point);

            // Hanya Point interior yang belum dipegang lewat konfigurasi PhysicsCable.
            if (idx <= 0 || idx >= pts.Length - 1 || c.IsConfiguredHeldIndex(idx)) {
                continue;
            }

            if (!_playHeld.Add(idx)) {
                continue;
            }

            c.HoldPointAt(t.point, t.tie.position + tieOffset);
            held++;
        }

        if (held > 0) {
            Debug.Log($"[CableTidy] {held} Point yang dipasangkan ditahan di Posisi Tie.", this);
        } else {
            Debug.LogWarning("[CableTidy] Opsi tahan Point terpasang aktif, " +
                             "tetapi belum ada pasangan Point-Tie yang valid.", this);
        }

        return held;
    }

    // Melepas semua Point yang ditahan oleh HoldPairedPointsNow (Point lain tidak disentuh).
    public void ReleasePlayHeldPoints() {
        if (_playHeld.Count == 0) {
            return;
        }

        PhysicsCable c = Cable;

        if (c != null && !IsTidied) {
            Transform[] pts = c.GetPointsCached();

            if (pts != null) {
                foreach (int idx in _playHeld) {
                    if (idx > 0 && idx < pts.Length - 1 && pts[idx] != null && !_snapped.ContainsKey(idx)) {
                        c.ReleasePoint(pts[idx]);
                    }
                }
            }
        }

        _playHeld.Clear();
    }

    private bool ApplyTied(string note) {
        if (!BuildTargets()) {
            return false;
        }

        ApplyTargetsInstant(true);
        SetState(State.Tied);

        string source = HasTiedPose ? "Tied Pose" : "TieSpot";
        Debug.Log($"[CableTidy] '{name}' -> Tied ({_points.Length} Point, sumber {source}, {note}).", this);
        return true;
    }

    // Tied -> Hanging: seketika kembali ke posisi menjuntai, lalu dilepas dan jatuh secara alami.
    public void Untidy() {
        if (_state == State.Hanging) {
            return;
        }

        for (int i = 0; i < _points.Length; i++) {
            _targets[i] = _snapped.TryGetValue(i, out Vector3 snapPos) ? snapPos : _scenePositions[i];
        }

        // Saat dibuka, hanya titik yang menempel per titik (snapped) yang tetap di-pin.
        // Held Points dari Inspector tidak disentuh.
        ApplyTargetsInstant(false);
        SetState(State.Hanging);
    }

    // Mengubah state kabel dan memberi tahu pengamat.
    private void SetState(State state) {
        if (_state == state) {
            return;
        }

        _state = state;
        _playHeld.Clear();
        OnStateChanged?.Invoke(this);
    }

    // Posisi dan arah ikatan pada Tied Position, dipakai untuk menempatkan visual cable tie.
    // t = 0 di ujung pertama, t = 1 di ujung kedua. Hanya membaca _targets, jadi harus
    // dipanggil setelah BuildTargets (misalnya saat kabel sudah Tied).
    public bool TryGetTieAnchor(float t, out Vector3 position, out Vector3 tangent) {
        position = Vector3.zero;
        tangent = Vector3.forward;

        if (cable == null || _points == null || _targets == null) {
            return false;
        }

        int n = _points.Length;

        if (n < 3) {
            return false;
        }

        int index = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(t) * (n - 1)), 1, n - 2);
        Vector3 dir = _targets[index + 1] - _targets[index - 1];

        if (dir.sqrMagnitude < 0.000001f) {
            dir = _targets[index + 1] - _targets[index];
        }

        if (dir.sqrMagnitude < 0.000001f) {
            return false;
        }

        position = _targets[index];
        tangent = dir.normalized;
        return true;
    }

    // Posisi dan arah ikatan pada posisi kabel saat ini (masih menjuntai).
    public bool TryGetCurrentAnchor(float t, out Vector3 position, out Vector3 tangent) {
        position = Vector3.zero;
        tangent = Vector3.forward;

        PhysicsCable c = Cable;

        if (c == null) {
            return false;
        }

        Transform[] points = c.GetPointsCached();

        if (points == null || points.Length < 3) {
            return false;
        }

        int n = points.Length;
        int index = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(t) * (n - 1)), 1, n - 2);

        if (points[index] == null || points[index + 1] == null || points[index - 1] == null) {
            return false;
        }

        Vector3 dir = points[index + 1].position - points[index - 1].position;

        if (dir.sqrMagnitude < 0.000001f) {
            dir = points[index + 1].position - points[index].position;
        }

        if (dir.sqrMagnitude < 0.000001f) {
            return false;
        }

        position = points[index].position;
        tangent = dir.normalized;
        return true;
    }

    // Hanya Point yang terikat Tie (TieSpot atau menempel per titik) yang dipindahkan ke _targets, seketika.
    // Point lain tidak disentuh dan dibiarkan dihitung ulang oleh fisika, sehingga kabel tidak melompat.
    // Held Points dari Inspector (IsConfiguredHeldIndex) tidak disentuh sama sekali.
    // Ujung yang tertancap socket dilewati.
    // pinTies = true: semua Point yang tidak tertancap socket ikut pindah ke Tied Pose.
    // pinTies = false: semua Point kembali ke posisi semula; hanya yang menempel per titik (snapped) yang tetap di-pin.
    private void ApplyTargetsInstant(bool pinTies) {
        for (int i = 0; i < _points.Length; i++) {
            CableAttachment end = cable.GetEndAttachment(i);
            bool attached = end != null && end.IsAttached;

            if (attached || cable.IsConfiguredHeldIndex(i)) {
                continue;
            }

            cable.HoldPointAt(_points[i], _targets[i]);

            bool pin = pinTies || _snapped.ContainsKey(i);

            if (!pin) {
                cable.ReleasePoint(_points[i]);
            }
        }
    }

    // Mengisi _targets: posisi rapi setiap Point.
    // Prioritas: Tied Pose > cadangan interpolasi TieSpot. Titik yang dipasangkan ke
    // Tie selalu menempel tepat ke Tie-nya masing-masing, mengalahkan Tied Pose.
    private bool BuildTargets() {
        int n = _points.Length;

        if (HasTiedPose) {
            for (int i = 0; i < n; i++) {
                _targets[i] = cable.transform.TransformPoint(tiedPose[i]);
            }

            foreach (KeyValuePair<int, Vector3> kv in _snapped) {
                _targets[kv.Key] = kv.Value;
            }

            ApplyAssignedTies();
            return true;
        }

        // Cadangan: interpolasi di antara TieSpot.
        var byIndex = new Dictionary<int, Vector3>();

        if (ties != null) {
            foreach (TieSpot t in ties) {
                if (t.point == null || t.tie == null) {
                    continue;
                }

                int idx = cable.FindPointIndex(t.point);

                // Tie yang sudah dipakai titik lain lewat snap tidak ikut dihitung sebagai sumber interpolasi.
                if (idx < 0 || _snapTie.ContainsValue(t.tie)) {
                    continue;
                }

                byIndex[idx] = t.tie.position + tieOffset;
            }
        }

        foreach (KeyValuePair<int, Vector3> kv in _snapped) {
            byIndex[kv.Key] = kv.Value;
        }

        if (byIndex.Count < 2) {
            Debug.LogWarning("[CableTidy] Belum ada Tied Pose, dan kurang dari 2 titik terikat ke Tie. " +
                             "Rekam Tied Pose di editor, atau isi TieSpot.", this);
            return false;
        }

        var keys = new List<int>(byIndex.Keys);
        keys.Sort();

        int m = keys.Count;
        float[] tieS = new float[m];
        Vector3[] tieP = new Vector3[m];

        for (int k = 0; k < m; k++) {
            tieS[k] = _sceneArc[keys[k]];
            tieP[k] = byIndex[keys[k]];
        }

        Vector3 sag = SafeDirection(sagDirection, Vector3.down) * sagAmount;

        for (int i = 0; i < n; i++) {
            _targets[i] = SampleTies(_sceneArc[i], tieS, tieP, sag);
        }

        ApplyAssignedTies();
        return true;
    }

    // Semua Point yang dipasangkan di daftar Tie langsung menempel tepat ke Tie-nya.
    // Dipanggil terakhir supaya posisi Tie selalu menang atas Tied Pose atau posisi interpolasi.
    // Titik yang sudah menempel per titik ke Tie lain (_snapped) tidak ditimpa.
    private void ApplyAssignedTies() {
        if (ties == null || cable == null) {
            return;
        }

        foreach (TieSpot t in ties) {
            if (t.point == null || t.tie == null) {
                continue;
            }

            int idx = cable.FindPointIndex(t.point);

            if (idx < 0 || _snapped.ContainsKey(idx)) {
                continue;
            }

            _targets[idx] = t.tie.position + tieOffset;
        }
    }

    // Posisi satu Point berdasarkan jarak sepanjang kabel asli (cadangan).
    private static Vector3 SampleTies(float s, float[] tieS, Vector3[] tieP, Vector3 sag) {
        int m = tieS.Length;

        if (s <= tieS[0]) {
            Vector3 dir = SafeDirection(tieP[0] - tieP[1], Vector3.right);
            return tieP[0] + dir * (tieS[0] - s);
        }

        if (s >= tieS[m - 1]) {
            Vector3 dir = SafeDirection(tieP[m - 1] - tieP[m - 2], Vector3.right);
            return tieP[m - 1] + dir * (s - tieS[m - 1]);
        }

        for (int k = 0; k < m - 1; k++) {
            if (s > tieS[k + 1]) {
                continue;
            }

            float span = tieS[k + 1] - tieS[k];
            float t = span > 0.000001f ? Mathf.Clamp01((s - tieS[k]) / span) : 0f;
            Vector3 p = Vector3.Lerp(tieP[k], tieP[k + 1], t);
            return p + sag * Mathf.Sin(Mathf.PI * t);
        }

        return tieP[m - 1];
    }

    private static Vector3 SafeDirection(Vector3 v, Vector3 fallback) {
        return v.sqrMagnitude > 0.000001f ? v.normalized : fallback;
    }

    // ------------------------------------------------------------------
    // Pasang langsung: semua titik ke Tie, saat pemain melihat Tie kabel ini
    // ------------------------------------------------------------------

    // Mencari Tie dari TieSpot yang sedang dilihat pemain (garis pandang dekat dengan Tie).
    public bool TryGetAimedTie(Vector3 origin, Vector3 dir, float maxDistance, out Transform tie) {
        tie = null;

        if (ties == null || cable == null) {
            return false;
        }

        float best = aimRadius;

        foreach (TieSpot t in ties) {
            if (t.tie == null || t.point == null || cable.FindPointIndex(t.point) < 0) {
                continue;
            }

            Vector3 to = t.tie.position + tieOffset - origin;
            float along = Vector3.Dot(to, dir);

            if (along < 0f || along > maxDistance) {
                continue;
            }

            float perpendicular = Vector3.Cross(dir, to).magnitude;

            if (perpendicular < best) {
                best = perpendicular;
                tie = t.tie;
            }
        }

        return tie != null;
    }

    // Semua titik langsung ke posisi rapinya, seketika. aimedTie harus berasal dari TieSpot kabel ini.
    public bool SnapAllToTies(Transform aimedTie) {
        if (!IsSpotTie(aimedTie)) {
            Debug.LogWarning("[CableTidy] Tie yang dilihat bukan milik kabel ini.", this);
            return false;
        }

        if (!BuildTargets()) {
            return false;
        }

        ApplyTargetsInstant(true);
        SetState(State.Tied);
        return true;
    }

    private bool IsSpotTie(Transform tie) {
        if (tie == null || ties == null || cable == null) {
            return false;
        }

        foreach (TieSpot t in ties) {
            if (t.tie == tie && t.point != null && cable.FindPointIndex(t.point) >= 0) {
                return true;
            }
        }

        return false;
    }

    // ------------------------------------------------------------------
    // Menempel per titik
    // ------------------------------------------------------------------

    public bool IsSnapped(Transform point) {
        int idx = IndexOf(point);
        return idx >= 0 && _snapped.ContainsKey(idx);
    }

    // Mengembalikan Tie milik titik ini dari daftar TieSpot.
    public bool TryGetOwnTie(Transform point, out Transform tie) {
        tie = null;

        if (ties == null || cable == null || point == null) {
            return false;
        }

        foreach (TieSpot t in ties) {
            if (t.point == point && t.tie != null) {
                tie = t.tie;
                return true;
            }
        }

        return false;
    }

    // Menempelkan titik HANYA ke Tie miliknya sendiri, jika dilepas dalam snapRadius.
    public bool TrySnapToOwnTie(Transform point, Vector3 worldPosition) {
        int idx = IndexOf(point);

        if (idx <= 0 || idx >= _points.Length - 1) {
            return false;
        }

        if (!TryGetOwnTie(point, out Transform tie)) {
            return false;
        }

        if (IsTieTakenByOther(tie, idx)) {
            return false;
        }

        Vector3 pos = tie.position + tieOffset;

        if (Vector3.Distance(worldPosition, pos) > snapRadius) {
            return false;
        }

        _snapped[idx] = pos;
        _snapTie[idx] = tie;
        _playHeld.Remove(idx);
        cable.HoldPointAt(point, pos);
        return true;
    }

    // Menempelkan semua titik yang punya TieSpot langsung ke Tie miliknya, tanpa cek jarak.
    // Titik yang sudah menempel dan Tie yang sudah dipakai dilewati.
    // Mengembalikan jumlah titik yang baru ditempel.
    public int SnapAllOwnTies() {
        if (cable == null || ties == null || _points == null) {
            return 0;
        }

        int count = 0;

        foreach (TieSpot t in ties) {
            if (t.point == null || t.tie == null) {
                continue;
            }

            int idx = IndexOf(t.point);

            if (idx <= 0 || idx >= _points.Length - 1) {
                continue;
            }

            if (_snapped.ContainsKey(idx) || IsTieTakenByOther(t.tie, idx)) {
                continue;
            }

            Vector3 pos = t.tie.position + tieOffset;
            _snapped[idx] = pos;
            _snapTie[idx] = t.tie;
            _playHeld.Remove(idx);
            cable.HoldPointAt(t.point, pos);
            count++;
        }

        return count;
    }

    // Menempelkan titik ke Tie terdekat dalam Snap Radius. Dipanggil saat titik dilepas.
    public bool TrySnap(Transform point, Vector3 worldPosition, out float nearestDistance) {
        nearestDistance = float.MaxValue;

        if (_points == null) {
            return false;
        }

        int idx = IndexOf(point);

        if (idx <= 0 || idx >= _points.Length - 1) {
            return false;
        }

        Transform best = null;

        foreach (Transform tie in GatherTieTransforms()) {
            if (IsTieTakenByOther(tie, idx)) {
                continue;
            }

            float d = Vector3.Distance(worldPosition, tie.position + tieOffset);

            if (d < nearestDistance) {
                nearestDistance = d;
                best = tie;
            }
        }

        if (best == null || nearestDistance > snapRadius) {
            return false;
        }

        Vector3 pos = best.position + tieOffset;
        _snapped[idx] = pos;
        _snapTie[idx] = best;
        _playHeld.Remove(idx);
        cable.HoldPointAt(point, pos);
        return true;
    }

    // Melepas titik dari Tie, supaya bisa dipegang dan dipindah lagi.
    public void Unsnap(Transform point) {
        int idx = IndexOf(point);

        if (idx < 0) {
            return;
        }

        _snapped.Remove(idx);
        _snapTie.Remove(idx);
        _playHeld.Remove(idx);
    }

    private int IndexOf(Transform point) {
        return cable != null && point != null ? cable.FindPointIndex(point) : -1;
    }

    private bool IsTieTakenByOther(Transform tie, int idx) {
        foreach (KeyValuePair<int, Transform> kv in _snapTie) {
            if (kv.Key != idx && kv.Value == tie) {
                return true;
            }
        }

        return false;
    }

    // Semua Tie yang tersedia: dari daftar TieSpot dan dari Tie Root.
    private List<Transform> GatherTieTransforms() {
        var list = new List<Transform>();

        if (ties != null) {
            foreach (TieSpot t in ties) {
                if (t.tie != null && !list.Contains(t.tie)) {
                    list.Add(t.tie);
                }
            }
        }

        if (tieRoot != null) {
            for (int i = 0; i < tieRoot.childCount; i++) {
                Transform c = tieRoot.GetChild(i);

                if (!list.Contains(c)) {
                    list.Add(c);
                }
            }
        }

        return list;
    }

    // ------------------------------------------------------------------
    // Editor: rekam dan terapkan pose
    // ------------------------------------------------------------------

#if UNITY_EDITOR
    [ContextMenu("1. Record Rest Pose (posisi menjuntai sekarang)")]
    public void RecordRestPose() {
        if (!CanEditPose()) {
            return;
        }

        Transform[] pts = cable.GetPointsCached();
        Undo.RecordObject(this, "Record Rest Pose");
        restPose = ToLocal(pts);
        EditorUtility.SetDirty(this);
        Debug.Log($"[CableTidy] Rest Pose direkam: {pts.Length} Point.", this);
    }

    [ContextMenu("2. Record Tied Pose (posisi rapi sekarang)")]
    public void RecordTiedPose() {
        if (!CanEditPose()) {
            return;
        }

        Transform[] pts = cable.GetPointsCached();
        Undo.RecordObject(this, "Record Tied Pose");
        tiedPose = ToLocal(pts);
        EditorUtility.SetDirty(this);
        Debug.Log($"[CableTidy] Tied Pose direkam: {pts.Length} Point.", this);
    }

    [ContextMenu("Apply Rest Pose ke Point")]
    public void ApplyRestPoseToPoints() {
        ApplyPose(restPose, "Apply Rest Pose");
    }

    [ContextMenu("Apply Tied Pose ke Point")]
    public void ApplyTiedPoseToPoints() {
        ApplyPose(tiedPose, "Apply Tied Pose");
    }

    [ContextMenu("Clear Poses")]
    public void ClearPoses() {
        Undo.RecordObject(this, "Clear Poses");
        restPose = null;
        tiedPose = null;
        EditorUtility.SetDirty(this);
    }

    private bool CanEditPose() {
        if (Application.isPlaying) {
            Debug.LogWarning("[CableTidy] Pose hanya bisa direkam di mode Edit.", this);
            return false;
        }

        if (cable == null) {
            cable = GetComponent<PhysicsCable>();
        }

        if (cable == null) {
            Debug.LogError("[CableTidy] Cable belum diisi.", this);
            return false;
        }

        Transform[] pts = cable.GetPointsCached();

        if (pts == null || pts.Length < 2) {
            Debug.LogError("[CableTidy] Kabel minimal punya 2 Point.", this);
            return false;
        }

        return true;
    }

    private Vector3[] ToLocal(Transform[] pts) {
        var result = new Vector3[pts.Length];

        for (int i = 0; i < pts.Length; i++) {
            result[i] = cable.transform.InverseTransformPoint(pts[i].position);
        }

        return result;
    }

    private void ApplyPose(Vector3[] pose, string label) {
        if (pose == null) {
            Debug.LogWarning($"[CableTidy] {label}: pose belum direkam.", this);
            return;
        }

        if (!CanEditPose()) {
            return;
        }

        Transform[] pts = cable.GetPointsCached();

        if (pose.Length != pts.Length) {
            Debug.LogError($"[CableTidy] {label}: pose berisi {pose.Length} posisi, kabel punya {pts.Length} Point. " +
                           "Rekam ulang pose.", this);
            return;
        }

        Undo.RecordObjects(pts, label);

        for (int i = 0; i < pts.Length; i++) {
            pts[i].position = cable.transform.TransformPoint(pose[i]);
        }

        EditorUtility.SetDirty(this);
        Debug.Log($"[CableTidy] {label}: {pts.Length} Point dipindahkan.", this);
    }
#endif

    private void OnDrawGizmosSelected() {
        if (cable != null) {
            Transform root = cable.transform;

            if (HasRestPose) {
                Gizmos.color = Color.gray;

                foreach (Vector3 p in restPose) {
                    Gizmos.DrawWireSphere(root.TransformPoint(p), 0.015f);
                }
            }

            if (HasTiedPose) {
                Gizmos.color = Color.cyan;

                foreach (Vector3 p in tiedPose) {
                    Gizmos.DrawWireSphere(root.TransformPoint(p), 0.02f);
                }
            }
        }

        if (ties != null) {
            Gizmos.color = Color.yellow;

            foreach (TieSpot t in ties) {
                if (t.tie != null) {
                    Gizmos.DrawWireSphere(t.tie.position + tieOffset, 0.02f);
                }
            }
        }

        Gizmos.color = Color.green;

        foreach (KeyValuePair<int, Vector3> kv in _snapped) {
            Gizmos.DrawWireSphere(kv.Value, 0.03f);
        }
    }
}