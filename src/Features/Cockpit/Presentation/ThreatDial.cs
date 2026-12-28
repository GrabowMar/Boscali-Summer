using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The sky around the aircraft from above, nose up. Radars stand on the rim, the two that matter most with name and range. A missile moves in
/// as it gets closer in time, and against a radar missile the dial shows where to turn. With nobody looking there is no dial.
/// </summary>
internal sealed class ThreatDial
{
    private const float W = HudZones.ColumnW, H = HudZones.ThreatH, Cx = W * 0.5f, Cy = 117f, R = 82f;
    private const float NewLockS = 0.7f, NewMissileS = 0.6f, WedgeHalf = 9f, MarchDegS = 14f, ApartDeg = 10f, TextLine = 19f, TopLine = 42f;
    private const int TrailPoints = 11, Named = 2, Spots = 32;

    private readonly float[] at = new float[Spots], busyFrom = new float[8], busyTo = new float[8];
    private readonly int[] busySide = new int[8];
    private GlassPen pen;
    private float now;
    private int busy;

    /// <summary>True while the dial is up, so nothing else repeats what it says.</summary>
    public bool Shown { get; private set; }

    /// <summary>True while a missile flies: the dial then wants more than the calm refresh.</summary>
    public bool Moving { get; private set; }

    /// <summary>Draws the block with its top at this height of the view and returns its height, 0 while there is nothing to show.</summary>
    public float Frame(bool want, float top, AvUnits units, float alpha, float time)
    {
        ThreatScope d = default;
        Shown = want && ScopeBus.TryRead(out d) && (d.MissileCount > 0 || d.EmitterCount > 0 || d.HasSam && d.SamRings > 0) && GlassPen.Ready(ref pen, HudLayer.Data, "Threats");
        Moving = Shown && d.MissileCount > 0;
        if (pen != null && pen.Alive) pen.Show(Shown ? alpha : 0f);
        if (!Shown) return 0f;

        now = time;
        HudPlan plan = HudGlass.Plan;
        pen.Place(plan.Column.X, top, plan.ColumnK);
        pen.Begin();
        busy = 0;
        int first = ThreatMath.Nearest(d.Missiles, d.MissileCount), live = 0;
        bool locked = false, beaten = false;
        for (int i = 0; i < d.MissileCount; i++) { if (d.Missiles[i].Live) live++; else beaten |= d.Missiles[i].DefeatedS < ThreatMath.GhostFadeS; }
        for (int i = 0; i < d.EmitterCount; i++) locked |= d.Emitters[i].Lock;

        if (live > 0) pen.Glass(0f, 0f, W, H, frame: ScopeTone.Red, frameAlpha: HudFlash.FrameAlpha(d.Missiles[first].AgeS, d.Missiles[first].TtiS));
        else pen.Glass(0f, 0f, W, H);
        pen.Text(MfdStrings.Scope.Rwr, 12f, 18f, GlassType.Label, ScopeTone.Dim);
        if (live > 0) pen.Text(ScopeStr.Cat("", live, live == 1 ? MfdStrings.Glass.OneMissile : MfdStrings.Glass.SomeMissiles), W - 18f, 18f, GlassType.Label, ScopeTone.Red, GlassAlign.Right);
        else if (beaten) pen.Text(MfdStrings.Scope.Defeated, W - 18f, 18f, GlassType.Label, ScopeTone.White, GlassAlign.Right);
        else if (locked) pen.Text(MfdStrings.Scope.Lock, W - 18f, 18f, GlassType.Label, ScopeTone.Amber, GlassAlign.Right);
        else if (d.EmitterCount > 0) pen.Text(ScopeStr.Cat("", d.EmitterCount, MfdStrings.Scope.RadarCountSuffix), W - 18f, 18f, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);

        if (first >= 0) Turn(d.Missiles[first]);
        Dial(d.MissileCount > 0);
        for (int i = 0; i < d.MissileCount; i++) if (i != first) Missile(d.Missiles[i], false, live > 1);
        if (first >= 0) Missile(d.Missiles[first], true, live > 1);
        Radars(d, units);
        HudGlyphs.Jet(pen, Cx, Cy, 13f, 0f, ScopeTone.White);
        if (first >= 0 && ThreatMath.Warn(d.Missiles[first].TtiS)) pen.Ring(Cx, Cy, 20f, ScopeTone.Red, HudFlash.FrameAlpha(d.Missiles[first].AgeS, d.Missiles[first].TtiS));
        if (d.HasSam && d.SamRings > 0) pen.Text(ScopeStr.Cat(MfdStrings.Scope.SamEnvelopeCountPrefix, d.SamRings), 18f, H - 11f, GlassType.Label, ScopeTone.Amber);
        pen.End();
        return H;
    }

