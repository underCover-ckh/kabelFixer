using System.Collections.Generic;
using UnityEngine;

namespace CablePhysics {
    // Grid spasial global untuk semua kabel. Partikel dicek terhadap SEGMEN kabel lain,
    // sehingga celah antar-node tidak bisa dilewati (anti-tunneling).
    public sealed class CableSimulationManager : MonoBehaviour {
        public static CableSimulationManager Instance { get; private set; }

        [SerializeField, Range(0f, 1f)] private float _stiffness = 0.5f;

        private readonly List<PhysicsCable> _cables = new List<PhysicsCable>();

        private PhysicsCable[] _owner = new PhysicsCable[0];
        private int[] _local = new int[0];
        private int[] _next = new int[0];
        private int[] _head = new int[64];
        private readonly int[] _visited = new int[27];
        private int _mask;
        private float _cell = 1f;
        private int _total;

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

        public void Register(PhysicsCable cable) {
            if (cable != null && !_cables.Contains(cable)) {
                _cables.Add(cable);
            }
        }

        public void Unregister(PhysicsCable cable) {
            _cables.Remove(cable);
        }

        // Dipanggil PhysicsCable di setiap pass inter-cable. Hanya mendorong partikel milik 'self'.
        // Grid dibangun ulang di sini, sekali per pemanggilan.
        internal void SolveInterCable(PhysicsCable self) {
            Rebuild();

            float maxPen = 0f;
            ScanInterCable(self, true, 0f, ref maxPen);
        }

        // Dipakai win checker: hitung tumpang-tindih tanpa mengubah posisi.
        public int CountOverlaps(float tolerance, out float maxPenetration) {
            maxPenetration = 0f;
            Rebuild();

            int total = 0;

            for (int c = 0; c < _cables.Count; c++) {
                PhysicsCable cable = _cables[c];

                if (cable == null || !cable.IsReady) {
                    continue;
                }

                total += ScanInterCable(cable, false, tolerance, ref maxPenetration);
            }

            return total;
        }

        // True jika 'cable' menyentuh kabel lain. tolerance = kedalaman tumpang-tindih
        // minimum (meter) agar dua kabel dianggap menempel.
        public bool IsTouchingOtherCable(PhysicsCable cable, float tolerance) {
            if (cable == null || !cable.IsReady) {
                return false;
            }

            Rebuild();

            float maxPen = 0f;

            // Partikel kabel ini dicek terhadap segmen kabel lain.
            if (ScanInterCable(cable, false, tolerance, ref maxPen) > 0) {
                return true;
            }

            // Arah sebaliknya: partikel kabel lain terhadap segmen kabel ini.
            // Ini menutup kasus partikel kabel lain masuk ke tengah segmen kabel ini.
            for (int c = 0; c < _cables.Count; c++) {
                PhysicsCable other = _cables[c];

                if (other == null || other == cable || !other.IsReady) {
                    continue;
                }

                if (ScanInterCable(other, false, tolerance, ref maxPen, true, cable) > 0) {
                    return true;
                }
            }

            return false;
        }

