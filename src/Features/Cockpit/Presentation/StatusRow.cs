using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Under the nose: a chip for everything that is not normal or switched on. On the right: gauges of special systems while they work.</summary>
internal sealed class StatusRow
{
    private const float Narrow = 104f, Wide = 200f, GlyphR = 11f;
    private const int Threats = HudLamps.Count;

    private struct Chip
    {
        public string Text;
        public LampState State;
        public bool Fresh;
    }

    // What a switch says while it is on, and for a moment after it went off, by lamp slot.
    private static readonly string[] On = Words(MfdStrings.Glass.LaserOn, MfdStrings.Glass.RadarOn, "NVG", MfdStrings.Glass.HoverOn, MfdStrings.Glass.AssistOff);
    private static readonly string[] Off = Words(MfdStrings.Glass.LaserOff, MfdStrings.Glass.RadarOff, MfdStrings.Glass.NvgOff, MfdStrings.Glass.HoverOff, MfdStrings.Glass.AssistOn);

    private readonly Lamp[] lamps = new Lamp[HudLamps.Count], damage = new Lamp[HudDamage.MaxLamps], threats = new Lamp[HudThreats.Count];
    private readonly Chip[] chips = new Chip[16];
    private readonly LampChange change = new LampChange();
    private readonly GaugeSpec[] own = new GaugeSpec[3], registered = new GaugeSpec[16], shown = new GaugeSpec[GaugeRow.Slots];
    private readonly float[] hitTicks = new float[ShotLedger.Capacity];
    private GlassPen row, side;
    private int count, gauges, hitsKey = -1, loadKey = int.MinValue;
    private float loadAt = float.NegativeInfinity;
    private string hitsText, loadText, loadLimit;

    /// <summary>What the gauges show now, so a standing prompt does not repeat it.</summary>
    public ReadOnlySpan<GaugeSpec> Gauges => shown.AsSpan(0, gauges);

    // ---- chips ----

    /// <summary>Outside is true in the pilot's own outside views, where the game's voice and dials for load and height are far away.</summary>
    public void Chips(bool want, BoardDeclutter level, in SystemStates systems, in ThreatPicture threat, int defenders, bool dialOpen, bool overG, bool low, float bootAge, float now)
    {
        count = 0;
        if (want)
        {
            HudLamps.Fill(systems, lamps);
            if (LampTest.Running(bootAge)) Test(bootAge);
            else
            {
                bool hurt = Fresh(HudLamps.Dmg, lamps[HudLamps.Dmg], now);
                int broken = HudDamage.Fill(systems.Damage, damage);
                for (int i = 0; i < broken; i++) Add(damage[i].Legend, damage[i].State, hurt);
                Lamp fuel = lamps[HudLamps.Fuel];
                bool spent = fuel.State >= LampState.Caution;
                if (spent) Add(fuel.Legend, fuel.State, Fresh(HudLamps.Fuel, fuel, now));
                if (overG) Add(MfdStrings.Glass.HighG, LampState.Caution, false);
                if (low) Add(MfdStrings.Glass.LowAltitude, LampState.Caution, false);
                if (!dialOpen)
                {
                    HudThreats.Fill(threat, threats);
                    for (int i = threats.Length - 1; i >= 0; i--)
                        if (threats[i].State != LampState.Dark) Add(ThreatWord(i, threat.Missiles), threats[i].State, Fresh(Threats + i, threats[i], now));
                    if (threat.Missiles == 0 && defenders > 0 && level != BoardDeclutter.Minimal)
                        Add(defenders == 1 ? MfdStrings.Glass.WingmanDefending : MfdStrings.Glass.WingmenDefending, LampState.Caution, false);
                }
                if (lamps[HudLamps.Ace].State != LampState.Dark) Add(MfdStrings.Glass.AceHunt, LampState.Caution, Fresh(HudLamps.Ace, lamps[HudLamps.Ace], now));
                // Gear stands on the game's own HUD.
                if (!spent) Switch(HudLamps.Fuel, now);
                Switch(HudLamps.Rdr, now);
                Switch(HudLamps.Nvg, now);
                Switch(HudLamps.Hovr, now);
                Switch(HudLamps.FaOff, now);
                if (level == BoardDeclutter.Minimal) Drop();
            }
        }
        bool show = count > 0 && GlassPen.Ready(ref row, HudLayer.Static, "Chips");
        if (row != null && row.Alive) row.Show(show ? 1f : 0f);
        if (show) PaintChips(now);
    }

