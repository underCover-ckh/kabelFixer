using CablePhysics;
using StarterAssets;
using Unity.Cinemachine;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Minigame memasang plug kabel Power ke socket.
///
/// Alur:
/// 1. Player memegang ujung kabel (CableAttachment) lalu klik socket.
/// 2. Kamera berpindah ke socketCamera dan plug muncul di depan socket.
/// 3. Plug bergerak naik-turun. Klik kiri di mana saja untuk meluncurkannya ke kiri.
/// 4. Jika plug melewati socket saat posisi vertikalnya pas, plug masuk dan minigame selesai.
/// 5. Jika tidak, plug kembali ke titik awal dan mengulang gerakan naik-turun.
/// </summary>
public class Socket : MonoBehaviour, IInteractable {
    private enum MinigamePhase {
        Idle,
        Bobbing,
        Sliding,
        Returning,
        Completing
    }

    [Header("Kamera")]
    [Tooltip("Cinemachine camera yang mengikuti Player. Dimatikan selama minigame. Kosongkan untuk dicari otomatis.")]
    [SerializeField] private CinemachineCamera cameraFollowPlayer;
    [Tooltip("Cinemachine camera yang menghadap socket. Dinyalakan selama minigame. Kosongkan untuk mencari kamera bernama 'socketCamera' atau dibuat otomatis.")]
    [SerializeField] private CinemachineCamera socketCamera;
    [Tooltip("Jika socketCamera kosong, buat kamera Cinemachine sementara di depan socket.")]
    [SerializeField] private bool createSocketCameraIfMissing = true;
    [Tooltip("Jarak kamera sementara dari socket. Perbesar jika plug tampak terlalu besar / keluar layar.")]
    [SerializeField, Min(0.05f)] private float autoCameraDistance = 1f;
    [Tooltip("Kamera sementara sedikit di atas socket agar plug terlihat.")]
    [SerializeField] private float autoCameraHeight = 0.08f;

    [Header("Target Socket")]
    [Tooltip("Kosongkan untuk mencari CableSocket otomatis pada GameObject ini / parent-nya.")]
    [SerializeField] private CableSocket targetSocket;
    [Tooltip("Opsional. Jika diisi, minigame hanya jalan untuk kabel dengan tipe port ini (mis. AC/Power).")]
    [SerializeField] private PortTypeSO requiredCablePortType;

    [Header("Visual Plug")]
    [Tooltip("Opsional. Prefab khusus untuk tampilan plug di minigame. Jika kosong, memakai PlugPrefab dari PortTypeSO, lalu salinan ujung kabel.")]
    [SerializeField] private GameObject plugPreviewPrefab;
    [SerializeField] private Vector3 previewEulerOffset = Vector3.zero;
    [SerializeField, Min(0.01f)] private float previewScale = 1f;

    [Header("Posisi Awal & Gerak Naik-Turun")]
    [Tooltip("Jarak plug di depan socket. Positif = mendekati kamera socket.")]
    [SerializeField] private float frontOffset = 0.12f;
    [Tooltip("Jarak plug di kanan socket. Plug akan meluncur ke kiri dari posisi ini.")]
    [SerializeField] private float rightOffset = 0.3f;
    [SerializeField, Min(0f)] private float bobAmplitude = 0.12f;
    [SerializeField, Min(0f)] private float bobSpeed = 2.2f;

    [Header("Peluncuran & Deteksi Masuk")]
    [Tooltip("Batas maksimum selisih vertikal agar plug dianggap masuk socket.")]
    [SerializeField, Min(0.001f)] private float verticalTolerance = 0.1f;
    [Tooltip("Porsi amplitudo bob yang dianggap pas (0-1). Semakin kecil, semakin presisi plug harus sejajar.")]
    [SerializeField, Range(0.05f, 1f)] private float hitWindowRatio = 0.35f;
    [SerializeField, Min(0.01f)] private float slideSpeed = 1.6f;
    [Tooltip("Seberapa jauh plug terus meluncur ke kiri sebelum dianggap meleset.")]
    [SerializeField, Min(0.01f)] private float slideMissDistance = 0.3f;
    [Tooltip("Batas waktu plug meluncur sebelum dianggap meleset dan kembali (detik).")]
    [SerializeField, Min(0.1f)] private float slideTimeout = 2f;
    [Tooltip("Radius horizontal di sekitar socket yang dianggap sebagai titik masuk.")]
    [SerializeField, Min(0.001f)] private float socketHitRadius = 0.06f;
    [Tooltip("Jeda sebelum plug yang meleset kembali ke posisi awal.")]
    [SerializeField, Min(0f)] private float resetDuration = 0.35f;
    [Tooltip("Jeda singkat saat plug berhasil masuk sebelum minigame ditutup.")]
    [SerializeField, Min(0f)] private float successDelay = 0.18f;

    [Header("Player")]
    [SerializeField] private StarterAssetsInputs playerInput;
    [SerializeField] private FirstPersonController playerController;
    [SerializeField] private bool hideHeldPlugDuringMinigame = true;

