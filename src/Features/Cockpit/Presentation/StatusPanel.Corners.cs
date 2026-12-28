using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The part of the HUD board for the screen corners: shading behind the left column, minimap backdrop, north mark and
/// mission caption, and hiding the game's message bar and map plate.
/// </summary>
internal sealed partial class StatusPanel
{
    private const int CornerQuads = 120;

    private readonly NativeScreenCorners screenCorners = new NativeScreenCorners();
    private RectTransform cornerShade;
    private CornerLayer cornerLayer;
    private Image leftShadow, mapShadow;

    private BoardRect mapBox;
    private bool mapBoxed;
    private int seenLook = -1;

    private CornerFurniture mapFurniture;

    private bool feedLive;
    private bool seenFeedUp, seenMapUp;

    private CornerLayout.MapNorth mapNorth;
    private Vector2 seenFeedSize, seenMapSize;
    private Vector3 seenFeedAt, seenMapAt;

    private bool cornersSuppressed;

    private int findTries = int.MaxValue;
    private float findAt;

    private void FindCorners()
    {
        findTries = 0;
        screenCorners.Find();
    }

    /// <summary>The notice line is up, whatever the board itself shows.</summary>
    public bool ShowsNotices { get; private set; }

    private void CornersFrame(bool alive, bool tick)
    {
        if (!(alive && Options.Corners && !cornersSuppressed && canvasRect != null)) { StandDownCorners(); return; }
        if (!screenCorners.Complete && findTries < 6 && Time.unscaledTime >= findAt)
        {
            findAt = Time.unscaledTime + 2f;
            findTries++;
            screenCorners.Find();
        }
        bool feedUp = screenCorners.FeedUp, mapUp = screenCorners.MapUp && !MapTool.QuickMapActive;
        Vector2 feedSize = feedUp ? screenCorners.FeedBox.rect.size : default, mapSize = mapUp ? screenCorners.MapPlate.rect.size : default;
        Vector3 feedAt = feedUp ? screenCorners.FeedBox.position : default, mapAt = mapUp ? screenCorners.MapPlate.position : default;

        // Default swaps the game's message bar for the mod event log; the other styles leave the bar to the game.
        bool charge = HudLooks.Default && LogInCharge(feedUp);
        int signature = charge ? eventLog.Signature(Time.timeSinceLevelLoad, Options.Declutter, Options.FeedHidden) : 0;
        bool moved = feedUp != seenFeedUp || mapUp != seenMapUp || feedSize != seenFeedSize || mapSize != seenMapSize || feedAt != seenFeedAt || mapAt != seenMapAt || charge != logCharge || signature != logSig || seenLook != HudLooks.Version;
        if (tick || moved)
        {
            seenFeedUp = feedUp; seenMapUp = mapUp; seenFeedSize = feedSize; seenMapSize = mapSize; seenFeedAt = feedAt; seenMapAt = mapAt;
            logCharge = charge; logSig = signature; seenLook = HudLooks.Version;

            try { PaintCorners(feedUp, mapUp); }
            catch (System.Exception e) { StandDownCorners(); PatchGuard.Report("Hud.Corners", e); }
        }
        ShowsNotices = Options.ShowTicker;
        CueFrame(tick);
        PaintLeftShadow();
        PaintMapBackdrop(mapUp);

        bool hide = feedLive && logLayer != null && logLayer.Root != null && logLayer.Root.gameObject.activeInHierarchy;
        screenCorners.HidePlate(hide);
        screenCorners.HideText(hide);
        LeftHudStack.NativeFeedBottomPx = hide ? 0f : screenCorners.FeedBottomPx();
    }

    private void StandDownCorners()
    {
        ShowsNotices = false;
        screenCorners.HidePlate(false);
        screenCorners.HideText(false);
        screenCorners.HideMapPlate(false);
        LeftHudStack.NativeFeedBottomPx = screenCorners.FeedBottomPx();
        AvLay.Show(cornerShade, false);
        if (cornerLayer != null) AvLay.Show(cornerLayer.Root, false);
        StandDownLog();
        StandDownCues();
        StandDownRoute();
        feedLive = seenFeedUp = seenMapUp = false;
    }

