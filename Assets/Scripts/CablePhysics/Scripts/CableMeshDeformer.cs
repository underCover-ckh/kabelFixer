using UnityEngine;

namespace CablePhysics {
    /// <summary>
    /// Membengkokkan mesh sumber (memanjang di sumbu X lokal) mengikuti polyline PhysicsCable.
    /// Memakai parallel transport agar orientasi tidak berbalik tiba-tiba.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    [DefaultExecutionOrder(100)] // Berjalan setelah PhysicsCable dan CableAttachment
    public sealed class CableMeshDeformer : MonoBehaviour {
        private const string RuntimeMeshMarker = "(Runtime Deformed)";
        private const int MinSampleCount = 8;
        private const int MaxSampleCount = 256;
        private const float MinSourceLength = 0.0001f;
        private const float EpsilonSqr = 0.0000000001f;

        [Header("Referensi")]
        [SerializeField] private PhysicsCable _cable;
        [SerializeField] private MeshFilter _meshFilter;
        [SerializeField] private Mesh _sourceMesh;

        [Header("Kualitas")]
        [Tooltip("Jumlah sampel frame di sepanjang kabel. Makin banyak makin halus, tapi makin berat.")]
        [SerializeField, Range(MinSampleCount, MaxSampleCount)] private int _sampleCount = 48;

        private Mesh _deformedMesh;
        private Mesh _activeSourceMesh;

        private Vector3[] _sourceVertices;
        private Vector3[] _deformedVertices;
        private Vector3[] _localPoints;
        private Vector3[] _lastLocalPoints;

        private Vector3[] _sampleCenters;
        private Vector3[] _sampleNormals;
        private Vector3[] _sampleBinormals;

        private float _sourceMinX;
        private float _sourceLength;
        private bool _dirty = true;

        private int SampleCount => Mathf.Clamp(_sampleCount, MinSampleCount, MaxSampleCount);

        private bool HasValidReferences() {
            return _cable != null && _cable.PointCount >= 2 && _meshFilter != null && _sourceMesh != null;
        }

        // ------------------------------------------------------------------
        // Unity lifecycle
        // ------------------------------------------------------------------

        private void OnEnable() {
            ResolveReferences();

#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= EditorRefresh;
            UnityEditor.EditorApplication.update += EditorRefresh;
#endif

            _dirty = true;
            RefreshMesh();
        }

        private void OnDisable() {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= EditorRefresh;
#endif
            ReleaseWorkingMesh();
        }

        private void OnDestroy() {
            ReleaseWorkingMesh();
        }

        private void OnValidate() {
            _dirty = true;
        }

        private void LateUpdate() {
            if (Application.isPlaying) {
                RefreshMesh();
            }
        }

        // ------------------------------------------------------------------
        // Update utama
        // ------------------------------------------------------------------

        [ContextMenu("Refresh Cable Mesh")]
        public void RefreshMesh() {
            ResolveReferences();

            if (!HasValidReferences() || !EnsureWorkingMesh()) {
                return;
            }

            if (!ReadPoints()) {
                return;
            }

            if (_dirty) {
                RebuildMesh();
            }
        }

        private bool ReadPoints() {
            Matrix4x4 worldToLocal = transform.worldToLocalMatrix;
            int count = _localPoints.Length;

            for (int i = 0; i < count; i++) {
                Transform point = _cable.GetPoint(i);

                if (point == null) {
                    return false;
                }

                Vector3 local = worldToLocal.MultiplyPoint3x4(point.position);

                if ((local - _lastLocalPoints[i]).sqrMagnitude > EpsilonSqr) {
                    _dirty = true;
                }

                _localPoints[i] = local;
            }

            return true;
        }

        private void RebuildMesh() {
            _dirty = false;
            _localPoints.CopyTo(_lastLocalPoints, 0);

            BuildSamples();
            DeformVertices();

            _deformedMesh.vertices = _deformedVertices;
            _deformedMesh.RecalculateNormals();
            _deformedMesh.RecalculateBounds();
        }

