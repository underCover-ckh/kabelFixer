using UnityEngine;

[DisallowMultipleComponent]
public class Tool : MonoBehaviour, IInteractable {

    [SerializeField] private GameObject toolObject;

    [SerializeField] private ToolsSO _toolsSO;

    private Collider collider;
    private Rigidbody rigid;

    private void Start() {
        collider = toolObject.GetComponent<Collider>();
        rigid = GetComponent<Rigidbody>();
    }

    public void Interact() {
        if (_toolsSO == null) {
            Debug.LogWarning("[Tool] _toolsSO belum di-assign!", this);
            return;
        }

        PlayerInteract player = PlayerInteract.Instance != null
            ? PlayerInteract.Instance
            : FindFirstObjectByType<PlayerInteract>();

        if (player == null) {
            Debug.LogWarning("[Tool] PlayerInteract tidak ditemukan di scene!", this);
            return;
        }

        if (player.AddToolToInventory(_toolsSO)) {
            Destroy(gameObject);
        }
    }
}