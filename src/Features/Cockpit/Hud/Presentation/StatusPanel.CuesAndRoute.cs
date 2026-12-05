using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Hud.Domain.Scope;
using BoscaliSummer.Features.Cockpit.Hud.Domain;
using BoscaliSummer.Features.Cockpit.Hud.Patches;
using BoscaliSummer.Features.Cockpit.Hud.Presentation.Scope.Pages;
using BoscaliSummer.Features.Cockpit.Hud.Presentation.Scope;
using BoscaliSummer.Features.Cockpit.Hud.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Hud.Presentation;

internal sealed partial class StatusPanel
{
    private const int CueQuads = 120;

    internal struct CueSpot
    {
        public Cue Cue;
        public float Y, TextX, TextW, LeftBar, RightBar, Alpha;
        public int Locked;
    }

    private readonly CueLog cueLog = CueFeed.Log;
    private readonly NativeCues cueNatives = new NativeCues();
    private readonly Cue[] cueShown = new Cue[CueLog.MaxShown];
    private readonly CueSpot[] cueSpots = new CueSpot[CueLog.MaxShown];
    private readonly char[] cueChars = new char[96];
    private RectTransform cueRoot, cueSurface;
    private float cueBottom, cueLit;
    private CanvasGroup cueGroup;
    private AvVector cueVector;
    private ScopeText cueText;
    private ScopeCanvas cueCanvas;

    private int cueCount, cueCharge, cueSig;
    private Vector2 seenCueCanvas;

    private float cueClockOverride = float.NaN;

    private bool cueFinding = true;
    private float cueFindAt;

    private TickerLine noticeLine;
    private bool noticeHas, noticeOn;
    private string tickerWords, tickerCount, tickerSourceText;
    private int tickerSourceCount, tickerSourcePhase;
    private HudTone tickerSourceTone;

    private float CueClock() => float.IsNaN(cueClockOverride) ? Time.timeSinceLevelLoad : cueClockOverride;

    internal int CueDrawn => cueCount;
    internal int CueInCharge => cueCharge;

    private void CueFrame(bool tick)
    {
        float clock = CueClock();
        cueLog.Tick(clock);
        if (cueFinding && !cueNatives.Complete && Time.unscaledTime >= cueFindAt)
        {
            cueFindAt = Time.unscaledTime + 1f;
            try { cueNatives.Find(); }
            catch (Exception e) { cueFinding = false; PatchGuard.Report("Hud.Cues.Find", e); }
        }
        int charge = 0;
        for (int s = 0; s < 4; s++)
        {
            var source = (CueSource)s;
            if (cueNatives.Held(source) && cueLog.Healthy(source, clock, cueNatives.Showing(source))) charge |= 1 << s;
        }
        CueFeed.Charge = charge;
        BoardDeclutter level = Options.Declutter;
        int shown = charge == 0 ? 0 : cueLog.Select(clock, level, charge, cueShown);
        int signature = CueLog.Signature(clock, level, charge, cueShown, shown) * 31 + (int)(Mathf.Clamp01(Options.Shade) * 100f);
        Vector2 canvasSize = canvasRect.rect.size;
        signature = signature * 31 + Mathf.RoundToInt(LeftHudStack.CueTop);
        noticeOn = noticeHas && Options.ShowTicker && !(rwrOpen && (noticeLine.Channel == "rwr" || noticeLine.Channel == "missile"));
        signature = signature * 31 + NoticeSignature();
        signature = signature * 31 + (routeLive ? 1 : 0);
        if (charge != cueCharge || signature != cueSig || canvasSize != seenCueCanvas || (tick && (shown > 0 || noticeOn)))
        {
            cueCharge = charge;
            cueSig = signature;
            seenCueCanvas = canvasSize;
            try
            {
                if (charge == 0 && !noticeOn) HideCueTree();
                else PaintCues(clock, shown);
            }
            catch (Exception e)
            {
                StandDownCues();
                PatchGuard.Report("Hud.Cues", e);
            }
        }
        RouteFrame(tick);

        bool up = cueCharge != 0 && cueRoot != null && cueRoot.gameObject.activeInHierarchy;
        for (int s = 0; s < 4; s++) cueNatives.Hide((CueSource)s, up && (cueCharge >> s & 1) != 0);
    }

    private void HideCueTree()
    {
        if (cueRoot != null) Show(cueRoot, false);
        cueBottom = cueLit = 0f;
        cueCount = 0;
    }

    private void StandDownCues()
    {
        CueFeed.Charge = 0;
        HideCueTree();
        for (int s = 0; s < 4; s++) cueNatives.Hide((CueSource)s, false);
        cueCharge = 0;
        cueSig = 0;
    }

