using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The part of the HUD board that draws the message column under the log and radio chatter: the current notice, wrapped or
/// paged, then short game cues, while hiding the game's own cue texts.
/// </summary>
internal sealed partial class StatusPanel
{
    private const int CueQuads = 120;
    private const float AdvisoryW = 480f, AdvisoryText = 16f;

    private readonly CueLog cueLog = CueFeed.Log;
    private readonly NativeCues cueNatives = new NativeCues();
    private readonly Cue[] cueShown = new Cue[CueLog.MaxShown];
    private CornerLayer cueLayer;
    private float cueBottom, cueLit;

    private int cueCount, cueCharge, cueSig;
    private Vector2 seenCueCanvas;

    private bool cueFinding = true;
    private float cueFindAt;

    private TickerLine noticeLine;
    private bool noticeHas, noticeOn;
    private string tickerWords, tickerSecond, tickerCount, tickerSourceText, tickerSourceDetail;
    private int tickerSourceCount, tickerSourcePhase, tickerStep, tickerHash, tickerMode = -1;
    private bool tickerWrapped;
    private HudTone tickerSourceTone;

    private void CueFrame(bool tick)
    {
        float clock = Time.timeSinceLevelLoad;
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
            // Default takes over every cue source (as CueFeed.Capture keeps them all); the other styles only the Action cues.
            if ((HudLooks.Default || source == CueSource.Action) && cueNatives.Held(source) && cueLog.Healthy(source, clock, cueNatives.Showing(source))) charge |= 1 << s;
        }
        CueFeed.Charge = charge;
        BoardDeclutter level = Options.Declutter;
        bool minimal = level == BoardDeclutter.Minimal;
        int shown = charge == 0 || minimal ? 0 : cueLog.Select(clock, level, charge, cueShown);
        int signature = CueLog.Signature(clock, level, charge, cueShown, shown) * 31 + (int)(Mathf.Clamp01(Options.Shade) * 100f);
        Vector2 canvasSize = canvasRect.rect.size;
        signature = (signature * 31 + Mathf.RoundToInt(AdvisoryTop())) * 31 + HudLooks.Version;
        noticeOn = noticeHas && (!minimal || noticeLine.Channel == HudBus.Prompt) && Options.ShowTicker && !(rwrOpen && (noticeLine.Channel == "rwr" || noticeLine.Channel == "missile"));
        signature = signature * 31 + NoticeSignature();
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

