using System.Collections.Generic;
using System.Linq;
using CablePhysics;
using StarterAssets;
using UnityEngine;

public class MatchSystemManager : MonoBehaviour {
    public enum MinigameMode {
        FixCable,
        PortAttach
    }

    public static MatchSystemManager Instance { get; private set; }

    [Header("Input")]
    [SerializeField] private StarterAssetsInputs input;
    [SerializeField] private FirstPersonController playerController;

    [Header("Minigame Modes")]
    [SerializeField] private FixCableMinigame fixCableMinigame;
    [SerializeField] private PlugAttachMinigame plugAttachMinigame;

    [Header("Configuration")]
    [SerializeField] private List<Material> colorMaterials;
    [SerializeField] private bool randomizePlacementOnOpen = true;

    private List<MatchEntity> matchEntities = new List<MatchEntity>();
    private int targetMatchCount;
    private bool allCablesConnected;

    private MinigameMode currentMode = MinigameMode.FixCable;
    private CableAttachment currentActiveCable;
    private PortTypeSO currentPortType;

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void Start() {
        CloseGame();
    }

    private void Update() {
        if (!allCablesConnected) {
            ClearConfirmInputIfNeeded();
            return;
        }

        if (ConsumeConfirmInput()) {
            EvaluateAndSubmit();
        }
    }

    private bool ConsumeConfirmInput() {
        if (input != null && input.confirm) {
            input.confirm = false;
            return true;
        }

        return false;
    }

    private void ClearConfirmInputIfNeeded() {
        if (input != null && input.confirm) {
            input.confirm = false;
        }
    }

    private void InitializeEntitiesForCurrentMode() {
        matchEntities = new List<MatchEntity>();

        if (currentMode == MinigameMode.PortAttach && plugAttachMinigame != null) {
            matchEntities = plugAttachMinigame.GetEntities()
                .Where(e => e != null)
                .ToList();
        } else if (fixCableMinigame != null) {
            matchEntities = fixCableMinigame.GetEntities()
                .Where(e => e != null)
                .ToList();
        } else {
            matchEntities = GetComponentsInChildren<MatchEntity>(true)
                .Where(e => e != null)
                .ToList();
        }

        targetMatchCount = matchEntities.Count;
        allCablesConnected = false;
        ClearConfirmInputIfNeeded();

        SetEntityColors();

        if (randomizePlacementOnOpen) {
            RandomizeMoveablePairPlacement();
        }

        CacheAllEntityResetStates();
    }

    private void SetEntityColors() {
        if (colorMaterials == null || colorMaterials.Count == 0 || matchEntities == null) return;

        List<Material> availableMaterials = new List<Material>(colorMaterials);
        Shuffle(availableMaterials);

        for (int i = 0; i < matchEntities.Count; i++) {
            if (matchEntities[i] == null) continue;
            Material mat = availableMaterials[i % availableMaterials.Count];
            matchEntities[i].SetMaterialToPairs(mat);
        }
    }

    private void RandomizeMoveablePairPlacement() {
        if (matchEntities == null || matchEntities.Count == 0) return;

        List<Vector3> moveablePairPositions = new List<Vector3>();
        List<Quaternion> moveablePairRotations = new List<Quaternion>();

        for (int i = 0; i < matchEntities.Count; i++) {
            if (matchEntities[i] == null) continue;
            moveablePairPositions.Add(matchEntities[i].GetMoveablePairLocalPosition());
            moveablePairRotations.Add(matchEntities[i].GetMoveablePairLocalRotation());
        }

        ShufflePairSlots(moveablePairPositions, moveablePairRotations);

        int slotIndex = 0;
        for (int i = 0; i < matchEntities.Count; i++) {
            if (matchEntities[i] == null || slotIndex >= moveablePairPositions.Count) continue;
            matchEntities[i].SetMoveablePairLocalPose(
                moveablePairPositions[slotIndex],
                moveablePairRotations[slotIndex]
            );
            slotIndex++;
        }
    }

