using System.Collections.Generic;
using Rewired;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Takes the mouse and Esc from the game while a mod window is open: frees the cursor, blocks mouse flight and the pause
/// menu, passes clicks to the window, then restores it all.
/// </summary>
internal sealed class WindowInput
{
    private static int windows;
    private readonly string pauseOwner = "window" + ++windows;
    private readonly List<AvHit> hits = new List<AvHit>(160);
    private RectTransform cachedRoot;
    private int cachedRevision = -1;
    private AvHit hovered;
    private bool ownsCursorFlag, mouseDisabledByUs, restoreWhenReleased;

    public void Take()
    {
        restoreWhenReleased = false;
        Keep();
        cachedRevision = -1;
    }

    public void Keep()
    {
        // Counted by holder, so windows may close in any order; asked every frame because chat sets the key back.
        PauseKey.Hold(pauseOwner, true);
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
        if (root == null) return;
        Mouse device = TryMouse();
        if (!mouseDisabledByUs && (device == null || device.enabled)) return;
        int revision = AvHit.HierarchyRevision;
        if (cachedRoot != root || cachedRevision != revision)
        {
            cachedRoot = root;
            cachedRevision = revision;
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
            cachedRevision = -1;
        }
    }

    private static bool ButtonsDown() => Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);

    private static Mouse TryMouse() => ReInput.isReady && ReInput.controllers != null ? ReInput.controllers.Mouse : null;

    private void ReleaseFlags()
    {
        if (ownsCursorFlag) CursorManager.SetFlag(CursorFlags.SelectionMenu, false);
        ownsCursorFlag = false;
        PauseKey.Hold(pauseOwner, false);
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
    private static EventSystem cachedSystem;
    private static PointerEventData cachedData;

    internal static PointerEventData Data()
    {
        EventSystem current = EventSystem.current;
        if (cachedData == null || cachedSystem != current)
        {
            cachedSystem = current;
            cachedData = new PointerEventData(current);
        }
        cachedData.Reset();
        cachedData.button = PointerEventData.InputButton.Left;
        cachedData.position = Input.mousePosition;
        return cachedData;
    }

    internal static void Hover(ref AvHit hovered, AvHit next)
    {
        if (hovered == next) return;
        if (hovered != null)
        {
            ((IPointerExitHandler)hovered).OnPointerExit(Data());
        }
        hovered = next;
        if (hovered != null)
        {
            ((IPointerEnterHandler)hovered).OnPointerEnter(Data());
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
