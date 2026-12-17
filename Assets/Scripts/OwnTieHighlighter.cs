using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// Pasang di GameObject yang sama dengan OwnTieDrag.
// Highlight mati secara default: titik hanya ditandai saat mouse mengarah ke
// titik tersebut (putih), saat sedang dipegang (merah), dan titik pasangannya
// (Tied Point) ditandai hijau.
public class OwnTieHighlighter : MonoBehaviour {
    [SerializeField] private OwnTieDrag drag;

    [Header("Ukuran")]
    [SerializeField, Min(0.001f)] private float pointMarkerSize = 0.02f;
    [SerializeField, Min(0.001f)] private float targetMarkerSize = 0.035f;

    [Header("Warna")]
    [SerializeField] private Color hoverColor = Color.white;                    // disorot kursor
    [SerializeField] private Color dragColor = new Color(1f, 0.25f, 0.2f);      // sedang dipegang
    [SerializeField] private Color targetColor = new Color(0.2f, 1f, 0.35f);    // Tied Point pasangan
    [SerializeField] private Color snapReadyColor = new Color(0.6f, 1f, 0.6f);  // cukup dekat untuk snap

    private Material _hoverMat, _dragMat, _targetMat, _snapReadyMat;
    private readonly List<GameObject> _pointPool = new List<GameObject>();
    private readonly List<GameObject> _targetPool = new List<GameObject>();

    private void Awake() {
        if (drag == null) {
            drag = GetComponent<OwnTieDrag>();
        }

        _hoverMat = MakeMat(hoverColor);
        _dragMat = MakeMat(dragColor);
        _targetMat = MakeMat(targetColor);
        _snapReadyMat = MakeMat(snapReadyColor);
    }

    private void OnDisable() {
        HideAll();
    }

    private void OnDestroy() {
        DestroyMat(_hoverMat);
        DestroyMat(_dragMat);
        DestroyMat(_targetMat);
        DestroyMat(_snapReadyMat);
    }

    private void Update() {
        if (drag == null || Mouse.current == null) {
            HideAll();
            return;
        }

        Camera cam = drag.ActiveCamera;

        if (cam == null) {
            HideAll();
            return;
        }

        List<OwnTieDrag.Candidate> candidates = drag.GetCandidates();
        Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());

        bool dragging = drag.CurrentPoint != null;
        Transform focusPoint = dragging ? drag.CurrentPoint : FindNearest(candidates, ray);

        int pi = 0;
        int ti = 0;

        // Highlight mati secara default: hanya titik yang ditunjuk mouse (atau
        // sedang di-drag) yang diberi marker. Titik lain tidak ditampilkan.
        OwnTieDrag.Candidate? focus = focusPoint != null
            ? FindCandidate(candidates, focusPoint)
            : null;

        if (focus.HasValue) {
            Material pointMat = dragging ? _dragMat : _hoverMat;
            Place(NextMarker(_pointPool, ref pi), focus.Value.Point.position, pointMarkerSize, pointMat);

            // Tied Point pasangan dari titik yang sedang disorot atau dipegang.
            Vector3 target = focus.Value.Target;
            Material targetMat = _targetMat;

            if (dragging && drag.CurrentController != null) {
                float d = Vector3.Distance(focus.Value.Point.position, target);

                if (d <= drag.CurrentController.SnapRadius) {
                    targetMat = _snapReadyMat;
                }
            }

            Place(NextMarker(_targetPool, ref ti), target, targetMarkerSize, targetMat);
        }

        for (int i = pi; i < _pointPool.Count; i++) {
            _pointPool[i].SetActive(false);
        }

        for (int i = ti; i < _targetPool.Count; i++) {
            _targetPool[i].SetActive(false);
        }
    }

    // Titik terdekat ke garis pandang, dengan batas yang sama seperti saat memilih di OwnTieDrag.
    private Transform FindNearest(List<OwnTieDrag.Candidate> candidates, Ray ray) {
        float best = drag.PickRadius;
        Transform result = null;

        foreach (OwnTieDrag.Candidate c in candidates) {
            Vector3 to = c.Point.position - ray.origin;
            float along = Vector3.Dot(to, ray.direction);

            if (along < 0f || along > drag.PickMaxDistance) {
                continue;
            }

            float perp = Vector3.Cross(ray.direction, to).magnitude;

            if (perp < best) {
                best = perp;
                result = c.Point;
            }
        }

        return result;
    }

    private static OwnTieDrag.Candidate? FindCandidate(List<OwnTieDrag.Candidate> list, Transform point) {
        foreach (OwnTieDrag.Candidate c in list) {
            if (c.Point == point) {
                return c;
            }
        }

        return null;
    }

    // ------------------------------------------------------------
    // Marker sederhana: sphere dari primitive, dipakai ulang lewat pool
    // ------------------------------------------------------------

    private GameObject NextMarker(List<GameObject> pool, ref int index) {
        if (index < pool.Count) {
            GameObject existing = pool[index];
            index++;
            existing.SetActive(true);
            return existing;
        }

        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "OwnTieMarker";
        go.transform.SetParent(transform, false);

        Collider col = go.GetComponent<Collider>();

        if (col != null) {
            Destroy(col);
        }

        Renderer r = go.GetComponent<Renderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;

        pool.Add(go);
        index++;
        return go;
    }

    private static void Place(GameObject go, Vector3 position, float size, Material mat) {
        go.transform.position = position;
        go.transform.localScale = Vector3.one * size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
    }

    private void HideAll() {
        foreach (GameObject go in _pointPool) {
            if (go != null) go.SetActive(false);
        }

        foreach (GameObject go in _targetPool) {
            if (go != null) go.SetActive(false);
        }
    }

    // Shader URP lebih dulu, lalu cadangan Built-in.
    private static Material MakeMat(Color c) {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                     ?? Shader.Find("Unlit/Color")
                     ?? Shader.Find("Sprites/Default");

        var m = new Material(shader);
        m.color = c;
        return m;
    }

    private static void DestroyMat(Material m) {
        if (m != null) {
            Destroy(m);
        }
    }
}