    [Header("Colok Langsung")]
    [Tooltip("Jika aktif, Player yang memegang ujung kabel dengan Plug cocok langsung mencolokkan kabel ke socket ini tanpa minigame.")]
    [SerializeField] private bool allowDirectPlug = true;

    [Header("Debug")]
    [SerializeField] private bool enableDebugLogs = true;

    private MinigamePhase phase = MinigamePhase.Idle;

    // Jumlah Socket yang sedang menjalankan minigame. Dipakai PlayerInteract untuk
    // membedakan mode minigame dan mode biasa tanpa pencarian objek tiap frame.
    private static int activeMinigameCount;
    private bool minigameCounted;

    public static bool AnyMinigameActive => activeMinigameCount > 0;

    private CableAttachment heldCable;
    private CableSocket resolvedSocket;
    private PlayerInteract playerInteract;
    private GameObject plugPreview;

    // Ujung kabel asli yang dipakai sebagai plug minigame (bukan salinan visual).
    // Titik ini ditahan lewat PhysicsCable supaya kabel tetap tersambung ke Points.
    private PhysicsCable heldPhysicsCable;
    private int heldPointIndex = -1;
    private bool usesCableEnd;
    private Vector3 plugPosition;

    private Renderer[] hiddenHeldRenderers;
    private bool[] hiddenHeldRendererStates;

    private MouseCableGrabber[] disabledMouseGrabbers;
    private bool[] disabledMouseGrabberStates;

    private bool playerInteractWasEnabled;
    private bool playerControllerWasEnabled;
    private bool playerInputWasCursorLocked;
    private bool socketCameraWasEnabled;
    private bool socketCameraWasActive;
    private bool followCameraWasEnabled;
    private bool ownsSocketCamera;
    private int socketCameraOriginalPriority;

    private GameObject runtimeSocketCameraObject;

    private Vector3 socketAttachPosition;
    private Vector3 motionUp;
    private Vector3 motionRight;
    private Vector3 bobCenter;

    private float bobTime;
    private float phaseTimer;
    private float effectiveSlideTimeout;
    private Vector3 slidePosition;
    private Vector3 returnStartPosition;
    private bool ignoreClickUntilRelease;
    private bool previewUsesPlugVisual;

    public bool IsMinigameActive => phase != MinigamePhase.Idle;

    /// <summary>True jika Plug yang sedang dipegang boleh langsung dicolokkan ke socket ini.</summary>
    public bool AllowDirectPlug => allowDirectPlug;

    /// <summary>CableSocket target (bisa berada di child terpisah dari collider socket).</summary>
    public CableSocket TargetSocket => ResolveSocket();

    /// <summary>True jika player sedang memegang kabel yang cocok dan socket belum terisi.</summary>
    public bool CanStartMinigame {
        get {
            if (!isActiveAndEnabled || IsMinigameActive) {
                return false;
            }

            CableAttachment cable = ResolveHeldCable();
            CableSocket socket = ResolveSocket();

            if (cable == null || socket == null || cable.IsAttached) {
                return false;
            }

            if (requiredCablePortType != null && cable.PortTypeData != requiredCablePortType) {
                return false;
            }

            return socket.CanAttach(cable);
        }
    }

    public void Interact() {
        if (IsMinigameActive) {
            return;
        }

        // Jika Player memegang ujung kabel, utamakan colok langsung saat fitur ini aktif.
        // Minigame hanya menjadi cadangan (mis. Allow Direct Plug dimatikan).
        if (allowDirectPlug && TryDirectPlugHeldCable()) {
            return;
        }

        TryStartMinigame();
    }

    private bool TryDirectPlugHeldCable() {
        PlayerInteract player = PlayerInteract.Instance != null
            ? PlayerInteract.Instance
            : FindFirstObjectByType<PlayerInteract>();

        CableSocket socket = ResolveSocket();

        if (player == null || socket == null) {
            return false;
        }

        return player.TryPlugHeldAttachmentIntoSocket(socket);
    }

