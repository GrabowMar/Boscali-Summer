using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The sky around the aircraft from above, nose up: radars that see you stand closer to the middle the nearer they are, missiles move in as
/// they get closer in time, and against a radar missile the dial shows where to turn. With nobody looking there is no dial.
/// </summary>
internal sealed class ThreatDial
{
    private const float R = HudZones.DialR, NewLockS = 0.7f, NewMissileS = 0.6f, WedgeHalf = 9f, MarchDegS = 14f;
    private const int Rows = 2, NameChars = 15, TrailPoints = 11;

    private static readonly float[] Jet = { 0f, -1f, 0.22f, -0.1f, 1f, 0.45f, 0.22f, 0.4f, 0f, 0.9f, -0.22f, 0.4f, -1f, 0.45f, -0.22f, -0.1f };

    private readonly char[] words = new char[32];
    private GlassPen pen;
    private float cx, cy, now, rowY;
    private int rows;
    private ZoneRect zone;

    /// <summary>True while the dial is up, so nothing else repeats what it says.</summary>
    public bool Shown { get; private set; }

    /// <summary>True while a missile flies: the dial then wants more than the calm refresh.</summary>
    public bool Moving { get; private set; }

    public void Frame(bool want, AvUnits units, float time)
    {
        ThreatScope d = default;
        Shown = want && ScopeBus.TryRead(out d) && (d.MissileCount > 0 || d.EmitterCount > 0 || d.HasSam && d.SamRings > 0) && GlassPen.Ready(ref pen, HudLayer.Data, "Threats");
        Moving = Shown && d.MissileCount > 0;
        if (pen != null && pen.Alive) pen.Show(Shown ? 1f : 0f);
        if (!Shown) return;

        now = time;
        pen.Begin();
        zone = HudGlass.Zone(HudZone.Threat);
        cx = zone.MidX;
        cy = zone.Y + R;
        int first = ThreatMath.Nearest(d.Missiles, d.MissileCount);
        pen.Fill(zone.X, zone.Y, zone.W, 2f * R + 6f, ScopeTone.Plate, 0.4f);
        if (first >= 0) Turn(d.Missiles[first]);
        Dial(d.MissileCount > 0);
        for (int i = 0; i < d.EmitterCount; i++) Radar(d.Emitters[i]);
        for (int i = 0; i < d.MissileCount; i++) if (i != first) Missile(d.Missiles[i], false, d.MissileCount > 1);
        if (first >= 0)
        {
            ThreatMissile m = d.Missiles[first];
            Missile(m, true, d.MissileCount > 1);
            if (ThreatMath.Warn(m.TtiS)) pen.Ring(cx, cy, 20f, ScopeTone.Red, AvMotion.ReducedMotion ? 1f : HudFlash.FrameAlpha(m.AgeS, m.TtiS));
        }
        pen.Shape(Jet, cx, cy, 10f, 12f, 0f, ScopeTone.Ink, 1f, GlassType.Thin);
        List(d, first, units);
        pen.End();
    }

    // ---- the dial ----

    private void Dial(bool missiles)
    {
        pen.Ring(cx, cy, R, ScopeTone.Dim, 1f, GlassType.Thin);
        for (int deg = 30; deg < 360; deg += 30) Radial(deg, R - (deg % 90 == 0 ? 8f : 5f), R, ScopeTone.Dim, 1f, GlassType.Thin);
        pen.Shape(GlassShapes.Triangle, cx, cy - R, 6f, 6f, 0f, ScopeTone.Hi, 1f, 0f, fill: true);
        // Ten and five seconds from the aircraft, only while a missile flies.
        for (int ring = 0; missiles && ring < 2; ring++)
        {
            float r = R * ThreatMath.RingFrac(ring == 0 ? 10f : 5f);
            for (int deg = 0; deg < 360; deg += 20) pen.Arc(cx, cy, r, deg, deg + 11f, ScopeTone.Faint, 1f, GlassType.Thin);
        }
    }

    private void Radial(float deg, float from, float to, ScopeTone tone, float alpha = 1f, float w = GlassType.Line)
    {
        GlassPen.Polar(deg, 1f, out float ux, out float uy);
        pen.Line(cx + ux * from, cy + uy * from, cx + ux * to, cy + uy * to, tone, alpha, w);
    }