        bool up = cueCharge != 0 && cueLayer != null && cueLayer.Root != null && cueLayer.Root.gameObject.activeInHierarchy;
        for (int s = 0; s < 4; s++) cueNatives.Hide((CueSource)s, up && (cueCharge >> s & 1) != 0);
    }

    private void HideCueTree()
    {
        if (cueLayer != null) AvLay.Show(cueLayer.Root, false);
        cueBottom = cueLit = 0f;
        cueCount = 0;
    }

    private void StandDownCues()
    {
        CueFeed.Charge = 0;
        HideCueTree();
        if (!DynamicMap.mapMaximized)
            for (int s = 0; s < 4; s++) cueNatives.Hide((CueSource)s, false);
        cueCharge = 0;
        cueSig = 0;
    }

    private void PaintCues(float clock, int shown)
    {
        if (!EnsureCornerLayer(ref cueLayer, "BoscaliCues", "Cues", CueQuads, "scope.cues")) return;
        const float pitch = CueLayout.Pitch;
        float top = AdvisoryTop();
        BoardDeclutter level = Options.Declutter;
        int cap = level == BoardDeclutter.Full ? CueLog.MaxShown : 1;
        int lead = noticeOn ? (tickerSecond != null && cap > 1 ? 2 : 1) : 0, cues = Mathf.Min(shown, cap - lead), rows = lead + cues;
        ScopeCanvas g = BeginCornerLayer(cueLayer, level == BoardDeclutter.Full, out _, out _);
        float widest = lead > 0 ? NoticeW() : 0f, lit = lead;
        for (int i = 0; i < cues; i++) widest = Mathf.Max(widest, ScopeCanvas.TextW(cueShown[i].Text, HudType.Body));
        if (rows > 0) g.Plate(0f, top - 4f, Mathf.Min(AdvisoryW, widest + 30f), rows * pitch + 8f, false, PlateCut.BottomRight);
        if (lead > 0) PaintNotice(g, top, lead);
        for (int i = 0; i < cues; i++)
            lit = Mathf.Max(lit, DrawCue(g, cueShown[i], Mathf.Round(top + lead * pitch + CueLayout.Offset(cueShown, i, clock)), clock));
        g.End();
        cueLayer.Surface.Vector.Commit();
        cueCount = rows;
        cueBottom = rows > 0 ? top + rows * pitch + 4f : 0f;
        cueLit = lit;
    }

    // Same 1080-ref conversion as ChatterStrip.Top(), so the comms and the advisory stack flush under the game's feed; Default stacks them under the mod event log.
    private float CommsTop() => HudLooks.Default ? LeftHudStack.CommsTop : LeftHudStack.NativeFeedBottomPx > 0f ? LeftHudStack.NativeFeedBottomPx * pixel / baseUnit + 6f : HudZones.Margin;

    private float AdvisoryTop() => Mathf.Round(HudLooks.Default ? LeftHudStack.CueTop : Mathf.Max(LeftHudStack.CommsBottom + 8f, CommsTop()));

    private void PrepareTicker(in TickerLine line)
    {
        // The text can change on a feed refresh, or at a page boundary. Other frames reuse the prepared page.
        int step = (int)(line.Age / NoticeTicker.PhaseSeconds), mode = TwoRowNotice ? 1 : 0;
        bool changed = tickerWords == null || tickerMode != mode || tickerSourceText != line.Text || tickerSourceDetail != line.Detail || tickerSourceTone != line.Tone;
        if (!changed && tickerStep == step && tickerSourceCount == line.Count) return;
        tickerStep = step;
        int phase = NoticeTicker.Phase(line);
        if (changed || (mode == 0 && tickerSourcePhase != phase))
        {
            tickerMode = mode;
            tickerSourceText = line.Text;
            tickerSourceDetail = line.Detail;
            tickerSourcePhase = phase;
            tickerSourceTone = line.Tone;
            if (mode == 1) WrapNotice(line);
            else { tickerWords = NoticeTicker.Words(line, phase); tickerSecond = null; }
            // Default writes every left-column line in capitals, like its event log and comms.
            if (HudLooks.Default) { tickerWords = tickerWords.ToUpperInvariant(); tickerSecond = tickerSecond?.ToUpperInvariant(); }
        }
        if (tickerSourceCount != line.Count)
        {
            tickerSourceCount = line.Count;
            tickerCount = NoticeTicker.CountWord(line);
        }
        tickerHash = unchecked(((tickerWords.GetHashCode() * 31 + (tickerSecond?.GetHashCode() ?? 0)) * 31 + (tickerCount?.GetHashCode() ?? 0)) * 31 + (int)line.Tone);
    }

    // Default shows a notice whole: a long line wraps onto a second row, otherwise its detail takes that row. Paging every 3 s cut sentences mid-way.
    private bool TwoRowNotice => HudLooks.Default && Options.Declutter == BoardDeclutter.Full;

    private void WrapNotice(in TickerLine line)
    {
        string text = line.Text ?? "";
        int budget = Math.Max(8, (int)((AdvisoryW - WordsX - 14f) / ScopeCanvas.TextW("M", HudType.Body)));
        int pages = NoticeTicker.PageCount(text, budget);
        tickerWords = NoticeTicker.Page(text, 0, budget);
        tickerWrapped = pages > 1;
        tickerSecond = tickerWrapped ? NoticeTicker.Page(text, 1, budget) + (pages > 2 ? "…" : "") : string.IsNullOrEmpty(line.Detail) ? null : line.Detail;
    }

    private int NoticeSignature()
    {
        if (!noticeOn) return 0;
        PrepareTicker(noticeLine);
        return tickerHash;
    }

    private float NoticeW()
    {
        float w = ScopeCanvas.TextW(tickerWords, HudType.Body);
        if (tickerCount != null) w += 10f + ScopeCanvas.TextW(tickerCount, HudType.Label);
        return tickerSecond == null ? w : Mathf.Max(w, ScopeCanvas.TextW(tickerSecond, HudType.Body));
    }

    // Default lines its rows up with the event log and comms (the original 3x12 tick at x 15, words at 24); Vanilla+ keeps its tall tick.
    private static float WordsX => HudLooks.Default ? CueLayout.Left + CueLayout.TextInset : AdvisoryText;

    private static void RowTick(ScopeCanvas g, float y, ScopeTone tone, float alpha)
    {
        if (HudLooks.Default) g.ToneTick(CueLayout.Left + 3f, y + CueLayout.Pitch * 0.5f - 6f, tone, alpha);
        else g.ToneTick(6f, y + 4f, tone, alpha, 4f, 18f);
    }

    // Red is reserved for the banner, so warning-tone notices share the caution amber.
    private void PaintNotice(ScopeCanvas g, float y, int rows)
    {
        bool warn = noticeLine.Tone >= HudTone.Caution;
        ScopeTone tone = warn ? Amber : Ink;
        float cy = y + CueLayout.Pitch * 0.5f, room = AdvisoryW - WordsX - 14f;
        if (warn) RowTick(g, y, Amber, 1f);
        if (tickerCount != null)
        {
            float countW = ScopeCanvas.TextW(tickerCount, HudType.Label), wordsRoom = room - countW - 10f, wordsW = Mathf.Min(ScopeCanvas.TextW(tickerWords, HudType.Body), wordsRoom);
            g.Text(tickerCount, WordsX + wordsW + 10f, cy, tone, HudType.Label, ScopeAlign.Left, true);
            room = wordsRoom;
        }
        g.FitText(tickerWords, WordsX, cy, room, tone, HudType.Body, HudType.Label, ScopeAlign.Left, warn);
        if (rows < 2 || tickerSecond == null) return;
        // A wrapped sentence keeps its weight; a detail row reads quieter.
        g.FitText(tickerSecond, WordsX, cy + CueLayout.Pitch, AdvisoryW - WordsX - 14f, tickerWrapped ? tone : warn ? Amber : Dim, HudType.Body, HudType.Label, ScopeAlign.Left, warn && tickerWrapped);
    }

    private float DrawCue(ScopeCanvas g, Cue cue, float y, float clock)
    {
        float alpha = CueTimeline.Alpha(cue.Age(clock), cue.Life);
        if (alpha <= 0f || string.IsNullOrEmpty(cue.Text)) return 0f;
        bool warn = cue.Severity != CueSeverity.Normal;
        // Default: every row carries its tick and alerts stay red.
        ScopeTone tone = !warn ? Ink : HudLooks.Default && cue.Severity == CueSeverity.Alert ? Red : Amber;
        if (warn || HudLooks.Default) RowTick(g, y, warn ? tone : Dim, alpha);
        g.Text(cue.Text, WordsX, y + CueLayout.Pitch * 0.5f, tone, HudType.Body, ScopeAlign.Left, warn, alpha);
        return alpha;
    }

    private void DestroyCues()
    {
        CueFeed.Charge = 0;
        cueNatives.Dispose();
        cueLog.Clear();
        DestroyCornerLayer(ref cueLayer);
        cueBottom = cueLit = 0f;
        cueCount = cueCharge = cueSig = 0;
        noticeHas = noticeOn = false;
        tickerWords = tickerSecond = tickerCount = tickerSourceText = tickerSourceDetail = null;
        tickerMode = -1;
        tickerSourceCount = 0;
        seenCueCanvas = default;
    }
}