    private bool Fresh(int slot, in Lamp lamp, float now) => change.Recent(slot, lamp.State, now);

    private void Add(string text, LampState state, bool fresh)
    {
        if (count < chips.Length) chips[count++] = new Chip { Text = text, State = state, Fresh = fresh };
    }

    private void Switch(int slot, float now)
    {
        Lamp lamp = lamps[slot];
        if (!lamp.Present) { change.Forget(slot); return; }
        bool fresh = Fresh(slot, lamp, now);
        if (lamp.State != LampState.Dark) Add(slot == HudLamps.Nvg ? lamp.Legend : On[slot], LampState.On, fresh);
        else if (fresh) Add(Off[slot], LampState.Dark, true);
    }

    private void Test(float age)
    {
        int index = 0;
        for (int i = 0; i < lamps.Length; i++)
            if (lamps[i].Present && i != HudLamps.Gear && LampTest.Lit(index++, age))
                Add(i == HudLamps.Dmg ? MfdStrings.Glass.Damage : i == HudLamps.Ace ? MfdStrings.Glass.AceHunt : On[i], LampState.On, true);
    }

    private void Drop()
    {
        int kept = 0;
        for (int i = 0; i < count; i++) if (chips[i].State >= LampState.Caution) chips[kept++] = chips[i];
        count = kept;
    }

    private static string ThreatWord(int lamp, int missiles) => lamp == 0 ? MfdStrings.Glass.Locked : lamp == 1 ? MfdStrings.Glass.RadarSpike : missiles > 1 ? MfdStrings.Glass.Missiles : MfdStrings.Glass.Missile;

    private static string[] Words(string laser, string radar, string goggles, string hover, string assist)
    {
        var words = new string[HudLamps.Count];
        words[HudLamps.Fuel] = laser;
        words[HudLamps.Rdr] = radar;
        words[HudLamps.Nvg] = goggles;
        words[HudLamps.Hovr] = hover;
        words[HudLamps.FaOff] = assist;
        return words;
    }

    private void PaintChips(float now)
    {
        row.Begin();
        ZoneRect zone = HudGlass.Zone(HudZone.Chips);
        const float pad = 9f, gap = 8f;
        float total = -gap;
        int fit = 0;
        for (; fit < count; fit++)
        {
            float w = row.Width(chips[fit].Text.Length, GlassType.Label) + 2f * pad;
            if (total + gap + w > zone.W) break;
            total += gap + w;
        }
        float x = zone.MidX - total * 0.5f, h = 26f * row.K, top = zone.MidY - h * 0.5f;
        for (int i = 0; i < fit; i++)
        {
            Chip chip = chips[i];
            float w = row.Width(chip.Text.Length, GlassType.Label) + 2f * pad;
            // Solid is worse than an outline, an outline worse than plain words; red belongs to the alert line.
            bool solid = chip.State == LampState.Warning, caution = solid || chip.State == LampState.Caution;
            ScopeTone edge = caution ? ScopeTone.Amber : chip.State == LampState.Dark ? ScopeTone.Dim : ScopeTone.Hi;
            // Only the frame flashes, and only while the news is fresh; the word stays readable.
            float lit = solid && chip.Fresh && !AvMotion.ReducedMotion && !HudFlash.On(now) ? HudFlash.OffAlpha : 1f;
            row.Fill(x, top, w, h, ScopeTone.Plate);
            if (solid) row.Fill(x, top, w, h, ScopeTone.Amber, Mathf.Max(0.75f, lit));
            if (caution || chip.Fresh) row.Box(x, top, w, h, edge, lit, GlassType.Line);
            row.Text(chip.Text, x + w * 0.5f, zone.MidY, GlassType.Label, solid ? ScopeTone.Bg : caution ? ScopeTone.Amber : chip.State == LampState.Dark ? ScopeTone.Dim : chip.Fresh ? ScopeTone.Hi : ScopeTone.Ink, GlassAlign.Center);
            x += w + gap;
        }
        row.End();
    }

