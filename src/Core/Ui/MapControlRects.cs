using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BoscaliSummer.Core.Ui;

internal static class MapControlRects
{
    // The map's panels and controls share this registry with the visible STR front badges.
    private const int Capacity = 32;
    private static readonly RectTransform[] rects = new RectTransform[Capacity];
    private static readonly Canvas[] canvases = new Canvas[Capacity];
    private static int count;

    internal static void Register(RectTransform rect)
    {
        if (rect == null) return;
        for (int i = 0; i < count; i++) if (ReferenceEquals(rects[i], rect)) return;
        if (count >= Capacity) return;
        rects[count] = rect;
        canvases[count++] = rect.GetComponentInParent<Canvas>();
    }

    internal static void Unregister(RectTransform rect)
    {
        for (int i = 0; i < count; i++)
        {
            if (!ReferenceEquals(rects[i], rect)) continue;
            RemoveAt(i);
            return;
        }
    }

    internal static void Reset()
    {
        for (int i = 0; i < count; i++) { rects[i] = null; canvases[i] = null; }
        count = 0;
    }

    internal static Func<Vector2, bool> DragProbe;
    private static int probedFrame = -1;
    private static bool dragClaimed;

    internal static bool DragClaimed
    {
        get
        {
            if (Input.GetMouseButtonDown(0))
            {
                if (probedFrame == Time.frameCount) return dragClaimed;
                probedFrame = Time.frameCount;
                dragClaimed = false;
                try { dragClaimed = DragProbe != null && DragProbe(Input.mousePosition); }
                catch (Exception ex) { ModLog.WarnOnce("MapControlRects.DragProbe", ex); dragClaimed = false; }
            }
            else if (!Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0)) dragClaimed = false;
            return dragClaimed;
        }
    }

    internal static bool Contains(Vector2 screenPoint) => DragClaimed || OverRects(screenPoint);

    internal static bool OverRects(Vector2 screenPoint)
    {
        for (int i = count - 1; i >= 0; i--)
        {
            RectTransform rect = rects[i];
            if (rect == null) { RemoveAt(i); continue; }
            if (!rect.gameObject.activeInHierarchy) continue;
            Canvas canvas = canvases[i] != null ? canvases[i] : canvases[i] = rect.GetComponentInParent<Canvas>();
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, camera)) return true;
        }
        return false;
    }

    private static void RemoveAt(int index)
    {
        rects[index] = rects[--count];
        canvases[index] = canvases[count];
        rects[count] = null;
        canvases[count] = null;
    }
}

internal static class MapTool
{
    internal const float ClickSlop = 8f;
    internal const int Button = 1;
    internal static bool QuickMapActive;
    // The visual overlay fades after release. Ask the owner about this frame's input,
    // including the frame the pilot first presses the hold key.
    internal static Func<bool> ReadsQuickMapKeys;
    internal static bool QuickMapOwnsInput => ReadsQuickMapKeys?.Invoke() == true;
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
