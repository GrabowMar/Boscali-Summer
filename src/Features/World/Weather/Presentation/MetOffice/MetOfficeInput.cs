using UnityEngine;

namespace BoscaliSummer.Features.Weather.Presentation.MetOffice
{
    internal sealed class MetOfficeInput
    {
        private bool taken, ownsCursorFlag, mouseTouched, mouseWas, keyboardTouched, keyboardWas, pauseWas, releasePending;

        public bool MouseIsOurs => mouseTouched;

        public void Take()
        {
            taken = true;
            ownsCursorFlag = !CursorManager.GetFlag(CursorFlags.SelectionMenu);
            if (ownsCursorFlag) CursorManager.SetFlag(CursorFlags.SelectionMenu, true);
            pauseWas = GameplayUI.AllowPauseKeybind;
            GameplayUI.AllowPauseKeybind = false;
            if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return;
            if (!releasePending && Rewired.ReInput.controllers.Mouse != null)
            {
                mouseTouched = true;
                mouseWas = Rewired.ReInput.controllers.Mouse.enabled;
                Rewired.ReInput.controllers.Mouse.enabled = false;
            }
            releasePending = false;
            if (Rewired.ReInput.controllers.Keyboard != null)
            {
                keyboardTouched = true;
                keyboardWas = Rewired.ReInput.controllers.Keyboard.enabled;
                Rewired.ReInput.controllers.Keyboard.enabled = false;
            }
        }

        public void Give()
        {
            if (!taken) return;
            taken = false;
            if (ownsCursorFlag) CursorManager.SetFlag(CursorFlags.SelectionMenu, false);
            ownsCursorFlag = false;
            GameplayUI.AllowPauseKeybind = pauseWas;
            if (keyboardTouched && Rewired.ReInput.isReady && Rewired.ReInput.controllers?.Keyboard != null)
                Rewired.ReInput.controllers.Keyboard.enabled = keyboardWas;
            keyboardTouched = false;

            if (mouseTouched) releasePending = true;
            if (releasePending && !Input.GetMouseButton(0) && !Input.GetMouseButton(1)) Restore();
        }

        public void Tick()
        {
            if (releasePending && !Input.GetMouseButton(0) && !Input.GetMouseButton(1)) Restore();
        }

        public void Teardown()
        {
            if (releasePending) Restore();
        }

        private void Restore()
        {
            releasePending = false;
            if (mouseTouched && Rewired.ReInput.isReady && Rewired.ReInput.controllers?.Mouse != null)
                Rewired.ReInput.controllers.Mouse.enabled = mouseWas;
            mouseTouched = false;
        }
    }
}