    public bool TryStartMinigame() {
        if (!isActiveAndEnabled || IsMinigameActive) {
            return false;
        }

        PlayerInteract player = PlayerInteract.Instance != null
            ? PlayerInteract.Instance
            : FindFirstObjectByType<PlayerInteract>();

        CableAttachment cable = ResolveHeldCable(player);
        CableSocket socket = ResolveSocket();

        if (player == null) {
            LogWarning("PlayerInteract tidak ditemukan di scene.");
            return false;
        }

        if (cable == null) {
            Log("Player belum memegang ujung kabel Power.");
            return false;
        }

        if (cable.IsAttached) {
            LogWarning($"'{cable.name}' masih terpasang di socket lain.");
            return false;
        }

        if (socket == null) {
            LogWarning("CableSocket target tidak ditemukan. Assign Target Socket pada komponen Socket.");
            return false;
        }

        if (requiredCablePortType != null && cable.PortTypeData != requiredCablePortType) {
            Log($"Tipe port kabel ({cable.PortTypeData?.TypeName ?? "null"}) bukan tipe yang diminta.");
            return false;
        }

        if (!socket.CanAttach(cable)) {
            LogWarning($"Socket '{socket.name}' tidak bisa menerima '{cable.name}' (tipe/kerusakan/sudah terisi).");
            return false;
        }

        playerInteract = player;
        heldCable = cable;
        resolvedSocket = socket;

        // Pakai ujung kabel asli sebagai plug minigame. Titiknya ditahan lewat
        // PhysicsCable, jadi mesh kabel selalu ikut dan tetap tersambung ke Points.
        heldPhysicsCable = cable.GetComponentInParent<PhysicsCable>();
        heldPointIndex = heldPhysicsCable != null
            ? heldPhysicsCable.FindPointIndex(cable.transform)
            : -1;
        usesCableEnd = heldPhysicsCable != null && heldPointIndex >= 0;

        if (usesCableEnd) {
            cable.BindToCable(heldPhysicsCable, heldPointIndex);
            previewUsesPlugVisual = cable.PlugVisualContainer != null;
            plugPreview = null;
        } else if (!CreatePlugPreview()) {
            ClearState();
            return false;
        }

        EnterMinigame();
        return true;
    }

    private void Update() {
        if (phase == MinigamePhase.Idle) {
            return;
        }

        if (CancelPressedThisFrame()) {
            CancelMinigame();
            return;
        }

        switch (phase) {
            case MinigamePhase.Bobbing:
                UpdateBobbing();
                break;
            case MinigamePhase.Sliding:
                UpdateSliding();
                break;
            case MinigamePhase.Returning:
                UpdateReturning();
                break;
            case MinigamePhase.Completing:
                UpdateCompleting();
                break;
        }
    }

    // ------------------------------------------------------------------
    // Memulai / mengakhiri minigame
    // ------------------------------------------------------------------

    private void EnterMinigame() {
        ResolvePlayerReferences();

        playerInteractWasEnabled = playerInteract != null && playerInteract.enabled;
        if (playerInteract != null) {
            playerInteract.enabled = false;
        }

        if (playerController != null) {
            playerControllerWasEnabled = playerController.enabled;
            playerController.enabled = false;
        }

        if (playerInput != null) {
            playerInputWasCursorLocked = playerInput.cursorLocked;
            playerInput.SetCursorLocked(false);
            ClearPlayerClickInput();
        }

        ResolveCameraReferences();

        socketCameraWasEnabled = socketCamera != null && socketCamera.enabled;

        if (socketCamera != null) {
            socketCameraWasActive = socketCamera.gameObject.activeSelf;

            if (!socketCameraWasActive) {
                socketCamera.gameObject.SetActive(true);
            }

            socketCameraOriginalPriority = socketCamera.Priority;
            socketCamera.Priority = Mathf.Max(socketCamera.Priority, 100);
            socketCamera.enabled = true;
        }

        followCameraWasEnabled = cameraFollowPlayer != null && cameraFollowPlayer.enabled;
        if (cameraFollowPlayer != null && cameraFollowPlayer != socketCamera) {
            cameraFollowPlayer.enabled = false;
        }

        ComputeSocketBasis();

        if (usesCableEnd) {
            // Kabel asli dipakai sebagai plug, jadi jangan disembunyikan.
            // Lepas referensi genggaman supaya rotasi plug bisa diatur di sini.
            heldCable.ClearGrabPointReference();
        } else {
            HideHeldPlug();
        }

        DisableConflictingInput();

        bobTime = 0f;
        phaseTimer = 0f;
        ignoreClickUntilRelease = true;
        phase = MinigamePhase.Bobbing;
        SetMinigameCounted(true);
        UpdatePreviewPosition();

        Log($"Minigame socket '{resolvedSocket.name}' dimulai.");
    }

    private void SetMinigameCounted(bool active) {
        if (minigameCounted == active) {
            return;
        }

        minigameCounted = active;
        activeMinigameCount = Mathf.Max(0, activeMinigameCount + (active ? 1 : -1));
    }

    private void OnDisable() {
        SetMinigameCounted(false);
    }

