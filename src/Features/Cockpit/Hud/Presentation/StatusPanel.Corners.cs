using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Hud.Domain.Scope;
using BoscaliSummer.Features.Cockpit.Hud.Domain;
using BoscaliSummer.Features.Cockpit.Hud.Patches;
using BoscaliSummer.Features.Cockpit.Hud.Presentation.Scope;
using BoscaliSummer.Features.Cockpit.Hud.Runtime;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Hud.Presentation;

internal sealed partial class StatusPanel
{
    private const int CornerQuads = 120;

    private readonly NativeScreenCorners screenCorners = new NativeScreenCorners();
    private RectTransform cornerShade, cornerFurniture, cornerSurface;
    private Image leftShadow, mapShadow;

    private BoardRect mapBox;
    private bool mapBoxed;
    private AvVector cornerVector;
    private ScopeText cornerText;
    private ScopeCanvas cornerCanvas;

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

        bool charge = LogInCharge(feedUp);
        int signature = charge ? eventLog.Signature(LogClock(), Options.Declutter) : 0;
        bool moved = feedUp != seenFeedUp || mapUp != seenMapUp || feedSize != seenFeedSize || mapSize != seenMapSize || feedAt != seenFeedAt || mapAt != seenMapAt || charge != logCharge || signature != logSig;
        if (tick || moved)
        {
            seenFeedUp = feedUp; seenMapUp = mapUp; seenFeedSize = feedSize; seenMapSize = mapSize; seenFeedAt = feedAt; seenMapAt = mapAt;
            logCharge = charge; logSig = signature;

            try { PaintCorners(feedUp, mapUp); }
            catch (System.Exception e) { StandDownCorners(); PatchGuard.Report("Hud.Corners", e); }
        }
        CueFrame(tick);
        PaintLeftShadow();
        PaintMapBackdrop(mapUp);

