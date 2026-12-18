using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Small helper that keeps menus usable with a controller or keyboard:
// something is always highlighted, and it comes back if a mouse click clears it.
public static class UIFocus
{
    public static void Select(Selectable target)
    {
        if (target == null || EventSystem.current == null)
        {
            return;
        }

        // Already highlighted: do nothing, so hovering the selected button doesn't
        // re-trigger its select sound or highlight animation.
        if (EventSystem.current.currentSelectedGameObject == target.gameObject)
        {
            return;
        }

        EventSystem.current.SetSelectedGameObject(null);
        EventSystem.current.SetSelectedGameObject(target.gameObject);
    }

    // Call every frame while a menu is open. If nothing is selected and the player
    // presses a navigation input (D-pad, stick, arrows, WASD), re-select the fallback.
    public static void RestoreIfLost(Selectable fallback)
    {
        if (fallback == null || EventSystem.current == null)
        {
            return;
        }

        GameObject current = EventSystem.current.currentSelectedGameObject;
        if (current != null && current.activeInHierarchy)
        {
            return;
        }

        if (NavigationPressedThisFrame())
        {
            Select(fallback);
        }
    }

    private static bool NavigationPressedThisFrame()
    {
        Gamepad pad = Gamepad.current;
        if (pad != null)
        {
            if (pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame ||
                pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame)
            {
                return true;
            }

            if (pad.leftStick.ReadValue().sqrMagnitude > 0.5f)
            {
                return true;
            }
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.upArrowKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame ||
                keyboard.leftArrowKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame ||
                keyboard.wKey.wasPressedThisFrame || keyboard.sKey.wasPressedThisFrame ||
                keyboard.aKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame)
            {
                return true;
            }
        }

        return false;
    }
}
