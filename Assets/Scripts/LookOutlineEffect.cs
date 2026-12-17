using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Membuat outline di sekitar objek yang sedang dilihat dengan teknik inverted hull:
// mesh objek diduplikasi sebagai child transparan lalu didorong keluar sepanjang
// normalnya oleh shader (Cull Front, ZTest LEqual, ZWrite Off).
// Mesh asli tidak diubah, sehingga aman juga untuk mesh dengan Read/Write = Off.
public class LookOutlineEffect {
    private const string ShaderResourcePath = "Shaders/LookOutlineHull";
    private const string DuplicateName = "__LookOutline";

    private static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");
    private static readonly int OutlineWidthId = Shader.PropertyToID("_OutlineWidth");
    private static readonly int UseSmoothNormalId = Shader.PropertyToID("_UseSmoothNormal");

    private struct OutlineMeshInfo {
        public Mesh mesh;
        public bool smoothNormals;
    }

    private static readonly Dictionary<Mesh, OutlineMeshInfo> MeshCache = new Dictionary<Mesh, OutlineMeshInfo>();
    private static Shader cachedShader;

    private readonly List<GameObject> duplicates = new List<GameObject>();
    private Material material;

    private LookOutlineEffect() { }

    public static LookOutlineEffect Show(GameObject target, Color color, float width) {
        if (target == null) {
            return null;
        }

        Shader shader = ResolveShader();

        if (shader == null) {
            Debug.LogWarning("[LookOutline] Shader outline tidak ditemukan di Resources/Shaders/LookOutlineHull.");
            return null;
        }

        LookOutlineEffect effect = new LookOutlineEffect();
        effect.material = new Material(shader) { name = "LookOutline (Instance)" };
        effect.material.SetColor(OutlineColorId, color);
        effect.material.SetFloat(OutlineWidthId, Mathf.Max(0f, width));
        effect.material.renderQueue = (int)RenderQueue.Transparent + 50;

        MaterialPropertyBlock block = new MaterialPropertyBlock();
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(false);

        foreach (Renderer source in renderers) {
            if (source == null || !source.enabled) {
                continue;
            }

            Mesh mesh;

            if (source is MeshRenderer meshRenderer) {
                MeshFilter filter = meshRenderer.GetComponent<MeshFilter>();

                if (filter == null || filter.sharedMesh == null) {
                    continue;
                }

                mesh = filter.sharedMesh;
            } else {
                // SkinnedMeshRenderer / LineRenderer / ParticleSystem tidak diduplikasi:
                // mesh skin mengikuti bones dan bukan mesh statis yang bisa disalin aman.
                continue;
            }

            OutlineMeshInfo info = GetOrCreateOutlineMesh(mesh);

            if (info.mesh == null) {
                continue;
            }

            GameObject duplicate = new GameObject(DuplicateName, typeof(MeshFilter), typeof(MeshRenderer));
            duplicate.layer = source.gameObject.layer;

            Transform dupTransform = duplicate.transform;
            dupTransform.SetParent(source.transform, false);
            dupTransform.localPosition = Vector3.zero;
            dupTransform.localRotation = Quaternion.identity;
            dupTransform.localScale = Vector3.one;

            duplicate.GetComponent<MeshFilter>().sharedMesh = info.mesh;

            MeshRenderer dupRenderer = duplicate.GetComponent<MeshRenderer>();
            int materialCount = Mathf.Max(1, info.mesh.subMeshCount);
            Material[] materials = new Material[materialCount];

            for (int i = 0; i < materialCount; i++) {
                materials[i] = effect.material;
            }

            dupRenderer.sharedMaterials = materials;

            // Outline tidak ikut menghasilkan bayangan atau menerima pencahayaan.
            dupRenderer.shadowCastingMode = ShadowCastingMode.Off;
            dupRenderer.receiveShadows = false;
            dupRenderer.lightProbeUsage = LightProbeUsage.Off;
            dupRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            block.Clear();
            block.SetFloat(UseSmoothNormalId, info.smoothNormals ? 1f : 0f);
            dupRenderer.SetPropertyBlock(block);

            effect.duplicates.Add(duplicate);
        }

        if (effect.duplicates.Count == 0) {
            effect.Hide();
            return null;
        }

        return effect;
    }

