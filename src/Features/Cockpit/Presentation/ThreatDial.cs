using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The sky around the aircraft from above, nose up. Radars stand on the rim, the one that matters most and every lock with name and range. A missile moves in
/// as it gets closer in time. With nobody looking it waits, faint and empty.
/// It is the route card in the mirror: the dial on the same axis from the edge, the large figure and the names on its inner side.
/// </summary>
internal sealed class ThreatDial
{
    private const float W = HudZones.ColumnW, H = HudZones.ThreatH, Cx = W - HudZones.AxisX, Edge = W - HudZones.FigureX, FigureY = 92f, Cy = HudZones.DialY, R = HudZones.DialR;
    private const float NewLockS = 0.7f, NewMissileS = 0.6f, ApartDeg = 10f, TextLine = 19f, TopLine = 42f;
    private const int TrailPoints = 11, Named = 2, Spots = 32;

    private readonly float[] at = new float[Spots], busyFrom = new float[8], busyTo = new float[8];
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
        want = want && GlassPen.Ready(ref pen, HudLayer.Data, "Threats");
        Shown = want && ScopeBus.TryRead(out d) && (d.MissileCount > 0 || d.EmitterCount > 0 || d.HasSam && d.SamRings > 0);
        Moving = Shown && d.MissileCount > 0;
        if (pen != null && pen.Alive) pen.Show(want ? alpha : 0f);
        if (!want) return 0f;

        now = time;
        HudPlan plan = HudGlass.Plan;
        pen.Place(plan.Column.X, top, plan.ColumnK);
        pen.Begin();
        busy = 0;
        if (!Shown)
        {
            pen.Quiet = 0.5f;
            HudGlyphs.Dial(pen, Cx, Cy, R);
            HudGlyphs.Jet(pen, Cx, Cy, 13f, 0f, ScopeTone.Ink);
            pen.Icon(AvIcon.RadarDish, W - HudZones.SignX, 18f, 22f, ScopeTone.Ink);
            pen.Quiet = 1f;
            pen.Rail(W, 0f, H, right: true);
            pen.End();
            return H;
        }
        int first = ThreatMath.Nearest(d.Missiles, d.MissileCount), live = 0;
        bool locked = false, beaten = false;
        for (int i = 0; i < d.MissileCount; i++) { if (d.Missiles[i].Live) live++; else beaten |= d.Missiles[i].DefeatedS < ThreatMath.GhostFadeS; }
        for (int i = 0; i < d.EmitterCount; i++) locked |= d.Emitters[i].Lock;

        // The marks say what is out there; a word stays only for the good news.
        if (live == 0 && beaten) pen.Text(MfdStrings.Scope.Defeated, Edge, FigureY, GlassType.Body, ScopeTone.White, HudAlign.Right);

