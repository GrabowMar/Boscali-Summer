using System;
using UnityEngine;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope.Pages;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed partial class StatusPanel
    {
        private readonly ScopeTransition[] transitions = { new ScopeTransition(), new ScopeTransition(), new ScopeTransition() };

        private static readonly string[] SlotTitles = { "RWR", "FIRES", "WING" };
        private int wipeSoundKey = int.MinValue;
        private readonly bool[] slotBeat = new bool[ScopeLayout.MaxSlots];
        private bool scopeBeat;

        private const float PageGrow = 8f;

        private void PaintPages(in ScopePalette pal, in BoardGeometry geo, bool flashOn, int slotMask = -1)
        {
            for (int i = 0; i < pageSurfaces.Length; i++)
            {
                if ((slotMask & (1 << i)) == 0) continue;
                BoardRect r = geo.Slot(i);
                ScopePageBase current = slotPages[i];
                bool on = current != null && r.Present;
                Show(pageSurfaces[i].Scope, on);
                if (!on) { slotBeat[i] = false; continue; }
                bool content = pageLive[(int)current.Id];
                slotBeat[i] = PaintPage(pal, r, pageSurfaces[i], transitions[i], current, SlotTitles[i], slotFull[i], content, content && current.HasStrip, flashOn);
                if (i == ScopeLayout.SlotWing && slotOpen[i]) wingPainted = true;
            }
            scopeBeat = false;
            for (int i = 0; i < slotBeat.Length; i++) scopeBeat |= slotBeat[i];
        }

        private bool PaintPage(in ScopePalette pal, in BoardRect r, PageSurface surface, ScopeTransition wipe, ScopePageBase current, string title, float full, bool content, bool strip, bool flashOn)
        {
            const bool compact = false;
            bool header = r.H <= ScopeLayout.RwrClear;
            float hS = r.H, w = r.W, lift = ScopeLayout.Lift(compact), body = ScopeLayout.Body(full, strip), bodyH = body - lift;
            float wipeW = wipe.Wipe < 1f ? Mathf.Round(wipe.Wipe * (w + PageGrow * 2f)) : w + PageGrow * 2f;
            float wp = Whole(w * unit), hp = Whole(hS * unit), bp = Whole(bodyH * unit), grow = PageGrow * unit;
            PlaceOnGrid(surface.Scope, (r.X - PageGrow) * unit, (r.Y - PageGrow) * unit, Whole(wipeW * unit), Whole((hS + PageGrow * 2f) * unit));
            PlaceOnGrid(surface.Body, grow, grow, wp, bp);
            PlaceOnGrid(surface.Overlay, grow, grow, wp, hp);
            PlaceOnGrid(surface.Frame, grow, grow, wp, hp);

            ScopeCanvas g = surface.BodyCanvas;
            g.Furniture = allow.Furniture;
            g.Open = true;
            g.Begin(pal, unit, bp, pixel, HudType.BoardBoost);
            g.Raise(lift);
            try
            {
                var paint = new PagePaint(w, body, compact, ScopeLayout.SafeTop(compact), now, units);
                if (header) { }
                else if (content) current.Paint(g, paint);
                else current.PaintIdle(g, paint);
            }
            catch (Exception e)
            {
                ReportOnce(current, e);
                g.Text("PAGE ERROR", 8f, 60f, Red);
            }
            g.End();
            surface.BodyVector.Commit();

            g = surface.OverlayCanvas;
            g.Furniture = allow.Furniture;
            g.Open = true;
            g.Begin(pal, unit, hp, pixel, HudType.BoardBoost);
            bool beat = PaintHeader(g, current, title, content ? null : current.IdleWord, w, flashOn);
            if (strip && content && !header && hS >= ScopeLayout.ShelfRow + ScopeLayout.Strip)
            {
                g.Origin(0f, bodyH);
                try { current.PaintStrip(g, new PagePaint(w, ScopeLayout.Strip, false, 0f, now, units)); }
                catch (Exception e) { ReportOnce(current, e); g.Text("STRIP ERROR", 8f, 13f, Red); }
                g.Origin(0f, 0f);
            }
            g.End();
            surface.OverlayVector.Commit();

            g = surface.FrameCanvas;
            g.Begin(pal, unit, hp, pixel, HudType.BoardBoost);
            if (wipe.Wipe < 1f) g.Fill(wipeW - PageGrow - 1f, -PageGrow, 1f, hS + PageGrow * 2f, Hi, 0.9f);
            g.End();
            surface.FrameVector.Commit();
            return beat;
        }

        private bool PaintHeader(ScopeCanvas g, ScopePageBase p, string title, string idle, float w, bool flashOn)
        {
            ScopeHeadline hl = HeadlineOf(p);
            if (string.IsNullOrEmpty(hl.Text)) hl.Text = idle;
            return HeaderShelf(g, w, title, hl.Text, hl.Tone, hl.Flash, flashOn);
        }

        private static bool HeaderShelf(ScopeCanvas g, float w, string title, ReadOnlySpan<char> text, ScopeTone tone, bool flash, bool flashOn)
        {
            bool red = tone == Red, hot = red || tone == Amber;
            float a = hot && flash && !flashOn ? 0.55f : 1f, size = red ? HudType.Value : HudType.Label;
            g.PageShelf(0f, 0f, w, title, text, hot ? tone : Dim, size, hot, a);
            if (g.Furniture && !text.IsEmpty) g.Marker(w - ScopeCanvas.TextW(text, size) - (hot ? 12f : 10f), 6f, hot ? 5f : 4f, hot ? tone : Dim, true, a);
            if (!g.Furniture) g.Text(title, 0f, 6f, Dim, HudType.Label, ScopeAlign.Left, true);
            return hot && flash;
        }

        private void PaintStatus(in ScopePalette pal, in BoardGeometry geo)
        {
            var sys = (SystemsPage)pages[(int)ScopePage.Systems];
            float barsBottom = Math.Max(geo.Bar0.Present ? geo.Bar0.Bottom : 0f, geo.Bar1.Present ? geo.Bar1.Bottom : 0f);
            Show(statusRect, true);
            float hp = Whole((barsBottom + PageGrow * 2f) * unit);
            PlaceOnGrid(statusRect, -PageGrow * unit, -PageGrow * unit, Whole((geo.Width + PageGrow * 2f) * unit), hp);
            ScopeCanvas g = statusCanvas;
            g.Furniture = allow.Furniture;
            g.Open = true;
            g.Begin(pal, unit, hp, pixel, HudType.BoardBoost);
            g.Origin(PageGrow, PageGrow);
            g.Raise(0f);
            try { sys.PaintInfo(g, geo.Info, now, units); }
            catch (Exception e) { ReportOnce(sys, e); }
            g.End();
            statusVector.Commit();
        }

        private void PaintAirframe(in ScopePalette pal, in BoardGeometry geo, bool flashOn)
        {
            // Pinned to the screen's bottom-right corner (where the native schematic lives), not docked on the board; it stands on the cam-feed row when one shows (FeedTop).
            float airW = Whole(ScopeLayout.AirframeW * unit), airH = Whole(ScopeLayout.AirframeH * unit), fromRight = BoscaliSummer.Core.Ui.HudZones.Margin * baseUnit, fromBottom = ThirdPersonHudLayout.SafeMargin * baseUnit;
            if (float.IsFinite(FeedTop)) fromBottom = Mathf.Max(fromBottom, FeedTop + screenH * 0.5f);
            float rootLeft = dock.rect.xMin + root.anchoredPosition.x - root.sizeDelta.x, rootTop = dock.rect.yMin + root.anchoredPosition.y;
            float airLeft = screenRight - fromRight - airW, airTop = screenTop - screenH + fromBottom + airH;
            BoardRect slot = new BoardRect((airLeft - rootLeft) / unit, (rootTop - airTop) / unit, ScopeLayout.AirframeW, ScopeLayout.AirframeH);
            float hp = Whole((slot.H + PageGrow * 2f) * unit);
            Show(airframeRect, true);
            PlaceOnGrid(airframeRect, (slot.X - PageGrow) * unit, (slot.Y - PageGrow) * unit, Whole((slot.W + PageGrow * 2f) * unit), hp);

            float topPad = ScopeLayout.SafeTop(true), padX = 4f, padBot = 4f;
            PlaceOnGrid(airframeArtRect, (PageGrow + padX) * unit, (PageGrow + topPad) * unit, Whole(Mathf.Max(16f, slot.W - padX * 2f) * unit), Whole(Mathf.Max(16f, slot.H - topPad - padBot) * unit));

            DamageState dmg = airframeDamage;
            bool warn = (dmg.Flags & DamageFlags.Fire) != 0 || dmg.DetachedRatio >= HudDamage.StructureWarning || dmg.EnginesOut > 0;
            bool caution = !warn && (dmg.Flags != DamageFlags.None || dmg.DetachedRatio >= HudDamage.StructureCaution);
            airframeDamaged = warn || caution;
            if (warn) shellBeat = true;

            ScopeTone tone = warn ? Red : caution ? Amber : Dim;
            string flag = warn ? "CRIT" : caution ? "DMG" : null;
            float alpha = warn && !flashOn ? 0.5f : 1f;

            ScopeCanvas g = airframeCanvas;
            g.Furniture = allow.Furniture;
            g.Open = true;
            g.Begin(pal, unit, hp, pixel, HudType.BoardBoost);
            g.Origin(PageGrow, PageGrow);
            g.Raise(0f);
            if (g.Furniture || flag != null) g.PageShelf(0f, 0f, slot.W, "AIRFRAME", flag, tone, HudType.Label, true, alpha);
            if (warn || caution) g.Brackets(0f, topPad, slot.W, slot.H - topPad, 8f, tone, 0.85f, BoscaliSummer.Core.Contracts.HudStroke.Hairline);
            g.End();
            airframeVector.Commit();
        }

        private void PaintMissionStatus(ScopeCanvas g, in BoardRect r)
        {
            MissionDashboardStatus m = missionStatus;
            float x = r.X, w = r.W, right = x + w, cy = r.Y + 6f, ya = r.Y + 23f, yb = r.Y + 41f;
            g.CaptionShelf(x, r.Y, w, "MSN");
            if (m.HasTimer)
            {
                int seconds = Mathf.Max(0, Mathf.CeilToInt(m.RemainingSeconds));
                float tw = g.Text(ScopeStr.Cat(seconds < 600 ? "0" : "", seconds / 60, seconds % 60 < 10 ? ":0" : ":", seconds % 60, null), right, cy, m.Ready ? Hi : Amber, HudType.Label, ScopeAlign.Right, true);
                g.Text("LEFT", right - tw - 4f, cy, Dim, HudType.Label, ScopeAlign.Right);
            }

            float pw = 0f;
            if (m.Phase != "IN PROGRESS" && !string.IsNullOrEmpty(m.Phase)) pw = g.FitText(m.Phase, right, ya, w * 0.5f, m.Ready ? Ink : Amber, HudType.Label, HudType.Label, ScopeAlign.Right, true);
            g.FitText(m.Name, x, ya, w - pw - (pw > 0f ? 12f : 0f), Ink, HudType.Body, HudType.Label);

            if (m.HasScores)
            {
                float bx = x + g.Text("BDF", x, yb, Dim, HudType.Label) + 4f;
                bx += g.Text(ScopeStr.Int(m.Score0), bx, yb, Ink, HudType.Label, ScopeAlign.Left, true) + 4f;
                bx += g.Text(":", bx, yb, Dim, HudType.Label) + 4f;
                bx += g.Text(ScopeStr.Int(m.Score1), bx, yb, Ink, HudType.Label, ScopeAlign.Left, true) + 4f;
                g.Text("PALA", bx, yb, Dim, HudType.Label);
            }
            else g.FitText(m.Detail, x, yb, w, Ink, HudType.Label, HudType.Label);
        }
    }
}