    private bool EnsureCueTree()
    {
        if (cueRoot != null) return true;
        if (canvasRect == null) return false;
        cueRoot = CornerRoot("BoscaliCues");
        cueGroup = cueRoot.gameObject.AddComponent<CanvasGroup>();
        cueGroup.ignoreParentGroups = true;
        cueGroup.interactable = cueGroup.blocksRaycasts = false;
        cueSurface = Pinned(cueRoot, "Cues", false);
        cueVector = AvVector.Create(cueSurface, "Strokes", CueQuads, HudGlow.Stroke, HudGlow.Alpha);
        cueText = new ScopeText(Holder(cueSurface, "Words"), font, fontMaterial);
        cueCanvas = new ScopeCanvas(cueVector.Buffer, cueText, "scope.cues");
        PlaceCornerRoots();
        return true;
    }

    private void PaintCues(float clock, int shown)
    {
        if (!EnsureCueTree()) return;
        float k = 1f / baseUnit, canvasW = canvasRect.rect.width, canvasH = canvasRect.rect.height;
        float top = LeftHudStack.CueTop;
        bool furniture = Options.Declutter == BoardDeclutter.Full;
        Show(cueRoot, true);
        PlaceOnGrid(cueSurface, 0f, 0f, Whole(canvasW), Whole(canvasH));
        ScopeCanvas g = cueCanvas;
        g.Furniture = furniture;
        g.Begin(Palette(), baseUnit, Whole(canvasH), pixel);
        float inkBottom = 0f, lit = 0f;

        if (shown > 0 && furniture) g.CaptionShelf(CueLayout.Left, top, CueLayout.Width, CueWords.Of(cueShown[0].Class));
        top += CueLayout.ShelfBlock;
        for (int i = 0; i < CueLog.MaxShown; i++)
        {
            cueSpots[i] = default;
            if (i >= shown) continue;
            float y = Mathf.Round(top + CueLayout.Offset(cueShown, i, clock));
            DrawCue(g, i, cueShown[i], y, clock, furniture, out float alpha);
            if (alpha <= 0f) continue;
            inkBottom = Mathf.Max(inkBottom, y + CueLayout.Pitch - 3f);
            lit = Mathf.Max(lit, alpha);
        }
        if (noticeOn)
        {
            ZoneRect zone = HudZones.Ref(HudZone.Notice, canvasW * k);
            float noticeTop = Mathf.Round(HudZones.NoticeTop(Mathf.Max(inkBottom, LeftHudStack.CommsBottom)));
            if (HudZones.NoticeFits(noticeTop, routeLive)) PaintNotice(g, zone.X, noticeTop, zone.W, furniture);
        }
        g.End();
        cueVector.Commit();
        cueCount = shown;
        cueBottom = inkBottom;
        cueLit = lit;
    }

    private string TickerWords(in TickerLine line)
    {
        int phase = NoticeTicker.Phase(line);
        if (tickerWords == null || !ReferenceEquals(tickerSourceText, line.Text) || tickerSourceCount != line.Count ||
            tickerSourcePhase != phase || tickerSourceTone != line.Tone)
        {
            tickerSourceText = line.Text;
            tickerSourceCount = line.Count;
            tickerSourcePhase = phase;
            tickerSourceTone = line.Tone;

            tickerWords = (line.Tone == HudTone.Warning ? "WARNING · " : "") + NoticeTicker.Words(line).ToUpperInvariant();
            tickerCount = NoticeTicker.CountWord(line);
        }
        return tickerWords;
    }

    private static bool NoticeFlashOn() => ((int)(Time.unscaledTime * FlashHz * 2f) & 1) == 0;

    private int NoticeSignature()
    {
        if (!noticeOn) return 0;
        TickerLine line = noticeLine;
        string words = TickerWords(line);
        bool pulse = line.Tone == HudTone.Warning || NoticeTicker.IsFresh(line);
        return unchecked(((words.GetHashCode() * 31 + (tickerCount?.GetHashCode() ?? 0)) * 31 + (int)line.Tone) * 31 + (pulse ? (NoticeFlashOn() ? 2 : 1) : 0));
    }

    private void PaintNotice(ScopeCanvas g, float x, float y, float w, bool furniture)
    {
        TickerLine line = noticeLine;
        ScopeTone tone = SystemsMath.ToneOf(line.Tone);
        bool dip = line.Tone == HudTone.Warning && !NoticeFlashOn();
        float cy = y + 6f, capW = furniture ? Mathf.Ceil(ScopeCanvas.TextW("NOTICE", HudType.Label)) : 0f;
        bool bold = line.Tone != HudTone.Info;
        if (furniture) g.Text("NOTICE", x, cy, Dim, HudType.Label, ScopeAlign.Left, true);
        float tx = furniture ? x + capW + 15f : x + 12f, room = x + w - tx - 4f;
        g.ToneTick(tx - 9f, cy - 6f, tone, dip ? 0.8f : 1f);
        if (tickerCount != null)
        {
            string words = TickerWords(line);
            float countW = ScopeCanvas.TextW(tickerCount, HudType.Label), wordsRoom = room - countW - 10f, wordsW = Mathf.Min(ScopeCanvas.TextW(words, HudType.Body), wordsRoom);
            g.Text(tickerCount, tx + wordsW + 10f, cy, tone, HudType.Label, ScopeAlign.Left, true);
            room = wordsRoom;
        }
        g.FitText(TickerWords(line), tx, cy, room, tone, HudType.Body, HudType.Label, ScopeAlign.Left, bold, dip ? 0.8f : 1f);
    }

