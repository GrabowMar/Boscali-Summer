using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Everything on its way: own shots, then strikes, satellite passes and cyber attacks. Each row says what, at whom, where, and when it lands;
/// the line under it is the way covered. A result stays for a moment, then its row goes.
/// </summary>
internal sealed class ShotRows
{
    private const int NameChars = 9, TargetChars = 13, StrikeRowsKept = 2;
    private const float Glyph = 24f, RippleS = 0.8f, BurstS = 0.7f, FadeS = 1.2f;

    private readonly ShotList list = new ShotList();
    private readonly char[] words = new char[48];
    private GlassPen pen;
    private ZoneRect zone;
    private float y, step, cell;
    private int left;

    /// <summary>True while something moves on its own, so the list wants more than the calm refresh.</summary>
    public bool Moving { get; private set; }

    public void Frame(bool want, AvUnits units)
    {
        int shots = 0, strikes = 0;
        StrikeScope s = default;
        if (want)
        {
            if (ScopeBus.TryRead(out ShotScope d)) { list.Read(d); shots = list.Count; }
            if (ScopeBus.TryRead(out s)) strikes = Live(s);
        }
        bool live = shots + strikes > 0 && GlassPen.Ready(ref pen, HudLayer.Data, "Shots");
        if (pen != null && pen.Alive) pen.Show(live ? 1f : 0f);
        Moving = live && shots > 0;
        if (!live) return;

        pen.Begin();
        zone = HudGlass.Zone(HudZone.Shots);
        step = HudZones.Row * pen.K;
        cell = pen.Width(1, GlassType.Label);
        left = Mathf.Max(1, Mathf.FloorToInt(zone.H / step + 0.01f) - 1);
        int own = Mathf.Min(shots, left - Mathf.Min(strikes, StrikeRowsKept)), hidden = shots + (shots > 0 ? list.Hidden : 0) - own;
        y = zone.Y + step * 0.5f;
        pen.Fill(zone.X, zone.Y, zone.W, step * (1 + Mathf.Min(left, own + strikes)), ScopeTone.Plate, 0.55f);
        float w = pen.Text(shots > 0 ? MfdStrings.Glass.Shots : MfdStrings.Glass.Strikes, zone.X + 6f, y, GlassType.Label, ScopeTone.Dim);
        if (shots > 0 && list.Active > 0) pen.Text(ScopeStr.Int(list.Active), zone.X + w + 16f, y, GlassType.Label);
        for (int i = 0; i < own; i++) Shot(list[i]);
        if (strikes > 0) hidden += strikes - Strikes(s, units);
        if (hidden > 0) pen.Text(ScopeStr.Cat("+", hidden, MfdStrings.Glass.More), zone.Right - 6f, zone.Y + step * 0.5f, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
        pen.End();
    }

    private bool Next()
    {
        if (left <= 0) return false;
        left--;
        y += step;
        return true;
    }

    // ---- own shots ----

    private void Shot(in ShotList.Row row)
    {
        if (!Next()) return;
        bool flying = row.State == ShotState.InFlight && !row.Lost;
        ScopeTone tone = row.State == ShotState.Hit ? ScopeTone.Hi : row.State == ShotState.Defeated || row.Lost ? ScopeTone.Amber : flying ? ScopeTone.Ink : ScopeTone.Dim;
        float gx = zone.X + 12f;
        if (row.State != ShotState.InFlight) pen.Alpha = Mathf.Clamp01((ShotMath.ResultS - row.AgeS) / FadeS);
        // Outline while guided from the aircraft, solid once its own seeker has the target.
        if (flying) pen.Arrow(gx, y, 0f, 8f, tone, 1f, GlassType.Thin, row.Seeking);
        else if (row.State == ShotState.Hit) pen.Diamond(gx, y, 7f, tone, 1f, GlassType.Thin, fill: true);
        else Cross(gx, tone);
        if (flying && row.PitbullS < RippleS) pen.Ring(gx, y, 8f + 14f * row.PitbullS / RippleS, ScopeTone.Hi, 1f - row.PitbullS / RippleS);

        // Large words leave no room for the weapon's name; whom it flies at matters more.
        bool both = Glyph + (NameChars + 1 + TargetChars + 9) * cell <= zone.W;
        float x = zone.X + Glyph;
        if (both) { Word(row.Name, x, NameChars, tone); x += (NameChars + 1) * cell; }
        Word(row.Target, x, TargetChars, tone);

        if (row.State == ShotState.Hit) Right(MfdStrings.Glass.Hit, tone);
        else if (row.State == ShotState.Miss) Right(MfdStrings.Glass.Miss, tone);
        else if (row.State == ShotState.Defeated) Right(MfdStrings.Glass.Defeated, tone);
        else if (row.Lost) Right(MfdStrings.Glass.Lost, tone);
        else if (row.Seconds > 999) Right(">999 s", tone);
        else if (row.Seconds >= 0) Right(ScopeStr.Cat("", row.Seconds, MfdStrings.Glass.Seconds), tone);
        else Right(row.Phase, tone);

        if (flying) Way(row.Frac, tone, row.Seeking);
        else if (row.State == ShotState.Hit)
        {
            Way(1f, tone, true);
            if (row.AgeS < BurstS) pen.Ring(zone.Right - 6f, y + step * 0.5f - 3f, 4f + 14f * row.AgeS / BurstS, ScopeTone.Hi, 1f - row.AgeS / BurstS);
        }
        pen.Alpha = 1f;
    }

    // ---- strikes, satellites, cyber attacks, perks ----

    private static int Live(in StrikeScope d)
    {
        int n = (d.SatOpen ? 1 : 0) + (d.CyberLive ? 1 : 0);
        for (int i = 0; i < d.TrackCount; i++) if (StrikeMath.Live(d.Tracks[i])) n++;
        bool armed = false;
        for (int i = 0; i < d.PerkCount; i++) armed |= d.Perks[i].State == PerkPhase.Armed;
        return d.PerkCount > 0 && (n > 0 || armed) ? n + 1 : n;
    }

    private int Strikes(in StrikeScope d, AvUnits units)
    {
        int shown = 0, soon = StrikeMath.Soonest(d.Tracks, d.TrackCount);
        for (int i = 0; i < d.TrackCount; i++)
        {
            StrikeTrack t = d.Tracks[i];
            StrikePhase phase = StrikeMath.Phase(t);
            if (phase == StrikePhase.Done || !Next()) continue;
            shown++;
            bool close = StrikeMath.Close(t), falling = StrikeMath.InFlight(t);
            ScopeTone tone = close ? ScopeTone.Amber : i == soon || !falling ? ScopeTone.Hi : ScopeTone.Ink;
            float gx = zone.X + 12f;
            if (falling) pen.Arrow(gx, y, 180f, 8f, tone, 1f, GlassType.Thin, StrikeMath.Moving(t));
            else pen.Diamond(gx, y, 7f, tone, 1f, GlassType.Thin, fill: true);
            Columns(OpsScopeWords.Short(t.Kind), t.Target, t.RangeM, t.BearingDeg, units, tone, close ? ScopeTone.Amber : ScopeTone.Dim);
            if (phase == StrikePhase.Impact) Right(OpsScopeWords.Phase(t, phase), tone);
            else Right(ScopeStr.Cat("", Up(phase == StrikePhase.Effect ? t.Linger + t.Eta : t.Eta), MfdStrings.Glass.Seconds), tone);
            // A gun that still loads has not fired: its line is broken.
            if (falling) Way(StrikeMath.Along(t), tone, StrikeMath.Moving(t));
            else if (-t.Eta < BurstS) pen.Ring(gx, y, 8f + 14f * -t.Eta / BurstS, tone, 1f + t.Eta / BurstS);
        }
        if (d.SatOpen && Next())
        {
            shown++;
            ScopeTone tone = StrikeMath.SatLate(d.SatLeft) ? ScopeTone.Amber : ScopeTone.Ink;
            float gx = zone.X + 12f;
            pen.Diamond(gx, y, 4f, tone, 1f, GlassType.Thin, fill: true);
            pen.Line(gx - 10f, y, gx + 10f, y, tone, 1f, GlassType.Bold);
            float x = zone.X + Glyph;
            x += pen.Text(d.SatCamera ? MfdStrings.Scope.SatOptical : MfdStrings.Scope.SatRadar, x, y, GlassType.Label, tone) + 2f * cell;
            if (Fits(x, 10)) pen.Text(d.SatCamera ? MfdStrings.Scope.R2Camera : MfdStrings.Scope.R1Recon, x, y, GlassType.Label, ScopeTone.Dim);
            Right(ScopeStr.Cat("", Up(d.SatLeft), MfdStrings.Glass.Seconds), tone);
            Way(StrikeMath.SatFill(d.SatLeft, d.SatTotal), tone, true);
        }
        if (d.CyberLive && Next())
        {
            shown++;
            bool on = d.CyberEta <= 0f, inside = on && d.CyberRangeM <= d.CyberRadiusM;
            ScopeTone tone = on && d.CyberLeft < StrikeMath.CyberLateS ? ScopeTone.Amber : inside ? ScopeTone.Hi : ScopeTone.Ink;
            float gx = zone.X + 12f;
            pen.Ring(gx, y, 8f, tone, 1f, on ? GlassType.Line : GlassType.Thin);
            // The dot is the aircraft: inside the circle or beside it.
            pen.Fill(gx + (inside ? -2f : 9f), y - 2f, 4f, 4f, tone);
            Columns(string.IsNullOrEmpty(d.CyberName) ? MfdStrings.Glass.CyberAttack : d.CyberName, !on ? MfdStrings.Scope.Rolling : inside ? MfdStrings.Scope.Inside : MfdStrings.Scope.Active, d.CyberRangeM, d.CyberBearingDeg, units, tone, ScopeTone.Dim);
            Right(ScopeStr.Cat("", Up(on ? d.CyberLeft : d.CyberEta), MfdStrings.Glass.Seconds), tone);
            if (on) Way(StrikeMath.SatFill(d.CyberLeft, d.CyberTotal), tone, true);
        }
        if (d.PerkCount > 0 && Next())
        {
            shown++;
            int n = Mathf.Min(d.PerkCount, 3);
            float w = (zone.W - 12f) / n;
            for (int i = 0; i < n; i++)
            {
                PerkTile p = d.Perks[i];
                bool cooling = p.State == PerkPhase.Cooling, armed = p.State == PerkPhase.Armed;
                ScopeTone tone = armed ? ScopeTone.Hi : cooling ? ScopeTone.Dim : ScopeTone.Ink;
                float x = zone.X + 6f + i * w;
                pen.Diamond(x + 6f, y, armed ? 6f : 4f, tone, 1f, GlassType.Thin, !cooling);
                string state = armed ? MfdStrings.Glass.On : OpsScopeWords.Perk(p);
                int room = (int)((w - 18f) / cell) - state.Length - 1;
                float used = room > 2 ? Word(p.Name, x + 16f, room, tone) + cell : 0f;
                pen.Text(state, x + 16f + used, y, GlassType.Label, tone);
            }
        }
        return shown;
    }

    // ---- parts of a row ----

    private void Columns(string name, string target, float rangeM, float bearingDeg, AvUnits units, ScopeTone tone, ScopeTone whereTone)
    {
        float x = zone.X + Glyph;
        x += Word(name, x, NameChars + 2, tone) + cell;
        int where = AvUnitTable.DistanceReading(words, 0, rangeM, units);
        int brg = ((int)Math.Round(bearingDeg) % 360 + 360) % 360;
        where = AvNumFormat.Append(words, where, brg < 10 ? " 00" : brg < 100 ? " 0" : " ");
        where = AvNumFormat.Append(words, AvNumFormat.Write(words, where, brg, 0), "°");
        // Right-aligned before the seconds; the target takes what is left between.
        float end = zone.Right - 6f - 7f * cell;
        pen.Text(words.AsSpan(0, where), end, y, GlassType.Label, whereTone, GlassAlign.Right);
        int room = (int)((end - where * cell - x) / cell) - 1;
        if (room >= 4 && !string.IsNullOrEmpty(target)) Word(target, x, room, tone);
    }

    private bool Fits(float x, int chars) => x + (chars + 6) * cell <= zone.Right;

    private float Word(string text, float x, int chars, ScopeTone tone)
    {
        Span<char> cut = stackalloc char[Mathf.Clamp(chars, 1, 40)];
        return pen.Text(cut.Slice(0, ShotList.Label(text, cut)), x, y, GlassType.Label, tone);
    }

    private void Right(ReadOnlySpan<char> text, ScopeTone tone) => pen.Text(text, zone.Right - 6f, y, GlassType.Label, tone, GlassAlign.Right);

    private void Way(float share, ScopeTone tone, bool solid)
    {
        float line = y + step * 0.5f - 3f, from = zone.X + Glyph, width = zone.W - Glyph - 6f, done = width * Mathf.Clamp01(share);
        pen.Fill(from, line, width, 2f, ScopeTone.Faint);
        if (solid) pen.Fill(from, line, done, 2f, tone);
        else pen.Dashes(from, line + 1f, from + done, line + 1f, 8f, 5f, tone);
    }

    private void Cross(float x, ScopeTone tone)
    {
        pen.Line(x - 6f, y - 6f, x + 6f, y + 6f, tone);
        pen.Line(x - 6f, y + 6f, x + 6f, y - 6f, tone);
    }

    private static int Up(float seconds) => (int)Math.Ceiling(Math.Max(0f, Math.Min(5999f, seconds)));

    public void Hide()
    {
        Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