    private void FinishSuccessfully() {
        CableAttachment cable = heldCable;
        CableSocket socket = resolvedSocket;
        PlayerInteract player = playerInteract;
        PhysicsCable physics = heldPhysicsCable;

        DestroyPlugPreview();
        RestoreHeldPlug();

        bool attached = false;

        if (player != null && cable != null && socket != null) {
            player.TryPlugHeldAttachmentIntoSocket(socket);
            attached = cable.Socket == socket;
        }

        // Jika jalur PlayerInteract tidak memasangnya (mis. heldObject sudah lepas),
        // pasang langsung supaya kabel tidak kembali menggantung di tangan.
        if (!attached && cable != null && socket != null) {
            attached = cable.TryAttach(socket);
        }

        if (attached && cable != null && socket != null) {
            // Kunci ujung kabel ke socket tepat di frame ini: posisi partikel,
            // interpolasi, dan status genggam disamakan agar mesh kabel langsung
            // tersambung ke socket (tidak putus dari Points walau 1 frame).
            if (physics == null) {
                physics = cable.GetComponentInParent<PhysicsCable>();
            }

            if (physics != null) {
                physics.SnapEndpointToSocket(cable, socket);
            }

            cable.transform.SetPositionAndRotation(socket.AttachPosition, socket.AttachRotation);
            Log($"Minigame selesai. '{cable.name}' masuk ke '{socket.name}'.");
        } else {
            LogWarning($"Minigame selesai, tetapi gagal memasang ujung kabel ke '{socket?.name ?? "socket"}'. " +
                       "Pastikan tipe port socket cocok.");
        }

        RestorePlayerControl();
        ClearState();
        Log("Minigame selesai.");
    }

    private void CancelMinigame() {
        DestroyPlugPreview();
        RestoreHeldPlug();

        // Lepas tahanan minigame lebih dulu, lalu kembalikan genggaman Player.
        if (usesCableEnd && heldPhysicsCable != null && heldCable != null) {
            heldPhysicsCable.ReleasePoint(heldCable.transform);
        }

        // Pastikan ujung kabel tetap tergenggam walau ada script lain yang sempat
        // melepasnya saat input dikunci (mis. MouseCableGrabber).
        if (playerInteract != null && heldCable != null) {
            playerInteract.GrabCableAttachment(heldCable);
        }

        RestorePlayerControl();
        ClearState();
        Log("Minigame socket dibatalkan.");
    }

    private void ClearState() {
        SetMinigameCounted(false);
        phase = MinigamePhase.Idle;
        heldCable = null;
        resolvedSocket = null;
        playerInteract = null;
        heldPhysicsCable = null;
        heldPointIndex = -1;
        usesCableEnd = false;
        plugPosition = default;
        phaseTimer = 0f;
    }

    private void RestorePlayerControl() {
        if (ownsSocketCamera) {
            if (runtimeSocketCameraObject != null) {
                Destroy(runtimeSocketCameraObject);
            }

            runtimeSocketCameraObject = null;
            socketCamera = null;
            ownsSocketCamera = false;
        } else if (socketCamera != null) {
            socketCamera.enabled = socketCameraWasEnabled;
            socketCamera.Priority = socketCameraOriginalPriority;

            if (!socketCameraWasActive) {
                socketCamera.gameObject.SetActive(false);
            }
        }

        if (cameraFollowPlayer != null) {
            cameraFollowPlayer.enabled = followCameraWasEnabled;
        }

        if (playerController != null) {
            playerController.enabled = playerControllerWasEnabled;
        }

        if (playerInput != null) {
            playerInput.SetCursorLocked(playerInputWasCursorLocked);
            ClearPlayerClickInput();
        }

        RestoreConflictingInput();

        if (playerInteract != null) {
            playerInteract.enabled = playerInteractWasEnabled;
        }
    }

    // MouseCableGrabber juga bereaksi pada klik kiri. Matikan selama minigame
    // supaya klik untuk meluncurkan plug tidak mengambil kabel.
    private void DisableConflictingInput() {
        disabledMouseGrabbers = FindObjectsByType<MouseCableGrabber>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        disabledMouseGrabberStates = new bool[disabledMouseGrabbers.Length];

        for (int i = 0; i < disabledMouseGrabbers.Length; i++) {
            MouseCableGrabber grabber = disabledMouseGrabbers[i];
            if (grabber == null) {
                continue;
            }

            disabledMouseGrabberStates[i] = grabber.enabled;
            grabber.enabled = false;
        }
    }

    private void RestoreConflictingInput() {
        if (disabledMouseGrabbers == null) {
            return;
        }

        for (int i = 0; i < disabledMouseGrabbers.Length; i++) {
            if (disabledMouseGrabbers[i] != null) {
                disabledMouseGrabbers[i].enabled = disabledMouseGrabberStates[i];
            }
        }

        disabledMouseGrabbers = null;
        disabledMouseGrabberStates = null;
    }

    private void ClearPlayerClickInput() {
        if (playerInput == null) {
            return;
        }

        playerInput.InteractInput(false);
        playerInput.AlternateInteractInput(false);
        playerInput.ConfirmInput(false);
    }

    // ------------------------------------------------------------------
    // Animasi plug
    // ------------------------------------------------------------------

