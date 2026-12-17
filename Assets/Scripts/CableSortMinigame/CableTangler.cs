using UnityEngine;
using CablePhysics;
#if UNITY_EDITOR
using UnityEditor;
#endif

public class CableTangler : MonoBehaviour {
    [Header("Seed")]
    [Tooltip("Jika aktif, setiap Generate memakai seed baru sehingga pilinan berbeda.")]
    [SerializeField] private bool randomSeedEachRun = true;
    [SerializeField] private int seed = 0;

    [Header("Lilitan")]
    [Tooltip("Jumlah putaran helix per kabel.")]
    [SerializeField] private Vector2 loopsRange = new Vector2(1.5f, 3f);
    [Tooltip("Jari-jari putaran (meter).")]
    [SerializeField] private Vector2 loopRadiusRange = new Vector2(0.08f, 0.2f);

    [Header("Acak")]
    [Tooltip("Seberapa jauh titik boleh melenceng dari jalur helix.")]
    [SerializeField] private float wanderRadius = 0.12f;
    [Tooltip("Besar langkah gerak acak per titik.")]
    [SerializeField] private float wanderStep = 0.05f;

    [Header("Target")]
    [Tooltip("Kosongkan untuk memproses semua PhysicsCable di scene.")]
    [SerializeField] private PhysicsCable[] cables;

    [ContextMenu("Tangle Cables")]
    public void TangleCables() {
        if (randomSeedEachRun) {
            seed = Random.Range(int.MinValue, int.MaxValue);
        }

        Random.InitState(seed);

        PhysicsCable[] targets = (cables != null && cables.Length > 0)
            ? cables
            : FindObjectsByType<PhysicsCable>(FindObjectsSortMode.None);

        foreach (PhysicsCable cable in targets) {
            if (cable == null) {
                continue;
            }

            TangleCable(cable);
            ClearSavedLengths(cable);
        }

        Debug.Log($"[CableTangler] {targets.Length} kabel dipilin dengan seed {seed}.", this);
    }

    private void TangleCable(PhysicsCable cable) {
        Transform[] pts = cable.GetPointsCached();

        if (pts == null || pts.Length < 3) {
            return;
        }

        int n = pts.Length;
        Vector3 start = pts[0].position;
        Vector3 end = pts[n - 1].position;

        Vector3 axis = end - start;
        if (axis.sqrMagnitude < 1e-6f) {
            axis = Vector3.up;
        }

        Vector3 dir = axis.normalized;
        Vector3 u = Vector3.Cross(dir, Vector3.up);
        if (u.sqrMagnitude < 1e-4f) {
            u = Vector3.Cross(dir, Vector3.right);
        }
        u.Normalize();
        Vector3 v = Vector3.Cross(dir, u);

        float loops = Random.Range(loopsRange.x, loopsRange.y);
        float radius = Random.Range(loopRadiusRange.x, loopRadiusRange.y);
        float phase = Random.value * Mathf.PI * 2f;

        Vector3 walk = Vector3.zero;

        for (int i = 1; i < n - 1; i++) {
            float t = i / (float)(n - 1);

            walk += Random.insideUnitSphere * wanderStep;
            walk = Vector3.ClampMagnitude(walk, wanderRadius);

            float angle = t * loops * Mathf.PI * 2f + phase;

            // Envelope membuat lilitan melemah di ujung agar tetap menempel ke plug.
            float envelope = Mathf.Sin(Mathf.PI * t);

            Vector3 loop = (u * Mathf.Cos(angle) + v * Mathf.Sin(angle)) * radius * envelope;
            Vector3 position = Vector3.Lerp(start, end, t) + loop + walk * envelope;

            pts[i].position = position;
        }
    }

    // Jika kabel pernah di-Capture Fixed Length, panjang lama akan menarik kabel kembali
    // ke bentuk awal. Panjang dihapus agar fisika menghitung ulang dari lilitan baru.
    private void ClearSavedLengths(PhysicsCable cable) {
#if UNITY_EDITOR
        var so = new SerializedObject(cable);
        SerializedProperty prop = so.FindProperty("_savedLengths");

        if (prop != null) {
            prop.ClearArray();
            so.ApplyModifiedPropertiesWithoutUndo();
        }
#endif
    }
}