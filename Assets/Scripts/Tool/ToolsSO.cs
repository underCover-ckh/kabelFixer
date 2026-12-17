using UnityEditor;
using UnityEngine;

[CreateAssetMenu()]
public class ToolsSO : ScriptableObject
{

    [SerializeField] private string toolName;
    [SerializeField] private int toolID;
    [SerializeField] private GameObject toolPrefab;

    public string ToolName => toolName;
    public int ToolID => toolID;
    public GameObject ToolPrefab => toolPrefab;

}
