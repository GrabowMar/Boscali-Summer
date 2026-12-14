using System;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Scope;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Presentation.Scope;
using BoscaliSummer.Features.Cockpit.Presentation.Scope.Pages;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

internal sealed partial class StatusPanel
{
    private const float FlashHz = 3f;
    private ScopePageBase[] pages;

    private readonly ScopePageBase[] slotPages = new ScopePageBase[ScopeLayout.MaxSlots];
    private readonly bool[] slotOpen = new bool[ScopeLayout.MaxSlots];
    private readonly float[] slotHeight = new float[ScopeLayout.MaxSlots], slotFull = new float[ScopeLayout.MaxSlots];
    private bool rwrOpen, rwrWarn;
    private readonly bool[] pageLive = new bool[CuePriority.PageCount];
    private readonly System.Collections.Generic.HashSet<int> failed = new System.Collections.Generic.HashSet<int>();
    private int lastPhase = -1;

    private BoardEffective allow;
    private bool hasBoard;

    private float presentedAt;

    private bool beat => shellBeat || scopeBeat || header.Beat;
    private float now;

    private Vector2 swayShift, rootBase, boardShift;

    private float boxFromRight;

    public RectF BoardBox { get; private set; }

    private float pixel = 1f, phaseX, phaseY;
    private AvUnits units;
    private MissionDashboardStatus missionStatus;
    private bool hasMission;

    private void BuildBoard()
    {
        pages = ScopePages.Create();
        Array.Clear(slotPages, 0, slotPages.Length);
        Array.Clear(slotOpen, 0, slotOpen.Length);
        Array.Clear(slotHeight, 0, slotHeight.Length);
        rwrOpen = rwrWarn = false;
        Array.Clear(pageLive, 0, pageLive.Length);
        for (int i = 0; i < transitions.Length; i++) transitions[i].Reset();
        wipeSoundKey = int.MinValue;
        lampChange.Reset();
        lastPhase = -1;
        hasBoard = false;
    }

    private void DestroyBoard()
    {
        pages = null;
        Array.Clear(slotPages, 0, slotPages.Length);
        Array.Clear(slotOpen, 0, slotOpen.Length);
        Array.Clear(slotBeat, 0, slotBeat.Length);
        rwrOpen = rwrWarn = false;
        wingPainted = false;
        hasBoard = false;
        headerFault = false;
        shellUsed = false;
        paintedLook = -1;
        tickerWords = tickerSourceText = null;
    }

    private static ScopePalette Palette()
    {
        HudTokens t = VanillaHudStyle.Tokens;
        return new ScopePalette(t.InkRgba, t.CautionRgba, t.WarningRgba);
    }

    public HudFeedStore Feed;

    public void Present(BoardFrame frame)
    {
        if (root == null) return;
        noticeHas = frame.HasTicker;
        noticeLine = frame.Ticker;
        routeUnits = frame.Units;
        hasMission = MissionState.TryReadDashboard(out missionStatus);

        if (!Options.Enabled)
        {
            if (Options.Corners) PollRoutePages(frame.Now);
            else { Array.Clear(pageLive, 0, pageLive.Length); routeLive = false; }
            HideBoard();
            MeasurePixel();
            allow = Options.Effective();
            MeasureScreen();
            hasBoard = true;
            presentedAt = Time.unscaledTime;
            CornersFrame(true, true);
            return;
        }

        now = frame.Now;
        units = frame.Units;

        SystemStates systems = frame.Systems;
        systems.Fuel = frame.Fuel;
        systems.Damage = frame.Damage;
        airframeDamage = frame.Damage;
        if (ScopeBus.TryRead(out SystemsScope sys))
        {
            systems.Heat = sys.Heat;
            systems.AcesInbound = sys.AcesInbound;
        }
        else systems.Heat = float.NaN;
        HudLamps.Fill(systems, lamps);
        HudThreats.Fill(frame.Threat, threatLamps);

        MeasurePixel();

        ScopeCanvas.TypeScale = Math.Min(Core.Game.VanillaHudStyle.TextScale, NativeType.BoardTextMax);
        float keepBoost = ScopeCanvas.TextBoost;
        ScopeCanvas.TextBoost = HudType.BoardBoost;
        try
        {
            allow = Options.Effective();
            var voiced = new ScopeEnv(now, frame.Units, Notice);
            var silent = new ScopeEnv(now, frame.Units, null);
            if (systemsNotice == null) systemsNotice = NoticeFromSystems;
            var systemsEnv = new ScopeEnv(now, frame.Units, systemsNotice);
            bool scopesOn = Options.ScopeMode != BoardScopeMode.Off;
            for (int i = 0; i < pages.Length; i++)
            {
                var id = (ScopePage)i;
                if (id == ScopePage.Cargo)
                {
                    pageLive[i] = ScopeBus.TryRead(out CargoScope cargoProbe) && CargoManifestRules.Present(cargoProbe);
                    continue;
                }
                if (pages[i] == null || (!scopesOn && id == ScopePage.Shot))
                {
                    pageLive[i] = false;
                    continue;
                }
                ScopeEnv env = !CuePriority.Has(allow.Voiced, id) ? silent : id == ScopePage.Systems ? systemsEnv : voiced;
                pageLive[i] = PollPage(pages[i], env);
            }
            UpdateRoute();
            PickPanels(frame.Threat);
            PollStores();
            MeasureScreen();
            boardStack = StackWanted;

            PresentLamps(frame);
            PresentGauges();
            if (!noticeHas && Options.Corners && Options.ShowTicker && Feed != null)
            {
                int visible = gaugeCount;
                while (visible > 0 && gaugeRow[visible - 1] > 1) visible--;
                noticeHas = Feed.Status(shown.AsSpan(0, visible), out noticeLine);
            }
        }
        finally { ScopeCanvas.TextBoost = keepBoost; }
        hasBoard = true;
        Repaint(true);
        presentedAt = Time.unscaledTime;
        CornersFrame(true, true);
    }

