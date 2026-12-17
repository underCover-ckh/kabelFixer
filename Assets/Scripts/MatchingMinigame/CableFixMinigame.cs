using System.Collections.Generic;
using System.Linq;
using CablePhysics;
using UnityEngine;

public class FixCableMinigame : MonoBehaviour {
    [Header("3D Setup")]
    [SerializeField] private GameObject setupRoot;
    [SerializeField] private List<MatchEntity> entities = new List<MatchEntity>();

    public List<MatchEntity> GetEntities() {
        Transform root = setupRoot != null ? setupRoot.transform : transform;
        if (entities == null || entities.Count == 0) {
            entities = root.GetComponentsInChildren<MatchEntity>(true).ToList();
        }
        return entities;
    }

    public void OpenSetup(CableAttachment targetCable) {
        GameObject rootObj = setupRoot != null ? setupRoot : gameObject;
        rootObj.SetActive(true);
    }

    public void CloseSetup() {
        GameObject rootObj = setupRoot != null ? setupRoot : gameObject;
        rootObj.SetActive(false);
    }

    public void ApplyCompletion(CableAttachment targetCable) {
        if (targetCable != null) {
            targetCable.RepairAttachment();
        }
    }
}