        bool hide = feedLive && logRoot != null && logRoot.gameObject.activeInHierarchy;
        screenCorners.HidePlate(hide);
        screenCorners.HideText(hide);
        LeftHudStack.NativeFeedBottomPx = hide ? 0f : screenCorners.FeedBottomPx();
    }

    private void StandDownCorners()
    {
        screenCorners.HidePlate(false);
        screenCorners.HideText(false);
        screenCorners.HideMapPlate(false);
        LeftHudStack.NativeFeedBottomPx = screenCorners.FeedBottomPx();
        if (cornerShade != null) Show(cornerShade, false);
        if (cornerFurniture != null) Show(cornerFurniture, false);
        StandDownLog();
        StandDownCues();
        StandDownRoute();
        feedLive = seenFeedUp = seenMapUp = false;
    }

    private bool EnsureCornerTree()
    {
        if (cornerFurniture != null) return true;
        if (canvasRect == null) return false;
        if (cornerShade != null) UnityEngine.Object.Destroy(cornerShade.gameObject);
        cornerShade = CornerRoot("BoscaliCornerShade", canvasRect);
        cornerShade.gameObject.AddComponent<VisorGlitchExempt>();
        cornerShade.SetAsFirstSibling();
        leftShadow = ShadeChild<Image>(cornerShade, "LeftStackShadow");
        HudSprites.Slice(leftShadow, HudSprites.Feather);
        mapShadow = ShadeChild<Image>(cornerShade, "MapBackdrop");
        HudSprites.Slice(mapShadow, HudSprites.Feather);
        cornerFurniture = CornerRoot("BoscaliCornerFurniture");
        cornerGroup = cornerFurniture.gameObject.AddComponent<CanvasGroup>();
        cornerGroup.ignoreParentGroups = true;
        cornerGroup.interactable = cornerGroup.blocksRaycasts = false;
        cornerSurface = Pinned(cornerFurniture, "Corners", false);
        cornerVector = AvVector.Create(cornerSurface, "Strokes", CornerQuads, HudGlow.Stroke, HudGlow.Alpha);
        cornerText = new ScopeText(Holder(cornerSurface, "Words"), font, fontMaterial);
        cornerCanvas = new ScopeCanvas(cornerVector.Buffer, cornerText, "scope.corners");
        PlaceCornerRoots();
        return true;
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
        return rect;
    }

    private void PlaceCornerRoots()
    {
        if (logRoot != null) logRoot.offsetMin = logRoot.offsetMax = swayShift;
        if (cueRoot != null) cueRoot.offsetMin = cueRoot.offsetMax = swayShift;
        if (routeRoot != null) routeRoot.offsetMin = routeRoot.offsetMax = swayShift;
        if (cornerFurniture == null) return;
        cornerShade.offsetMin = cornerShade.offsetMax = swayShift;
        cornerFurniture.offsetMin = cornerFurniture.offsetMax = swayShift;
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
            if (cornerShade != null) { Show(cornerShade, false); Show(cornerFurniture, false); }
            if (logRoot != null) Show(logRoot, false);
            return;
        }
        if (!EnsureCornerTree()) return;
        float k = 1f / baseUnit, canvasW = canvasRect.rect.width, canvasH = canvasRect.rect.height, l = 0f, t = 0f, ml = 0f, mt = 0f, mr = 0f, mb = 0f;
        bool feed = feedUp && CanvasBox(screenCorners.FeedBox, out l, out t, out _, out _);
        bool map = mapUp && CanvasBox(screenCorners.MapPlate, out ml, out mt, out mr, out mb);
        mapBoxed = map;
        mapBox = map ? new BoardRect(ml * k, mt * k, (mr - ml) * k, (mb - mt) * k) : default;
        mapFurniture = map ? CornerLayout.Map(ml, mt, mr, mb, canvasH, k) : default;
        mapNorth = map ? CornerLayout.North(mapFurniture, screenCorners.MapTurnDeg) : default;

        feedLive = feed && LogInCharge(true) && PaintEventLog(l * k, t * k);
        if (!feedLive) LeftHudStack.LogBottom = 0f;
        if (!feedLive && logRoot != null) Show(logRoot, false);

        Show(cornerFurniture, map);
        PlaceOnGrid(cornerSurface, 0f, 0f, Whole(canvasW), Whole(canvasH));
        ScopeCanvas g = cornerCanvas;
        g.Begin(Palette(), baseUnit, Whole(canvasH), pixel);
        if (map && allow.Furniture) DrawMapFurniture(g, mapFurniture, mapNorth);
        g.End();
        cornerVector.Commit();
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
            top = Mathf.Min(top, LeftHudStack.CommsTop);
            bottom = Mathf.Max(bottom, LeftHudStack.CommsBottom); lit = 1f;
        }
        if (cueCount > 0 && cueLit > 0f)
        {
            top = Mathf.Min(top, LeftHudStack.CueTop);
            bottom = Mathf.Max(bottom, cueBottom); lit = Mathf.Max(lit, cueLit);
        }
        float alpha = HudSprites.Backdrop * lit;
        if (bottom <= 0f || alpha <= 0.001f)
        {
            if (leftShadow != null) Show(leftShadow, false);
            return;
        }
        if (!EnsureCornerTree()) return;
        const float feather = 12f;
        PlaceBoxAt(leftShadow.rectTransform, new BoardRect(LeftHudStack.Left - feather, top - feather,
            HudZones.ColumnWidth(canvasRect.rect.width / baseUnit) + feather * 2f, bottom - top + feather * 2f), baseUnit);
        leftShadow.color = new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, alpha);
        Show(leftShadow, true);
        Show(cornerShade, true);
    }

    private void PaintMapBackdrop(bool mapUp)
    {
        bool on = mapUp && mapBoxed;
        screenCorners.HideMapPlate(on);
        if (!on || HudSprites.Backdrop <= 0.001f || !EnsureCornerTree())
        {
            if (mapShadow != null) Show(mapShadow, false);
            return;
        }
        const float feather = 24f;
        PlaceBoxAt(mapShadow.rectTransform, new BoardRect(mapBox.X - feather, mapBox.Y - feather, mapBox.W + feather * 2f, mapBox.H + feather * 2f), baseUnit);
        if (mapShadow.color != HudSprites.BackdropColor) mapShadow.color = HudSprites.BackdropColor;
        Show(mapShadow, true);
        Show(cornerShade, true);
    }

    private static void DrawMapFurniture(ScopeCanvas g, in CornerFurniture f, in CornerLayout.MapNorth north)
    {
        g.CaptionShelf(f.ShelfX, f.ShelfY, f.ShelfW, "TAC MAP");
        if (!north.Present) return;
        g.Line(north.X, north.Y, north.InX, north.InY, Dim);
        g.Text("N", north.LabelX, north.LabelY, Dim, 12f, ScopeAlign.Center, true);
    }

    private void DestroyCorners()
    {
        DestroyLog();
        DestroyCues();
        DestroyRoute();
        screenCorners.Dispose();
        LeftHudStack.NativeFeedBottomPx = 0f;
        if (cornerShade != null) UnityEngine.Object.Destroy(cornerShade.gameObject);
        if (cornerFurniture != null) UnityEngine.Object.Destroy(cornerFurniture.gameObject);
        cornerShade = cornerFurniture = cornerSurface = null;
        leftShadow = mapShadow = null;
        cornerGroup = null;
        cornerVector = null;
        cornerText = null;
        cornerCanvas = null;
        feedLive = seenFeedUp = seenMapUp = mapBoxed = false;
        mapBox = default;
        mapFurniture = default;
        mapNorth = default;
    }
}

internal sealed partial class StatusPanel
{
    private const int LogQuads = 96;

    private const float LogSwatch = 4f;