    private bool EnsureCornerTree()
    {
        if (cornerLayer != null) return true;
        if (canvasRect == null) return false;
        if (cornerShade != null) UnityEngine.Object.Destroy(cornerShade.gameObject);
        cornerShade = CornerRoot("BoscaliCornerShade", HudLayer.Ensure() ? HudLayer.Under : canvasRect);
        cornerShade.SetAsFirstSibling();
        leftShadow = ShadeChild<Image>(cornerShade, "LeftStackShadow");
        HudSprites.Slice(leftShadow, HudSprites.Feather);
        mapShadow = ShadeChild<Image>(cornerShade, "MapBackdrop");
        HudSprites.Slice(mapShadow, HudSprites.Feather);
        cornerLayer = MakeCornerLayer("BoscaliCornerFurniture", "Corners", CornerQuads, "scope.corners");
        PlaceCornerRoots();
        return true;
    }

    private bool EnsureCornerLayer(ref CornerLayer layer, string rootName, string surfaceName, int quads, string canvasName)
    {
        if (layer != null) return true;
        if (canvasRect == null) return false;
        layer = MakeCornerLayer(rootName, surfaceName, quads, canvasName);
        PlaceCornerRoots();
        return true;
    }

    private ScopeCanvas BeginCornerLayer(CornerLayer layer, bool furniture, out float canvasW, out float canvasH)
    {
        canvasW = canvasRect.rect.width;
        canvasH = canvasRect.rect.height;
        AvLay.Show(layer.Root, true);
        PlaceOnGrid(layer.Surface.Rect, 0f, 0f, Whole(canvasW), Whole(canvasH));
        ScopeCanvas g = layer.Surface.Canvas;
        g.Furniture = furniture;
        g.Begin(Palette(), baseUnit, Whole(canvasH), pixel);
        return g;
    }

    private static void DestroyCornerLayer(ref CornerLayer layer)
    {
        if (layer == null) return;
        if (layer.Root != null) UnityEngine.Object.Destroy(layer.Root.gameObject);
        layer = null;
    }

    private RectTransform CornerRoot(string name, RectTransform parent = null)
    {
        if (parent == null) parent = HudLayer.Ensure() ? HudLayer.Data : canvasRect;
        var go = new GameObject(name, typeof(RectTransform));
        go.SetActive(false);
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0f, 1f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        AvLay.Nest(rect, false);
        return rect;
    }

    private void PlaceCornerRoots()
    {
        ShiftCorner(logLayer);
        ShiftCorner(cueLayer);
        ShiftCorner(routeLayer);
        ShiftCorner(cornerLayer);
        if (cornerShade != null) cornerShade.anchoredPosition = swayShift;
    }

    private void ShiftCorner(CornerLayer layer)
    {
        if (layer == null || layer.Root == null) return;
        // The map frame follows the native map plate even on ultrawide displays.
        Vector2 offset = swayShift;
        if (layer != cornerLayer) offset.x += instrumentInset;
        // The start-up grows the cue column and route card out of the screen centre, like the board (PlaceRoot).
        float s = layer == cueLayer || layer == routeLayer ? FlyScale(cueFly) : 1f;
        if (s < 1f)
        {
            Vector2 size = layer.Root.rect.size;
            offset = offset * s + new Vector2(size.x, -size.y) * (0.5f * (1f - s));
        }
        // CornerRoot stretches with zero sizeDelta. Moving both edges separately briefly resizes every child.
        layer.Root.anchoredPosition = offset;
        Grow(layer.Root, s);
    }

    private bool CanvasBox(RectTransform native, out float l, out float t, out float r, out float b)
    {
        native.GetWorldCorners(corners);
        Vector3 bottomLeft = canvasRect.InverseTransformPoint(corners[0]), topRight = canvasRect.InverseTransformPoint(corners[2]);
        Rect c = canvasRect.rect;
        l = bottomLeft.x - c.xMin;
        r = topRight.x - c.xMin;
        t = c.yMax - topRight.y;
        b = c.yMax - bottomLeft.y;
        return r - l > 4f && b - t > 4f;
    }