    private void ComputeSocketBasis() {
        socketAttachPosition = resolvedSocket.AttachPosition;

        // Gerak minigame memakai sumbu kamera socket supaya selalu terbaca di layar:
        // naik-turun = atas-bawah layar, meluncur = ke kiri layar.
        if (socketCamera != null) {
            Transform cameraTransform = socketCamera.transform;
            motionRight = cameraTransform.right;
            motionUp = cameraTransform.up;
            bobCenter = socketAttachPosition
                + motionRight * rightOffset
                - cameraTransform.forward * frontOffset;
        } else {
            Quaternion rotation = resolvedSocket.AttachRotation;
            motionRight = rotation * Vector3.right;
            motionUp = rotation * Vector3.up;
            bobCenter = socketAttachPosition
                + motionRight * rightOffset
                + (rotation * Vector3.forward) * frontOffset;
        }
    }

    // True jika minigame punya plug yang bisa divisualkan: ujung kabel asli
    // (diatur lewat PhysicsCable) atau salinan visual untuk kabel non-fisik.
    private bool HasPlug => plugPreview != null || (usesCableEnd && heldCable != null);

    // Semua gerak minigame lewat sini agar plug asli dan salinan preview
    // memperoleh posisi/rotasi yang sama.
    private void ApplyPlugTransform(Vector3 position, Quaternion rotation) {
        plugPosition = position;

        if (usesCableEnd && heldCable != null) {
            if (heldPhysicsCable != null) {
                // Titik kabel ditahan di posisi ini, sehingga seluruh mesh kabel
                // ikut bergerak dan tetap tersambung ke Points.
                heldPhysicsCable.HoldPointAt(heldCable.transform, position);
            }

            heldCable.transform.SetPositionAndRotation(position, rotation);
            return;
        }

        if (plugPreview != null) {
            plugPreview.transform.SetPositionAndRotation(position, rotation);
        }
    }

    private void UpdateBobbing() {
        bobTime += Time.deltaTime;
        UpdatePreviewPosition();

        if (ignoreClickUntilRelease) {
            if (!IsLeftClickHeld()) {
                ignoreClickUntilRelease = false;
            }
            return;
        }

        if (WasLeftClickPressedThisFrame()) {
            BeginSlide();
        }
    }

    private void UpdatePreviewPosition() {
        if (!HasPlug) {
            return;
        }

        Vector3 position = bobCenter
            + motionUp * (Mathf.Sin(bobTime * bobSpeed) * bobAmplitude);

        ApplyPlugTransform(position, GetPreviewRotation());
    }

    private void BeginSlide() {
        if (!HasPlug) {
            return;
        }

        phase = MinigamePhase.Sliding;
        slidePosition = plugPosition;
        phaseTimer = 0f;

        // Beri waktu minimal agar plug pasti sempat melewati socket,
        // berapa pun Slide Speed yang diset di Inspector.
        float travelTime = (Mathf.Abs(rightOffset) + slideMissDistance) / Mathf.Max(0.01f, slideSpeed);
        effectiveSlideTimeout = Mathf.Max(slideTimeout, travelTime + 0.5f);
    }

    private void UpdateSliding() {
        if (!HasPlug) {
            return;
        }

        phaseTimer += Time.deltaTime;

        Vector3 previousPosition = slidePosition;
        slidePosition -= motionRight * (slideSpeed * Time.deltaTime);
        ApplyPlugTransform(slidePosition, GetPreviewRotation());

        float previousHorizontal = Vector3.Dot(previousPosition - socketAttachPosition, motionRight);
        float currentHorizontal = Vector3.Dot(slidePosition - socketAttachPosition, motionRight);
        float verticalDistance = Mathf.Abs(Vector3.Dot(slidePosition - socketAttachPosition, motionUp));

        bool crossedSocket = previousHorizontal > 0f && currentHorizontal <= 0f;
        bool insideHitRadius = Mathf.Abs(currentHorizontal) <= socketHitRadius;
        float hitWindow = Mathf.Clamp(hitWindowRatio, 0.05f, 1f);
        float allowedVertical = Mathf.Min(verticalTolerance, bobAmplitude * hitWindow);

        if ((crossedSocket || insideHitRadius) && verticalDistance <= allowedVertical) {
            BeginSuccess();
            return;
        }

        if (crossedSocket) {
            Log($"Plug melintas socket tetapi meleset vertikal ({verticalDistance:F3} m > {allowedVertical:F3} m).");
        }

        if (currentHorizontal <= -slideMissDistance || phaseTimer >= effectiveSlideTimeout) {
            BeginReturning();
        }
    }

    private void BeginSuccess() {
        phase = MinigamePhase.Completing;
        phaseTimer = 0f;

        if (HasPlug) {
            ApplyPlugTransform(socketAttachPosition, GetPreviewRotation());
        }

        Log("Plug masuk socket!");
    }

    private void UpdateCompleting() {
        phaseTimer += Time.deltaTime;

        if (phaseTimer >= successDelay) {
            FinishSuccessfully();
        }
    }

    private void BeginReturning() {
        phase = MinigamePhase.Returning;
        phaseTimer = 0f;

        if (HasPlug) {
            returnStartPosition = plugPosition;
        }

        Log("Plug meleset. Kembali ke posisi awal.");
    }

