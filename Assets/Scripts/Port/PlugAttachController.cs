using System;
using CablePhysics;
using UnityEngine;

public class PlugAttachController : MonoBehaviour {

    public static PlugAttachController Instance { get; private set; }

    public static event EventHandler<OnPlugAttachTriggeredEventArgs> OnPlugAttachTriggered;
    public static event EventHandler<OnPlugAttachFailedEventArgs> OnPlugAttachFailed;

    public class OnPlugAttachTriggeredEventArgs : EventArgs {
        public CableAttachment targetCableAttachment;
        public Plug heldPlug;
        public PortTypeSO plugPortType;
        public ToolsSO equippedSolder;
    }

    public class OnPlugAttachFailedEventArgs : EventArgs {
        public string reason;
    }

    public static void ResetStaticData() {
        OnPlugAttachTriggered = null;
        OnPlugAttachFailed = null;
    }

    [Header("Solder Validation")]
    [Tooltip("Opsional. Kosongkan jika ingin menerima tool apa pun yang sedang di-equip, atau isi dengan ToolsSO Solder.")]
    [SerializeField] private ToolsSO solderToolSO;
    [SerializeField] private bool checkSolderByID = false;
    [SerializeField] private int solderToolID = 1;

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    public bool TryStartPlugAttach(CableAttachment targetAttachment, ObjectGrabbable heldObject, ToolsSO equippedTool) {
        if (targetAttachment == null) {
            return false;
        }

        Plug heldPlug = heldObject != null ? heldObject.GetComponentInParent<Plug>() : null;
        bool hasPlug = heldPlug != null;
        bool hasSolder = IsSolderEquipped(equippedTool);

        if (!hasPlug && !hasSolder) {
            NotifyFailed("Pegang Plug dan Solder terlebih dahulu untuk memasang plug ke ujung kabel.");
            return false;
        }

        if (!hasPlug) {
            NotifyFailed("Pegang Plug terlebih dahulu sebelum memasang ke ujung kabel.");
            return false;
        }

        if (!hasSolder) {
            NotifyFailed("Pilih dan pegang Solder (tombol 1/2/3) terlebih dahulu.");
            return false;
        }

        PortTypeSO plugPortType = heldPlug.GetPortType(); //

        OnPlugAttachTriggered?.Invoke(this, new OnPlugAttachTriggeredEventArgs {
            targetCableAttachment = targetAttachment,
            heldPlug = heldPlug,
            plugPortType = plugPortType,
            equippedSolder = equippedTool
        });

        // TODO: Buka / jalankan Minigame Pemasangan Plug di sini nanti
        Debug.Log($"[PlugAttachController] Trigger pemasangan plug ({plugPortType?.TypeName ?? heldPlug.name}) ke {targetAttachment.name} dengan {equippedTool.ToolName}.", this);
        return true;
    }

    private bool IsSolderEquipped(ToolsSO equippedTool) {
        if (equippedTool == null) {
            return false;
        }

        if (solderToolSO != null) {
            return equippedTool == solderToolSO;
        }

        if (checkSolderByID) {
            return equippedTool.ToolID == solderToolID;
        }

        return true;
    }

    private void NotifyFailed(string reason) {
        Debug.LogWarning($"[PlugAttachController] {reason}", this);
        OnPlugAttachFailed?.Invoke(this, new OnPlugAttachFailedEventArgs { reason = reason });
    }
}