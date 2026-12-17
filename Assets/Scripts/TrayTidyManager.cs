using System.Collections.Generic;
using CablePhysics;
using UnityEngine;

// Pemegang state tray: Untied (awal) atau Tied.
// State diubah lewat CableTidyController.Interact() yang dipicu AlternateInteract dari PlayerInteract.
// Setiap perpindahan state mengatur seluruh kabel yang terdaftar.
public class TrayTidyManager : MonoBehaviour {
    public enum TrayState { Untied, Tied }

    public static TrayTidyManager Instance { get; private set; }

    [Tooltip("Kosongkan untuk otomatis memakai semua CableTidyController di scene.")]
    [SerializeField] private List<CableTidyController> cables = new List<CableTidyController>();

    public TrayState State { get; private set; } = TrayState.Untied;
    public bool IsTied => State == TrayState.Tied;
    public int CableCount => cables != null ? cables.Count : 0;

    // Root tray, diambil dari parent Tie Root kabel pertama. Dipakai untuk mengenali
    // klik AlternateInteract yang mengenai tray, bukan kabelnya.
    private Transform _trayRoot;

    private void Awake() {
        if (Instance != null && Instance != this) {
            Debug.LogError("[TrayTidy] Lebih dari satu TrayTidyManager di scene. Komponen ini dihapus.", this);
            Destroy(this);
            return;
        }

        Instance = this;

        if (cables == null || cables.Count == 0) {
            cables = new List<CableTidyController>(
                FindObjectsByType<CableTidyController>(FindObjectsSortMode.None));
        }

        FindTrayRoot();
        Debug.Log($"[TrayTidy] State awal: {State}. {cables.Count} kabel terdaftar.", this);
    }

    private void FindTrayRoot() {
        if (cables == null) {
            return;
        }

        foreach (CableTidyController c in cables) {
            if (c != null && c.TieRoot != null) {
                _trayRoot = c.TieRoot.parent;
                return;
            }
        }
    }

    // True jika transform yang diklik adalah bagian dari tray.
    public bool IsTrayPart(Transform t) {
        if (t == null || _trayRoot == null) {
            return false;
        }

        return t == _trayRoot || t.IsChildOf(_trayRoot) || _trayRoot.IsChildOf(t);
    }

    private void OnDestroy() {
        if (Instance == this) {
            Instance = null;
        }
    }

    public bool Contains(CableTidyController c) {
        return cables != null && cables.Contains(c);
    }

    // Menentukan aksi dari state kabel yang sebenarnya, bukan hanya state manager.
    // Jadi kabel yang masih menjuntai selalu dirapikan saat AlternateInteract diklik.
    public void Toggle() {
        if (AnyCableHanging()) {
            Tie();
        } else {
            Untie();
        }
    }

    private bool AnyCableHanging() {
        if (cables == null) {
            return false;
        }

        foreach (CableTidyController c in cables) {
            if (c != null && c.isActiveAndEnabled && !c.IsTidied) {
                return true;
            }
        }

        return false;
    }

    // Untied -> Tied: sekarang wajib lewat minigame cable tie.
    // Kabel tidak boleh langsung dipasang ke Tied hanya dengan AlternateInteract.
    // Untie tetap boleh langsung.
    public void Tie() {

        // Fallback scene lama yang belum punya TiesMinigame: rapi langsung.
        TieDirect();
    }

    private void TieDirect() {
        // Batalkan seluruh tray jika ada kabel yang masih menempel dengan kabel lain.
        // Tanpa ini, kabel yang kusut bisa ikut di-snap dan menembus kabel lain.
        foreach (CableTidyController c in cables) {
            if (c != null && c.isActiveAndEnabled && c.IsTouchingAnotherCable()) {
                Debug.LogWarning(
                    $"[TrayTidy] Tray tidak bisa dirapikan: kabel '{c.name}' menempel dengan kabel lain.", c);
                return;
            }
        }

        bool anyTied = false;

        foreach (CableTidyController c in cables) {
            if (c != null && c.isActiveAndEnabled) {
                c.Tidy();
                anyTied |= c.IsTidied;
            }
        }

        State = anyTied ? TrayState.Tied : TrayState.Untied;
        Debug.Log($"[TrayTidy] State -> {State} ({cables.Count} kabel).", this);
    }

    // Tied -> Untied: semua kabel kembali menjuntai.
    public void Untie() {
        State = TrayState.Untied;

        foreach (CableTidyController c in cables) {
            if (c != null && c.isActiveAndEnabled) {
                c.Untidy();
            }
        }

        Debug.Log($"[TrayTidy] State -> {State} ({cables.Count} kabel).", this);
    }
}