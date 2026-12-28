using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The part of the HUD board that paints the RWR, FIRES and WING panels with header and wipe, the INFO block, the airframe
/// frame with DMG or CRIT and the mission score by the minimap.
/// </summary>
internal sealed partial class StatusPanel
{
    private readonly ScopeTransition[] transitions = { new ScopeTransition(), new ScopeTransition(), new ScopeTransition() };

    private static readonly string[] SlotTitles = { MfdStrings.Scope.Rwr, MfdStrings.Scope.Fires, MfdStrings.Scope.Wing };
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
            AvLay.Show(pageSurfaces[i].Scope, on);
            if (!on) { slotBeat[i] = false; continue; }
            slotBeat[i] = PaintPage(pal, r, pageSurfaces[i], transitions[i], current, SlotTitles[i], slotFull[i], pageLive[(int)current.Id], pageLive[(int)current.Id] && current.HasStrip, flashOn, i == ScopeLayout.SlotRwr && rwrWarn);
            if (i == ScopeLayout.SlotWing && slotOpen[i]) wingPainted = true;
        }
        scopeBeat = false;
        for (int i = 0; i < slotBeat.Length; i++) scopeBeat |= slotBeat[i];
    }

    private bool PaintPage(in ScopePalette pal, in BoardRect r, PageSurface surface, ScopeTransition wipe, ScopePageBase current, string title, float full, bool content, bool strip, bool flashOn, bool warn)
    {
        const bool compact = false;
        bool header = r.H <= ScopeLayout.RwrClear;
        float hS = r.H, w = r.W, lift = ScopeLayout.Lift(compact), body = ScopeLayout.Body(full, strip), bodyH = body - lift;
        float wipeW = wipe.Wipe < 1f ? Mathf.Round(wipe.Wipe * (w + PageGrow * 2f)) : w + PageGrow * 2f;
        float wp = Whole(w * unit), hp = Whole(hS * unit), bp = Whole(bodyH * unit), grow = PageGrow * unit;
        PlaceOnGrid(surface.Scope, (r.X - PageGrow) * unit, (r.Y - PageGrow) * unit, Whole(wipeW * unit), Whole((hS + PageGrow * 2f) * unit));
        PlaceOnGrid(surface.Body.Rect, grow, grow, wp, bp);
        PlaceOnGrid(surface.Overlay.Rect, grow, grow, wp, hp);
        PlaceOnGrid(surface.Frame.Rect, grow, grow, wp, hp);

        ScopeCanvas g = surface.Body.Canvas;
        g.Furniture = allow.Furniture;
        g.Open = true;
        g.Begin(pal, unit, bp, pixel, HudType.BoardBoost);
        // The plate sits under the page, so it goes first on the bottom canvas; the body mask clips it above a page strip.
        g.Plate(0f, 0f, w, hS, warn, PlateCut.BottomLeft);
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
            g.Text(MfdStrings.Scope.PageError, 8f, 60f, Red);
        }
        g.End();
        surface.Body.Vector.Commit();

        g = surface.Overlay.Canvas;
        g.Furniture = allow.Furniture;
        g.Open = true;
        g.Begin(pal, unit, hp, pixel, HudType.BoardBoost);
        if (hS > bodyH) g.Plate(0f, bodyH, w, hS - bodyH, warn, PlateCut.BottomLeft);
        bool beat = PaintHeader(g, current, title, content ? null : current.IdleWord, w, flashOn);
        if (strip && content && !header && hS >= ScopeLayout.ShelfRow + ScopeLayout.Strip)
        {
            g.Origin(0f, bodyH);
            try { current.PaintStrip(g, new PagePaint(w, ScopeLayout.Strip, false, 0f, now, units)); }
            catch (Exception e) { ReportOnce(current, e); g.Text(MfdStrings.Scope.StripError, 8f, 13f, Red); }
            g.Origin(0f, 0f);
        }
        g.End();
        surface.Overlay.Vector.Commit();

        g = surface.Frame.Canvas;
        g.Begin(pal, unit, hp, pixel, HudType.BoardBoost);
        if (wipe.Wipe < 1f) g.Fill(wipeW - PageGrow - 1f, -PageGrow, 1f, hS + PageGrow * 2f, Hi, 0.9f);
        g.End();
        surface.Frame.Vector.Commit();
        return beat;
    }

    private bool PaintHeader(ScopeCanvas g, ScopePageBase p, string title, string idle, float w, bool flashOn)
    {
        ScopeHeadline hl = HeadlineOf(p);
        if (string.IsNullOrEmpty(hl.Text)) hl.Text = idle;
        return HeaderShelf(g, w, title, hl.Text, hl.Tone, hl.Flash, flashOn);
    }

    // Text never blinks: the banner frame is the HUD's one flasher, so flash and flashOn are ignored and nothing here beats.
    private static bool HeaderShelf(ScopeCanvas g, float w, string title, ReadOnlySpan<char> text, ScopeTone tone, bool flash, bool flashOn)
    {
        bool red = tone == Red, hot = red || tone == Amber;
        float size = red ? HudType.Value : HudType.Label;
        g.PageShelf(0f, 0f, w, title, text, hot ? tone : Dim, size, hot, 1f);
        if (g.Furniture && !text.IsEmpty) g.Marker(w - ScopeCanvas.TextW(text, size) - (hot ? 12f : 10f), 6f, hot ? 5f : 4f, hot ? tone : Dim, true, 1f);
        if (!g.Furniture) g.Text(title, 0f, 6f, Dim, HudType.Label, ScopeAlign.Left, true);
        return false;
    }

    private void PaintStatus(in ScopePalette pal, in BoardGeometry geo)
    {
        var sys = (SystemsPage)pages[(int)ScopePage.Systems];
        float barsBottom = Math.Max(geo.Bar0.Present ? geo.Bar0.Bottom : 0f, geo.Bar1.Present ? geo.Bar1.Bottom : 0f);
        AvLay.Show(status.Rect, true);
        float hp = Whole((barsBottom + PageGrow * 2f) * unit);
        PlaceOnGrid(status.Rect, -PageGrow * unit, -PageGrow * unit, Whole((geo.Width + PageGrow * 2f) * unit), hp);
        ScopeCanvas g = status.Canvas;
        g.Furniture = allow.Furniture;
        g.Open = true;
        g.Begin(pal, unit, hp, pixel, HudType.BoardBoost);
        g.Origin(PageGrow, PageGrow);
        g.Raise(0f);
        try { sys.PaintInfo(g, geo.Info, now, units); }
        catch (Exception e) { ReportOnce(sys, e); }
        g.End();
        status.Vector.Commit();
    }

    private void PaintAirframe(in ScopePalette pal, in BoardGeometry geo, bool flashOn)
    {
        // Pinned to the screen's bottom-right corner (where the native schematic lives), not docked on the board; it stands on the cam-feed row when one shows (FeedTop).
        float airW = Whole(ScopeLayout.AirframeW * unit), airH = Whole(ScopeLayout.AirframeH * unit), fromRight = HudZones.Margin * baseUnit, fromBottom = ThirdPersonHudLayout.SafeMargin * baseUnit;
        if (float.IsFinite(FeedTop)) fromBottom = Mathf.Max(fromBottom, FeedTop + screenH * 0.5f);
        // The board's resting place, not where the start-up has flown it to.
        Vector2 rest = rootBase + boardShift;
        float rootLeft = dock.rect.xMin + rest.x - root.sizeDelta.x, rootTop = dock.rect.yMin + rest.y;
        float airLeft = screenRight - instrumentInset - fromRight - airW, airTop = screenTop - screenH + fromBottom + airH;
        BoardRect slot = new BoardRect((airLeft - rootLeft) / unit, (rootTop - airTop) / unit, ScopeLayout.AirframeW, ScopeLayout.AirframeH);
        float hp = Whole((slot.H + PageGrow * 2f) * unit);
        AvLay.Show(airframe.Rect, true);
        PlaceOnGrid(airframe.Rect, (slot.X - PageGrow) * unit, (slot.Y - PageGrow) * unit, Whole((slot.W + PageGrow * 2f) * unit), hp);

        float topPad = ScopeLayout.SafeTop(true), padX = 4f, padBot = 4f;
        PlaceOnGrid(airframeArtRect, (PageGrow + padX) * unit, (PageGrow + topPad) * unit, Whole(Mathf.Max(16f, slot.W - padX * 2f) * unit), Whole(Mathf.Max(16f, slot.H - topPad - padBot) * unit));

        DamageState dmg = airframeDamage;
        bool warn = (dmg.Flags & DamageFlags.Fire) != 0 || dmg.DetachedRatio >= HudDamage.StructureWarning || dmg.EnginesOut > 0;
        bool caution = !warn && (dmg.Flags != DamageFlags.None || dmg.DetachedRatio >= HudDamage.StructureCaution);
        airframeDamaged = warn || caution;

        ScopeTone tone = warn ? Red : caution ? Amber : Dim;
        string flag = warn ? "CRIT" : caution ? "DMG" : null;
        const float alpha = 1f; // HudFlash: text never blinks, so the flag holds steady.

        ScopeCanvas g = airframe.Canvas;
        g.Furniture = allow.Furniture;
        g.Open = true;
        g.Begin(pal, unit, hp, pixel, HudType.BoardBoost);
        g.Origin(PageGrow, PageGrow);
        g.Raise(0f);
        if (flag != null) g.PageShelf(0f, 0f, slot.W, default, flag, tone, HudType.Label, true, alpha);
        if (warn || caution) g.Brackets(0f, topPad, slot.W, slot.H - topPad, 8f, tone, 0.85f, HudStroke.Hairline);
        g.End();
        airframe.Vector.Commit();
    }

    private const float CaptionGap = 22f, CaptionW = 230f;

    // The mission is the minimap's caption: its name, then only what moves (score, clock, haul). Level with the map's top, clear of
    // the wing panel that grows up from the bottom, and narrow enough to stay off the cockpit's left screen.
    private void PaintMissionStatus(ScopeCanvas g, in BoardRect map)
    {
        MissionDashboardStatus m = missionStatus;
        float x = map.Right + CaptionGap, y0 = map.Y + 10f, y1 = y0 + 21f, y2 = y1 + 18f;
        ScopeTone state = m.Ready ? Ink : Amber;
        g.ToneTick(x - 10f, y0 - 5f, state, 1f, 2f, 10f);
        float px = x + g.FitText(m.Name, x, y0, CaptionW, Hi, HudType.Value, HudType.Body, ScopeAlign.Left, true) + 10f;
        if (m.Phase != "IN PROGRESS" && !string.IsNullOrEmpty(m.Phase)) g.FitText(m.Phase, px, y0, x + CaptionW - px, state, HudType.Label, HudType.Label, ScopeAlign.Left, true);
        // Warbox's detail never changes, so it gets no line; the competitive modes show score and clock, then their rule or haul.
        if (!m.HasScores) return;
        float bx = x + g.Text(MfdStrings.Scope.Bdf, x, y1, Dim, HudType.Label) + 5f;
        bx += g.Text(ScopeStr.Int(m.Score0), bx, y1, Hi, HudType.Body, ScopeAlign.Left, true) + 5f;
        bx += g.Text(":", bx, y1, Dim, HudType.Label) + 5f;
        bx += g.Text(ScopeStr.Int(m.Score1), bx, y1, Hi, HudType.Body, ScopeAlign.Left, true) + 5f;
        bx += g.Text(MfdStrings.Scope.Pala, bx, y1, Dim, HudType.Label) + 14f;
        if (m.HasTimer)
        {
            int seconds = Mathf.Max(0, Mathf.CeilToInt(m.RemainingSeconds));
            bx += g.Text(ScopeStr.Cat(seconds < 600 ? "0" : "", seconds / 60, seconds % 60 < 10 ? ":0" : ":", seconds % 60, null), bx, y1, Ink, HudType.Body) + 5f;
            g.Text(MfdStrings.Scope.Left, bx, y1, Dim, HudType.Label);
        }
        g.FitText(m.Detail, x, y2, CaptionW, Dim, HudType.Label, HudType.Label);
    }
}