    private void Radar(in ThreatEmitter e)
    {
        float r = R * ThreatMath.SpokeIn(e.RangeM), alpha = e.Held ? 0.5f : 1f;
        GlassPen.Polar(e.BearingDeg, r, out float x, out float y);
        x += cx;
        y += cy;
        // A search radar is information in the HUD's own colour; a lock is a caution and reaches in from the rim.
        if (!e.Lock) { pen.Diamond(x, y, 6f, ScopeTone.Ink, alpha, GlassType.Thin, !e.Held); return; }
        Radial(e.BearingDeg, R, r + 8f, ScopeTone.Amber, alpha, GlassType.Bold);
        pen.Diamond(x, y, 8f, ScopeTone.Amber, alpha, GlassType.Thin, fill: true);
        if (e.AgeS < NewLockS) pen.Ring(x, y, 8f + 20f * AvEase.EaseOutCubic(e.AgeS / NewLockS), ScopeTone.Hi, 1f - e.AgeS / NewLockS);
    }

    private void Missile(in ThreatMissile m, bool nearest, bool several)
    {
        float fade = m.Live ? nearest ? 1f : 0.7f : ThreatMath.GhostFade(m.DefeatedS);
        if (fade <= 0f) return;
        ScopeTone tone = m.Live ? ScopeTone.Red : ScopeTone.Dim;
        Place(m.BearingDeg, m.TtiS, out float x, out float y);
        int trail = Mathf.Min(m.TrailCount, TrailPoints);
        for (int k = 0; k < trail; k++)
        {
            Place(m.Trail[3 * k], m.Trail[3 * k + 1], out float x0, out float y0);
            float x1 = x, y1 = y;
            if (k + 1 < trail) Place(m.Trail[3 * k + 3], m.Trail[3 * k + 4], out x1, out y1);
            pen.Line(x0, y0, x1, y1, tone, fade * (k + 1f) / (trail + 1f), nearest ? GlassType.Line : GlassType.Thin);
        }
        pen.Arrow(x, y, m.BearingDeg + 180f, nearest ? 11f : 9f, tone, fade, GlassType.Thin, m.Live);
        if (!m.Live)
        {
            pen.Line(x - 8f, y - 8f, x + 8f, y + 8f, ScopeTone.Dim, fade);
            pen.Line(x - 8f, y + 8f, x + 8f, y - 8f, ScopeTone.Dim, fade);
            return;
        }
        if (m.AgeS < NewMissileS) pen.Ring(x, y, 6f + 24f * AvEase.EaseOutCubic(m.AgeS / NewMissileS), ScopeTone.Hi, 1f - m.AgeS / NewMissileS);
        GlassPen.Polar(m.BearingDeg, R + 18f, out float ox, out float oy);
        // One missile shows its seconds at the rim; of several each shows its number, and the list has the seconds.
        if (several) pen.Text(ScopeStr.Cat(MfdStrings.Scope.M, m.Number), cx + ox, cy + oy, GlassType.Label, ScopeTone.Red, GlassAlign.Center);
        else if (float.IsFinite(m.TtiS)) pen.Text(ScopeStr.Int(Seconds(m.TtiS)), cx + ox, cy + oy, GlassType.Label, ScopeTone.Red, GlassAlign.Center);
    }

    private void Place(float bearing, float tti, out float x, out float y)
    {
        GlassPen.Polar(bearing, Mathf.Max(16f, R * Mathf.Min(1f, ThreatMath.RingFrac(tti))), out x, out y);
        x += cx;
        y += cy;
    }

    // A radar missile loses an aircraft that flies across it: the wedge is where it should stand, the arc how far to turn.
    private void Turn(in ThreatMissile m)
    {
        if (m.Class != ThreatSeeker.Radar) return;
        int side = m.BeamSide == 0 ? ThreatMath.BeamSide(m.BearingDeg, 0) : m.BeamSide;
        float off = ThreatMath.BeamOff(m.BearingDeg, side), mid = side > 0 ? 90f : 270f, inner = R * 0.3f;
        bool there = ThreatMath.Beamed(off);
        pen.Arc(cx, cy, (R + inner) * 0.5f, mid - WedgeHalf, mid + WedgeHalf, ScopeTone.Ink, there ? 0.3f : 0.1f, R - inner);
        for (int edge = -1; edge <= 1; edge += 2)
        {
            GlassPen.Polar(mid + edge * WedgeHalf, 1f, out float ux, out float uy);
            if (there) pen.Line(cx + ux * inner, cy + uy * inner, cx + ux * R, cy + uy * R, ScopeTone.Hi);
            else pen.Dashes(cx + ux * inner, cy + uy * inner, cx + ux * R, cy + uy * R, 5f, 4f, ScopeTone.Ink, 0.8f, GlassType.Thin);
        }
        float way = Mathf.Abs(off) - 6f;
        if (there || way < 4f) return;
        float turn = Mathf.Sign(off), start = m.BearingDeg + turn * 6f, march = AvMotion.ReducedMotion ? 0f : Mathf.Repeat(now * MarchDegS, 9f);
        for (float a = march - 9f; a < way; a += 9f)
        {
            float from = Mathf.Max(0f, a), to = Mathf.Min(way, a + 6f);
            if (to > from) pen.Arc(cx, cy, R - 11f, start + turn * from, start + turn * to, ScopeTone.Hi);
        }
        GlassPen.Polar(start + turn * way, R - 11f, out float tx, out float ty);
        pen.Arrow(cx + tx, cy + ty, start + turn * (way + 90f), 7f, ScopeTone.Hi, 1f, GlassType.Thin, fill: true);
    }

