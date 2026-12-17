using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace CablePhysics {
    // Verlet/PBD physics: setiap child Transform di bawah "Points" adalah partikel kabel.
    // Self-collision memakai spatial hash. Inter-cable collision dikelola CableSimulationManager.
    // Kabel yang sudah diam dan kedua ujungnya terpasang akan tidur.
    [DisallowMultipleComponent]
    public sealed class PhysicsCable : MonoBehaviour {

        // Konfigurasi satu titik yang ditahan, diisi di Inspector.
        [System.Serializable]
        public struct HeldPoint {
            [Tooltip("Point di hierarki Points yang ingin ditahan. Seret Transform-nya ke sini.")]
            public Transform point;

            [Tooltip("Opsional. Jika diisi, titik mengikuti posisi Transform ini. Kosong = tetap di posisi awal di scene.")]
            public Transform anchor;
        }

        public int PointCount {
            get {
                FindPoints();
                return _points != null ? _points.Length : 0;
            }
        }

        public bool IsEditorPreviewActive {
            get {
                return _isPreviewing;
            }
        }

        public bool IsSleeping {
            get {
                return _sleeping;
            }
        }

        public float FixedLength {
            get {
                FindPoints();
                float total = 0f;
                int count = _points != null ? _points.Length - 1 : 0;

                for (int i = 0; i < count; i++) {
                    total += _savedLengths != null && _savedLengths.Length == count
                        ? _savedLengths[i]
                        : Vector3.Distance(_points[i].position, _points[i + 1].position);
                }

                return total;
            }
        }

        // Akses internal untuk CableSimulationManager.
        internal bool IsReady => _initialized;
        internal int ParticleCount => _positions != null ? _positions.Length : 0;
        internal Vector3[] Pos => _positions;
        internal Vector3[] Prev => _previous;
        internal float Diameter => _selfDiameter;
        internal float MaxSegment => _maxSegment;

        // Radius fisik partikel (dari SphereCollider / _particleRadius) TANPA dibatasi
        // oleh panjang segmen. Dipakai tabrakan antar-kabel supaya tebal kabel tetap
        // dihitung walaupun segmennya pendek.
        internal float GetPhysicalRadius(int i) {
            if (_physicalRadii == null || i < 0 || i >= _physicalRadii.Length) {
                return Mathf.Max(0.001f, _particleRadius);
            }

            return _physicalRadii[i];
        }

        internal float MaxPhysicalDiameter => _maxPhysicalDiameter;

        // Untuk tabrakan antar-kabel, hanya titik yang benar-benar terikat (socket/held)
        // yang dilewati. Titik yang sedang digenggam tetap ikut didorong keluar dari
        // kabel lain agar ujung kabel tidak menembus kabel lain.
        internal bool IsParticleFixed(int i) => IsPinned(i);

        [Header("Simulation")]
        [SerializeField, Min(0f)] private float _gravity = 1f;
        [SerializeField, Range(0.8f, 1f)] private float _damping = 0.99f;
        [SerializeField, Range(5, 100)] private int _iterations = 16;
        [FormerlySerializedAs("_configuredSegmentLengths")]
        [SerializeField, HideInInspector] private float[] _savedLengths;

        [Header("World Collision")]
        [SerializeField] private bool _worldCollision = true;
        [Tooltip("Abaikan objek yang memiliki CharacterController (player) agar kabel tidak mendorongnya.")]
        [SerializeField] private bool _ignoreCharacterControllers = true;
        [Tooltip("Tambahan skin di atas radius SphereCollider/partikel saat mencari rintangan.")]
        [SerializeField, Min(0.001f)] private float _collisionRadius = 0.035f;
        [Tooltip("Jalankan pengecekan world collision setiap N iterasi sekali untuk menghemat CPU. Dua iterasi terakhir selalu dicek.")]
        [SerializeField, Min(1)] private int _worldCollisionInterval = 4;

        [Header("Angular Limit")]
        [Tooltip("Batas sudut tekuk maksimum di setiap Point (derajat). 0 = tanpa batas.")]
        [SerializeField, Range(0f, 180f)] private float _maxBendAngle = 45f;

        [Header("Self Collision")]
        [Tooltip("Partikel kabel saling mendorong sehingga kabel bisa bertumpuk.")]
        [SerializeField] private bool _selfCollision = true;
        [Tooltip("Jalankan pengecekan self-collision setiap N iterasi sekali untuk menghemat CPU.")]
        [SerializeField, Min(1)] private int _selfCollisionInterval = 4;
        [Tooltip("Jumlah tetangga berurutan yang dilewati di tiap sisi. Disarankan 2.")]
        [SerializeField, Min(1)] private int _selfSkipNeighbors = 2;
        [Tooltip("Setengah diameter fisik partikel. Dibatasi otomatis agar tidak lebih besar dari satu segmen kabel.")]
        [SerializeField, Min(0.001f)] private float _particleRadius = 0.03f;
        [Tooltip("Kekuatan koreksi self-collision per iterasi. Nilai 0.5 lebih stabil untuk tumpukan.")]
        [SerializeField, Range(0f, 1f)] private float _selfCollisionStiffness = 0.5f;
        [Tooltip("Gesekan antar partikel yang bersentuhan per step fixed. 0 = licin. 0.05 sampai 0.2 biasanya cukup.")]
        [SerializeField, Range(0f, 1f)] private float _selfFriction = 0.1f;
        [Tooltip("Di bawah kecepatan ini (meter per step), partikel yang bersentuhan dianggap diam. Meredam getaran kecil.")]
        [SerializeField, Min(0f)] private float _restSpeed = 0.0005f;

        [Header("Inter-Cable")]
        [Tooltip("Partikel kabel ini didorong oleh segmen kabel lain yang terdaftar di CableSimulationManager.")]
        [SerializeField] private bool _interCableCollision = true;

        [Header("Grab")]
        [Tooltip("Kecepatan maksimum (m/s) titik yang digenggam mengikuti target saat grab lunak. 0 = instan.")]
        [SerializeField, Min(0f)] private float _grabMaxSpeed = 2.5f;

        [Header("Sleep (hemat performa)")]
        [Tooltip("Kabel yang kedua ujungnya terpasang dan diam akan berhenti disimulasikan.")]
        [SerializeField] private bool _sleepEnabled = true;
        [Tooltip("Gerak maksimum per step (meter) yang dianggap diam.")]
        [SerializeField, Min(0f)] private float _sleepSpeed = 0.0005f;
        [Tooltip("Jumlah step diam berturut-turut sebelum kabel tidur.")]
        [SerializeField, Min(1)] private int _sleepAfterSteps = 30;

        [Header("Held Points")]
        [Tooltip("Point yang ditahan saat Play. Isi Point dan anchor opsional.")]
        [SerializeField] private HeldPoint[] _heldPoints = System.Array.Empty<HeldPoint>();

        // Cache static untuk mencegah pemanggilan FindObjectsByType berulang kali saat spawn banyak kabel.
        private static CableSocket[] _cachedSockets;
        private static int _socketsCachedFrame = -1;

        private Transform[] _points;
        private CableAttachment[] _ends;
        private SphereCollider[] _spheres;
        private float[] _particleRadii;
        private float[] _physicalRadii;
        private float[] _queryRadii;
        private bool[] _supported;
        private Vector3[] _supportNormals;
        private Vector3[] _supportPositions;
        private Vector3[] _positions;
        private Vector3[] _previous;
        private Vector3[] _interpolatedPrevious;
        private Vector3[] _interpolatedCurrent;
        private float[] _lengths;
        private int _grabIndex = -1;
        private Vector3 _grabTarget;
        private Transform _grabTargetTransform;
        private bool _hardGrab;
        private bool _initialized;
        private bool _hasInterpolationState;
        private bool _isPreviewing;
        private int _validatedFrame = -1;

        // Held points: status, posisi tahan, target, kecepatan, dan anchor per partikel.
        private bool[] _held;
        private Vector3[] _holdPositions;
        private Vector3[] _holdTargets;
        private float[] _holdSpeeds;
        private Transform[] _holdAnchors;

        // Posisi awal setiap partikel di scene, dipakai untuk mengembalikan held point.
        private Vector3[] _initialPositions;

        // Panjang segmen terpendek, terpanjang, dan diameter self-collision yang sudah dibatasi.
        private float _minSegment = 0.1f;
        private float _maxSegment = 0.1f;
        private float _selfDiameter = 0.06f;
        private float _maxPhysicalDiameter = 0.06f;

        // Durasi step terakhir, dipakai untuk membatasi kecepatan grab lunak.
        private float _stepDt = 0.02f;

        private bool _sleeping;
        private int _quietSteps;
        private Vector3 _sleepAnchorA;
        private Vector3 _sleepAnchorB;

        // Spatial hash untuk self-collision (dialokasi sekali).
        private int[] _gridHead;
        private int[] _gridNext;
        private int _gridMask;
        private readonly int[] _visitedBuckets = new int[27];

        // Akumulator self-collision (dialokasi sekali, dipakai ulang).
        private Vector3[] _selfCorrection;
        private Vector3[] _selfAway;
        private int[] _selfContacts;

        private readonly Collider[] _hits = new Collider[32];

        // ------------------------------------------------------------------
        // API publik
        // ------------------------------------------------------------------

        public Transform GetPoint(int index) {
            FindPoints();

            if (_points == null || index < 0 || index >= _points.Length) {
                return null;
            }

            return _points[index];
        }

        // Array Point yang sudah di-cache. Jangan diubah dari luar.
        public Transform[] GetPointsCached() {
            FindPoints();
            return _points;
        }

        // Mengembalikan index Point untuk Transform tertentu, atau -1 jika bukan Point kabel ini.
        public int FindPointIndex(Transform point) {
            FindPoints();

            if (_points == null || point == null) {
                return -1;
            }

            for (int i = 0; i < _points.Length; i++) {
                if (_points[i] == point) {
                    return i;
                }
            }

            for (int i = 0; i < _points.Length; i++) {
                if (point.IsChildOf(_points[i])) {
                    return i;
                }
            }

            return -1;
        }

        public CableAttachment GetEndAttachment(int index) {
            if (index != 0 && index != PointCount - 1) {
                return null;
            }

            Transform point = GetPoint(index);
            return point != null ? point.GetComponent<CableAttachment>() : null;
        }

        // Mengembalikan CableAttachment milik kabel dari hasil raycast. Jika raycast
        // mengenai badan/titik kabel (bukan ujungnya), dipilih ujung kabel yang paling
        // dekat dengan titik kena; ujung yang belum terpasang/terpegang diutamakan.
        // requireFree = true dipakai grab dengan mouse: ujung yang sudah terpasang
        // atau sedang dipegang tidak boleh diambil.
        public static CableAttachment ResolveAttachmentFromHit(RaycastHit hit, bool requireFree = false) {
            Transform t = hit.transform;
            if (t == null) {
                return null;
            }

            CableAttachment attachment = t.GetComponentInParent<CableAttachment>();
            if (attachment != null) {
                if (requireFree && !IsAttachmentFree(attachment)) {
                    return null;
                }

                return attachment;
            }

            PhysicsCable cable = t.GetComponentInParent<PhysicsCable>();
            if (cable == null && hit.collider != null) {
                cable = hit.collider.GetComponentInParent<PhysicsCable>();
            }

            if (cable == null) {
                CableTidyController tidy = t.GetComponentInParent<CableTidyController>();
                cable = tidy != null ? tidy.Cable : null;
            }

            return cable != null ? cable.PickAttachment(hit.point, requireFree) : null;
        }

        // Memilih ujung kabel untuk diambil. Ujung yang belum terpasang dan belum
        // dipegang diutamakan, lalu yang posisinya paling dekat dengan referencePoint.
        public CableAttachment PickAttachment(Vector3 referencePoint, bool requireFree = false) {
            var candidates = new List<CableAttachment>(2);
            int count = PointCount;

            if (count > 0) {
                CableAttachment first = GetEndAttachment(0);
                if (first != null) {
                    candidates.Add(first);
                }

                if (count > 1) {
                    CableAttachment last = GetEndAttachment(count - 1);
                    if (last != null && !candidates.Contains(last)) {
                        candidates.Add(last);
                    }
                }
            }

            if (candidates.Count == 0) {
                foreach (CableAttachment a in GetComponentsInChildren<CableAttachment>(true)) {
                    if (a != null && !candidates.Contains(a)) {
                        candidates.Add(a);
                    }
                }
            }

            CableAttachment best = null;
            int bestPenalty = int.MaxValue;
            float bestSqrDistance = float.MaxValue;

            foreach (CableAttachment candidate in candidates) {
                if (candidate == null || !candidate.isActiveAndEnabled) {
                    continue;
                }

                if (requireFree && !IsAttachmentFree(candidate)) {
                    continue;
                }

                int penalty = 0;

                if (candidate.IsAttached) {
                    penalty += 2;
                }

                if (candidate.IsGrabbedByObjectGrabbable) {
                    penalty += 1;
                }

                float sqrDistance = (candidate.transform.position - referencePoint).sqrMagnitude;

                if (penalty < bestPenalty || (penalty == bestPenalty && sqrDistance < bestSqrDistance)) {
                    best = candidate;
                    bestPenalty = penalty;
                    bestSqrDistance = sqrDistance;
                }
            }

            return best;
        }

        private static bool IsAttachmentFree(CableAttachment attachment) {
            return attachment != null
                && attachment.isActiveAndEnabled
                && attachment.Grabbable != null
                && !attachment.IsAttached
                && !attachment.IsGrabbedByObjectGrabbable;
        }

        public bool BeginEditorPreview() {
            if (Application.isPlaying) {
                return false;
            }

            Initialize();
            _isPreviewing = _initialized;
            return _initialized;
        }

        public void EndEditorPreview() {
            ReleaseGrab();
            _isPreviewing = false;
            _initialized = false;
        }

        public CableSocket FindSnapSocket(int index) {
            CableAttachment end = GetEndAttachment(index);
            Transform point = GetPoint(index);

            if (point == null) {
                return null;
            }

            return FindSnapSocketAt(end, point.position, point.position, false);
        }

        public bool SnapEndpoint(int index) {
            WakeUp();

            // Titik yang ditahan tidak boleh ditempel ke socket.
            if (IsHeld(index)) {
                return false;
            }

            CableAttachment end = GetEndAttachment(index);
            CableSocket nearest = FindSnapSocket(index);

            if (end == null || nearest == null || !end.TryAttach(nearest)) {
                return false;
            }

            if (_initialized) {
                _positions[index] = nearest.AttachPosition;
                _previous[index] = _positions[index];
            }

            return true;
        }

        // Dipakai minigame plug: kunci ujung kabel ke socket secara instan.
        // Partikel ujung, cache interpolasi, dan status genggam disamakan sekaligus
        // supaya kabel langsung terlihat tersambung ke socket tanpa frame melompat.
        public bool SnapEndpointToSocket(CableAttachment end, CableSocket socket) {
            if (end == null || socket == null || !EnsureInitialized()) {
                return false;
            }

            int index = FindPointIndex(end.transform);

            if (index < 0 || index >= _positions.Length) {
                return false;
            }

            if (!end.TryAttach(socket)) {
                return false;
            }

            if (_grabIndex >= 0) {
                ReleaseGrab();
            }

            if (_held != null && index < _held.Length) {
                _held[index] = false;
            }

            Vector3 position = socket.AttachPosition;
            _positions[index] = position;
            _previous[index] = position;

            if (_holdPositions != null && index < _holdPositions.Length) {
                _holdPositions[index] = position;
            }

            if (_holdTargets != null && index < _holdTargets.Length) {
                _holdTargets[index] = position;
            }

            if (_interpolatedPrevious != null && index < _interpolatedPrevious.Length) {
                _interpolatedPrevious[index] = position;
            }

            if (_interpolatedCurrent != null && index < _interpolatedCurrent.Length) {
                _interpolatedCurrent[index] = position;
            }

            if (_supported != null && index < _supported.Length) {
                _supported[index] = false;
            }

            if (_points != null && index < _points.Length && _points[index] != null) {
                _points[index].SetPositionAndRotation(position, socket.AttachRotation);
            }

            // Biarkan step fisika berikutnya yang menyebarkan posisi ke Point lain.
            _hasInterpolationState = false;
            WakeUp();
            return true;
        }

        // Teleport langsung ke posisi. Dipertahankan untuk kompatibilitas.
        public void SetGrabPoint(int index, Vector3 position) {
            WakeUp();

            if (!_initialized || index < 0 || index >= _positions.Length) {
                return;
            }

            _grabIndex = index;
            _grabTarget = position;
            _grabTargetTransform = null;
            _hardGrab = false;
            _hasInterpolationState = false;

            _positions[index] = position;
            _previous[index] = position;
        }

        // Dipanggil CableAttachment saat ujung/Point diambil. Tidak teleport:
        // partikel bergerak menuju genggaman dengan batas _grabMaxSpeed, sehingga tidak menembus kabel lain.
        public void BeginGrab(int index, Transform grabPoint) {
            if (grabPoint == null || index < 0 || !EnsureInitialized() || index >= _positions.Length) {
                return;
            }

            WakeUp();
            _grabIndex = index;
            _grabTarget = grabPoint.position;
            _grabTargetTransform = grabPoint;
            _hardGrab = false;
            _hasInterpolationState = false;
            _previous[index] = _positions[index];
        }

        // Dipanggil CableAttachment saat ujung/Point dilepas. Index -1 berarti lepas apa pun yang digenggam.
        public void ReleaseGrab(int index) {
            if (index < 0 || index == _grabIndex) {
                ReleaseGrab();
            }
        }

        public void SetGrabTargetTransform(Transform target) {
            WakeUp();
            _grabTargetTransform = target;

            if (target != null) {
                _grabTarget = target.position;
            }
        }

        public void UpdateGrabTarget(Vector3 position) {
            _grabTarget = position;
            _grabTargetTransform = null;

            if (_hardGrab && _grabIndex >= 0 && _grabIndex < _positions.Length) {
                _positions[_grabIndex] = position;
                _previous[_grabIndex] = position;
            }
        }

        public void SetHardGrab(bool hard) {
            _hardGrab = hard;
        }

        public void ReleaseGrab() {
            WakeUp();

            // Samakan posisi sebelumnya agar partikel tidak terlempar oleh gerak terakhir saat digenggam.
            if (_grabIndex >= 0 && _positions != null && _grabIndex < _positions.Length) {
                _previous[_grabIndex] = _positions[_grabIndex];
            }

            _grabIndex = -1;
            _grabTargetTransform = null;
            _hardGrab = false;
        }

        public void DetachEndpoint(int index) {
            WakeUp();

            CableAttachment end = GetEndAttachment(index);

            if (end != null) {
                end.Detach();
            }
        }

        public void SetMaxBendAngle(float degrees) {
            _maxBendAngle = Mathf.Clamp(degrees, 0f, 180f);
        }

        // Membangunkan kabel yang sedang tidur agar disimulasikan lagi.
        public void WakeUp() {
            _sleeping = false;
            _quietSteps = 0;
        }

        // Menahan Point. Jika anchor diisi, Point mengikuti anchor tersebut setiap frame.
        // Jika tidak, Point tetap di posisi sekarang. Posisi langsung diset (tanpa pergerakan bertahap).
        public void HoldPoint(Transform point, Transform anchor = null) {
            if (!EnsureInitialized()) {
                return;
            }

            int index = FindPointIndex(point);

            if (index < 0) {
                return;
            }

            WakeUp();

            Vector3 position = anchor != null ? anchor.position : _positions[index];
            _held[index] = true;
            _holdAnchors[index] = anchor;
            _holdSpeeds[index] = 0f;
            _holdTargets[index] = position;
            _holdPositions[index] = position;
            _positions[index] = position;
            _previous[index] = position;
        }

        // Menahan Point di koordinat dunia tertentu secara instan. Anchor yang sebelumnya terpasang akan dilepas.
        public void HoldPointAt(Transform point, Vector3 worldPosition) {
            if (!EnsureInitialized()) {
                return;
            }

            int index = FindPointIndex(point);

            if (index < 0) {
                return;
            }

            WakeUp();
            _held[index] = true;
            _holdAnchors[index] = null;
            _holdSpeeds[index] = 0f;
            _holdTargets[index] = worldPosition;
            _holdPositions[index] = worldPosition;
            _positions[index] = worldPosition;
            _previous[index] = worldPosition;
        }

        // Menahan Point dan menggerakkannya menuju target dengan kecepatan maksimum (m/s).
        // Titik tidak melompat melewati kabel lain. Jika maxSpeed 0, perilakunya sama dengan HoldPointAt.
        public void HoldPointSoft(Transform point, Vector3 target, float maxSpeed) {
            if (!EnsureInitialized()) {
                return;
            }

            int index = FindPointIndex(point);

            if (index < 0) {
                return;
            }

            if (maxSpeed <= 0f) {
                HoldPointAt(point, target);
                return;
            }

            WakeUp();

            if (!_held[index]) {
                // Mulai dari posisi sekarang agar tidak ada lonjakan.
                _holdPositions[index] = _positions[index];
            }

            _held[index] = true;
            _holdAnchors[index] = null;
            _holdTargets[index] = target;
            _holdSpeeds[index] = maxSpeed;
        }

        // Melepas titik. Titik akan jatuh mulai dari posisinya sekarang, tanpa lonjakan kecepatan.
        public void ReleasePoint(Transform point) {
            if (!_initialized) {
                return;
            }

            int index = FindPointIndex(point);

            if (index < 0) {
                return;
            }

            WakeUp();
            _held[index] = false;
            _holdAnchors[index] = null;
            _holdSpeeds[index] = 0f;
            _previous[index] = _positions[index];
        }

        public bool IsPointHeld(Transform point) {
            int index = FindPointIndex(point);
            return IsHeld(index);
        }

        // Melepas semua titik yang ditahan. Kabel akan jatuh dari posisinya sekarang.
        public void ReleaseAllHeld() {
            if (!_initialized) {
                return;
            }

            WakeUp();

            for (int i = 0; i < _held.Length; i++) {
                _held[i] = false;
                _holdAnchors[i] = null;
                _holdSpeeds[i] = 0f;
                _previous[i] = _positions[i];
            }
        }

        // Mengembalikan titik yang ditahan sesuai konfigurasi Inspector, ke posisi awal di scene
        // (atau ke anchor-nya jika diisi).
        public void ApplyConfiguredHolds() {
            if (!_initialized || _heldPoints == null) {
                return;
            }

            WakeUp();

            for (int k = 0; k < _heldPoints.Length; k++) {
                int idx = FindPointIndex(_heldPoints[k].point);

                if (idx < 0) {
                    continue;
                }

                Transform anchor = _heldPoints[k].anchor;
                Vector3 position = anchor != null ? anchor.position : _initialPositions[idx];

                _held[idx] = true;
                _holdAnchors[idx] = anchor;
                _holdSpeeds[idx] = 0f;
                _holdTargets[idx] = position;
                _holdPositions[idx] = position;
                _positions[idx] = position;
                _previous[idx] = position;
            }
        }

        // Panggil fungsi ini jika Anda memunculkan CableSocket baru secara dinamis saat runtime.
        public static void RefreshSocketCache() {
            _cachedSockets = FindObjectsByType<CableSocket>(FindObjectsSortMode.None);
            _socketsCachedFrame = Time.frameCount;
        }

        [ContextMenu("Capture Fixed Cable Length")]
        public void CaptureFixedLength() {
            if (!HasPoints() || Application.isPlaying || _isPreviewing) {
                return;
            }

            _savedLengths = new float[_points.Length - 1];

            for (int i = 0; i < _savedLengths.Length; i++) {
                _savedLengths[i] = Mathf.Max(0.001f,
                    Vector3.Distance(_points[i].position, _points[i + 1].position));
            }
        }

        // ------------------------------------------------------------------
        // Unity lifecycle
        // ------------------------------------------------------------------

        private void Awake() {
            FindPoints();
        }

        private void OnEnable() {
            _points = null;
            _initialized = false;

            if (Application.isPlaying) {
                Initialize();
            }
        }

        private void OnDisable() {
            CableSimulationManager.Instance?.Unregister(this);

            _initialized = false;
            _isPreviewing = false;
            _hasInterpolationState = false;
            _grabTargetTransform = null;
            _sleeping = false;
            _quietSteps = 0;
        }

        private void FixedUpdate() {
            if (!Application.isPlaying) {
                return;
            }

            if (!_initialized) {
                Initialize();
            }

            // Registrasi ulang tiap frame: manager bisa dibuat/dihancurkan karena ada
            // beberapa komponen CableSimulationManager di scene, jadi kabel yang sempat
            // mendaftar ke manager yang sudah dihapus harus dipindah ke singleton aktif.
            CableSimulationManager.Instance?.Register(this);

            if (_sleeping) {
                if (ShouldStaySleeping()) {
                    return;
                }

                WakeUp();
            }

            if (_grabIndex >= 0) {
                return;
            }

            CacheInterpolationState(true);
            SimulateStep(Time.fixedDeltaTime);
            CacheInterpolationState(false);
            _hasInterpolationState = _initialized;
            UpdateSleepState();
        }

        private void LateUpdate() {
            if (!Application.isPlaying || !_initialized) {
                return;
            }

            CableSimulationManager.Instance?.Register(this);

            if (_grabIndex >= 0) {
                _hasInterpolationState = false;

                if (_grabTargetTransform != null) {
                    _grabTarget = _grabTargetTransform.position;
                }

                SimulateStep(Time.deltaTime);
                return;
            }

            if (!_hasInterpolationState) {
                return;
            }

            float alpha = Mathf.Clamp01(
                (Time.time - Time.fixedTime) / Time.fixedDeltaTime);

            for (int i = 0; i < _points.Length; i++) {
                if (_points[i] != null) {
                    _points[i].position = Vector3.Lerp(
                        _interpolatedPrevious[i], _interpolatedCurrent[i], alpha);
                }
            }
        }

        // ------------------------------------------------------------------
        // Simulasi utama
        // ------------------------------------------------------------------

        public void SimulateStep(float deltaTime) {
            FindPoints();

            if (!_initialized || deltaTime <= 0f) {
                return;
            }

            deltaTime = Mathf.Min(deltaTime, 0.05f);
            _stepDt = deltaTime;

            if (_isPreviewing && _worldCollision) {
                Physics.SyncTransforms();
            }

            Vector3 gravity = Physics.gravity * (_gravity * deltaTime * deltaTime);
            float stepDamping = GetStepDamping(deltaTime);

            // Langkah 1: prediksi posisi setiap partikel bebas.
            for (int i = 0; i < _positions.Length; i++) {
                if (IsHeld(i)) {
                    if (_holdAnchors[i] != null) {
                        _holdPositions[i] = _holdAnchors[i].position;
                    } else if (_holdSpeeds[i] > 0f) {
                        _holdPositions[i] = Vector3.MoveTowards(
                            _holdPositions[i], _holdTargets[i], _holdSpeeds[i] * deltaTime);
                    }

                    _positions[i] = _holdPositions[i];
                    _previous[i] = _holdPositions[i];
                    continue;
                }

                if (IsSocketPinned(i)) {
                    Vector3 socketPosition = _ends[i].Socket.AttachPosition;
                    _positions[i] = socketPosition;
                    _previous[i] = socketPosition;
                    continue;
                }

                if (i == _grabIndex) {
                    // Tidak teleport. Pergerakan grab ditangani ApplyGrab.
                    _previous[i] = _positions[i];
                    continue;
                }

                Vector3 oldPosition = _positions[i];
                Vector3 velocity = (oldPosition - _previous[i]) * stepDamping;
                Vector3 stepGravity = gravity;

                if (_supported[i]) {
                    float clearance = Vector3.Dot(
                        oldPosition - _supportPositions[i], _supportNormals[i]);

                    if (clearance > 0.02f) {
                        _supported[i] = false;
                    } else if (Vector3.Dot(stepGravity, _supportNormals[i]) < 0f) {
                        stepGravity = Vector3.ProjectOnPlane(stepGravity, _supportNormals[i]);
                    }
                }

                _positions[i] = oldPosition + velocity + stepGravity;
                _previous[i] = oldPosition;
            }

            int selfInterval = Mathf.Max(1, _selfCollisionInterval);
            int worldInterval = Mathf.Max(1, _worldCollisionInterval);
            int expectedSelfPasses = Mathf.Max(1, _iterations / selfInterval);
            float frictionKeep = Mathf.Pow(1f - _selfFriction, 1f / expectedSelfPasses);

            // Langkah 2: koreksi berulang. Dua iterasi terakhir selalu menjalankan tabrakan dunia,
            // supaya constraint jarak tidak menarik partikel kembali masuk ke objek.
            for (int iteration = 0; iteration < _iterations; iteration++) {
                SolveLengths();
                SolveAngularLimits();

                bool selfPass = iteration % selfInterval == selfInterval - 1;

                if (_selfCollision && selfPass) {
                    SolveSelfCollisions(frictionKeep);
                }

                if (_interCableCollision && selfPass && CableSimulationManager.Instance != null) {
                    CableSimulationManager.Instance.SolveInterCable(this);
                }

                ApplyGrab();

                bool finalPasses = iteration >= _iterations - 2;

                if (_worldCollision && (finalPasses || iteration % worldInterval == worldInterval - 1)) {
                    SolveCollisions();
                }
            }

            // Langkah 3: putuskan sambungan jika kabel ditarik melewati panjangnya.
            for (int endIndex = 0; endIndex < _positions.Length; endIndex += _positions.Length - 1) {
                CableAttachment end = _ends[endIndex];

                if (end == null || !end.IsAttached) {
                    continue;
                }

                float excess = GetReachDeficit(endIndex);

                if (_ends[0] != null && _ends[0].IsAttached
                    && _ends[_positions.Length - 1] != null
                    && _ends[_positions.Length - 1].IsAttached) {
                    float maxLength = 0f;

                    for (int i = 0; i < _lengths.Length; i++) {
                        maxLength += _lengths[i];
                    }

                    excess = Mathf.Max(excess, Vector3.Distance(
                        _positions[0], _positions[_positions.Length - 1]) - maxLength);
                }

                if (end.ShouldBreak(excess)) {
                    end.Detach();
                    _previous[endIndex] = _positions[endIndex];
                }
            }

            TryAutoSnapEndpoints();

            // Langkah 4: solve ulang ringan. Tabrakan dijalankan di setiap iterasi.
            for (int iteration = 0; iteration < 3; iteration++) {
                SolveLengths();
                SolveAngularLimits();
                ApplyGrab();

                if (_worldCollision) {
                    SolveCollisions();
                }

                // Tabrakan antar-kabel juga dijalankan di akhir, setelah ApplyGrab.
                // Sebelumnya pass ini hanya ada di langkah 2 sehingga dorongan terakhir
                // dari constraint panjang bisa menarik partikel kembali menembus kabel lain.
                if (_interCableCollision && CableSimulationManager.Instance != null) {
                    CableSimulationManager.Instance.SolveInterCable(this);
                }
            }

            // Langkah terakhir: Point yang digenggam / ditahan lunak ikut dikoreksi
            // agar panjang segmen tetap. Tanpa ini, tarikan ke kursor bisa
            // meregangkan jarak antar Point (mis. saat target di luar jangkauan).
            if (_grabIndex >= 0 || HasSoftHeldPoint()) {
                SolveLengths(false);
                SyncSoftHoldPositions();
            }

            for (int i = 0; i < _supported.Length; i++) {
                if (_supported[i]) {
                    Vector3 normal = _supportNormals[i];
                    Vector3 offset = _positions[i] - _supportPositions[i];
                    _supportPositions[i] += Vector3.ProjectOnPlane(offset, normal);
                }
            }

            for (int i = 0; i < _positions.Length; i++) {
                if (_points[i] != null) {
                    _points[i].position = _positions[i];
                }
            }
        }

        private float GetStepDamping(float deltaTime) {
            float referenceStep = Time.fixedDeltaTime > 0f
                ? Time.fixedDeltaTime
                : 0.02f;

            return Mathf.Pow(_damping, deltaTime / referenceStep);
        }

        // ------------------------------------------------------------------
        // Tidur (sleep)
        // ------------------------------------------------------------------

        private bool AreBothEndsAttached() {
            return _positions != null
                && IsSocketPinned(0)
                && IsSocketPinned(_positions.Length - 1);
        }

        private bool ShouldStaySleeping() {
            if (_grabIndex >= 0 || !AreBothEndsAttached()) {
                return false;
            }

            Vector3 a = _ends[0].Socket.AttachPosition;
            Vector3 b = _ends[_positions.Length - 1].Socket.AttachPosition;

            return (a - _sleepAnchorA).sqrMagnitude < 0.00000001f
                && (b - _sleepAnchorB).sqrMagnitude < 0.00000001f;
        }

        private void UpdateSleepState() {
            if (!_sleepEnabled || _grabIndex >= 0 || !AreBothEndsAttached()) {
                _quietSteps = 0;
                return;
            }

            float maxMoveSq = 0f;

            for (int i = 0; i < _positions.Length; i++) {
                float moveSq = (_positions[i] - _interpolatedPrevious[i]).sqrMagnitude;
                maxMoveSq = Mathf.Max(maxMoveSq, moveSq);
            }

            _quietSteps = maxMoveSq < _sleepSpeed * _sleepSpeed ? _quietSteps + 1 : 0;

            if (_quietSteps < _sleepAfterSteps) {
                return;
            }

            _sleeping = true;
            _sleepAnchorA = _ends[0].Socket.AttachPosition;
            _sleepAnchorB = _ends[_positions.Length - 1].Socket.AttachPosition;

            // Samakan interpolasi agar render tidak tertinggal di posisi lama.
            for (int i = 0; i < _positions.Length; i++) {
                _interpolatedPrevious[i] = _interpolatedCurrent[i];
            }
        }

        // ------------------------------------------------------------------
        // Status partikel
        // ------------------------------------------------------------------

        private bool HasPoints() {
            FindPoints();
            return _points != null && _points.Length >= 2;
        }

        private bool EnsureInitialized() {
            if (!_initialized) {
                Initialize();
            }

            return _initialized;
        }

        private bool IsHeld(int index) {
            return _held != null && index >= 0 && index < _held.Length && _held[index];
        }

        // Perilaku asli: ujung yang terpasang ke socket.
        private bool IsSocketPinned(int index) {
            if (_ends != null && index >= 0 && index < _ends.Length && _ends[index] != null) {
                if (_ends[index].IsGrabbedByObjectGrabbable) {
                    return false;
                }

                return _ends[index].IsAttached;
            }

            return false;
        }

        // Semua titik yang tidak boleh didorong tabrakan: held, socket, atau titik yang digenggam.
        private bool IsPinned(int index) {
            return IsHeld(index) || IsSocketPinned(index);
        }

        // Partikel yang tidak boleh didorong oleh constraint jarak dan sudut.
        private bool IsFixed(int index) {
            return IsFixed(index, true);
        }

        // keepDriven = false dipakai di akhir step: Point yang digenggam atau
        // ditahan lunak ikut digeser oleh constraint panjang, sehingga jarak
        // antar Point tidak berubah saat ditarik melewati jangkauan kabel.
        private bool IsFixed(int index, bool keepDriven) {
            if (IsSocketPinned(index)) {
                return true;
            }

            if (IsHeld(index)) {
                return keepDriven || _holdSpeeds == null || _holdSpeeds[index] <= 0f;
            }

            return keepDriven && index == _grabIndex;
        }

        // True jika ada Point yang ditahan lunak (target bergerak, bukan anchor).
        private bool HasSoftHeldPoint() {
            if (_held == null || _holdSpeeds == null) {
                return false;
            }

            for (int i = 0; i < _held.Length; i++) {
                if (_held[i] && _holdSpeeds[i] > 0f) {
                    return true;
                }
            }

            return false;
        }

        // Setelah constraint panjang menggeser Point yang ditahan lunak, posisi
        // tahan ikut disamakan agar tidak melompat di step berikutnya.
        private void SyncSoftHoldPositions() {
            if (_held == null || _holdSpeeds == null || _holdPositions == null) {
                return;
            }

            for (int i = 0; i < _held.Length; i++) {
                if (_held[i] && _holdSpeeds[i] > 0f) {
                    _holdPositions[i] = _positions[i];
                }
            }
        }

        private float GetReachDeficit(int endIndex) {
            if (_grabIndex <= 0 || _grabIndex >= _positions.Length - 1) {
                return 0f;
            }

            float reachable = 0f;
            int start = endIndex == 0 ? 0 : _grabIndex;
            int last = endIndex == 0 ? _grabIndex : _lengths.Length;

            for (int i = start; i < last; i++) {
                reachable += _lengths[i];
            }

            return Mathf.Max(0f, Vector3.Distance(_positions[endIndex], _grabTarget) - reachable);
        }

        // ------------------------------------------------------------------
        // Socket
        // ------------------------------------------------------------------

        private static CableSocket[] GetSockets() {
            if (_cachedSockets == null || (!Application.isPlaying && _socketsCachedFrame != Time.frameCount)) {
                RefreshSocketCache();
            }

            return _cachedSockets;
        }

        private CableSocket FindSnapSocketAt(CableAttachment end,
            Vector3 previousPosition, Vector3 pointPosition, bool automatic) {
            if (end == null || !end.isActiveAndEnabled || end.IsAttached) {
                return null;
            }

            CableSocket[] sockets = GetSockets();
            CableSocket nearest = null;
            float bestDistance = float.PositiveInfinity;
            Vector3 movement = pointPosition - previousPosition;
            float movementLengthSquared = movement.sqrMagnitude;

            for (int i = 0; i < sockets.Length; i++) {
                CableSocket socket = sockets[i];

                if (socket == null || !socket.CanAttach(end)) {
                    continue;
                }

                if (automatic && !end.CanAutoAttach(socket)) {
                    continue;
                }

                Vector3 socketPosition = socket.AttachPosition;
                Vector3 closestPosition = pointPosition;

                // Cek kontinu: tangkap ujung yang melewati socket di antara dua frame.
                if (automatic && movementLengthSquared > 0.000001f) {
                    float t = Mathf.Clamp01(Vector3.Dot(
                        socketPosition - previousPosition, movement) / movementLengthSquared);
                    closestPosition = previousPosition + movement * t;
                }

                float distance = (socketPosition - closestPosition).sqrMagnitude;
                float radius = socket.SnapDistance;

                if (distance <= radius * radius && distance < bestDistance) {
                    nearest = socket;
                    bestDistance = distance;
                }
            }

            return nearest;
        }

        private void TryAutoSnapEndpoints() {
            int last = _positions.Length - 1;

            for (int index = 0; index <= last; index += last) {
                // Titik yang ditahan tidak ikut menempel ke socket.
                if (IsHeld(index)) {
                    continue;
                }

                CableAttachment end = _ends[index];

                if (end == null || end.IsAttached) {
                    continue;
                }

                CableSocket socket = FindSnapSocketAt(
                    end, _previous[index], _positions[index], true);

                if (socket != null && end.TryAttach(socket)) {
                    _positions[index] = socket.AttachPosition;
                    _previous[index] = _positions[index];
                }

                end.ClearAutoAttachBlockIfOutside(_positions[index]);
            }
        }

        // ------------------------------------------------------------------
        // Hierarki dan inisialisasi
        // ------------------------------------------------------------------

        private void FindPoints() {
            // Saat Play, cek hierarki cukup sekali per frame.
            if (Application.isPlaying && _points != null && _validatedFrame == Time.frameCount) {
                return;
            }

            _validatedFrame = Time.frameCount;

            Transform root = transform.Find("Points");

            if (root == null || root.childCount < 2) {
                _points = null;
                _initialized = false;
                _isPreviewing = false;
                return;
            }

            if (_points != null && _points.Length == root.childCount) {
                bool unchanged = true;

                for (int i = 0; i < _points.Length; i++) {
                    if (_points[i] == null || _points[i] != root.GetChild(i)) {
                        unchanged = false;
                        break;
                    }
                }

                if (unchanged) {
                    return;
                }
            }

            _points = new Transform[root.childCount];

            for (int i = 0; i < root.childCount; i++) {
                _points[i] = root.GetChild(i);
            }

            _initialized = false;
            _isPreviewing = false;
            _grabIndex = -1;
            _grabTargetTransform = null;
            _hasInterpolationState = false;
        }

        private void Initialize() {
            _initialized = false;

            if (!HasPoints()) {
                Debug.LogWarning("[PhysicsCable] Tambahkan minimal 2 objek di bawah PhysicsCable/Points.", this);
                return;
            }

            int count = _points.Length;
            _positions = new Vector3[count];
            _previous = new Vector3[count];
            _lengths = new float[count - 1];
            _ends = new CableAttachment[count];
            _spheres = new SphereCollider[count];
            _particleRadii = new float[count];
            _physicalRadii = new float[count];
            _queryRadii = new float[count];
            _supported = new bool[count];
            _supportNormals = new Vector3[count];
            _supportPositions = new Vector3[count];
            _interpolatedPrevious = new Vector3[count];
            _interpolatedCurrent = new Vector3[count];
            _held = new bool[count];
            _holdPositions = new Vector3[count];
            _holdTargets = new Vector3[count];
            _holdSpeeds = new float[count];
            _holdAnchors = new Transform[count];
            _initialPositions = new Vector3[count];
            _grabIndex = -1;
            _grabTargetTransform = null;
            _hasInterpolationState = false;
            _sleeping = false;
            _quietSteps = 0;

            GetSockets();

            // Ukuran tabel hash: pangkat dua, minimal 64, sekitar dua kali jumlah partikel.
            int gridSize = 64;

            while (gridSize < count * 2) {
                gridSize <<= 1;
            }

            _gridHead = new int[gridSize];
            _gridNext = new int[count];
            _gridMask = gridSize - 1;

            for (int i = 0; i < count; i++) {
                _positions[i] = _points[i].position;
                _previous[i] = _positions[i];
                _initialPositions[i] = _positions[i];
                _ends[i] = _points[i].GetComponent<CableAttachment>();

                if (_ends[i] != null) {
                    _ends[i].BindToCable(this, i);
                }

                _spheres[i] = _points[i].GetComponent<SphereCollider>();
                _physicalRadii[i] = CalculateParticleRadius(i);
                _particleRadii[i] = _physicalRadii[i];
                _queryRadii[i] = _particleRadii[i] + Mathf.Max(0.001f, _collisionRadius);

                if (i > 0) {
                    _lengths[i - 1] = _savedLengths != null && _savedLengths.Length == count - 1
                        ? Mathf.Max(0.001f, _savedLengths[i - 1])
                        : Mathf.Max(0.001f, Vector3.Distance(_positions[i - 1], _positions[i]));
                }
            }

            // Panjang segmen terpendek membatasi radius partikel dan diameter self-collision,
            // supaya Point tetangga tidak saling dorong secara berlebihan.
            float minSegment = float.MaxValue;
            float maxSegment = 0f;

            for (int i = 0; i < _lengths.Length; i++) {
                minSegment = Mathf.Min(minSegment, _lengths[i]);
                maxSegment = Mathf.Max(maxSegment, _lengths[i]);
            }

            _minSegment = Mathf.Max(0.001f, minSegment);
            _maxSegment = Mathf.Max(0.001f, maxSegment);

            float maxRadius = _minSegment * 0.5f;

            for (int i = 0; i < count; i++) {
                _particleRadii[i] = Mathf.Min(_particleRadii[i], maxRadius);
                _queryRadii[i] = _particleRadii[i] + Mathf.Max(0.001f, _collisionRadius);
            }

            _selfDiameter = Mathf.Min(_particleRadius * 2f, _minSegment);

            float maxPhysicalRadius = 0f;

            for (int i = 0; i < count; i++) {
                maxPhysicalRadius = Mathf.Max(maxPhysicalRadius, _physicalRadii[i]);
            }

            _maxPhysicalDiameter = Mathf.Max(0.001f, maxPhysicalRadius * 2f);

            WarnHeldInsideColliders();

            _initialized = true;
            ApplyConfiguredHolds();

            CableSimulationManager.Instance?.Register(this);
        }

        // Memberi peringatan jika held point dari Inspector berada di dalam objek lain.
        private void WarnHeldInsideColliders() {
            if (_heldPoints == null) {
                return;
            }

            for (int k = 0; k < _heldPoints.Length; k++) {
                int idx = FindPointIndex(_heldPoints[k].point);

                if (idx < 0) {
                    continue;
                }

                Transform anchor = _heldPoints[k].anchor;
                Vector3 position = anchor != null ? anchor.position : _initialPositions[idx];
                float radius = Mathf.Max(0.001f, _particleRadii[idx]);

                int hitCount = Physics.OverlapSphereNonAlloc(
                    position, radius, _hits, Physics.AllLayers, QueryTriggerInteraction.Ignore);

                for (int j = 0; j < hitCount; j++) {
                    Collider hit = _hits[j];

                    if (hit == null || hit.transform.IsChildOf(transform)) {
                        continue;
                    }

                    Debug.LogWarning(
                        $"[PhysicsCable] Held point '{_points[idx].name}' berada di dalam '{hit.name}'. Pindahkan keluar dari objek.", this);
                    break;
                }
            }
        }

        private void CacheInterpolationState(bool previous) {
            if (_positions == null) {
                return;
            }

            if (_interpolatedPrevious == null || _interpolatedPrevious.Length != _positions.Length) {
                _interpolatedPrevious = new Vector3[_positions.Length];
                _interpolatedCurrent = new Vector3[_positions.Length];
            }

            Vector3[] target = previous ? _interpolatedPrevious : _interpolatedCurrent;

            for (int i = 0; i < _positions.Length; i++) {
                target[i] = _positions[i];
            }
        }

        // ------------------------------------------------------------------
        // Constraint
        // ------------------------------------------------------------------

        private void SolveLengths(bool keepDrivenFixed = true) {
            for (int i = 0; i < _lengths.Length; i++) {
                int next = i + 1;
                Vector3 difference = _positions[next] - _positions[i];
                float distance = difference.magnitude;

                if (distance < 0.00001f) {
                    continue;
                }

                Vector3 correction = difference * ((distance - _lengths[i]) / distance);
                bool firstFixed = IsFixed(i, keepDrivenFixed);
                bool secondFixed = IsFixed(next, keepDrivenFixed);

                if (!firstFixed && !secondFixed) {
                    _positions[i] += correction * 0.5f;
                    _positions[next] -= correction * 0.5f;
                } else if (!firstFixed) {
                    _positions[i] += correction;
                } else if (!secondFixed) {
                    _positions[next] -= correction;
                }
            }
        }

        private void SolveAngularLimits() {
            if (_maxBendAngle <= 0f || _maxBendAngle >= 180f || _positions.Length < 3) {
                return;
            }

            float minIncludedAngle = Mathf.Deg2Rad * (180f - _maxBendAngle);
            float cosMinIncluded = Mathf.Cos(minIncludedAngle);
            const float tolerance = 0.0005f;
            const float relaxation = 0.8f;

            for (int i = 1; i < _positions.Length - 1; i++) {
                Vector3 previous = _positions[i - 1];
                Vector3 point = _positions[i];
                Vector3 next = _positions[i + 1];
                Vector3 previousOffset = previous - point;
                Vector3 nextOffset = next - point;

                float previousLength = _lengths != null && i - 1 < _lengths.Length
                    ? _lengths[i - 1]
                    : previousOffset.magnitude;
                float nextLength = _lengths != null && i < _lengths.Length
                    ? _lengths[i]
                    : nextOffset.magnitude;

                if (previousLength < 0.00001f || nextLength < 0.00001f) {
                    continue;
                }

                float minDistance = Mathf.Sqrt(
                    previousLength * previousLength
                    + nextLength * nextLength
                    - 2f * previousLength * nextLength * cosMinIncluded);

                Vector3 chord = next - previous;
                float distance = chord.magnitude;

                if (distance >= minDistance - tolerance || distance < 0.00001f) {
                    continue;
                }

                Vector3 direction = chord / distance;
                float correction = (minDistance - distance) * relaxation;
                bool previousFixed = IsFixed(i - 1);
                bool nextFixed = IsFixed(i + 1);

                if (previousFixed && nextFixed) {
                    continue;
                }

                if (!previousFixed && !nextFixed) {
                    _positions[i - 1] -= direction * (correction * 0.5f);
                    _positions[i + 1] += direction * (correction * 0.5f);
                } else if (!previousFixed) {
                    _positions[i - 1] -= direction * correction;
                } else {
                    _positions[i + 1] += direction * correction;
                }
            }
        }

        // Grab keras langsung di target. Grab lunak bergerak maksimal _grabMaxSpeed per detik.
        private void ApplyGrab() {
            if (_grabIndex < 0 || _grabIndex >= _positions.Length || IsPinned(_grabIndex)) {
                return;
            }

            if (_hardGrab || _grabMaxSpeed <= 0f) {
                _positions[_grabIndex] = _grabTarget;
                return;
            }

            // Dibagi jumlah iterasi karena ApplyGrab dipanggil setiap iterasi.
            float maxStep = _grabMaxSpeed * _stepDt / Mathf.Max(1, _iterations);
            _positions[_grabIndex] = Vector3.MoveTowards(_positions[_grabIndex], _grabTarget, maxStep);
        }

        // ------------------------------------------------------------------
        // Self-collision (spatial hash, koreksi rata-rata, gesekan, tanpa pantulan)
        // ------------------------------------------------------------------

        private void BuildSelfCollisionGrid(float invCellSize) {
            for (int b = 0; b < _gridHead.Length; b++) {
                _gridHead[b] = -1;
            }

            for (int i = 0; i < _positions.Length; i++) {
                Vector3 p = _positions[i];
                int bucket = CellBucket(
                    Mathf.FloorToInt(p.x * invCellSize),
                    Mathf.FloorToInt(p.y * invCellSize),
                    Mathf.FloorToInt(p.z * invCellSize),
                    _gridMask);

                _gridNext[i] = _gridHead[bucket];
                _gridHead[bucket] = i;
            }
        }

        private static int CellBucket(int x, int y, int z, int mask) {
            unchecked {
                int h = x * 73856093 ^ y * 19349663 ^ z * 83492791;
                return h & mask;
            }
        }

        private bool ContainsBucket(int bucket, int count) {
            for (int q = 0; q < count; q++) {
                if (_visitedBuckets[q] == bucket) {
                    return true;
                }
            }

            return false;
        }

        private void SolveSelfCollisions(float frictionKeep) {
            int n = _positions.Length;

            if (n < 3 || _gridHead == null) {
                return;
            }

            if (_selfCorrection == null || _selfCorrection.Length != n) {
                _selfCorrection = new Vector3[n];
                _selfAway = new Vector3[n];
                _selfContacts = new int[n];
            }

            System.Array.Clear(_selfCorrection, 0, n);
            System.Array.Clear(_selfAway, 0, n);
            System.Array.Clear(_selfContacts, 0, n);

            float diameter = _selfDiameter;
            float diameterSq = diameter * diameter;
            float invCell = 1f / diameter;

            BuildSelfCollisionGrid(invCell);

            float restSq = _restSpeed * _restSpeed;

            // Pass 1: kumpulkan koreksi dari semua pasangan tanpa mengubah posisi.
            for (int i = 0; i < n; i++) {
                Vector3 pi = _positions[i];
                int cx = Mathf.FloorToInt(pi.x * invCell);
                int cy = Mathf.FloorToInt(pi.y * invCell);
                int cz = Mathf.FloorToInt(pi.z * invCell);
                bool iFixed = IsFixed(i);
                int visited = 0;

                for (int dx = -1; dx <= 1; dx++) {
                    for (int dy = -1; dy <= 1; dy++) {
                        for (int dz = -1; dz <= 1; dz++) {
                            int bucket = CellBucket(cx + dx, cy + dy, cz + dz, _gridMask);

                            if (ContainsBucket(bucket, visited)) {
                                continue;
                            }

                            _visitedBuckets[visited++] = bucket;

                            for (int j = _gridHead[bucket]; j != -1; j = _gridNext[j]) {
                                if (j <= i + _selfSkipNeighbors) {
                                    continue;
                                }

                                Vector3 delta = _positions[j] - pi;
                                float distSq = delta.sqrMagnitude;

                                if (distSq >= diameterSq) {
                                    continue;
                                }

                                bool jFixed = IsFixed(j);

                                if (iFixed && jFixed) {
                                    continue;
                                }

                                Vector3 normal;
                                float penetration;

                                if (distSq < 1e-12f) {
                                    normal = Vector3.up;
                                    penetration = diameter;
                                } else {
                                    float dist = Mathf.Sqrt(distSq);
                                    normal = delta / dist;
                                    penetration = diameter - dist;
                                }

                                float wi = iFixed ? 0f : 1f;
                                float wj = jFixed ? 0f : 1f;
                                float wSum = wi + wj;
                                Vector3 push = normal * penetration;

                                _selfCorrection[i] -= push * (wi / wSum);
                                _selfCorrection[j] += push * (wj / wSum);
                                _selfAway[i] -= normal;
                                _selfAway[j] += normal;
                                _selfContacts[i]++;
                                _selfContacts[j]++;
                            }
                        }
                    }
                }
            }

            // Pass 2: terapkan rata-rata koreksi, lalu buang kecepatan ke arah kontak (tanpa pantulan).
            for (int i = 0; i < n; i++) {
                if (_selfContacts[i] == 0 || IsFixed(i)) {
                    continue;
                }

                Vector3 velocity = _positions[i] - _previous[i];
                float average = _selfCollisionStiffness / _selfContacts[i];
                _positions[i] += _selfCorrection[i] * average;

                Vector3 away = _selfAway[i];

                if (away.sqrMagnitude < 0.000000000001f) {
                    continue;
                }

                Vector3 normal = away.normalized;
                Vector3 tangential = Vector3.ProjectOnPlane(velocity, normal) * frictionKeep;

                if (tangential.sqrMagnitude < restSq) {
                    tangential = Vector3.zero;
                }

                _previous[i] = _positions[i] - tangential;
            }
        }

        // ------------------------------------------------------------------
        // Rintangan dunia
        // ------------------------------------------------------------------

        private float CalculateParticleRadius(int index) {
            if (_spheres != null && index < _spheres.Length && _spheres[index] != null) {
                Vector3 scale = _points[index].lossyScale;
                float maxScale = Mathf.Max(
                    Mathf.Abs(scale.x),
                    Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));

                return _spheres[index].radius * maxScale;
            }

            return Mathf.Max(0.001f, _particleRadius);
        }

        // True jika collider ini adalah bagian dari objek yang digerakkan CharacterController (player).
        private static bool IsCharacterController(Collider obstacle) {
            return obstacle is CharacterController
                || obstacle.GetComponentInParent<CharacterController>() != null;
        }

        private static bool CanUseClosestPoint(Collider obstacle) {
            if (obstacle is BoxCollider || obstacle is SphereCollider || obstacle is CapsuleCollider) {
                return true;
            }

            return obstacle is MeshCollider meshCollider && meshCollider.convex;
        }

        private void SolveCollisions() {
            for (int i = 0; i < _positions.Length; i++) {
                if (IsPinned(i)) {
                    continue;
                }

                float particleRadius = _particleRadii[i];
                float radiusSq = particleRadius * particleRadius;
                float queryRadius = _queryRadii[i];

                int hitCount = Physics.OverlapSphereNonAlloc(
                    _positions[i], queryRadius, _hits, Physics.AllLayers,
                    QueryTriggerInteraction.Ignore);

                for (int j = 0; j < hitCount; j++) {
                    Collider obstacle = _hits[j];

                    if (obstacle == null || obstacle.transform.IsChildOf(transform)) {
                        continue;
                    }

                    if (_ignoreCharacterControllers && IsCharacterController(obstacle)) {
                        continue;
                    }

                    if (!ComputeContact(i, obstacle, particleRadius, radiusSq,
                        out Vector3 normal, out float depth)) {
                        continue;
                    }

                    Vector3 velocity = _positions[i] - _previous[i];
                    _positions[i] += normal * (depth + 0.0005f);

                    if (normal.y > 0.2f) {
                        _supported[i] = true;
                        _supportNormals[i] = normal;
                        _supportPositions[i] = _positions[i];
                    }

                    _previous[i] = _positions[i] - Vector3.ProjectOnPlane(velocity, normal);
                }
            }
        }

        // True jika Point index ini termasuk Held Points yang diatur di Inspector (_heldPoints).
        public bool IsConfiguredHeldIndex(int index) {
            if (_heldPoints == null || index < 0) {
                return false;
            }

            for (int k = 0; k < _heldPoints.Length; k++) {
                if (_heldPoints[k].point == null) {
                    continue;
                }

                if (FindPointIndex(_heldPoints[k].point) == index) {
                    return true;
                }
            }

            return false;
        }

        // Menghitung arah dan kedalaman tembus. Jalur cepat untuk Box, Sphere, Capsule, dan Convex Mesh.
        // Jika partikel sudah di dalam objek, atau objeknya non-convex, memakai ComputePenetration.
        private bool ComputeContact(int i, Collider obstacle, float particleRadius, float radiusSq,
            out Vector3 normal, out float depth) {
            normal = Vector3.zero;
            depth = 0f;
            Vector3 p = _positions[i];

            if (CanUseClosestPoint(obstacle)) {
                Vector3 closest = obstacle.ClosestPoint(p);
                Vector3 delta = p - closest;
                float distSq = delta.sqrMagnitude;

                if (distSq > 1e-10f) {
                    if (distSq >= radiusSq) {
                        return false;
                    }

                    float dist = Mathf.Sqrt(distSq);
                    normal = delta / dist;
                    depth = particleRadius - dist;
                    return true;
                }

                // Partikel di dalam collider: lanjut ke jalur penetrasi di bawah.
            }

            if (_spheres != null && _spheres[i] != null) {
                return Physics.ComputePenetration(
                    _spheres[i], p, _points[i].rotation,
                    obstacle, obstacle.transform.position, obstacle.transform.rotation,
                    out normal, out depth);
            }

            // Fallback tanpa SphereCollider: dorong menjauh dari pusat collider.
            Vector3 away = p - obstacle.bounds.center;

            if (away.sqrMagnitude < 1e-10f) {
                away = Vector3.up;
            }

            normal = away.normalized;
            depth = particleRadius;
            return true;
        }
    }
}