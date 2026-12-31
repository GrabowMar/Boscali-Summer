using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// One round instrument for each wingman, side by side at the edge. His aircraft in the middle is turned as he flies; fuel is the arc on the left and
/// ammunition the one on the right, as in the game's own gauges. Round it, a pointer shows where he is, an arrow the missile that comes at him and a
/// diamond his target or his place in the formation. Below it his number and the one figure that belongs to what he does. Words come only about trouble.
/// </summary>
internal sealed class WingBlock
{
    private const float W = HudZones.ColumnW, H = HudZones.WingH, CellW = 88f, R = 31f, SmallR = 20f, SmallH = 62f;
    private const int Row = 4, Cells = 5, Cap = 8, Dots = 4;
    // Both arcs leave a gap above and below, so that the instrument is no second radar scope.
    private const float ArcLow = 142f, ArcHigh = 30f;
    private const float InSlotM = 40f, LowFuel = 0.25f;

    private GlassPen pen;
    private BoardCalls calls;
    private AvUnits units;
    private float now;
    private int count;
    private float grow = 1f;

    /// <summary>True while a wingman fights or is hurt: the block then wants more than the calm refresh.</summary>
    public bool Moving { get; private set; }

    /// <summary>Draws the block with its top at this height of the view and returns its height, 0 without a wing.</summary>
    public float Frame(bool want, float top, AvUnits unit, BoardCalls hits, float alpha, float time)
    {
        WingBoardScope d = default;
        bool live = want && ScopeBus.TryRead(out d) && d.Count > 0 && GlassPen.Ready(ref pen, HudLayer.Data, "Wing");
        if (pen != null && pen.Alive) pen.Show(live ? alpha : 0f);
        Moving = false;
        if (!live) return 0f;

        now = time;
        units = unit;
        calls = hits;
        count = Mathf.Min(d.Count, Cap);
        HudPlan plan = HudGlass.Plan;
        pen.Place(plan.Column.X, top, plan.ColumnK);
        pen.Begin();
        bool small = count > Row;
        int across = Mathf.Min(count, Row);
        // Up to three have room to be larger.
        grow = count < Row ? 1.3f : 1f;
        for (int i = 0; i < count; i++)
        {
            WingBoardMember m = d.Members[i];
            // A wing that is well needs no attention.
            pen.Quiet = Bad(m, Shown(i, m)) ? 1f : Mathf.Min(0.85f, HudFocus.Quiet);
            Wingman(m, Shown(i, m), W - 4f - (across - i % Row) * CellW * grow, small ? i / Row * SmallH : 0f, small);
        }
        bool trouble = Say(d);
        pen.Quiet = 1f;
        pen.Rail(W, 0f, H, trouble ? ScopeTone.Amber : ScopeTone.Ink, right: true);
        pen.End();
        return H;
    }

    /// <summary>The autopilot.</summary>
    public int Gauges(GaugeSpec[] into)
    {
        if (!ScopeBus.TryRead(out WingBoardScope d) || d.Count <= 0 || d.Members == null) return 0;
        int n = 0;
        if (d.HasAutopilot) into[n++] = new GaugeSpec { Id = "ap", Label = MfdStrings.Scope.Autopilot, Kind = GaugeKind.Mode, Text = d.ApText, Sub = Told(d.ApSub) ? null : d.ApSub, Value = d.ApProgress, Tone = ScopeTone.Ink };
        return n;
    }

    // The landing card names the runway already.
    private static bool Told(string sub) => !string.IsNullOrEmpty(sub) && ScopeBus.TryRead(out ApproachScope a) && !string.IsNullOrEmpty(a.Runway) && sub.Contains(a.Runway);

    // ---- one wingman ----

