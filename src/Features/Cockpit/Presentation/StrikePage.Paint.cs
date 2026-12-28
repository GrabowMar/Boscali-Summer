using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The part of the STRIKE page that draws your side's support strikes as flight paths to impact, the satellite pass with
/// its time left, the cyber attack circle and the armed or cooling perks.
/// </summary>
internal sealed partial class StrikePage
{
    private const float X0 = 128f, X1 = 358f, W = 440f, HalfSat = 108f, HalfCyber = -112f;

    private static readonly float[] PanelRight = { 5f, -3f, 12f, -3f, 12f, 3f, 5f, 3f };
    private static readonly float[] PanelLeft = { -12f, -3f, -5f, -3f, -5f, 3f, -12f, 3f };

    private readonly float[] pts = new float[100], wedge = new float[6], ellipse = new float[48];

    public override void Paint(ScopeCanvas g, in PagePaint p)
    {
        if (!ScopeBus.TryRead(out d)) return;
        now = p.Now;
        int n = Math.Min(d.TrackCount, StrikeMath.MaxTracks);
        bool sat = d.SatOpen, cyber = d.CyberLive, lower = sat || cyber;
        float room = lower ? StrikeMath.BesideLower : p.H - StrikeMath.Top - 2f, pitch = StrikeMath.Pitch(n, room), top = StrikeMath.Start(n, pitch, room, lower);
        int soon = StrikeMath.Soonest(d.Tracks, n);
        for (int i = 0; i < n; i++) Track(g, d.Tracks[i], top + i * pitch, pitch, i == soon, p.Units);
        if (!lower) return;

        float lowY = StrikeMath.LowerTop(n, p.H);
        float oy = lowY - StrikeMath.LowerRef;
        if (sat) { g.Origin(cyber ? 0f : HalfSat, oy); Sat(g); }
        if (cyber) { g.Origin(sat ? 0f : HalfCyber, oy); Cyber(g, p.Units); }
        g.Origin(0f, 0f);
    }

    private static void Pos(in StrikeTrack m, float y0, float th, float u, out float x, out float y)
    {
        float gy = y0 + th - 7f, kv = StrikeMath.Depth(th);
        if (m.Kind == StrikeKind.Rod)
        {
            float v = 1f - u, ay = y0 + 9f, cy = y0 + 4f, by = gy - 5f;
            x = v * v * X0 + 2f * v * u * X1 + u * u * X1;
            y = v * v * ay + 2f * v * u * cy + u * u * by;
            return;
        }
        x = Scalar.Lerp(X0 + 4f, X1, u);
        y = Scalar.Lerp(gy - 4f, gy - 5f, u) - 29f * kv * 4f * u * (1f - u);
    }

    private int Samples(in StrikeTrack m, float y0, float th, int n, float u0, float u1)
    {
        for (int k = 0; k <= n; k++)
        {
            Pos(m, y0, th, Scalar.Lerp(u0, u1, (float)k / n), out float x, out float y);
            pts[2 * k] = x;
            pts[2 * k + 1] = y;
        }
        return n + 1;
    }

    private static float Heading(float ax, float ay, float bx, float by) => Mathf.Atan2(bx - ax, -(by - ay)) * Mathf.Rad2Deg;

    private static void Burst(ScopeCanvas g, float x, float y, float k, ScopeTone tone)
    {
        float u = ScopeCanvas.Seg(k, 0f, 0.9f);
        if (u >= 1f) return;
        g.Ring(x, y, 3f + 15f * CueTimeline.EaseOut(u), tone, 1f - u);
        if (u < 0.35f) g.Ring(x, y, 6f * (1f - u / 0.35f) + 2f, tone, 1f, 1f, tone, 0.7f);
    }

    private static void SatGlyph(ScopeCanvas g, float x, float y, ScopeTone tone, float alpha, float ang)
    {
        int n = g.Load(ScopeShapes.Diamond, 4, x, y, 3.4f, ang);
        g.FillPoly(n, tone, alpha);
        g.Path(n, tone, alpha);
        g.Load(PanelRight, 4, x, y, 1f, ang);
        g.Path(4, tone, alpha);
        g.Load(PanelLeft, 4, x, y, 1f, ang);
        g.Path(4, tone, alpha);
        float a = ang * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
        for (int sg = -1; sg <= 1; sg += 2) g.Line(x + sg * 3f * c, y + sg * 3f * s, x + sg * 5f * c, y + sg * 5f * s, tone, alpha);
    }