    private void PaintCorners(bool feedUp, bool mapUp)
    {
        if (!(feedUp || mapUp))
        {
            feedLive = false;
            LeftHudStack.LogBottom = 0f;
            if (cornerShade != null) { AvLay.Show(cornerShade, false); AvLay.Show(cornerLayer?.Root, false); }
            if (logLayer != null) AvLay.Show(logLayer.Root, false);
            return;
        }
        if (!EnsureCornerTree()) return;
        float k = 1f / baseUnit, canvasH = canvasRect.rect.height, l = 0f, t = 0f, ml = 0f, mt = 0f, mr = 0f, mb = 0f;
        bool feed = feedUp && CanvasBox(screenCorners.FeedBox, out l, out t, out _, out _);
        bool map = mapUp && CanvasBox(screenCorners.MapPlate, out ml, out mt, out mr, out mb);
        mapBoxed = map;
        mapBox = map ? new BoardRect(ml * k, mt * k, (mr - ml) * k, (mb - mt) * k) : default;
        mapFurniture = map ? CornerLayout.Map(ml, mt, mr, mb, canvasH, k) : default;
        mapNorth = map ? CornerLayout.North(mapFurniture, screenCorners.MapTurnDeg) : default;

        feedLive = feed && logCharge && PaintEventLog(l * k, t * k);
        if (!feedLive) LeftHudStack.LogBottom = 0f;
        if (!feedLive && logLayer != null) AvLay.Show(logLayer.Root, false);

        if (!map) { AvLay.Show(cornerLayer.Root, false); return; }
        ScopeCanvas g = BeginCornerLayer(cornerLayer, allow.Furniture, out _, out _);
        if (allow.Furniture) DrawMapNorth(g, mapNorth);
        if (hasMission && Options.Declutter == BoardDeclutter.Full) PaintMissionStatus(g, mapBox);
        g.End();
        cornerLayer.Surface.Vector.Commit();
    }

    private void PaintLeftShadow()
    {
        float top = float.PositiveInfinity, bottom = 0f, lit = 0f;
        if (feedLive && logPlan.Present)
        {
            top = logPlan.Top; bottom = logPlan.Top + logPlan.Height; lit = logLit;
        }
        if (LeftHudStack.CommsBottom > 0f)
        {
            top = Mathf.Min(top, CommsTop());
            bottom = Mathf.Max(bottom, LeftHudStack.CommsBottom); lit = 1f;
        }
        if (cueCount > 0 && cueLit > 0f)
        {
            top = Mathf.Min(top, AdvisoryTop() - 4f);
            bottom = Mathf.Max(bottom, cueBottom); lit = Mathf.Max(lit, cueLit);
        }
        float alpha = HudSprites.Backdrop * lit;
        if (bottom <= 0f || alpha <= 0.001f)
        {
            AvLay.Show(leftShadow, false);
            return;
        }
        if (!EnsureCornerTree()) return;
        const float feather = 12f;
        PlaceBoxAt(leftShadow.rectTransform, new BoardRect(LeftHudStack.Left + instrumentInset / baseUnit - feather, top - feather,
            HudZones.ColumnWidth(canvasRect.rect.width / baseUnit) + feather * 2f, bottom - top + feather * 2f), baseUnit);
        AvBind.Color(leftShadow, new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, alpha));
        AvLay.Show(leftShadow, true);
        AvLay.Show(cornerShade, true);
    }

    // Default swaps the game's map plate for a feathered backdrop; the other styles keep the plate.
    private void PaintMapBackdrop(bool mapUp)
    {
        bool on = HudLooks.Default && mapUp && mapBoxed;
        screenCorners.HideMapPlate(on);
        if (!on || HudSprites.Backdrop <= 0.001f || !EnsureCornerTree())
        {
            AvLay.Show(mapShadow, false);
            return;
        }
        const float feather = 24f;
        PlaceBoxAt(mapShadow.rectTransform, new BoardRect(mapBox.X - feather, mapBox.Y - feather, mapBox.W + feather * 2f, mapBox.H + feather * 2f), baseUnit);
        AvBind.Color(mapShadow, HudSprites.BackdropColor);
        AvLay.Show(mapShadow, true);
        AvLay.Show(cornerShade, true);
    }

    private static void DrawMapNorth(ScopeCanvas g, in CornerLayout.MapNorth north)
    {
        if (!north.Present) return;
        g.Line(north.X, north.Y, north.InX, north.InY, Dim);
        if (north.InX == north.X) g.Fill(north.X - 3f, north.Y, 6f, 1f, Ink);
        else g.Fill(north.X, north.Y - 3f, 1f, 6f, Ink);
        g.Text(MfdStrings.Scope.N, north.LabelX, north.LabelY, Dim, 12f, ScopeAlign.Center, true);
    }

    private void DestroyCorners()
    {
        DestroyLog();
        DestroyCues();
        DestroyRoute();
        screenCorners.Dispose();
        LeftHudStack.NativeFeedBottomPx = 0f;
        if (cornerShade != null) UnityEngine.Object.Destroy(cornerShade.gameObject);
        DestroyCornerLayer(ref cornerLayer);
        cornerShade = null;
        leftShadow = mapShadow = null;
        feedLive = seenFeedUp = seenMapUp = mapBoxed = false;
        mapBox = default;
        mapFurniture = default;
        mapNorth = default;
    }
}