    private static void ShufflePairSlots(List<Vector3> positions, List<Quaternion> rotations) {
        int n = positions.Count;
        for (int i = 0; i < n - 1; i++) {
            int randomIndex = Random.Range(i, n);

            Vector3 tempPos = positions[i];
            positions[i] = positions[randomIndex];
            positions[randomIndex] = tempPos;

            Quaternion tempRot = rotations[i];
            rotations[i] = rotations[randomIndex];
            rotations[randomIndex] = tempRot;
        }
    }

    private void CacheAllEntityResetStates() {
        if (matchEntities == null) return;

        foreach (MatchEntity entity in matchEntities) {
            if (entity != null) {
                entity.CacheResetState();
            }
        }
    }

    public void CheckGameState() {
        if (matchEntities == null) return;

        int connectedCount = 0;

        foreach (MatchEntity entity in matchEntities) {
            if (entity != null && entity.IsConnected()) {
                connectedCount++;
            }
        }

        allCablesConnected = targetMatchCount > 0 && connectedCount == targetMatchCount;

        if (allCablesConnected) {
            Debug.Log("All cables connected! Press Confirm to submit.");
        }
    }

    private void EvaluateAndSubmit() {
        if (matchEntities == null) return;

        bool allCorrect = true;

        foreach (MatchEntity entity in matchEntities) {
            if (entity == null || !entity.IsMatched()) {
                allCorrect = false;
                break;
            }
        }

        if (allCorrect) {
            Debug.Log("All matches correct! Minigame Selesai.");

            if (currentMode == MinigameMode.PortAttach) {
                if (plugAttachMinigame != null) {
                    plugAttachMinigame.ApplyCompletion(currentActiveCable, currentPortType);
                } else if (currentActiveCable != null) {
                    currentActiveCable.TryAttachPlugFromMinigame();
                }
            } else {
                if (fixCableMinigame != null) {
                    fixCableMinigame.ApplyCompletion(currentActiveCable);
                } else if (currentActiveCable != null) {
                    currentActiveCable.RepairAttachment();
                }
            }

            CloseGame();
        } else {
            Debug.Log("Some matches are incorrect. Please try again.");
            ResetAllPairs();
        }
    }

    private void ResetAllPairs() {
        allCablesConnected = false;
        ClearConfirmInputIfNeeded();

        if (matchEntities == null) return;

        foreach (MatchEntity entity in matchEntities) {
            if (entity != null) {
                entity.ResetEntityAndPair();
            }
        }
    }

    private static void Shuffle<T>(List<T> list) {
        int n = list.Count;
        for (int i = 0; i < n - 1; i++) {
            int randomIndex = Random.Range(i, n);
            T temp = list[i];
            list[i] = list[randomIndex];
            list[randomIndex] = temp;
        }
    }

    public void OpenGame(CableAttachment cableAttachment = null, PortTypeSO portType = null) {
        currentActiveCable = cableAttachment;
        currentPortType = portType;
        currentMode = portType != null ? MinigameMode.PortAttach : MinigameMode.FixCable;
        allCablesConnected = false;
        ClearConfirmInputIfNeeded();

        gameObject.SetActive(true);

        if (currentMode == MinigameMode.PortAttach) {
            if (fixCableMinigame != null) fixCableMinigame.CloseSetup();
            if (plugAttachMinigame != null) plugAttachMinigame.OpenSetup(cableAttachment, portType);
        } else {
            if (plugAttachMinigame != null) plugAttachMinigame.CloseSetup();
            if (fixCableMinigame != null) fixCableMinigame.OpenSetup(cableAttachment);
        }

        InitializeEntitiesForCurrentMode();

        if (input != null) {
            input.SetCursorLocked(false);
        }

        if (playerController != null) {
            playerController.enabled = false;
        }
    }

    public void CloseGame() {
        currentActiveCable = null;
        currentPortType = null;
        allCablesConnected = false;
        ClearConfirmInputIfNeeded();

        if (fixCableMinigame != null) {
            fixCableMinigame.CloseSetup();
        }
        if (plugAttachMinigame != null) {
            plugAttachMinigame.CloseSetup();
        }

        gameObject.SetActive(false);

        if (input != null) {
            input.SetCursorLocked(true);
        }
        if (playerController != null) {
            playerController.enabled = true;
        }
    }

    public bool IsGameOpen() {
        return gameObject.activeSelf;
    }
}