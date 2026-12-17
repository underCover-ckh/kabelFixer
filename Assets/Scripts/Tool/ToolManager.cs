using System;
using UnityEngine;

public class ToolManager : MonoBehaviour
{
    
    public static ToolManager Instance { get; private set; }


    [SerializeField] private ToolsSO toolsSO;

    public ToolsSO ToolsSO => toolsSO;
}