/// <summary>
/// The part of the HUD board that writes the event log at the top left: kills, crashes, captures and intercepts with team
/// swatches, fading rows and repeat counts, in place of the game's feed.
/// </summary>
internal sealed partial class StatusPanel
{
    private const int LogQuads = 96;

    private const float LogSwatch = 4f;

    private readonly EventLog eventLog = EventFeed.Log;
    private readonly EventRow[] logRows = new EventRow[EventLog.Capacity];
    private CornerLayer logLayer;

    private EventLogPlan logPlan;
    private int logCount;
    private float logLit;

    private bool logCharge;
    private int logSig;

    private bool LogInCharge(bool feedUp)
    {
        float clock = Time.timeSinceLevelLoad;
        eventLog.Tick(clock);
        bool healthy = eventLog.Healthy(clock, screenCorners.FeedHasText);
        return feedUp && !screenCorners.Typing && healthy;
    }

    private bool PaintEventLog(float boxLeft, float boxTop)
    {
        if (!EnsureCornerLayer(ref logLayer, "BoscaliEventLog", "Log", LogQuads, "scope.eventlog")) return false;
        float clock = Time.timeSinceLevelLoad;
        BoardDeclutter level = Options.Declutter;
        // Default drops the time stamps: rows fade with age, so the stamp column was noise.
        bool stamps = level == BoardDeclutter.Full && !HudLooks.Default;
        float columnWidth = HudZones.ColumnWidth(canvasRect.rect.width / baseUnit);
        int lineChars = EventLogLayout.LineChars(columnWidth, stamps);
        if (lineChars != EventFeed.LineChars) { EventFeed.LineChars = lineChars; eventLog.Refit(lineChars, EventFeed.OwnPlayer(), EventFeed.OwnAircraft()); }
        logCount = eventLog.Select(clock, level, logRows, Options.FeedHidden);
        int widest = 0;
        logLit = 0f;
        for (int i = 0; i < logCount; i++)
        {
            widest = Math.Max(widest, logRows[i].Line.Chars + (logRows[i].Line.Truncated ? 2 : 0) + (logRows[i].Repeat > 1 ? 4 : 0));
            logLit = Math.Max(logLit, logRows[i].Alpha(clock));
        }
        logPlan = EventLogLayout.Plan(boxLeft, boxTop, logCount, widest, stamps ? BoardDeclutter.Full : BoardDeclutter.Lean, columnWidth);
        LeftHudStack.LogBottom = logPlan.Present ? logPlan.Top + logPlan.Height : 0f;
        ScopeCanvas g = BeginCornerLayer(logLayer, logPlan.Furniture, out _, out _);
        if (logPlan.Present)
        {
            for (int i = 0; i < logCount; i++) DrawEventRow(g, logPlan, logRows[i], logPlan.RowY(i), clock);
        }
        g.End();
        logLayer.Surface.Vector.Commit();
        return true;
    }

