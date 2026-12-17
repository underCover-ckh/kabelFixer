using System;
using System.Collections.Generic;
using System.Linq;
using CablePhysics;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(CableTidyController))]
public class CableTidyControllerEditor : Editor {
    private const float PickRadiusPixels = 24f;

    private enum SceneMode {
        None,
        PickPoint,   // isi Tie yang belum punya Point dengan mengklik Point kabel
        CreateTie,   // buat Tie baru di posisi Point kabel yang diklik, lalu pasangkan
    }

    private SerializedProperty _cableProp;
    private SerializedProperty _tiesProp;
    private SerializedProperty _tieRootProp;
    private SerializedProperty _maxPairDistanceProp;
    private SerializedProperty _restPoseProp;
    private SerializedProperty _tiedPoseProp;
    private SerializedProperty _tieOffsetProp;
    private SerializedProperty _holdAtTiesOnPlayProp;

    [SerializeField] private SceneMode _mode;

    private CableTidyController Tidy => (CableTidyController)target;

    private void OnEnable() {
        _cableProp = serializedObject.FindProperty("cable");
        _tiesProp = serializedObject.FindProperty("ties");
        _tieRootProp = serializedObject.FindProperty("tieRoot");
        _maxPairDistanceProp = serializedObject.FindProperty("maxPairDistance");
        _restPoseProp = serializedObject.FindProperty("restPose");
        _tiedPoseProp = serializedObject.FindProperty("tiedPose");
        _tieOffsetProp = serializedObject.FindProperty("tieOffset");
        _holdAtTiesOnPlayProp = serializedObject.FindProperty("holdAtTiesOnPlay");
    }

    public override void OnInspectorGUI() {
        serializedObject.Update();

        bool holdBefore = _holdAtTiesOnPlayProp.boolValue;

        DrawMissingCableHelp();
        DrawStatus();

        EditorGUILayout.Space();
        DrawDefaultInspector();

        EditorGUILayout.Space();
        DrawPoseSection();

        EditorGUILayout.Space();
        DrawTieSection();

        EditorGUILayout.Space();
        DrawPlayTestSection();

        serializedObject.ApplyModifiedProperties();

        // Toggle diubah saat sedang Play: nyalakan = tahan Point terpasang, matikan = lepas tahanan.
        if (Application.isPlaying && holdBefore != Tidy.HoldAtTiesOnPlay) {
            if (Tidy.HoldAtTiesOnPlay) {
                Tidy.HoldPairedPointsNow();
            } else {
                Tidy.ReleasePlayHeldPoints();
            }

            SceneView.RepaintAll();
        }
    }

    // Opsi uji coba: saat Play, hanya Point yang sudah dipasangkan ke Tie yang ditahan
    // di posisi Tie-nya (tidak bisa bergerak/jatuh). Point lain tetap bebas.
    private void DrawPlayTestSection() {
        EditorGUILayout.LabelField("Uji Coba (Play)", EditorStyles.boldLabel);

        _holdAtTiesOnPlayProp.boolValue = EditorGUILayout.ToggleLeft(
            new GUIContent("Tahan Point yang dipasangkan saat Play",
                "Jika aktif, saat Play setiap Point yang sudah punya pasangan Tie ditahan di posisi Tie-nya. " +
                "Point lain tetap mengikuti fisika."),
            _holdAtTiesOnPlayProp.boolValue);

        if (Application.isPlaying) {
            EditorGUILayout.LabelField(
                "Point tertahan", $"{Tidy.PlayHeldPointCount} / {Tidy.ValidTieCount} Point terpasang");

            using (new EditorGUILayout.HorizontalScope()) {
                using (new EditorGUI.DisabledScope(Tidy.ValidTieCount == 0)) {
                    if (GUILayout.Button("Tahan Sekarang")) {
                        RunAction(() => Tidy.HoldPairedPointsNow());
                    }
                }

                using (new EditorGUI.DisabledScope(Tidy.PlayHeldPointCount == 0)) {
                    if (GUILayout.Button("Lepas Tahanan")) {
                        RunAction(Tidy.ReleasePlayHeldPoints);
                    }
                }
            }
        }

        string help = _holdAtTiesOnPlayProp.boolValue
            ? "Aktif: saat mulai Play (atau saat toggle dinyalakan ketika sudah Play), setiap Point yang sudah " +
              "dipasangkan ke Tie ditahan di posisi Tie-nya sehingga tidak bisa bergerak/jatuh. " +
              "Point lain tetap bebas mengikuti fisika."
            : "Aktifkan agar Point yang sudah dipasangkan ke Tie tidak bisa bergerak/jatuh saat game di-Play. " +
              "Point yang belum dipasangkan tetap menjuntai seperti biasa.";

        EditorGUILayout.HelpBox(help, MessageType.Info);
    }

