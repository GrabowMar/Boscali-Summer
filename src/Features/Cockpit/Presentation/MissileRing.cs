using System;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The missile warning as one more gauge of the HUD, small and fine, on a ring round the aiming point: ahead is up, the wings are at the sides. A missile
/// fills a short red gauge on the side it comes from, full at impact: whole for a radar missile, broken for a heat seeker. Under the aiming point are the seconds, chevrons towards the
/// turn that brings a radar missile to the wing, and the countermeasure in the same brackets as in the bar above. Nothing here lies on the game's figures.
/// </summary>
internal sealed class MissileRing
{
    private const float Step = 4f, SecondsY = 134f, OrderY = 163f, OpenDrop = 265f, OpenRx = 470f, OpenRy = 330f, DefeatS = 0.8f, Follow = 14f;

    private GlassPen pen;
    private AvUnits units;
    private float rx, ry, shownDeg, shownHalf;
    private float calledAt;
    private int shownId = -1, calledId = -1, switchId = -1;

    /// <summary>Draws the warning about every live missile, or an empty amber gauge towards a radar that has locked on. Over an open menu it stands outside the menu's own ring, its words below.</summary>
    public void Paint(GlassPen on, in ThreatScope d, AvUnits unit, bool over)
    {
        pen = on;
        units = unit;
        rx = over ? OpenRx : ThreatRing.Rx;
        ry = over ? OpenRy : ThreatRing.Ry;
        int first = ThreatMath.Nearest(d.Missiles, d.MissileCount);
        if (first < 0)
        {
            shownId = -1;
            for (int i = 0; i < d.MissileCount; i++)
            {
                // Beaten: the gauge lets go.
                float left = 1f - d.Missiles[i].DefeatedS / DefeatS;
                if (left > 0f) Track(d.Missiles[i].BearingDeg, ThreatRing.FullDeg, ScopeTone.White, left);
            }
            for (int i = 0; i < d.EmitterCount; i++)
                if (d.Emitters[i].Lock) { Track(d.Emitters[i].BearingDeg, ThreatRing.FarDeg, ScopeTone.Amber, 1f); Mark(d.Emitters[i].BearingDeg, 9f, ScopeTone.Amber, false); }
            return;
        }

        ThreatMissile m = d.Missiles[first];
        float half = ThreatRing.Half(m.TtiS), ease = shownId != m.Id || AvMotion.ReducedMotion ? 1f : 1f - Mathf.Exp(-Follow * Time.unscaledDeltaTime);
        shownId = m.Id;
        shownDeg = Mathf.LerpAngle(shownDeg, m.BearingDeg, ease);
        shownHalf = Mathf.Lerp(shownHalf, half, ease);

        int more = 0;
        for (int i = 0; i < d.MissileCount; i++)
        {
            if (i == first || !d.Missiles[i].Live) continue;
            more++;
            Other(d.Missiles[i]);
        }
        // A radar missile loses the aircraft at its wing: chevrons until it stands there.
        float off = m.Class == ThreatSeeker.Radar ? ThreatMath.BeamOff(shownDeg, m.BeamSide == 0 ? ThreatMath.BeamSide(m.BearingDeg, 0) : m.BeamSide) : 0f;
        if (ThreatMath.Beamed(off)) off = 0f;
        Track(shownDeg, ThreatRing.FullDeg, ScopeTone.Red, 0.45f);
        Bar(shownDeg, shownHalf, HudFlash.FrameAlpha(m.AgeS, m.TtiS), m.TtiS <= ThreatRing.NearS ? 5f : 3.5f, m.Class == ThreatSeeker.Ir);
        Mark(shownDeg, 9f, ScopeTone.White, true);
        Order(d, m, more, off, over ? OpenDrop : 0f);
    }

    // ---- on the ring ----

    // What the bar can fill, a hairline closed at both ends.
    private void Track(float deg, float full, ScopeTone tone, float alpha)
    {
        Sweep(deg - full, deg + full, tone, alpha, GlassType.Thin);
        for (int side = -1; side <= 1; side += 2) Tick(deg + side * full, 4f, tone, alpha, GlassType.Line);
    }

    private void Bar(float deg, float half, float alpha, float w, bool broken)
    {
        if (!broken) Sweep(deg - half, deg + half, ScopeTone.Red, alpha, w);
        else for (float a = -half; a < half - 0.5f; a += 3f) Sweep(deg + a, deg + Mathf.Min(half, a + 1.8f), ScopeTone.Red, alpha, w);
        for (int side = -1; side <= 1; side += 2) Tick(deg + side * half, 5f, ScopeTone.White, 1f, GlassType.Line);
    }

    // Another missile: a short mark of its own with its seconds.
    private void Other(in ThreatMissile m)
    {
        Sweep(m.BearingDeg - 3f, m.BearingDeg + 3f, ScopeTone.Red, 1f, GlassType.Line);
        Mark(m.BearingDeg, 7f, ScopeTone.Red, true);
        if (!float.IsFinite(m.TtiS)) return;
        Point(m.BearingDeg, -20f, out float x, out float y);
        pen.Text(ScopeStr.Cat("", Mathf.CeilToInt(Mathf.Clamp(m.TtiS, 0f, 99f)), "s"), x, y, GlassType.Label, ScopeTone.White, HudAlign.Center);
    }

    // On the line itself, so that it never lies on a figure beside it.
    private void Mark(float deg, float size, ScopeTone tone, bool fill)
    {
        Point(deg, 0f, out float x, out float y);
        pen.Arrow(x, y, deg + 180f, size, tone, 1f, GlassType.Bold, fill);
    }