    private void PickPanels(in ThreatPicture threat)
    {
        ushort liveMask = 0;
        for (int i = 0; i < pageLive.Length; i++) if (pageLive[i]) liveMask |= CuePriority.Bit((ScopePage)i);
        bool on = Options.ScopeMode != BoardScopeMode.Off, minimal = Options.Declutter == BoardDeclutter.Minimal;
        if (HudLooks.Default)
        {
            // The RWR shelf always stands under the bar and opens for live threats; fires and wing pages stack under it.
            rwrOpen = on && ScopePick.RwrOpen(liveMask, threat.Missiles > 0);
            rwrWarn = rwrOpen && threat.Missiles > 0;
            bool fires = ScopePick.Fires(liveMask, out ScopePage host) && on;
            float rwrH = on ? ScopeLayout.RwrHeight(rwrOpen) : 0f, firesH = fires ? ScopeLayout.FiresHeight(host) : 0f;
            if (fires && pages[(int)host] is ShotPage shots) firesH = shots.Height;
            bool wing = on && pageLive[(int)ScopePage.Wing];
            SetSlot(ScopeLayout.SlotRwr, on ? pages[(int)ScopePage.Threat] : null, rwrH);
            SetSlot(ScopeLayout.SlotFires, fires ? pages[(int)host] : null, firesH);
            SetSlot(ScopeLayout.SlotWing, wing ? pages[(int)ScopePage.Wing] : null, ScopeLayout.WingH);
            return;
        }
        rwrOpen = on && ScopePick.RwrOpen(threat.Missiles, threat.SinceLock) && (!minimal || threat.Missiles > 0);
        rwrWarn = rwrOpen && threat.Missiles > 0;
        bool strike = on && !rwrOpen && !minimal && CuePriority.Has(liveMask, ScopePage.Strike);
        SetSlot(ScopeLayout.SlotRwr, rwrOpen ? pages[(int)ScopePage.Threat] : null, ScopeLayout.Full);
        SetSlot(ScopeLayout.SlotFires, strike ? pages[(int)ScopePage.Strike] : null, ScopeLayout.Full);
        SetSlot(ScopeLayout.SlotWing, null, 0f);
    }

    private void SetSlot(int slot, ScopePageBase page, float height)
    {
        slotOpen[slot] = page != null;
        slotHeight[slot] = page != null ? height : 0f;
        if (page == null) return;
        slotPages[slot] = page;
        slotFull[slot] = slot == ScopeLayout.SlotRwr ? ScopeLayout.Full : height;
    }

    private bool SlotBody(int slot) => slotOpen[slot] && (slot != ScopeLayout.SlotRwr || rwrOpen);

    public RectF KeepClearBox => root != null && root.gameObject.activeInHierarchy ? BoardBox : default;

    // Canvas units below the board's top-left: the bars' bottom, and the left of the column under them (+inf when none).
    private float laneCut, laneLeft = float.PositiveInfinity;

    /// <summary>The board box for a lane whose top is laneTop px down the screen. Default's board is an L (bar on top, page column on the right),
    /// so a lane below the bars dodges only the column.</summary>
    public bool TryGetLaneBox(float laneTop, out float left, out float top, out float right, out float bottom)
    {
        if (!TryGetScreenBox(out left, out top, out right, out bottom)) return false;
        if (!(laneCut > 0f) || laneTop < top + laneCut / pixel) return true;
        top += laneCut / pixel;
        left = float.IsInfinity(laneLeft) ? right : left + laneLeft / pixel;
        return true;
    }