    // ---- the list: missiles, locks, air defence, then radars that only search ----

    private void List(in ThreatScope d, int first, AvUnits units)
    {
        rows = 0;
        rowY = zone.Y + 2f * R + 6f + HudZones.KeyRow * pen.K * 0.5f;
        if (first >= 0)
        {
            MissileRow(d.Missiles[first], units);
            int second = -1;
            for (int i = 0; i < d.MissileCount; i++) if (i != first && d.Missiles[i].Live && (second < 0 || ThreatMath.Sooner(d.Missiles[i], d.Missiles[second]))) second = i;
            if (second >= 0) MissileRow(d.Missiles[second], units);
        }
        int shown = Emitters(d, true, units);
        if (d.HasSam && d.SamRings > 0 && Row())
            pen.Text(d.SamRings == 1 ? MfdStrings.Glass.SamRange : ScopeStr.Cat(MfdStrings.Glass.SamsInRange, d.SamRings), zone.X + 6f, rowY, GlassType.Label, ScopeTone.Amber);
        shown += Emitters(d, false, units);
        if (shown > 0 && shown < d.EmitterCount) pen.Text(ScopeStr.Cat("+", d.EmitterCount - shown), zone.Right - 6f, rowY, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
    }

    private bool Row()
    {
        if (rows >= Rows) return false;
        if (rows++ > 0) rowY += HudZones.KeyRow * pen.K;
        pen.Fill(zone.X, rowY - HudZones.KeyRow * pen.K * 0.5f, zone.W, HudZones.KeyRow * pen.K, ScopeTone.Plate, 0.55f);
        return true;
    }

    private void MissileRow(in ThreatMissile m, AvUnits units)
    {
        if (!Row()) return;
        int n = AvNumFormat.Write(words, AvNumFormat.Append(words, 0, MfdStrings.Scope.M), m.Number, 0);
        n = AvNumFormat.Append(words, AvNumFormat.Append(words, n, " "), m.Seeker);
        n = AvUnitTable.DistanceReading(words, AvNumFormat.Append(words, n, " "), m.RangeM, units);
        pen.Text(words.AsSpan(0, n), zone.X + 6f, rowY, GlassType.Label, ScopeTone.Red);
        if (float.IsFinite(m.TtiS)) pen.Text(ScopeStr.Cat("", Seconds(m.TtiS), MfdStrings.Glass.Seconds), zone.Right - 6f, rowY, GlassType.Label, ScopeTone.Red, GlassAlign.Right);
    }

    private int Emitters(in ThreatScope d, bool locks, AvUnits units)
    {
        int shown = 0, chars = Mathf.Min(NameChars, (int)((zone.W - 32f) / pen.Width(1, GlassType.Label)) - (locks ? 5 : 3));
        for (int rank = 0; rank < d.EmitterCount; rank++)
            for (int i = 0; i < d.EmitterCount; i++)
            {
                if (d.Emitters[i].Lock != locks || ThreatMath.Rank(d.Emitters, d.EmitterCount, i) != rank || !Row()) continue;
                shown++;
                ScopeTone tone = locks ? ScopeTone.Amber : ScopeTone.Ink;
                pen.Diamond(zone.X + 12f, rowY, 6f, tone, 1f, GlassType.Thin, fill: true);
                pen.Text(ScopeStr.Distance(d.Emitters[i].Name, d.Emitters[i].RangeM, units, chars, wholeWords: true), zone.X + 26f, rowY, GlassType.Label, tone);
                if (locks) pen.Text(MfdStrings.Glass.Lock, zone.Right - 6f, rowY, GlassType.Label, tone, GlassAlign.Right);
            }
        return shown;
    }

    private static int Seconds(float tti) => Mathf.Clamp(Mathf.CeilToInt(tti), 0, 99);

    public void Hide()
    {
        Shown = Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