    private float DrawCue(ScopeCanvas g, int place, Cue cue, float y, float clock, bool furniture, out float alpha)
    {
        float age = cue.Age(clock), life = cue.Life;
        alpha = CueTimeline.Alpha(age, life);
        if (alpha <= 0f) return 0f;
        bool flash = CueTimeline.Flash(age);
        ScopeTone words = CueTimeline.ToneOf(cue.Severity), line = cue.Severity == CueSeverity.Normal ? Dim : words;
        if (flash) { words = CueTimeline.Raise(words); line = CueTimeline.Raise(line); }
        float size = cue.Severity == CueSeverity.Alert ? cue.Size : Math.Min(cue.Size, HudType.Body);
        bool bold = cue.Severity != CueSeverity.Normal;
        int length = CueDecode.Fill(cueChars, cue.Text, age, cue.Seed);
        float textW = ScopeCanvas.TextW(cue.Text.AsSpan(0, length), size), x = CueLayout.Left, tx = x + CueLayout.TextInset, lift = furniture ? 0f : CueLayout.BareLift;
        float row = y + CueLayout.MessageRow - lift, barTop = y + CueLayout.BracketTop - lift, barBottom = y + CueLayout.BracketBottom - lift;
        float hugL = tx - CueLayout.HugGap, hugR = tx + textW + CueLayout.HugGap, offset = CueTimeline.BracketOffset(age, life), lBar = hugL - offset, rBar = hugR + offset;
        string word = CueWords.Of(cue.Class);
        float shelfW = CueLayout.ShelfWidth(word.Length);

        if (age < CueTimeline.ShowSeconds || offset > 0f)
        {
            g.Line(lBar, barTop, lBar, barBottom, line, alpha);
            g.Line(lBar, barTop, lBar + CueLayout.Arm, barTop, line, alpha);
            g.Line(lBar, barBottom, lBar + CueLayout.Arm, barBottom, line, alpha);
            g.Line(rBar, barTop, rBar, barBottom, line, alpha);
            g.Line(rBar, barTop, rBar - CueLayout.Arm, barTop, line, alpha);
            g.Line(rBar, barBottom, rBar - CueLayout.Arm, barBottom, line, alpha);
        }
        else g.ToneTick(x + 3f, row - 6f, line, alpha);
        g.Text(new ReadOnlySpan<char>(cueChars, 0, length), tx, row, words, size, ScopeAlign.Left, bold, alpha);
        cueSpots[place] = new CueSpot { Cue = cue, Y = y, TextX = tx, TextW = textW, LeftBar = lBar, RightBar = rBar, Alpha = alpha, Locked = CueTimeline.Locked(age, cue.Text.Length) };
        return Math.Max(hugR, furniture ? x + shelfW + 8f : 0f);
    }

    private void DestroyCues()
    {
        CueFeed.Charge = 0;
        cueNatives.Dispose();
        cueLog.Clear();
        if (cueRoot != null) UnityEngine.Object.Destroy(cueRoot.gameObject);
        cueRoot = cueSurface = null;
        cueBottom = cueLit = 0f;
        cueGroup = null;
        cueVector = null;
        cueText = null;
        cueCanvas = null;
        cueCount = cueCharge = cueSig = 0;
        noticeHas = noticeOn = false;
        tickerWords = tickerCount = tickerSourceText = null;
        seenCueCanvas = default;
        Array.Clear(cueSpots, 0, cueSpots.Length);
    }
}

internal sealed partial class StatusPanel
{
    private const int RouteQuads = 480;

    private RectTransform routeRoot, routeSurface;
    private AvVector routeVector;
    private ScopeText routeText;
    private ScopeCanvas routeCanvas;

    private ScopePage routeFace;
    private bool routeLive;
    private AvUnits routeUnits;

    private bool routeDrawn;
    private ScopePage routeFaceDrawn;
    private float routeTop;
    private Vector2 routeCanvasSeen;
    private int routeSig;

    internal ScopePage RouteFaceDrawn => routeFaceDrawn;
    internal float RouteTop => routeTop;

