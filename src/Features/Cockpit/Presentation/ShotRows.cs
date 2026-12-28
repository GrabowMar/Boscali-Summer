using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Everything on its way: own shots, then strikes, satellite passes and cyber attacks. Each row says at whom and when it lands;
/// the line under it is the way covered. A result stays for a moment, then its row goes.
/// </summary>
internal sealed class ShotRows
{
    private const float W = HudZones.ColumnW, Row = HudZones.ShotRow, Mark = 18f, Left = 32f, End = W - 12f;
    private const float RippleS = 0.8f, BurstS = 0.7f, FreshS = 1.5f, FadeS = 1.2f;
    private const int StrikeRowsKept = 2;

    private readonly ShotList list = new ShotList();
    private readonly char[] words = new char[48];
    private GlassPen pen;
    private float y;
    private int left;

    /// <summary>True while something moves on its own, so the list wants more than the calm refresh.</summary>
    public bool Moving { get; private set; }

    /// <summary>Draws the block in at most this many rows under its header and returns its height, 0 while nothing is on its way.</summary>
    public float Frame(bool want, float top, int rows, AvUnits units, float alpha)
    {
        int shots = 0, strikes = 0;
        StrikeScope s = default;
        if (want)
        {
            if (ScopeBus.TryRead(out ShotScope d)) { list.Read(d); shots = list.Count; }
            if (ScopeBus.TryRead(out s)) strikes = Live(s);
        }
        bool live = shots + strikes > 0 && GlassPen.Ready(ref pen, HudLayer.Data, "Shots");
        if (pen != null && pen.Alive) pen.Show(live ? alpha : 0f);
        Moving = live && shots > 0;
        if (!live) return 0f;

        HudPlan plan = HudGlass.Plan;
        pen.Place(plan.Column.X, top, plan.ColumnK);
        pen.Begin();
        // A strike has a second line for its place, as long as no shot needs the room.
        bool full = shots == 0;
        int wanted = shots + (full ? Lines(s) : Mathf.Min(strikes, StrikeRowsKept));
        int room = left = Mathf.Min(rows, wanted);
        float height = Row * (1 + room) + 8f;
        pen.Glass(0f, 0f, W, height, 14f);
        int own = Mathf.Min(shots, room - (full ? 0 : Mathf.Min(strikes, Mathf.Min(StrikeRowsKept, room - 1)))), hidden = shots > 0 ? shots + list.Hidden - own : 0;
        pen.Text(shots > 0 ? MfdStrings.Scope.Fires : MfdStrings.Scope.StrikePageTitle, 12f, 15f, GlassType.Label, ScopeTone.Dim);
        y = 2f;

        int soon = -1;
        for (int i = 0; i < own; i++) if (list[i].Seconds >= 0 && (soon < 0 || list[i].Seconds < list[soon].Seconds)) soon = i;
        for (int i = 0; i < own; i++) Shot(list[i], i == soon);
        if (strikes > 0) hidden += Strikes(s, units, full);

        ReadOnlySpan<char> status = hidden > 0 ? ScopeStr.Cat("", Mathf.Min(shots + strikes, room), MfdStrings.Glass.Shown, hidden, MfdStrings.Glass.More)
            : shots > 0 && list.Active == 0 ? MfdStrings.Glass.Recent : shots > 0 ? ScopeStr.Cat("", list.Active, MfdStrings.Glass.InFlight) : default;
        pen.Text(status, W - 18f, 15f, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
        pen.End();
        return height;
    }

    private bool Next()
    {
        if (left <= 0) return false;
        left--;
        y += Row;
        return true;
    }

    // ---- own shots ----

    private void Shot(in ShotList.Row row, bool soonest)
    {
        if (!Next()) return;
        bool flying = row.State == ShotState.InFlight && !row.Lost, hit = row.State == ShotState.Hit;
        ScopeTone tone = hit || soonest ? ScopeTone.White : row.Lost ? ScopeTone.Amber : flying ? ScopeTone.Ink : ScopeTone.Dim;
        float mid = y + 11f, line = y + 22f;
        if (row.State != ShotState.InFlight) pen.Alpha = Mathf.Clamp01((ShotMath.ResultS - row.AgeS) / FadeS);

        pen.Diamond(Mark, mid, 6f, tone, 1f, GlassType.Thin, hit);
        if (row.State == ShotState.Miss || row.State == ShotState.Defeated) Cross(Mark, mid, tone);
        // Its own seeker has the target now: the pilot is free to turn away.
        if (flying && row.PitbullS < RippleS) pen.Ring(Mark, mid, 6f + 14f * row.PitbullS / RippleS, ScopeTone.White, 1f - row.PitbullS / RippleS);

        float used;
        if (hit) used = pen.Chip(MfdStrings.Glass.Hit, End, mid, tone, row.AgeS < FreshS, GlassAlign.Right, h: 22f);
        else
        {
            ReadOnlySpan<char> word = row.State == ShotState.Miss ? MfdStrings.Glass.Miss : row.State == ShotState.Defeated ? MfdStrings.Glass.Defeated : row.Lost ? MfdStrings.Glass.Lost
                : row.Seconds > 999 ? ">999s" : row.Seconds >= 0 ? ScopeStr.Cat("", row.Seconds, "s") : row.Phase ?? "--";
            used = pen.Text(word, End, mid, flying && row.Seconds >= 0 ? GlassType.Body : GlassType.Label, tone, GlassAlign.Right);
        }
        Name(row.Target ?? row.Name, Left, mid, End - used - 12f, tone);

        if (flying) Way(line, row.Frac, tone, row.Seeking);
        else if (hit)
        {
            Way(line, 1f, tone, true);
            if (row.AgeS < BurstS) pen.Ring(End, line, 4f + 14f * row.AgeS / BurstS, ScopeTone.White, 1f - row.AgeS / BurstS);
        }
        else if (row.Lost) Way(line, row.Frac, tone, false);
        pen.Alpha = 1f;
    }

    // ---- strikes, satellites, cyber attacks, perks ----

    private static int Live(in StrikeScope d)
    {
        int n = (d.SatOpen ? 1 : 0) + (d.CyberLive ? 1 : 0);
        for (int i = 0; i < d.TrackCount; i++) if (StrikeMath.Live(d.Tracks[i])) n++;
        return n > 0 || Armed(d) ? n + (d.PerkCount > 0 ? 1 : 0) : 0;
    }

    private static bool Armed(in StrikeScope d)
    {
        for (int i = 0; i < d.PerkCount; i++) if (d.Perks[i].State == PerkPhase.Armed) return true;
        return false;
    }

    private static int Lines(in StrikeScope d)
    {
        int n = (d.SatOpen ? 1 : 0) + (d.CyberLive ? 2 : 0) + (d.PerkCount > 0 ? 1 : 0);
        for (int i = 0; i < d.TrackCount; i++) if (StrikeMath.Live(d.Tracks[i])) n += 2;
        return n;
    }

    /// <summary>Returns how many found no row.</summary>
    private int Strikes(in StrikeScope d, AvUnits units, bool full)
    {
        int missed = 0, soon = StrikeMath.Soonest(d.Tracks, d.TrackCount);
        for (int i = 0; i < d.TrackCount; i++)
        {
            StrikeTrack t = d.Tracks[i];
            StrikePhase phase = StrikeMath.Phase(t);
            if (phase == StrikePhase.Done) continue;
            if (!Next()) { missed++; continue; }
            bool close = StrikeMath.Close(t), falling = StrikeMath.InFlight(t);
            ScopeTone tone = close ? ScopeTone.Amber : i == soon ? ScopeTone.White : ScopeTone.Ink;
            float mid = y + 11f, line = y + 22f;
            pen.Arrow(Mark, mid, 180f, 8f, tone, 1f, GlassType.Thin, StrikeMath.Moving(t));
            if (!falling && -t.Eta < BurstS) pen.Ring(Mark, mid, 8f - 14f * t.Eta / BurstS, tone, 1f + t.Eta / BurstS);
            float used = phase == StrikePhase.Impact ? pen.Chip(OpsScopeWords.Phase(t, phase), End, mid, tone, -t.Eta < FreshS, GlassAlign.Right, h: 22f)
                : pen.Text(ScopeStr.Cat("", Up(phase == StrikePhase.Effect ? t.Linger + t.Eta : t.Eta), "s"), End, mid, GlassType.Body, tone, GlassAlign.Right);
            float x = Left + Name(OpsScopeWords.Name(t.Kind), Left, mid, End - used - 12f, tone) + 10f;
            if (!full && !string.IsNullOrEmpty(t.Target)) Name(t.Target, x, mid, End - used - 12f, ScopeTone.Dim);
            // A gun that still loads has not fired: its line is broken.
            if (falling) Way(line, StrikeMath.Along(t), tone, StrikeMath.Moving(t));
            if (full && Next()) Place(close ? MfdStrings.Glass.Close : OpsScopeWords.Phase(t, phase), t.Target, t.RangeM, t.BearingDeg, units, close ? ScopeTone.Amber : ScopeTone.Dim);
        }
        if (d.SatOpen)
        {
            if (Next())
            {
                ScopeTone tone = StrikeMath.SatLate(d.SatLeft) ? ScopeTone.Amber : ScopeTone.Ink;
                float mid = y + 11f;
                pen.Diamond(Mark, mid, 4f, tone, 1f, GlassType.Thin, fill: true);
                pen.Line(Mark - 10f, mid, Mark + 10f, mid, tone, 1f, GlassType.Bold);
                float used = pen.Text(ScopeStr.Cat("", Up(d.SatLeft), "s"), End, mid, GlassType.Body, tone, GlassAlign.Right), x = Left;
                x += pen.Text(d.SatCamera ? MfdStrings.Scope.SatOptical : MfdStrings.Scope.SatRadar, x, mid, GlassType.Label, tone) + 12f;
                Name(d.SatCamera ? MfdStrings.Scope.R2Camera : MfdStrings.Scope.R1Recon, x, mid, End - used - 12f, ScopeTone.Dim, GlassType.Label);
                Way(y + 22f, StrikeMath.SatFill(d.SatLeft, d.SatTotal), tone, true);
            }
            else missed++;
        }
        if (d.CyberLive)
        {
            if (Next())
            {
                bool on = d.CyberEta <= 0f, inside = on && d.CyberRangeM <= d.CyberRadiusM;
                ScopeTone tone = on && d.CyberLeft < StrikeMath.CyberLateS ? ScopeTone.Amber : inside ? ScopeTone.White : ScopeTone.Ink;
                float mid = y + 11f;
                pen.Ring(Mark, mid, 8f, tone, 1f, on ? GlassType.Line : GlassType.Thin);
                // The dot is the aircraft: inside the circle or beside it.
                pen.Fill(Mark + (inside ? -2f : 9f), mid - 2f, 4f, 4f, tone);
                float used = pen.Text(ScopeStr.Cat("", Up(on ? d.CyberLeft : d.CyberEta), "s"), End, mid, GlassType.Body, tone, GlassAlign.Right);
                Name(string.IsNullOrEmpty(d.CyberName) ? MfdStrings.Glass.CyberAttack : d.CyberName, Left, mid, End - used - 12f, tone);
                if (on) Way(y + 22f, StrikeMath.SatFill(d.CyberLeft, d.CyberTotal), tone, true);
                if (full && Next()) Place(!on ? MfdStrings.Scope.Rolling : inside ? MfdStrings.Scope.Inside : MfdStrings.Scope.Active, null, d.CyberRangeM, d.CyberBearingDeg, units, ScopeTone.Dim);
            }
            else missed++;
        }
        if (d.PerkCount > 0 && Next())
        {
            int n = Mathf.Min(d.PerkCount, StrikeMath.MaxTracks);
            float cell = (W - 24f) / n, mid = y + 11f;
            for (int i = 0; i < n; i++)
            {
                PerkTile p = d.Perks[i];
                bool cooling = p.State == PerkPhase.Cooling, armed = p.State == PerkPhase.Armed;
                ScopeTone tone = armed ? ScopeTone.White : cooling ? ScopeTone.Dim : ScopeTone.Ink;
                float x = 12f + i * cell;
                pen.Diamond(x + 6f, mid, armed ? 6f : 4f, tone, 1f, GlassType.Thin, !cooling);
                float used = pen.Text(armed ? MfdStrings.Glass.On : OpsScopeWords.Perk(p), x + cell - 8f, mid, GlassType.Label, tone, GlassAlign.Right);
                Name(p.Name, x + 16f, mid, x + cell - used - 14f, tone, GlassType.Label);
            }
        }
        return missed;
    }

    // The second line of a strike: what it does, at what, how far and where.
    private void Place(string phase, string target, float rangeM, float bearingDeg, AvUnits units, ScopeTone tone)
    {
        float mid = y + 11f, x = Left + pen.Text(phase, Left, mid, GlassType.Label, tone) + 12f;
        int brg = ((int)Math.Round(bearingDeg) % 360 + 360) % 360, n = AvUnitTable.DistanceReading(words, 0, rangeM, units);
        n = AvNumFormat.Write(words, AvNumFormat.Append(words, n, brg < 10 ? "  00" : brg < 100 ? "  0" : "  "), brg, 0);
        float used = pen.Text(words.AsSpan(0, n), End, mid, GlassType.Label, tone, GlassAlign.Right);
        if (!string.IsNullOrEmpty(target)) Name(target, x, mid, End - used - 12f, tone, GlassType.Label);
    }

    // ---- parts of a row ----

    private float Name(string text, float x, float mid, float right, ScopeTone tone, float size = GlassType.Body)
    {
        int cells = pen.Cells(right - x, size);
        if (cells < 3) return 0f;
        Span<char> label = stackalloc char[Mathf.Min(cells, 40)];
        return pen.Text(label.Slice(0, ShotList.Label(text, label)), x, mid, size, tone);
    }

    private void Way(float line, float share, ScopeTone tone, bool solid)
    {
        const float width = End - Left;
        float done = width * Mathf.Clamp01(share);
        pen.Fill(Left, line - 1f, width, 2f, ScopeTone.Faint, 0.7f);
        if (solid) pen.Fill(Left, line - 1.5f, done, 3f, tone);
        else pen.Dashes(Left, line, Left + done, line, 8f, 5f, tone, 1f, GlassType.Bold);
    }

    private void Cross(float x, float mid, ScopeTone tone)
    {
        pen.Line(x - 8f, mid - 8f, x + 8f, mid + 8f, tone);
        pen.Line(x - 8f, mid + 8f, x + 8f, mid - 8f, tone);
    }

    private static int Up(float seconds) => (int)Math.Ceiling(Math.Max(0f, Math.Min(5999f, seconds)));

    public void Hide()
    {
        Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
