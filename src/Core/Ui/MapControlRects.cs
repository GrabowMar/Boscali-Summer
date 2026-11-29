using System;
using UnityEngine;

namespace BoscaliSummer.Core.Ui
{
    internal static class MapControlRects
    {
        private const int Capacity = 16;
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

        // A map layer that owns a left drag starting under the pointer (the space re-home drag) answers this at press time.
        // While that drag is held the whole map counts as a control, so native pan, the relief grab and box select stand down.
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
                    dragClaimed = false; // also what a re-entrant query from inside the probe sees
                    try { dragClaimed = DragProbe != null && DragProbe(Input.mousePosition); }
                    catch (Exception) { dragClaimed = false; }
                }
                else if (!Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0)) dragClaimed = false;
                return dragClaimed;
            }
        }

        internal static bool Contains(Vector2 screenPoint) => DragClaimed || OverRects(screenPoint);

        /// <summary>Over a registered floating window only (ignores a claimed drag).</summary>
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
}
