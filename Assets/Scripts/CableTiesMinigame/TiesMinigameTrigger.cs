using System.Collections.Generic;
using UnityEngine;

// Pasang di GameObject rak (mis. bersama RackTieCompletion / RackServer).
// Menampilkan MinigameTies setelah cukup banyak Point kabel di rak ini
// dipasangkan ke posisi Tie. Saat minigame dimenangkan, semua kabel di rak
// langsung diikat (TidyForced).
public class TiesMinigameTrigger : MonoBehaviour {
    [Header("Referensi Rak")]
    [Tooltip("Kosongkan untuk memakai daftar kabel dari RackTieCompletion.")]
    [SerializeField] private CableTidyController[] cables;
    [Tooltip("Kosongkan untuk mengambil RackTieCompletion di GameObject ini / scene.")]
    [SerializeField] private RackTieCompletion rackCompletion;

    [Header("Minigame")]
    [Tooltip("Kosongkan untuk mencari TimingBarGame di scene (termasuk objek nonaktif).")]
    [SerializeField] private TimingBarGame timingBar;
    [Tooltip("Root UI / Canvas minigame yang ditampilkan & disembunyikan. " +
             "Kosongkan untuk memakai GameObject dari TimingBarGame.")]
    [SerializeField] private GameObject minigameRoot;

    [Header("Pemicu")]
    [Tooltip("Jumlah Point kabel yang harus menempel ke Tie di rak ini sebelum minigame muncul.")]
    [SerializeField, Min(1)] private int requiredSnappedPoints = 3;

    [Header("Input Selama Minigame")]
    [Tooltip("Komponen yang dinonaktifkan sementara selama minigame tampil. " +
             "Kosongkan untuk otomatis memakai semua OwnTieDrag dan MouseCableGrabber.")]
    [SerializeField] private Behaviour[] inputToDisable;

    private readonly List<Behaviour> _disabledInputs = new List<Behaviour>();
    private readonly List<bool> _previousEnabled = new List<bool>();
    private bool _minigameShown;
    private bool _rackFinished;

    public bool IsMinigameVisible => _minigameShown;
    public int RequiredSnappedPoints => requiredSnappedPoints;

    /// <summary>Total Point kabel di rak ini yang sudah menempel ke Tie.</summary>
    public int SnappedPointCount {
        get {
            if (cables == null)
                return 0;

            int total = 0;

            foreach (CableTidyController c in cables) {
                if (c != null && c.isActiveAndEnabled && !c.IsTidied)
                    total += c.SnappedPointCount;
            }

            return total;
        }
    }

    private void Awake() {
        ResolveReferences();
    }

    private void OnEnable() {
        ResolveReferences();

        if (timingBar != null) {
            timingBar.Won -= HandleWon;
            timingBar.Won += HandleWon;
            timingBar.Lost -= HandleLost;
            timingBar.Lost += HandleLost;
        }
    }

    private void Start() {
        // Pastikan referensi sudah lengkap setelah semua Awake selesai.
        ResolveReferences();

        // Minigame tidak boleh tampil sebelum dipicu.
        if (minigameRoot != null)
            minigameRoot.SetActive(false);

        int totalTies = 0;

        if (cables != null) {
            foreach (CableTidyController c in cables) {
                if (c != null)
                    totalTies += c.TieTotal;
            }
        }

        if (cables == null || cables.Length == 0) {
            Debug.LogWarning("[TiesMinigameTrigger] Tidak ada CableTidyController yang ditemukan di rak ini; " +
                             "minigame tidak akan pernah terbuka.", this);
        } else {
            Debug.Log($"[TiesMinigameTrigger] Rak siap: {cables.Length} kabel, {totalTies} Tie, " +
                      $"butuh {requiredSnappedPoints} Point menempel ke Tie.", this);
        }
    }

    private void OnDisable() {
        if (timingBar != null) {
            timingBar.Won -= HandleWon;
            timingBar.Lost -= HandleLost;
        }

        RestoreInputs();
    }

    private void Update() {
        if (_rackFinished || _minigameShown || timingBar == null)
            return;

        if (IsRackTied())
            return;

        if (SnappedPointCount < requiredSnappedPoints)
            return;

        OpenMinigame();
    }

