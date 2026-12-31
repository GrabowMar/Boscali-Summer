using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>What was called in and is on its way: strikes, satellite passes, cyber attacks, perks. Own missiles are told at their targets.</summary>
internal sealed class StrikeRows
{
    private const float W = HudZones.ColumnW, Row = HudZones.ShotRow, Mark = W - HudZones.SignX, End = W - HudZones.FigureX, Left = End + 14f, Stop = W - HudZones.TextX;
    private const float BurstS = 0.7f, FreshS = 1.5f;

    private readonly char[] words = new char[48];
    private GlassPen pen;
    private float y;
    private int left;

    /// <summary>Draws the block in at most this many rows and returns its height, 0 while nothing is on its way.</summary>
    public float Frame(bool want, float top, int rows, AvUnits units, float alpha)
    {
        StrikeScope s = default;
        bool live = want && ScopeBus.TryRead(out s) && Live(s) > 0 && GlassPen.Ready(ref pen, HudLayer.Data, "Strikes");
        if (pen != null && pen.Alive) pen.Show(live ? alpha : 0f);
        if (!live) return 0f;

        HudPlan plan = HudGlass.Plan;
        pen.Place(plan.Column.X, top, plan.ColumnK);
        pen.Begin();
        // A strike has a second line for its place, as long as there is room.
        int lines = Lines(s);
        bool full = lines <= rows;
        int room = left = Mathf.Min(rows, full ? lines : Live(s));
        y = -Row + 4f;
        int hidden = Strikes(s, units, full);

        float height = Row * room + 8f;
        if (hidden > 0)
        {
            pen.Text(ScopeStr.Cat("+", hidden), End, height + 8f, GlassType.Label, ScopeTone.Dim, HudAlign.Right);
            height += 20f;
        }
        pen.Rail(W, 0f, height, right: true);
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
            if (phase == StrikePhase.Impact) pen.Chip(OpsScopeWords.Phase(t, phase), End, mid, tone, -t.Eta < FreshS, HudAlign.Right, h: 22f);
            else pen.Text(ScopeStr.Cat("", Up(phase == StrikePhase.Effect ? t.Linger + t.Eta : t.Eta), "s"), End, mid, GlassType.Body, tone, HudAlign.Right);
            float x = Left + Name(OpsScopeWords.Name(t.Kind), Left, mid, Stop, tone) + 10f;
            if (!full && !string.IsNullOrEmpty(t.Target)) Name(t.Target, x, mid, Stop, ScopeTone.Dim);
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
                float x = Left;
                pen.Text(ScopeStr.Cat("", Up(d.SatLeft), "s"), End, mid, GlassType.Body, tone, HudAlign.Right);
                x += pen.Text(d.SatCamera ? MfdStrings.Scope.SatOptical : MfdStrings.Scope.SatRadar, x, mid, GlassType.Label, tone) + 12f;
                Name(d.SatCamera ? MfdStrings.Scope.R2Camera : MfdStrings.Scope.R1Recon, x, mid, Stop, ScopeTone.Dim, GlassType.Label);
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
                pen.Text(ScopeStr.Cat("", Up(on ? d.CyberLeft : d.CyberEta), "s"), End, mid, GlassType.Body, tone, HudAlign.Right);
                Name(string.IsNullOrEmpty(d.CyberName) ? MfdStrings.Glass.CyberAttack : d.CyberName, Left, mid, Stop, tone);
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
                float used = pen.Text(armed ? MfdStrings.Glass.On : OpsScopeWords.Perk(p), x + cell - 8f, mid, GlassType.Label, tone, HudAlign.Right);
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
        pen.Text(words.AsSpan(0, n), End, mid, GlassType.Label, tone, HudAlign.Right);
        if (!string.IsNullOrEmpty(target)) Name(target, x, mid, Stop, tone, GlassType.Label);
    }

    // ---- parts of a row ----

    private float Name(string text, float x, float mid, float right, ScopeTone tone, float size = GlassType.Body)
    {
        int cells = pen.Cells(right - x, size);
        if (cells < 3) return 0f;
        Span<char> label = stackalloc char[Mathf.Min(cells, 40)];
        return pen.Text(label.Slice(0, Label(text, label)), x, mid, size, tone);
    }

    private void Way(float line, float share, ScopeTone tone, bool solid)
    {
        const float width = Mark - 14f - Left;
        float done = width * Mathf.Clamp01(share);
        pen.Fill(Left, line - 1f, width, 2f, ScopeTone.Faint, 0.7f);
        if (solid) pen.Fill(Left, line - 1.5f, done, 3f, tone);
        else pen.Dashes(Left, line, Left + done, line, 8f, 5f, tone, 1f, GlassType.Bold);
    }

    // External names stay on one line, cut at the edge, even with a tab, a line break or a surrogate pair in them.
    internal static int Label(string value, Span<char> into)
    {
        if (into.IsEmpty) return 0;
        ReadOnlySpan<char> source = value.AsSpan().Trim();
        if (source.IsEmpty) { into[0] = '-'; return 1; }
        bool clip = source.Length > into.Length;
        // Two dots: the HUD font has no ellipsis.
        int n = clip ? Math.Max(0, into.Length - 2) : source.Length;
        if (clip && n > 0 && char.IsHighSurrogate(source[n - 1])) n--;
        for (int i = 0; i < n; i++) into[i] = char.IsWhiteSpace(source[i]) || char.IsControl(source[i]) ? ' ' : source[i];
        for (int dots = 0; clip && dots < 2 && n < into.Length; dots++) into[n++] = '.';
        return n;
    }

    private static int Up(float seconds) => (int)Math.Ceiling(Math.Max(0f, Math.Min(5999f, seconds)));

    public void Hide()
    {
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
