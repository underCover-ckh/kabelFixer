using UnityEngine;

[DisallowMultipleComponent]
public class Plug : MonoBehaviour, IInteractable {
    [SerializeField] private PortTypeSO portType;
    [SerializeField] private GameObject grabPrefab;

    public PortTypeSO GetPortType() {
        return portType;
    }

    public GameObject GetGrabPrefab() {
        return grabPrefab != null ? grabPrefab : gameObject;
    }

    public void Interact() {
        Destroy(gameObject);
    }
}