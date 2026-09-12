using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BoscaliSummer.Ui
{
    public static class AvInput
    {
        public static void StripNavigation(Selectable selectable)
        {
            if (selectable != null)
            {
                selectable.navigation = new Navigation { mode = Navigation.Mode.None };
            }
        }

        public static void ReleaseKeyboardGuard() => KeyboardGuard.Reset();

        internal static class KeyboardGuard
        {
            private static int holds;
            private static bool previous = true;

            public static void Acquire()
            {
                if (holds++ > 0) return;
                Rewired.Keyboard keyboard = TryKeyboard();
                if (keyboard == null) return;
                previous = keyboard.enabled;
                keyboard.enabled = false;
            }

            public static void Release()
            {
                if (holds <= 0) return;
                if (--holds > 0) return;
                Restore();
            }

            public static void Reset()
            {
                if (holds == 0) return;
                holds = 0;
                Restore();
            }

            private static void Restore()
            {
                Rewired.Keyboard keyboard = TryKeyboard();
                if (keyboard != null) keyboard.enabled = previous;
            }

            private static Rewired.Keyboard TryKeyboard()
            {
                if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return null;
                return Rewired.ReInput.controllers.Keyboard;
            }
        }

        public static void Deselect(GameObject go = null)
        {
            if (EventSystem.current != null)
            {
                if (go == null || EventSystem.current.currentSelectedGameObject == go)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
            }
        }
    }
}
