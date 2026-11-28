using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BoscaliSummer.Core.Ui
{
    internal static class MapTool
    {
        internal const float ClickSlop = 8f;

        internal const int Button = 1;

        internal static bool QuickMapActive;

        internal static int TypingUntilFrame = -1;

        internal static bool Typing()
        {
            if (Time.frameCount <= TypingUntilFrame) return true;
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.GetComponent<TMP_InputField>() != null;
        }

        internal static bool CancelPressed() => Input.GetKeyDown(KeyCode.Escape) && !Typing();

        internal static bool IsClick(Vector2 down, Vector2 up) => (up - down).sqrMagnitude <= ClickSlop * ClickSlop;
    }
}