    private void UpdateRoute()
    {
        int mask = 0;
        if (pageLive[(int)ScopePage.Approach]) mask |= CuePriority.Bit(ScopePage.Approach);
        if (pageLive[(int)ScopePage.Dock]) mask |= CuePriority.Bit(ScopePage.Dock);
        if (pageLive[(int)ScopePage.Cargo]) mask |= CuePriority.Bit(ScopePage.Cargo);
        if (pageLive[(int)ScopePage.Objective]) mask |= CuePriority.Bit(ScopePage.Objective);
        routeLive = ScopePick.Route((ushort)mask, out routeFace);
    }

    private void PollRoutePages(float clock)
    {
        if (pages == null) return;
        var silent = new ScopeEnv(clock, routeUnits, null);
        pageLive[(int)ScopePage.Approach] = PollPage(pages[(int)ScopePage.Approach], silent);
        pageLive[(int)ScopePage.Dock] = PollPage(pages[(int)ScopePage.Dock], silent);
        pageLive[(int)ScopePage.Cargo] = PollPage(pages[(int)ScopePage.Cargo], silent);
        pageLive[(int)ScopePage.Objective] = PollPage(pages[(int)ScopePage.Objective], silent);
        UpdateRoute();
    }

    private void RouteFrame(bool tick)
    {
        if (!routeLive || canvasRect == null) { HideRoute(); return; }
        float canvasW = canvasRect.rect.width;
        ZoneRect zone = HudZones.Ref(HudZone.Route, canvasW / baseUnit);

        float top = Mathf.Round(zone.Y);
        Vector2 canvasSize = canvasRect.rect.size;
        bool moved = !routeDrawn || routeFaceDrawn != routeFace || top != routeTop || canvasSize != routeCanvasSeen;
        if (!tick && !moved) return;
        try { PaintRoute(zone, top, canvasSize, moved); }
        catch (Exception e)
        {
            StandDownRoute();
            PatchGuard.Report("Hud.Route", e);
        }
    }

    private void HideRoute()
    {
        if (routeRoot != null) Show(routeRoot, false);
        routeDrawn = false;
    }

    private void StandDownRoute()
    {
        HideRoute();
        routeSig = 0;
        routeLive = false;
    }

    private bool EnsureRouteTree()
    {
        if (routeRoot != null) return true;
        if (canvasRect == null) return false;
        routeRoot = CornerRoot("BoscaliRoute");
        routeGroup = routeRoot.gameObject.AddComponent<CanvasGroup>();
        routeGroup.ignoreParentGroups = true;
        routeGroup.interactable = routeGroup.blocksRaycasts = false;
        routeSurface = Pinned(routeRoot, "Route", false);
        routeVector = AvVector.Create(routeSurface, "Strokes", RouteQuads, HudGlow.Stroke, HudGlow.Alpha);
        routeText = new ScopeText(Holder(routeSurface, "Words"), font, fontMaterial);
        routeCanvas = new ScopeCanvas(routeVector.Buffer, routeText, "scope.route");
        PlaceCornerRoots();
        return true;
    }

    private void PaintRoute(in ZoneRect zone, float top, Vector2 canvasSize, bool moved)
    {
        if (!EnsureRouteTree()) return;
        DockScope dock = default;
        CargoScope cargo = default;
        ObjectiveScope objective = default;
        ApproachScope approach = default;
        bool ok, furniture = Options.Declutter == BoardDeclutter.Full;
        int sig;
        if (routeFace == ScopePage.Approach) { ok = ScopeBus.TryRead(out approach); sig = ok ? ApproachSig(approach) : 0; }
        else if (routeFace == ScopePage.Dock) { ok = ScopeBus.TryRead(out dock); sig = ok ? DockSig(dock) : 0; }
        else if (routeFace == ScopePage.Cargo) { ok = ScopeBus.TryRead(out cargo) && CargoManifestRules.Present(cargo); sig = ok ? CargoSig(cargo) : 0; }
        else { ok = ScopeBus.TryRead(out objective) && objective.Id != 0; sig = ok ? ObjectiveSig(objective) : 0; }
        if (!ok) { HideRoute(); return; }

        ScopeHeadline hl = HeadlineOf(pages[(int)routeFace]);
        int beat = (int)(Time.unscaledTime * FlashHz * 2f) & 1;
        bool beats = hl.Flash && (hl.Tone == Amber || hl.Tone == Red) || routeFace == ScopePage.Dock && dock.Phase == DockPhase.Engage;
        sig = unchecked(((((sig * 31 + (int)routeFace) * 31 + (int)routeUnits) * 31 + (furniture ? 1 : 0)) * 31 + (hl.Text?.GetHashCode() ?? 0)) * 31 + (int)hl.Tone * 4 + (beats ? beat + 1 : 0));
        if (!moved && sig == routeSig) return;
        routeSig = sig;

        float canvasW = canvasRect.rect.width, canvasH = canvasRect.rect.height;
        Show(routeRoot, true);
        PlaceOnGrid(routeSurface, 0f, 0f, Whole(canvasW), Whole(canvasH));
        ScopeCanvas g = routeCanvas;
        g.Furniture = furniture;
        g.Begin(Palette(), baseUnit, Whole(canvasH), pixel);
        g.Origin(zone.X, top);
        HeaderShelf(g, RouteLayout.W, RouteCaption(routeFace), hl.Text, hl.Tone, hl.Flash, beat == 0);
        if (routeFace == ScopePage.Approach) PaintApproach(g, approach);
        else if (routeFace == ScopePage.Dock) PaintDock(g, dock, beat);
        else if (routeFace == ScopePage.Cargo) PaintCargo(g, cargo);
        else PaintObjective(g, objective);
        g.End();
        routeVector.Commit();
        routeDrawn = true;
        routeFaceDrawn = routeFace;
        routeTop = top;
        routeCanvasSeen = canvasSize;
    }