    // Menawarkan PhysicsCable di GameObject yang sama jika referensi Cable masih kosong.
    private void DrawMissingCableHelp() {
        if (_cableProp.objectReferenceValue != null) {
            return;
        }

        PhysicsCable found = Tidy.GetComponent<PhysicsCable>();

        if (found == null) {
            found = Tidy.GetComponentInParent<PhysicsCable>();
        }

        if (found == null) {
            EditorGUILayout.HelpBox(
                "Cable belum diisi dan PhysicsCable tidak ditemukan. Tambahkan PhysicsCable ke GameObject ini " +
                "atau seret referensinya ke kolom Cable.", MessageType.Error);
            return;
        }

        EditorGUILayout.HelpBox(
            $"Cable belum diisi. PhysicsCable ditemukan di '{found.name}'.", MessageType.Warning);

        if (GUILayout.Button($"Gunakan PhysicsCable '{found.name}'", GUILayout.Height(24))) {
            Undo.RecordObject(target, "Assign Cable");
            _cableProp.objectReferenceValue = found;
        }
    }

    // Ringkasan singkat kondisi setup, supaya kesalahan konfigurasi langsung terlihat.
    private void DrawStatus() {
        var cable = _cableProp.objectReferenceValue as PhysicsCable;

        if (cable == null) {
            return;
        }

        int pointCount = cable.PointCount;
        int restCount = _restPoseProp.arraySize;
        int tiedCount = _tiedPoseProp.arraySize;
        int tieCount = _tiesProp.arraySize;
        int validTies = CountValidTies(cable);
        int emptyTies = CountEmpty();

        EditorGUILayout.LabelField("Ringkasan", EditorStyles.boldLabel);

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) {
            EditorGUILayout.LabelField("Cable", $"{cable.name} - {pointCount} Point");
            EditorGUILayout.LabelField("Rest Pose", PoseStatus(restCount, pointCount));
            EditorGUILayout.LabelField("Tied Pose", tiedCount == 0
                ? "belum direkam (memakai Tie)"
                : PoseStatus(tiedCount, pointCount));
            EditorGUILayout.LabelField("Tie", $"{validTies} valid dari {tieCount}");
        }

        if (pointCount < 2) {
            EditorGUILayout.HelpBox("Kabel minimal butuh 2 Point.", MessageType.Error);
        }

        if (restCount > 0 && restCount != pointCount) {
            EditorGUILayout.HelpBox(
                $"Rest Pose berisi {restCount} posisi, tetapi kabel punya {pointCount} Point. Rekam ulang Rest Pose.",
                MessageType.Warning);
        }

        if (tiedCount > 0 && tiedCount != pointCount) {
            EditorGUILayout.HelpBox(
                $"Tied Pose berisi {tiedCount} posisi, tetapi kabel punya {pointCount} Point. Rekam ulang Tied Pose.",
                MessageType.Warning);
        }

        bool hasTiedPose = tiedCount > 0 && tiedCount == pointCount;

        if (!hasTiedPose && validTies < 2) {
            EditorGUILayout.HelpBox(
                "Belum ada Tied Pose maupun 2 Tie valid. Tidy() belum bisa dijalankan. " +
                "Rekam Tied Pose atau isi minimal 2 Tie.",
                MessageType.Warning);
        }

        if (emptyTies > 0) {
            EditorGUILayout.HelpBox(
                $"{emptyTies} Tie belum punya Point. Pakai Auto Pasangkan atau Shift+klik titik kabel di Scene view.",
                MessageType.Info);
        }