        Dial(d.MissileCount > 0);
        // The ring round the aiming point has the seconds; here they stand only while it is not up.
        if (first >= 0 && !TopCentre.WarningUp && float.IsFinite(d.Missiles[first].TtiS))
        {
            // The seconds left stand level with the route's distance, and larger still at the end.
            int left = Mathf.Clamp(Mathf.CeilToInt(d.Missiles[first].TtiS), 0, 99);
            pen.Text(ScopeStr.Cat("", left, "s"), Edge, FigureY, left < 10 ? GlassType.Alert : GlassType.Hero, ScopeTone.White, HudAlign.Right);
            Take(FigureY - 26f, FigureY + 26f);
        }
        for (int i = 0; i < d.MissileCount; i++) if (i != first) Missile(d.Missiles[i], false);
        if (first >= 0) Missile(d.Missiles[first], true);
        bool envelope = d.HasSam && d.SamRings > 0;
        Radars(d, units);
        HudGlyphs.Jet(pen, Cx, Cy, 13f, 0f, ScopeTone.White);
        // The block's sign: a radar, or the launcher once this many air defences reach the aircraft.
        pen.Icon(envelope ? AvIcon.Sam : AvIcon.RadarDish, W - HudZones.SignX, 18f, 22f, envelope || locked ? ScopeTone.Amber : ScopeTone.Ink);
        if (envelope && d.SamRings > 1) pen.Text(ScopeStr.Int(d.SamRings), W - HudZones.TextX, 18f, GlassType.Body, ScopeTone.Amber, HudAlign.Right);
        pen.Rail(W, 0f, H, ScopeTone.Ink, right: true);
        pen.End();
        return H;
    }

    // ---- the dial ----

    private void Dial(bool missiles)
    {
        HudGlyphs.Dial(pen, Cx, Cy, R);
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
            // Only the marks with a name beside the dial are at full strength.
            float alpha = e.Held ? 0.5f : Said(d, n, i) ? 1f : 0.7f;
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
                if (ThreatMath.Rank(d.Emitters, n, i) == rank && Said(d, n, i)) Name(d.Emitters[i], at[i], units);
    }

    private static bool Said(in ThreatScope d, int n, int i)
    {
        int rank = ThreatMath.Rank(d.Emitters, n, i);
        return rank < Named && (d.Emitters[i].Lock || rank == 0 && !string.IsNullOrEmpty(d.Emitters[i].Name));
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

    // Name and range on the inner side of the dial; a line from them to the mark, round the rim where the dial is in the way.
    private void Name(in ThreatEmitter e, float bearing, AvUnits units)
    {
        GlassPen.Polar(bearing, 1f, out float ux, out float uy);
        float y = Free(Cy + uy * (R + 6f) - 6f, TextLine + 10f, 10f, TopLine, H - 34f);
        int cells = pen.Cells(Edge, GlassType.Label);
        Span<char> name = stackalloc char[Mathf.Clamp(cells, 1, 24)];
        int n = ThreatMath.TagName(string.IsNullOrEmpty(e.Name) ? MfdStrings.Glass.Radar : e.Name, name, name.Length);
        ScopeTone tone = e.Lock ? ScopeTone.Amber : ScopeTone.Ink;
        pen.Text(name.Slice(0, n), Edge, y, GlassType.Label, tone, HudAlign.Right);
        pen.Text(ScopeStr.Distance("", e.RangeM, units, 8), Edge, y + TextLine, GlassType.Label, tone, HudAlign.Right);
        const float x0 = Edge + 5f;
        float x1 = Cx + ux * (R + 10f), y1 = Cy + uy * (R + 10f);
        if (x1 - x0 <= 4f) return;
        if (ThreatMath.ClearOfDial(x0 - Cx, y - Cy, x1 - Cx, y1 - Cy, R + 9f)) { pen.Line(x0, y, x1, y1, tone, 0.7f, GlassType.Thin); return; }
        float touch = ThreatMath.Touch(x0 - Cx, y - Cy, R + 10f, bearing, out float along);
        // Straight across the dial the way round would be half a circle; there the height alone says which mark it is.
        if (Mathf.Abs(along) > 90f) return;
        GlassPen.Polar(touch, R + 10f, out float tx, out float ty);
        pen.Line(x0, y, Cx + tx, Cy + ty, tone, 0.7f, GlassType.Thin);
        pen.Arc(Cx, Cy, R + 10f, touch, touch + along, tone, 0.7f, GlassType.Thin);
    }

    // The height nearest to the wished one where nothing else stands beside the dial.
    private float Free(float wish, float below, float above, float min, float max)
    {
        wish = Mathf.Clamp(wish, min, max);
        float y = wish;
        for (int step = 0; step < 80; step++)
        {
            y = wish + (step + 1) / 2 * ((step & 1) == 0 ? 4f : -4f);
            if (y < min || y > max) continue;
            bool clash = false;
            for (int i = 0; i < busy && !clash; i++) clash = y - above < busyTo[i] && y + below > busyFrom[i];
            if (!clash) break;
        }
        y = Mathf.Clamp(y, min, max);
        Take(y - above, y + below);
        return y;
    }

    private void Take(float from, float to)
    {
        if (busy >= busyFrom.Length) return;
        busyFrom[busy] = from;
        busyTo[busy++] = to;
    }

    // ---- missiles ----

    private void Missile(in ThreatMissile m, bool nearest)
    {
        float fade = m.Live ? nearest ? 1f : 0.8f : ThreatMath.GhostFade(m.DefeatedS);
        if (fade <= 0f) return;
        ScopeTone tone = m.Live ? ScopeTone.Red : ScopeTone.Dim;
        Place(m.BearingDeg, m.TtiS, out float x, out float y);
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
    }

    private void Place(float bearing, float tti, out float x, out float y)
    {
        GlassPen.Polar(bearing, Mathf.Max(24f, R * Mathf.Min(1f, ThreatMath.RingFrac(tti))), out x, out y);
        x += Cx;
        y += Cy;
    }

    public void Hide()
    {
        Shown = Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
