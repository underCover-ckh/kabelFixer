using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using CablePhysics;
using StarterAssets;
using UnityEngine;

// Pengecek apakah kabel bisa di-Interact. Hanya membaca PlayerInteract dan komponen
// yang dipakainya. Tidak mengubah state apa pun. Tidak bergantung pada debugger lain.
// Minigame dicek lewat reflection, jadi tidak ada referensi kompilasi ke MatchSystemManager.
[DefaultExecutionOrder(-200)]
public class InteractCheck : MonoBehaviour {

    [Header("Tampilan")]
    [SerializeField] private bool showOverlay = true;
    [SerializeField] private Vector2 overlayPosition = new Vector2(12f, 12f);

    [Header("Log")]
    [SerializeField] private bool logOnPress = true;
    [SerializeField] private bool logToFile = true;
    [SerializeField] private bool scanOnStart = true;
    [SerializeField, Min(1)] private int maxListedProblems = 20;

    private const string LogFileName = "interact_check.log";

    private PlayerInteract _player;
    private Camera _cam;
    private StarterAssetsInputs _input;
    private Transform _grabPoint;
    private float _distance = 3.5f;

    private bool _prevInteract;
    private bool _prevAlternate;

    private string _pendingAction;
    private string _pendingPrediction;
    private bool _pendingHeld;

    // Status untuk overlay, diperbarui setiap frame.
    private string _targetText = "-";
    private string _interactText = "-";
    private string _alternateText = "-";
    private string _lastResult = "-";
    private bool _holding;
    private bool _minigameOpen;

    // ------------------------------------------------------------------
    // Lifecycle
    // ------------------------------------------------------------------

    private void Start() {
        ResolveRefs();

        if (logToFile) {
            WriteFile($"=== Sesi {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===", overwrite: true);
        }

        Log($"aktif | PlayerInteract={Ok(_player)} | kamera={Ok(_cam)} | input={Ok(_input)} | " +
            $"grabPoint={Ok(_grabPoint)} | jarak={_distance} m");

        if (scanOnStart) {
            ScanCables();
        }
    }

    private void Update() {
        ResolveRefs();

        if (_player == null || _input == null) {
            _targetText = "PlayerInteract / StarterAssetsInputs tidak ditemukan";
            return;
        }

        _holding = _player.IsHoldingSomething;
        _minigameOpen = IsMinigameOpen();

        _targetText = DescribeTarget();
        _interactText = PredictInteract();
        _alternateText = PredictAlternate();

        // Dibaca tanpa menghapus flag. Script ini berjalan sebelum PlayerInteract (-200).
        bool interactNow = _input.interact;
        bool alternateNow = _input.alternateInteract;

        if (interactNow && !_prevInteract) {
            Press("Interact", _interactText);
        }

        if (alternateNow && !_prevAlternate) {
            Press("AlternateInteract", _alternateText);
        }

        _prevInteract = interactNow;
        _prevAlternate = alternateNow;
    }

    // Dipanggil setelah semua Update, jadi hasil aksi sudah terlihat.
    private void LateUpdate() {
        if (_pendingAction == null || _player == null) {
            return;
        }

        bool heldNow = _player.IsHoldingSomething;
        string change = heldNow == _pendingHeld
            ? "tangan tidak berubah"
            : (heldNow ? "tangan sekarang MEMEGANG sesuatu" : "tangan sekarang KOSONG");

        _lastResult = $"{_pendingAction}: {change}";

        if (logOnPress) {
            Log($"{_pendingAction} selesai | {change} | prediksi tadi: {_pendingPrediction}");
        }

        _pendingAction = null;
    }

    private void Press(string action, string prediction) {
        _pendingAction = action;
        _pendingPrediction = prediction;
        _pendingHeld = _holding;

        if (logOnPress) {
            Log($"{action} ditekan | prediksi: {prediction}");
        }
    }

    // ------------------------------------------------------------------
    // Prediksi (mengikuti alur PlayerInteract, tanpa efek samping)
    // ------------------------------------------------------------------