    /// <summary>Hapus semua duplikat outline dan material miliknya.</summary>
    public void Hide() {
        foreach (GameObject duplicate in duplicates) {
            if (duplicate != null) {
                Object.Destroy(duplicate);
            }
        }

        duplicates.Clear();

        if (material != null) {
            Object.Destroy(material);
            material = null;
        }
    }

    private static Shader ResolveShader() {
        if (cachedShader != null) {
            return cachedShader;
        }

        cachedShader = Resources.Load<Shader>(ShaderResourcePath);

        if (cachedShader == null) {
            cachedShader = Shader.Find("Hidden/KabelFixer/LookOutlineHull");
        }

        return cachedShader;
    }

    // Mengembalikan mesh untuk hull outline. Jika mesh bisa dibaca, dibuat salinan
    // yang normalnya dihaluskan (disimpan di UV3) supaya sudut tajam tidak bocor.
    private static OutlineMeshInfo GetOrCreateOutlineMesh(Mesh source) {
        if (source == null) {
            return default;
        }

        if (MeshCache.TryGetValue(source, out OutlineMeshInfo cached)) {
            if (cached.mesh != null) {
                return cached;
            }

            MeshCache.Remove(source);
        }

        OutlineMeshInfo info;

        if (!source.isReadable) {
            info = new OutlineMeshInfo { mesh = source, smoothNormals = false };
            MeshCache[source] = info;
            return info;
        }

        Mesh copy = Object.Instantiate(source);
        copy.name = source.name + " (LookOutline)";

        Vector3[] vertices = source.vertices;
        Vector3[] normals = source.normals;

        if (vertices != null && vertices.Length > 0 && normals != null && normals.Length == vertices.Length) {
            Vector3[] smooth = BuildSmoothNormals(vertices, normals);
            copy.SetUVs(3, new List<Vector3>(smooth));
            info = new OutlineMeshInfo { mesh = copy, smoothNormals = true };
        } else {
            info = new OutlineMeshInfo { mesh = copy, smoothNormals = false };
        }

        MeshCache[source] = info;
        return info;
    }

    private static Vector3[] BuildSmoothNormals(Vector3[] vertices, Vector3[] normals) {
        Vector3[] smooth = new Vector3[normals.Length];
        System.Array.Copy(normals, smooth, normals.Length);

        var groups = new Dictionary<Vector3, List<int>>(vertices.Length);

        for (int i = 0; i < vertices.Length; i++) {
            // Kuantisasi posisi supaya vertex yang terpecah karena beda normal/UV
            // tetap dianggap satu titik sudut yang sama.
            Vector3 key = new Vector3(
                Mathf.Round(vertices[i].x * 10000f),
                Mathf.Round(vertices[i].y * 10000f),
                Mathf.Round(vertices[i].z * 10000f));

            if (!groups.TryGetValue(key, out List<int> list)) {
                list = new List<int>(4);
                groups[key] = list;
            }

            list.Add(i);
        }

        foreach (KeyValuePair<Vector3, List<int>> pair in groups) {
            List<int> indices = pair.Value;

            if (indices.Count < 2) {
                continue;
            }

            Vector3 sum = Vector3.zero;

            for (int i = 0; i < indices.Count; i++) {
                sum += normals[indices[i]];
            }

            if (sum.sqrMagnitude < 0.0000001f) {
                continue;
            }

            Vector3 average = sum.normalized;

            for (int i = 0; i < indices.Count; i++) {
                smooth[indices[i]] = average;
            }
        }

        return smooth;
    }
}