    private void DestroyRoute()
    {
        if (routeRoot != null) UnityEngine.Object.Destroy(routeRoot.gameObject);
        routeRoot = routeSurface = null;
        routeGroup = null;
        routeVector = null;
        routeText = null;
        routeCanvas = null;
        routeDrawn = routeLive = false;
        routeSig = 0;
    }

    private const float RowMid = RouteLayout.RowH * 0.5f;

    private static string RouteCaption(ScopePage face) => face == ScopePage.Approach ? "APP" : face == ScopePage.Dock ? "DOCK" : face == ScopePage.Cargo ? "DROP" : "OBJ";

    private static void RouteRow(ScopeCanvas g, in BoardRect r, string label, ReadOnlySpan<char> value, ReadOnlySpan<char> unit, ScopeTone tone)
    {
        float y = r.Y + RowMid, x = r.Right;
        if (!unit.IsEmpty) x -= g.Text(unit, r.Right, y, Dim, HudType.Label, ScopeAlign.Right) + 4f;
        g.Text(label, r.X, y, Dim, HudType.Label);
        g.Text(value, x, y, tone, HudType.Body, ScopeAlign.Right, true);
    }

    private static void RouteDistance(ScopeCanvas g, in BoardRect r, string label, float metres, AvUnits u, ScopeTone tone)
    {
        ReadOnlySpan<char> s = ScopeStr.Distance("", metres, u, 8);
        int k = Figure(s);
        RouteRow(g, r, label, s.Slice(0, k), s.Slice(k), tone);
    }

    private static int Figure(ReadOnlySpan<char> s)
    {
        int k = 0;
        while (k < s.Length && (char.IsDigit(s[k]) || s[k] == '.' || s[k] == ',' || s[k] == '-')) k++;
        return k;
    }

    private static float Hero(ScopeCanvas g, float x, float y, ReadOnlySpan<char> s, ScopeTone tone)
    {
        int k = Figure(s);
        float w = g.Text(s.Slice(0, k), x, y, tone, HudType.Emphasis, ScopeAlign.Left, true);
        if (k < s.Length) w += 4f + g.Text(s.Slice(k), x + w + 4f, y, Dim, HudType.Label);
        return w;
    }

    private const float ApproachDot = 20f;

    private static int ApproachSig(in ApproachScope d)
    {
        unchecked
        {
            int h = (int)d.Stage * 4 + (d.Pad ? 1 : 0) + (d.HasIls ? 2 : 0);
            h = h * 31 + (int)Math.Round(ApproachMath.LocDots(d.LocDeg) * ApproachDot);
            h = h * 31 + (int)Math.Round(ApproachMath.GsDots(d.GsDeg) * ApproachDot);
            h = h * 31 + (int)(d.DistanceM / 20f);
            h = h * 31 + (int)Math.Round(d.SinkMps * 10f);
            h = h * 31 + (d.Pad ? (int)Math.Round(d.PadX) * 31 + (int)Math.Round(d.PadY) : 0);
            return h * 31 + ((d.Runway ?? d.Field)?.GetHashCode() ?? 0);
        }
    }

    private void PaintApproach(ScopeCanvas g, in ApproachScope d)
    {
        AvUnits u = routeUnits;
        ApproachCross(g, d);
        BoardRect r0 = RouteLayout.RowBesideDial(0);
        g.FitText(d.Runway ?? d.Field ?? (d.Pad ? "PAD" : "RUNWAY"), r0.X, r0.Y + RowMid, r0.W, Ink, HudType.Body, HudType.Label);
        Hero(g, r0.X, RouteLayout.RowBesideDial(1).Y + RowMid, ScopeStr.Distance("", d.DistanceM, u, 8), Hi);
        bool imperial = u == AvUnits.Imperial;
        RouteRow(g, RouteLayout.RowBesideDial(2), "SINK", ScopeStr.Cat("", AvUnitTable.Climb(d.SinkMps, u), imperial ? 0 : 1, null), imperial ? "FPM" : "M/S", d.SinkMps > ApproachMath.SinkCautionMps ? Amber : Ink);
        g.Bar(r0.X, RouteLayout.BarY, r0.W, 3f, ApproachMath.StageProgress(ApproachStage.Intercept, d.Pad, d.DistanceM, 0f, 0f, 0f, 0f), Ink);
    }