    // Mengikuti HandleInteract di PlayerInteract.
    private string PredictInteract() {
        if (_minigameOpen) {
            return "DIABAIKAN: minigame sedang terbuka";
        }

        if (!Raycast(out RaycastHit hit)) {
            return $"TIDAK: raycast tidak mengenai apa pun dalam {_distance} m";
        }

        Transform t = hit.transform;

        CableAttachment attachment = t.GetComponentInParent<CableAttachment>();

        if (attachment != null) {
            return PredictAttachment(attachment);
        }

        IInteractable interactable = t.GetComponentInParent<IInteractable>();

        if (interactable != null) {
            if (interactable is Tool) {
                return "YA: Tool.Interact() di " + PathOf(t);
            }

            if (_player.IsInteractableHeldInGrabPoint(interactable)) {
                return "YA: drop objek yang sama";
            }

            return "YA: IInteractable " + interactable.GetType().Name + " (spawn/ambil ke grab point)";
        }

        ObjectGrabbable grabbable = t.GetComponentInParent<ObjectGrabbable>();

        if (grabbable != null) {
            return "YA: ambil ObjectGrabbable '" + grabbable.name + "'";
        }

        return "TIDAK: " + PathOf(t) + " bukan CableAttachment, IInteractable, atau ObjectGrabbable";
    }

    // Mengikuti TryInteractWithCableAttachment di PlayerInteract.
    private string PredictAttachment(CableAttachment a) {
        Plug plug = _player.GetHeldPlug();

        if (plug != null) {
            return a.CanAcceptPlug(plug)
                ? $"YA: buka minigame pasang '{plug.name}' ke '{a.name}'"
                : $"TIDAK: plug '{plug.name}' tidak cocok dengan port '{a.name}'";
        }

        if (_holding) {
            ObjectGrabbable held = _player.GetHeldObject();

            if (held != null && held.GetComponentInParent<CableAttachment>() == a) {
                return "YA: lepas ujung kabel yang sedang dipegang";
            }

            return $"YA: drop objek yang dipegang, lalu ambil '{a.name}'";
        }

        if (a.Grabbable == null) {
            return $"TIDAK: '{a.name}' tidak punya ObjectGrabbable (Grabbable = NULL)";
        }

        if (_grabPoint == null) {
            return "TIDAK: objectGrabPointTransform di PlayerInteract kosong";
        }

        return $"YA: ambil ujung kabel '{a.name}' (terpasang={a.IsAttached})";
    }

    // Mengikuti HandleAlternateInteract di PlayerInteract.
    private string PredictAlternate() {
        if (_minigameOpen) {
            return "DIABAIKAN: minigame sedang terbuka";
        }

        if (_holding) {
            return "YA: DropHeldObject()";
        }

        if (Raycast(out RaycastHit hit)) {
            if (hit.transform.GetComponentInParent<IInteractable>() is CableTidyController) {
                return "YA: kabel tray -> Interact() (Tidy jika menjuntai)";
            }

            if (TrayTidyManager.Instance != null && TrayTidyManager.Instance.IsTrayPart(hit.transform)) {
                return "YA: tray -> TrayTidyManager.Toggle()";
            }
        }

        return "YA: cari kabel tray di garis pandang (Tidy jika menjuntai)";
    }

    private string DescribeTarget() {
        if (!Raycast(out RaycastHit hit)) {
            return $"(kosong) dalam {_distance} m";
        }

        string tag = hit.transform.GetComponentInParent<CableAttachment>() != null ? " [CableAttachment]" : "";
        return $"{PathOf(hit.transform)}{tag} | {hit.distance:F2} m";
    }

