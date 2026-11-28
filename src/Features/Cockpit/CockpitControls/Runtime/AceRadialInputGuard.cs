using Rewired;

namespace BoscaliSummer.Features.CockpitControls.Runtime
{
    internal static class AceRadialInputGuard
    {
        private static bool held;
        private static bool ownsCursorFlag;
        private static bool mouseTaken, keyboardTaken, cursorBlank;

        public static bool Held => held;

        public static void Acquire()
        {
            if (held) return;
            held = true;
            ownsCursorFlag = !CursorManager.GetFlag(CursorFlags.SelectionMenu);
            if (ownsCursorFlag) CursorManager.SetFlag(CursorFlags.SelectionMenu, true);
            Mouse mouse = TryMouse();
            if (mouse != null && mouse.enabled) { mouse.enabled = false; mouseTaken = true; }
        }

        public static void TakeKeyboard()
        {
            if (!held || keyboardTaken) return;
            Keyboard keyboard = TryKeyboard();
            if (keyboard != null && keyboard.enabled) { keyboard.enabled = false; keyboardTaken = true; }
        }

        public static void Release()
        {
            if (!held) return;
            held = false;
            if (mouseTaken) { Mouse mouse = TryMouse(); if (mouse != null) mouse.enabled = true; mouseTaken = false; }
            if (keyboardTaken) { Keyboard keyboard = TryKeyboard(); if (keyboard != null) keyboard.enabled = true; keyboardTaken = false; }
            if (ownsCursorFlag) CursorManager.SetFlag(CursorFlags.SelectionMenu, false);
            ownsCursorFlag = false;
            if (cursorBlank) { BoscaliSummer.Core.Ui.ModCursor.Restore(); cursorBlank = false; }
            UnityEngine.Cursor.visible = CursorManager.Visible;
            UnityEngine.Cursor.lockState = CursorManager.Visible ? UnityEngine.CursorLockMode.None : UnityEngine.CursorLockMode.Locked;
        }

        public static void SetCursorVisible(bool visible)
        {
            if (!held) return;
            if (!UnityEngine.Cursor.visible) UnityEngine.Cursor.visible = true;
            if (cursorBlank == visible)
            {
                if (visible) BoscaliSummer.Core.Ui.ModCursor.Restore();
                else BoscaliSummer.Core.Ui.ModCursor.Set(BoscaliSummer.Core.Ui.CursorShape.Blank);
                cursorBlank = !visible;
            }
            UnityEngine.CursorLockMode mode = visible ? UnityEngine.CursorLockMode.None : UnityEngine.CursorLockMode.Confined;
            if (UnityEngine.Cursor.lockState != mode) UnityEngine.Cursor.lockState = mode;
        }

        private static Mouse TryMouse()
        {
            if (!ReInput.isReady || ReInput.controllers == null) return null;
            return ReInput.controllers.Mouse;
        }

        private static Keyboard TryKeyboard()
        {
            if (!ReInput.isReady || ReInput.controllers == null) return null;
            return ReInput.controllers.Keyboard;
        }
    }

    internal static class AceRadialPauseGate
    {
        private const float RestoreDelay = 0.25f;
        private static bool holding;
        private static float restoreAt;

        public static void Hold()
        {
            holding = true; restoreAt = 0f;
            GameplayUI.AllowPauseKeybind = false;
        }

        public static void Release(float now)
        {
            if (holding && restoreAt <= 0f) restoreAt = now + RestoreDelay;
        }

        public static void Tick(float now)
        {
            if (holding && restoreAt > 0f && now >= restoreAt) ForceRelease();
        }

        public static void ForceRelease()
        {
            if (holding) GameplayUI.AllowPauseKeybind = true;
            holding = false; restoreAt = 0f;
        }
    }
}
