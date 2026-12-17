using UnityEngine;

[CreateAssetMenu()]
public class PortTypeSO : ScriptableObject {
    [SerializeField] private string typeName;
    [SerializeField] private int typeID;
    [SerializeField] private GameObject plugPrefab;

    public string TypeName => typeName;
    public int TypeID => typeID;
    public GameObject PlugPrefab => plugPrefab;
    public int GetTypeID() => typeID;
}