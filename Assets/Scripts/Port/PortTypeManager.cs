using System.Collections.Generic;
using UnityEngine;

public class PortTypeManager : MonoBehaviour {
    public static PortTypeManager Instance { get; private set; }

    [SerializeField] private List<PortTypeSO> validPortTypes;

    private void Awake() {
        Instance = this;
    }

    public bool AreTypesCompatible(PortTypeSO socketType, PortTypeSO plugType) {
        if (socketType == null || plugType == null) return false;
        return socketType.GetTypeID() == plugType.GetTypeID();
    }

    public bool IsPlugCompatibleWithCable(PortTypeSO cablePortType, PortTypeSO plugType) {
        return AreTypesCompatible(cablePortType, plugType);
    }

    public bool IsPlugCompatibleWithSocket(PortTypeSO socketType, PortTypeSO plugType) {
        return AreTypesCompatible(socketType, plugType);
    }
}