    private static void Launcher(ScopeCanvas g, float x, float y, ScopeTone tone)
    {
        g.Box(x - 7f, y - 3f, 14f, 4f, tone);
        for (int k = 0; k < 3; k++) g.Line(x - 3f + k * 4f, y - 3f, x + 2f + k * 4f, y - 11f, tone);
    }

    private void Track(ScopeCanvas g, in StrikeTrack m, float y0, float th, bool soon, AvUnits units)
    {
        StrikePhase ph = StrikeMath.Phase(m);
        bool idle = ph == StrikePhase.Done, flying = m.Eta > 0f, rod = m.Kind == StrikeKind.Rod;
        ScopeTone tone = idle ? Dim : soon ? Hi : Ink;
        float t = now, gy = y0 + th - 7f, tx = X1, ty = gy - 5f, dy = (th - 46f) / 2f, since = -m.Eta;
        if (soon) g.Fill(2f, y0 + 5f, 2f, th - 11f, Hi);

        g.FitText(OpsScopeWords.Name(m.Kind), 9f, y0 + 10f + dy, 114f, tone, 12f, 12f, ScopeAlign.Left, true);
        if (m.Target != null) g.FitText(m.Target, 9f, y0 + 24f + dy, 114f, Dim);
        if (StrikeMath.Close(m)) g.Text(ScopeStr.Distance("CLOSE", m.RangeM, units, 14), 9f, y0 + 38f + dy, Amber, 12f, ScopeAlign.Left, true);
        else Where(g, 9f, y0 + 38f + dy, m.RangeM, m.BearingDeg, units);

        for (int k = 0; k <= 4; k++)
        {
            float rx = Mathf.Round(Scalar.Lerp(X0, X1, k / 4f));
            g.Line(rx, gy, rx, gy + 3f, Faint);
        }
        int np = Samples(m, y0, th, 44, 0f, 1f);
        g.Poly(pts, np);
        if (flying) g.Path(np, Dim, 0.95f, 1f, false, 3f, 3f);
        else g.Path(np, Faint, 0.9f, 1f, false);

        float along = StrikeMath.Along(m), elapsed = m.Lead - m.Eta;
        if (rod) SatGlyph(g, X0, y0 + 9f, tone, 1f, 0f);
        else
        {
            Launcher(g, X0, gy - 3f, tone);
            if (elapsed >= 0f && elapsed < 0.6f) g.Ring(X0, gy - 8f, 3f + 12f * CueTimeline.EaseOut(elapsed / 0.6f), Hi, 1f - elapsed / 0.6f);
        }

        float headX = 0f;
        bool head = false;
        if (!rod)
        {
            if (flying && along > 0f)
            {
                Pos(m, y0, th, along, out float px, out float py);
                np = Samples(m, y0, th, 6, Math.Max(0f, along - 0.1f), along);
                g.Trail(pts, np, tone, 1f, 1f, 4);
                ScopeTone dot = soon ? Hi : Ink;
                g.Ring(px, py, 1.8f, dot, 1f, 1f, dot, 1f);
            }
            if (flying)
            {
                np = Samples(m, y0, th, 30, 0f, along);
                g.Poly(pts, np);
                g.Path(np, tone, 0.85f, 1f, false);
            }
        }
        else if (flying)
        {
            float pu = StrikeMath.Curve(m), hdg = 0f;
            Pos(m, y0, th, pu, out float px, out float py);
            if (pu > 0f)
            {
                Pos(m, y0, th, Math.Max(0f, pu - 0.02f), out float ax, out float ay);
                Pos(m, y0, th, Math.Min(1f, pu + 0.02f), out float bx, out float by);
                hdg = Heading(ax, ay, bx, by);
                np = Samples(m, y0, th, 24, 0f, pu);
                g.Poly(pts, np);
                g.Path(np, tone, 0.9f, 1f, false);
            }
            np = Samples(m, y0, th, 8, Math.Max(0f, pu - 0.18f), pu);
            g.Trail(pts, np, Hi, 1f, 2f, 5);
            g.Chevron(px, py, hdg, 6.5f, soon ? Hi : Ink, true);
            head = true;
            headX = px;
        }

        float gx;
        if (!rod)
        {
            Pos(m, y0, th, along, out float ax, out _);
            gx = ph == StrikePhase.Flight ? ax : X1;
        }
        else gx = head ? headX : flying ? X0 : X1;
        gx = Math.Max(X0, Math.Min(X1, gx));
        g.Bar(X0, gy - 1f, X1 - X0, 3f, (gx - X0) / (X1 - X0), tone);

        if (!flying) g.Cross(tx, ty, 8f, idle ? Dim : Hi);
        else g.Diamond(tx, ty, 5f, soon ? Hi : idle ? Dim : Ink);
        if (StrikeMath.Close(m)) g.Ring(tx, ty, 11f, Amber, 0.6f + 0.4f * ScopeCanvas.Pulse(t, 2f), 1f, Ink, 0f, 2f, 2f);
        if (soon && m.Eta > 0f && m.Eta <= StrikeMath.ConvergeSeconds) g.Ring(tx, ty, 6f + 14f * (m.Eta / StrikeMath.ConvergeSeconds), Hi, 0.9f);
        if (!flying) Burst(g, tx, ty, since, Hi);
        if (!flying && since < StrikeMath.Hold + 1f)
            g.Stamp(StrikeMath.Kinetic(m.Kind) ? MfdStrings.Scope.Impact : MfdStrings.Scope.Burst, 292f, y0 + 22f + dy, Hi, 12f, 0f, since < 0.25f ? since / 0.25f : 1f);

        if (ph == StrikePhase.Impact || ph == StrikePhase.Done) g.Check(417f, y0 + 19f + dy, 11f, ph == StrikePhase.Done ? Dim : Hi, 1f, 2f);
        else
        {
            int secs = (int)Math.Ceiling(ph == StrikePhase.Effect ? Math.Max(0f, m.Linger - since) : m.Eta);
            g.Text(ScopeStr.Int(secs), 435f - ScopeCanvas.TextW(MfdStrings.Scope.S, 12f) - 4f, y0 + 19f + dy, soon ? Hi : Ink, soon ? HudType.Emphasis : HudType.Value, ScopeAlign.Right, true);
            g.Text(MfdStrings.Scope.S, 435f, y0 + 22f + dy, Dim, 12f, ScopeAlign.Right);
        }
        g.Text(OpsScopeWords.Phase(m, ph), 435f, y0 + 37f + dy, flying ? Ink : Dim, 12f, ScopeAlign.Right, soon);
    }

