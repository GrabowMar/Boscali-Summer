using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

// Shared glass console layout: left rail, docked console + feed, large map with corner pills, map footer.
internal static class MfdLayout
{
    public const float Edge = 8f;
    public const float Gap = 8f;
    public const float RailWidth = 188f;
    public const float RailFoldedWidth = 56f;
    public const float NewsTickerHeight = 30f;
    private const float NewsTickerGap = 6f;
    public const float FooterHeight = 64f;
    public const float CardRadius = 3f;

    public static bool Same(Vector2 a, Vector2 b) =>
        Mathf.Approximately(a.x, b.x) && Mathf.Approximately(a.y, b.y);

    public static bool Near(Vector2 a, Vector2 b) =>
        Mathf.Abs(a.x - b.x) < 0.5f && Mathf.Abs(a.y - b.y) < 0.5f;

    // Canvas-centred rects: x is the left edge, y the top edge, height runs down.
    internal struct Columns
    {
        public Rect Panel;
        public float PanelScale;

        public Rect Log;

        public Rect Map;

        public Rect Controls;

        public Rect Footer;

        public Rect Rail;
        public float RailScale;
        public bool RailCodesOnly, RailNamesOnly;

        public Rect Status;

        public Rect Corner;

        public Rect Layers;

        public Vector2 Canvas;
    }

    public static Columns Resolve(Vector2 canvasSize, float panelWidth = AvTokens.PanelWidth, float pixelsPerUnit = 1f)
    {
        float w = canvasSize.x, h = canvasSize.y;
        float ppu = Mathf.Max(0.1f, pixelsPerUnit);
        float left = -w * 0.5f, right = w * 0.5f, top = h * 0.5f, bottom = -h * 0.5f;
        bool folded = MfdColumnFold.Folded || MfdColumnFold.CardsHidden;
        float readableWidth = Mathf.Min(w, w * ppu);
        bool codesOnly = folded || readableWidth < 960f;
        bool namesOnly = !codesOnly && readableWidth < 1510f;
        float railScale = Mathf.Clamp(1f / ppu, 1f, 1.45f);
        float railWidth = (codesOnly ? RailFoldedWidth : namesOnly ? 128f : Mathf.Clamp(w * .118f, 148f, RailWidth)) * railScale;
        float innerHeight = Mathf.Max(0f, h - Edge * 2f);

        var rail = new Rect(left + Edge, top - Edge, railWidth, innerHeight);

        Rect panel;
        Rect log;
        float panelScale = 1f;
        if (folded)
        {
            panel = new Rect(rail.xMax + Gap, top - Edge, 0f, 0f);
            log = new Rect(rail.xMax + Gap, bottom + Edge, 0f, 0f);
        }
        else
        {
            float mapReserve = Mathf.Min(385f, w * .41f);
            float maxPanel = Mathf.Max(1f, w - Edge * 2f - railWidth - Gap * 2f - mapReserve);
            // Recover some of the type size lost to the cockpit canvas at 720p. Limit the
            // extra width to leave at least half the screen for the chart on compact displays.
            float space = w * .5f - Edge * 2f - railWidth - Gap * 2f;
            float scaleLimit = Mathf.Clamp(space / Mathf.Max(1f, panelWidth), 1f, 1.25f);
            panelScale = Mathf.Clamp(1f / ppu, 1f, scaleLimit);
            float pw = Mathf.Min(panelWidth * panelScale, maxPanel);
            float rawFeedHeight = MfdFieldLog.Hidden ? 0f : MfdFieldLog.Height * panelScale;
            float feedHeight = rawFeedHeight > 0f ? Mathf.Min(rawFeedHeight, Mathf.Max(0f, innerHeight * 0.42f)) : 0f;
            float panelHeight = feedHeight > 0f
                ? Mathf.Max(0f, innerHeight - feedHeight - Gap)
                : innerHeight;
            panel = new Rect(rail.xMax + Gap, top - Edge, pw, panelHeight);
            log = feedHeight > 0f
                ? new Rect(panel.x, panel.y - panel.height - Gap, pw, feedHeight)
                : new Rect(panel.x, bottom + Edge, 0f, 0f);
        }

        float mapLeft = (folded ? rail.xMax : panel.xMax) + Gap;
        float mapWidth = Mathf.Max(0f, right - Edge - mapLeft);
        // The same screen can gain a full row of readouts when the pilot folds the console.
        float footerHeight = Mathf.Min(mapWidth, mapWidth * ppu) < 850f ? 96f : FooterHeight;
        bool showTicker = MfdNewsTicker.IsEnabled;
        float tickerHeight = showTicker ? NewsTickerHeight : 0f;
        float tickerGap = tickerHeight > 0f ? NewsTickerGap : 0f;
        var status = tickerHeight > 0f ? new Rect(mapLeft, top - Edge, mapWidth, tickerHeight) : default;
        float mapTop = top - Edge - tickerHeight - tickerGap;
        float mapHeight = Mathf.Max(0f, innerHeight - tickerHeight - tickerGap - footerHeight - Gap);

        bool satellite = MfdTerrainRelief.IsDrawing;
        float bandHeight = satellite ? Mathf.Min(mapHeight * .24f, SatelliteConsole.Height(mapWidth, ppu)) : 0f;
        float bandGap = bandHeight > 0f ? 5f : 0f;
        var map = new Rect(mapLeft, mapTop, mapWidth, mapHeight - bandHeight - bandGap);
        var controls = new Rect(mapLeft, map.y - map.height - bandGap, mapWidth, bandHeight);
        var footer = new Rect(mapLeft, bottom + Edge + footerHeight, mapWidth, footerHeight);

        return new Columns
        {
            Panel = panel,
            PanelScale = panelScale,
            Log = log,
            Map = map,
            Controls = controls,
            Footer = footer,
            Rail = rail,
            RailScale = railScale,
            RailCodesOnly = codesOnly,
            RailNamesOnly = namesOnly,
            Status = status,
            Corner = default,
            Layers = default,
            Canvas = canvasSize,
        };
    }

    // The cockpit canvas shrinks with the window. Keep chart lettering legible in screen pixels.
    internal static float ChartTextScale(Canvas canvas) => canvas == null ? 1f :
        Mathf.Clamp(1f / Mathf.Max(.1f, canvas.rootCanvas.scaleFactor), 1f, 1.6f);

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

        float pixelsPerUnit = Screen.width > 1 ? Screen.width / size.x : 1f;
        columns = Resolve(size, panelWidth, pixelsPerUnit);
        return true;
    }

    public static Vector2 CentreOf(Rect column) =>
        new Vector2(column.x + column.width * 0.5f, column.y - column.height * 0.5f);

    public static Vector2 TopLeftOf(Rect column) => new Vector2(column.x, column.y);
}
