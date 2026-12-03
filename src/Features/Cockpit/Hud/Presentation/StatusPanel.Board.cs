using System;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed partial class StatusPanel
    {
        private const float FlashHz = 3f;
        private ScopePageBase[] pages;

        private readonly ScopePageBase[] slotPages = new ScopePageBase[ScopeLayout.MaxSlots];
        private readonly bool[] slotOpen = new bool[ScopeLayout.MaxSlots];
        private readonly float[] slotHeight = new float[ScopeLayout.MaxSlots], slotFull = new float[ScopeLayout.MaxSlots];
        private bool rwrOpen;
        private readonly bool[] pageLive = new bool[CuePriority.PageCount];
        private readonly System.Collections.Generic.HashSet<int> failed = new System.Collections.Generic.HashSet<int>();
        private int lastPhase = -1;

        private BoardEffective allow;
        private bool hasBoard;

        private float presentedAt;

        private bool beat => shellBeat || scopeBeat || header.Beat;
        private float now;

        private Vector2 swayShift, rootBase, boardShift, boardTearShift;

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
            rwrOpen = false;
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
            rwrOpen = false;
            wingPainted = false;
            hasBoard = false;
            headerFault = false;
            tickerWords = tickerSourceText = null;
        }

        private static ScopePalette Palette()
        {
            VanillaHudStyle.Palette p = VanillaHudStyle.Colours;
            return new ScopePalette(ToRgba(p.AllClear), ToRgba(p.Warning), ToRgba(p.Alert));
        }

        private static Rgba ToRgba(Color c) => new Rgba(c.r, c.g, c.b, 1f);

        public void Present(BoardFrame frame)
        {
            if (root == null) return;
            noticeHas = frame.HasTicker;
            noticeLine = frame.Ticker;
            routeUnits = frame.Units;
            hasMission = ModuleServices.TryGet<IMissionDashboardView>(out var mission) && mission.TryRead(out missionStatus);

            if (!Options.Enabled)
            {
                PollRoutePages(frame.Now);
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
            if (ScopeFeeds.TryRead(out SystemsScope sys))
            {
                systems.Heat = sys.Heat;
                systems.AcesInbound = sys.AcesInbound;
            }
            else systems.Heat = float.NaN;
            HudLamps.Fill(systems, lamps);
            HudThreats.Fill(frame.Threat, threatLamps);

            MeasurePixel();

            float keepBoost = ScopeCanvas.TextBoost;
            ScopeCanvas.TextBoost = HudType.BoardBoost;
            try
            {
                allow = Options.Effective();
                var voiced = new ScopeEnv(now, frame.Units, Notice);
                var silent = new ScopeEnv(now, frame.Units, null);
                if (systemsNotice == null) systemsNotice = NoticeFromSystems;
                var systemsEnv = new ScopeEnv(now, frame.Units, systemsNotice);
                for (int i = 0; i < pages.Length; i++)
                {
                    var id = (ScopePage)i;
                    ScopeEnv env = !CuePriority.Has(allow.Voiced, id) ? silent : id == ScopePage.Systems ? systemsEnv : voiced;
                    pageLive[i] = PollPage(pages[i], env);
                }
                UpdateRoute();
                PickPanels(frame.Threat.Missiles > 0);
                PollStores();
                MeasureScreen();
                boardStack = StackWanted;

                PresentLamps(frame);
                PresentGauges();
            }
            finally { ScopeCanvas.TextBoost = keepBoost; }
            hasBoard = true;
            Repaint(true);
            presentedAt = Time.unscaledTime;
            CornersFrame(true, true);
        }

        private void PickPanels(bool missile)
        {
            ushort liveMask = 0;
            for (int i = 0; i < pageLive.Length; i++) if (pageLive[i]) liveMask |= CuePriority.Bit((ScopePage)i);
            bool on = Options.ScopeMode != BoardScopeMode.Off;
            rwrOpen = on && ScopePick.RwrOpen(liveMask, missile);
            bool fires = ScopePick.Fires(liveMask, out ScopePage host) && on;
            float rwrH = on ? ScopeLayout.RwrHeight(rwrOpen) : 0f, firesH = fires ? ScopeLayout.FiresHeight(host) : 0f;
            bool wing = on && pageLive[(int)ScopePage.Wing];
            SetSlot(ScopeLayout.SlotRwr, on ? pages[(int)ScopePage.Threat] : null, rwrH);
            SetSlot(ScopeLayout.SlotFires, fires ? pages[(int)host] : null, firesH);
            SetSlot(ScopeLayout.SlotWing, wing ? pages[(int)ScopePage.Wing] : null, ScopeLayout.WingH);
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

        /// <summary>Top of the cam-feed row (canvas units, centre origin, y up) from the last cluster frame; NaN when no feed shows.</summary>
        public float FeedTop = float.NaN;

        public bool ShowsWing => wingPainted && root != null && root.gameObject.activeInHierarchy;

        internal bool RwrOpen => rwrOpen;
        internal bool FiresOpen => slotOpen[ScopeLayout.SlotFires];
        internal bool WingSide => paintedGeo.Slot2.Present && paintedGeo.Slot2.X < (paintedGeo.Sys.Present ? paintedGeo.Sys.X : paintedGeo.Width - ScopeLayout.WingW);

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

            var boardTear = new Vector2(VisorSway.Pixels(tearBoardX, perUnit) * pixel, 0f);
            var leftShift = shift + new Vector2(VisorSway.Pixels(tearLeftX, perUnit) * pixel, 0f);
            if (leftShift == swayShift && boardTear == boardTearShift) return;
            swayShift = leftShift;
            boardTearShift = boardTear;
            boardShift = shift + boardTear;
            root.anchoredPosition = rootBase + boardShift;
            if (shadeBand != null) shadeBand.rectTransform.anchoredPosition = shadeBandBase - new Vector2(0f, shift.y);
            PlaceCornerRoots();
        }

        private Action<string, HudTone, string, string> systemsNotice;

        private void NoticeFromSystems(string channel, HudTone tone, string text, string detail)
        {
            if (allow.Posts(ScopePage.Systems, tone)) Notice?.Invoke(channel, tone, text, detail);
        }

        private bool PollPage(ScopePageBase p, in ScopeEnv env)
        {
            try { return p.Poll(env); }
            catch (Exception e) { ReportOnce(p, e); return false; }
        }

        private ScopeHeadline HeadlineOf(ScopePageBase p)
        {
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
            if (failed.Add((int)p.Id)) BoscaliSummer.Core.Diagnostics.PatchGuard.Report("Hud.Scope." + p.Title, e);
        }

        public void Animate(float clock)
        {
            if (root == null || !hasBoard || !root.gameObject.activeSelf) return;
            now = clock;
            int phase = (int)(clock * FlashHz * 2f);
            bool flashChanged = beat && phase != lastPhase;
            bool fast = false, wiping = false;
            for (int i = 0; i < slotPages.Length; i++)
            {
                fast |= SlotBody(i) && slotPages[i].Fast;
                wiping |= transitions[i].Running;
            }
            // A full scope repaint is ~1.2 ms plus a canvas rebuild, so live pages repaint at 30 Hz, not every frame.
            fast &= clock >= nextFastPaint;
            if (!flashChanged && !wiping && !fast) return;
            if (fast) nextFastPaint = clock + 1f / 30f - .004f;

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
                transitions[i].Update(key, slotHeight[i], now);
                signature = signature * 22 + key * 2 + (i == ScopeLayout.SlotRwr && rwrOpen ? 1 : 0);
            }

            if (signature != wipeSoundKey)
            {
                if (wipeSoundKey != int.MinValue) BoscaliSummer.Core.Fx.VisorSound.Play(BoscaliSummer.Core.Fx.VisorClip.Wipe);
                wipeSoundKey = signature;
            }
            if (reuse && paintedValid && WipesUnchanged())
            {
                ScopePalette fastPal = Palette();
                lastPhase = (int)(now * FlashHz * 2f);
                bool fastFlash = lastPhase % 2 == 0;
                if (paintedGeo.Page.Present) PaintPages(fastPal, paintedGeo, fastFlash, slotMask);
                if (shellToo)
                {
                    if (paintedGeo.Info.Present) PaintStatus(fastPal, paintedGeo);
                    PaintWing(fastPal, paintedGeo, fastFlash);
                    if (allow.ShowSystems && !underNative) PaintAirframe(fastPal, paintedGeo, fastFlash);
                    else Show(airframeRect, false);
                    PaintStores(fastPal, paintedGeo, fastFlash);
                }
                return;
            }
            wingPainted = false;
            paintedValid = false;
            boardStack = StackWanted;

            ScopePageBase systems = pages[(int)ScopePage.Systems];
            bool anyLamp = false;
            for (int i = 0; i < lamps.Length; i++) anyLamp |= lamps[i].Present;
            float gaugesH = gaugeLines > 1 ? ScopeLayout.GaugeLine2 : gaugeLines > 0 ? ScopeLayout.GaugeLine1 : 0f;
            bool wingSide = ScopeLayout.UseSideWing(boardStack, !allow.ShowStores, slotHeight[0], slotHeight[1], slotHeight[2], hasMission ? ScopeLayout.MissionRowsH : 0f, gaugesH);
            var blocks = new BoardBlocks
            {
                Layout = boardStack ? BoardLayout.Stack : BoardLayout.Wide, Hero = header.HasWeapon, Exp = header.HasCm, StoresHidden = !allow.ShowStores,
                Sys = (allow.ShowLamps && anyLamp) || (header.HasCap && allow.ShowStores), Info = allow.ShowSystems && systems.Ready && !allow.ThreatLampsOnly,
                MissionH = hasMission ? ScopeLayout.MissionRowsH : 0f, RwrH = transitions[0].Height, FiresH = transitions[1].Height, WingH = transitions[2].Height, GaugeLines = gaugeLines,
                WingSide = wingSide,
            };
            BoardGeometry geo = ScopeLayout.Compute(blocks);

            BoardBlocks settled = blocks;
            settled.RwrH = slotHeight[0]; settled.FiresH = slotHeight[1]; settled.WingH = slotHeight[2];
            settled.WingSide = wingSide;
            BoardGeometry end = ScopeLayout.Compute(settled);
            if (geo.Height <= 0f)
            {
                ClearHeader();
                Show(root, false);
                BoardBox = default;
                return;
            }
            Show(root, true);

            float availableHeight = screenH - (underNative ? Math.Max(0f, screenTop - dock.rect.yMin) : 0f);
            float requestedUnit = baseUnit * Mathf.Clamp(Options.Scale, BoardOptions.ScaleMin, BoardOptions.ScaleMax);
            unit = ScopeLayout.FitUnit(requestedUnit, pixel, screenW, availableHeight, end.Width, end.Height);

            PlaceBoard(end, end.Height, out float fromTop);
            rootBase = new Vector2(OnGrid(cornerX - dock.rect.xMin, phaseX), OnGrid(cornerY - dock.rect.yMin, phaseY));
            Vector2 rootPosition = rootBase + boardShift;
            if (root.anchoredPosition != rootPosition) root.anchoredPosition = rootPosition;
            Vector2 rootSize = new Vector2(Whole(geo.Width * unit), Whole(geo.Height * unit));
            if (root.sizeDelta != rootSize) root.sizeDelta = rootSize;
            BoardBox = ScopeLayout.Box(screenW, screenH, boxFromRight, fromTop, rootSize.x, rootSize.y);
            PaintShade(end, fromTop);

            ScopePalette pal = Palette();
            lastPhase = (int)(now * FlashHz * 2f);
            bool flashOn = lastPhase % 2 == 0;
            if (geo.Page.Present) PaintPages(pal, geo, flashOn);
            else
            {
                for (int i = 0; i < pageSurfaces.Length; i++) Show(pageSurfaces[i].Scope, false);
                scopeBeat = false;
            }
            if (!geo.Info.Present) Show(statusRect, false);
            else if (shellToo) PaintStatus(pal, geo);
            if (!allow.ShowSystems || underNative) Show(airframeRect, false);
            if (shellToo)
            {
                PaintWing(pal, geo, flashOn);
                if (allow.ShowSystems && !underNative) PaintAirframe(pal, geo, flashOn);
                PaintStores(pal, geo, flashOn);
            }
            paintedGeo = geo;
            for (int i = 0; i < transitions.Length; i++) { paintedHeight[i] = transitions[i].Height; paintedWipe[i] = transitions[i].Wipe; }
            paintedValid = true;
        }
    }
}