    private static float ColumnX(in BoardRect r) => r.Present ? r.X : float.PositiveInfinity;

    /// <summary>Top of the cam-feed row (canvas units, centre origin, y up) from the last cluster frame; NaN when no feed shows.</summary>
    public float FeedTop = float.NaN;

    public bool ShowsWing => wingPainted && root != null && root.gameObject.activeInHierarchy;

    private bool wingPainted;

    public bool TryGetScreenBox(out float left, out float top, out float right, out float bottom)
    {
        RectF box = KeepClearBox;
        left = top = right = bottom = 0f;
        if (box.Width <= 0f || !(pixel > 0f)) return false;
        left = (box.Left + screenW * 0.5f) / pixel;
        right = (box.Right + screenW * 0.5f) / pixel;
        top = (screenH * 0.5f - box.Top) / pixel;
        bottom = (screenH * 0.5f - box.Bottom) / pixel;
        return true;
    }

    public void ApplySway(float x, float y, float tearBoardX = 0f, float tearLeftX = 0f)
    {
        if (root == null || !(pixel > 0f)) return;
        float perUnit = baseUnit / pixel;
        var shift = new Vector2(VisorSway.Pixels(x, perUnit) * pixel, VisorSway.Pixels(y, perUnit) * pixel);

        var nextBoard = shift + new Vector2(VisorSway.Pixels(tearBoardX, perUnit) * pixel, 0f);
        var leftShift = shift + new Vector2(VisorSway.Pixels(tearLeftX, perUnit) * pixel, 0f);
        if (nextBoard != boardShift)
        {
            boardShift = nextBoard;
            root.anchoredPosition = rootBase + boardShift;
        }
        if (leftShift == swayShift) return;
        if (shadeBand != null && shift.y != swayShift.y) shadeBand.rectTransform.anchoredPosition = shadeBandBase - new Vector2(0f, shift.y);
        swayShift = leftShift;
        PlaceCornerRoots();
    }

    private Action<string, HudTone, string, string> systemsNotice;

    private void NoticeFromSystems(string channel, HudTone tone, string text, string detail)
    {
        if (allow.Posts(ScopePage.Systems, tone)) Notice?.Invoke(channel, tone, text, detail);
    }

    private bool PollPage(ScopePageBase p, in ScopeEnv env)
    {
        if (p == null) return false;
        try { return p.Poll(env); }
        catch (Exception e) { ReportOnce(p, e); return false; }
    }

    private ScopeHeadline HeadlineOf(ScopePageBase p)
    {
        if (p == null) return default;
        try { return p.Headline(); }
        catch (Exception e) { ReportOnce(p, e); return default; }
    }

    private void MeasurePixel()
    {
        pixel = 1f;
        phaseX = phaseY = 0f;
        if (dock == null || rootCanvas == null) return;
        Camera cam = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
        if (cam == null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) return;
        Vector2 origin = RectTransformUtility.WorldToScreenPoint(cam, dock.TransformPoint(Vector3.zero));
        Vector2 across = RectTransformUtility.WorldToScreenPoint(cam, dock.TransformPoint(new Vector3(100f, 0f, 0f)));
        float perUnit = Mathf.Abs(across.x - origin.x) / 100f;
        if (!(perUnit > 0.05f && perUnit < 20f)) return;
        pixel = 1f / perUnit;
        phaseX = (Mathf.Ceil(origin.x - 0.001f) - origin.x) * pixel;
        phaseY = (Mathf.Ceil(origin.y - 0.001f) - origin.y) * pixel;
    }

    private float OnGrid(float v, float phase) => phase + Mathf.Round((v - phase) / pixel) * pixel;

    private float Whole(float v) => Mathf.Ceil(v / pixel - 0.001f) * pixel;

    private void ReportOnce(ScopePageBase p, Exception e)
    {
        if (failed.Add((int)p.Id)) PatchGuard.Report("Hud.Scope." + p.Title, e);
    }