    private void Wingman(in WingBoardMember m, WingState state, float left, float top, bool small)
    {
        float r = small ? SmallR : R * grow, x = left + (small ? 26f : CellW * grow * 0.5f), y = top + (small ? 30f : 42f * grow);
        bool dry = m.Ammo <= 0f, bad = Bad(m, state), busy = state != WingState.Join && state != WingState.Form;
        ScopeTone tone = bad ? ScopeTone.Amber : ScopeTone.White, body = PlotTone(m, state);
        if (bad) pen.Fill(left + 2f, top, CellW * grow - 4f, small ? SmallH - 2f : 112f * grow, ScopeTone.Amber, 0.1f);

        // Fuel runs down its arc; ammunition goes out cell by cell from above.
        // A dial that is well stays thin and quiet; one in trouble turns amber as a whole.
        ScopeTone gauge = bad ? ScopeTone.Amber : ScopeTone.Ink;
        float wide = (bad ? 4f : 2f) * (small ? 0.8f : grow), lit = bad ? 1f : 0.7f;
        pen.Arc(x, y, r, 360f - ArcLow, 360f - ArcHigh, ScopeTone.Faint, 0.8f, wide);
        pen.Arc(x, y, r, 360f - ArcLow, 360f - ArcLow + (ArcLow - ArcHigh) * Mathf.Clamp01(m.Fuel), gauge, lit, wide);
        int full = dry ? 0 : Mathf.Max(1, Mathf.CeilToInt(Mathf.Clamp01(m.Ammo) * Cells - 0.01f));
        const float step = (ArcLow - ArcHigh) / Cells;
        for (int k = 0; k < Cells; k++)
            pen.Arc(x, y, r, ArcLow - k * step - 2f, ArcLow - (k + 1) * step + 2f, k < full ? gauge : dry ? ScopeTone.Amber : ScopeTone.Faint, lit, wide);

        HudGlyphs.Jet(pen, x, y, small ? 9f : 13f * grow, m.HeadingDeg, body, 1f, GlassType.Line);
        if (state == WingState.Damaged) Smoke(x, y, m.HeadingDeg);

        // Where he is, seen from the pilot.
        Out(x, y, r + (small ? 8f : 9f), WingBoardMath.BearingDeg(m.X, m.Y), small ? 5f : 6f, body == ScopeTone.Friend ? ScopeTone.White : body);
        if (state == WingState.Engage && m.HasTarget)
        {
            GlassPen.Polar(m.TargetBearingDeg, m.TargetRangeM, out float tx, out float ty);
            Aim(x, y, r, WingBoardMath.BearingDeg(tx, -ty), ScopeTone.Foe, false);
            Moving = true;
        }
        else if (m.HasSlot && !busy && m.SlotErrM > InSlotM) Aim(x, y, r, WingBoardMath.BearingDeg(m.SlotX - m.X, m.SlotY - m.Y), m.SlotErrM >= WingBoardMath.TetherFarM ? ScopeTone.Amber : ScopeTone.Ink, true);
        if (m.HasThreat)
        {
            float from = WingBoardMath.BearingDeg(m.ThreatX - m.X, m.ThreatY - m.Y);
            GlassPen.Polar(from, r + 5f, out float dx, out float dy);
            pen.Arrow(x + dx, y + dy, from + 180f, small ? 9f : 11f, ScopeTone.Red, 1f, 0f, fill: true);
            Moving = true;
        }

        if (small)
        {
            pen.Text(ScopeStr.Int(m.Number), left + CellW - 20f, y - 10f, GlassType.Value, tone, HudAlign.Center);
            Sign(state, left + CellW - 20f, y + 15f, tone);
            return;
        }
        Sign(state, left + CellW * grow - 11f, 10f, tone);
        ReadOnlySpan<char> figure = Figure(m, state);
        float line = 99f * grow, all = pen.Width(1, GlassType.Value) + (figure.IsEmpty ? 0f : 5f + pen.Width(figure.Length, GlassType.Label)), at = Mathf.Min(x - all * 0.5f, W - 6f - all);
        at += pen.Text(ScopeStr.Int(m.Number), at, line, GlassType.Value, tone) + 5f;
        pen.Text(Figure(m, state), at, line + 2f, GlassType.Label, bad ? ScopeTone.Amber : state is WingState.Engage ? ScopeTone.White : ScopeTone.Ink);
    }

    private ReadOnlySpan<char> Figure(in WingBoardMember m, WingState state) => state switch
    {
        WingState.Join => ScopeStr.Cat("", Round5(m.SlotErrM), AvUnitTable.AltitudeUnit(units)),
        WingState.Form => ScopeStr.Distance(null, Mathf.Sqrt(m.X * m.X + m.Y * m.Y), units, 6),
        WingState.Engage when m.HasTarget => ScopeStr.Distance(null, m.TargetRangeM, units, 6),
        WingState.Defend when m.HasThreat && float.IsFinite(m.ThreatTtiS) => ScopeStr.Cat("", Mathf.CeilToInt(Mathf.Clamp(m.ThreatTtiS, 0f, 99f)), "s"),
        WingState.Rtb or WingState.Refit when m.HasField => ScopeStr.Distance(null, m.FieldM, units, 6),
        WingState.Damaged when m.HasHull => ScopeStr.Pct(SystemsMath.Percent(m.Hull)),
        _ => default,
    };

    // What he does, wherever his place beside the pilot does not say it.
    private void Sign(WingState state, float x, float y, ScopeTone tone)
    {
        AvIcon icon = WingSigns.Of(state);
        if (icon != AvIcon.None) pen.Icon(icon, x, y, tone == ScopeTone.Amber ? 28f : 20f, tone == ScopeTone.White && state != WingState.Engage ? ScopeTone.Ink : tone);
    }

    private void Out(float x, float y, float r, float deg, float size, ScopeTone tone)
    {
        GlassPen.Polar(deg, r, out float dx, out float dy);
        pen.Arrow(x + dx, y + dy, deg, size, tone, 1f, 0f, fill: true);
    }