    private static ScopeTone ClassTone(EventLine line)
    {
        // Peripheral activity should not compete with a cockpit caution. Keep the event
        // word and team swatch, and reserve warm accents for the player's own events.
        switch (line.Class)
        {
            case EventClass.Crash: return line.Own ? Red : Ink;
            case EventClass.Kill:
            case EventClass.Demo: return line.Own ? Amber : Ink;
            case EventClass.Intcp:
            case EventClass.Capt:
            case EventClass.Comm: return Ink;
            default: return Dim;
        }
    }

    private static readonly string[] RepeatWords = { "", "", "x2", "x3", "x4", "x5", "x6", "x7", "x8", "x9+" };

    private static void DrawEventRow(ScopeCanvas g, in EventLogPlan p, EventRow row, float cy, float clock)
    {
        EventLine line = row.Line;
        string word = EventWords.Of(line.Class);
        float alpha = row.Alpha(clock), wipe = row.Wipe(clock);
        bool bright = row.Bright(clock);
        int total = (p.Furniture ? row.Stamp.Length : 0) + word.Length + line.Chars + (line.Truncated ? 2 : 0);
        int budget = wipe >= 1f ? int.MaxValue : (int)Math.Ceiling(wipe * total);
        if (p.Furniture)
        {
            Reveal(g, row.Stamp, p.StampX, cy, Dim, alpha, ref budget, HudType.Label, false);
        }

        ScopeTone classTone = ClassTone(line);
        g.ToneTick(p.Left + 3f, cy - 5f, classTone, alpha, 2f, 10f);
        Reveal(g, word, p.ClassX, cy, classTone, alpha, ref budget, HudType.Label, true);
        float x = p.LineX;
        foreach (EventSpan span in line.Spans)
        {
            if (budget <= 0) return;
            if (span.Swatch)
            {
                g.Swatch(x, cy, LogSwatch, new Rgba(((span.Rgb >> 16) & 255) / 255f, ((span.Rgb >> 8) & 255) / 255f, (span.Rgb & 255) / 255f), alpha);
                x += EventLogLayout.LineAdvance;
                budget--;
            }
            ScopeTone tone = span.Own || (bright && span.Role == EventRole.Name) ? Hi : span.Role == EventRole.Verb ? Dim : Ink;
            x = Reveal(g, span.Text, x, cy, tone, alpha, ref budget, HudType.Body, false);
        }
        if (line.Truncated && budget > 0) Reveal(g, "+", x + EventLogLayout.LineAdvance, cy, Dim, alpha, ref budget, HudType.Body, false);
        if (row.Repeat > 1 && budget > 0) Reveal(g, RepeatWords[Math.Min(row.Repeat, RepeatWords.Length - 1)], x + EventLogLayout.LineAdvance * (line.Truncated ? 3f : 1f), cy, Ink, alpha, ref budget, HudType.Label, true);
    }

    private static float Reveal(ScopeCanvas g, string s, float x, float cy, ScopeTone tone, float alpha, ref int budget, float size, bool bold)
    {
        int take = Math.Min(s.Length, budget);
        if (take <= 0 || alpha <= 0f) return x;
        budget -= take;
        ReadOnlySpan<char> shown = s.AsSpan(0, take);
        return x + g.Text(shown, x, cy, tone, size, ScopeAlign.Left, bold, alpha);
    }

    private void StandDownLog()
    {
        LeftHudStack.LogBottom = 0f;
        if (logLayer != null) AvLay.Show(logLayer.Root, false);
        logCharge = false;
        logSig = 0;
    }

    private void DestroyLog()
    {
        LeftHudStack.LogBottom = 0f;
        if (LeftHudStack.Font == font) { LeftHudStack.Font = null; LeftHudStack.FontMaterial = null; }
        eventLog.Clear();
        DestroyCornerLayer(ref logLayer);
        logPlan = default;
        logCount = 0;
        logLit = 0f;
        logCharge = false;
        logSig = 0;
    }
}
