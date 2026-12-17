using System;
using System.Collections.Generic;
using CablePhysics;
using StarterAssets;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerInteract : MonoBehaviour {

    public static PlayerInteract Instance { get; private set; }

    public static event EventHandler<OnGrabbedChangedEventArgs> OnGrabbedChanged;
    public static event EventHandler<OnToolEquippedChangedEventArgs> OnToolEquippedChanged;

    public class OnGrabbedChangedEventArgs : EventArgs {
        public ObjectGrabbable grabbedObject;
    }

    public class OnToolEquippedChangedEventArgs : EventArgs {
        public ToolsSO equippedTool;
        public int slotIndex;
    }

    public static void ResetStaticData() {
        OnGrabbedChanged = null;
        OnToolEquippedChanged = null;
    }

    [Header("References & Grab Points")]
    [SerializeField] private Camera playerCamera;
    [SerializeField] private StarterAssetsInputs starterAssetsInputs;
    [SerializeField] private float interactDistance = 3.5f;
    [SerializeField] private Transform objectGrabPointTransform;
    [SerializeField] private Transform toolsGrabPoint;

    [Header("Kabel Tray")]
    [Tooltip("Radius (meter) di sekitar garis pandang untuk mengenali kabel tray saat raycast " +
             "mengenai tray atau mesh kabel, bukan Point kabel.")]
    [SerializeField, Min(0.01f)] private float cableTidyAimRadius = 0.2f;

    [Header("Hotbar Tools (Slots 1 - 3)")]
    [SerializeField] private ToolsSO[] hotbarTools = new ToolsSO[3];

    [Header("Highlight Objek Dilihat")]
    [Tooltip("Tampilkan outline pada objek yang sedang dilihat (raycast dari tengah kamera Player).")]
    [SerializeField] private bool enableLookHighlight = true;
    [Tooltip("Warna outline highlight.")]
    [SerializeField] private Color highlightColor = new Color(1f, 0.88f, 0.25f, 1f);
    [Tooltip("Ketebalan outline (0 = tidak terlihat).")]
    [SerializeField, Range(0f, 10f)] private float outlineWidth = 3f;
    [Tooltip("Jika aktif, hanya objek yang bisa di-Interact / di-grab yang di-highlight.")]
    [SerializeField] private bool highlightOnlyInteractables = true;

    [Header("Debug")]
    [SerializeField] private bool enableDebugLogs = true;

    private ObjectGrabbable heldObject;
    private GameObject spawnedGrabObject;
    private ToolsSO toolsEquipped;
    private int equippedSlotIndex = -1;
    private GameObject spawnedToolInstance;

    private bool _wasConfirmPressed;
    private bool _wasInteractPressed;
    private bool _wasAlternateInteractPressed;
    private bool _wasInventory1Pressed;
    private bool _wasInventory2Pressed;
    private bool _wasInventory3Pressed;

    private GameObject highlightedTarget;
    private LookOutlineEffect highlightedOutline;
    private TimingBarGame cachedTimingBar;

    public Transform ObjectGrabPointTransform => objectGrabPointTransform;
    public Transform ToolsGrabPoint => toolsGrabPoint;

    // Jika true, AlternateInteract diprioritaskan untuk drop, bukan untuk tray.
    // Titik tengah kabel ikut dihitung.
    public bool IsHoldingSomething =>
        heldObject != null
        || spawnedGrabObject != null
        || (MidPointGrab.Instance != null && MidPointGrab.Instance.IsHolding);

    public ObjectGrabbable GetHeldObject() => heldObject;

    public ToolsSO GetToolsEquipped() => toolsEquipped;

    public int GetEquippedSlotIndex() => equippedSlotIndex;

    public Plug GetHeldPlug() {
        if (heldObject != null && heldObject.GetComponentInParent<Plug>() is Plug directPlug) {
            return directPlug;
        }

        if (spawnedGrabObject != null && spawnedGrabObject.GetComponentInChildren<Plug>() is Plug spawnedPlug) {
            return spawnedPlug;
        }

        if (objectGrabPointTransform != null && objectGrabPointTransform.GetComponentInChildren<Plug>() is Plug grabPointPlug) {
            return grabPointPlug;
        }

        return null;
    }

    /// <summary>
    /// Ujung kabel (plug Power) yang sedang dipegang, baik lewat ObjectGrabbable
    /// maupun objek hasil salinan di grab point.
    /// </summary>
    public CableAttachment GetHeldCableAttachment() {
        if (heldObject != null && heldObject.GetComponentInParent<CableAttachment>() is CableAttachment directAttachment) {
            return directAttachment;
        }

        if (spawnedGrabObject != null &&
            spawnedGrabObject.GetComponentInChildren<CableAttachment>() is CableAttachment spawnedAttachment) {
            return spawnedAttachment;
        }

        if (objectGrabPointTransform != null &&
            objectGrabPointTransform.GetComponentInChildren<CableAttachment>() is CableAttachment grabPointAttachment) {
            return grabPointAttachment;
        }

        // Kabel juga bisa sedang dipegang MouseCableGrabber (mis. saat berada di mode rak).
        CableAttachment mouseHeld = MouseCableGrabber.GetAnyHeldAttachment();
        if (mouseHeld != null) {
            return mouseHeld;
        }

        return null;
    }

    public bool IsInteractableHeldInGrabPoint(IInteractable targetInteractable = null) {
        if (heldObject == null && spawnedGrabObject == null) {
            return false;
        }

        IInteractable currentHeldInteractable = heldObject != null
            ? heldObject.GetComponentInParent<IInteractable>()
            : spawnedGrabObject.GetComponentInChildren<IInteractable>();

        if (currentHeldInteractable == null) {
            return false;
        }

        return targetInteractable == null || currentHeldInteractable == targetInteractable;
    }

    private void LogDebug(string message) {
        if (enableDebugLogs) {
            Debug.Log($"[PlayerInteract Debug] {message}", this);
        }
    }

    private void LogDebugWarning(string message) {
        if (enableDebugLogs) {
            Debug.LogWarning($"[PlayerInteract Debug] {message}", this);
        }
    }

    private void OnDrawGizmosSelected() {
        Camera cam = playerCamera != null ? playerCamera : Camera.main;
        if (cam == null) return;

        Vector3 origin = cam.transform.position;
        Vector3 dir = cam.transform.forward;

        Gizmos.color = Color.yellow;
        Gizmos.DrawRay(origin, dir * interactDistance);

        if (Physics.Raycast(origin, dir, out RaycastHit hit, interactDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide)) {
            Gizmos.color = Color.green;
            Gizmos.DrawSphere(hit.point, 0.05f);
        }
    }

    private void Awake() {
        if (Instance != null && Instance != this) {
            Debug.LogError(
                $"[PlayerInteract] Duplikat ditemukan di '{name}'. Komponen ini dihapus, GameObject-nya tidak.", this);
            Destroy(this);
            return;
        }

        Instance = this;

        if (playerCamera == null) {
            playerCamera = Camera.main;
        }

        if (starterAssetsInputs == null) {
            starterAssetsInputs = GetComponent<StarterAssetsInputs>();
            if (starterAssetsInputs == null) {
                starterAssetsInputs = FindFirstObjectByType<StarterAssetsInputs>();
            }
        }
    }

    private void OnDestroy() {
        ClearLookHighlight();

        if (Instance == this) {
            Instance = null;
        }
    }

    private void OnDisable() {
        ClearLookHighlight();
    }

    private void Update() {
        if (IsPlayerInMinigame()) {
            ClearLookHighlight();
            ResetInputFlags();
            return;
        }

        HandleInventoryInput();
        HandleActionInput();

        // Di mode rak kursor bebas: highlight hanya mengikuti objek yang
        // diarahkan mouse. Di luar minigame/rak tetap dari tengah kamera.
        if (RackServer.AnyRackActive) {
            UpdateMouseLookHighlight();
        } else {
            UpdateLookHighlight();
        }
    }

    // True selama Player berada di mode minigame (plug attach/fix cable, minigame
    // socket, atau minigame cable tie). Di luar minigame, Interact pada kabel
    // diarahkan ke CableAttachment kabel tersebut.
    private bool IsPlayerInMinigame() {
        if (MatchSystemManager.Instance != null && MatchSystemManager.Instance.IsGameOpen()) {
            return true;
        }

        if (Socket.AnyMinigameActive) {
            return true;
        }

        if (cachedTimingBar == null) {
            cachedTimingBar = FindFirstObjectByType<TimingBarGame>(FindObjectsInactive.Include);
        }

        return cachedTimingBar != null && cachedTimingBar.IsRunning;
    }

    private void HandleInventoryInput() {
        bool inv1Now = starterAssetsInputs != null && starterAssetsInputs.inventory1;
        bool inv2Now = starterAssetsInputs != null && starterAssetsInputs.inventory2;
        bool inv3Now = starterAssetsInputs != null && starterAssetsInputs.inventory3;

        if (inv1Now && !_wasInventory1Pressed) {
            ToggleHotbarSlot(0);
            starterAssetsInputs.Inventory1Input(false);
            inv1Now = false;
        }

        if (inv2Now && !_wasInventory2Pressed) {
            ToggleHotbarSlot(1);
            starterAssetsInputs.Inventory2Input(false);
            inv2Now = false;
        }

        if (inv3Now && !_wasInventory3Pressed) {
            ToggleHotbarSlot(2);
            starterAssetsInputs.Inventory3Input(false);
            inv3Now = false;
        }

        _wasInventory1Pressed = inv1Now;
        _wasInventory2Pressed = inv2Now;
        _wasInventory3Pressed = inv3Now;
    }

    private void HandleActionInput() {
        bool confirmNow = starterAssetsInputs != null && starterAssetsInputs.confirm;
        bool interactNow = starterAssetsInputs != null && starterAssetsInputs.interact;
        bool alternateNow = starterAssetsInputs != null && starterAssetsInputs.alternateInteract;

        if (confirmNow && !_wasConfirmPressed) {
            LogDebug($"Confirm ditekan! starterAssetsInputs={(starterAssetsInputs != null ? "OK" : "NULL")}");
            HandleConfirm();
            starterAssetsInputs.ConfirmInput(false);
            confirmNow = false;
        }

        if (interactNow && !_wasInteractPressed) {
            LogDebug($"Interact ditekan! starterAssetsInputs={(starterAssetsInputs != null ? "OK" : "NULL")}");
            HandleInteract();
            starterAssetsInputs.InteractInput(false);
            interactNow = false;
        }

        if (alternateNow && !_wasAlternateInteractPressed) {
            LogDebug("AlternateInteract ditekan!");
            HandleAlternateInteract();
            starterAssetsInputs.AlternateInteractInput(false);
            alternateNow = false;
        }

        _wasConfirmPressed = confirmNow;
        _wasInteractPressed = interactNow;
        _wasAlternateInteractPressed = alternateNow;
    }

    private void ResetInputFlags() {
        _wasConfirmPressed = false;
        _wasInteractPressed = false;
        _wasAlternateInteractPressed = false;
        _wasInventory1Pressed = false;
        _wasInventory2Pressed = false;
        _wasInventory3Pressed = false;

        if (starterAssetsInputs != null) {
            starterAssetsInputs.ConfirmInput(false);
            starterAssetsInputs.InteractInput(false);
            starterAssetsInputs.AlternateInteractInput(false);
            starterAssetsInputs.Inventory1Input(false);
            starterAssetsInputs.Inventory2Input(false);
            starterAssetsInputs.Inventory3Input(false);
        }
    }

    private void HandleConfirm() {
        if (!TryGetInteractRaycastHit(out RaycastHit hit)) {
            return;
        }

        if (hit.transform.GetComponentInParent<CableAttachment>() is CableAttachment attachment) {
            TryInteractWithCableAttachment(attachment);
            return;
        }

        HandleInteract();
    }

    // AlternateInteract:
    // - Sorting kabel sudah selesai: mulai minigame cable tie.
    // - Memegang titik kabel dan melihat Tie kabel itu: semua titik terpasang ke Tie.
    // - Memegang titik kabel, tidak melihat Tie: titik dilepas seperti biasa.
    // - Tangan penuh (objek lain): drop.
    // - Tangan kosong dan kursor mengenai kabel tray: Interact() pada kabel itu, mengubah state tray.
    private void HandleAlternateInteract() {

        Camera cam = playerCamera != null ? playerCamera : Camera.main;

        if (MidPointGrab.Instance != null && MidPointGrab.Instance.IsHolding) {
            if (cam != null && MidPointGrab.Instance.TrySnapAllToAimedTie(
                    cam.transform.position, cam.transform.forward, interactDistance)) {
                return;
            }

            DropHeldObject();
            return;
        }

        if (IsHoldingSomething) {
            DropHeldObject();
            return;
        }

        if (cam == null) {
            return;
        }

        bool hitSomething = TryGetInteractRaycastHit(out RaycastHit hit);

        if (hitSomething && hit.transform.GetComponentInParent<IInteractable>() is CableTidyController tidy) {
            LogDebug("AlternateInteract mengenai kabel tray -> IInteractable.Interact()");
            tidy.Interact();
            return;
        }

        // Raycast sering mengenai TrayObject atau mesh kabel, bukan Point kabel.
        // Cari kabel tray terdekat dengan garis pandang supaya AlternateInteract tetap
        // mengubah kabel yang sedang dilihat menjadi rapi (Tied).
        if (CableTidyController.TryFindClosestToRay(
                cam.transform.position, cam.transform.forward, interactDistance,
                cableTidyAimRadius, out CableTidyController aimedTidy)) {
            LogDebug($"AlternateInteract mengenai kabel tray '{aimedTidy.name}' lewat garis pandang");
            aimedTidy.Interact();
            return;
        }

        // Klik mengenai tray: rapikan semua kabel yang terdaftar.
        if (hitSomething && TrayTidyManager.Instance != null &&
            TrayTidyManager.Instance.IsTrayPart(hit.transform)) {
            LogDebug("AlternateInteract mengenai tray -> TrayTidyManager.Toggle()");
            TrayTidyManager.Instance.Toggle();
        }
    }

    private void TryInteractWithCableAttachment(CableAttachment attachment) {
        if (attachment == null) {
            LogDebugWarning("TryInteractWithCableAttachment gagal: attachment null!");
            return;
        }

        LogDebug($"TryInteractWithCableAttachment untuk '{attachment.name}'");

        Plug heldPlug = GetHeldPlug();
        if (heldPlug != null) {
            LogDebug($"Memegang Plug '{heldPlug.name}' -> cek CanAcceptPlug");
            if (!attachment.CanAcceptPlug(heldPlug)) {
                LogDebugWarning("Tipe Plug tidak cocok dengan port kabel ini!");
                return;
            }

            attachment.TryOpenPlugAttachMinigame(this);
            return;
        }

        if (heldObject != null || spawnedGrabObject != null) {
            if (heldObject != null && heldObject.GetComponentInParent<CableAttachment>() == attachment) {
                LogDebug("Attachment sudah dipegang -> DropHeldObject()");
                DropHeldObject();
                return;
            }
            LogDebug("Sedang memegang objek lain -> DropHeldObject() terlebih dahulu");
            DropHeldObject();
        }

        PhysicsCable cable = attachment.GetComponentInParent<PhysicsCable>();
        GrabCableAttachment(attachment, cable);
    }

    // Memasang ujung kabel yang sedang digenggam (lewat PlayerInteract/ObjectGrabPoint
    // maupun MouseCableGrabber) langsung ke CableSocket yang dilihat, tanpa mode drag.
    // Mengembalikan true jika input sudah ditangani (berhasil atau ditolak).
    public bool TryPlugHeldAttachmentIntoSocket(CableSocket socket) {
        CableAttachment held = GetHeldCableAttachment();
        if (held == null) {
            return false;
        }

        if (socket == null) {
            return true;
        }

        if (!socket.CanAttach(held)) {
            LogDebugWarning($"CableSocket '{socket.name}' tidak bisa menerima '{held.name}' (tipe/kerusakan/sudah terisi).");
            return true;
        }

        // Klaim socket dulu. Jika gagal, genggaman tetap utuh.
        if (!held.TryAttach(socket)) {
            LogDebugWarning($"Gagal memasang '{held.name}' ke '{socket.name}'.");
            return true;
        }

        bool wasHeldByPlayer = heldObject != null &&
            heldObject.GetComponentInParent<CableAttachment>() == held;

        // Arahkan titik kabel ke socket SEBELUM genggaman dilepas. Tanpa ini, fisika kabel
        // masih menarik titik ke posisi tangan dan terlihat seperti harus ditarik manual.
        PhysicsCable cable = held.GetComponentInParent<PhysicsCable>();
        if (cable != null) {
            cable.UpdateGrabTarget(socket.AttachPosition);
        }

        // Lepas dari kedua sistem genggam supaya tidak ada yang menarik kabel kembali ke tangan.
        MouseCableGrabber.ReleaseIfHolding(held);
        held.DropFromObjectGrabbable();

        // Pastikan posisi akhir tepat di socket, dan objek tidak jatuh oleh gravitasi.
        held.transform.SetPositionAndRotation(socket.AttachPosition, socket.AttachRotation);
        SetObjectRigidbodyOnly(held.gameObject);

        // Kunci ujung kabel ke socket secara instan (sama seperti akhir minigame),
        // supaya mesh kabel tidak masih tertarik ke posisi tangan.
        if (cable != null) {
            cable.SnapEndpointToSocket(held, socket);
        }

        LogDebug($"'{held.name}' terpasang langsung ke '{socket.name}'.");

        if (wasHeldByPlayer) {
            heldObject = null;

            OnGrabbedChanged?.Invoke(this, new OnGrabbedChangedEventArgs {
                grabbedObject = null
            });
        }

        return true;
    }

    public bool AddToolToInventory(ToolsSO tool, bool autoEquip = true) {
        if (tool == null || hotbarTools == null || hotbarTools.Length == 0) {
            return false;
        }

        for (int i = 0; i < hotbarTools.Length; i++) {
            if (hotbarTools[i] == tool) {
                if (autoEquip) {
                    SetToolsEquipped(tool, i);
                }
                return true;
            }
        }

        for (int i = 0; i < hotbarTools.Length; i++) {
            if (hotbarTools[i] == null) {
                hotbarTools[i] = tool;
                if (autoEquip) {
                    SetToolsEquipped(tool, i);
                }
                return true;
            }
        }

        int targetSlot = (equippedSlotIndex >= 0 && equippedSlotIndex < hotbarTools.Length)
            ? equippedSlotIndex
            : hotbarTools.Length - 1;

        hotbarTools[targetSlot] = tool;
        if (autoEquip) {
            SetToolsEquipped(tool, targetSlot);
        }
        return true;
    }

    // Mengaktifkan tool dari hotbar berdasarkan namanya. Dipakai minigame cable tie
    // supaya tool CableTies langsung tampil di tangan saat pengikatan dimulai.
    public bool EquipToolByName(string toolName) {
        if (string.IsNullOrEmpty(toolName)) {
            return false;
        }

        if (MatchesToolName(toolsEquipped, toolName)) {
            return true;
        }

        if (hotbarTools == null) {
            return false;
        }

        for (int i = 0; i < hotbarTools.Length; i++) {
            if (MatchesToolName(hotbarTools[i], toolName)) {
                SetToolsEquipped(hotbarTools[i], i);
                return true;
            }
        }

        return false;
    }

    private static bool MatchesToolName(ToolsSO tool, string toolName) {
        return tool != null && string.Equals(tool.ToolName, toolName, StringComparison.OrdinalIgnoreCase);
    }

    public void ToggleHotbarSlot(int slotIndex) {
        if (hotbarTools == null || slotIndex < 0 || slotIndex >= hotbarTools.Length) {
            return;
        }

        if (equippedSlotIndex == slotIndex && toolsEquipped != null) {
            ClearEquippedTool();
            return;
        }

        SetToolsEquipped(hotbarTools[slotIndex], slotIndex);
    }

    public void SetToolsEquipped(ToolsSO newTool, int slotIndex = -1) {
        ClearEquippedTool();

        toolsEquipped = newTool;
        equippedSlotIndex = newTool != null ? slotIndex : -1;

        if (toolsEquipped != null && toolsEquipped.ToolPrefab != null && toolsGrabPoint != null) {
            spawnedToolInstance = Instantiate(toolsEquipped.ToolPrefab, toolsGrabPoint);
            spawnedToolInstance.transform.localPosition = Vector3.zero;
            spawnedToolInstance.transform.localRotation = Quaternion.identity;
            SetObjectPhysicsAndColliders(spawnedToolInstance, false);
        }

        OnToolEquippedChanged?.Invoke(this, new OnToolEquippedChangedEventArgs {
            equippedTool = toolsEquipped,
            slotIndex = equippedSlotIndex
        });
    }

    public void ClearEquippedTool() {
        if (spawnedToolInstance != null) {
            Destroy(spawnedToolInstance);
            spawnedToolInstance = null;
        }

        toolsEquipped = null;
        equippedSlotIndex = -1;

        OnToolEquippedChanged?.Invoke(this, new OnToolEquippedChangedEventArgs {
            equippedTool = null,
            slotIndex = -1
        });
    }

    private void HandleInteract() {
        // Sedang memegang titik tengah kabel: Interact berarti melepas, tanpa perlu raycast.
        if (MidPointGrab.Instance != null && MidPointGrab.Instance.IsHolding) {
            MidPointGrab.Instance.Release();
            return;
        }

        if (!TryGetInteractRaycastHit(out RaycastHit hit)) {
            return;
        }

        bool inMinigame = IsPlayerInMinigame();

        // Socket dengan minigame plug (mis. Stopkontak/Power): jika Player memegang
        // ujung kabel dengan Plug yang cocok, langsung colokkan tanpa minigame.
        // CableSocket-nya bisa berada di child terpisah dari collider, jadi ambil
        // melalui Socket.TargetSocket.
        if (hit.transform.GetComponentInParent<Socket>() is Socket socketMinigame) {
            if (socketMinigame.AllowDirectPlug &&
                TryPlugHeldAttachmentIntoSocket(socketMinigame.TargetSocket)) {
                return;
            }

            if (socketMinigame.CanStartMinigame) {
                socketMinigame.Interact();
            }

            return;
        }

        if (hit.transform.GetComponentInParent<CableAttachment>() is CableAttachment attachment) {
            TryInteractWithCableAttachment(attachment);
            return;
        }

        // Di luar minigame, Interact pada kabel (bukan ujungnya) tetap mengambil
        // CableAttachment kabel itu. Titik tengah kabel tidak bisa diambil.
        if (!inMinigame && IsCableHit(hit)) {
            CableAttachment cableAttachment = PhysicsCable.ResolveAttachmentFromHit(hit);
            if (cableAttachment != null) {
                TryInteractWithCableAttachment(cableAttachment);
            }

            return;
        }

        // Memegang CableAttachment dan melihat CableSocket: pasang langsung.
        if (hit.transform.GetComponentInParent<CableSocket>() is CableSocket socket) {
            if (TryPlugHeldAttachmentIntoSocket(socket)) {
                return;
            }

            // CableSocket tidak bisa diambil ke tangan. Berhenti di sini
            // agar tidak jatuh ke cabang IInteractable di bawah.
            return;
        }

        // Titik tengah kabel hanya ditangani di mode minigame; di luar minigame
        // Interact pada kabel sudah diarahkan ke CableAttachment di atas.
        if (inMinigame && MidPointGrab.Instance != null && MidPointGrab.Instance.TryHandleInteract(hit)) {
            return;
        }

        // Kabel tray hanya dikendalikan AlternateInteract. Interact tidak boleh menyalin kabel ke tangan.
        if (hit.transform.GetComponentInParent<IInteractable>() is CableTidyController) {
            return;
        }

        if (hit.transform.GetComponentInParent<IInteractable>() is IInteractable interactable) {
            if (interactable is Tool) {
                interactable.Interact();
                return;
            }

            if (IsInteractableHeldInGrabPoint(interactable)) {
                DropHeldObject();
                return;
            }

            if (heldObject != null || spawnedGrabObject != null) {
                DropHeldObject();
            }

            // Hanya Plug yang disalin ke tangan. Objek interaktif lain tidak diduplikasi.
            GameObject prefabToSpawn = ResolveInteractablePrefab(interactable);
            interactable.Interact();
            SpawnInteractableAtGrabPoint(prefabToSpawn);
            return;
        }

        if (hit.transform.GetComponentInParent<ObjectGrabbable>() is ObjectGrabbable grabbable) {
            if (heldObject == grabbable) {
                DropHeldObject();
                return;
            }

            GrabObject(grabbable);
        }
    }

    // Hanya Plug yang boleh disalin ke tangan. Mengembalikan null untuk objek lain,
    // sehingga SpawnInteractableAtGrabPoint tidak membuat salinan.
    private GameObject ResolveInteractablePrefab(IInteractable interactable) {
        if (interactable is Plug plug) {
            return plug.GetGrabPrefab();
        }

        return null;
    }

    private void SpawnInteractableAtGrabPoint(GameObject prefabToSpawn) {
        if (prefabToSpawn == null || objectGrabPointTransform == null) {
            return;
        }

        if (spawnedGrabObject != null) {
            Destroy(spawnedGrabObject);
            spawnedGrabObject = null;
        }

        spawnedGrabObject = Instantiate(prefabToSpawn, objectGrabPointTransform);
        spawnedGrabObject.transform.localPosition = Vector3.zero;
        spawnedGrabObject.transform.localRotation = Quaternion.identity;
        SetObjectPhysicsAndColliders(spawnedGrabObject, false);

        heldObject = spawnedGrabObject.GetComponentInChildren<ObjectGrabbable>();
        OnGrabbedChanged?.Invoke(this, new OnGrabbedChangedEventArgs {
            grabbedObject = heldObject
        });
    }

    public void GrabObject(ObjectGrabbable grabbable) {
        if (grabbable == null || objectGrabPointTransform == null) {
            return;
        }

        if (heldObject != null && heldObject != grabbable) {
            DropHeldObject();
        }

        if (spawnedGrabObject != null) {
            Destroy(spawnedGrabObject);
            spawnedGrabObject = null;
        }

        SetObjectPhysicsAndColliders(grabbable.gameObject, false);
        heldObject = grabbable;
        heldObject.Grab(objectGrabPointTransform);

        OnGrabbedChanged?.Invoke(this, new OnGrabbedChangedEventArgs {
            grabbedObject = heldObject
        });
    }

    public void GrabCableAttachment(CableAttachment attachment, PhysicsCable cable = null) {
        if (attachment == null || objectGrabPointTransform == null) {
            LogDebugWarning($"GrabCableAttachment gagal: attachment={(attachment != null ? "OK" : "NULL")}, objectGrabPointTransform={(objectGrabPointTransform != null ? "OK" : "NULL")}");
            return;
        }

        LogDebug($"GrabCableAttachment dipanggil untuk '{attachment.name}' | Grabbable={(attachment.Grabbable != null ? "OK" : "NULL")} | IsAttached={attachment.IsAttached}");

        if (cable == null) {
            cable = attachment.GetComponentInParent<PhysicsCable>();
        }

        if (cable != null) {
            int pointIndex = cable.FindPointIndex(attachment.transform);

            if (pointIndex < 0) {
                pointIndex = attachment.name.Contains("End")
                    ? Mathf.Max(0, cable.PointCount - 1)
                    : 0;
            }

            attachment.BindToCable(cable, pointIndex);
        }

        if (spawnedGrabObject != null) {
            Destroy(spawnedGrabObject);
            spawnedGrabObject = null;
        }

        SetObjectPhysicsAndColliders(attachment.gameObject, false);
        attachment.GrabWithObjectGrabbable(objectGrabPointTransform);

        // Posisi/rotasi Point diatur CableAttachment: jika diatur PhysicsCable,
        // titik bergerak menuju tangan tanpa teleport agar jarak antar Point tetap.
        heldObject = attachment.Grabbable;

        // Genggaman sekarang milik ObjectGrabPoint PlayerInteract; MouseCableGrabber
        // tidak boleh ikut menarik ujung kabel keMouseGrabTarget.
        MouseCableGrabber.ReleaseIfHolding(attachment);

        LogDebug($"Setelah Grab: attachmentPos={attachment.transform.position}, grabPointPos={objectGrabPointTransform.position}, heldObject={(heldObject != null ? heldObject.name : "NULL")}");

        OnGrabbedChanged?.Invoke(this, new OnGrabbedChangedEventArgs {
            grabbedObject = heldObject
        });
    }

    public void DropHeldObject() {
        // Titik tengah kabel dilepas lebih dulu, sebelum objek lain diproses.
        if (MidPointGrab.Instance != null && MidPointGrab.Instance.IsHolding) {
            MidPointGrab.Instance.Release();
            return;
        }

        if (heldObject == null && spawnedGrabObject == null) {
            return;
        }

        if (spawnedGrabObject != null) {
            SetObjectPhysicsAndColliders(spawnedGrabObject, true);
            spawnedGrabObject.transform.SetParent(null, true);
            heldObject = null;
            spawnedGrabObject = null;

            OnGrabbedChanged?.Invoke(this, new OnGrabbedChangedEventArgs {
                grabbedObject = null
            });
            return;
        }

        GameObject droppedObject = heldObject.gameObject;

        if (heldObject.GetComponentInParent<CableAttachment>() is CableAttachment attachment) {
            attachment.DropFromObjectGrabbable();
        } else {
            heldObject.Drop();
        }

        SetObjectPhysicsAndColliders(droppedObject, true);
        heldObject = null;

        OnGrabbedChanged?.Invoke(this, new OnGrabbedChangedEventArgs {
            grabbedObject = null
        });
    }

    // Hanya membekukan Rigidbody tanpa mematikan collider, supaya objek tetap bisa kena raycast.
    private void SetObjectRigidbodyOnly(GameObject target) {
        if (target == null) {
            return;
        }

        Rigidbody[] rigidbodies = target.GetComponentsInChildren<Rigidbody>(true);
        foreach (Rigidbody rb in rigidbodies) {
            if (rb != null) {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.isKinematic = true;
                rb.useGravity = false;
            }
        }
    }

    private void SetObjectPhysicsAndColliders(GameObject target, bool activeInWorld) {
        if (target == null) {
            return;
        }

        Collider[] colliders = target.GetComponentsInChildren<Collider>(true);
        foreach (Collider col in colliders) {
            if (col != null) {
                col.enabled = activeInWorld;
            }
        }

        Rigidbody[] rigidbodies = target.GetComponentsInChildren<Rigidbody>(true);
        foreach (Rigidbody rb in rigidbodies) {
            if (rb != null) {
                if (!activeInWorld && !rb.isKinematic) {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = !activeInWorld;
                rb.useGravity = activeInWorld;
            }
        }
    }

    // ------------------------------------------------------------
    // Highlight objek yang sedang dilihat
    // ------------------------------------------------------------

    // Highlight dari tengah kamera Player (dipakai saat bermain biasa).
    private void UpdateLookHighlight() {
        if (!enableLookHighlight) {
            ClearLookHighlight();
            return;
        }

        Camera cam = playerCamera != null ? playerCamera : Camera.main;
        if (cam == null) {
            ClearLookHighlight();
            return;
        }

        UpdateHighlightFromRay(new Ray(cam.transform.position, cam.transform.forward));
    }

    // Highlight dari posisi kursor mouse (dipakai di mode rak saat kursor bebas).
    // Mati secara default; hanya menyala saat mouse mengenai objek yang bisa di-highlight.
    private void UpdateMouseLookHighlight() {
        if (!enableLookHighlight) {
            ClearLookHighlight();
            return;
        }

        Camera cam = ResolvePointerCamera();
        if (cam == null || Mouse.current == null) {
            ClearLookHighlight();
            return;
        }

        UpdateHighlightFromRay(cam.ScreenPointToRay(Mouse.current.position.ReadValue()));
    }

    // Kamera yang sedang dipakai untuk render. playerCamera adalah MainCamera
    // dengan CinemachineBrain, jadi transform-nya ikut kamera aktif (termasuk kamera rak).
    private Camera ResolvePointerCamera() {
        return playerCamera != null ? playerCamera : Camera.main;
    }

    private void UpdateHighlightFromRay(Ray ray) {
        if (!Physics.Raycast(ray, out RaycastHit hit, interactDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide)) {
            ClearLookHighlight();
            return;
        }

        GameObject target = ResolveHighlightTarget(hit);
        if (target == highlightedTarget) {
            return;
        }

        ClearLookHighlight();
        if (target == null) {
            return;
        }

        highlightedTarget = target;
        ApplyLookHighlight(target);
    }

    private GameObject ResolveHighlightTarget(RaycastHit hit) {
        Transform t = hit.transform;
        if (t == null) {
            return null;
        }

        // Kelompokkan highlight per objek interaksi supaya seluruh mesh objek
        // (mis. Stopkontak beserta collider & socket-nya) ikut tersorot.
        if (t.GetComponentInParent<Socket>() is Socket socket) {
            return socket.gameObject;
        }

        if (t.GetComponentInParent<CableAttachment>() is CableAttachment attachment) {
            return attachment.gameObject;
        }

        // Di luar minigame, melihat kabel (bukan ujungnya) menyorot CableAttachment
        // yang akan diambil saat Interact.
        if (!IsPlayerInMinigame() && IsCableHit(hit)) {
            CableAttachment cableAttachment = PhysicsCable.ResolveAttachmentFromHit(hit);
            return cableAttachment != null ? cableAttachment.gameObject : null;
        }

        if (t.GetComponentInParent<CableSocket>() is CableSocket cableSocket) {
            return cableSocket.gameObject;
        }

        if (t.GetComponentInParent<IInteractable>() is IInteractable interactable &&
            interactable is Component interactableComponent) {
            return interactableComponent.gameObject;
        }

        if (t.GetComponentInParent<ObjectGrabbable>() is ObjectGrabbable grabbable) {
            return grabbable.gameObject;
        }

        if (!highlightOnlyInteractables) {
            return hit.collider != null ? hit.collider.gameObject : t.gameObject;
        }

        return null;
    }

    private void ApplyLookHighlight(GameObject target) {
        if (outlineWidth <= 0f) {
            return;
        }

        highlightedOutline = LookOutlineEffect.Show(target, highlightColor, outlineWidth);
    }

    private void ClearLookHighlight() {
        if (highlightedOutline != null) {
            highlightedOutline.Hide();
            highlightedOutline = null;
        }

        highlightedTarget = null;
    }

    private static bool IsCableHit(RaycastHit hit) {
        Transform t = hit.transform;
        if (t == null) {
            return false;
        }

        if (t.GetComponentInParent<PhysicsCable>() != null) {
            return true;
        }

        if (t.GetComponentInParent<CableTidyController>() != null) {
            return true;
        }

        return hit.collider != null && hit.collider.GetComponentInParent<PhysicsCable>() != null;
    }

    private bool TryGetInteractRaycastHit(out RaycastHit hit) {
        hit = default;

        Camera cam = playerCamera != null ? playerCamera : Camera.main;
        if (cam == null) {
            LogDebugWarning("TryGetInteractRaycastHit gagal: playerCamera dan Camera.main null!");
            return false;
        }

        Vector3 origin = cam.transform.position;
        Vector3 direction = cam.transform.forward;

        bool isHit = Physics.Raycast(origin, direction, out hit, interactDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        if (isHit) {
            CableAttachment foundAttachment = hit.transform.GetComponentInParent<CableAttachment>();
            IInteractable foundInteractable = hit.transform.GetComponentInParent<IInteractable>();
            ObjectGrabbable foundGrabbable = hit.transform.GetComponentInParent<ObjectGrabbable>();
            LogDebug($"Raycast HIT '{hit.transform.name}' (jarak: {hit.distance:F2}m, trigger: {hit.collider.isTrigger}) | CableAttachment={(foundAttachment != null ? foundAttachment.name : "null")} | IInteractable={(foundInteractable != null ? foundInteractable.GetType().Name : "null")} | ObjectGrabbable={(foundGrabbable != null ? foundGrabbable.name : "null")}");
        } else {
            LogDebugWarning($"Raycast MISS dari '{cam.name}' arah {direction} (maxDist: {interactDistance}m)");
        }

        return isHit;
    }
}