    private void Point(float deg, float outward, out float x, out float y)
    {
        ThreatRing.At(deg, rx, ry, out x, out y);
        GlassPen.Polar(deg, outward, out float dx, out float dy);
        x += dx;
        y += dy;
    }

    private void Tick(float deg, float half, ScopeTone tone, float alpha, float w)
    {
        Point(deg, half, out float x0, out float y0);
        Point(deg, -half, out float x1, out float y1);
        pen.Line(x0, y0, x1, y1, tone, alpha, w);
    }

    private void Sweep(float from, float to, ScopeTone tone, float alpha, float w)
    {
        int n = Mathf.Max(1, Mathf.CeilToInt((to - from) / Step));
        Point(from, 0f, out float x0, out float y0);
        for (int i = 1; i <= n; i++)
        {
            Point(Mathf.Lerp(from, to, (float)i / n), 0f, out float x1, out float y1);
            pen.Line(x0, y0, x1, y1, tone, alpha, w);
            x0 = x1;
            y0 = y1;
        }
    }

    // ---- under the aiming point ----

    private void Order(in ThreatScope d, in ThreatMissile m, int more, float off, float drop)
    {
        float y = SecondsY + drop, low = OrderY + drop;
        pen.Soft(-70f, y - 18f, 140f, low - y + 32f, 0.5f);
        bool timed = float.IsFinite(m.TtiS);
        if (timed) pen.Text(ScopeStr.Int(Mathf.CeilToInt(Mathf.Clamp(m.TtiS, 0f, 99f))), 0f, y, GlassType.Value, ScopeTone.White, HudAlign.Center);
        else pen.Text(ScopeStr.Distance(null, m.RangeM, units, 8), 0f, y, GlassType.Body, ScopeTone.White, HudAlign.Center);
        // The way to turn: the missile has to go right to the right wing, so the nose goes left.
        if (off != 0f)
        {
            int hand = off > 0f ? -1 : 1;
            for (int k = 0; k < 2; k++) pen.Shape(Chevron, hand * (30f + k * 9f), y, 6f, 8f, hand > 0 ? 0f : 180f, ScopeTone.White, 1f, GlassType.Line, closed: false);
        }

        byte mask = m.Class == ThreatSeeker.Ir ? HudCm.IrMask : m.Class == ThreatSeeker.Radar ? HudCm.RadarMask : (byte)0;
        float end = Counter(d, mask, off == 0f, low, m);
        // The game writes the seeker's name beside the missile itself; here only how many more there are.
        if (more > 0) pen.Text(ScopeStr.Cat("+", more), end > 0f ? end + 10f : 0f, low, GlassType.Label, ScopeTone.White, end > 0f ? HudAlign.Left : HudAlign.Center);
    }

    private static readonly float[] Chevron = { -0.5f, -1f, 0.5f, 0f, -0.5f, 1f };

    // What helps against it, its sign and its name (the bar above has the count): in brackets when it is in hand, on a dashed amber line when it has to be selected first.
    // Returns where it ends, 0 when the aircraft carries nothing against it.
    private float Counter(in ThreatScope s, byte mask, bool release, float y, in ThreatMissile m)
    {
        if (mask == 0 || s.Cm == null) return 0f;
        int best = -1;
        for (int i = 0; i < Mathf.Min(s.CmCount, HudCm.MaxStations); i++)
            if (StoresMath.Called(s.Cm[i], mask) && (best < 0 || s.Cm[i].Selected || s.Cm[best].Ammo <= 0 && !s.Cm[best].Selected)) best = i;
        if (best < 0) return 0f;
        CmStation c = s.Cm[best];
        bool empty = c.Ammo <= 0, ready = c.Selected && !empty;
        ScopeTone tone = ready ? ScopeTone.White : ScopeTone.Amber;
        string pick = ready || empty ? "" : MfdStrings.Glass.Select, word = HudCm.Word(c);
        const float size = GlassType.Label, sign = 22f, pad = 8f;
        float pickW = pick.Length > 0 ? pen.Width(pick.Length, GlassType.Label) + 8f : 0f;
        float w = pad + pickW + sign + pen.Width(word.Length, size) + pad, x = -w * 0.5f, at0 = x + pad;
        if (pickW > 0f) { pen.Text(pick, at0, y, GlassType.Label, tone); at0 += pickW; }
        if (mask == HudCm.IrMask) HudGlyphs.Flare(pen, at0 + 8f, y, 1f, tone); else HudGlyphs.Chaff(pen, at0 + 8f, y, 1f, tone);
        at0 += sign;
        at0 += pen.Text(word, at0, y, size, tone);
        const float high = 12f;
        if (ready)
        {
            // Said once for each missile, with the brackets.
            if (release && calledId != m.Id) { calledId = m.Id; calledAt = Time.unscaledTime; VisorSound.Play(VisorClip.Release, 0); }
            // Heavy brackets are the order to press now.
            float line = release ? GlassType.Bold : GlassType.Thin, alpha = release ? HudFlash.FrameAlpha(Time.unscaledTime - calledAt, 0f) : 0.8f;
            for (int side = -1; side <= 1; side += 2)
            {
                float edge = side * w * 0.5f;
                pen.Line(edge, y - high, edge, y + high, tone, alpha, line);
                pen.Line(edge, y - high, edge - side * 5f, y - high, tone, alpha, line);
                pen.Line(edge, y + high, edge - side * 5f, y + high, tone, alpha, line);
            }
        }
        else if (empty) pen.Line(x + pad + sign, y, at0, y, tone, 1f, GlassType.Bold);
        else
        {
            pen.Dashes(x, y + high, x + w, y + high, 5f, 4f, tone);
            if (switchId != m.Id) { switchId = m.Id; VisorSound.Play(VisorClip.Release, 1); }
        }
        return w * 0.5f;
    }
}
