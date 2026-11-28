using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal struct BoardRect
    {
        public float X, Y, W, H;

        public BoardRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }

        public readonly float Right => X + W;
        public readonly float Bottom => Y + H;
        public readonly bool Present => W > 0f && H > 0f;
    }

    internal struct BoardBlocks
    {
        public BoardLayout Layout;

        public bool Hero, Exp;

        public bool StoresHidden;

        public bool Sys, Info;

        public float MissionH;

        public float RwrH, FiresH, WingH;

        public bool WingSide;

        public readonly float SlotH(int i) => i == 0 ? RwrH : i == 1 ? FiresH : i == 2 ? WingH : 0f;

        public int GaugeLines;
    }

    internal struct BoardGeometry
    {
        public float Width, Height;

        public BoardRect Wpn, Cm, Sys, Info, Mission, Gauges;

        public BoardRect Bar0, Bar1;

        public float FrameLeft0, FrameLeft1;

        public BoardRect Slot0, Slot1, Slot2, Page;

        public const int BlockCount = 8;

        public readonly BoardRect Slot(int i) => i == 0 ? Slot0 : i == 1 ? Slot1 : i == 2 ? Slot2 : default;

        public void SetSlot(int i, BoardRect r)
        {
            if (i == 0) Slot0 = r;
            else if (i == 1) Slot1 = r;
            else if (i == 2) Slot2 = r;
        }

        public readonly BoardRect Block(int i)
        {
            switch (i)
            {
                case 0: return Wpn;
                case 1: return Cm;
                case 2: return Sys;
                case 3: return Slot0;
                case 4: return Gauges;
                case 5: return Slot2;
                case 6: return Info;
                case 7: return Slot1;
                default: return default;
            }
        }
    }

    internal static class ScopeLayout
    {
        public const float Margin = HudZones.Margin, MinScale = 0.85f;

        public const float CloudAlpha = 0.60f, CloudFeather = 200f, CloudFall = 0.35f, CloudFallY = 380f, CloudWobble = 0.12f, CloudMottle = 0.12f, CloudWarp = 18f, CloudCell = 4f;
        public const float BandAlpha = 0.55f, BandHeight = 130f, BandRamp = 280f, BandFadeTop = 60f;

        public const float BarH = 96f, ShelfY = 9f, RuleY = 19f, R1 = 35f, R2 = 59f, R3 = 82f;
        public const float CellGap = 14f, StackLineGap = 10f;

        public const float WideW = 944f, WingW = 440f;
        public const float WpnX = 0f, WpnW = 280f, CmX = 294f, CmW = 196f, SysX = 504f, SysW = 226f, InfoX = 744f, InfoW = 200f;

        public const float Fold = SysX;

        public const float StackX = 4f, StackInnerW = 440f, StackWpnW = 250f, StackCmX = 264f, StackCmW = 176f;

        public static float CmWOf(bool stack) => stack ? StackCmW : CmW;

        public const float PageGap = HudZones.Gutter;

        public const float MissionRowsH = 50f;

        public const float GaugeLine1 = 12f, GaugeLine2 = 30f, GaugePitch = 18f, GaugeSpace = 16f;

        public const float Full = 290f;
        public const float Head = 28f, HeadCompact = 22f, Strip = 26f, ShelfRow = 18f;
        public const float WipeSeconds = 0.18f;

        public const int MaxSlots = 3, SlotRwr = 0, SlotFires = 1, SlotWing = 2;

        public const float RwrClear = ShelfRow, ShotH = 160f, WingH = 168f;

        public const float SpineH = (666f - 12f) / 0.85f;

        public const float AirframeW = 150f, AirframeStackW = 140f, AirframeH = 156f;

        public static BoardRect AirframeSlot(in BoardGeometry geo, bool stack)
        {
            if (stack) return new BoardRect(StackX - CellGap - AirframeStackW, 0f, AirframeStackW, AirframeH);
            float sysLeft = geo.Sys.Present ? geo.Sys.X : geo.Width - WingW;
            bool wingBeside = geo.Slot2.Present && geo.Slot2.X < sysLeft;
            float y = wingBeside ? BarH + PageGap + WingH + PageGap : BarH + PageGap;
            return new BoardRect(sysLeft - CellGap - AirframeW, y, AirframeW, AirframeH);
        }

        public static float BarLinesH(bool stack) => stack ? BarH * 2f + StackLineGap : BarH;

        public static float RwrHeight(bool open) => open ? Full : RwrClear;

        public static float FiresHeight(ScopePage host) => host == ScopePage.Strike ? Full : ShotH;

        public static bool WingFits(float barH, float rwrH, float firesH, float missionH = 0f, float gaugesH = 0f) =>
            barH + PageGap + (missionH > 0f ? missionH + PageGap : 0f) + rwrH + PageGap + (firesH > 0f ? firesH + PageGap : 0f) + WingH + (gaugesH > 0f ? PageGap + gaugesH : 0f) <= SpineH;

        public static bool UseSideWing(bool stack, bool storesHidden, float rwrH, float firesH, float wingH, float missionH = 0f, float gaugesH = 0f) =>
            !stack && !storesHidden && wingH > 0f && !WingFits(BarLinesH(false), rwrH, firesH, missionH, gaugesH);

        public static BoardGeometry Compute(in BoardBlocks b)
        {
            bool stack = b.Layout == BoardLayout.Stack;
            bool hero = b.Hero && !b.StoresHidden, exp = b.Exp && !b.StoresHidden, sys = b.Sys, info = b.Info;
            float inset = stack ? StackX : 0f;
            float headW = stack ? StackInnerW : b.StoresHidden ? WingW : WideW;
            var g = new BoardGeometry { Width = inset * 2f + headW };
            float spineX = g.Width - inset - WingW;
            if (stack)
            {
                float lineB = BarH + StackLineGap;
                if (hero) g.Wpn = new BoardRect(StackX + WpnX, 0f, StackWpnW, BarH);
                if (exp) g.Cm = new BoardRect(StackX + StackCmX, 0f, StackCmW, BarH);
                if (sys) g.Sys = new BoardRect(StackX + SysX - Fold, lineB, SysW, BarH);
                if (info) g.Info = new BoardRect(StackX + InfoX - Fold, lineB, InfoW, BarH);
                if (hero || exp) { g.Bar0 = new BoardRect(StackX, 0f, StackInnerW, BarH); g.FrameLeft0 = hero ? g.Wpn.X : g.Cm.X; }
                if (sys || info) { g.Bar1 = new BoardRect(StackX, lineB, StackInnerW, BarH); g.FrameLeft1 = sys ? g.Sys.X : g.Info.X; }
            }
            else
            {
                float shift = g.Width - WideW;
                if (hero) g.Wpn = new BoardRect(WpnX, 0f, WpnW, BarH);
                if (exp) g.Cm = new BoardRect(CmX, 0f, CmW, BarH);
                if (sys) g.Sys = new BoardRect(SysX + shift, 0f, SysW, BarH);
                if (info) g.Info = new BoardRect(InfoX + shift, 0f, InfoW, BarH);
                if (hero || exp || sys || info)
                {
                    g.Bar0 = new BoardRect(0f, 0f, g.Width, BarH);
                    g.FrameLeft0 = hero ? g.Wpn.X : exp ? g.Cm.X : sys ? g.Sys.X : g.Info.X;
                }
            }
            float y = g.Bar1.Present ? g.Bar1.Bottom + PageGap : g.Bar0.Present ? g.Bar0.Bottom + PageGap : 0f;
            if (b.MissionH > 0f) { g.Mission = new BoardRect(spineX, y, WingW, b.MissionH); y = g.Mission.Bottom + PageGap; }
            bool sideWing = b.WingSide && !stack && !b.StoresHidden && b.WingH > 0f;
            float sideY = g.Bar0.Present ? g.Bar0.Bottom + PageGap : 0f;
            for (int i = 0; i < MaxSlots; i++)
            {
                float h = b.SlotH(i);
                if (h <= 0f) continue;
                if (i == SlotWing && sideWing)
                {
                    g.SetSlot(i, new BoardRect(SysX - CellGap - WingW, sideY, WingW, h));
                    continue;
                }
                g.SetSlot(i, new BoardRect(spineX, y, WingW, h));
                y += h + PageGap;
            }
            float px0 = float.MaxValue, py0 = float.MaxValue, px1 = float.MinValue, py1 = float.MinValue;
            for (int i = 0; i < MaxSlots; i++)
            {
                BoardRect s = g.Slot(i);
                if (!s.Present) continue;
                if (s.X < px0) px0 = s.X;
                if (s.Y < py0) py0 = s.Y;
                if (s.Right > px1) px1 = s.Right;
                if (s.Bottom > py1) py1 = s.Bottom;
            }
            if (px0 < px1) g.Page = new BoardRect(px0, py0, px1 - px0, py1 - py0);
            if (b.GaugeLines > 0) g.Gauges = new BoardRect(spineX, y, WingW, b.GaugeLines > 1 ? GaugeLine2 : GaugeLine1);

            if (g.Mission.Present) g.Height = g.Mission.Bottom;
            for (int i = 0; i < BoardGeometry.BlockCount; i++)
            {
                BoardRect r = g.Block(i);
                if (r.Present && r.Bottom > g.Height) g.Height = r.Bottom;
            }
            return g;
        }

        public static void Anchor(float screenW, float screenH, float baseUnit, float unit, float offsetX, float offsetY, float boxW, float boxH, out float fromRight, out float fromTop)
        {
            fromRight = Math.Min((Margin + offsetX) * baseUnit, Math.Max(0f, screenW - boxW * unit));
            fromTop = Math.Min((Margin + offsetY) * baseUnit, Math.Max(0f, screenH - boxH * unit));
        }

        public static float FitUnit(float requested, float pixel, float screenW, float screenH, float boxW, float boxH) =>
            boxW <= 0f || boxH <= 0f ? requested : Math.Max(pixel * 0.1f, Math.Min(requested, Math.Min((screenW - pixel * 2f) / boxW, (screenH - pixel * 2f) / boxH)));

        public static RectF Box(float screenW, float screenH, float fromRight, float fromTop, float boxW, float boxH) =>
            new RectF(screenW * 0.5f - fromRight - boxW * 0.5f, screenH * 0.5f - fromTop - boxH * 0.5f, boxW, boxH);

        public static float Lift(bool compact) => (compact ? HeadCompact : Head) - ShelfRow;

        public static float Body(float pageH, bool strip) => pageH + Lift(false) - (strip ? Strip : 0f);

        public static float SafeTop(bool compact) => (compact ? HeadCompact : Head) + 2f;
    }
}