    private static void ApproachCross(ScopeCanvas g, in ApproachScope d)
    {
        const float R = 52f;
        float cx = RouteLayout.Dial * 0.5f, cy = RouteLayout.DialTop + RouteLayout.Dial * 0.5f;
        g.Line(cx - R, cy, cx + R, cy, Faint);
        g.Line(cx, cy - R, cx, cy + R, Faint);
        for (int k = -2; k <= 2; k++)
        {
            if (k == 0) continue;
            g.Ring(cx + k * ApproachDot, cy, 2f, Dim);
            g.Ring(cx, cy + k * ApproachDot, 2f, Dim);
        }
        g.Ring(cx, cy, 4f, Hi);
        if (d.Pad)
        {
            float k = (R - 6f) / Math.Max(50f, d.DistanceM);
            g.Box(Mathf.Round(cx + d.PadX * k) - 5f, Mathf.Round(cy - d.PadY * k) - 5f, 11f, 11f, Hi);
        }
        else if (d.HasIls)
        {
            bool off = ApproachMath.LocCaution(d.LocDeg) || ApproachMath.GsCaution(d.GsDeg);
            g.Diamond(cx - ApproachMath.LocDots(d.LocDeg) * ApproachDot, cy + ApproachMath.GsDots(d.GsDeg) * ApproachDot, 6f, off ? Amber : Hi, true);
        }
    }

    private static int DockSig(in DockScope d)
    {
        unchecked
        {
            int h = (int)d.Phase * 2 + (d.ServiceZone ? 1 : 0);
            h = h * 31 + (int)Math.Round(d.RangeM * 3.3f);
            h = h * 31 + (int)Math.Round(DockPage.ConeOf(d) * 3.3f);
            h = h * 31 + (int)Math.Round(d.ClosureMps * 20f);
            h = h * 31 + (int)Math.Round(d.RelX * 4f);
            h = h * 31 + (int)Math.Round(d.RelY * 4f);
            h = h * 31 + (int)Math.Round(d.Fuel * 100f);
            h = h * 31 + (DockPage.OutOfFunnel(d) ? 1 : 0) + (DockPage.TooFastOf(d) ? 2 : 0);
            return h * 31 + (d.Tanker?.GetHashCode() ?? 0);
        }
    }

    private void PaintDock(ScopeCanvas g, in DockScope d, int beat)
    {
        AvUnits u = routeUnits;
        bool bad = DockPage.OutOfFunnel(d), fast = DockPage.TooFastOf(d), fuel = d.Phase == DockPhase.Transfer || d.Phase == DockPhase.Served;
        DockDial(g, d, bad);
        float cv = DockPage.ClosureIn(d.ClosureMps, u);
        string len = DockPage.LengthUnitOf(u);
        BoardRect r0 = RouteLayout.RowBesideDial(0), r3 = RouteLayout.RowBesideDial(3);
        g.FitText(d.Tanker ?? "SKYWELL", r0.X, r0.Y + RowMid, r0.W, Ink, HudType.Body, HudType.Label);
        float hy = RouteLayout.RowBesideDial(1).Y + RowMid;
        if (fuel) Hero(g, r0.X, hy, ScopeStr.Pct((int)Math.Round(d.Fuel * 100f)), Hi);
        else Hero(g, r0.X, hy, ScopeStr.Cat("", DockPage.LengthIn(d.RangeM, u), len), Hi);
        RouteRow(g, RouteLayout.RowBesideDial(2), "CLOSING", ScopeStr.Cat("", cv, cv < 10f ? 1 : 0, null), DockPage.ClosureUnitOf(u), fast ? Amber : Ink);
        if (d.Phase == DockPhase.Engage)
        {
            string call = d.ServiceZone ? "HOLD STEADY" : "HOLD BRAKE";
            float cw = g.Text(call, r3.X + 5f, r3.Y + RowMid, Hi, HudType.Value, ScopeAlign.Left, true);
            g.Box(r3.X, r3.Y + RowMid - 13f, cw + 10f, 26f, Hi, beat == 0 ? 1f : 0.4f);
        }
        else RouteRow(g, r3, "OFFSET", ScopeStr.Cat(d.RelX < 0f ? "L" : "R", Math.Abs(DockPage.LengthIn(d.RelX, u)), d.RelY < 0f ? " D" : " U", Math.Abs(DockPage.LengthIn(d.RelY, u)), null), len, bad ? Amber : Ink);
        if (fuel)
        {
            g.Bar(r0.X, RouteLayout.BarY, r0.W, 3f, d.Fuel, Hi);
            g.BarTick(r0.X, RouteLayout.BarY, r0.W, 3f, d.FuelTarget, Dim);
        }
    }