    private void Ellipse(ScopeCanvas g, float cx, float cy, float rx, float ry, ScopeTone tone, float fillAlpha, bool dashed)
    {
        for (int i = 0; i < 24; i++)
        {
            float a = i * Mathf.PI * 2f / 24f;
            ellipse[2 * i] = cx + Mathf.Cos(a) * rx;
            ellipse[2 * i + 1] = cy + Mathf.Sin(a) * ry;
        }
        int n = g.Poly(ellipse, 24);
        if (fillAlpha > 0f) g.FillPoly(n, tone, fillAlpha);
        g.Path(n, tone, dashed ? 0.6f : 1f, 1f, true, dashed ? 2f : 0f, dashed ? 3f : 0f);
    }

    private void Sat(ScopeCanvas g)
    {
        float rem = d.SatLeft, total = d.SatTotal, cx = 184f, cy = 224f;
        bool late = StrikeMath.SatLate(rem);
        ScopeTone tone = late ? Amber : Ink;
        g.Text(d.SatCamera ? MfdStrings.Scope.SatOptical : MfdStrings.Scope.SatRadar, 8f, 186f, Dim, 12f, ScopeAlign.Left, true);

        const float ox = 74f, oy = 330f, R = 126f, a = -7f, gyL = 262f, rw = 33f;
        float bx = ox + R * Mathf.Sin(a * Mathf.Deg2Rad), by = oy - R * Mathf.Cos(a * Mathf.Deg2Rad), xf = bx;
        g.Arc(ox, oy, R, -32f, 32f, Dim, 0.7f, 1f, 3f, 3f);
        wedge[0] = bx; wedge[1] = by + 3f; wedge[2] = xf + rw; wedge[3] = gyL; wedge[4] = xf - rw; wedge[5] = gyL;
        int n = g.Poly(wedge, 3);
        g.FillPoly(n, tone, 0.07f);
        g.Hatch(n, 5f, tone, 0.2f);
        g.Dashed(bx, by + 3f, xf - rw, gyL, tone, 0.9f);
        g.Dashed(bx, by + 3f, xf + rw, gyL, tone, 0.9f);
        SatGlyph(g, bx, by, Hi, 1f, a);
        g.Line(10f, gyL + 8f, 150f, gyL + 8f, Faint);
        Ellipse(g, xf, gyL + 1f, rw, 6f, tone, 0.1f, false);

        float frac = StrikeMath.SatFill(rem, total);
        g.Ring(cx, cy, 17f, Faint, 1f, 2f);
        if (frac > 0.003f) g.Arc(cx, cy, 17f, 0f, 360f * frac - 0.01f, tone, 1f, 2f);
        g.Text(ScopeStr.Int((int)Math.Ceiling(rem)), cx, cy + 1f, late ? Amber : Hi, 14f, ScopeAlign.Center, true);
        g.Text(MfdStrings.Scope.InView, cx, 252f, late ? Amber : Dim, 12f, ScopeAlign.Center, late);
        g.Text(d.SatCamera ? MfdStrings.Scope.R2Camera : MfdStrings.Scope.R1Recon, cx, 266f, Dim, 12f, ScopeAlign.Center);
    }

