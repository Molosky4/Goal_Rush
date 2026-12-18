using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Add to every menu button so the mouse and the controller share ONE highlight:
// hovering a button selects it, exactly like pressing D-pad toward it.
[RequireComponent(typeof(Selectable))]
public class ButtonHoverSelect : MonoBehaviour, IPointerEnterHandler
{
    public void OnPointerEnter(PointerEventData eventData)
    {
        Selectable selectable = GetComponent<Selectable>();
        if (selectable != null && selectable.interactable)
        {
            UIFocus.Select(selectable);
        }
    }
}
