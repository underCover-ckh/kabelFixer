using System;
using System.Collections.Generic;
using UnityEngine;

// Pasang di RackServer (atau objek induk semua kabel rak).
// Jika semua Point interior setiap kabel sudah menempel di Tie (snap),
// semua kabel langsung diterapkan ke mode Tied.
public class RackTieCompletion : MonoBehaviour {
    [Tooltip("Kosongkan (atau biarkan berisi slot kosong) untuk mengambil semua CableTidyController di bawah objek ini.")]
    [SerializeField] private CableTidyController[] cables;

    [Tooltip("Seberapa sering (detik) pengecekan dilakukan.")]
    [SerializeField, Min(0.05f)] private float checkInterval = 0.2f;

    public event Action OnAllApplied;

    public bool AllTied => CountTied() == CableCount && CableCount > 0;
    public CableTidyController[] Cables => cables;
    public int CableCount => cables != null ? cables.Length : 0;

    private float _timer;
    private bool _cablesResolved;

    private void Awake() {
        ResolveCables();
    }

    private void OnEnable() {
        if (!_cablesResolved) {
            ResolveCables();
        }
    }

    // Referensi 'cables' di scene bisa berisi slot kosong (fileID 0) setelah prefab
    // atau komponen diubah. Dulu array [null, null] dianggap valid, sehingga
    // AllPointsInTiePosition() selalu true (semua entri dilewati) dan ApplyAll()
    // berulang tiap checkInterval tanpa pernah merapikan kabel sungguhan.
    // Sekarang entri kosong dibuang dan daftar diisi ulang otomatis.
    public void ResolveCables() {
        var valid = new List<CableTidyController>();

        if (cables != null) {
            foreach (CableTidyController c in cables) {
                if (c != null && !valid.Contains(c)) {
                    valid.Add(c);
                }
            }
        }

        if (valid.Count == 0) {
            foreach (CableTidyController c in GetComponentsInChildren<CableTidyController>(true)) {
                if (c != null && !valid.Contains(c)) {
                    valid.Add(c);
                }
            }
        }

        if (valid.Count == 0) {
            foreach (CableTidyController c in FindObjectsByType<CableTidyController>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                if (c != null && !valid.Contains(c)) {
                    valid.Add(c);
                }
            }
        }

        cables = valid.ToArray();
        _cablesResolved = valid.Count > 0;
    }

    private void Update() {
        _timer -= Time.deltaTime;

        if (_timer > 0f) {
            return;
        }

        _timer = checkInterval;

        if (!_cablesResolved) {
            ResolveCables();
        }

        if (cables.Length == 0 || AllTied) {
            return;
        }

        if (AllPointsInTiePosition()) {
            ApplyAll();
        }
    }

    // Semua Point interior (bukan ujung) di setiap kabel harus sudah menempel di Tie.
    // Ujung dilewati karena memang tidak bisa di-snap (sama seperti TrySnap).
    // Held Points dari Inspector juga dilewati karena tidak bisa dipindah.
    private bool AllPointsInTiePosition() {
        if (cables == null || cables.Length == 0) {
            return false;
        }

        bool hasActiveCable = false;

        foreach (CableTidyController c in cables) {
            if (c == null || !c.isActiveAndEnabled) {
                continue;
            }

            if (c.IsTidied) {
                hasActiveCable = true;
                continue;
            }

            Transform[] points = c.Cable != null ? c.Cable.GetPointsCached() : null;

            if (points == null || points.Length < 3) {
                continue;
            }

            hasActiveCable = true;

            for (int i = 1; i < points.Length - 1; i++) {
                if (c.Cable.IsConfiguredHeldIndex(i)) {
                    continue;
                }

                if (!c.IsSnapped(points[i])) {
                    return false;
                }
            }
        }

        // Jangan anggap selesai jika tidak ada satu pun kabel aktif yang terbaca.
        return hasActiveCable;
    }

    // Dipanggil dari luar (mis. TiesMinigameTrigger setelah minigame menang).
    public void ApplyAllNow() {
        if (!_cablesResolved) {
            ResolveCables();
        }

        if (cables == null || cables.Length == 0 || AllTied) {
            return;
        }

        ApplyAll();
    }

    private void ApplyAll() {
        int applied = 0;

        foreach (CableTidyController c in cables) {
            if (c == null || !c.isActiveAndEnabled || c.IsTidied) {
                continue;
            }

            if (c.TidyForced()) {
                applied++;
            }
        }

        if (applied == 0) {
            return;
        }

        Debug.Log($"[RackTieCompletion] Semua kabel diterapkan ke mode Ties ({applied} kabel).", this);
        OnAllApplied?.Invoke();
    }

    private int CountTied() {
        if (cables == null) {
            return 0;
        }

        int n = 0;

        foreach (CableTidyController c in cables) {
            if (c != null && c.IsTidied) {
                n++;
            }
        }

        return n;
    }
}
