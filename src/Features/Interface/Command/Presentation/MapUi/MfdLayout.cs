using UnityEngine;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class MfdLayout
    {
        public const float RailWidth = 150f;
        public const float Gutter = 8f;
        public const float Margin = 8f;

        public const float BottomReserve = 120f;
        private const float WideBottomReserve = 72f;

        public const float TopReserve = 26f;

        public static bool Same(Vector2 a, Vector2 b) =>
            Mathf.Approximately(a.x, b.x) && Mathf.Approximately(a.y, b.y);

        public static bool Near(Vector2 a, Vector2 b) =>
            Mathf.Abs(a.x - b.x) < 0.5f && Mathf.Abs(a.y - b.y) < 0.5f;

        internal struct Columns
        {
            public Rect Panel;

            public Rect Log;

            public Rect Map;

            public Rect Controls;

            public Rect Footer;

            public Rect Rail;

            public Vector2 Canvas;
        }

        public static Columns Resolve(Vector2 canvasSize, float panelWidth = AvTokens.PanelWidth)
        {
            if (MfdColumnFold.Folded) panelWidth = 0f;
            var spec = AvGridSpec.Default;
            spec.Gutter = Gutter;
            spec.Margin = Margin;
            spec.TopReserve = TopReserve;
            spec.BottomReserve = canvasSize.x >= 1600f ? WideBottomReserve : BottomReserve;

            AvRegions regions = AvGrid.Resolve(canvasSize.x, canvasSize.y, panelWidth, RailWidth, spec);

            Rect rail = ToUnityRect(regions.Rail);
            rail.height = Mathf.Max(rail.height, rail.y - (-canvasSize.y * 0.5f + Margin));

            Rect panel = ToUnityRect(regions.Panel);
            panel.height += canvasSize.y * 0.5f - Margin - panel.y;
            panel.y = canvasSize.y * 0.5f - Margin;
            Rect log = new Rect(panel.x, panel.y, panel.width, panel.width > 0f ? MfdFieldLog.Height : 0f);
            float logReserve = log.height > 0f ? log.height + Gutter : 0f;
            panel.y -= logReserve;
            panel.height = Mathf.Max(0f, panel.height - logReserve);

            Rect map = ToUnityRect(regions.Map);
            float footerTop = map.y - map.height - Gutter;
            float footerBottom = -canvasSize.y * .5f + Margin;
            Rect footer = new Rect(map.x, footerTop, map.width, Mathf.Max(0f, footerTop - footerBottom));
            float controlsHeight = MfdMapControls.Height(canvasSize.y);
            Rect controls = new Rect(map.x, footerTop + Gutter + controlsHeight, map.width, controlsHeight);
            map.height = Mathf.Max(0f, map.height - controlsHeight - Gutter);

            return new Columns
            {
                Panel = panel,
                Log = log,
                Map = map,
                Controls = controls,
                Footer = footer,
                Rail = rail,
                Canvas = canvasSize,
            };
        }

        public static Vector2 CanvasSize(Canvas canvas)
        {
            if (canvas == null) return Vector2.zero;

            Canvas root = canvas.rootCanvas != null ? canvas.rootCanvas : canvas;
            if (root.renderMode == RenderMode.ScreenSpaceOverlay && root.scaleFactor > 0f &&
                Screen.width > 1 && Screen.height > 1)
            {
                return new Vector2(Screen.width, Screen.height) / root.scaleFactor;
            }

            Vector2 size = RectSize(root);
            if (size.x <= 1f || size.y <= 1f) size = RectSize(canvas);
            return size;
        }

        private static Vector2 RectSize(Canvas canvas)
        {
            if (canvas == null) return Vector2.zero;
            var rt = canvas.transform as RectTransform;
            return rt == null ? Vector2.zero : rt.rect.size;
        }

        public static bool TryResolve(Canvas canvas, out Columns columns, float panelWidth = AvTokens.PanelWidth)
        {
            columns = default;
            if (canvas == null) return false;

            Vector2 size = CanvasSize(canvas);
            if (size.x <= 1f || size.y <= 1f) return false;

            columns = Resolve(size, panelWidth);
            return true;
        }

        private static Rect ToUnityRect(AvRect r) => new Rect(r.X, r.Y, r.Width, r.Height);

        public static Vector2 CentreOf(Rect column) =>
            new Vector2(column.x + column.width * 0.5f, column.y - column.height * 0.5f);

        public static Vector2 TopLeftOf(Rect column) => new Vector2(column.x, column.y);
    }
}
