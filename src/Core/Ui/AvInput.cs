using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Ui;

public static class AvInput
{
    public static void StripNavigation(Selectable selectable)
    {
        if (selectable != null)
            selectable.navigation = new Navigation { mode = Navigation.Mode.None };
    }

    public static void ReleaseKeyboardGuard() => KeyboardGuard.Reset();

    internal static class KeyboardGuard
    {
        private static int holds;
        private static bool previous = true;

        public static System.Func<bool?> ReadKeyboardEnabled { get; set; }
        public static System.Action<bool> WriteKeyboardEnabled { get; set; }

        public static bool Active => holds > 0;

        public static void Acquire()
        {
            if (holds++ > 0) return;
            bool? current = ReadKeyboardEnabled != null ? ReadKeyboardEnabled() : null;
            if (!current.HasValue) return;
            previous = current.Value;
            WriteKeyboardEnabled?.Invoke(false);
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
            if (ReadKeyboardEnabled != null && ReadKeyboardEnabled().HasValue)
                WriteKeyboardEnabled?.Invoke(previous);
        }
    }

    public static void Deselect(GameObject go = null)
    {
        if (EventSystem.current != null)
        {
            if (go == null || EventSystem.current.currentSelectedGameObject == go)
                EventSystem.current.SetSelectedGameObject(null);
        }
    }
}
