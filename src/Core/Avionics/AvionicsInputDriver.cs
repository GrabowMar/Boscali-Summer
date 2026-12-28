using System;
using System.Collections.Generic;
using Rewired;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Avionics;

/// <summary>
/// Unified zero-alloc controller, HOTAS, and keyboard directional navigation sampler wired into
/// <see cref="AvFocusNav.InputSampler"/>. Reads only explicitly classified centered sticks, POV hats,
/// triggers, and mapped Rewired actions (never raw throttle or rudder sliders).
/// </summary>
internal static class AvionicsInputDriver
{
    private const float PointerMoveThresholdSq = 9f;
    private const float StickDeadzone = 0.34f;
    private const float StickCurve = 1.5f;
    private const float MiniStickDeadzone = 0.24f;
    private const float MiniStickCurve = 1.4f;
    private const float TriggerThreshold = 0.55f;

    private enum Role : byte
    {
        None = 0,
        DpadUp, DpadDown, DpadLeft, DpadRight,
        LeftStickX, LeftStickY,
        RightStickX, RightStickY,
        Submit, Cancel, Primary, Secondary,
        PrevPage, NextPage,
        PrevSubTab, NextSubTab,
    }

    private readonly struct Binding
    {
        public readonly int ElementId;
        public readonly Role Role;
        public readonly bool Negative;

        public Binding(int elementId, Role role, bool negative)
        {
            ElementId = elementId;
            Role = role;
            Negative = negative;
        }
    }

    private struct StickCache
    {
        public int StickId;
        public AvInputDevice Device;
        public Binding[] Bindings;
        public bool NamedPad;
    }

    private static StickCache[] cachedSticks;
    private static readonly AvRepeatGate upGate = new AvRepeatGate();
    private static readonly AvRepeatGate downGate = new AvRepeatGate();
    private static readonly AvRepeatGate leftGate = new AvRepeatGate();
    private static readonly AvRepeatGate rightGate = new AvRepeatGate();

    private static bool prevSubmit, prevCancel, prevPrimary, prevSecondary;
    private static bool prevPrevPage, prevNextPage, prevPrevSubTab, prevNextSubTab;
    private static Vector2 lastMousePos;
    private static bool mouseInit;
    private static AvInputDevice lastDevice = AvInputDevice.KeyboardMouse;