    private readonly EventLog eventLog = EventFeed.Log;
    private readonly EventRow[] logRows = new EventRow[EventLog.Capacity];
    private RectTransform logRoot, logSurface;
    private CanvasGroup logGroup;
    private AvVector logVector;
    private ScopeText logText;
    private ScopeCanvas logCanvas;

    private EventLogPlan logPlan;
    private int logCount;
    private float logLit;

    private bool logCharge;
    private int logSig;

    private float logClockOverride = float.NaN;

    private float LogClock() => float.IsNaN(logClockOverride) ? Time.timeSinceLevelLoad : logClockOverride;

    private bool LogInCharge(bool feedUp)
    {
        float clock = LogClock();
        eventLog.Tick(clock);
        bool healthy = eventLog.Healthy(clock, screenCorners.FeedHasText);
        return feedUp && !screenCorners.Typing && healthy;
    }

    private bool EnsureLogTree()
    {
        if (logRoot != null) return true;
        if (canvasRect == null) return false;
        logRoot = CornerRoot("BoscaliEventLog");
        logGroup = logRoot.gameObject.AddComponent<CanvasGroup>();
        logGroup.ignoreParentGroups = true;
        logGroup.interactable = logGroup.blocksRaycasts = false;
        logSurface = Pinned(logRoot, "Log", false);
        logVector = AvVector.Create(logSurface, "Strokes", LogQuads, HudGlow.Stroke, HudGlow.Alpha);
        logText = new ScopeText(Holder(logSurface, "Words"), font, fontMaterial);
        logCanvas = new ScopeCanvas(logVector.Buffer, logText, "scope.eventlog");
        PlaceCornerRoots();
        return true;
    }

    private bool PaintEventLog(float boxLeft, float boxTop)
    {
        if (!EnsureLogTree()) return false;
        float clock = LogClock();
        BoardDeclutter level = Options.Declutter;
        float columnWidth = HudZones.ColumnWidth(canvasRect.rect.width / baseUnit);
        int lineChars = EventLogLayout.LineChars(columnWidth);
        if (lineChars != EventFeed.LineChars) { EventFeed.LineChars = lineChars; eventLog.Refit(lineChars, EventFeed.OwnPlayer(), EventFeed.OwnAircraft()); }
        logCount = eventLog.Select(clock, level, logRows);
        int widest = 0;
        logLit = 0f;
        for (int i = 0; i < logCount; i++)
        {
            widest = Math.Max(widest, logRows[i].Line.Chars + (logRows[i].Line.Truncated ? 2 : 0) + (logRows[i].Repeat > 1 ? 4 : 0));
            logLit = Math.Max(logLit, logRows[i].Alpha(clock));
        }
        logPlan = EventLogLayout.Plan(boxLeft, boxTop, logCount, widest, level, columnWidth);
        LeftHudStack.LogBottom = logPlan.Present ? logPlan.Top + logPlan.Height : 0f;
        Show(logRoot, true);
        PlaceOnGrid(logSurface, 0f, 0f, Whole(canvasRect.rect.width), Whole(canvasRect.rect.height));
        ScopeCanvas g = logCanvas;
        g.Furniture = logPlan.Furniture;
        g.Begin(Palette(), baseUnit, Whole(canvasRect.rect.height), pixel);
        if (logPlan.Present)
        {
            g.CaptionShelf(logPlan.Left, logPlan.Top, logPlan.Width, "DL EVT LOG");
            for (int i = 0; i < logCount; i++) DrawEventRow(g, logPlan, logRows[i], logPlan.RowY(i), clock);
        }
        g.End();
        logVector.Commit();
        return true;
    }

    private static ScopeTone ClassTone(EventClass c)
    {
        switch (c)
        {
            case EventClass.Crash: return Red;
            case EventClass.Kill:
            case EventClass.Demo: return Amber;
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

        ScopeTone classTone = ClassTone(line.Class);
        g.ToneTick(p.Left + 3f, cy - 6f, classTone, alpha);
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
            ScopeTone tone = bright || span.Own ? Hi : span.Role == EventRole.Verb ? Dim : Ink;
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
        g.Text(shown, x, cy, tone, size, ScopeAlign.Left, bold, alpha);
        return x + ScopeCanvas.TextW(shown, size);
    }

    private void StandDownLog()
    {
        LeftHudStack.LogBottom = 0f;
        if (logRoot != null) Show(logRoot, false);
        logCharge = false;
        logSig = 0;
    }

    private void DestroyLog()
    {
        LeftHudStack.LogBottom = 0f;
        if (LeftHudStack.Font == font) { LeftHudStack.Font = null; LeftHudStack.FontMaterial = null; }
        eventLog.Clear();
        if (logRoot != null) UnityEngine.Object.Destroy(logRoot.gameObject);
        logRoot = logSurface = null;
        logGroup = null;
        logVector = null;
        logText = null;
        logCanvas = null;
        logPlan = default;
        logCount = 0;
        logLit = 0f;
        logCharge = false;
        logSig = 0;
    }
}
