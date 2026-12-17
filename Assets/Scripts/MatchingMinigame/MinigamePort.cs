using System;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class MinigamePort : MonoBehaviour {
    [Header("Owner & Hold Soldering")]
    [SerializeField] private MatchEntity ownerMatchEntity;
    [SerializeField, Min(0.1f)] private float holdSolderDuration = 1.2f;
    [SerializeField] private bool resetProgressOnRelease = true;

    [Header("Soldering Visuals")]
    [SerializeField] private GameObject solderVisualObject;
    [SerializeField] private ParticleSystem solderParticles;
    [SerializeField] private Image solderProgressFill;

    public event Action<float, bool> OnPortSolderProgressChanged;
    public event Action<MoveablePair> OnPortSolderCompleted;

    private MoveablePair currentOccupant;
    private float holdTimer;
    private bool isHolding;
    private bool isCompleted;

    public MoveablePair CurrentOccupant => currentOccupant;
    public bool HasOccupant => currentOccupant != null;
    public float HoldProgress => Mathf.Clamp01(holdTimer / Mathf.Max(0.01f, holdSolderDuration));
    public bool IsSolderCompleted => isCompleted;

    private void Awake() {
        if (ownerMatchEntity == null) {
            ownerMatchEntity = GetComponentInParent<MatchEntity>();
        }

        SetSolderingVisualActive(false);
        UpdateSolderVisualProgress(0f);
    }

    private void Update() {
        if (currentOccupant == null) {
            if (isHolding || holdTimer > 0f) {
                ResetHoldState(notifyEntity: false);
            }
            return;
        }

        if (isCompleted || currentOccupant.IsSoldered) {
            isCompleted = true;
            isHolding = false;
            SetSolderingVisualActive(false);
            UpdateSolderVisualProgress(1f);
            return;
        }

        bool pointerPressed = IsPointerHeldOverThisPort();
        if (pointerPressed && !isHolding) {
            isHolding = true;
            SetSolderingVisualActive(true);
        } else if (!pointerPressed && isHolding) {
            isHolding = false;
            if (resetProgressOnRelease) {
                holdTimer = 0f;
                UpdateSolderVisualProgress(0f);
                OnPortSolderProgressChanged?.Invoke(0f, false);
            }
            SetSolderingVisualActive(false);
        }

        if (isHolding) {
            holdTimer += Time.deltaTime;
            float progress = HoldProgress;
            UpdateSolderVisualProgress(progress);
            OnPortSolderProgressChanged?.Invoke(progress, false);

            if (holdTimer >= holdSolderDuration) {
                holdTimer = holdSolderDuration;
                isHolding = false;
                isCompleted = true;

                SetSolderingVisualActive(false);
                UpdateSolderVisualProgress(1f);
                OnPortSolderProgressChanged?.Invoke(1f, true);

                currentOccupant.CompleteSolderFromPort();
                OnPortSolderCompleted?.Invoke(currentOccupant);

                if (ownerMatchEntity != null) {
                    ownerMatchEntity.NotifySolderCompletedFromPort(currentOccupant);
                }
            }
        }
    }

    private bool IsPointerHeldOverThisPort() {
        bool isPressed = false;
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null) {
            isPressed = Mouse.current.leftButton.isPressed;
        }
#else
        isPressed = Input.GetMouseButton(0);
#endif
        if (!isPressed) {
            return false;
        }

        Camera cam = currentOccupant != null && currentOccupant.ActiveCamera != null
            ? currentOccupant.ActiveCamera
            : Camera.main;

        if (cam == null) {
            return isHolding;
        }

        Vector2 pointerPos;
#if ENABLE_INPUT_SYSTEM
        pointerPos = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
        pointerPos = Input.mousePosition;
#endif

        Ray ray = cam.ScreenPointToRay(pointerPos);
        if (Physics.Raycast(ray, out RaycastHit hit, 100f, ~0, QueryTriggerInteraction.Collide)) {
            if (hit.transform == transform || hit.transform.IsChildOf(transform)) {
                return true;
            }
            if (currentOccupant != null && (hit.transform == currentOccupant.transform || hit.transform.IsChildOf(currentOccupant.transform))) {
                return true;
            }
        }

        return isHolding;
    }

    private void SetSolderingVisualActive(bool active) {
        if (solderVisualObject != null && solderVisualObject.activeSelf != active) {
            solderVisualObject.SetActive(active);
        }

        if (solderParticles != null) {
            if (active && !solderParticles.isPlaying) {
                solderParticles.Play();
            } else if (!active && solderParticles.isPlaying) {
                solderParticles.Stop();
            }
        }
    }

    private void UpdateSolderVisualProgress(float progress) {
        if (solderProgressFill != null) {
            solderProgressFill.fillAmount = Mathf.Clamp01(progress);
        }
    }

    public bool CanAcceptMoveable(MoveablePair candidate) {
        if (candidate == null) return false;
        return currentOccupant == null || currentOccupant == candidate;
    }

    public void SnapFromRaycast(MoveablePair moveable) {
        if (moveable == null) return;
        if (currentOccupant != null && currentOccupant != moveable) return;

        currentOccupant = moveable;
        ResetHoldState(notifyEntity: false);

        if (ownerMatchEntity != null) {
            ownerMatchEntity.PairObjectInteraction(true, moveable);
        }
    }

    public void ResetHoldState(bool notifyEntity = true) {
        holdTimer = 0f;
        isHolding = false;
        isCompleted = false;
        SetSolderingVisualActive(false);
        UpdateSolderVisualProgress(0f);
        OnPortSolderProgressChanged?.Invoke(0f, false);

        if (notifyEntity && ownerMatchEntity != null) {
            ownerMatchEntity.NotifySolderResetFromPort();
        }
    }

    public void ClearOccupant() {
        currentOccupant = null;
        ResetHoldState(notifyEntity: false);
    }

    private void OnTriggerEnter(Collider other) {
        if (other.gameObject.TryGetComponent(out MoveablePair collidedMoveable)) {
            if (currentOccupant != null && currentOccupant != collidedMoveable) {
                return;
            }

            currentOccupant = collidedMoveable;
            ResetHoldState(notifyEntity: false);

            if (ownerMatchEntity != null) {
                ownerMatchEntity.PairObjectInteraction(true, collidedMoveable);
            }
        }
    }

    private void OnTriggerExit(Collider other) {
        if (other.gameObject.TryGetComponent(out MoveablePair collidedMoveable)) {
            if (currentOccupant == collidedMoveable) {
                currentOccupant = null;
                ResetHoldState(notifyEntity: false);

                if (ownerMatchEntity != null) {
                    ownerMatchEntity.PairObjectInteraction(false, collidedMoveable);
                }
            }
        }
    }
}