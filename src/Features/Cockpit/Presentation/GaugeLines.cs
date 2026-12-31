using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Under the pages of the right column: sign and reading of everything special that works now, at most four in two lines, with a thin line where it fills up.</summary>
internal sealed class GaugeLines
{
    private const float W = HudZones.ColumnW, Row = HudZones.GaugeH, Between = 22f, Needle = 9f, Sign = 26f, Pip = 15f;
    private const int MaxPips = 8;

    private readonly GaugeSpec[] own = new GaugeSpec[5], registered = new GaugeSpec[16], shown = new GaugeSpec[GaugeRow.Slots];
    private readonly float[] hitTicks = new float[ShotLedger.Capacity], at = new float[GaugeRow.Slots];
    private readonly int[] line = new int[GaugeRow.Slots];
    private GlassPen pen;
    private int count, hitsKey = -1, loadKey = int.MinValue;
    private float loadAt = float.NegativeInfinity;
    private string hitsText, loadText, loadLimit;

    /// <summary>What the lines show now, so a standing prompt does not repeat it.</summary>
    public ReadOnlySpan<GaugeSpec> Shown => shown.AsSpan(0, count);

    /// <summary>Draws the lines with their top at this height of the view and returns their height.</summary>
    public float Frame(bool want, float top, WingBlock wing, float g, float limit, float alpha, float now)
    {
        count = 0;
        if (want)
        {
            int mine = wing.Gauges(own), others = 0;
            if (Load(g, limit, now, mine)) mine++;
            if (ScopeBus.TryRead(out ShotScope shots) && Hits(shots, mine)) mine++;
            if (ScopeBus.TryRead(out StrikeScope s) && s.HasSof)
                own[mine++] = new GaugeSpec
                {
                    Id = "sof", Label = MfdStrings.Scope.Sof, Kind = GaugeKind.Ring, Tone = ScopeTone.Ink, Value = 1f - StrikeMath.SatFill(s.SofLeft, s.SofTotal),
                    Text = string.IsNullOrEmpty(s.SofMission) ? s.SofName : s.SofMission, Sub = OpsScopeWords.Clock(s.SofLeft),
                };
            for (int i = 0; i < ScopeBus.GaugeCount && others < registered.Length; i++)
                if (ScopeBus.TryReadGauge(i, out GaugeSpec spec)) registered[others++] = spec;
            count = GaugeRow.Merge(own, mine, registered, others, shown);
        }
        bool live = count > 0 && GlassPen.Ready(ref pen, HudLayer.Data, "Gauges");
        if (pen != null && pen.Alive) pen.Show(live ? alpha : 0f);
        if (!live) { count = 0; return 0f; }

        HudPlan plan = HudGlass.Plan;
        pen.Place(plan.Column.X, top, plan.ColumnK);
        pen.Begin();
        bool subs = Lay(true) <= HudZones.GaugeRows;
        int lines = Mathf.Min(subs ? Lay(true) : Lay(false), HudZones.GaugeRows);
        ScopeTone rail = ScopeTone.Ink;
        for (int i = 0; i < count; i++)
        {
            if (line[i] >= lines) continue;
            pen.Quiet = shown[i].Tone is ScopeTone.Amber or ScopeTone.Red ? 1f : Mathf.Min(0.8f, HudFocus.Quiet);
            Draw(shown[i], W - 12f - at[i] - Width(shown[i], subs), 2f + line[i] * Row, subs);
            if (shown[i].Tone is ScopeTone.Amber or ScopeTone.Red) rail = ScopeTone.Amber;
        }
        pen.Quiet = 1f;
        pen.Rail(W, 0f, lines * Row + 4f, rail, right: true);
        pen.End();
        // Lines fill in order, so what did not fit is the tail.
        while (count > 0 && line[count - 1] >= lines) count--;
        return lines * Row + 4f;
    }

    private int Lay(bool subs)
    {
        float x = 0f;
        int row = 0;
        for (int i = 0; i < count; i++)
        {
            float w = Width(shown[i], subs);
            if (x > 0f && x + w > W - 24f) { row++; x = 0f; }
            at[i] = x;
            line[i] = row;
            x += w + Between;
        }
        return row + 1;
    }

    private static string Reading(in GaugeSpec s) => string.IsNullOrEmpty(s.Text) ? s.Inner : s.Text;

    // A sign for every gauge the mod knows; one it does not know keeps its name.
    private static AvIcon IconOf(string id) => id switch
    {
        "ap" or "land" => AvIcon.Joystick,
        "lance" or "vanguard-power" => AvIcon.Bolt,
        "remora" => AvIcon.Drone,
        "drive" or "rh68-drive" => AvIcon.Gauge,
        "radio" => AvIcon.Music,
        "ace" => AvIcon.Star,
        "sky" => AvIcon.Fuel,
        "hits" => AvIcon.Crosshair,
        "sof" => AvIcon.UsersGroup,
        _ => AvIcon.None,
    };

    private static bool Pips(in GaugeSpec s) => s.Id == "hits" && s.TickCount < MaxPips;

