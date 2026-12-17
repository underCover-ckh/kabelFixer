using UnityEngine;
using UnityEngine.UI;

namespace CablePhysics
{
    // Only changes UI. Mouse input and cable physics stay in other scripts.
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CableFPSInteractor))]
    public sealed class CableInteractionFeedback : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private CableFPSInteractor _interactor;
        [SerializeField] private Camera _viewCamera;
        [SerializeField] private CanvasGroup _promptGroup;
        [SerializeField] private Text _promptText;
        [SerializeField] private Image _pointOutline;
        [SerializeField] private Text _crosshair;

        private static readonly Color HoverColor = new Color(0.3f, 0.95f, 1f);
        private static readonly Color GrabColor = new Color(1f, 0.78f, 0.24f);

        private void Awake()
        {
            if (_interactor == null)
            {
                _interactor = GetComponent<CableFPSInteractor>();
            }

            if (_viewCamera == null)
            {
                _viewCamera = GetComponentInChildren<Camera>();
            }
        }

        private void OnDisable()
        {
            Hide();
        }

        private void LateUpdate()
        {
            if (_interactor == null || _viewCamera == null || !_interactor.IsCursorLocked)
            {
                Hide();
                return;
            }

            PhysicsCable cable = _interactor.FocusedCable;
            int index = _interactor.FocusedPointIndex;
            Transform point = cable != null ? cable.GetPoint(index) : null;

            if (point == null)
            {
                Hide();
                return;
            }

            Vector3 screen = _viewCamera.WorldToScreenPoint(point.position);

            if (screen.z <= 0f || screen.x < 0f || screen.x > Screen.width
                || screen.y < 0f || screen.y > Screen.height)
            {
                Hide();
                return;
            }

            Color color = _interactor.IsDragging ? GrabColor : HoverColor;

            if (_pointOutline != null)
            {
                _pointOutline.enabled = true;
                _pointOutline.color = color;
                _pointOutline.rectTransform.position = screen;
            }

            if (_crosshair != null)
            {
                _crosshair.color = color;
            }

            if (_promptGroup != null)
            {
                _promptGroup.alpha = 1f;
            }

            if (_promptText != null)
            {
                CableAttachment end = cable.GetEndAttachment(index);
                string action;

                if (end != null && end.IsAttached)
                {
                    action = "Q: Detach";
                }
                else
                {
                    action = _interactor.IsDragging
                        ? "Release LMB: Drop | Scroll: Distance"
                        : "Hold LMB: Grab";

                    if (end != null)
                    {
                        action += " | Auto-snap near Socket";
                    }
                }

                _promptText.text = point.name + " | " + action;
            }
        }

        private void Hide()
        {
            if (_pointOutline != null)
            {
                _pointOutline.enabled = false;
            }

            if (_promptGroup != null)
            {
                _promptGroup.alpha = 0f;
            }

            if (_crosshair != null)
            {
                _crosshair.color = Color.white;
            }
        }
    }
}
