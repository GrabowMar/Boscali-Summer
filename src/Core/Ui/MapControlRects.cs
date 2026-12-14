using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BoscaliSummer.Core.Ui;

internal static class MapControlRects
{
    // The map's panels and controls share this registry with the visible STR front badges.
    private const int Capacity = 128;
    private static readonly RectTransform[] rects = new RectTransform[Capacity];
    private static readonly Canvas[] canvases = new Canvas[Capacity];
    private static int count;

    internal static void Register(RectTransform rect)
    {
        if (rect == null) return;
        for (int i = 0; i < count; i++) if (ReferenceEquals(rects[i], rect)) return;
        if (count >= Capacity)
        {
            ModLog.WarnOnce("MapControlRects.Overflow",
                "MapControlRects capacity (" + Capacity + ") exceeded while registering '" + rect.name + "'.");
            return;
        }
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
        probedFrame = -1;
        dragClaimed = false;
    }

    private struct DragProbeEntry
    {
        public int Priority;
        public Func<Vector2, bool> Probe;
    }

    private static readonly List<DragProbeEntry> dragProbes = new List<DragProbeEntry>(8);
    private static Func<Vector2, bool> legacyDragProbe;
    private static int probedFrame = -1;
    private static bool dragClaimed;

    internal static Func<Vector2, bool> DragProbe
    {
        get => legacyDragProbe;
        set => legacyDragProbe = value;
    }

    /// <summary>Registers a left-drag claim probe. Higher priority values are evaluated first.</summary>
    internal static void RegisterDragProbe(int priority, Func<Vector2, bool> probe)
    {
        if (probe == null) return;
        for (int i = 0; i < dragProbes.Count; i++)
        {
            if (ReferenceEquals(dragProbes[i].Probe, probe))
            {
                dragProbes.RemoveAt(i);
                break;
            }
        }
        int insertAt = dragProbes.Count;
        for (int i = 0; i < dragProbes.Count; i++)
        {
            if (priority > dragProbes[i].Priority)
            {
                insertAt = i;
                break;
            }
        }
        dragProbes.Insert(insertAt, new DragProbeEntry { Priority = priority, Probe = probe });
    }

    internal static void UnregisterDragProbe(Func<Vector2, bool> probe)
    {
        if (probe == null) return;
        for (int i = dragProbes.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(dragProbes[i].Probe, probe))
            {
                dragProbes.RemoveAt(i);
                return;
            }
        }
    }

    internal static void ClearDragProbes()
    {
        dragProbes.Clear();
        legacyDragProbe = null;
        probedFrame = -1;
        dragClaimed = false;
    }

    internal static bool TryClaimDrag(Vector2 screenPos)
    {
        for (int i = 0; i < dragProbes.Count; i++)
        {
            Func<Vector2, bool> probe = dragProbes[i].Probe;
            if (probe == null) continue;
            try
            {
                if (probe(screenPos)) return true;
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("MapControlRects.DragProbe", ex);
            }
        }
        if (legacyDragProbe != null)
        {
            try
            {
                if (legacyDragProbe(screenPos)) return true;
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("MapControlRects.DragProbe", ex);
            }
        }
        return false;
    }

    internal static bool DragClaimed
    {
        get
        {
            if (Input.GetMouseButtonDown(0))
            {
                if (probedFrame == Time.frameCount) return dragClaimed;
                probedFrame = Time.frameCount;
                dragClaimed = TryClaimDrag(Input.mousePosition);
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