    public static AvNavFrame Sample(float now)
    {
        bool pointerMoved = false;
        Vector2 mouse = Input.mousePosition;
        if (!mouseInit) { lastMousePos = mouse; mouseInit = true; }
        else if ((mouse - lastMousePos).sqrMagnitude >= PointerMoveThresholdSq)
        {
            lastMousePos = mouse;
            pointerMoved = true;
            lastDevice = AvInputDevice.KeyboardMouse;
        }

        bool upHeld = false, downHeld = false, leftHeld = false, rightHeld = false;
        bool submitHeld = false, cancelHeld = false, primaryHeld = false, secondaryHeld = false;
        bool prevPageHeld = false, nextPageHeld = false, prevSubHeld = false, nextSubHeld = false;
        float scrollY = 0f, orbitX = 0f, orbitY = 0f;
        bool anyHwActive = false, namedPad = false;
        // In flight the left stick steers the aircraft, not the focus.
        bool flying = GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled;
        AvInputDevice hwDevice = lastDevice;

        if (ReInput.isReady && ReInput.controllers != null && ReInput.controllers.joystickCount > 0)
        {
            IList<Joystick> sticks = ReInput.controllers.Joysticks;
            if (sticks != null && sticks.Count > 0)
            {
                EnsureCache(sticks);
                for (int i = 0; i < sticks.Count; i++)
                {
                    Joystick stick = sticks[i];
                    if (stick == null || !stick.enabled) continue;
                    Binding[] bindings = cachedSticks[i].Bindings;
                    namedPad |= cachedSticks[i].NamedPad;
                    float lx = 0f, ly = 0f, rx = 0f, ry = 0f;
                    bool stickSawInput = false;

                    for (int k = 0; k < bindings.Length; k++)
                    {
                        Binding b = bindings[k];
                        Controller.Element el = stick.GetElementById(b.ElementId);
                        if (el == null) continue;
                        switch (b.Role)
                        {
                            case Role.LeftStickX:
                                if (el is Controller.Axis lxA) lx = b.Negative ? -lxA.value : lxA.value;
                                break;
                            case Role.LeftStickY:
                                if (el is Controller.Axis lyA) ly = b.Negative ? -lyA.value : lyA.value;
                                break;
                            case Role.RightStickX:
                                if (el is Controller.Axis rxA) rx = b.Negative ? -rxA.value : rxA.value;
                                break;
                            case Role.RightStickY:
                                if (el is Controller.Axis ryA) ry = b.Negative ? -ryA.value : ryA.value;
                                break;
                            case Role.DpadUp: if (Pressed(el, b.Negative, 0.5f)) { upHeld = true; stickSawInput = true; } break;
                            case Role.DpadDown: if (Pressed(el, b.Negative, 0.5f)) { downHeld = true; stickSawInput = true; } break;
                            case Role.DpadLeft: if (Pressed(el, b.Negative, 0.5f)) { leftHeld = true; stickSawInput = true; } break;
                            case Role.DpadRight: if (Pressed(el, b.Negative, 0.5f)) { rightHeld = true; stickSawInput = true; } break;
                            case Role.Submit: if (Pressed(el, b.Negative, 0.5f)) { submitHeld = true; stickSawInput = true; } break;
                            case Role.Cancel: if (Pressed(el, b.Negative, 0.5f)) { cancelHeld = true; stickSawInput = true; } break;
                            case Role.Primary: if (Pressed(el, b.Negative, 0.5f)) { primaryHeld = true; stickSawInput = true; } break;
                            case Role.Secondary: if (Pressed(el, b.Negative, 0.5f)) { secondaryHeld = true; stickSawInput = true; } break;
                            case Role.PrevPage: if (Pressed(el, b.Negative, 0.5f)) { prevPageHeld = true; stickSawInput = true; } break;
                            case Role.NextPage: if (Pressed(el, b.Negative, 0.5f)) { nextPageHeld = true; stickSawInput = true; } break;
                            case Role.PrevSubTab: if (Pressed(el, b.Negative, TriggerThreshold)) { prevSubHeld = true; stickSawInput = true; } break;
                            case Role.NextSubTab: if (Pressed(el, b.Negative, TriggerThreshold)) { nextSubHeld = true; stickSawInput = true; } break;
                        }
                    }

                    if (flying) lx = ly = 0f;
                    AvNavMath.ApplyRadialDeadzone(lx, ly, StickDeadzone, StickCurve, out float dlx, out float dly);
                    if (Mathf.Abs(dlx) > 0.25f) { if (dlx < 0f) leftHeld = true; else rightHeld = true; stickSawInput = true; }
                    if (Mathf.Abs(dly) > 0.25f) { if (dly > 0f) upHeld = true; else downHeld = true; stickSawInput = true; }

                    AvNavMath.ApplyRadialDeadzone(rx, ry, MiniStickDeadzone, MiniStickCurve, out float drx, out float dry);
                    if (Mathf.Abs(drx) > 0.01f || Mathf.Abs(dry) > 0.01f)
                    {
                        orbitX += drx;
                        orbitY += dry;
                        scrollY -= dry;
                        stickSawInput = true;
                    }

                    if (stickSawInput)
                    {
                        anyHwActive = true;
                        hwDevice = cachedSticks[i].Device;
                    }
                }
            }
        }

        // Mapped Rewired hardware fallback for actions like Radial Menu / Select / Cancel / Next Weapon.
        // Not for a pad read by its own buttons: there D-pad right is also Next Weapon, and X is also Select.
        Player player = GameManager.playerInput;
        if (!namedPad && player != null && (player.controllers.joystickCount > 0 || player.controllers.customControllerCount > 0))
        {
            if (HwButton(player, "Select")) { submitHeld = true; anyHwActive = true; }
            if (HwButton(player, "Cancel")) { cancelHeld = true; anyHwActive = true; }
            if (HwButton(player, "Previous Weapon")) { prevPageHeld = true; anyHwActive = true; }
            if (HwButton(player, "Next Weapon")) { nextPageHeld = true; anyHwActive = true; }
            if (HwAxis(player, "Radial Menu Horizontal", out float rh) && Mathf.Abs(rh) > 0.45f)
            {
                if (rh < 0f) leftHeld = true; else rightHeld = true;
                anyHwActive = true;
            }
            if (HwAxis(player, "Radial Menu Vertical", out float rv) && Mathf.Abs(rv) > 0.45f)
            {
                if (rv > 0f) upHeld = true; else downHeld = true;
                anyHwActive = true;
            }
        }

        if (anyHwActive) lastDevice = hwDevice == AvInputDevice.KeyboardMouse ? AvInputDevice.Gamepad : hwDevice;

        // Keyboard directional navigation only when not typing in a text field.
        bool typing = MapTool.Typing() || AvInput.KeyboardGuard.Active;
        AvNavAction action = AvNavAction.None;
        if (!typing)
        {
            bool kbUp = Input.GetKey(KeyCode.UpArrow);
            bool kbDown = Input.GetKey(KeyCode.DownArrow);
            bool kbLeft = Input.GetKey(KeyCode.LeftArrow);
            bool kbRight = Input.GetKey(KeyCode.RightArrow);
            if (kbUp || kbDown || kbLeft || kbRight) lastDevice = AvInputDevice.KeyboardMouse;

            upHeld |= kbUp;
            downHeld |= kbDown;
            leftHeld |= kbLeft;
            rightHeld |= kbRight;

            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) { action = AvNavAction.Submit; lastDevice = AvInputDevice.KeyboardMouse; }
            else if (Input.GetKeyDown(KeyCode.PageUp)) { action = AvNavAction.PageUp; lastDevice = AvInputDevice.KeyboardMouse; }
            else if (Input.GetKeyDown(KeyCode.PageDown)) { action = AvNavAction.PageDown; lastDevice = AvInputDevice.KeyboardMouse; }
            else if (Input.GetKeyDown(KeyCode.LeftBracket)) { action = AvNavAction.PrevPage; lastDevice = AvInputDevice.KeyboardMouse; }
            else if (Input.GetKeyDown(KeyCode.RightBracket)) { action = AvNavAction.NextPage; lastDevice = AvInputDevice.KeyboardMouse; }
        }