    // Raycast yang sama dengan PlayerInteract.TryGetInteractRaycastHit.
    private bool Raycast(out RaycastHit hit) {
        hit = default;

        if (_cam == null) {
            return false;
        }

        return Physics.Raycast(
            _cam.transform.position,
            _cam.transform.forward,
            out hit,
            _distance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
    }

    // ------------------------------------------------------------------
    // Scan statis: audit semua ujung kabel
    // ------------------------------------------------------------------

    [ContextMenu("Scan Kabel Sekarang")]
    public void ScanCables() {
        ResolveRefs();

        int cables = 0;
        int points = 0;
        int ends = 0;
        int endsWithAttachment = 0;
        int endsWithCollider = 0;
        int endsWithGrabbable = 0;
        int middleWithAttachment = 0;
        int ignoredLayer = 0;

        var problems = new List<string>();

        foreach (Transform root in FindObjectsByType<Transform>(FindObjectsSortMode.None)) {
            if (root.name != "Points" || root.childCount < 2) {
                continue;
            }

            cables++;
            int n = root.childCount;

            for (int i = 0; i < n; i++) {
                Transform p = root.GetChild(i);
                points++;

                bool isEnd = i == 0 || i == n - 1;
                bool layerOk = ((1 << p.gameObject.layer) & Physics.DefaultRaycastLayers) != 0;

                if (!layerOk) {
                    ignoredLayer++;
                }

                CableAttachment att = p.GetComponent<CableAttachment>();
                Collider col = p.GetComponent<Collider>();

                if (!isEnd) {
                    if (att != null) {
                        middleWithAttachment++;
                    }

                    continue;
                }

                ends++;

                if (att != null) {
                    endsWithAttachment++;
                } else {
                    problems.Add($"{PathOf(p)}: ujung tanpa CableAttachment, tidak bisa di-Interact");
                }

                if (col != null) {
                    endsWithCollider++;
                } else {
                    problems.Add($"{PathOf(p)}: ujung tanpa Collider, raycast tidak mengenainya");
                }

                if (!layerOk) {
                    problems.Add($"{PathOf(p)}: layer '{LayerMask.LayerToName(p.gameObject.layer)}' " +
                                 "di-ignore raycast PlayerInteract");
                }

                if (att != null) {
                    if (att.Grabbable != null) {
                        endsWithGrabbable++;
                    } else {
                        problems.Add($"{PathOf(p)}: CableAttachment tanpa ObjectGrabbable (Grabbable = NULL)");
                    }
                }

                if (col != null && _cam != null) {
                    float dist = Vector3.Distance(_cam.transform.position,
                        col.bounds.ClosestPoint(_cam.transform.position));

                    if (dist > _distance) {
                        problems.Add($"{PathOf(p)}: di luar jarak interaksi dari kamera saat ini " +
                                     $"(perkiraan {dist:F2} m > {_distance} m)");
                    }
                }
            }
        }

        Log($"SCAN: {cables} kabel, {points} Point, {ends} ujung | " +
            $"CableAttachment di ujung {endsWithAttachment}/{ends} | " +
            $"Collider di ujung {endsWithCollider}/{ends} | " +
            $"Grabbable di ujung {endsWithGrabbable}/{ends} | " +
            $"Point di layer ter-ignore {ignoredLayer}");

        Log($"SCAN: CableAttachment di Point tengah: {middleWithAttachment} " +
            "(Point tengah normalnya tidak bisa di-Interact)");

        if (problems.Count == 0) {
            Log("SCAN: tidak ada masalah di ujung kabel.");
        }

        for (int i = 0; i < problems.Count && i < maxListedProblems; i++) {
            Log("SCAN! " + problems[i]);
        }

        if (problems.Count > maxListedProblems) {
            Log($"SCAN! +{problems.Count - maxListedProblems} masalah lain (lihat file log)");
        }
    }

    // ------------------------------------------------------------------
    // Helper
    // ------------------------------------------------------------------

    private void ResolveRefs() {
        if (_player == null) {
            _player = PlayerInteract.Instance != null
                ? PlayerInteract.Instance
                : FindFirstObjectByType<PlayerInteract>();
        }

        if (_player == null) {
            return;
        }

        // Membaca field private PlayerInteract supaya konfigurasinya identik.
        Camera cam = ReadField<Camera>(_player, "playerCamera");
        _cam = cam != null ? cam : Camera.main;

        _input = ReadField<StarterAssetsInputs>(_player, "starterAssetsInputs");

        if (_input == null) {
            _input = FindFirstObjectByType<StarterAssetsInputs>();
        }

        _grabPoint = ReadField<Transform>(_player, "objectGrabPointTransform");

        float d = ReadField<float>(_player, "interactDistance");
        _distance = d > 0f ? d : 3.5f;
    }

    private static T ReadField<T>(object target, string name) {
        FieldInfo field = target.GetType().GetField(name,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        if (field == null) {
            return default;
        }

        object value = field.GetValue(target);

        if (value is T typed) {
            return typed;
        }

        return default;
    }

    // MatchSystemManager dibaca lewat reflection agar script ini tetap mandiri.
    // Jika proyek memakai asmdef yang berbeda, Type.GetType bisa mengembalikan null,
    // lalu minigame dianggap tertutup.
    private static bool IsMinigameOpen() {
        Type t = Type.GetType("MatchSystemManager");

        if (t == null) {
            return false;
        }

        PropertyInfo instanceProp = t.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
        object instance = instanceProp != null ? instanceProp.GetValue(null) : null;

        if (!(instance is UnityEngine.Object unityObject) || unityObject == null) {
            return false;
        }

        MethodInfo isOpen = t.GetMethod("IsGameOpen", BindingFlags.Public | BindingFlags.Instance);
        return isOpen != null && (bool)isOpen.Invoke(instance, null);
    }

    private static string PathOf(Transform t) {
        if (t == null) {
            return "null";
        }

        var sb = new StringBuilder(t.name);

        for (Transform p = t.parent; p != null; p = p.parent) {
            sb.Insert(0, p.name + "/");
        }

        return sb.ToString();
    }

    private static string Ok(UnityEngine.Object o) {
        return o != null ? "OK" : "NULL";
    }

    private static string ColorOf(string s) {
        if (s.StartsWith("YA")) return "#7CFC00";
        if (s.StartsWith("TIDAK")) return "#FF6B6B";
        return "#FFD166";
    }

    // ------------------------------------------------------------------
    // Overlay
    // ------------------------------------------------------------------

    private void OnGUI() {
        if (!showOverlay || _player == null) {
            return;
        }

        var style = new GUIStyle(GUI.skin.label) {
            richText = true,
            fontSize = 13,
            wordWrap = true
        };

        string text =
            "<b>InteractCheck</b>\n" +
            $"Raycast : {_targetText}\n" +
            $"Interact: <color={ColorOf(_interactText)}>{_interactText}</color>\n" +
            $"AltInt  : <color={ColorOf(_alternateText)}>{_alternateText}</color>\n" +
            $"Tangan  : {(_holding ? "penuh" : "kosong")} | minigame {(_minigameOpen ? "buka" : "tutup")}\n" +
            $"Terakhir: {_lastResult}";

        GUI.Box(new Rect(overlayPosition.x, overlayPosition.y, 740, 120), GUIContent.none);
        GUI.Label(new Rect(overlayPosition.x + 8f, overlayPosition.y + 6f, 724f, 110f), text, style);
    }

    // ------------------------------------------------------------------
    // Log
    // ------------------------------------------------------------------

    private void Log(string message) {
        Debug.Log($"[InteractCheck] {message}", this);

        if (logToFile) {
            WriteFile(message, overwrite: false);
        }
    }

    private void WriteFile(string line, bool overwrite) {
        string path = GetLogPath();

        try {
            string text = $"[{DateTime.Now:HH:mm:ss.fff}] {line}{Environment.NewLine}";

            if (overwrite) {
                File.WriteAllText(path, text);
            } else {
                File.AppendAllText(path, text);
            }
        } catch (Exception e) {
            Debug.LogError($"[InteractCheck] Gagal menulis {path}: {e.Message}", this);
        }
    }

    private static string GetLogPath() {
#if UNITY_EDITOR
        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", LogFileName));
#else
        return Path.Combine(Application.persistentDataPath, LogFileName);
#endif
    }
}