    private void Aim(float x, float y, float r, float deg, ScopeTone tone, bool place)
    {
        GlassPen.Polar(deg, 1f, out float ux, out float uy);
        float far = r * 0.7f;
        if (!place) pen.Line(x + ux * 14f * grow, y + uy * 14f * grow, x + ux * (far - 4f), y + uy * (far - 4f), tone, 1f, GlassType.Thin);
        pen.Diamond(x + ux * far, y + uy * far, 5f, tone, 1f, GlassType.Thin, fill: !place);
    }

    private void Smoke(float x, float y, float heading)
    {
        // While a missile is in the air only the missile moves.
        float drift = AvMotion.ReducedMotion || HudFocus.Quiet < 1f ? 0.3f : now * 1.4f;
        for (int k = 0; k < Dots; k++)
        {
            float u = (drift + (float)k / Dots) % 1f;
            GlassPen.Polar(heading + 180f, 11f + u * 14f, out float sx, out float sy);
            pen.Fill(x + sx - 1.5f, y + sy - 1.5f, 3f, 3f, ScopeTone.Amber, 1f - u);
        }
        Moving = true;
    }

    private WingState Shown(int i, in WingBoardMember m) => m.State != WingState.Defend && calls.WingHit(i) ? WingState.Damaged : m.State;

    private static ScopeTone PlotTone(in WingBoardMember m, WingState state)
    {
        ScopeTone tone = WingBoardMath.ToneOf(state);
        return tone != ScopeTone.Ink ? tone : m.Damaged ? ScopeTone.Amber : ScopeTone.Friend;
    }

    private static bool Bad(in WingBoardMember m, WingState state) => WingBoardMath.ToneOf(state) == ScopeTone.Amber || LowOn(m) || m.Damaged;

    private static bool LowOn(in WingBoardMember m) => m.Fuel < LowFuel || m.Bingo || m.Joker;

    // The one line of words: about whoever needs the pilot most. A wing that is well says nothing.
    private bool Say(in WingBoardScope d)
    {
        int who = -1, best = 0;
        for (int i = 0; i < count; i++)
        {
            WingState s = Shown(i, d.Members[i]);
            int need = s == WingState.Defend ? 6 : s == WingState.Damaged ? 5 : d.Members[i].Damaged ? 4 : d.Members[i].Bingo ? 3 : s == WingState.Winch ? 2 : LowOn(d.Members[i]) ? 2 : s == WingState.Engage && d.Members[i].HasTarget ? 1 : 0;
            if (need > best) { best = need; who = i; }
        }
        if (who < 0) return false;
        WingBoardMember m = d.Members[who];
        float y = H - 11f;
        ScopeTone tone = best > 1 ? ScopeTone.Amber : ScopeTone.White;
        if (best > 1) pen.Quiet = 1f;
        string word = best switch
        {
            6 => m.ThreatReply ?? MfdStrings.Scope.Evade,
            5 or 4 => WingBoardMath.Word(WingState.Damaged),
            3 => MfdStrings.Scope.Bingo,
            2 => Shown(who, m) == WingState.Winch ? MfdStrings.Glass.NoAmmunition : m.Joker ? MfdStrings.Scope.Joker : MfdStrings.Scope.Bingo,
            _ => m.TargetName,
        };
        pen.Icon(best > 1 ? AvIcon.AlertTriangle : AvIcon.Crosshair, W - HudZones.SignX, y, 20f, tone);
        float x = W - HudZones.TextX;
        x -= pen.Fit(word ?? "", x, y, best > 1 ? 180f : x - 40f, GlassType.Label, tone, HudAlign.Right) + 10f;
        if (best == 6 && m.ThreatSeeker != null) x -= pen.Text(m.ThreatSeeker, x, y, GlassType.Label, tone, HudAlign.Right) + 10f;
        if (best > 1 && m.Name != null && pen.Width(m.Name.Length + 3, GlassType.Label) <= x) x -= pen.Text(m.Name, x, y, GlassType.Label, tone, HudAlign.Right) + 6f;
        pen.Text(ScopeStr.Cat("#", m.Number), x, y, GlassType.Label, tone, HudAlign.Right);
        return best > 1;
    }

    private int Round5(float metres) => (int)(Math.Round(AvUnitTable.Altitude(metres, units) / 5f) * 5f);

    public void Hide()
    {
        Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}

/// <summary>The sign for what a wingman does, the same beside his instrument and at his aircraft.</summary>
internal static class WingSigns
{
    public static AvIcon Of(WingState state) => state switch
    {
        WingState.Join => AvIcon.Formation,
        WingState.Engage => AvIcon.Crosshair,
        WingState.Defend => AvIcon.Shield,
        WingState.Winch => AvIcon.X,
        WingState.Rtb => AvIcon.ArrowBackUp,
        WingState.Refit => AvIcon.Wrench,
        WingState.Damaged => AvIcon.Flame,
        WingState.Ground or WingState.Land => AvIcon.Runway,
        _ => AvIcon.None,
    };
}
