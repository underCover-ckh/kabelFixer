using System;
using UnityEngine;

namespace CablePhysics {
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ObjectGrabbable))]
    [DefaultExecutionOrder(10)] // Setelah PhysicsCable, agar posisi grab menang di frame ini
    public sealed class CableAttachment : MonoBehaviour {
        private static readonly Quaternion PlugFlip = Quaternion.Euler(0f, 180f, 0f);

        public static event EventHandler OnAnyAttachmentGrabbed;
        public static event EventHandler OnAnyAttachmentReleased;

        public static void ResetStaticData() {
            OnAnyAttachmentGrabbed = null;
            OnAnyAttachmentReleased = null;
        }

        [Header("Attachment")]
        [SerializeField] private CableSocket _socket;
        [Tooltip("Jarak tarik (meter) di atas kabel sebelum plug terlepas dari socket.")]
        [SerializeField, Min(0.01f)] private float _breakThreshold = 0.15f;

        [Header("Kerusakan")]
        [Tooltip("Plug yang rusak tidak bisa dipasang ke socket mana pun.")]
        [SerializeField] private bool isBroken;

        [Header("Tipe Port")]
        [SerializeField] private PortTypeSO portTypeData;

        [Header("Minigame Solder")]
        [Tooltip("Opsional. ToolsSO Solder yang wajib dipegang saat memasang plug. Kosongkan jika tool apa pun boleh.")]
        [SerializeField] private ToolsSO requiredSolderToolSO;

        [Header("Visual Plug")]
        [SerializeField] private Transform plugVisualContainer;

        [Header("Tabrakan Player")]
        [Tooltip("Semua collider kabel tidak akan menabrak/mendorong atau mengangkat Player. " +
                 "Memakai Physics.IgnoreCollision, bukan Layer, sehingga collider tetap bisa di-raycast.")]
        [SerializeField] private bool _ignorePlayerCollision = true;

        public CableSocket Socket => _socket;
        public bool IsAttached => isActiveAndEnabled && _socket != null && _socket.isActiveAndEnabled;
        public bool IsBroken => isBroken;
        public ObjectGrabbable Grabbable => _objectGrabbable;
        public bool IsGrabbedByObjectGrabbable => _isGrabbedByObjectGrabbable;
        public bool HasPlugVisual => _spawnedPlugVisual != null;
        public Transform PlugVisualContainer => plugVisualContainer;
        public PortTypeSO PortTypeData => portTypeData;

        private GameObject _spawnedPlugVisual;
        private MeshRenderer _plugMeshRenderer;
        private ObjectGrabbable _objectGrabbable;
        private PhysicsCable _parentCable;
        private int _pointIndex = -1;
        private bool _isGrabbedByObjectGrabbable;
        private bool _manualAttachOnly;
        private CableSocket _blockedSocket;
        private CableSocket _focusSocket;
        private Transform _grabPointReference;
        private Vector3 _dynamicRotationOffset = Vector3.zero;
        private CharacterController _playerController;
        private bool _refreshPlayerCollisionNextLateUpdate;

        private void Awake() {
            _objectGrabbable = GetComponent<ObjectGrabbable>();
            _parentCable = GetComponentInParent<PhysicsCable>();
            _plugMeshRenderer = GetComponent<MeshRenderer>();
        }

        private void OnEnable() {
            ApplyPlayerCollisionIgnore();

            // Pasang ulang ke socket jika masih valid; jika gagal, anggap tidak terpasang.
            if (_socket != null && !_socket.TryAttach(this)) {
                _socket = null;
            }
        }

        private void Start() {
            // PlayerInteract/Player baru pasti sudah dibuat saat Start.
            // OnEnable bisa berjalan lebih dulu dari Awake Player.
            ApplyPlayerCollisionIgnore();
        }

        private void OnDisable() {
            // Lepas claim di socket, tapi simpan referensinya agar bisa dipasang ulang saat OnEnable.
            if (_socket != null) {
                _socket.Release(this);
            }
        }

        private void OnValidate() {
            _breakThreshold = Mathf.Max(0.01f, _breakThreshold);
        }

        private void LateUpdate() {
            // Saat digenggam, objek ini hanya mengikuti tangan secara visual.
            // Gerak fisik kabel diurus PhysicsCable lewat BeginGrab di FixedUpdate.
            // Posisi TIDAK ditempel langsung ke GrabPoint, supaya jarak antar Point
            // tetap mengikuti panjang segmen kabel saat ditarik dengan mouse.
            if (_isGrabbedByObjectGrabbable && _grabPointReference != null) {
                if (!IsDrivenByCable()) {
                    transform.position = _grabPointReference.position;
                }

                transform.rotation = _grabPointReference.rotation;
            }

            UpdatePlugRotation();

            // PlayerInteract baru meng-enable collider setelah Drop; terapkan ulang
            // di akhir frame agar status abaikan-tabrakan dengan Player tetap aktif.
            if (_refreshPlayerCollisionNextLateUpdate) {
                _refreshPlayerCollisionNextLateUpdate = false;
                ApplyPlayerCollisionIgnore();
            }
        }

        // ------------------------------------------------------------------
        // Grab dengan ObjectGrabbable
        // ------------------------------------------------------------------

        public void GrabWithObjectGrabbable(Transform grabPoint) {
            if (grabPoint == null) {
                return;
            }

            if (IsAttached) {
                Detach();
            }

            _isGrabbedByObjectGrabbable = true;
            _manualAttachOnly = true;
            _focusSocket = null;
            _grabPointReference = grabPoint;

            bool drivenByCable = IsDrivenByCable();

            if (_objectGrabbable != null) {
                _objectGrabbable.Grab(grabPoint);

                // Jika Point diatur PhysicsCable, jangan biarkan Transform menempel
                // langsung ke GrabPoint. Titik bergerak lewat constraint kabel.
                _objectGrabbable.SetFollowGrabPoint(!drivenByCable);
            }

            if (!drivenByCable) {
                transform.SetPositionAndRotation(grabPoint.position, grabPoint.rotation);
            }

            if (drivenByCable) {
                _parentCable.BeginGrab(_pointIndex, grabPoint);
            }

            // Collider bisa saja baru di-enable/disable oleh ObjectGrabbable/PlayerInteract.
            // Terapkan ulang agar status abaikan-tabrakan dengan Player tetap berlaku.
            ApplyPlayerCollisionIgnore();

            OnAnyAttachmentGrabbed?.Invoke(this, EventArgs.Empty);
        }

        // True jika posisi Point ini diatur oleh PhysicsCable (bukan ditempel ke GrabPoint).
        public bool IsDrivenByCable() {
            return _parentCable != null && _pointIndex >= 0;
        }

        public void DropFromObjectGrabbable(CableSocket blockSocket = null) {
            _isGrabbedByObjectGrabbable = false;
            _manualAttachOnly = false;
            ClearGrabPointReference();

            if (_objectGrabbable != null) {
                _objectGrabbable.SetFollowGrabPoint(true);
                _objectGrabbable.Drop();
            }

            // Drop meng-enable lagi collider. Terapkan ulang ignore agar tidak mendorong Player.
            ApplyPlayerCollisionIgnore();
            _refreshPlayerCollisionNextLateUpdate = true;

            if (blockSocket != null) {
                BlockAutoAttach(blockSocket);
            }

            if (_parentCable != null) {
                _parentCable.ReleaseGrab(_pointIndex);
            }

            OnAnyAttachmentReleased?.Invoke(this, EventArgs.Empty);
        }

        public void SetGrabPointReference(Transform grabPoint) {
            _grabPointReference = grabPoint;
        }

        public void ClearGrabPointReference() {
            _grabPointReference = null;
        }

        // ------------------------------------------------------------------
        // Binding dan konfigurasi
        // ------------------------------------------------------------------

        public void BindToCable(PhysicsCable cable, int pointIndex) {
            _parentCable = cable;
            _pointIndex = pointIndex;
            ApplyPlayerCollisionIgnore();
        }

        public void SetDynamicRotationOffset(Vector3 offset) {
            _dynamicRotationOffset = offset;
        }

        public void SetPlugVisualContainer(Transform container) {
            plugVisualContainer = container;
        }

        public void SetFocusSocket(CableSocket socket) {
            _focusSocket = socket;
        }

        public void SetPortTypeData(PortTypeSO type, bool refreshVisual = true) {
            portTypeData = type;

            if (refreshVisual) {
                UpdatePlugVisual();
            }
        }

        public int GetTypeID() {
            if (portTypeData == null) {
                return -1;
            }

            return portTypeData.GetTypeID();
        }

        public void SetManualAttachOnly(bool manual) {
            _manualAttachOnly = manual;
        }

        public void BlockAutoAttach(CableSocket socket) {
            _blockedSocket = socket;
        }

        public bool CanAutoAttach(CableSocket socket) {
            return !isBroken && !_manualAttachOnly && !_isGrabbedByObjectGrabbable
                && socket != null && socket != _blockedSocket;
        }

        public void ClearAutoAttachBlockIfOutside(Vector3 pointPosition) {
            if (_blockedSocket == null) {
                return;
            }

            float radius = _blockedSocket.SnapDistance;
            float distanceSqr = (pointPosition - _blockedSocket.AttachPosition).sqrMagnitude;

            if (distanceSqr > radius * radius) {
                _blockedSocket = null;
            }
        }

        // ------------------------------------------------------------------
        // Attach / detach
        // ------------------------------------------------------------------

        public bool ShouldBreak(float extraDistance) {
            return IsAttached && extraDistance > _breakThreshold;
        }

        public bool TryAttach(CableSocket socket) {
            if (isBroken || socket == null) {
                return false;
            }

            if (socket == _socket && IsAttached) {
                return true;
            }

            // Urutan aman: klaim socket baru dulu. Jika gagal, sambungan lama tetap utuh.
            CableSocket previous = _socket;

            if (!socket.TryAttach(this)) {
                return false;
            }

            if (previous != null && previous != socket) {
                previous.Release(this);
            }

            _socket = socket;
            _blockedSocket = null;
            _manualAttachOnly = false;
            _isGrabbedByObjectGrabbable = false;
            _focusSocket = null;

            transform.position = socket.AttachPosition;

            if (plugVisualContainer != null) {
                plugVisualContainer.SetPositionAndRotation(
                    socket.AttachPosition,
                    socket.AttachRotation * Quaternion.Euler(socket.PlugRotationOffset) * PlugFlip);
            }

            return true;
        }

        public void Detach() {
            if (_socket == null) {
                return;
            }

            _blockedSocket = _socket;
            _socket.Release(this);
            _socket = null;
            _focusSocket = null;
            ClearGrabPointReference();
        }

        public void Restore(CableSocket socket) {
            Detach();
            _blockedSocket = null;

            if (socket != null) {
                TryAttach(socket);
            }
        }

        public void SetBroken(bool broken) {
            if (isBroken == broken) {
                return;
            }

            isBroken = broken;

            if (isBroken && IsAttached) {
                Detach();
            }
        }

        public void RepairAttachment() {
            SetBroken(false);
        }

        // ------------------------------------------------------------------
        // Plug
        // ------------------------------------------------------------------

        /// <summary>Cek murah tanpa efek samping. Tidak mengubah portTypeData.</summary>
        public bool CanAcceptPlug(Plug plug) {
            if (plug == null || isBroken || IsAttached || _spawnedPlugVisual != null) {
                return false;
            }

            PortTypeSO plugType = plug.GetPortType();

            if (plugType == null) {
                return false;
            }

            if (portTypeData == null) {
                return true; // Akan diadopsi saat plug benar-benar dipasang
            }

            return IsCompatible(portTypeData, plugType);
        }

        /// <summary>
        /// Adopsi tipe port dari plug jika kabel belum punya tipe.
        /// Panggil ini secara eksplisit saat plug dipasang.
        /// </summary>
        public void AdoptPortType(PortTypeSO plugType) {
            if (portTypeData == null && plugType != null) {
                portTypeData = plugType;
            }
        }

        public void UpdatePlugVisual() {
            if (portTypeData == null || plugVisualContainer == null) {
                return;
            }

            ClearPlugVisual();

            if (portTypeData.PlugPrefab == null) {
                if (_plugMeshRenderer != null) {
                    _plugMeshRenderer.enabled = true;
                }

                return;
            }

            if (_plugMeshRenderer != null) {
                _plugMeshRenderer.enabled = false;
            }

            SpawnPlugVisual();
        }

        public bool TryOpenPlugAttachMinigame(PlayerInteract player) {
            if (player == null) {
                player = PlayerInteract.Instance != null
                    ? PlayerInteract.Instance
                    : FindFirstObjectByType<PlayerInteract>();
            }

            if (player == null) {
                return false;
            }

            if (_spawnedPlugVisual != null) {
                Debug.LogWarning("[CableAttachment] Kabel ini sudah memiliki plug!", this);
                return false;
            }

            Plug heldPlug = player.GetHeldPlug();

            if (heldPlug == null) {
                Debug.LogWarning("[CableAttachment] Player belum memegang Plug!", this);
                return false;
            }

            PortTypeSO plugType = heldPlug.GetPortType();

            if (plugType == null) {
                Debug.LogWarning("[CableAttachment] PortTypeSO pada Plug belum di-assign!", this);
                return false;
            }

            AdoptPortType(plugType);

            if (!IsCompatible(portTypeData, plugType)) {
                Debug.LogWarning(
                    $"[CableAttachment] Tipe Plug ({plugType.TypeName}) tidak cocok dengan tipe kabel ({portTypeData.TypeName})!", this);
                return false;
            }

            if (!IsSolderToolValid(player)) {
                return false;
            }

            if (MatchSystemManager.Instance == null) {
                Debug.LogWarning("[CableAttachment] MatchSystemManager tidak ditemukan di scene!", this);
                return false;
            }

            MatchSystemManager.Instance.OpenGame(this);
            return true;
        }

        public void RepairCable() {
            if (MatchSystemManager.Instance != null) {
                MatchSystemManager.Instance.OpenGame(this);
            }
        }

        /// <summary>Dipanggil oleh minigame saat berhasil. Memasang plug dari PortTypeSO.</summary>
        public bool TryAttachPlugFromMinigame() {
            if (_spawnedPlugVisual != null) {
                Debug.LogWarning("[CableAttachment] Kabel ini sudah memiliki plug!", this);
                return false;
            }

            if (portTypeData == null || portTypeData.PlugPrefab == null || plugVisualContainer == null) {
                Debug.LogWarning("[CableAttachment] PortTypeSO, PlugPrefab, atau plugVisualContainer belum di-assign!", this);
                return false;
            }

            SpawnPlugVisual();

            if (_plugMeshRenderer != null) {
                _plugMeshRenderer.enabled = false;
            }

            RepairAttachment();
            return true;
        }

        // ------------------------------------------------------------------
        // Tabrakan Player (tanpa Layer)
        // ------------------------------------------------------------------

        // Abaikan tabrakan seluruh collider kabel dengan semua collider Player.
        // Physics.IgnoreCollision hanya mematikan respons fisik, bukan raycast,
        // jadi plug tetap bisa diambil/di-interact seperti biasa.
        private void ApplyPlayerCollisionIgnore() {
            if (!_ignorePlayerCollision) {
                return;
            }

            CharacterController player = FindPlayerController();

            if (player == null) {
                return;
            }

            Collider[] playerColliders = player.GetComponentsInChildren<Collider>(true);

            // Abaikan seluruh kabel, bukan hanya Point ujung ini. Saat ujung kabel
            // dipegang, Point lain bisa bergeser ke bawah/atas Player dan mengangkat
            // atau mendorong CharacterController.
            Collider[] attachmentColliders = _parentCable != null
                ? _parentCable.GetComponentsInChildren<Collider>(true)
                : GetComponentsInChildren<Collider>(true);

            if (playerColliders.Length == 0 || attachmentColliders.Length == 0) {
                return;
            }

            for (int i = 0; i < attachmentColliders.Length; i++) {
                Collider attachmentCollider = attachmentColliders[i];

                if (attachmentCollider == null) {
                    continue;
                }

                for (int j = 0; j < playerColliders.Length; j++) {
                    Collider playerCollider = playerColliders[j];

                    if (playerCollider == null || playerCollider == attachmentCollider) {
                        continue;
                    }

                    Physics.IgnoreCollision(attachmentCollider, playerCollider, true);
                }
            }
        }

        private CharacterController FindPlayerController() {
            if (_playerController != null) {
                return _playerController;
            }

            GameObject playerObject = null;

            try {
                playerObject = GameObject.FindGameObjectWithTag("Player");
            } catch (UnityException) {
                // Tag Player tidak ada di project; pakai fallback di bawah.
            }

            if (playerObject != null) {
                _playerController = playerObject.GetComponent<CharacterController>();
            }

            if (_playerController == null) {
                _playerController = FindFirstObjectByType<CharacterController>();
            }

            return _playerController;
        }

        // ------------------------------------------------------------------
        // Helper privat
        // ------------------------------------------------------------------

        private static bool IsCompatible(PortTypeSO a, PortTypeSO b) {
            return PortTypeManager.Instance != null
                ? PortTypeManager.Instance.AreTypesCompatible(a, b)
                : a.GetTypeID() == b.GetTypeID();
        }

        private bool IsSolderToolValid(PlayerInteract player) {
            ToolsSO equippedTool = player.GetToolsEquipped();

            if (equippedTool == null) {
                Debug.LogWarning("[CableAttachment] Player belum memegang Tool (Solder)!", this);
                return false;
            }

            if (requiredSolderToolSO != null && equippedTool != requiredSolderToolSO) {
                Debug.LogWarning(
                    $"[CableAttachment] Tool yang dipegang ({equippedTool.ToolName}) bukan Solder yang sesuai ({requiredSolderToolSO.ToolName})!", this);
                return false;
            }

            return true;
        }

        private void SpawnPlugVisual() {
            _spawnedPlugVisual = Instantiate(portTypeData.PlugPrefab, plugVisualContainer);
            Transform visual = _spawnedPlugVisual.transform;
            visual.localPosition = Vector3.zero;
            visual.localRotation = Quaternion.identity;

            DisablePlugPhysics(_spawnedPlugVisual);
            ApplyPlayerCollisionIgnore();
        }

        private void ClearPlugVisual() {
            if (_spawnedPlugVisual != null) {
                Destroy(_spawnedPlugVisual);
                _spawnedPlugVisual = null;
            }
        }

        private void UpdatePlugRotation() {
            if (plugVisualContainer == null || _spawnedPlugVisual == null) {
                return;
            }

            CableSocket reference = IsAttached ? _socket : _focusSocket;

            if (reference != null) {
                plugVisualContainer.rotation =
                    reference.AttachRotation * Quaternion.Euler(_dynamicRotationOffset) * PlugFlip;
            } else if (_grabPointReference != null) {
                plugVisualContainer.rotation =
                    _grabPointReference.rotation * Quaternion.Euler(_dynamicRotationOffset);
            } else {
                plugVisualContainer.localRotation = Quaternion.Euler(_dynamicRotationOffset);
            }
        }

        private static void DisablePlugPhysics(GameObject plugVisual) {
            if (plugVisual == null) {
                return;
            }

            Rigidbody[] bodies = plugVisual.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < bodies.Length; i++) {
                if (bodies[i] == null) {
                    continue;
                }

                bodies[i].linearVelocity = Vector3.zero;
                bodies[i].angularVelocity = Vector3.zero;
                bodies[i].useGravity = false;
                bodies[i].isKinematic = true;
            }

            Collider[] colliders = plugVisual.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++) {
                if (colliders[i] != null) {
                    colliders[i].enabled = false;
                }
            }

            Plug[] plugs = plugVisual.GetComponentsInChildren<Plug>(true);
            for (int i = 0; i < plugs.Length; i++) {
                if (plugs[i] != null) {
                    plugs[i].enabled = false;
                }
            }
        }
    }
}