    private void UpdateReturning() {
        phaseTimer += Time.deltaTime;

        float progress = resetDuration <= 0f
            ? 1f
            : Mathf.Clamp01(phaseTimer / resetDuration);

        if (HasPlug) {
            ApplyPlugTransform(Vector3.Lerp(returnStartPosition, bobCenter, progress), GetPreviewRotation());
        }

        if (progress >= 1f) {
            phase = MinigamePhase.Bobbing;
            bobTime = 0f;
            ignoreClickUntilRelease = false;
            UpdatePreviewPosition();
        }
    }

    private Quaternion GetPreviewRotation() {
        if (!previewUsesPlugVisual) {
            return resolvedSocket.AttachRotation * Quaternion.Euler(previewEulerOffset);
        }

        // Sama seperti CableAttachment saat terpasang: container visual plug
        // memakai attach rotation + offset + flip 180 derajat.
        return resolvedSocket.AttachRotation
            * Quaternion.Euler(resolvedSocket.PlugRotationOffset)
            * Quaternion.Euler(0f, 180f, 0f)
            * Quaternion.Euler(previewEulerOffset);
    }

    // ------------------------------------------------------------------
    // Preview plug
    // ------------------------------------------------------------------

    private bool CreatePlugPreview() {
        GameObject prefab = plugPreviewPrefab;

        if (prefab == null && heldCable.PortTypeData != null) {
            prefab = heldCable.PortTypeData.PlugPrefab;
        }

        if (prefab != null) {
            plugPreview = Instantiate(prefab);
            previewUsesPlugVisual = true;
            DisablePreviewBehaviours(plugPreview);
        } else {
            Transform source = heldCable.PlugVisualContainer;

            if (source == null || source.GetComponentsInChildren<Renderer>(true).Length == 0) {
                source = heldCable.transform;
            }

            previewUsesPlugVisual = source != heldCable.transform;
            plugPreview = CreateVisualOnlyPreview(source);
        }

        if (plugPreview == null) {
            LogWarning($"Tidak ada visual plug yang bisa dipakai dari '{heldCable.name}'.");
            return false;
        }

        plugPreview.name = "SocketPlugPreview";
        plugPreview.transform.localScale *= previewScale;
        return true;
    }

    // Menyalin hanya mesh/visual ke GameObject baru (tanpa script/fisika)
    // supaya preview tidak memicu logika kabel asli.
    private static GameObject CreateVisualOnlyPreview(Transform source) {
        if (source == null) {
            return null;
        }

        Renderer[] renderers = source.GetComponentsInChildren<Renderer>(true);
        GameObject root = new GameObject("SocketPlugPreviewSource");
        Matrix4x4 sourceToLocal = source.worldToLocalMatrix;

        // Bawa skala dunia sumber ke root. Tanpa ini, bagian yang direnderer-nya
        // menempel langsung di objek sumber (mis. ujung kabel skala 0.2) akan
        // tampil sebesar skala 1 alias jauh lebih besar.
        root.transform.localScale = source.lossyScale;

        int copiedCount = 0;

        foreach (Renderer renderer in renderers) {
            if (renderer == null || !renderer.enabled) {
                continue;
            }

            Mesh mesh = null;

            if (renderer is SkinnedMeshRenderer skinned) {
                mesh = skinned.sharedMesh;
            } else if (renderer.TryGetComponent(out MeshFilter filter)) {
                mesh = filter.sharedMesh;
            }

            if (mesh == null) {
                continue;
            }

            Matrix4x4 relative = sourceToLocal * renderer.transform.localToWorldMatrix;

            GameObject part = new GameObject(renderer.gameObject.name);
            part.transform.SetParent(root.transform, false);

            if (relative.ValidTRS()) {
                part.transform.localPosition = relative.GetColumn(3);
                part.transform.localRotation = relative.rotation;
                part.transform.localScale = relative.lossyScale;
            }

            MeshFilter partFilter = part.AddComponent<MeshFilter>();
            partFilter.sharedMesh = mesh;

            MeshRenderer partRenderer = part.AddComponent<MeshRenderer>();
            partRenderer.sharedMaterials = renderer.sharedMaterials;
            partRenderer.shadowCastingMode = renderer.shadowCastingMode;
            partRenderer.receiveShadows = renderer.receiveShadows;

            copiedCount++;
        }

        if (copiedCount == 0) {
            Destroy(root);
            return null;
        }

        return root;
    }

    private static void DisablePreviewBehaviours(GameObject preview) {
        if (preview == null) {
            return;
        }

        foreach (MonoBehaviour behaviour in preview.GetComponentsInChildren<MonoBehaviour>(true)) {
            if (behaviour != null) {
                behaviour.enabled = false;
            }
        }

        foreach (Collider collider in preview.GetComponentsInChildren<Collider>(true)) {
            if (collider != null) {
                collider.enabled = false;
            }
        }

        foreach (Rigidbody body in preview.GetComponentsInChildren<Rigidbody>(true)) {
            if (body != null) {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.useGravity = false;
                body.isKinematic = true;
            }
        }
    }