    // ---- gauges ----

    public void Dials(bool want, float g, float limit, float now)
    {
        gauges = 0;
        if (want)
        {
            int mine = 0, others = 0;
            if (Load(g, limit, now)) mine++;
            if (ScopeBus.TryRead(out ShotScope shots) && Hits(shots, mine)) mine++;
            if (ScopeBus.TryRead(out StrikeScope s) && s.HasSof)
                own[mine++] = new GaugeSpec
                {
                    Id = "sof", Label = MfdStrings.Scope.Sof, Kind = GaugeKind.Ring, Tone = ScopeTone.Ink, Value = 1f - StrikeMath.SatFill(s.SofLeft, s.SofTotal),
                    Text = string.IsNullOrEmpty(s.SofMission) ? s.SofName : s.SofMission, Sub = OpsScopeWords.Clock(s.SofLeft),
                };
            for (int i = 0; i < ScopeBus.GaugeCount && others < registered.Length; i++)
                if (ScopeBus.TryReadGauge(i, out GaugeSpec spec)) registered[others++] = spec;
            gauges = GaugeRow.Merge(own, mine, registered, others, shown);
        }
        bool show = gauges > 0 && GlassPen.Ready(ref side, HudLayer.Data, "Gauges");
        if (side != null && side.Alive) side.Show(show ? 1f : 0f);
        if (!show) { gauges = 0; return; }

        side.Begin();
        ZoneRect zone = HudGlass.Zone(HudZone.Gauges);
        float narrow = Narrow * Mathf.Max(1f, side.K);
        gauges = Mathf.Min(gauges, (int)(zone.W / narrow));
        float cell = Mathf.Min(Wide * side.K, zone.W / Mathf.Max(1, gauges));
        for (int i = 0; i < gauges; i++) Dial(shown[i], zone.Right - (gauges - i) * cell, zone.Y, cell);
        side.End();
    }

    private bool Load(float g, float limit, float now)
    {
        if (!(limit > 1f) || !float.IsFinite(g) || !SystemsMath.GaugeLive(g, now, ref loadAt)) return false;
        int key = (int)Math.Round(g * 10f) * 1000 + (int)limit;
        if (key != loadKey)
        {
            loadKey = key;
            loadText = ScopeStr.Cat("", g, 1, MfdStrings.Scope.G).ToString();
            loadLimit = "/ " + ScopeStr.Int((int)limit);
        }
        float share = Mathf.Max(0f, g) / limit;
        own[0] = new GaugeSpec { Id = "g", Label = MfdStrings.Glass.Load, Kind = GaugeKind.Arc, Value = share, Text = loadText, Sub = loadLimit, Tone = share >= FlightLoad.CautionShare ? ScopeTone.Amber : ScopeTone.Ink };
        return true;
    }

