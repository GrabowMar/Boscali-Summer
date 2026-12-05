using System.Collections.Generic;
using Rewired;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BoscaliSummer.Core.Ui;

internal sealed class WindowInput
{
    private readonly List<AvHit> hits = new List<AvHit>(160);
    private AvHit hovered;
    private bool ownsCursorFlag, mouseDisabledByUs, restoreWhenReleased, pauseTouched, pauseWas;
    private float nextHits;

    public AvHit Hovered => hovered;

    public void Take()
    {
        restoreWhenReleased = false;
        Keep();
        if (!pauseTouched)
        {
            pauseTouched = true;
            pauseWas = GameplayUI.AllowPauseKeybind;
            GameplayUI.AllowPauseKeybind = false;
        }
        nextHits = 0f;
    }

    public void Keep()
    {
        if (!CursorManager.GetFlag(CursorFlags.SelectionMenu))
        {
            CursorManager.SetFlag(CursorFlags.SelectionMenu, true);
            ownsCursorFlag = true;
        }
        Mouse mouse = TryMouse();
        if (mouse != null && mouse.enabled)
        {
            mouse.enabled = false;
            mouseDisabledByUs = true;
        }
    }

    public void GiveBack()
    {
        ReleaseFlags();
        if (mouseDisabledByUs)
        {
            restoreWhenReleased = ButtonsDown();
            if (!restoreWhenReleased) RestoreMouse();
        }
        WindowPointer.Hover(ref hovered, null);
    }

    public void Tick()
    {
        if (restoreWhenReleased && !ButtonsDown()) RestoreMouse();
    }

    public void Force()
    {
        if (mouseDisabledByUs) RestoreMouse();
        ReleaseFlags();
        WindowPointer.Hover(ref hovered, null);
    }

    public void Pointer(RectTransform root, Vector2 mouse, bool clicked)
    {
        Mouse device = TryMouse();
        if (!mouseDisabledByUs && (device == null || device.enabled)) return;
        if (Time.unscaledTime >= nextHits)
        {
            nextHits = Time.unscaledTime + 0.1f;
            hits.Clear();
            root.GetComponentsInChildren(false, hits);
        }
        AvHit under = null;
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            AvHit h = hits[i];
            if (h != null && h.isActiveAndEnabled && h.Interactable &&
                RectTransformUtility.RectangleContainsScreenPoint((RectTransform)h.transform, mouse, null)) { under = h; break; }
        }
        WindowPointer.Hover(ref hovered, under);
        if (under != null && clicked)
        {
            ((IPointerClickHandler)under).OnPointerClick(WindowPointer.Data());
            nextHits = 0f;
        }
    }

    private static bool ButtonsDown() => Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);

    private static Mouse TryMouse() => ReInput.isReady && ReInput.controllers != null ? ReInput.controllers.Mouse : null;

    private void ReleaseFlags()
    {
        if (ownsCursorFlag) CursorManager.SetFlag(CursorFlags.SelectionMenu, false);
        ownsCursorFlag = false;
        if (pauseTouched) GameplayUI.AllowPauseKeybind = pauseWas;
        pauseTouched = false;
    }

    private void RestoreMouse()
    {
        Mouse mouse = TryMouse();
        if (mouse != null) mouse.enabled = true;
        mouseDisabledByUs = restoreWhenReleased = false;
    }
}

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
            if (hovered.TryGetComponent<AvHelpTip>(out var tip)) tip.OnPointerExit(Data());
        }
        hovered = next;
        if (hovered != null)
        {
            ((IPointerEnterHandler)hovered).OnPointerEnter(Data());
            if (hovered.TryGetComponent<AvHelpTip>(out var tip)) tip.OnPointerEnter(Data());
        }
    }
}

internal static class PauseKey
{
    private static readonly List<string> holders = new List<string>(4);
    private static bool applied, was;

    internal static void Hold(string owner, bool on)
    {
        int at = holders.IndexOf(owner);
        if (on && at < 0) holders.Add(owner);
        else if (!on && at >= 0) holders.RemoveAt(at);
        if (holders.Count > 0)
        {
            if (!applied)
            {
                was = GameplayUI.AllowPauseKeybind;
                applied = true;
            }
            GameplayUI.AllowPauseKeybind = false;
            return;
        }
        if (!applied) return;
        applied = false;
        GameplayUI.AllowPauseKeybind = was;
    }
}
