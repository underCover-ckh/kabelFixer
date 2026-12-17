using StarterAssets;
using UnityEngine;

namespace CablePhysics {
    [DisallowMultipleComponent]
    public sealed class CableSocket : MonoBehaviour, IInteractable {
        public float SnapDistance => _snapDistance;

        public Vector3 AttachPosition => _snapTarget != null ? _snapTarget.position : transform.position;
        public Quaternion AttachRotation => _snapTarget != null ? _snapTarget.rotation : transform.rotation;
        public Vector3 PlugRotationOffset => _plugRotationOffset;

        public bool IsOccupied => _attachedEnd != null;
        public CableAttachment AttachedEnd => _attachedEnd;

        public PortTypeSO SocketTypeData => socketTypeData;

        // Jika tipe socket belum diisi di Inspector, pakai tipe dari komponen Socket (mis. requiredCablePortType).
        public void SetSocketTypeIfMissing(PortTypeSO type) {
            if (socketTypeData == null && type != null) {
                socketTypeData = type;
            }
        }

        // True jika socket terisi plug yang tipenya cocok dan tidak rusak.
        public bool IsCorrectlyOccupied => _attachedEnd != null && CanAttach(_attachedEnd);

        [Header("Snap & Alignment")]
        [SerializeField, Min(0.01f)] private float _snapDistance = 0.35f;
        [SerializeField] private Transform _snapTarget;
        [SerializeField] private Vector3 _plugRotationOffset = Vector3.zero;

        [Header("MinigamePort Type")]
        [SerializeField] private PortTypeSO socketTypeData;

        [Header("Indicator Light / Visual")]
        [SerializeField] private GameObject indicatorLight;
        private Renderer indicatorRenderer;
        [SerializeField] private Material unConnectedMaterial;
        [SerializeField] private Material connectedMaterial;

        [Header("Collider")]
        [SerializeField] private GameObject socketObject;
        private Collider socketCollider;

        private CableAttachment _attachedEnd;

        // Collider plug yang dipakai saat terpasang, beserta status isTrigger aslinya untuk dikembalikan.
        private Collider[] _plugColliders;
        private bool[] _plugOriginalTrigger;

        private void Awake() {
            if (indicatorLight != null) {
                indicatorRenderer = indicatorLight.GetComponent<Renderer>();
            }

            if (socketObject != null) {
                socketCollider = socketObject.GetComponent<Collider>();
            }

            UpdateSocketTrigger();
        }

        public bool CanAttach(CableAttachment end) {
            if (!isActiveAndEnabled || end == null || end.IsBroken) {
                return false;
            }

            if (_attachedEnd != null && _attachedEnd != end) {
                return false;
            }

            if (PortTypeManager.Instance != null) {
                return PortTypeManager.Instance.AreTypesCompatible(socketTypeData, end.PortTypeData);
            }

            int socketID = socketTypeData != null ? socketTypeData.GetTypeID() : -1;
            return socketID == end.GetTypeID();
        }

        public bool TryAttach(CableAttachment end) {
            if (!CanAttach(end)) {
                return false;
            }

            _attachedEnd = end;
            ApplyPlugTrigger(end);
            UpdateSocketTrigger();
            UpdateVisualIndicator(true);
            return true;
        }

        // Pemasangan plug ditangani PlayerInteract.TryPlugHeldAttachmentIntoSocket, bukan dari sini.
        public void Interact() {
        }

        private void OnDisable() {
            if (_attachedEnd != null) {
                _attachedEnd.Detach();
            }

            _attachedEnd = null;
            RestorePlugTrigger();
            UpdateSocketTrigger();
        }

        public void Release(CableAttachment end) {
            if (_attachedEnd == end) {
                _attachedEnd = null;
                RestorePlugTrigger();
                UpdateSocketTrigger();
                UpdateVisualIndicator(false);
            }
        }

        // Socket collider menjadi trigger hanya saat ada plug yang terpasang.
        private void UpdateSocketTrigger() {
            if (socketCollider != null) {
                socketCollider.isTrigger = IsOccupied;
            }
        }

        // Saat plug terpasang, collider-nya dijadikan trigger supaya tidak mendorong Player
        // atau objek lain. Saat dilepas, status isTrigger dikembalikan seperti semula.
        private void ApplyPlugTrigger(CableAttachment end) {
            if (end == null || _plugColliders != null) {
                return;
            }

            _plugColliders = end.GetComponentsInChildren<Collider>(true);
            _plugOriginalTrigger = new bool[_plugColliders.Length];

            for (int i = 0; i < _plugColliders.Length; i++) {
                _plugOriginalTrigger[i] = _plugColliders[i].isTrigger;
                _plugColliders[i].isTrigger = true;
            }
        }

        private void RestorePlugTrigger() {
            if (_plugColliders == null) {
                return;
            }

            for (int i = 0; i < _plugColliders.Length; i++) {
                if (_plugColliders[i] != null) {
                    _plugColliders[i].isTrigger = _plugOriginalTrigger[i];
                }
            }

            _plugColliders = null;
            _plugOriginalTrigger = null;
        }

        private void UpdateVisualIndicator(bool isConnected) {
            if (indicatorLight != null) {
                indicatorLight.SetActive(isConnected);
            }

            if (isConnected && connectedMaterial != null) {
                if (indicatorRenderer != null) {
                    indicatorRenderer.material = connectedMaterial;
                }
            } else if (!isConnected && unConnectedMaterial != null) {
                if (indicatorRenderer != null) {
                    indicatorRenderer.material = unConnectedMaterial;
                }
            }
        }

        private void OnDrawGizmos() {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, _snapDistance);

            if (_snapTarget != null) {
                Gizmos.color = Color.green;
                Gizmos.DrawWireSphere(_snapTarget.position, 0.03f);
            }
        }
    }
}