        if (action == AvNavAction.None)
        {
            if (submitHeld && !prevSubmit) action = AvNavAction.Submit;
            else if (cancelHeld && !prevCancel) action = AvNavAction.Cancel;
            else if (primaryHeld && !prevPrimary) action = AvNavAction.PrimaryAction;
            else if (secondaryHeld && !prevSecondary) action = AvNavAction.SecondaryAction;
            else if (prevPageHeld && !prevPrevPage) action = AvNavAction.PrevPage;
            else if (nextPageHeld && !prevNextPage) action = AvNavAction.NextPage;
            else if (prevSubHeld && !prevPrevSubTab) action = AvNavAction.PrevSubTab;
            else if (nextSubHeld && !prevNextSubTab) action = AvNavAction.NextSubTab;
            else if (upGate.Step(upHeld, now)) action = AvNavAction.Up;
            else if (downGate.Step(downHeld, now)) action = AvNavAction.Down;
            else if (leftGate.Step(leftHeld, now)) action = AvNavAction.Left;
            else if (rightGate.Step(rightHeld, now)) action = AvNavAction.Right;
        }
        else
        {
            upGate.Step(upHeld, now);
            downGate.Step(downHeld, now);
            leftGate.Step(leftHeld, now);
            rightGate.Step(rightHeld, now);
        }

        // One action leaves a frame. A second press in the same frame stays new and goes out in the next one.
        prevSubmit = submitHeld && (prevSubmit || action == AvNavAction.Submit);
        prevCancel = cancelHeld && (prevCancel || action == AvNavAction.Cancel);
        prevPrimary = primaryHeld && (prevPrimary || action == AvNavAction.PrimaryAction);
        prevSecondary = secondaryHeld && (prevSecondary || action == AvNavAction.SecondaryAction);
        prevPrevPage = prevPageHeld && (prevPrevPage || action == AvNavAction.PrevPage);
        prevNextPage = nextPageHeld && (prevNextPage || action == AvNavAction.NextPage);
        prevPrevSubTab = prevSubHeld && (prevPrevSubTab || action == AvNavAction.PrevSubTab);
        prevNextSubTab = nextSubHeld && (prevNextSubTab || action == AvNavAction.NextSubTab);