    private void DestroyPlugPreview() {
        if (plugPreview != null) {
            plugPreview.SetActive(false);
            Destroy(plugPreview);
            plugPreview = null;
        }
    }

    private void HideHeldPlug() {
        if (!hideHeldPlugDuringMinigame || heldCable == null) {
            return;
        }

        hiddenHeldRenderers = heldCable.GetComponentsInChildren<Renderer>(true);
        hiddenHeldRendererStates = new bool[hiddenHeldRenderers.Length];

        for (int i = 0; i < hiddenHeldRenderers.Length; i++) {
            Renderer renderer = hiddenHeldRenderers[i];
            if (renderer == null) {
                continue;
            }

            hiddenHeldRendererStates[i] = renderer.enabled;
            renderer.enabled = false;
        }
    }

    private void RestoreHeldPlug() {
        if (hiddenHeldRenderers == null) {
            return;
        }

        for (int i = 0; i < hiddenHeldRenderers.Length; i++) {
            Renderer renderer = hiddenHeldRenderers[i];
            if (renderer != null) {
                renderer.enabled = hiddenHeldRendererStates[i];
            }
        }

        hiddenHeldRenderers = null;
        hiddenHeldRendererStates = null;
    }

    // ------------------------------------------------------------------
    // Helper
    // ------------------------------------------------------------------

    private void Awake() {
        // Siapkan CableSocket target lebih awal, termasuk mengisi tipe socket yang kosong.
        ResolveSocket();
    }

    private CableSocket ResolveSocket() {
        if (targetSocket == null) {
            targetSocket = GetComponentInParent<CableSocket>();

            if (targetSocket == null) {
                targetSocket = GetComponentInChildren<CableSocket>(true);
            }
        }

        // Stopkontak lama belum mengisi socketTypeData. Pakai requiredCablePortType
        // agar pencocokan tipe Plug tetap berjalan.
        if (targetSocket != null && requiredCablePortType != null) {
            targetSocket.SetSocketTypeIfMissing(requiredCablePortType);
        }

        return targetSocket;
    }

    private CableAttachment ResolveHeldCable() {
        PlayerInteract player = PlayerInteract.Instance != null
            ? PlayerInteract.Instance
            : FindFirstObjectByType<PlayerInteract>();

        return ResolveHeldCable(player);
    }

    private static CableAttachment ResolveHeldCable(PlayerInteract player) {
        return player != null ? player.GetHeldCableAttachment() : null;
    }

    private void ResolvePlayerReferences() {
        if (playerInput == null) {
            playerInput = playerInteract != null
                ? playerInteract.GetComponent<StarterAssetsInputs>()
                : null;

            if (playerInput == null) {
                playerInput = FindFirstObjectByType<StarterAssetsInputs>();
            }
        }

        if (playerController == null) {
            playerController = FindFirstObjectByType<FirstPersonController>();
        }
    }

    // Kamera boleh di-assign manual di Inspector. Jika kosong, dicari otomatis
    // (socketCamera berdasarkan nama), lalu dibuat sementara jika tetap tidak ada.
    private void ResolveCameraReferences() {
        CinemachineBrain brain = FindFirstObjectByType<CinemachineBrain>();

        if (socketCamera == null) {
            socketCamera = FindSocketCameraInScene();
        }

        if (cameraFollowPlayer == null) {
            cameraFollowPlayer = brain != null ? brain.ActiveVirtualCamera as CinemachineCamera : null;

            if (cameraFollowPlayer == null || cameraFollowPlayer == socketCamera) {
                cameraFollowPlayer = FindFallbackFollowCamera();
            }
        }

        if (socketCamera == null && createSocketCameraIfMissing) {
            socketCamera = CreateRuntimeSocketCamera(brain);
            ownsSocketCamera = socketCamera != null;
        }

        if (socketCamera == null) {
            LogWarning("socketCamera tidak ditemukan dan tidak bisa dibuat. Minigame berjalan tanpa perpindahan kamera.");
        }
    }

    private CinemachineCamera FindFallbackFollowCamera() {
        CinemachineCamera[] cameras = FindObjectsByType<CinemachineCamera>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);

        foreach (CinemachineCamera candidate in cameras) {
            if (candidate != null && candidate != socketCamera) {
                return candidate;
            }
        }

