using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Command-table layout: the map fills the canvas and every console part floats over it as a glass card.
internal static class MfdLayout
{
    public const float Edge = 16f;
    public const float Gap = 16f;
    public const float BarHeight = 48f;
    public const float BottomHeight = 56f;
    public const float CardsTop = Edge + BarHeight + Gap;
    public const float SideWidth = 400f;
    public const float FooterMax = 1000f;
    public const float CardRadius = 10f;

    public static bool Same(Vector2 a, Vector2 b) =>
        Mathf.Approximately(a.x, b.x) && Mathf.Approximately(a.y, b.y);

    public static bool Near(Vector2 a, Vector2 b) =>
        Mathf.Abs(a.x - b.x) < 0.5f && Mathf.Abs(a.y - b.y) < 0.5f;

    // Canvas-centred rects: x is the left edge, y the top edge, height runs down.
    internal struct Columns
    {
        public Rect Panel;

        public Rect Log;

        public Rect Map;

        public Rect Controls;

        public Rect Footer;

        public Rect Rail;

        public Rect Status;

        public Rect Corner;

        public Rect Layers;

        public Vector2 Canvas;
    }

    public static Columns Resolve(Vector2 canvasSize, float panelWidth = AvTokens.PanelWidth)
    {
        if (MfdColumnFold.Folded) panelWidth = 0f;
        float w = canvasSize.x, h = canvasSize.y;
        float left = -w * .5f, right = w * .5f, top = h * .5f, bottom = -h * .5f;
        float side = Snap(Mathf.Clamp(w * .2f, 280f, SideWidth));
        float cardsTop = top - CardsTop, cardsBottom = bottom + Edge + BottomHeight + Gap;

        var status = new Rect(left + Edge, top - Edge, side, BarHeight);
        var corner = new Rect(right - Edge - side, top - Edge, side, BarHeight);
        var rail = new Rect(status.xMax + Gap, top - Edge, Mathf.Max(0f, corner.x - status.xMax - Gap * 2f), BarHeight);

        var panel = new Rect(left + Edge, cardsTop, panelWidth, Mathf.Max(0f, cardsTop - cardsBottom));

        bool cards = !MfdColumnFold.CardsHidden;
        float logHeight = cards && !MfdFieldLog.Hidden ? MfdFieldLog.Height : 0f;
        var log = new Rect(right - Edge - SideWidth, cardsTop, SideWidth, logHeight);
        float toolsTop = logHeight > 0f ? cardsTop - logHeight - Gap : cardsTop;
        var controls = new Rect(log.x, toolsTop, SideWidth, cards ? MfdMapControls.Height(h) : 0f);

        float rowTop = bottom + Edge + BottomHeight;
        var layers = new Rect(left + Edge, rowTop, Snap(Mathf.Clamp(w * .3f, 420f, 600f)), BottomHeight);
        float footLeft = layers.xMax + Gap, footRight = right - Edge;
        float footWidth = Mathf.Min(FooterMax, Mathf.Max(0f, footRight - footLeft));
        var footer = new Rect(footLeft + (footRight - footLeft - footWidth) * .5f, rowTop, footWidth, BottomHeight);

        return new Columns
        {
            Panel = panel,
            Log = log,
            Map = new Rect(left, top, w, h),
            Controls = controls,
            Footer = footer,
            Rail = rail,
            Status = status,
            Corner = corner,
            Layers = layers,
            Canvas = canvasSize,
        };
    }

    private static float Snap(float v) => Mathf.Floor(v / 8f) * 8f;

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

    public static Vector2 CentreOf(Rect column) =>
        new Vector2(column.x + column.width * 0.5f, column.y - column.height * 0.5f);

    public static Vector2 TopLeftOf(Rect column) => new Vector2(column.x, column.y);
}