        bool hasInput = action != AvNavAction.None || anyHwActive || Mathf.Abs(scrollY) > 0.01f ||
            Mathf.Abs(orbitX) > 0.01f || Mathf.Abs(orbitY) > 0.01f;
        return new AvNavFrame(action, scrollY, 0f, orbitX, orbitY, lastDevice, pointerMoved, hasInput);
    }

    /// <summary>Polls any connected HOTAS POV hat / D-pad for radial menu navigation.</summary>
    public static bool PollAnyHat(out bool left, out bool right, out bool up, out bool down)
    {
        left = right = up = down = false;
        if (!ReInput.isReady || ReInput.controllers == null || ReInput.controllers.joystickCount == 0) return false;
        IList<Joystick> sticks = ReInput.controllers.Joysticks;
        if (sticks == null || sticks.Count == 0) return false;
        EnsureCache(sticks);
        for (int i = 0; i < sticks.Count; i++)
        {
            Joystick stick = sticks[i];
            if (stick == null || !stick.enabled) continue;
            Binding[] bindings = cachedSticks[i].Bindings;
            for (int k = 0; k < bindings.Length; k++)
            {
                Binding b = bindings[k];
                if (b.Role is not (Role.DpadUp or Role.DpadDown or Role.DpadLeft or Role.DpadRight)) continue;
                Controller.Element el = stick.GetElementById(b.ElementId);
                if (!Pressed(el, b.Negative, 0.5f)) continue;
                if (b.Role == Role.DpadLeft) left = true;
                else if (b.Role == Role.DpadRight) right = true;
                else if (b.Role == Role.DpadUp) up = true;
                else if (b.Role == Role.DpadDown) down = true;
            }
        }
        return left || right || up || down;
    }

    private static bool HwButton(Player player, string action) =>
        player.GetButton(action) &&
        (player.IsCurrentInputSource(action, ControllerType.Joystick) || player.IsCurrentInputSource(action, ControllerType.Custom));

    private static bool HwAxis(Player player, string action, out float value)
    {
        value = player.GetAxis(action);
        return Mathf.Abs(value) > 0.01f &&
            (player.IsCurrentInputSource(action, ControllerType.Joystick) || player.IsCurrentInputSource(action, ControllerType.Custom));
    }

    private static bool Pressed(Controller.Element element, bool negative, float threshold)
    {
        if (element is Controller.Button button) return !negative && button.value;
        if (element is Controller.Axis axis) return negative ? axis.value < -threshold : axis.value > threshold;
        return false;
    }

    private static void EnsureCache(IList<Joystick> sticks)
    {
        int count = sticks.Count;
        if (cachedSticks != null && cachedSticks.Length == count)
        {
            bool match = true;
            for (int i = 0; i < count; i++)
            {
                int id = sticks[i] != null ? sticks[i].id : int.MinValue;
                if (cachedSticks[i].StickId != id) { match = false; break; }
            }
            if (match) return;
        }

        var next = new StickCache[count];
        var found = new List<Binding>(16);
        for (int i = 0; i < count; i++)
        {
            Joystick stick = sticks[i];
            next[i].StickId = stick != null ? stick.id : int.MinValue;
            next[i].Device = stick != null
                ? AvNavMath.ClassifyDevice(stick.name, stick.buttonCount, stick.axisCount)
                : AvInputDevice.Gamepad;
            found.Clear();
            IList<ControllerElementIdentifier> ids = stick != null ? stick.ElementIdentifiers : null;
            if (ids != null)
            {
                for (int k = 0; k < ids.Count; k++)
                {
                    ControllerElementIdentifier id = ids[k];
                    if (id == null) continue;
                    ClassifyElement(id, found);
                }
            }
            next[i].Bindings = found.Count > 0 ? found.ToArray() : Array.Empty<Binding>();
            next[i].NamedPad = next[i].Device == AvInputDevice.Gamepad && found.Exists(b => b.Role == Role.Submit);
        }
        cachedSticks = next;
    }

    private static void ClassifyElement(ControllerElementIdentifier id, List<Binding> into)
    {
        string name = id.name ?? "";
        string pos = id.positiveName ?? "";
        string neg = id.negativeName ?? "";

        // D-Pad / POV Hat 4-way
        if (ContainsAny(name, "d-pad", "dpad", "hat", "pov", "trim", "castle", "coolie", "dms", "tms"))
        {
            if (ContainsAny(pos, "up") || ContainsAny(name, " up", "north")) into.Add(new Binding(id.id, Role.DpadUp, false));
            if (ContainsAny(neg, "down")) into.Add(new Binding(id.id, Role.DpadDown, true));
            else if (ContainsAny(pos, "down") || ContainsAny(name, " down", "south")) into.Add(new Binding(id.id, Role.DpadDown, false));
            if (ContainsAny(neg, "left")) into.Add(new Binding(id.id, Role.DpadLeft, true));
            else if (ContainsAny(pos, "left") || ContainsAny(name, " left", "west")) into.Add(new Binding(id.id, Role.DpadLeft, false));
            if (ContainsAny(pos, "right") || ContainsAny(name, " right", "east")) into.Add(new Binding(id.id, Role.DpadRight, false));
            return;
        }

        // Centered sticks only (never throttle / rudder / dial sliders!)
        if (ContainsAny(name, "left stick x")) { into.Add(new Binding(id.id, Role.LeftStickX, false)); return; }
        if (ContainsAny(name, "left stick y")) { into.Add(new Binding(id.id, Role.LeftStickY, false)); return; }
        if (ContainsAny(name, "right stick x", "mini stick x", "slew x")) { into.Add(new Binding(id.id, Role.RightStickX, false)); return; }
        if (ContainsAny(name, "right stick y", "mini stick y", "slew y")) { into.Add(new Binding(id.id, Role.RightStickY, false)); return; }

        // Triggers (LT/RT/L2/R2)
        if (IsExactOrContains(name, "lt", "l2", "left trigger", "left_trigger", "lefttrigger"))
        { into.Add(new Binding(id.id, Role.PrevSubTab, false)); return; }
        if (IsExactOrContains(name, "rt", "r2", "right trigger", "right_trigger", "righttrigger"))
        { into.Add(new Binding(id.id, Role.NextSubTab, false)); return; }

        // Bumpers (LB/RB/L1/R1)
        if (IsExactOrContains(name, "lb", "l1", "left shoulder", "left bumper"))
        { into.Add(new Binding(id.id, Role.PrevPage, false)); return; }
        if (IsExactOrContains(name, "rb", "r1", "right shoulder", "right bumper"))
        { into.Add(new Binding(id.id, Role.NextPage, false)); return; }

        // Face / HOTAS buttons
        if (string.Equals(name, "A", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "Cross", StringComparison.OrdinalIgnoreCase) ||
            ContainsAny(name, "trigger stage 1", "primary trigger"))
        { into.Add(new Binding(id.id, Role.Submit, false)); return; }
        if (string.Equals(name, "B", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "Circle", StringComparison.OrdinalIgnoreCase) ||
            ContainsAny(name, "pinky"))
        { into.Add(new Binding(id.id, Role.Cancel, false)); return; }
        if (string.Equals(name, "X", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "Square", StringComparison.OrdinalIgnoreCase))
        { into.Add(new Binding(id.id, Role.Secondary, false)); return; }
        if (string.Equals(name, "Y", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "Triangle", StringComparison.OrdinalIgnoreCase))
        { into.Add(new Binding(id.id, Role.Primary, false)); }
    }

    private static bool ContainsAny(string src, params string[] terms)
    {
        for (int i = 0; i < terms.Length; i++)
            if (src.IndexOf(terms[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    private static bool IsExactOrContains(string src, string shortA, string shortB, params string[] terms)
    {
        if (string.Equals(src, shortA, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(src, shortB, StringComparison.OrdinalIgnoreCase))
            return true;
        return ContainsAny(src, terms);
    }
}