    private static void DockDial(ScopeCanvas g, in DockScope d, bool bad)
    {
        const float R = 50f, S = R / DockMath.BullseyeR;
        float cx = RouteLayout.Dial * 0.5f, cy = RouteLayout.DialTop + RouteLayout.Dial * 0.5f;
        g.Ring(cx, cy, R, Dim, 0.85f);
        g.Line(cx - R, cy, cx + R, cy, Faint, 1f, 1f, 2f, 4f);
        g.Line(cx, cy - R, cx, cy + R, Faint, 1f, 1f, 2f, 4f);
        ScopeTone ft = bad ? Amber : Ink;
        g.Ring(cx, cy, DockMath.ConePx(DockPage.ConeOf(d)) * S, ft, 0.95f, 1f, ft, 0.04f);
        g.Ring(cx, cy, 4f, Hi, 0.9f);
        float dx = d.RelX * DockMath.PxPerM * S, dy = -d.RelY * DockMath.PxPerM * S, len = (float)Math.Sqrt(dx * dx + dy * dy), lim = R - 3f;
        bool off = len > lim;
        if (off) { dx *= lim / len; dy *= lim / len; }
        ScopeTone dn = bad ? Amber : Hi;
        if (off) g.Ring(cx + dx, cy + dy, 3f, Amber); else g.Ring(cx + dx, cy + dy, 3f, dn, 1f, 1f, dn, 1f);
    }

    private static int CargoSig(in CargoScope d)
    {
        float t = CargoManifestRules.WindowSeconds(d);
        int window = float.IsNaN(t) ? -2 : float.IsPositiveInfinity(t) ? -1 : (int)Math.Ceiling(t);
        int flags = (d.Selected ? 1 : 0) | (d.Safe ? 2 : 0) | (d.Reloading ? 4 : 0) | (d.ZoneAvailable ? 8 : 0) | (d.UsesLandingZone ? 16 : 0) | (d.HasZone ? 32 : 0) | (d.HasReach ? 64 : 0);
        return unchecked(((((((flags * 31 + (int)d.Kind) * 31 + d.Ammo) * 31 + d.Max) * 31 + window) * 31 + (int)(d.DistanceM / 5f)) * 31 + (int)Math.Round(d.BearingDeg)) * 31 + (int)(d.ReachM / 10f));
    }

    private void PaintCargo(ScopeCanvas g, in CargoScope d)
    {
        const float TextX = 22f, W = RouteLayout.W;
        AvUnits u = routeUnits;

        float y = RouteLayout.Row(0).Y + RowMid;
        CargoLight light = CargoManifestRules.Light(d);
        ScopeTone lt = light == CargoLight.Green ? Hi : light == CargoLight.Amber ? Amber : Red;
        g.ToneTick(3f, y - 6f, lt);
        bool cleared = CargoManifestRules.LoadCheck(d) == CargoCheck.Pass && CargoManifestRules.SafetyCheck(d) == CargoCheck.Pass;
        float t = CargoManifestRules.WindowSeconds(d), rw = 0f;
        if (cleared && t > 0f && float.IsPositiveInfinity(t)) rw = g.Text("NOT CLOSING", W, y, Amber, HudType.Label, ScopeAlign.Right, true);
        else if (cleared && t > 0f) rw = g.Text(OpsScopeWords.Clock(t), W, y, Hi, HudType.Value, ScopeAlign.Right, true);
        g.FitText(CargoManifestRules.Hint(d), TextX, y, W - TextX - rw - (rw > 0f ? 8f : 0f), Ink, HudType.Body, HudType.Label);

        if (d.HasZone)
        {
            float ny = RouteLayout.Row(1).Y + RowMid;
            Hero(g, 0f, ny, ScopeStr.Distance("", d.DistanceM, u, 8), CargoManifestRules.InRange(d) ? Hi : Ink);
            int off = (int)Math.Round(Math.Abs(d.BearingDeg));
            ScopeTone st = off > 90 ? Amber : Ink;
            float dw = g.Text(ScopeStr.Cat("", off, "°"), W, ny, st, HudType.Body, ScopeAlign.Right, true);
            g.Chevron(W - dw - 10f, ny, d.BearingDeg, 5f, st, true);
        }

        if (d.HasZone && d.HasReach) RouteDistance(g, Gutter(RouteLayout.Row(2), TextX), "REACH", d.ReachM, u, CargoManifestRules.InRange(d) ? Hi : Ink);

        RouteRow(g, Gutter(RouteLayout.Row(3), TextX), CargoManifestRules.KindWord(d.Kind), ScopeStr.Cat("", d.Ammo, "/", d.Max, null), default, Ink);
    }

