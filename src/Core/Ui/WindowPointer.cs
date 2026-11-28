using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Ui
{
    internal static class WindowPointer
    {
        internal static PointerEventData Data() =>
            new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, position = Input.mousePosition };

        internal static void Hover(ref AvHit hovered, AvHit next)
        {
            if (hovered == next) return;
            if (hovered != null)
            {
                ((IPointerExitHandler)hovered).OnPointerExit(Data());
                hovered.GetComponent<AvHelpTip>()?.OnPointerExit(Data());
            }
            hovered = next;
            if (hovered != null)
            {
                ((IPointerEnterHandler)hovered).OnPointerEnter(Data());
                hovered.GetComponent<AvHelpTip>()?.OnPointerEnter(Data());
            }
        }
    }
}
