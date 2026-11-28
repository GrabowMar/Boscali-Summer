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

        internal static bool Contains(Vector2 screenPoint)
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