        if (HasDuplicatePoints(cable)) {
            EditorGUILayout.HelpBox(
                "Ada Point yang dipakai lebih dari satu Tie. Satu Point sebaiknya hanya terikat ke satu Tie.",
                MessageType.Warning);
        }

        if (HasDuplicateTies()) {
            EditorGUILayout.HelpBox(
                "Ada Tie yang muncul lebih dari sekali di daftar Tie.", MessageType.Warning);
        }
    }

    private static string PoseStatus(int poseCount, int pointCount) {
        if (poseCount == 0) {
            return "belum direkam";
        }

        if (poseCount != pointCount) {
            return $"tidak cocok ({poseCount} posisi / {pointCount} Point)";
        }

        return "siap";
    }

    private void DrawPoseSection() {
        EditorGUILayout.LabelField("Pose Kabel", EditorStyles.boldLabel);

        var cable = _cableProp.objectReferenceValue as PhysicsCable;
        bool canEdit = !Application.isPlaying && cable != null && cable.PointCount >= 2;

        int restCount = _restPoseProp.arraySize;
        int tiedCount = _tiedPoseProp.arraySize;

        using (new EditorGUI.DisabledScope(!canEdit)) {
            using (new EditorGUILayout.HorizontalScope()) {
                if (GUILayout.Button("Rekam Rest Pose", GUILayout.Height(24))) {
                    RunAction(Tidy.RecordRestPose);
                }

                if (GUILayout.Button("Rekam Tied Pose", GUILayout.Height(24))) {
                    RunAction(Tidy.RecordTiedPose);
                }
            }

            using (new EditorGUILayout.HorizontalScope()) {
                using (new EditorGUI.DisabledScope(restCount == 0)) {
                    if (GUILayout.Button("Terapkan Rest")) {
                        RunAction(Tidy.ApplyRestPoseToPoints);
                    }
                }

                using (new EditorGUI.DisabledScope(tiedCount == 0)) {
                    if (GUILayout.Button("Terapkan Tied")) {
                        RunAction(Tidy.ApplyTiedPoseToPoints);
                    }
                }

                using (new EditorGUI.DisabledScope(restCount == 0 && tiedCount == 0)) {
                    if (GUILayout.Button("Hapus Pose")) {
                        RunAction(Tidy.ClearPoses);
                    }
                }
            }
        }

        if (Application.isPlaying) {
            EditorGUILayout.HelpBox("Pose hanya bisa direkam atau diterapkan saat mode Edit.", MessageType.Info);
        } else {
            EditorGUILayout.HelpBox(
                "Atur Point kabel di Scene view, lalu tekan Rekam. Terapkan mengembalikan Point ke pose tersimpan. " +
                "Rest Pose = posisi menjuntai, Tied Pose = posisi rapi.",
                MessageType.Info);
        }
    }

    private void DrawTieSection() {
        EditorGUILayout.LabelField("Pemasangan Tie", EditorStyles.boldLabel);

        var cable = _cableProp.objectReferenceValue as PhysicsCable;
        bool hasCable = cable != null;
        bool hasTieRoot = _tieRootProp.objectReferenceValue != null;
        int tieCount = _tiesProp.arraySize;
        int validTies = CountValidTies(cable);
        int emptyTies = CountEmpty();

        EditorGUILayout.LabelField("Tie valid", $"{validTies} / {tieCount}");
        EditorGUILayout.LabelField("Tie belum punya Point", emptyTies.ToString());

        EditorGUILayout.Space();
        DrawCreateTieSection(cable, hasTieRoot);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Pasang Tie yang Sudah Ada", EditorStyles.boldLabel);

        using (new EditorGUILayout.HorizontalScope()) {
            using (new EditorGUI.DisabledScope(!hasTieRoot)) {
                if (GUILayout.Button("1. Isi dari Tie Root", GUILayout.Height(24))) {
                    RunAction(ImportFromRoot);
                }
            }

            using (new EditorGUI.DisabledScope(!hasCable || tieCount == 0)) {
                if (GUILayout.Button("2. Auto Pasangkan", GUILayout.Height(24))) {
                    RunAction(AutoPair);
                }
            }
        }

        using (new EditorGUILayout.HorizontalScope()) {
            using (new EditorGUI.DisabledScope(!hasCable || !hasTieRoot)) {
                if (GUILayout.Button("Siapkan Otomatis (Isi + Pasangkan)", GUILayout.Height(26))) {
                    RunAction(() => {
                        ImportFromRoot();
                        AutoPair();
                    });
                }
            }

            using (new EditorGUI.DisabledScope(tieCount == 0)) {
                if (GUILayout.Button("Kosongkan Point", GUILayout.Height(26))) {
                    RunAction(ClearPoints);
                }
            }
        }

        bool pickMode = EditorGUILayout.ToggleLeft(
            "Mode ambil titik (klik kiri di Scene view)", _mode == SceneMode.PickPoint);

        if (pickMode != (_mode == SceneMode.PickPoint)) {
            _mode = pickMode ? SceneMode.PickPoint : SceneMode.None;
        }

        int nextSlot = FirstEmptySlot();
        string pickHelp;

        if (_mode != SceneMode.PickPoint) {
            pickHelp = "Aktifkan mode ini, atau tahan Shift lalu klik titik kabel di Scene view.";
        } else if (nextSlot < 0) {
            pickHelp = "Semua Tie sudah punya Point. Kosongkan salah satu Tie untuk memilih Point baru.";
        } else {
            pickHelp = $"Klik titik kabel di Scene view. Titik akan masuk ke Tie {nextSlot + 1}.";
        }

        EditorGUILayout.HelpBox(pickHelp, MessageType.Info);
    }

    // Bagian baru: membuat GameObject Tie langsung dari Point kabel, tanpa perlu
    // menyiapkan anak Tie Root lalu Auto Pasangkan secara manual.
    private void DrawCreateTieSection(PhysicsCable cable, bool hasTieRoot) {
        EditorGUILayout.LabelField("Buat Tie Baru", EditorStyles.boldLabel);

        bool canCreate = !Application.isPlaying && cable != null && cable.PointCount >= 3 && hasTieRoot;
        bool hasTiedPose = !Application.isPlaying && cable != null && cable.PointCount >= 3 &&
                           _tiedPoseProp.arraySize == cable.PointCount;

        using (new EditorGUI.DisabledScope(!canCreate)) {
            bool createMode = EditorGUILayout.ToggleLeft(
                "Mode buat Tie (klik kiri Point kabel di Scene view)", _mode == SceneMode.CreateTie);

            if (createMode != (_mode == SceneMode.CreateTie)) {
                _mode = createMode ? SceneMode.CreateTie : SceneMode.None;
            }

            using (new EditorGUILayout.HorizontalScope()) {
                if (GUILayout.Button("Buat Tie untuk Semua Point Interior", GUILayout.Height(26))) {
                    RunAction(() => CreateTiesForInteriorPoints(cable, null, "Buat Tie Semua Point"));
                }

                using (new EditorGUI.DisabledScope(!hasTiedPose)) {
                    if (GUILayout.Button("Buat Tie dari Tied Pose", GUILayout.Height(26))) {
                        RunAction(() => CreateTiesFromTiedPose(cable));
                    }
                }
            }
        }

        string help;

        if (Application.isPlaying) {
            help = "Tie hanya bisa dibuat saat mode Edit.";
        } else if (cable == null) {
            help = "Isi Cable dulu sebelum membuat Tie.";
        } else if (!hasTieRoot) {
            help = "Isi Tie Root dulu (mis. Tray/TiePowerCable). Tie baru akan dibuat sebagai anak Tie Root.";
        } else if (_mode == SceneMode.CreateTie) {
            help = "Klik Point kabel di Scene view: Tie baru dibuat di posisi Point itu dan langsung dipasangkan. " +
                   "Point yang sudah punya Tie ditandai hijau. Matikan toggle ini untuk berhenti membuat Tie.";
        } else {
            help = "Aktifkan 'Mode buat Tie' lalu klik Point kabel satu per satu, atau pakai tombol di atas " +
                   "untuk membuat Tie untuk semua Point interior sekaligus. 'Buat Tie dari Tied Pose' menaruh Tie " +
                   "di posisi Tied Pose yang sudah direkam (rekam dulu Tied Pose).";
        }

        EditorGUILayout.HelpBox(help, MessageType.Info);
    }

    // Terapkan perubahan field yang tertunda dulu, jalankan aksi, lalu sinkronkan
    // cache SerializedProperty dengan field yang diubah langsung oleh komponen.
    private void RunAction(Action action) {
        serializedObject.ApplyModifiedProperties();
        action();
        serializedObject.Update();
        Repaint();
        SceneView.RepaintAll();
    }

    private void OnSceneGUI() {
        serializedObject.Update();

        var cable = (PhysicsCable)_cableProp.objectReferenceValue;

        if (cable == null) {
            return;
        }

        Transform[] points = cable.GetPointsCached();

        if (points == null) {
            return;
        }

        HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

        Event e = Event.current;
        int hovered = e != null && e.type != EventType.Layout
            ? PointUnderMouse(points, e.mousePosition)
            : -1;

        // Label untuk setiap pasangan dan Tie yang belum terpasang.
        for (int i = 0; i < _tiesProp.arraySize; i++) {
            Transform tie = TieAt(i);
            Transform point = PointAt(i);

            if (tie != null) {
                Handles.color = point != null ? Color.green : Color.yellow;
                Handles.Label(tie.position + Vector3.up * 0.05f, $"Tie {i + 1}");
            }

            if (point != null) {
                if (tie != null) {
                    Handles.color = new Color(0.2f, 1f, 0.4f, 0.6f);
                    Handles.DrawLine(tie.position, point.position);
                }

                Handles.color = Color.green;
                Handles.Label(point.position, $"-> Tie {i + 1}");
            }
        }

        // Di mode buat Tie, tandai Point interior yang sudah punya Tie supaya tidak diklik ulang.
        if (_mode == SceneMode.CreateTie) {
            for (int i = 1; i < points.Length - 1; i++) {
                if (points[i] != null && FindTieIndexForPoint(points[i]) >= 0) {
                    Handles.color = new Color(0.2f, 1f, 0.4f, 0.9f);
                    Handles.DrawSolidDisc(points[i].position, Vector3.up, 0.012f);
                }
            }
        }

        // Sorot Point yang sedang di bawah kursor.
        if (hovered >= 0 && hovered < points.Length && points[hovered] != null) {
            Handles.color = Color.cyan;
            Handles.DrawWireDisc(points[hovered].position, Vector3.up, 0.03f);
            string hoverLabel = _mode == SceneMode.CreateTie
                ? $"Point {hovered} -> buat Tie"
                : $"Point {hovered}";
            Handles.Label(points[hovered].position + Vector3.up * 0.05f, hoverLabel);
        }

        bool click = e != null && e.type == EventType.MouseDown && e.button == 0;

        if (click && _mode == SceneMode.CreateTie) {
            e.Use();
            int pointIndex = PointUnderMouse(points, e.mousePosition);

            if (pointIndex >= 0) {
                CreateTieAtPoint(cable, points, pointIndex);
            }

            SceneView.RepaintAll();
            return;
        }

        bool wantPick = click && (_mode == SceneMode.PickPoint || e.shift);

        if (wantPick) {
            int pointIndex = PointUnderMouse(points, e.mousePosition);
            int slot = FirstEmptySlot();

            if (pointIndex >= 0 && slot >= 0) {
                Undo.RecordObject(target, "Pick Tie Point");
                SetPoint(slot, points[pointIndex]);
                serializedObject.ApplyModifiedProperties();

                e.Use();
                SceneView.RepaintAll();
                return;
            }

            if (pointIndex >= 0) {
                Debug.LogWarning(
                    "[CableTidy] Semua Tie sudah punya Point. Kosongkan salah satu Tie terlebih dahulu.", target);
            }
        }

        serializedObject.ApplyModifiedProperties();
    }

    private void ImportFromRoot() {
        var root = (Transform)_tieRootProp.objectReferenceValue;

        if (root == null) {
            return;
        }

        // Simpan pasangan yang sudah ada, supaya tidak hilang saat import ulang.
        var existing = new Dictionary<Transform, Transform>();

        for (int i = 0; i < _tiesProp.arraySize; i++) {
            Transform tie = TieAt(i);
            Transform point = PointAt(i);

            if (tie != null && point != null) {
                existing[tie] = point;
            }
        }

        Undo.RecordObject(target, "Import Ties");

        _tiesProp.arraySize = root.childCount;

        for (int i = 0; i < root.childCount; i++) {
            Transform tie = root.GetChild(i);
            SerializedProperty el = _tiesProp.GetArrayElementAtIndex(i);

            el.FindPropertyRelative("tie").objectReferenceValue = tie;
            el.FindPropertyRelative("point").objectReferenceValue =
                existing.TryGetValue(tie, out Transform pt) ? pt : null;
        }

        serializedObject.ApplyModifiedProperties();
        Debug.Log($"[CableTidy] {root.childCount} Tie diimpor dari '{root.name}'.", target);
    }

    private void AutoPair() {
        var cable = (PhysicsCable)_cableProp.objectReferenceValue;

        if (cable == null) {
            Debug.LogError("[CableTidy] Isi Cable dulu.", target);
            return;
        }

        Transform[] points = cable.GetPointsCached();

        if (points == null || points.Length < 2) {
            Debug.LogWarning("[CableTidy] Kabel minimal punya 2 Point.", target);
            return;
        }

        int tieCount = _tiesProp.arraySize;

        if (tieCount == 0) {
            Debug.LogWarning("[CableTidy] Daftar Tie masih kosong. Isi dari Tie Root dulu.", target);
            return;
        }

        float maxDistance = _maxPairDistanceProp.floatValue;
        var usedTie = new bool[tieCount];
        var usedPoint = new bool[points.Length];
        int kept = 0;

        Undo.RecordObject(target, "Auto Pair Ties");

        // Pertahankan pasangan manual yang masih valid.
        for (int ti = 0; ti < tieCount; ti++) {
            Transform tie = TieAt(ti);
            Transform point = PointAt(ti);

            if (tie == null || point == null) {
                continue;
            }

            int pi = Array.IndexOf(points, point);

            if (pi < 0 || usedTie[ti] || usedPoint[pi]) {
                SetPoint(ti, null);
                continue;
            }

            usedTie[ti] = true;
            usedPoint[pi] = true;
            kept++;
        }

        // Kumpulkan semua pasangan yang cukup dekat, lalu pasangkan dari yang paling dekat.
        var candidates = new List<(float d, int ti, int pi)>();

        for (int ti = 0; ti < tieCount; ti++) {
            if (usedTie[ti]) {
                continue;
            }

            Transform tie = TieAt(ti);

            if (tie == null) {
                continue;
            }

            for (int pi = 0; pi < points.Length; pi++) {
                if (points[pi] == null || usedPoint[pi]) {
                    continue;
                }

                float d = Vector3.Distance(tie.position, points[pi].position);

                if (d <= maxDistance) {
                    candidates.Add((d, ti, pi));
                }
            }
        }

        candidates.Sort((a, b) => a.d.CompareTo(b.d));

        int added = 0;

        foreach (var c in candidates) {
            if (usedTie[c.ti] || usedPoint[c.pi]) {
                continue;
            }

            usedTie[c.ti] = true;
            usedPoint[c.pi] = true;
            SetPoint(c.ti, points[c.pi]);
            added++;
        }

        serializedObject.ApplyModifiedProperties();

        int paired = usedTie.Count(x => x);
        Debug.Log($"[CableTidy] Auto Pasangkan: {added} Tie baru, {kept} pasangan manual dipertahankan, " +
                  $"{paired} dari {tieCount} Tie terpasang. Sisanya pakai Shift+klik di Scene view.", target);
    }

    private void ClearPoints() {
        Undo.RecordObject(target, "Clear Tie Points");

        for (int i = 0; i < _tiesProp.arraySize; i++) {
            SetPoint(i, null);
        }

        serializedObject.ApplyModifiedProperties();
    }

    // ------------------------------------------------------------------
    // Membuat Tie baru dari Point kabel
    // ------------------------------------------------------------------

    // Membuat satu Tie di posisi Point yang diklik (mode Scene view) lalu memasangkannya.
    private bool CreateTieAtPoint(PhysicsCable cable, Transform[] points, int pointIndex) {
        var root = (Transform)_tieRootProp.objectReferenceValue;

        if (root == null) {
            Debug.LogWarning("[CableTidy] Isi Tie Root dulu sebelum membuat Tie.", target);
            return false;
        }

        if (points == null || pointIndex <= 0 || pointIndex >= points.Length - 1) {
            Debug.LogWarning("[CableTidy] Point ujung tidak bisa dijadikan Tie. Pilih Point interior (bukan ujung kabel).", target);
            return false;
        }

        Transform point = points[pointIndex];

        if (point == null) {
            return false;
        }

        int existing = FindTieIndexForPoint(point);

        if (existing >= 0) {
            Debug.LogWarning($"[CableTidy] Point {pointIndex} sudah punya Tie (Tie {existing + 1}).", target);
            return false;
        }

        serializedObject.ApplyModifiedProperties();

        const string label = "Buat Tie";
        Vector3 worldPosition = point.position - _tieOffsetProp.vector3Value;

        Undo.RecordObject(target, label);
        Transform tie = CreateTieObject(root, point, worldPosition, label);
        AppendTieSpot(point, tie);
        serializedObject.ApplyModifiedProperties();
        serializedObject.Update();
        Repaint();

        Debug.Log($"[CableTidy] Tie '{tie.name}' dibuat untuk Point {pointIndex}.", target);
        return true;
    }

    // Membuat Tie untuk semua Point interior yang belum punya Tie.
    // worldPosition = null: pakai posisi Point saat ini di scene.
    private void CreateTiesForInteriorPoints(PhysicsCable cable, Func<int, Vector3> worldPosition, string label) {
        var root = (Transform)_tieRootProp.objectReferenceValue;
        Transform[] points = cable != null ? cable.GetPointsCached() : null;

        if (root == null) {
            Debug.LogWarning("[CableTidy] Isi Tie Root dulu sebelum membuat Tie.", target);
            return;
        }

        if (points == null || points.Length < 3) {
            Debug.LogWarning("[CableTidy] Kabel minimal punya 3 Point supaya ada Point interior yang bisa diikat.", target);
            return;
        }

        Vector3 offset = _tieOffsetProp.vector3Value;

        serializedObject.ApplyModifiedProperties();

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(label);
        Undo.RecordObject(target, label);

        int created = 0;
        int skipped = 0;

        for (int i = 1; i < points.Length - 1; i++) {
            Transform point = points[i];

            if (point == null) {
                continue;
            }

            if (FindTieIndexForPoint(point) >= 0) {
                skipped++;
                continue;
            }

            Vector3 desired = worldPosition != null ? worldPosition(i) : point.position;
            Transform tie = CreateTieObject(root, point, desired - offset, label);
            AppendTieSpot(point, tie);
            created++;
        }

        serializedObject.ApplyModifiedProperties();
        Undo.CollapseUndoOperations(undoGroup);
        serializedObject.Update();

        Debug.Log($"[CableTidy] {label}: {created} Tie dibuat, {skipped} Point sudah punya Tie.", target);
    }

    // Membuat Tie di posisi Tied Pose yang sudah direkam, untuk semua Point interior yang belum punya Tie.
    private void CreateTiesFromTiedPose(PhysicsCable cable) {
        Transform[] points = cable.GetPointsCached();
        int poseCount = _tiedPoseProp.arraySize;

        if (points == null || points.Length < 3 || poseCount != points.Length) {
            Debug.LogWarning("[CableTidy] Rekam Tied Pose dulu (jumlah posisi harus sama dengan jumlah Point).", target);
            return;
        }

        var pose = new Vector3[poseCount];

        for (int i = 0; i < poseCount; i++) {
            pose[i] = cable.transform.TransformPoint(
                _tiedPoseProp.GetArrayElementAtIndex(i).vector3Value);
        }

        CreateTiesForInteriorPoints(cable, i => pose[i], "Buat Tie dari Tied Pose");
    }

    private Transform CreateTieObject(Transform root, Transform point, Vector3 worldPosition, string undoLabel) {
        string baseName = "Tie_" + point.name;
        string tieName = baseName;
        int suffix = 2;

        while (root.Find(tieName) != null) {
            tieName = baseName + "_" + suffix;
            suffix++;
        }

        var go = new GameObject(tieName);
        go.transform.SetParent(root, true);
        go.transform.position = worldPosition;
        go.transform.rotation = Quaternion.identity;
        Undo.RegisterCreatedObjectUndo(go, undoLabel);
        return go.transform;
    }

    private void AppendTieSpot(Transform point, Transform tie) {
        int index = _tiesProp.arraySize;
        _tiesProp.arraySize = index + 1;
        SerializedProperty element = _tiesProp.GetArrayElementAtIndex(index);
        element.FindPropertyRelative("point").objectReferenceValue = point;
        element.FindPropertyRelative("tie").objectReferenceValue = tie;
    }

    private int FindTieIndexForPoint(Transform point) {
        if (point == null) {
            return -1;
        }

        for (int i = 0; i < _tiesProp.arraySize; i++) {
            if (PointAt(i) == point) {
                return i;
            }
        }

        return -1;
    }

    private Transform TieAt(int index) {
        return (Transform)_tiesProp.GetArrayElementAtIndex(index)
            .FindPropertyRelative("tie").objectReferenceValue;
    }

    private Transform PointAt(int index) {
        return (Transform)_tiesProp.GetArrayElementAtIndex(index)
            .FindPropertyRelative("point").objectReferenceValue;
    }

    private void SetPoint(int index, Transform point) {
        _tiesProp.GetArrayElementAtIndex(index)
            .FindPropertyRelative("point").objectReferenceValue = point;
    }

    private int FirstEmptySlot() {
        for (int i = 0; i < _tiesProp.arraySize; i++) {
            if (PointAt(i) == null && TieAt(i) != null) {
                return i;
            }
        }

        return -1;
    }

    private int CountEmpty() {
        int count = 0;

        for (int i = 0; i < _tiesProp.arraySize; i++) {
            if (PointAt(i) == null && TieAt(i) != null) {
                count++;
            }
        }

        return count;
    }

    private int CountValidTies(PhysicsCable cable) {
        if (cable == null) {
            return 0;
        }

        int count = 0;

        for (int i = 0; i < _tiesProp.arraySize; i++) {
            Transform tie = TieAt(i);
            Transform point = PointAt(i);

            if (tie != null && point != null && cable.FindPointIndex(point) >= 0) {
                count++;
            }
        }

        return count;
    }

    private bool HasDuplicatePoints(PhysicsCable cable) {
        if (cable == null) {
            return false;
        }

        var seen = new HashSet<Transform>();

        for (int i = 0; i < _tiesProp.arraySize; i++) {
            Transform point = PointAt(i);

            if (point == null || cable.FindPointIndex(point) < 0) {
                continue;
            }

            if (!seen.Add(point)) {
                return true;
            }
        }

        return false;
    }

    private bool HasDuplicateTies() {
        var seen = new HashSet<Transform>();

        for (int i = 0; i < _tiesProp.arraySize; i++) {
            Transform tie = TieAt(i);

            if (tie == null) {
                continue;
            }

            if (!seen.Add(tie)) {
                return true;
            }
        }

        return false;
    }

    // Mencari Point yang paling dekat dengan kursor di layar, dalam radius tertentu.
    private static int PointUnderMouse(Transform[] points, Vector2 mouse) {
        int best = -1;
        float bestDistance = PickRadiusPixels;

        for (int i = 0; i < points.Length; i++) {
            if (points[i] == null) {
                continue;
            }

            Vector2 screen = HandleUtility.WorldToGUIPoint(points[i].position);
            float d = Vector2.Distance(screen, mouse);

            if (d < bestDistance) {
                bestDistance = d;
                best = i;
            }
        }

        return best;
    }
}