    private bool Hits(in ShotScope d, int at)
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
            hitsText = ScopeStr.Cat("", hits, " / ", shots, null).ToString();
            for (int t = 1; t < shots && t <= hitTicks.Length; t++) hitTicks[t - 1] = (float)t / shots;
        }
        own[at] = new GaugeSpec { Id = "hits", Label = MfdStrings.Scope.Hits, Kind = GaugeKind.Bar, Value = (float)hits / shots, Text = hitsText, Tone = ScopeTone.Ink, Ticks = hitTicks, TickCount = Mathf.Min(shots - 1, hitTicks.Length), TickTone = ScopeTone.Bg };
        return true;
    }

    private void Dial(in GaugeSpec s, float x, float y, float cell)
    {
        ScopeTone tone = s.Tone == ScopeTone.Dim ? ScopeTone.Ink : s.Tone;
        float k = side.K, letter = side.Width(1, GlassType.Label), low = y + 42f * k, r = GlyphR * k;
        int cells = (int)((cell - 10f) / letter), name = s.Label?.Length ?? 0, more = s.Sub?.Length ?? 0;
        side.Fill(x, y, cell - 6f, 58f * k, ScopeTone.Plate, 0.55f);
        x += 4f;
        side.Text(Cut(s.Label, cells), x, y + 14f * k, GlassType.Label, ScopeTone.Dim);
        // The second reading stands behind the name while both fit.
        if (more > 0 && name + 1 + more <= cells) side.Text(s.Sub, x + (name + 1) * letter, y + 14f * k, GlassType.Label);
        Glyph(s, x + r, low, r, tone);
        side.Text(Cut(string.IsNullOrEmpty(s.Text) ? s.Inner : s.Text, (int)((cell - 2f * r - 18f) / letter)), x + 2f * r + 7f, low, GlassType.Label, tone == ScopeTone.Ink ? ScopeTone.Hi : tone);
    }

    private static ReadOnlySpan<char> Cut(string text, int cells) => text.AsSpan(0, Mathf.Min(text?.Length ?? 0, Mathf.Max(0, cells)));

    private void Glyph(in GaugeSpec s, float x, float y, float r, ScopeTone tone)
    {
        float v = Mathf.Clamp01(s.Value);
        switch (s.Kind)
        {
            case GaugeKind.Arc:
                side.Arc(x, y, r, -135f, 135f, ScopeTone.Faint);
                if (v > 0.005f) side.Arc(x, y, r, -135f, -135f + 270f * v, tone, 1f, GlassType.Bold);
                break;
            case GaugeKind.Ring:
                int parts = Mathf.Max(1, s.TickCount), lit = Mathf.RoundToInt(v * parts);
                if (parts == 1)
                {
                    side.Ring(x, y, r, ScopeTone.Faint);
                    if (v > 0.005f) side.Arc(x, y, r, 0f, 360f * v, tone, 1f, GlassType.Bold);
                }
                else
                    for (int i = 0; i < parts; i++)
                        side.Arc(x, y, r, i * 360f / parts + 9f, (i + 1) * 360f / parts - 9f, i < lit ? tone : ScopeTone.Faint, 1f, i < lit ? GlassType.Bold : GlassType.Line);
                break;
            case GaugeKind.Needle:
                side.Ring(x, y, r, ScopeTone.Faint);
                GlassPen.Polar(s.Angle, r, out float nx, out float ny);
                side.Line(x - nx * 0.2f, y - ny * 0.2f, x + nx, y + ny, tone, 1f, GlassType.Bold);
                break;
            case GaugeKind.Bars:
                for (int i = 0; i < 4; i++)
                {
                    float h = r * (0.5f + 0.5f * i), left = x - r + i * r * 0.55f;
                    side.Fill(left, y + r - h, r * 0.4f, h, i < Mathf.RoundToInt(v * 4f) ? tone : ScopeTone.Faint);
                }
                break;
            case GaugeKind.Bar:
                side.Fill(x - r, y - r * 0.3f, 2f * r, r * 0.6f, ScopeTone.Faint);
                side.Fill(x - r, y - r * 0.3f, 2f * r * v, r * 0.6f, tone);
                for (int i = 0; s.Ticks != null && i < s.TickCount && i < s.Ticks.Length; i++)
                    side.Fill(x - r + 2f * r * Mathf.Clamp01(s.Ticks[i]), y - r * 0.6f, 1.5f, r * 1.2f, s.TickTone);
                break;
            default:
                side.Line(x - r, y, x + r, y, ScopeTone.Faint);
                side.Arrow(x - r + 2f * r * (v * 3f % 1f), y, 90f, r * 0.55f, tone, 1f, GlassType.Thin, fill: true);
                break;
        }
    }

    public void Hide()
    {
        count = gauges = 0;
        if (row != null && row.Alive) row.Show(0f);
        if (side != null && side.Alive) side.Show(0f);
    }

    public void Reset()
    {
        Hide();
        change.Reset();
        loadAt = float.NegativeInfinity;
    }
}
