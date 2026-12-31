using System.Collections.Generic;
using Rewired;
using UnityEngine;
using BoscaliSummer.Core.Avionics;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static class CockpitStateProbe
{
    private static Aircraft navAircraft;
    private static NavLights navLights;

    public static void Reset()
    {
        navAircraft = null;
        navLights = null;
    }

    public static bool? NavLightsOn(Aircraft aircraft)
    {
        if (aircraft == null) return null;
        if (navAircraft != aircraft)
        {
            navAircraft = aircraft;
            navLights = aircraft.GetComponentInChildren<NavLights>();
        }
        return navLights != null ? navLights.isOn : (bool?)null;
    }

    public static bool HasNavLights(Aircraft aircraft)
    {
        NavLightsOn(aircraft);
        return navAircraft == aircraft && navLights != null;
    }

    public static bool? NightVisionOn() =>
        GameAccess.TryGetNightVisionState(out bool selected, out _) ? selected : (bool?)null;

    public static bool? GunsLinked(WeaponManager manager) =>
        manager != null ? manager.gunsLinked : (bool?)null;
}

/// <summary>
/// Takes mouse, keyboard and the stick or gamepad button that chooses away from the flight controls while the interaction menu
/// is open, shows or blanks the cursor, and gives all of it back on close.
/// </summary>
internal static class AceRadialInputGuard
{
    private static bool held;
    private static bool ownsCursorFlag;
    private static bool mouseTaken, keyboardTaken, cursorBlank;
    private static readonly List<ActionElementMap> lockedMaps = new List<ActionElementMap>();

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

    /// <summary>The menu button of a stick or gamepad only chooses while the menu is open: whatever else the player bound to it stays off.</summary>
    public static void LockPadButton()
    {
        Player pad = GameManager.playerInput;
        if (!held || pad == null) return;
        foreach (ActionElementMap menu in pad.controllers.maps.ElementMapsWithAction(ControllerType.Joystick, AceRadialInputSource.PadPress, true))
            foreach (ControllerMap map in pad.controllers.maps.GetAllMaps(ControllerType.Joystick))
            {
                if (map.controllerId != menu.controllerMap.controllerId) continue;
                foreach (ActionElementMap other in map.AllMaps)
                {
                    if (!other.enabled || other.elementIdentifierId != menu.elementIdentifierId || other.actionId == menu.actionId) continue;
                    other.enabled = false;
                    lockedMaps.Add(other);
                }
            }
    }

    public static void Release()
    {
        if (!held) return;
        held = false;
        foreach (ActionElementMap map in lockedMaps) map.enabled = true;
        lockedMaps.Clear();
        if (mouseTaken) { Mouse mouse = TryMouse(); if (mouse != null) mouse.enabled = true; mouseTaken = false; }
        if (keyboardTaken) { Keyboard keyboard = TryKeyboard(); if (keyboard != null) keyboard.enabled = true; keyboardTaken = false; }
        if (ownsCursorFlag) CursorManager.SetFlag(CursorFlags.SelectionMenu, false);
        ownsCursorFlag = false;
        if (cursorBlank) { ModCursor.Restore(); cursorBlank = false; }
        Cursor.visible = CursorManager.Visible;
        Cursor.lockState = CursorManager.Visible ? CursorLockMode.None : CursorLockMode.Locked;
    }