    // ---- the dial ----

    private void Dial(bool missiles)
    {
        pen.Ring(Cx, Cy, R, ScopeTone.Ink, 0.7f, GlassType.Thin);
        for (int deg = 30; deg < 360; deg += 30) Radial(deg, R - (deg % 90 == 0 ? 8f : 5f), R, ScopeTone.Ink, 0.7f, GlassType.Thin);
        pen.Shape(GlassShapes.Triangle, Cx, Cy - R, 6f, 6f, 0f, ScopeTone.White, 1f, 0f, fill: true);
        // Ten and five seconds from the aircraft, only while a missile flies.
        for (int ring = 0; missiles && ring < 2; ring++) pen.Ring(Cx, Cy, R * ThreatMath.RingFrac(ring == 0 ? 10f : 5f), ScopeTone.Ink, 0.35f, GlassType.Thin);
    }

    private void Radial(float deg, float from, float to, ScopeTone tone, float alpha = 1f, float w = GlassType.Line)
    {
        GlassPen.Polar(deg, 1f, out float ux, out float uy);
        pen.Line(Cx + ux * from, Cy + uy * from, Cx + ux * to, Cy + uy * to, tone, alpha, w);
    }

    // ---- radars ----

    private void Radars(in ThreatScope d, AvUnits units)
    {
        int n = Mathf.Min(d.EmitterCount, Spots);
        for (int i = 0; i < n; i++) at[i] = d.Emitters[i].BearingDeg;
        Spread(at, n);
        for (int i = 0; i < n; i++)
        {
            ThreatEmitter e = d.Emitters[i];
            float alpha = e.Held ? 0.5f : 1f;
            GlassPen.Polar(at[i], R, out float x, out float y);
            x += Cx;
            y += Cy;
            // A radar that searches is information in the HUD's own colour; a lock is a caution and reaches in from the rim.
            if (e.Lock)
            {
                Radial(at[i], R, R * ThreatMath.SpokeIn(e.RangeM), ScopeTone.Amber, alpha, GlassType.Bold);
                if (e.AgeS < NewLockS) pen.Ring(x, y, 9f + 20f * AvEase.EaseOutCubic(e.AgeS / NewLockS), ScopeTone.White, 1f - e.AgeS / NewLockS);
            }
            pen.Diamond(x, y, 8f, ScopeTone.Bg, alpha, 0f, fill: true);
            pen.Diamond(x, y, 8f, e.Lock ? ScopeTone.Amber : ScopeTone.Ink, alpha, GlassType.Line, e.Lock);
        }
        for (int rank = 0; rank < Named; rank++)
            for (int i = 0; i < n; i++)
                if (ThreatMath.Rank(d.Emitters, n, i) == rank && (d.Emitters[i].Lock || !string.IsNullOrEmpty(d.Emitters[i].Name))) Name(d.Emitters[i], at[i], units);
    }

    /// <summary>Moves marks along the rim until neighbours stand clear of each other.</summary>
    internal static void Spread(float[] bearings, int count)
    {
        for (int pass = 0; pass < 6; pass++)
        {
            bool clear = true;
            for (int i = 0; i < count; i++)
                for (int j = i + 1; j < count; j++)
                {
                    float gap = ThreatMath.Norm180(bearings[j] - bearings[i]), push = (ApartDeg - Math.Abs(gap)) * 0.5f;
                    if (push <= 0.01f) continue;
                    clear = false;
                    bearings[i] -= gap >= 0f ? push : -push;
                    bearings[j] += gap >= 0f ? push : -push;
                }
            if (clear) return;
        }
    }