    private static BoardRect Gutter(in BoardRect r, float x) => new BoardRect(r.X + x, r.Y, r.W - x, r.H);

    private static int NearestRing(in ObjectiveScope d)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < d.RingCount && d.Rings != null && i < d.Rings.Length; i++)
        {
            float dist = ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.Rings[i].X, d.Rings[i].Z);
            if (dist < bestD) { bestD = dist; best = i; }
        }
        return best;
    }

    private static int ObjectiveSig(in ObjectiveScope d)
    {
        int ring = NearestRing(d), threat = 0;
        if (ring >= 0)
        {
            SamExposure e = ObjectiveMath.Expose(d.Rings[ring], d.OwnX, d.OwnZ, d.OwnAgl);
            threat = ((int)d.Rings[ring].Kind * 2 + (e.Inside ? 1 : 0)) * 4096 + (int)(e.DistanceM / 10f) + 1;
        }
        float own = ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.X, d.Z);
        return unchecked(((((((((d.Id * 31 + d.Current) * 31 + d.PhaseCount) * 31 + (int)ObjectiveMath.Line(d)) * 31 + (int)Math.Round(ObjectiveMath.Progress(d) * 100f)) * 31 + (int)(own / 5f)) * 31 +
            (int)Math.Round(ObjectiveMath.Relative(ObjectiveMath.Bearing(d.X - d.OwnX, d.Z - d.OwnZ), d.OwnHeading) / 3f)) * 31 + (int)Math.Ceiling(d.Left)) * 31 + (int)(d.Radius / 10f)) * 31 + threat);
    }

    private void PaintObjective(ScopeCanvas g, in ObjectiveScope d)
    {
        const float W = RouteLayout.W, DialX = W - 20f;
        AvUnits u = routeUnits;
        g.FitText(d.Title, 0f, RouteLayout.Row(0).Y + RowMid, W - 44f, Ink, HudType.Body, HudType.Label);

        float ny = RouteLayout.Row(1).Y + RowMid, own = ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.X, d.Z);
        bool inZone = own <= d.Radius;
        if (d.HasMarker)
        {
            Hero(g, 0f, ny, ScopeStr.Distance("", inZone ? own : own - d.Radius, u, 8), Hi);
            float rel = ObjectiveMath.Relative(ObjectiveMath.Bearing(d.X - d.OwnX, d.Z - d.OwnZ), d.OwnHeading);
            g.Ring(DialX, ny, 15f, Faint);
            g.Line(DialX, ny - 17f, DialX, ny - 13f, Dim);
            ScopeCanvas.Polar(rel, 13f, out float tx, out float ty);
            g.Line(DialX, ny, DialX + tx, ny + ty, Hi);
            g.Chevron(DialX + tx, ny + ty, rel, 5f, Hi, true);
            g.Ring(DialX, ny, 2f, Ink, 1f, 1f, Ink, 1f);
            if (inZone) g.Ring(DialX, ny, 19f, Hi, 0.7f);
        }
        if (d.Total > 0f && d.Left > 0f)
        {
            float rx = DialX - 24f;
            bool low = ObjectiveMath.DeadlineLow(d.Left);
            float cw = g.Text(OpsScopeWords.Clock(d.Left), rx, ny, low ? Amber : Hi, HudType.Value, ScopeAlign.Right, true);
            g.Text("DUE", rx - cw - 4f, ny, Dim, HudType.Label, ScopeAlign.Right);
        }

        int ring = NearestRing(d);
        if (ring >= 0)
        {
            SamExposure e = ObjectiveMath.Expose(d.Rings[ring], d.OwnX, d.OwnZ, d.OwnAgl);
            RouteDistance(g, RouteLayout.Row(2), ObjectiveMath.Kind(d.Rings[ring].Kind), e.DistanceM, u, e.Inside ? Amber : Ink);
        }

        float y3 = RouteLayout.Row(3).Y + RowMid;
        float zw = g.Text("ZONE", 0f, y3, Dim, HudType.Label);
        g.Text(ScopeStr.Distance("", d.Radius, u, 8), zw + 6f, y3, Ink, HudType.Body);
        if (ObjectiveMath.Line(d) == ObjectiveLine.Progress)
        {
            float progress = ObjectiveMath.Progress(d);
            g.Text(ScopeStr.Pct((int)Math.Round(progress * 100f)), W, y3, Ink, HudType.Body, ScopeAlign.Right, true);
            g.Bar(0f, RouteLayout.BarY, W, 3f, progress, Hi);
        }
    }
}