    public void Animate(float clock)
    {
        if (root == null || !hasBoard || !root.gameObject.activeSelf || !CockpitOverlayGate.NotSuppressed()) return;
        now = clock;
        int phase = (int)(clock * FlashHz * 2f);
        bool flashChanged = beat && phase != lastPhase;
        bool fast = false, wiping = false;
        for (int i = 0; i < slotPages.Length; i++)
        {
            fast |= SlotBody(i) && slotPages[i].Fast;
            wiping |= transitions[i].Running;
        }
        // A full scope repaint is ~1.2 ms plus a canvas rebuild, so live pages repaint at 20 Hz, not every frame.
        fast &= clock >= nextFastPaint;
        if (!flashChanged && !wiping && !fast) return;
        if (fast) nextFastPaint = clock + 1f / 20f - .004f;

        int mask = 0;
        for (int i = 0; i < slotPages.Length; i++) if (flashChanged || (fast && SlotBody(i) && slotPages[i].Fast)) mask |= 1 << i;
        Repaint(flashChanged || wiping, mask, true);
    }

    private bool boardStack;
    private float nextFastPaint;

    private bool StackWanted => (canvasRect != null && baseUnit > 0f && HudZones.Narrow(canvasRect.rect.width / baseUnit)) || Options.Layout == BoardLayout.Stack;

    private BoardGeometry paintedGeo;
    private bool paintedValid;
    private readonly float[] paintedHeight = new float[ScopeLayout.MaxSlots], paintedWipe = new float[ScopeLayout.MaxSlots];

    private bool WipesUnchanged()
    {
        for (int i = 0; i < transitions.Length; i++)
            if (transitions[i].Height != paintedHeight[i] || transitions[i].Wipe != paintedWipe[i]) return false;
        return true;
    }