    public static void SetCursorVisible(bool visible)
    {
        if (!held) return;
        if (!Cursor.visible) Cursor.visible = true;
        if (cursorBlank == visible)
        {
            if (visible) ModCursor.Restore();
            else ModCursor.Set(CursorShape.Blank);
            cursorBlank = !visible;
        }
        CursorLockMode mode = visible ? CursorLockMode.None : CursorLockMode.Confined;
        if (Cursor.lockState != mode) Cursor.lockState = mode;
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

/// <summary>
/// Reads keys, mouse, gamepad and HOTAS for the interaction menu each frame, including the game's Radial Menu binding, key
/// repeat and stick drift.
/// </summary>
internal sealed class AceRadialInputSource
{
    public const string PadHorizontal = "Radial Menu Horizontal", PadVertical = "Radial Menu Vertical", PadPress = "Radial Menu", PadCancel = "Cancel";
    private const float RepeatDelay = 0.35f, RepeatEvery = 0.1f;
    private const int ButtonMode = 2;

    private sealed class Repeater
    {
        private bool down;
        private float next;

        public bool Step(bool held, float now)
        {
            if (!held) { down = false; return false; }
            if (!down) { down = true; next = now + RepeatDelay; return true; }
            if (now < next) return false;
            next = now + RepeatEvery;
            return true;
        }

        public void Reset() => down = false;
    }

    private readonly Repeater left = new Repeater(), right = new Repeater(), up = new Repeater(), down = new Repeater();
    private readonly Repeater hatLeft = new Repeater(), hatRight = new Repeater(), hatUp = new Repeater(), hatDown = new Repeater();
    private readonly List<KeyCode> radialKeys = new List<KeyCode>(2);
    private readonly List<int> radialMouse = new List<int>(1);
    private Vector2 lastMouse;
    private float lastRawStickX, lastRawStickY, stickActiveUntil;
    private bool stickInit;

    public void Prime()
    {
        lastMouse = Input.mousePosition;
        left.Reset(); right.Reset(); up.Reset(); down.Reset();
        hatLeft.Reset(); hatRight.Reset(); hatUp.Reset(); hatDown.Reset();
    }

    public void ResolveRadialBinding()
    {
        radialKeys.Clear(); radialMouse.Clear();
        Player pad = GameManager.playerInput;
        if (pad == null) return;
        foreach (ActionElementMap map in pad.controllers.maps.ButtonMapsWithAction(ControllerType.Keyboard, PadPress, true))
            if (map.keyCode != KeyCode.None) radialKeys.Add(map.keyCode);
        foreach (ActionElementMap map in pad.controllers.maps.ButtonMapsWithAction(ControllerType.Mouse, PadPress, true))
            if (map.elementIdentifierId >= 3) radialMouse.Add(map.elementIdentifierId - 3);
    }

    /// <summary>What the player's own controller calls the button of this action.</summary>
    public static string PadName(string action, string otherwise)
    {
        Player pad = GameManager.playerInput;
        if (pad == null) return otherwise;
        foreach (ActionElementMap map in pad.controllers.maps.ButtonMapsWithAction(ControllerType.Joystick, action, true))
            if (!string.IsNullOrEmpty(map.elementIdentifierName)) return MenuText.Upper(map.elementIdentifierName, 12);
        return otherwise;
    }

    private bool RadialRawHeld()
    {
        foreach (KeyCode k in radialKeys) if (Input.GetKey(k)) return true;
        foreach (int b in radialMouse) if (Input.GetMouseButton(b)) return true;
        return false;
    }

    public bool RadialHeld()
    {
        Player pad = GameManager.playerInput;
        return RadialRawHeld() || (pad != null && pad.GetButton(PadPress));
    }

    public bool OpenHeld(KeyCode openKey, bool radial) => (openKey != KeyCode.None && Input.GetKey(openKey)) || (radial && RadialHeld());

    public MenuInput Sample(KeyCode openKey, bool radial, bool canOpen, float now)
    {
        MenuInput i = MenuInput.Idle(now);
        bool keyHeld = openKey != KeyCode.None && Input.GetKey(openKey), rawHeld = radial && RadialRawHeld();
        i.CanOpen = canOpen;

        Vector2 mouse = Input.mousePosition;
        i.PointerX = mouse.x; i.PointerY = Screen.height - mouse.y;
        i.DeltaX = mouse.x - lastMouse.x; i.DeltaY = -(mouse.y - lastMouse.y);
        lastMouse = mouse;
        i.PointerMoved = i.DeltaX != 0f || i.DeltaY != 0f;

        for (int n = 0; n <= 9; n++)
        {
            KeyCode key = KeyCode.Alpha0 + n, numpad = KeyCode.Keypad0 + n;
            if (Input.GetKeyDown(key) || Input.GetKeyDown(numpad)) i.Digit = n;
            if (Input.GetKey(key) || Input.GetKey(numpad)) i.DigitHeld = n;
        }
        i.Left = left.Step(Input.GetKey(KeyCode.LeftArrow), now);
        i.Right = right.Step(Input.GetKey(KeyCode.RightArrow), now);
        i.Up = up.Step(Input.GetKey(KeyCode.UpArrow), now);
        i.Down = down.Step(Input.GetKey(KeyCode.DownArrow), now);

        i.EnterHeld = Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter);
        i.SpaceHeld = Input.GetKey(KeyCode.Space);
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) { i.Press = true; i.PressSource = PressSource.Enter; }
        else if (Input.GetKeyDown(KeyCode.Space)) { i.Press = true; i.PressSource = PressSource.Space; }
        i.Back = Input.GetKeyDown(KeyCode.Backspace);
        i.Esc = Input.GetKeyDown(KeyCode.Escape);

        float wheel = Input.mouseScrollDelta.y;
        i.Wheel = wheel > 0f ? -1 : wheel < 0f ? 1 : 0;
        i.Rmb = Input.GetMouseButtonDown(1);
        i.Lmb = Input.GetMouseButtonDown(0);
        i.LmbHeld = Input.GetMouseButton(0);
        if (i.Lmb) i.PointerMoved = true;

        Player pad = GameManager.playerInput;
        bool padHeld = false;
        if (pad != null && radial)
        {
            padHeld = !rawHeld && pad.GetButton(PadPress);

            i.PadBack = canOpen && pad.GetButtonDown(PadCancel) && !Input.GetKey(KeyCode.Backspace);
            if (i.PadBack) MenuCancelSwallowPatch.Swallow();
            i.PadAHeld = padHeld;
            if (padHeld && pad.GetButtonDown(PadPress)) { i.Press = true; i.PressSource = PressSource.Pad; i.FromPad = true; }
            if (PlayerSettings.radialControl >= ButtonMode)
            {
                bool l = hatLeft.Step(pad.GetNegativeButton(PadHorizontal), now), r = hatRight.Step(pad.GetButton(PadHorizontal), now);
                bool u = hatUp.Step(pad.GetButton(PadVertical), now), d = hatDown.Step(pad.GetNegativeButton(PadVertical), now);
                if (l || r || u || d) { i.Left |= l; i.Right |= r; i.Up |= u; i.Down |= d; i.FromPad = true; }
            }
            else
            {
                // The game's other setting steers its wheel with the view stick; the mouse is off while the menu is open.
                bool view = PlayerSettings.radialControl == 1;
                float rx = pad.GetAxis(view ? "Pan View" : PadHorizontal), ry = pad.GetAxis(view ? "Tilt View" : PadVertical);
                if (!stickInit) { lastRawStickX = rx; lastRawStickY = ry; stickInit = true; }
                else
                {
                    if (Mathf.Abs(rx - lastRawStickX) + Mathf.Abs(ry - lastRawStickY) > 0.08f) stickActiveUntil = now + 0.5f;
                    lastRawStickX = rx; lastRawStickY = ry;
                }
                if (padHeld || now < stickActiveUntil)
                {
                    AvNavMath.ApplyRadialDeadzone(rx, ry, 0.22f, 1.35f, out i.StickX, out i.StickY);
                }
            }
            // Also allow any connected HOTAS POV hat to step the radial menu even without mapped Radial Menu axes.
            if (AvionicsInputDriver.PollAnyHat(out bool hL, out bool hR, out bool hU, out bool hD))
            {
                bool l = hatLeft.Step(hL, now), r = hatRight.Step(hR, now);
                bool u = hatUp.Step(hU, now), d = hatDown.Step(hD, now);
                if (l || r || u || d) { i.Left |= l; i.Right |= r; i.Up |= u; i.Down |= d; i.FromPad = true; }
            }
        }
        i.CHeld = keyHeld || rawHeld || padHeld;
        if (padHeld && !keyHeld) i.FromPad = true;
        return i;
    }

    public bool AnyMenuInputHeld(KeyCode openKey, bool radial)
    {
        if (Input.GetMouseButton(0) || Input.GetMouseButton(1)) return true;
        if (openKey != KeyCode.None && Input.GetKey(openKey)) return true;
        if (radial && RadialHeld()) return true;
        foreach (KeyCode k in HeldKeys) if (Input.GetKey(k)) return true;
        for (int n = 0; n <= 9; n++) if (Input.GetKey(KeyCode.Alpha0 + n) || Input.GetKey(KeyCode.Keypad0 + n)) return true;
        return false;
    }

    private static readonly KeyCode[] HeldKeys =
    {
        KeyCode.Return, KeyCode.KeypadEnter, KeyCode.Space, KeyCode.Backspace, KeyCode.Escape,
        KeyCode.LeftArrow, KeyCode.RightArrow, KeyCode.UpArrow, KeyCode.DownArrow,
    };
}