    // Name and range at the block's left or right edge, a line from them to the mark.
    private void Name(in ThreatEmitter e, float bearing, AvUnits units)
    {
        GlassPen.Polar(bearing, 1f, out float ux, out float uy);
        int side = ux < 0f ? -1 : 1;
        float y = Free(side, Cy + uy * (R + 6f) - 6f, TextLine + 10f, 10f, TopLine, H - 34f);
        // The dial leaves less room beside its middle than above and below it.
        float near = Mathf.Max(0f, Mathf.Max(y - 10f - Cy, Cy - (y + TextLine + 10f))), rim = R + 12f, half = near < rim ? Mathf.Sqrt(rim * rim - near * near) : 0f;
        int cells = pen.Cells(Cx - half - 12f, GlassType.Label);
        Span<char> name = stackalloc char[Mathf.Clamp(cells, 1, 24)];
        int n = ThreatMath.TagName(string.IsNullOrEmpty(e.Name) ? MfdStrings.Glass.Radar : e.Name, name, name.Length);
        ScopeTone tone = e.Lock ? ScopeTone.Amber : ScopeTone.White;
        GlassAlign align = side < 0 ? GlassAlign.Left : GlassAlign.Right;
        float edge = side < 0 ? 12f : W - 12f, w = pen.Text(name.Slice(0, n), edge, y, GlassType.Label, tone, align);
        pen.Text(ScopeStr.Distance("", e.RangeM, units, 8), edge, y + TextLine, GlassType.Label, e.Lock ? ScopeTone.Amber : ScopeTone.Ink, align);
        float x0 = edge - side * (w + 5f), x1 = Cx + ux * (R + 10f), y1 = Cy + uy * (R + 10f);
        if (side * (x0 - x1) > 4f) pen.Line(x0, y, x1, y1, tone, 0.7f, GlassType.Thin);
    }

    // The height nearest to the wished one where nothing else stands on this side.
    private float Free(int side, float wish, float below, float above, float min, float max)
    {
        wish = Mathf.Clamp(wish, min, max);
        float y = wish;
        for (int step = 0; step < 80; step++)
        {
            y = wish + (step + 1) / 2 * ((step & 1) == 0 ? 4f : -4f);
            if (y < min || y > max) continue;
            bool clash = false;
            for (int i = 0; i < busy && !clash; i++) clash = busySide[i] == side && y - above < busyTo[i] && y + below > busyFrom[i];
            if (!clash) break;
        }
        y = Mathf.Clamp(y, min, max);
        Take(side, y - above, y + below);
        return y;
    }

    private void Take(int side, float from, float to)
    {
        if (busy >= busySide.Length) return;
        busySide[busy] = side;
        busyFrom[busy] = from;
        busyTo[busy++] = to;
    }

    // ---- missiles ----

    private void Missile(in ThreatMissile m, bool nearest, bool several)
    {
        float fade = m.Live ? nearest ? 1f : 0.8f : ThreatMath.GhostFade(m.DefeatedS);
        if (fade <= 0f) return;
        ScopeTone tone = m.Live ? ScopeTone.Red : ScopeTone.Dim;
        Place(m.BearingDeg, m.TtiS, out float x, out float y);
        if (m.Live && nearest)
        {
            // The side it comes from is the first thing to see here, with or without colour.
            pen.Arc(Cx, Cy, (R + 22f) * 0.5f, m.BearingDeg - 10f, m.BearingDeg + 10f, ScopeTone.Red, 0.8f, R - 22f);
            Radial(m.BearingDeg - 10f, 22f, R, ScopeTone.Red);
            Radial(m.BearingDeg + 10f, 22f, R, ScopeTone.Red);
        }
        int trail = Mathf.Min(m.TrailCount, TrailPoints);
        for (int k = 0; k < trail; k++)
        {
            Place(m.Trail[3 * k], m.Trail[3 * k + 1], out float x0, out float y0);
            float x1 = x, y1 = y;
            if (k + 1 < trail) Place(m.Trail[3 * k + 3], m.Trail[3 * k + 4], out x1, out y1);
            pen.Line(x0, y0, x1, y1, m.Live && nearest ? ScopeTone.White : tone, fade * (k + 1f) / (trail + 1f), nearest ? GlassType.Line : GlassType.Thin);
        }
        pen.Arrow(x, y, m.BearingDeg + 180f, nearest ? 16f : 11f, m.Live && nearest ? ScopeTone.White : tone, fade, GlassType.Thin, m.Live);
        if (!m.Live)
        {
            pen.Line(x - 8f, y - 8f, x + 8f, y + 8f, ScopeTone.Dim, fade);
            pen.Line(x - 8f, y + 8f, x + 8f, y - 8f, ScopeTone.Dim, fade);
            return;
        }
        if (m.AgeS < NewMissileS) pen.Ring(x, y, 6f + 24f * AvEase.EaseOutCubic(m.AgeS / NewMissileS), ScopeTone.White, 1f - m.AgeS / NewMissileS);
        if (!nearest && !several) return;

        // Its seconds at the rim; with several also its number, which the messages name.
        Span<char> word = stackalloc char[8];
        int n = 0;
        if (several) n = Append(word, n, ScopeStr.Cat(MfdStrings.Scope.M, m.Number));
        if (float.IsFinite(m.TtiS)) n = Append(word, n, ScopeStr.Cat(n > 0 ? " " : "", Mathf.Clamp(Mathf.CeilToInt(m.TtiS), 0, 99), "s"));
        if (n == 0) return;
        float size = nearest ? 22f : GlassType.Label, w = pen.ChipWidth(n, size), half = nearest ? 14f : 12f;
        GlassPen.Polar(m.BearingDeg, R + 8f, out float ox, out float oy);
        int side = ox < 0f ? -1 : 1;
        float cy = Free(side, Cy + oy, half + 2f, half + 2f, TopLine, H - 18f), left = Mathf.Clamp(Cx + ox - (side < 0 ? w : 0f), 6f, W - 6f - w);
        pen.Chip(word.Slice(0, n), left, cy, ScopeTone.Red, nearest, GlassAlign.Left, size, 2f * half);
    }