    /// <summary>The attack's circle from above, north up, with the aircraft in or beside it, and the time it has left.</summary>
    private void Cyber(ScopeCanvas g, AvUnits units)
    {
        const float cx = 262f, cy = 228f, r = 20f;
        bool on = d.CyberEta <= 0f, inside = on && d.CyberRangeM <= d.CyberRadiusM;
        ScopeTone tone = !on ? Dim : d.CyberLeft < StrikeMath.CyberLateS ? Amber : Ink;
        g.FitText(d.CyberName, 228f, 186f, 120f, Dim, 12f, 12f, ScopeAlign.Left, true);
        g.Text(!on ? MfdStrings.Scope.Rolling : inside ? MfdStrings.Scope.Inside : MfdStrings.Scope.Active, 436f, 186f, inside ? Hi : Dim, 12f, ScopeAlign.Right, true);

        g.Ring(cx, cy, r, tone, 1f, 1f, tone, on ? 0.12f : 0f, on ? 0f : 3f, on ? 0f : 3f);
        g.Cross(cx, cy, 3f, tone);
        // The bearing runs from the aircraft to the circle; further out than half a radius beyond the rim it waits at the edge.
        float away = Math.Min(1.5f, d.CyberRangeM / Math.Max(1f, d.CyberRadiusM)) * r, a = d.CyberBearingDeg * Mathf.Deg2Rad;
        g.Diamond(cx - Mathf.Sin(a) * away, cy + Mathf.Cos(a) * away, 4f, inside ? Hi : Ink, true);

        g.Text(ScopeStr.Int((int)Math.Ceiling(d.CyberLeft)), 435f - ScopeCanvas.TextW(MfdStrings.Scope.S, 12f) - 4f, 212f, tone == Ink ? Hi : tone, HudType.Emphasis, ScopeAlign.Right, true);
        g.Text(MfdStrings.Scope.S, 435f, 215f, Dim, 12f, ScopeAlign.Right);
        g.Bar(306f, 232f, 130f, 3f, StrikeMath.SatFill(d.CyberLeft, d.CyberTotal), tone);
        Where(g, 306f, 250f, d.CyberRangeM, d.CyberBearingDeg, units);
    }

    private static void Where(ScopeCanvas g, float x, float y, float rangeM, float bearingDeg, AvUnits units)
    {
        float w = g.Text(ScopeStr.Distance("", rangeM, units, 12), x, y, Dim);
        int brg = (int)Math.Round(bearingDeg) % 360;
        g.Text(ScopeStr.Cat(brg < 10 ? MfdStrings.Scope.BearingOneDigit : brg < 100 ? MfdStrings.Scope.BearingTwoDigits : MfdStrings.Scope.BearingPrefix, brg), x + w + 8f, y, Dim);
    }

    public override void PaintStrip(ScopeCanvas g, in PagePaint p)
    {
        float cw = W / 3f;
        for (int i = 0; i < d.PerkCount && i < StrikeMath.MaxTracks; i++)
        {
            PerkTile q = d.Perks[i];
            bool cool = q.State == PerkPhase.Cooling;
            float x = Mathf.Round(i * cw + 14f), cy = 10f;
            bool armed = q.State == PerkPhase.Armed;
            ScopeTone tn = cool ? Dim : armed ? Hi : Ink;
            g.Marker(x, cy, armed ? 6f : 4f, tn, !cool);
            g.Text(q.Name, x + 10f, cy, tn, 12f, ScopeAlign.Left, armed);
            g.Text(OpsScopeWords.Perk(q), Mathf.Round(i * cw + cw - 14f), cy, tn, 12f, ScopeAlign.Right, armed);
        }
    }
}