        return null;
    }

    private CinemachineCamera FindSocketCameraInScene() {
        CinemachineCamera[] cameras = FindObjectsByType<CinemachineCamera>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        foreach (CinemachineCamera candidate in cameras) {
            if (candidate == null || candidate == cameraFollowPlayer) {
                continue;
            }

            string objectName = candidate.gameObject.name.Replace(" ", string.Empty).ToLowerInvariant();
            if (objectName.Contains("socketcamera")) {
                return candidate;
            }
        }

        return null;
    }

    private CinemachineCamera CreateRuntimeSocketCamera(CinemachineBrain brain) {
        Vector3 attachPosition = resolvedSocket.AttachPosition;
        Camera outputCamera = brain != null ? brain.OutputCamera : null;

        if (outputCamera == null) {
            outputCamera = Camera.main;
        }

        // Kamera ditaruh di antara socket dan kamera Player saat ini, supaya
        // pasti berada di ruang yang terlihat dan menghadap muka socket.
        Vector3 viewerDirection = outputCamera != null
            ? outputCamera.transform.position - attachPosition
            : -resolvedSocket.transform.forward;

        Vector3 outward = Vector3.ProjectOnPlane(viewerDirection, Vector3.up);

        if (outward.sqrMagnitude < 0.0001f) {
            outward = Vector3.ProjectOnPlane(-resolvedSocket.transform.forward, Vector3.up);
        }

        if (outward.sqrMagnitude < 0.0001f) {
            outward = Vector3.forward;
        }

        outward.Normalize();

        runtimeSocketCameraObject = new GameObject("SocketCamera (Runtime)");
        CinemachineCamera runtimeCamera = runtimeSocketCameraObject.AddComponent<CinemachineCamera>();
        runtimeCamera.Priority = 100;

        float verticalFov = runtimeCamera.Lens.FieldOfView;
        if (verticalFov <= 1f || verticalFov >= 179f) {
            verticalFov = 40f;
        }

        float aspect = outputCamera != null ? Mathf.Max(0.5f, outputCamera.aspect) : 16f / 9f;
        float distance = GetAutoCameraDistance(verticalFov, aspect);

        Vector3 cameraPosition = attachPosition
            + outward * distance
            + Vector3.up * autoCameraHeight;

        Quaternion cameraRotation = Quaternion.LookRotation(attachPosition - cameraPosition, Vector3.up);
        runtimeSocketCameraObject.transform.SetPositionAndRotation(cameraPosition, cameraRotation);

        Log($"socketCamera otomatis dibuat di depan '{resolvedSocket.name}'.");
        return runtimeCamera;
    }

    // Jarak kamera dihitung dari ukuran plug yang sebenarnya + rentang bob,
    // jadi plug tidak tampil raksasa walau nilai Auto Camera Distance di
    // Inspector masih nilai lama (mis. 0.55).
    private float GetAutoCameraDistance(float verticalFov, float aspect) {
        float halfVerticalRad = Mathf.Max(0.01f, verticalFov * 0.5f * Mathf.Deg2Rad);
        float halfHorizontalRad = Mathf.Atan(Mathf.Tan(halfVerticalRad) * aspect);

        float previewHalfSize = GetPreviewWorldSize() * 0.5f;
        const float margin = 0.1f;

        float verticalNeed = bobAmplitude + previewHalfSize + margin;
        float horizontalNeed = Mathf.Abs(rightOffset) + previewHalfSize + margin;

        float verticalDistance = verticalNeed / Mathf.Tan(halfVerticalRad);
        float horizontalDistance = horizontalNeed / Mathf.Tan(Mathf.Max(0.01f, halfHorizontalRad));

        float distance = Mathf.Max(autoCameraDistance, verticalDistance, horizontalDistance);
        return Mathf.Max(0.1f, distance + Mathf.Abs(frontOffset));
    }

    private float GetPreviewWorldSize() {
        Transform source = null;

        if (usesCableEnd && heldCable != null) {
            source = heldCable.transform;
        } else if (plugPreview != null) {
            source = plugPreview.transform;
        }

        if (source == null) {
            return 0f;
        }

        Renderer[] renderers = source.GetComponentsInChildren<Renderer>(true);
        Bounds bounds = default;
        bool hasBounds = false;

        foreach (Renderer renderer in renderers) {
            if (renderer == null) {
                continue;
            }

            if (!hasBounds) {
                bounds = renderer.bounds;
                hasBounds = true;
            } else {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        if (!hasBounds) {
            return 0f;
        }

        Vector3 size = bounds.size;
        return Mathf.Max(size.x, size.y, size.z);
    }

    private static bool WasLeftClickPressedThisFrame() {
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null) {
            return Mouse.current.leftButton.wasPressedThisFrame;
        }
#endif
        return Input.GetMouseButtonDown(0);
    }

    private static bool IsLeftClickHeld() {
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null) {
            return Mouse.current.leftButton.isPressed;
        }
#endif
        return Input.GetMouseButton(0);
    }

    private static bool CancelPressedThisFrame() {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) {
            return true;
        }
#endif
        return Input.GetKeyDown(KeyCode.Escape);
    }

    private void Log(string message) {
        if (enableDebugLogs) {
            Debug.Log($"[Socket Minigame] {message}", this);
        }
    }

    private void LogWarning(string message) {
        if (enableDebugLogs) {
            Debug.LogWarning($"[Socket Minigame] {message}", this);
        }
    }
}