        // Mengasumsikan Rebuild() sudah dipanggil oleh pemanggil.
        private int ScanInterCable(PhysicsCable self, bool apply, float tolerance, ref float maxPen,
            bool skipPinned = true, PhysicsCable onlyOther = null) {
            if (_total == 0 || self == null || !self.IsReady) {
                return 0;
            }

            int hits = 0;
            Vector3[] pos = self.Pos;
            Vector3[] prev = self.Prev;

            for (int i = 0; i < pos.Length; i++) {
                if (skipPinned && self.IsParticleFixed(i)) {
                    continue;
                }

                float selfRadius = self.GetPhysicalRadius(i);

                int cx = Mathf.FloorToInt(pos[i].x / _cell);
                int cy = Mathf.FloorToInt(pos[i].y / _cell);
                int cz = Mathf.FloorToInt(pos[i].z / _cell);
                int seen = 0;

                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++) {
                            int bucket = CellBucket(cx + dx, cy + dy, cz + dz);

                            if (SeenBucket(bucket, seen)) {
                                continue;
                            }

                            _visited[seen++] = bucket;

                            for (int j = _head[bucket]; j != -1; j = _next[j]) {
                                PhysicsCable other = _owner[j];
                                int lj = _local[j];

                                if (other == self || lj + 1 >= other.ParticleCount) {
                                    continue;
                                }

                                if (onlyOther != null && other != onlyOther) {
                                    continue;
                                }

                                // Segmen (lj, lj+1) milik 'other'. Diambil dari titik awalnya,
                                // sehingga setiap segmen hanya dicek sekali per partikel.
                                Vector3 a = other.Pos[lj];
                                Vector3 ab = other.Pos[lj + 1] - a;
                                float lenSq = ab.sqrMagnitude;
                                float t = lenSq > 1e-12f
                                    ? Mathf.Clamp01(Vector3.Dot(pos[i] - a, ab) / lenSq)
                                    : 0f;

                                Vector3 delta = pos[i] - (a + ab * t);
                                float distSq = delta.sqrMagnitude;

                                // Ambang tabrakan = jumlah radius fisik kedua kabel,
                                // bukan diameter self-collision yang dipotong panjang segmen.
                                float otherRadius = Mathf.Max(
                                    other.GetPhysicalRadius(lj),
                                    other.GetPhysicalRadius(lj + 1));
                                float threshold = selfRadius + otherRadius;

                                if (distSq >= threshold * threshold) {
                                    continue;
                                }

                                float dist = Mathf.Sqrt(distSq);
                                float pen = threshold - dist;
                                Vector3 normal = dist > 1e-5f ? delta / dist : Vector3.up;

                                if (pen > tolerance) {
                                    hits++;
                                    maxPen = Mathf.Max(maxPen, pen);
                                }

                                if (!apply) {
                                    continue;
                                }

                                if (other.IsSleeping) {
                                    other.WakeUp();
                                }

                                Vector3 velocity = pos[i] - prev[i];
                                pos[i] += normal * (pen * _stiffness);
                                prev[i] = pos[i] - Vector3.ProjectOnPlane(velocity, normal);
                            }
                        }
            }

            return hits;
        }

        // Grid dibangun ulang setiap pemanggilan. Untuk jumlah kabel yang besar, pertimbangkan
        // membangunnya sekali per frame fixed.
        private void Rebuild() {
            int total = 0;
            float maxSeg = 0f;
            float diameter = 0f;

            for (int c = 0; c < _cables.Count; c++) {
                PhysicsCable cable = _cables[c];

                if (cable == null || !cable.IsReady) {
                    continue;
                }

                total += cable.ParticleCount;
                maxSeg = Mathf.Max(maxSeg, cable.MaxSegment);
                diameter = Mathf.Max(diameter, cable.MaxPhysicalDiameter);
            }

            _total = total;

            if (total == 0) {
                return;
            }

            if (_owner.Length < total) {
                _owner = new PhysicsCable[total];
                _local = new int[total];
                _next = new int[total];
            }

            int size = 64;

            while (size < total * 2) {
                size <<= 1;
            }

            if (_head.Length != size) {
                _head = new int[size];
            }

            _mask = size - 1;

            // Cell >= panjang segmen terpanjang + diameter, supaya cukup 3x3x3 tetangga.
            _cell = Mathf.Max(0.001f, maxSeg + diameter);

            for (int b = 0; b < _head.Length; b++) {
                _head[b] = -1;
            }

            int k = 0;

            for (int c = 0; c < _cables.Count; c++) {
                PhysicsCable cable = _cables[c];

                if (cable == null || !cable.IsReady) {
                    continue;
                }

                Vector3[] pos = cable.Pos;

                for (int i = 0; i < cable.ParticleCount; i++) {
                    int bucket = CellBucket(
                        Mathf.FloorToInt(pos[i].x / _cell),
                        Mathf.FloorToInt(pos[i].y / _cell),
                        Mathf.FloorToInt(pos[i].z / _cell));

                    _owner[k] = cable;
                    _local[k] = i;
                    _next[k] = _head[bucket];
                    _head[bucket] = k;
                    k++;
                }
            }
        }

        private int CellBucket(int x, int y, int z) {
            unchecked {
                return (x * 73856093 ^ y * 19349663 ^ z * 83492791) & _mask;
            }
        }

        private bool SeenBucket(int bucket, int count) {
            for (int q = 0; q < count; q++) {
                if (_visited[q] == bucket) {
                    return true;
                }
            }

            return false;
        }
    }
}