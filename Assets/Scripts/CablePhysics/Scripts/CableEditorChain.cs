using UnityEngine;
using CablePhysics;

[ExecuteAlways]
[RequireComponent(typeof(PhysicsCable))]
public class CableEditorChain : MonoBehaviour {
    [Tooltip("Aktifkan agar Point di Scene view menjaga jarak tetap seperti saat Play.")]
    [SerializeField] private bool active = true;

    [Tooltip("Jumlah iterasi FABRIK per geseran. Naikkan jika kabel panjang terlihat tidak pas.")]
    [SerializeField, Range(1, 32)] private int solveIterations = 10;

    [Tooltip("Gerakan (meter) di bawah nilai ini tidak dianggap sebagai geseran.")]
    [SerializeField, Min(0f)] private float moveThreshold = 0.00001f;

    [SerializeField, HideInInspector] private float[] lengths;
    [SerializeField, HideInInspector] private Vector3[] cached;

    private PhysicsCable _cable;
    private Vector3[] _p;

    private void OnEnable() {
        _cable = GetComponent<PhysicsCable>();
        Capture();
    }

    private void Update() {
        if (Application.isPlaying || !active) {
            return;
        }

        if (_cable == null) {
            _cable = GetComponent<PhysicsCable>();
        }

        Transform[] pts = _cable != null ? _cable.GetPointsCached() : null;

        if (pts == null || pts.Length < 2) {
            return;
        }

        int n = pts.Length;

        if (lengths == null || lengths.Length != n - 1 || cached == null || cached.Length != n) {
            Capture();
            return;
        }

        // Cari Point yang paling jauh digeser dari posisi acuan.
        int k = -1;
        float best = moveThreshold * moveThreshold;

        for (int i = 0; i < n; i++) {
            float d = (pts[i].position - cached[i]).sqrMagnitude;

            if (d > best) {
                best = d;
                k = i;
            }
        }

        if (k < 0) {
            return;
        }

        if (_p == null || _p.Length != n) {
            _p = new Vector3[n];
        }

        for (int i = 0; i < n; i++) {
            _p[i] = pts[i].position;
        }

        // Batasi target agar tidak melewati panjang kabel dari ujung yang terhubung.
        Vector3 target = pts[k].position;

        if (k == 0) {
            target = ClampToReach(target, pts[n - 1].position, ChainLength(0, n - 1));
        } else if (k == n - 1) {
            target = ClampToReach(target, pts[0].position, ChainLength(0, n - 1));
        } else {
            target = ClampToReach(target, pts[0].position, ChainLength(0, k));
            target = ClampToReach(target, pts[n - 1].position, ChainLength(k, n - 1));
        }

        _p[k] = target;

        // Hitung ulang titik di kedua sisi dari titik yang digeser, dengan panjang segmen tetap.
        if (k > 0) {
            Solve(0, k, pts[0].position, target);
        }

        if (k < n - 1) {
            Solve(k, n - 1, target, pts[n - 1].position);
        }

        for (int i = 0; i < n; i++) {
            pts[i].position = _p[i];
            cached[i] = _p[i];
        }
    }

    // FABRIK pada rentang [s..e] dengan dua ujung tetap. Menjaga panjang tiap segmen tetap.
    private void Solve(int s, int e, Vector3 start, Vector3 end) {
        _p[s] = start;
        _p[e] = end;

        for (int it = 0; it < solveIterations; it++) {
            // Pass mundur: dari ujung akhir ke awal.
            _p[e] = end;

            for (int i = e - 1; i >= s + 1; i--) {
                _p[i] = _p[i + 1] + SafeDir(_p[i] - _p[i + 1]) * lengths[i];
            }

            // Pass maju: dari ujung awal ke akhir.
            _p[s] = start;

            for (int i = s + 1; i <= e - 1; i++) {
                _p[i] = _p[i - 1] + SafeDir(_p[i] - _p[i - 1]) * lengths[i - 1];
            }
        }
    }

    private float ChainLength(int from, int to) {
        float total = 0f;
        int lo = Mathf.Min(from, to);
        int hi = Mathf.Max(from, to);

        for (int i = lo; i < hi; i++) {
            total += lengths[i];
        }

        return total;
    }

    private static Vector3 ClampToReach(Vector3 target, Vector3 root, float reach) {
        Vector3 d = target - root;
        float dist = d.magnitude;

        if (dist <= reach || dist < 1e-6f) {
            return target;
        }

        return root + d / dist * reach;
    }

    private static Vector3 SafeDir(Vector3 v) {
        float m = v.magnitude;
        return m > 1e-6f ? v / m : Vector3.up;
    }

    [ContextMenu("Recapture Chain Lengths")]
    public void RecaptureLengths() {
        Capture();
    }

    // Menyimpan panjang segmen dan posisi acuan dari kondisi kabel saat ini.
    private void Capture() {
        if (_cable == null) {
            _cable = GetComponent<PhysicsCable>();
        }

        Transform[] pts = _cable != null ? _cable.GetPointsCached() : null;

        if (pts == null || pts.Length < 2) {
            lengths = null;
            cached = null;
            return;
        }

        int n = pts.Length;
        lengths = new float[n - 1];
        cached = new Vector3[n];

        for (int i = 0; i < n; i++) {
            cached[i] = pts[i].position;

            if (i < n - 1) {
                lengths[i] = Mathf.Max(0.001f, Vector3.Distance(pts[i].position, pts[i + 1].position));
            }
        }
    }
}