    private static int Append(Span<char> into, int at, ReadOnlySpan<char> text)
    {
        int n = Math.Min(text.Length, into.Length - at);
        text.Slice(0, n).CopyTo(into.Slice(at));
        return at + n;
    }

    private static void Place(float bearing, float tti, out float x, out float y)
    {
        GlassPen.Polar(bearing, Mathf.Max(24f, R * Mathf.Min(1f, ThreatMath.RingFrac(tti))), out x, out y);
        x += Cx;
        y += Cy;
    }

    // A radar missile loses an aircraft that flies across it: the wedge is where it should stand, the arc how far to turn.
    private void Turn(in ThreatMissile m)
    {
        if (m.Class != ThreatSeeker.Radar) return;
        int side = m.BeamSide == 0 ? ThreatMath.BeamSide(m.BearingDeg, 0) : m.BeamSide;
        float off = ThreatMath.BeamOff(m.BearingDeg, side), mid = side > 0 ? 90f : 270f, inner = R * 0.3f;
        bool there = ThreatMath.Beamed(off);
        pen.Arc(Cx, Cy, (R + inner) * 0.5f, mid - WedgeHalf, mid + WedgeHalf, ScopeTone.Ink, there ? 0.3f : 0.1f, R - inner);
        for (int edge = -1; edge <= 1; edge += 2)
        {
            GlassPen.Polar(mid + edge * WedgeHalf, 1f, out float ux, out float uy);
            if (there) pen.Line(Cx + ux * inner, Cy + uy * inner, Cx + ux * R, Cy + uy * R, ScopeTone.White);
            else pen.Dashes(Cx + ux * inner, Cy + uy * inner, Cx + ux * R, Cy + uy * R, 5f, 4f, ScopeTone.Ink, 0.8f, GlassType.Thin);
        }
        float way = Mathf.Abs(off) - 12f;
        if (there || way < 4f) return;
        float turn = Mathf.Sign(off), start = m.BearingDeg + turn * 12f, march = AvMotion.ReducedMotion ? 0f : Mathf.Repeat(now * MarchDegS, 9f);
        for (float a = march - 9f; a < way; a += 9f)
        {
            float from = Mathf.Max(0f, a), to = Mathf.Min(way, a + 6f);
            if (to > from) pen.Arc(Cx, Cy, R - 13f, start + turn * from, start + turn * to, ScopeTone.White);
        }
        GlassPen.Polar(start + turn * way, R - 13f, out float tx, out float ty);
        pen.Arrow(Cx + tx, Cy + ty, start + turn * (way + 90f), 8f, ScopeTone.White, 1f, GlassType.Thin, fill: true);
    }

    public void Hide()
    {
        Shown = Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
