using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Ui.Fui;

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
                AvHelpTip tip = hovered.GetComponent<AvHelpTip>();
                if (tip != null) tip.OnPointerExit(Data());
            }
            hovered = next;
            if (hovered != null)
            {
                ((IPointerEnterHandler)hovered).OnPointerEnter(Data());
                AvHelpTip tip = hovered.GetComponent<AvHelpTip>();
                if (tip != null) tip.OnPointerEnter(Data());
            }
        }
    }
}