    private float Width(in GaugeSpec s, bool sub)
    {
        float w = IconOf(s.Id) != AvIcon.None ? Sign : pen.Width((s.Label?.Length ?? 0) + 1, GlassType.Label);
        if (Pips(s)) return w + (s.TickCount + 1) * Pip;
        w += pen.Width(Reading(s)?.Length ?? 0, GlassType.Body);
        if (s.Kind == GaugeKind.Needle) w += 2f * Needle + 6f;
        return sub && !string.IsNullOrEmpty(s.Sub) ? w + pen.Width(s.Sub.Length + 1, GlassType.Label) : w;
    }

    private void Draw(in GaugeSpec s, float x, float y, bool sub)
    {
        float mid = y + 11f, x0 = x, room = W - 12f, gap = pen.Width(1, GlassType.Label);
        ScopeTone tone = s.Tone == ScopeTone.Amber || s.Tone == ScopeTone.Red ? s.Tone : ScopeTone.Ink;
        if (s.Kind == GaugeKind.Needle)
        {
            pen.Ring(x + Needle, mid, Needle, ScopeTone.Ink, 0.7f, GlassType.Thin);
            GlassPen.Polar(s.Angle, Needle, out float nx, out float ny);
            pen.Line(x + Needle, mid, x + Needle + nx, mid + ny, tone);
            x += 2f * Needle + 6f;
        }
        AvIcon icon = IconOf(s.Id);
        if (icon == AvIcon.None) x += pen.Text(s.Label, x, mid, GlassType.Label, ScopeTone.Dim) + gap;
        else
        {
            // The sign stands on the outer side, in the column of signs.
            pen.Icon(icon, x0 + Width(s, sub) - 10f, mid, 20f, tone == ScopeTone.Ink ? ScopeTone.Dim : tone);
            room -= Sign;
        }
        if (Pips(s))
        {
            // One mark per shot, full where it hit.
            int shots = s.TickCount + 1, hits = Mathf.RoundToInt(s.Value * shots);
            for (int i = 0; i < shots; i++) pen.Diamond(x + (i + 0.5f) * Pip, mid, 5f, i < hits ? ScopeTone.White : ScopeTone.Dim, 1f, GlassType.Thin, i < hits);
            return;
        }
        x += pen.Fit(Reading(s), x, mid, room - x, GlassType.Body, tone);
        if (sub && !string.IsNullOrEmpty(s.Sub)) x += gap + pen.Fit(s.Sub, x + gap, mid, room - x - gap, GlassType.Label, ScopeTone.Dim);
        if (s.Kind == GaugeKind.Needle || s.Kind == GaugeKind.Mode) return;

        float w = Width(s, sub), under = y + 23f;
        pen.Progress(x0, under, w, s.Value, tone);
        for (int i = 0; s.Ticks != null && i < s.TickCount && i < s.Ticks.Length; i++) pen.Fill(x0 + w * Scalar.Clamp01(s.Ticks[i]) - 1f, under - 1f, 2f, 5f, ScopeTone.Bg);
    }

    private bool Load(float g, float limit, float now, int slot)
    {
        if (!(limit > 1f) || !float.IsFinite(g) || !SystemsMath.GaugeLive(g, now, ref loadAt)) return false;
        int key = (int)Math.Round(g * 10f) * 1000 + (int)limit;
        if (key != loadKey)
        {
            loadKey = key;
            loadText = ScopeStr.Cat("", g, 1, null).ToString();
            loadLimit = "/ " + ScopeStr.Int((int)limit);
        }
        float share = Mathf.Max(0f, g) / limit;
        own[slot] = new GaugeSpec { Id = "g", Label = MfdStrings.Scope.G, Kind = GaugeKind.Arc, Value = share, Text = loadText, Sub = loadLimit, Tone = share >= FlightLoad.CautionShare ? ScopeTone.Amber : ScopeTone.Ink };
        return true;
    }

    private bool Hits(in ShotScope d, int slot)
    {
        int hits = 0, shots = 0;
        for (int i = 0; i < d.CellCount; i++)
        {
            if (d.Cells[i].State == ShotState.InFlight || d.Cells[i].State == ShotState.Empty) continue;
            shots++;
            if (d.Cells[i].State == ShotState.Hit) hits++;
        }
        if (shots == 0) return false;
        int key = hits * 100 + shots;
        if (key != hitsKey)
        {
            hitsKey = key;
            hitsText = ScopeStr.Cat("", hits, "/", shots, null).ToString();
            for (int t = 1; t < shots && t <= hitTicks.Length; t++) hitTicks[t - 1] = (float)t / shots;
        }
        own[slot] = new GaugeSpec { Id = "hits", Label = MfdStrings.Scope.Hits, Kind = GaugeKind.Bar, Value = (float)hits / shots, Text = hitsText, Tone = ScopeTone.Ink, Ticks = hitTicks, TickCount = Mathf.Min(shots - 1, hitTicks.Length), TickTone = ScopeTone.Bg };
        return true;
    }

    public void Hide()
    {
        count = 0;
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    public void Reset()
    {
        Hide();
        loadAt = float.NegativeInfinity;
    }
}
