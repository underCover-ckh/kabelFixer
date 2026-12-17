using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace CablePhysics.Editor {
    public static class CableResampler {
        // Jumlah segmen untuk mode Resample. Jumlah Point = TargetSegments + 1.
        private const int TargetSegments = 40;

        [MenuItem("Tools/Cable/Insert Midpoints (x2 points)")]
        public static void InsertMidpoints() {
            if (!TryGetRoot(out PhysicsCable cable, out Transform root)) {
                return;
            }

            var positions = new List<Vector3>();
            int count = root.childCount;

            for (int i = 0; i < count - 1; i++) {
                Vector3 a = root.GetChild(i).position;
                Vector3 b = root.GetChild(i + 1).position;
                positions.Add(a);
                positions.Add((a + b) * 0.5f);
            }

            positions.Add(root.GetChild(count - 1).position);
            Rebuild(cable, root, positions);
        }

        [MenuItem("Tools/Cable/Resample To N Segments")]
        public static void Resample() {
            if (!TryGetRoot(out PhysicsCable cable, out Transform root)) {
                return;
            }

            Rebuild(cable, root, SampleByArcLength(root, TargetSegments));
        }

        [MenuItem("Tools/Cable/Dense/60 Segments")]
        public static void Resample60() { ResampleTo(60); }

        [MenuItem("Tools/Cable/Dense/120 Segments")]
        public static void Resample120() { ResampleTo(120); }

        [MenuItem("Tools/Cable/Dense/200 Segments")]
        public static void Resample200() { ResampleTo(200); }

        private static void ResampleTo(int segments) {
            if (!TryGetRoot(out PhysicsCable cable, out Transform root)) {
                return;
            }

            Rebuild(cable, root, SampleByArcLength(root, segments));

            float spacing = cable.FixedLength / segments;
            Debug.Log($"[CableResampler] {segments} segmen, jarak antar-Point sekitar {spacing:F3} m.", cable);
        }

        private static bool TryGetRoot(out PhysicsCable cable, out Transform root) {
            cable = Selection.activeGameObject != null
                ? Selection.activeGameObject.GetComponent<PhysicsCable>()
                : null;
            root = null;

            if (cable == null) {
                Debug.LogError("[CableResampler] Pilih GameObject yang memiliki PhysicsCable.");
                return false;
            }

            root = cable.transform.Find("Points");

            if (root == null || root.childCount < 2) {
                Debug.LogError("[CableResampler] Points harus memiliki minimal 2 child.");
                return false;
            }

            return true;
        }

        private static List<Vector3> SampleByArcLength(Transform root, int segments) {
            int n = root.childCount;
            var pts = new Vector3[n];

            for (int i = 0; i < n; i++) {
                pts[i] = root.GetChild(i).position;
            }

            float total = 0f;

            for (int i = 0; i < n - 1; i++) {
                total += Vector3.Distance(pts[i], pts[i + 1]);
            }

            var result = new List<Vector3>(segments + 1);
            int seg = 0;
            float acc = 0f;

            for (int k = 0; k <= segments; k++) {
                float target = total * k / segments;

                while (seg < n - 2 && acc + Vector3.Distance(pts[seg], pts[seg + 1]) < target) {
                    acc += Vector3.Distance(pts[seg], pts[seg + 1]);
                    seg++;
                }

                float segLength = Vector3.Distance(pts[seg], pts[seg + 1]);
                float t = segLength > 0f ? (target - acc) / segLength : 0f;
                result.Add(Vector3.Lerp(pts[seg], pts[seg + 1], Mathf.Clamp01(t)));
            }

            return result;
        }

        private static void Rebuild(PhysicsCable cable, Transform root, IList<Vector3> positions) {
            Undo.RegisterFullObjectHierarchyUndo(root.gameObject, "Rebuild Cable Points");

            int needed = positions.Count;

            // Ambil referensi sebelum Point diubah: collider dan scale dari Point tengah yang sudah ada.
            Transform reference = root.childCount > 2 ? root.GetChild(1) : root.GetChild(0);
            Vector3 referenceScale = reference.localScale;
            SphereCollider referenceCollider = reference.GetComponent<SphereCollider>();

            // Hapus Point tengah yang berlebih. Ujung End selalu dipertahankan.
            while (root.childCount > needed) {
                Undo.DestroyObjectImmediate(root.GetChild(root.childCount - 2).gameObject);
            }

            // Tambah Point tengah yang kurang, dengan scale yang sama dan diletakkan sebelum End.
            while (root.childCount < needed) {
                var go = new GameObject("Point_tmp");
                Undo.RegisterCreatedObjectUndo(go, "Create Cable Point");
                go.transform.SetParent(root, false);
                go.transform.localScale = referenceScale;
                go.transform.SetSiblingIndex(root.childCount - 2);
            }

            for (int i = 0; i < needed; i++) {
                Transform p = root.GetChild(i);

                Undo.RecordObject(p, "Move Cable Point");
                p.position = positions[i];

                if (i == 0) {
                    p.name = "Point_00_Start";
                } else if (i == needed - 1) {
                    p.name = $"Point_{i:00}_End";
                } else {
                    p.name = $"Point_{i:00}";
                    EnsureCollider(p, referenceCollider);
                }
            }

            cable.CaptureFixedLength();
            EditorUtility.SetDirty(root.gameObject);
            Debug.Log($"[CableResampler] Total Point sekarang: {root.childCount}.", cable);
        }

        // Pastikan Point tengah punya SphereCollider dengan pengaturan yang sama dengan referensi.
        private static void EnsureCollider(Transform point, SphereCollider reference) {
            if (!point.TryGetComponent(out SphereCollider col)) {
                col = Undo.AddComponent<SphereCollider>(point.gameObject);
            }

            col.isTrigger = false;

            if (reference != null) {
                col.radius = reference.radius;
                col.center = reference.center;
                col.sharedMaterial = reference.sharedMaterial;
            } else {
                col.radius = 0.5f; // default SphereCollider, sesuai scale 0.1 pada Point kamu
            }
        }
    }
}