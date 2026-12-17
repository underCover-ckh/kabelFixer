using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace StarterAssets
{
	public class StarterAssetsInputs : MonoBehaviour
	{
		[Header("Character Input Values")]
		public Vector2 move;
		public Vector2 look;
		public bool confirm;
		public bool sprint;
        public bool interact;
        public bool alternateInteract;
        public bool inventory1;
        public bool inventory2;
        public bool inventory3;


        [Header("Movement Settings")]
		public bool analogMovement;

		[Header("Mouse Cursor Settings")]
		public bool cursorLocked = true;
		public bool cursorInputForLook = true;

#if ENABLE_INPUT_SYSTEM
		public void OnMove(InputValue value)
		{
			MoveInput(value.Get<Vector2>());
		}

		public void OnLook(InputValue value)
		{
			if(cursorInputForLook)
			{
				LookInput(value.Get<Vector2>());
			}
		}

		public void OnConfirm(InputValue value)
		{
			ConfirmInput(value.isPressed);
		}

		public void OnSprint(InputValue value)
		{
			SprintInput(value.isPressed);
		}

        public void OnInteract(InputValue value) {
            InteractInput(value.isPressed);
        }

        public void OnAlternateInteract(InputValue value) {
            AlternateInteractInput(value.isPressed);
        }

        public void OnInventory1(InputValue value) {
            Inventory1Input(value.isPressed);
        }

        public void OnInventory2(InputValue value) {
            Inventory2Input(value.isPressed);
        }

        public void OnInventory3(InputValue value) {
            Inventory3Input(value.isPressed);
        }

#endif


        public void MoveInput(Vector2 newMoveDirection)
		{
			move = newMoveDirection;
		} 

		public void LookInput(Vector2 newLookDirection)
		{
			look = newLookDirection;
		}

		public void ConfirmInput(bool newConfirmState)
		{
			confirm = newConfirmState;
		}

		public void SprintInput(bool newSprintState)
		{
			sprint = newSprintState;
		}

        public void InteractInput(bool newInteractState) {
            interact = newInteractState;
        }

        public void AlternateInteractInput(bool newAlternateInteractState) {
            alternateInteract = newAlternateInteractState;
        }

        public void Inventory1Input(bool newInventory1State) {
            inventory1 = newInventory1State;
        }

        public void Inventory2Input(bool newInventory2State) {
            inventory2  = newInventory2State;
        }

        public void Inventory3Input(bool newInventory3State) {
            inventory3 = newInventory3State;
        }

        private void OnApplicationFocus(bool hasFocus)
		{
			SetCursorState(cursorLocked);
		}

        private void SetCursorState(bool newState) {
            Cursor.lockState = newState ? CursorLockMode.Locked : CursorLockMode.None;
        }

        public void SetCursorLocked(bool isLocked) {
            cursorLocked = isLocked;
            cursorInputForLook = isLocked;
            SetCursorState(cursorLocked);
            Cursor.visible = !isLocked;
        }

		public void SetMoveLocked(bool isLocked) {
			analogMovement = isLocked;
		}

    }
	
}