    private void ResolveReferences() {
        if (rackCompletion == null)
            rackCompletion = GetComponent<RackTieCompletion>();

        if (rackCompletion == null)
            rackCompletion = GetComponentInParent<RackTieCompletion>();

        if (rackCompletion == null)
            rackCompletion = FindFirstObjectByType<RackTieCompletion>(FindObjectsInactive.Include);

        if (rackCompletion != null)
            rackCompletion.ResolveCables();

        // Daftar 'cables' di Inspector bisa berisi array berisi slot kosong
        // (mis. [null, null] dari referensi prefab yang terputus). Saring dan
        // isi ulang supaya SnappedPointCount tidak selalu 0.
        var validCables = new List<CableTidyController>();

        if (cables != null) {
            foreach (CableTidyController c in cables) {
                if (c != null && !validCables.Contains(c))
                    validCables.Add(c);
            }
        }

        if (validCables.Count == 0 && rackCompletion != null && rackCompletion.Cables != null) {
            foreach (CableTidyController c in rackCompletion.Cables) {
                if (c != null && !validCables.Contains(c))
                    validCables.Add(c);
            }
        }

        if (validCables.Count == 0) {
            foreach (CableTidyController c in GetComponentsInChildren<CableTidyController>(true)) {
                if (c != null && !validCables.Contains(c))
                    validCables.Add(c);
            }
        }

        if (validCables.Count == 0) {
            foreach (CableTidyController c in FindObjectsByType<CableTidyController>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                if (c != null && !validCables.Contains(c))
                    validCables.Add(c);
            }
        }

        cables = validCables.ToArray();

        if (timingBar == null)
            timingBar = FindFirstObjectByType<TimingBarGame>(FindObjectsInactive.Include);

        if (minigameRoot == null && timingBar != null)
            minigameRoot = timingBar.gameObject;
    }

    private bool IsRackTied() {
        if (rackCompletion != null)
            return rackCompletion.AllTied;

        if (cables == null || cables.Length == 0)
            return false;

        foreach (CableTidyController c in cables) {
            if (c != null && c.isActiveAndEnabled && !c.IsTidied)
                return false;
        }

        return true;
    }

    private void OpenMinigame() {
        if (minigameRoot == null || timingBar == null) {
            Debug.LogError("[TiesMinigameTrigger] Referensi minigame belum lengkap. " +
                           "Isi field 'Timing Bar' / 'Minigame Root' di Inspector.", this);
            return;
        }

        _minigameShown = true;

        DisableInputs();

        // Aktifkan root dulu supaya UI (OnEnable) sudah tersubscribe sebelum ronde dibuat.
        if (!minigameRoot.activeSelf)
            minigameRoot.SetActive(true);

        timingBar.Begin();

        Debug.Log($"[TiesMinigameTrigger] {SnappedPointCount} Point sudah menempel ke Tie. MinigameTies muncul.", this);
    }

    private void CloseMinigame() {
        _minigameShown = false;

        if (timingBar != null)
            timingBar.Stop();

        if (minigameRoot != null && minigameRoot.activeSelf)
            minigameRoot.SetActive(false);

        RestoreInputs();
    }

    private void HandleWon() {
        _rackFinished = true;
        CloseMinigame();
        ApplyTiesToRack();
    }

    private void HandleLost() {
        // Minigame tetap tampil; pemain bisa menekan R untuk mencoba lagi.
    }

    private void ApplyTiesToRack() {
        if (rackCompletion != null) {
            rackCompletion.ApplyAllNow();
            return;
        }

        if (cables == null)
            return;

        foreach (CableTidyController c in cables) {
            if (c != null && c.isActiveAndEnabled && !c.IsTidied)
                c.TidyForced();
        }

        Debug.Log("[TiesMinigameTrigger] Minigame selesai: semua kabel rak diikat.", this);
    }

    private void DisableInputs() {
        if (inputToDisable == null || inputToDisable.Length == 0)
            inputToDisable = FindDefaultInputs();

        _disabledInputs.Clear();
        _previousEnabled.Clear();

        foreach (Behaviour b in inputToDisable) {
            if (b == null)
                continue;

            _disabledInputs.Add(b);
            _previousEnabled.Add(b.enabled);
            b.enabled = false;
        }
    }

    private void RestoreInputs() {
        for (int i = 0; i < _disabledInputs.Count; i++) {
            if (_disabledInputs[i] != null)
                _disabledInputs[i].enabled = _previousEnabled[i];
        }

        _disabledInputs.Clear();
        _previousEnabled.Clear();
    }

    private static Behaviour[] FindDefaultInputs() {
        var list = new List<Behaviour>();

        list.AddRange(FindObjectsByType<OwnTieDrag>(FindObjectsSortMode.None));
        list.AddRange(FindObjectsByType<MouseCableGrabber>(FindObjectsSortMode.None));

        // PlayerInteract juga dinonaktifkan sementara supaya klik kiri untuk mengisi
        // bar tidak ikut mengambil/menginteraksi objek di depan kamera.
        PlayerInteract player = PlayerInteract.Instance != null
            ? PlayerInteract.Instance
            : FindFirstObjectByType<PlayerInteract>();

        if (player != null && !list.Contains(player)) {
            list.Add(player);
        }

        return list.ToArray();
    }
}
