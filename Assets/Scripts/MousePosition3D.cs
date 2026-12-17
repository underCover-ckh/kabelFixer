using UnityEngine;

public class MousePosition3D : MonoBehaviour {
    [SerializeField] private Camera mainCamera;
    [SerializeField] private LayerMask hitLayers;
    [SerializeField] private Transform rackCenter;   // Pusat rak sebagai acuan
    [SerializeField] private float maxOffset = 2f;   // Jarak maksimal dari pusat rak

    private void Update() {
        Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);

        if (Physics.Raycast(ray, out RaycastHit hit, 1000f, hitLayers)) {
            Vector3 target = hit.point;

            // Batasi target agar tidak terlalu jauh dari pusat rak
            if (rackCenter != null) {
                Vector3 offset = target - rackCenter.position;
                target = rackCenter.position + Vector3.ClampMagnitude(offset, maxOffset);
            }

            transform.position = target;
        }
    }

    public Vector3 GetMousePosition() => transform.position;
}