        // ------------------------------------------------------------------
        // Frame sepanjang kabel (parallel transport)
        // ------------------------------------------------------------------

        private void BuildSamples() {
            int n = SampleCount;
            Vector3 normal = Vector3.zero;
            Vector3 previousTangent = Vector3.zero;

            for (int s = 0; s <= n; s++) {
                float progress = (float)s / n;
                EvaluateCurve(progress, out Vector3 center, out Vector3 tangent);

                normal = s == 0
                    ? ComputeInitialNormal(tangent)
                    : TransportNormal(normal, previousTangent, tangent);

                previousTangent = tangent;
                _sampleCenters[s] = center;
                _sampleNormals[s] = normal;
                _sampleBinormals[s] = Vector3.Cross(tangent, normal).normalized;
            }
        }

        private static Vector3 ComputeInitialNormal(Vector3 tangent) {
            Vector3 normal = Vector3.Cross(Vector3.forward, tangent);

            if (normal.sqrMagnitude < 0.0001f) {
                normal = Vector3.Cross(Vector3.up, tangent);
            }

            return normal.normalized;
        }

        /// <summary>Memutar normal sekecil mungkin dari tangen lama ke tangen baru.</summary>
        private static Vector3 TransportNormal(Vector3 previousNormal, Vector3 previousTangent, Vector3 tangent) {
            Vector3 axis = Vector3.Cross(previousTangent, tangent);
            float sin = axis.magnitude;

            if (sin < 0.000001f) {
                Vector3 projected = Vector3.ProjectOnPlane(previousNormal, tangent);
                return projected.sqrMagnitude > EpsilonSqr
                    ? projected.normalized
                    : ComputeInitialNormal(tangent);
            }

            axis /= sin;
            float cos = Mathf.Clamp(Vector3.Dot(previousTangent, tangent), -1f, 1f);
            float angle = Mathf.Atan2(sin, cos) * Mathf.Rad2Deg;

            Vector3 rotated = Quaternion.AngleAxis(angle, axis) * previousNormal;
            Vector3 result = Vector3.ProjectOnPlane(rotated, tangent);

            return result.sqrMagnitude > EpsilonSqr
                ? result.normalized
                : ComputeInitialNormal(tangent);
        }

        private void DeformVertices() {
            int n = SampleCount;

            for (int i = 0; i < _sourceVertices.Length; i++) {
                Vector3 source = _sourceVertices[i];
                float progress = Mathf.Clamp01((source.x - _sourceMinX) / _sourceLength);
                float sampleF = progress * n;
                int s0 = Mathf.Min(Mathf.FloorToInt(sampleF), n - 1);
                float t = sampleF - s0;

                Vector3 center = Vector3.Lerp(_sampleCenters[s0], _sampleCenters[s0 + 1], t);
                Vector3 normal = Vector3.Lerp(_sampleNormals[s0], _sampleNormals[s0 + 1], t).normalized;
                Vector3 binormal = Vector3.Lerp(_sampleBinormals[s0], _sampleBinormals[s0 + 1], t).normalized;

                _deformedVertices[i] = center + normal * source.y + binormal * source.z;
            }
        }

        // Polyline linear. Parameter progress adalah fraksi panjang busur, bukan indeks Point,
        // sehingga sampel tersebar merata walaupun jarak antar Point tidak sama.
        private void EvaluateCurve(float progress, out Vector3 position, out Vector3 tangent) {
            int last = _localPoints.Length - 1;

            float total = 0f;
            for (int i = 0; i < last; i++) {
                total += Vector3.Distance(_localPoints[i], _localPoints[i + 1]);
            }

            float target = Mathf.Clamp01(progress) * total;
            int segment = 0;
            float traveled = 0f;

            for (; segment < last - 1; segment++) {
                float length = Vector3.Distance(_localPoints[segment], _localPoints[segment + 1]);

                if (traveled + length >= target) {
                    break;
                }

                traveled += length;
            }

            Vector3 p0 = _localPoints[segment];
            Vector3 p1 = _localPoints[segment + 1];
            Vector3 delta = p1 - p0;
            float segmentLength = delta.magnitude;

            if (segmentLength < 0.000001f) {
                position = p0;
                tangent = Vector3.right;
                return;
            }

            float t = Mathf.Clamp01((target - traveled) / segmentLength);
            position = Vector3.Lerp(p0, p1, t);
            tangent = delta / segmentLength;
        }