/// <summary>
/// The part of the HUD board that draws the route card for whichever is active: landing approach cross, tanker docking
/// dial, cargo drop or mission objective with distance and bearing.
/// </summary>
internal sealed partial class StatusPanel
{
    private const int RouteQuads = 480;

    private CornerLayer routeLayer;

    private ScopePage routeFace;
    private bool routeLive;
    private AvUnits routeUnits;

    private bool routeDrawn;
    private ScopePage routeFaceDrawn;
    private float routeTop;
    private Vector2 routeCanvasSeen;
    private int routeSig, routeLook = -1;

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
        pageLive[(int)ScopePage.Cargo] = ScopeBus.TryRead(out CargoScope cargoProbe) && CargoManifestRules.Present(cargoProbe);
        pageLive[(int)ScopePage.Objective] = PollPage(pages[(int)ScopePage.Objective], silent);
        UpdateRoute();
    }

    private void RouteFrame(bool tick)
    {
        if (!routeLive || canvasRect == null || Options.Declutter == BoardDeclutter.Minimal) { HideRoute(); return; }
        float canvasW = canvasRect.rect.width;
        ZoneRect zone = HudZones.Ref(HudZone.Route, canvasW / baseUnit);

        float top = Mathf.Round(zone.Y);
        Vector2 canvasSize = canvasRect.rect.size;
        bool moved = !routeDrawn || routeFaceDrawn != routeFace || top != routeTop || canvasSize != routeCanvasSeen || routeLook != HudLooks.Version;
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
        if (routeLayer != null) AvLay.Show(routeLayer.Root, false);
        routeDrawn = false;
    }

    private void StandDownRoute()
    {
        HideRoute();
        routeSig = 0;
        routeLive = false;
    }

    private void PaintRoute(in ZoneRect zone, float top, Vector2 canvasSize, bool moved)
    {
        if (!EnsureCornerLayer(ref routeLayer, "BoscaliRoute", "Route", RouteQuads, "scope.route")) return;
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

        ScopeHeadline hl = routeFace == ScopePage.Cargo
            ? new ScopeHeadline { Text = CargoManifestRules.Status(cargo), Tone = CargoManifestRules.Light(cargo) == CargoLight.Green ? Hi : Amber }
            : HeadlineOf(pages[(int)routeFace]);
        sig = unchecked(((((sig * 31 + (int)routeFace) * 31 + (int)routeUnits) * 31 + (furniture ? 1 : 0)) * 31 + (hl.Text?.GetHashCode() ?? 0)) * 31 + (int)hl.Tone);
        if (!moved && sig == routeSig) return;
        routeSig = sig;

        ScopeCanvas g = BeginCornerLayer(routeLayer, furniture, out _, out _);
        g.Plate(zone.X - 6f, top - 4f, zone.W + 12f, RouteLayout.H + 8f, false, PlateCut.BottomRight);
        g.Origin(zone.X, top);
        HeaderShelf(g, RouteLayout.W, RouteCaption(routeFace), hl.Text, hl.Tone, hl.Flash, true);
        if (routeFace == ScopePage.Approach) PaintApproach(g, approach);
        else if (routeFace == ScopePage.Dock) PaintDock(g, dock);
        else if (routeFace == ScopePage.Cargo) PaintCargo(g, cargo);
        else PaintObjective(g, objective);
        g.End();
        routeLayer.Surface.Vector.Commit();
        routeDrawn = true;
        routeLook = HudLooks.Version;
        routeFaceDrawn = routeFace;
        routeTop = top;
        routeCanvasSeen = canvasSize;
    }

    private void DestroyRoute()
    {
        DestroyCornerLayer(ref routeLayer);
        routeDrawn = routeLive = false;
        routeSig = 0;
    }

    private const float RowMid = RouteLayout.RowH * 0.5f;

    private static string RouteCaption(ScopePage face) => face == ScopePage.Approach ? MfdStrings.Scope.App : face == ScopePage.Dock ? MfdStrings.Scope.Dock : face == ScopePage.Cargo ? MfdStrings.Scope.Drop : MfdStrings.Scope.Obj;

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
        g.FitText(d.Runway ?? d.Field ?? (d.Pad ? MfdStrings.Scope.Pad : MfdStrings.Scope.Runway), r0.X, r0.Y + RowMid, r0.W, Ink, HudType.Body, HudType.Label);
        Hero(g, r0.X, RouteLayout.RowBesideDial(1).Y + RowMid, ScopeStr.Distance("", d.DistanceM, u, 8), Hi);
        bool imperial = u == AvUnits.Imperial;
        RouteRow(g, RouteLayout.RowBesideDial(2), MfdStrings.Scope.Sink, ScopeStr.Cat("", AvUnitTable.Climb(d.SinkMps, u), imperial ? 0 : 1, null), imperial ? "FPM" : "M/S", d.SinkMps > ApproachMath.SinkCautionMps ? Amber : Ink);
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

    private void PaintDock(ScopeCanvas g, in DockScope d)
    {
        AvUnits u = routeUnits;
        bool bad = DockPage.OutOfFunnel(d), fast = DockPage.TooFastOf(d), fuel = d.Phase == DockPhase.Transfer || d.Phase == DockPhase.Served;
        DockDial(g, d, bad);
        float cv = DockPage.ClosureIn(d.ClosureMps, u);
        string len = DockPage.LengthUnitOf(u);
        BoardRect r0 = RouteLayout.RowBesideDial(0), r3 = RouteLayout.RowBesideDial(3);
        g.FitText(d.Tanker ?? MfdStrings.Scope.Skywell, r0.X, r0.Y + RowMid, r0.W, Ink, HudType.Body, HudType.Label);
        float hy = RouteLayout.RowBesideDial(1).Y + RowMid;
        if (fuel) Hero(g, r0.X, hy, ScopeStr.Pct((int)Math.Round(d.Fuel * 100f)), Hi);
        else Hero(g, r0.X, hy, ScopeStr.Cat("", DockPage.LengthIn(d.RangeM, u), len), Hi);
        RouteRow(g, RouteLayout.RowBesideDial(2), MfdStrings.Scope.Closing, ScopeStr.Cat("", cv, cv < 10f ? 1 : 0, null), DockPage.ClosureUnitOf(u), fast ? Amber : Ink);
        if (d.Phase == DockPhase.Engage)
        {
            string call = d.ServiceZone ? "HOLD STEADY" : "HOLD BRAKE";
            float cw = g.Text(call, r3.X + 5f, r3.Y + RowMid, Hi, HudType.Value, ScopeAlign.Left, true);
            g.Box(r3.X, r3.Y + RowMid - 13f, cw + 10f, 26f, Hi, 1f);
        }
        else RouteRow(g, r3, MfdStrings.Scope.Offset, ScopeStr.Cat(d.RelX < 0f ? MfdStrings.Scope.OffsetLeft : MfdStrings.Scope.OffsetRight, Math.Abs(DockPage.LengthIn(d.RelX, u)), d.RelY < 0f ? MfdStrings.Scope.OffsetDownSuffix : MfdStrings.Scope.OffsetUpSuffix, Math.Abs(DockPage.LengthIn(d.RelY, u)), null), len, bad ? Amber : Ink);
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
        if (cleared && t > 0f && float.IsPositiveInfinity(t)) rw = g.Text(MfdStrings.Scope.NotClosing, W, y, Amber, HudType.Label, ScopeAlign.Right, true);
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

        if (d.HasZone && d.HasReach) RouteDistance(g, Gutter(RouteLayout.Row(2), TextX), MfdStrings.Scope.Reach, d.ReachM, u, CargoManifestRules.InRange(d) ? Hi : Ink);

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
            g.Text(MfdStrings.Scope.Due, rx - cw - 4f, ny, Dim, HudType.Label, ScopeAlign.Right);
        }

        int ring = NearestRing(d);
        if (ring >= 0)
        {
            SamExposure e = ObjectiveMath.Expose(d.Rings[ring], d.OwnX, d.OwnZ, d.OwnAgl);
            RouteDistance(g, RouteLayout.Row(2), ObjectiveMath.Kind(d.Rings[ring].Kind), e.DistanceM, u, e.Inside ? Amber : Ink);
        }

        float y3 = RouteLayout.Row(3).Y + RowMid;
        float zw = g.Text(MfdStrings.Scope.Zone, 0f, y3, Dim, HudType.Label);
        g.Text(ScopeStr.Distance("", d.Radius, u, 8), zw + 6f, y3, Ink, HudType.Body);
        if (ObjectiveMath.Line(d) == ObjectiveLine.Progress)
        {
            float progress = ObjectiveMath.Progress(d);
            g.Text(ScopeStr.Pct((int)Math.Round(progress * 100f)), W, y3, Ink, HudType.Body, ScopeAlign.Right, true);
            g.Bar(0f, RouteLayout.BarY, W, 3f, progress, Hi);
        }
    }
}
