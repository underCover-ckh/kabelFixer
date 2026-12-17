using System.Collections.Generic;
using System.Linq;
using CablePhysics;
using UnityEngine;

public class PlugAttachMinigame : MonoBehaviour {
    [Header("3D Setup")]
    [SerializeField] private GameObject setupRoot;
    [SerializeField] private Transform plugPreviewSpawnPoint;
    [SerializeField] private List<MatchEntity> entities = new List<MatchEntity>();

    private GameObject spawnedPreviewInstance;

    public List<MatchEntity> GetEntities() {
        if (entities != null) {
            entities = entities.Where(e => e != null).ToList();
        }

        if (entities == null || entities.Count == 0) {
            Transform root = setupRoot != null ? setupRoot.transform : transform;
            entities = root.GetComponentsInChildren<MatchEntity>(true)
                .Where(e => e != null)
                .ToList();
        }

        return entities;
    }

    public void OpenSetup(CableAttachment targetCable, PortTypeSO portType) {
        GameObject rootObj = setupRoot != null ? setupRoot : gameObject;
        rootObj.SetActive(true);
        SpawnPlugPreview(portType);
    }

    public void CloseSetup() {
        ClearPlugPreview();
        GameObject rootObj = setupRoot != null ? setupRoot : gameObject;
        rootObj.SetActive(false);
    }

    public void ApplyCompletion(CableAttachment targetCable, PortTypeSO portType = null) {
        if (targetCable != null) {
            targetCable.TryAttachPlugFromMinigame();
        }
    }

    private void SpawnPlugPreview(PortTypeSO portType) {
        ClearPlugPreview();

        if (portType == null || portType.PlugPrefab == null || plugPreviewSpawnPoint == null) {
            return;
        }

        spawnedPreviewInstance = Instantiate(portType.PlugPrefab, plugPreviewSpawnPoint);
        spawnedPreviewInstance.transform.localPosition = Vector3.zero;
        spawnedPreviewInstance.transform.localRotation = Quaternion.identity;
        spawnedPreviewInstance.transform.localScale = Vector3.one;
    }

    private void ClearPlugPreview() {
        if (spawnedPreviewInstance != null) {
            Destroy(spawnedPreviewInstance);
            spawnedPreviewInstance = null;
        }
    }
}