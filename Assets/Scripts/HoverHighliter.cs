using UnityEngine;
using UnityEngine.InputSystem;

// Pasang di satu GameObject di scene (misalnya di Game Manager atau di RackServer).
// Objek yang berada di layer hoverMask dan ditunjuk kursor akan di-highlight.
public class HoverHighlighter : MonoBehaviour {
    [Tooltip("Kamera yang dipakai untuk raycast. Kosongkan untuk memakai Camera.main.")]
    [SerializeField] private Camera targetCamera;

    [Tooltip("Layer objek yang boleh di-highlight.")]
    [SerializeField] private LayerMask hoverMask = ~0;

    [SerializeField, Min(0.1f)] private float maxDistance = 10f;

    [Header("Highlight")]
    [Tooltip("Warna yang dicampur ke warna asli material.")]
    [SerializeField] private Color highlightColor = new Color(1f, 0.95f, 0.45f, 1f);

    [Tooltip("Seberapa kuat warna highlight (0 = tidak ada, 1 = penuh).")]
    [SerializeField, Range(0f, 1f)] private float strength = 0.35f;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"); // URP
    private static readonly int ColorId = Shader.PropertyToID("_Color");         // Built-in

    private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
    private GameObject _hovered;
    private Renderer[] _hoveredRenderers;

    public GameObject Hovered => _hovered;

    private void Update() {
        GameObject target = RaycastTarget();

        if (target == _hovered) {
            return;
        }

        ClearHighlight();

        _hovered = target;

        if (_hovered != null) {
            _hoveredRenderers = _hovered.GetComponentsInChildren<Renderer>();
            ApplyHighlight(_hoveredRenderers);
        }
    }

    private void OnDisable() {
        ClearHighlight();
    }

    private GameObject RaycastTarget() {
        Camera cam = targetCamera != null ? targetCamera : Camera.main;

        if (cam == null || Mouse.current == null) {
            return null;
        }

        Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());

        if (Physics.Raycast(ray, out RaycastHit hit, maxDistance, hoverMask, QueryTriggerInteraction.Ignore)) {
            return hit.collider.gameObject;
        }

        return null;
    }

    private void ApplyHighlight(Renderer[] renderers) {
        foreach (Renderer r in renderers) {
            if (r == null || r.sharedMaterial == null) {
                continue;
            }

            Material m = r.sharedMaterial;
            int id = m.HasProperty(BaseColorId) ? BaseColorId
                   : m.HasProperty(ColorId) ? ColorId
                   : -1;

            if (id < 0) {
                continue;
            }

            Color original = m.GetColor(id);

            r.GetPropertyBlock(_block);
            _block.SetColor(id, Color.Lerp(original, highlightColor, strength));
            r.SetPropertyBlock(_block);
        }
    }

    private void ClearHighlight() {
        if (_hoveredRenderers != null) {
            foreach (Renderer r in _hoveredRenderers) {
                if (r != null) {
                    r.SetPropertyBlock(null);
                }
            }
        }

        _hovered = null;
        _hoveredRenderers = null;
    }
}