        // ------------------------------------------------------------------
        // Mesh kerja
        // ------------------------------------------------------------------

        private bool EnsureWorkingMesh() {
            int pointCount = _cable.PointCount;
            int samples = SampleCount;

            if (_deformedMesh != null
                && _activeSourceMesh == _sourceMesh
                && _localPoints != null && _localPoints.Length == pointCount
                && _sampleCenters != null && _sampleCenters.Length == samples + 1) {
                if (_meshFilter.sharedMesh != _deformedMesh) {
                    _meshFilter.sharedMesh = _deformedMesh;
                }

                return true;
            }

            ReleaseWorkingMesh();

            if (!_sourceMesh.isReadable) {
                Debug.LogError(
                    $"[CableMeshDeformer] Aktifkan Read/Write pada mesh '{_sourceMesh.name}' di Import Settings.", this);
                return false;
            }

            _sourceVertices = _sourceMesh.vertices;

            if (_sourceVertices.Length < 2) {
                return false;
            }

            float maxX = float.NegativeInfinity;
            _sourceMinX = float.PositiveInfinity;

            for (int i = 0; i < _sourceVertices.Length; i++) {
                _sourceMinX = Mathf.Min(_sourceMinX, _sourceVertices[i].x);
                maxX = Mathf.Max(maxX, _sourceVertices[i].x);
            }

            _sourceLength = maxX - _sourceMinX;

            if (_sourceLength < MinSourceLength) {
                Debug.LogError(
                    $"[CableMeshDeformer] Mesh '{_sourceMesh.name}' harus memanjang di sumbu X lokal.", this);
                return false;
            }

            _deformedVertices = new Vector3[_sourceVertices.Length];
            _localPoints = new Vector3[pointCount];
            _lastLocalPoints = new Vector3[pointCount];
            _sampleCenters = new Vector3[samples + 1];
            _sampleNormals = new Vector3[samples + 1];
            _sampleBinormals = new Vector3[samples + 1];

            _deformedMesh = Instantiate(_sourceMesh);
            _deformedMesh.name = _sourceMesh.name + " " + RuntimeMeshMarker;
            _deformedMesh.MarkDynamic();
            _deformedMesh.hideFlags = HideFlags.DontSave;

            _activeSourceMesh = _sourceMesh;
            _meshFilter.sharedMesh = _deformedMesh;
            _dirty = true;

            return true;
        }

        private void ReleaseWorkingMesh() {
            if (_deformedMesh == null) {
                return;
            }

            if (_meshFilter != null && _meshFilter.sharedMesh == _deformedMesh) {
                _meshFilter.sharedMesh = _sourceMesh;
            }

            if (Application.isPlaying) {
                Destroy(_deformedMesh);
            } else {
                DestroyImmediate(_deformedMesh);
            }

            _deformedMesh = null;
            _activeSourceMesh = null;
            _dirty = true;
        }

        private void ResolveReferences() {
            if (_meshFilter == null) {
                _meshFilter = GetComponent<MeshFilter>();
            }

            if (_cable == null) {
                _cable = GetComponentInParent<PhysicsCable>();
            }

            // Jangan pernah mengambil mesh hasil deformasi sebagai mesh sumber.
            if (_sourceMesh == null && _meshFilter != null) {
                Mesh current = _meshFilter.sharedMesh;

                if (current != null && current != _deformedMesh && !current.name.Contains(RuntimeMeshMarker)) {
                    _sourceMesh = current;
                }
            }
        }

#if UNITY_EDITOR
        private void EditorRefresh() {
            if (this == null || Application.isPlaying || !isActiveAndEnabled) {
                return;
            }

            RefreshMesh();
        }
#endif
    }
}