    private void Repaint(bool shellToo, int slotMask = -1, bool reuse = false)
    {
        int signature = 0;
        for (int i = 0; i < slotPages.Length; i++)
        {
            int key = slotOpen[i] ? (int)slotPages[i].Id + 1 : 0;
            transitions[i].Update(key, slotHeight[i], now, resizeInPlace: slotOpen[i] && slotPages[i] is ShotPage);
            signature = signature * 22 + key * 2 + (i == ScopeLayout.SlotRwr && rwrOpen ? 1 : 0);
        }

        if (signature != wipeSoundKey)
        {
            if (wipeSoundKey != int.MinValue) BoscaliSummer.Core.Effects.Fx.VisorSound.Play(BoscaliSummer.Core.Effects.Fx.VisorClip.Wipe);
            wipeSoundKey = signature;
        }
        if (reuse && paintedValid && paintedLook == HudLooks.Version && WipesUnchanged())
        {
            ScopePalette fastPal = Palette();
            lastPhase = (int)(now * FlashHz * 2f);
            bool fastFlash = lastPhase % 2 == 0;
            if (paintedGeo.Page.Present) PaintPages(fastPal, paintedGeo, fastFlash, slotMask);
            if (shellToo)
            {
                if (paintedGeo.Info.Present) PaintStatus(fastPal, paintedGeo);
                if (HudLooks.Default) PaintWing(fastPal, paintedGeo, fastFlash);
                if (allow.ShowSystems && !underNative) PaintAirframe(fastPal, paintedGeo, fastFlash);
                else AvLay.Show(airframe.Rect, false);
                PaintStores(fastPal, paintedGeo, fastFlash);
            }
            return;
        }
        wingPainted = false;
        paintedValid = false;
        boardStack = StackWanted;

        BoardBlocks blocks;
        if (HudLooks.Default)
        {
            // Default keeps its full bar: hero, countermeasure tiles, lamp shelf, INFO, mission rows and gauges, honouring the board options.
            ScopePageBase systems = pages[(int)ScopePage.Systems];
            bool anyLamp = false;
            for (int i = 0; i < lamps.Length; i++) anyLamp |= lamps[i].Present;
            float gaugesH = gaugeLines > 1 ? ScopeLayout.GaugeLine2 : gaugeLines > 0 ? ScopeLayout.GaugeLine1 : 0f;
            // Keep the wing on the same side as the list grows and shrinks.
            float firesBudget = slotOpen[ScopeLayout.SlotFires] && slotPages[ScopeLayout.SlotFires] is ShotPage ? ScopeLayout.ShotH : slotHeight[ScopeLayout.SlotFires];
            bool wingSide = ScopeLayout.UseSideWing(boardStack, !allow.ShowStores, slotHeight[0], firesBudget, slotHeight[2], hasMission ? ScopeLayout.MissionRowsH : 0f, gaugesH);
            blocks = new BoardBlocks
            {
                Layout = boardStack ? BoardLayout.Stack : BoardLayout.Wide, Hero = header.HasWeapon, Exp = header.HasCm, StoresHidden = !allow.ShowStores,
                Sys = (allow.ShowLamps && anyLamp) || (header.HasCap && allow.ShowStores), Info = allow.ShowSystems && systems.Ready && !allow.ThreatLampsOnly,
                MissionH = hasMission ? ScopeLayout.MissionRowsH : 0f, RwrH = transitions[0].Height, FiresH = transitions[1].Height, WingH = transitions[2].Height, GaugeLines = gaugeLines,
                WingSide = wingSide,
            };
        }
        else
        {
            // Vanilla+: no wing, lamp shelf or gauge row; the game keeps its own weapon block.
            blocks = new BoardBlocks
            {
                Layout = BoardLayout.Wide, StoresHidden = true,
                Strip = allow.ShowStores && header.HasStrip && Options.Declutter != BoardDeclutter.Minimal,
                RwrH = transitions[0].Height, FiresH = transitions[1].Height, WingH = transitions[2].Height,
            };
        }
        BoardGeometry geo = ScopeLayout.Compute(blocks);

        BoardGeometry end = geo;
        if (blocks.RwrH != slotHeight[0] || blocks.FiresH != slotHeight[1] || blocks.WingH != slotHeight[2])
        {
            blocks.RwrH = slotHeight[0]; blocks.FiresH = slotHeight[1]; blocks.WingH = slotHeight[2];
            end = ScopeLayout.Compute(blocks);
        }
        if (geo.Height <= 0f)
        {
            ClearHeader();
            AvLay.Show(root, false);
            BoardBox = default;
            return;
        }
        AvLay.Show(root, true);

        float availableHeight = screenH - (underNative ? Math.Max(0f, screenTop - NativeBlockBottom()) : 0f);
        float requestedUnit = baseUnit * Mathf.Clamp(Options.Scale, BoardOptions.ScaleMin, BoardOptions.ScaleMax);
        unit = ScopeLayout.FitUnit(requestedUnit, pixel, screenW - 2f * instrumentInset, availableHeight, end.Width, end.Height);

        PlaceBoard(end, end.Height, out float fromTop);
        rootBase = new Vector2(OnGrid(cornerX - dock.rect.xMin, phaseX), OnGrid(cornerY - dock.rect.yMin, phaseY));
        Vector2 rootPosition = rootBase + boardShift;
        if (root.anchoredPosition != rootPosition) root.anchoredPosition = rootPosition;
        Vector2 rootSize = new Vector2(Whole(geo.Width * unit), Whole(geo.Height * unit));
        if (root.sizeDelta != rootSize) root.sizeDelta = rootSize;
        BoardBox = ScopeLayout.Box(screenW, screenH, boxFromRight, fromTop, rootSize.x, rootSize.y);
        laneCut = Math.Max(geo.Bar0.Present ? geo.Bar0.Bottom : 0f, geo.Bar1.Present ? geo.Bar1.Bottom : 0f) * unit;
        laneLeft = Math.Min(Math.Min(ColumnX(geo.Page), ColumnX(geo.Mission)), Math.Min(Math.Min(ColumnX(geo.Slot0), ColumnX(geo.Slot1)), Math.Min(ColumnX(geo.Slot2), ColumnX(geo.Gauges)))) * unit;
        PaintShade(end, fromTop);

        ScopePalette pal = Palette();
        lastPhase = (int)(now * FlashHz * 2f);
        bool flashOn = lastPhase % 2 == 0;
        if (geo.Page.Present) PaintPages(pal, geo, flashOn);
        else
        {
            for (int i = 0; i < pageSurfaces.Length; i++) AvLay.Show(pageSurfaces[i].Scope, false);
            scopeBeat = false;
        }
        if (!geo.Info.Present) AvLay.Show(status.Rect, false);
        else if (shellToo) PaintStatus(pal, geo);
        if (!allow.ShowSystems || underNative) AvLay.Show(airframe.Rect, false);
        if (shellToo)
        {
            if (HudLooks.Default) PaintWing(pal, geo, flashOn);
            else ClearShell(pal);
            if (allow.ShowSystems && !underNative) PaintAirframe(pal, geo, flashOn);
            PaintStores(pal, geo, flashOn);
        }
        paintedGeo = geo;
        paintedLook = HudLooks.Version;
        for (int i = 0; i < transitions.Length; i++) { paintedHeight[i] = transitions[i].Height; paintedWipe[i] = transitions[i].Wipe; }
        paintedValid = true;
    }

    private int paintedLook = -1;
    private bool shellUsed;

    // Only Default paints the shell (frames, lamp shelf, gauges); empty it once after a switch away.
    private void ClearShell(in ScopePalette pal)
    {
        shellBeat = false;
        if (!shellUsed) return;
        shellUsed = false;
        shellCanvas.Begin(pal, unit, 1f, pixel);
        shellCanvas.End();
        shellVector.Commit();
    }
}
