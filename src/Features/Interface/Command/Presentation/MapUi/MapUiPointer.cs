using UnityEngine;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class MapUiPointer
    {
        public static bool OverControls() => OverControls(Input.mousePosition);

        public static bool OverControls(Vector2 screenPoint)
        {
            if (WindowHoldsMouse()) return true;
            if (MfdPanelDock.ContainsScreenPoint(screenPoint)) return true;
            if (MapControlRects.Contains(screenPoint)) return true;
            if (MapSelectionDeck.Contains(screenPoint)) return true;
            if (MfdMapOrbitControls.Contains(screenPoint)) return true;
            if (MfdMapInteractions.ContainsMenu(screenPoint)) return true;

            if (StrMapOverlay.Active != null && StrMapOverlay.Active.ContainsTag(screenPoint)) return true;
            return MfdRail.TryGetRail(out RectTransform rail) && Contains(rail, screenPoint);
        }

        internal static void Register(RectTransform rect) => MapControlRects.Register(rect);

        internal static void Unregister(RectTransform rect) => MapControlRects.Unregister(rect);

        internal static void ResetFloating() => MapControlRects.Reset();

        internal static bool WindowHoldsMouse()
        {
            if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return false;
            Rewired.Mouse mouse = Rewired.ReInput.controllers.Mouse;
            return mouse != null && !mouse.enabled;
        }

        public static Camera UiCamera(Canvas canvas) =>
            canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;

        public static bool Contains(RectTransform rect, Vector2 screenPoint)
        {
            if (rect == null) return false;

            Canvas canvas = CanvasFor(rect);
            Camera camera = UiCamera(canvas);
            return RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, camera);
        }

        private static RectTransform cachedRect;
        private static Canvas cachedCanvas;

        private static Canvas CanvasFor(RectTransform rect)
        {
            if (cachedCanvas != null && ReferenceEquals(cachedRect, rect)) return cachedCanvas;
            cachedRect = rect;
            cachedCanvas = rect.GetComponentInParent<Canvas>();
            return cachedCanvas;
        }
    }
}
