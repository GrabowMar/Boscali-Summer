using System;
using BoscaliSummer.Core.Ui;
using GlassAlign = BoscaliSummer.Core.Ui.GlassAlign;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The wing from above, nose up: who stands in his slot, who is on his way, who fights or is shot at. Beside it one entry per wingman
/// with his state, what he does, and his fuel and ammunition.
/// </summary>
internal sealed class WingBlock
{
    private const float W = HudZones.ColumnW, H = HudZones.WingH, Px = WingBoardMath.PlotX, Py = WingBoardMath.PlotY, R = WingBoardMath.PlotR;
    private const float EdgeX = WingBoardMath.RosterX, TextX = EdgeX + 11f, End = W - 12f, FirstRow = 30f, FewPitch = 62f, FullPitch = 42f;
    private const float SampleS = 0.18f, InSlotM = 40f, LowFuel = 0.25f;
    private const int Cap = 8, TrailLen = 6, Dots = 5;

    private readonly float[] trailX = new float[Cap * TrailLen], trailY = new float[Cap * TrailLen], slotX = new float[Cap], slotY = new float[Cap];
    private readonly int[] trailOwner = new int[Cap], parent = new int[Cap];
    private readonly string[] replyFor = new string[Cap], replyWord = new string[Cap];
    private readonly LabelPlacer placer = new LabelPlacer();
    private GlassPen pen;
    private BoardCalls calls;
    private AvUnits units;
    private float now, sampledAt = float.NegativeInfinity;
    private int count, fuelKey = int.MinValue;
    private string fuelText, fuelSub;

    /// <summary>True while a wingman fights or is hurt: the plot then wants more than the calm refresh.</summary>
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
        pen.Glass(0f, 0f, W, H, 14f);
        Header(d);
        Sample(d);
        Plot(d);
        int rows = Mathf.Min(count, WingBoardMath.MaxRows);
        float pitch = rows < WingBoardMath.MaxRows ? FewPitch : FullPitch;
        for (int i = 0; i < rows; i++) Row(d.Members[i], i, FirstRow + i * pitch, pitch);
        if (count > rows) pen.Text(ScopeStr.Cat("+", count - rows), 18f, H - 10f, GlassType.Label, ScopeTone.White);
        pen.End();
        return H;
    }

    /// <summary>The autopilot, and the lowest fuel among the wingmen who found no row.</summary>
    public int Gauges(GaugeSpec[] into)
    {
        if (!ScopeBus.TryRead(out WingBoardScope d) || d.Count <= 0 || d.Members == null) return 0;
        int n = 0, all = Mathf.Min(d.Count, Cap);
        if (d.HasAutopilot) into[n++] = new GaugeSpec { Id = "ap", Label = MfdStrings.Scope.Autopilot, Kind = GaugeKind.Mode, Text = d.ApText, Sub = d.ApSub, Value = d.ApProgress, Tone = ScopeTone.Ink };
        if (all <= WingBoardMath.MaxRows) return n;

        int low = WingBoardMath.MaxRows;
        for (int i = low + 1; i < all; i++) if (d.Members[i].Fuel < d.Members[low].Fuel) low = i;
        WingBoardMember m = d.Members[low];
        int percent = SystemsMath.Percent(m.Fuel), key = percent * 100 + m.Number * 3 + (m.Bingo ? 1 : m.Joker ? 2 : 0);
        if (key != fuelKey)
        {
            fuelKey = key;
            fuelText = ScopeStr.Pct(percent) + " #" + m.Number;
            fuelSub = m.Bingo ? MfdStrings.Scope.Bingo : m.Joker ? MfdStrings.Scope.Joker : null;
        }
        into[n++] = new GaugeSpec { Id = "wfuel", Label = MfdStrings.Scope.WingFuel, Kind = GaugeKind.Bar, Value = m.Fuel, Text = fuelText, Sub = fuelSub, Tone = m.Bingo || m.Fuel < LowFuel ? ScopeTone.Amber : ScopeTone.Ink };
        return n;
    }

    private void Header(in WingBoardScope d)
    {
        const float y = 17f;
        float x = 12f + pen.Text(MfdStrings.Scope.Wing, 12f, y, GlassType.Label, ScopeTone.Dim) + 9f;
        int who = -1, away = WingBoardMath.OutCount(d.Members, count);
        WingState state = WingState.Damaged;
        for (int i = 0; i < count && who < 0; i++) if (calls.WingHit(i)) who = i;
        for (int i = 0; i < count && who < 0; i++) if (d.Members[i].State == WingState.Defend) { who = i; state = WingState.Defend; }
        for (int i = 0; i < count && who < 0; i++) if (d.Members[i].State == WingState.Winch) { who = i; state = WingState.Winch; }
        if (who >= 0)
        {
            x += pen.Text(ScopeStr.Cat("#", d.Members[who].Number, " "), x, y, GlassType.Label, ScopeTone.Amber);
            x += pen.Text(WingBoardMath.Word(state), x, y, GlassType.Label, ScopeTone.Amber);
        }
        else if (d.Engaged) x += pen.Text(MfdStrings.Scope.Engage, x, y, GlassType.Label, ScopeTone.White);
        else if (away > 0) x += pen.Text(ScopeStr.Cat("", away, MfdStrings.Glass.Out), x, y, GlassType.Label, ScopeTone.White);
        else x += pen.Text(MfdStrings.Scope.InSlot, x, y, GlassType.Label);
        if (!string.IsNullOrEmpty(d.Shape)) pen.Fit(d.Shape, W - 18f, y, W - 32f - x, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
    }

    // ---- the plot ----

    private void Sample(in WingBoardScope d)
    {
        bool step = now - sampledAt >= SampleS || now < sampledAt;
        if (step) sampledAt = now;
        for (int i = 0; i < count; i++)
        {
            WingBoardMember m = d.Members[i];
            int o = i * TrailLen;
            bool same = trailOwner[i] == m.Number;
            trailOwner[i] = m.Number;
            for (int k = 0; k < TrailLen - 1 && (step || !same); k++)
            {
                trailX[o + k] = same ? trailX[o + k + 1] : m.X;
                trailY[o + k] = same ? trailY[o + k + 1] : m.Y;
            }
            trailX[o + TrailLen - 1] = m.X;
            trailY[o + TrailLen - 1] = m.Y;
        }
    }

    private void Plot(in WingBoardScope d)
    {
        placer.Reset();
        pen.Ring(Px, Py, R, ScopeTone.Ink, 0.7f, GlassType.Thin);
        pen.Ring(Px, Py, R * 0.5f, ScopeTone.Ink, 0.35f, GlassType.Thin);
        for (int deg = 0; deg < 360; deg += 30)
        {
            GlassPen.Polar(deg, 1f, out float ux, out float uy);
            float inner = R - (deg % 90 == 0 ? 7f : 4f);
            pen.Line(Px + ux * inner, Py + uy * inner, Px + ux * R, Py + uy * R, ScopeTone.Ink, 0.7f, GlassType.Thin);
        }
        pen.Text(ScopeStr.Cat("", (int)(Math.Round(AvUnitTable.Altitude(WingBoardMath.RimM, units) / 50f) * 50f), AvUnitTable.AltitudeUnit(units)), EdgeX - 8f, H - 10f, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);

        Slots(d);
        for (int i = 0; i < count; i++) Fights(d.Members[i]);
        HudGlyphs.Jet(pen, Px, Py, 9f, 0f, ScopeTone.White);
        for (int i = 0; i < count; i++) Aircraft(d.Members[i], i);
    }

    // The formation as it should stand, and how far each one is from his place in it.
    private void Slots(in WingBoardScope d)
    {
        int slots = 0;
        for (int i = 0; i < count; i++)
            if (d.Members[i].HasSlot) { slotX[slots] = d.Members[i].SlotX; slotY[slots++] = d.Members[i].SlotY; }
        if (slots == 0) return;
        WingBoardMath.Skeleton(slotX, slotY, slots, parent);
        for (int i = 0; i < slots; i++)
        {
            float x0 = Px, y0 = Py;
            WingBoardMath.At(slotX[i], slotY[i], out float x1, out float y1);
            if (parent[i] >= 0) WingBoardMath.At(slotX[parent[i]], slotY[parent[i]], out x0, out y0);
            pen.Line(x0, y0, x1, y1, ScopeTone.Faint, 1f, GlassType.Thin);
        }
        for (int i = 0; i < count; i++)
        {
            WingBoardMember m = d.Members[i];
            if (!m.HasSlot) continue;
            bool there = m.SlotErrM < InSlotM;
            WingBoardMath.At(m.SlotX, m.SlotY, out float x, out float y);
            pen.Diamond(x, y, 6f, ScopeTone.Ink, there ? 0.6f : 0.9f, GlassType.Thin, there);
            WingBoardMath.Place(m.X, m.Y, out float ax, out float ay, out bool rim);
            // Off the plot no line leads to his place, so it carries his number.
            if (rim && !there) Label(ScopeStr.Int(m.Number), x, y + 15f, GlassAlign.Center, ScopeTone.Dim);
            if (rim || m.SlotErrM < WingBoardMath.TetherM) continue;
            bool busy = m.State != WingState.Join && m.State != WingState.Form, far = !busy && m.SlotErrM >= WingBoardMath.TetherFarM;
            pen.Dashes(ax, ay, x, y, 3f, 3f, far ? ScopeTone.Amber : ScopeTone.Ink, busy ? 0.5f : 0.9f, GlassType.Thin);
        }
    }

    private void Fights(in WingBoardMember m)
    {
        WingBoardMath.Place(m.X, m.Y, out float ax, out float ay, out _);
        if (m.State == WingState.Engage && m.HasTarget)
        {
            GlassPen.Polar(m.TargetBearingDeg, R, out float tx, out float ty);
            pen.Dashes(ax, ay, Px + tx, Py + ty, 6f, 4f, ScopeTone.White, 0.9f, GlassType.Thin);
            pen.Diamond(Px + tx, Py + ty, 6f, ScopeTone.Foe, 1f, GlassType.Line);
            Moving = true;
        }
        if (!m.HasThreat) return;
        WingBoardMath.Place(m.ThreatX, m.ThreatY, out float bx, out float by, out bool rim);
        pen.Dashes(bx, by, ax, ay, 4f, 3f, ScopeTone.Red);
        float course = rim ? WingBoardMath.BearingDeg(m.ThreatX, m.ThreatY) + 180f : Mathf.Atan2(ax - bx, by - ay) * Mathf.Rad2Deg;
        pen.Arrow(bx, by, course, 8f, ScopeTone.Red, 1f, GlassType.Thin, fill: true);
        Moving = true;
    }

    private void Aircraft(in WingBoardMember m, int i)
    {
        WingBoardMath.Place(m.X, m.Y, out float x, out float y, out bool rim);
        WingState state = Shown(i, m);
        ScopeTone tone = PlotTone(m, state);
        bool solid = !WingBoardMath.Hollow(state);
        if (rim)
        {
            // Beyond the ring: which way he is, and how far unless his entry says it already.
            pen.Arrow(x, y, WingBoardMath.BearingDeg(m.X, m.Y), 7f, tone, 1f, GlassType.Line, solid);
            Span<char> word = stackalloc char[16];
            int n = 0;
            ReadOnlySpan<char> number = ScopeStr.Int(m.Number);
            number.CopyTo(word);
            n = number.Length;
            if (state != WingState.Join && state != WingState.Form)
            {
                word[n++] = ' ';
                ReadOnlySpan<char> far = ScopeStr.Distance(null, Mathf.Sqrt(m.X * m.X + m.Y * m.Y), units, 10);
                far.CopyTo(word.Slice(n));
                n += far.Length;
            }
            float half = pen.Width(n, GlassType.Label) * 0.5f;
            Label(word.Slice(0, n), Mathf.Clamp(x, Px - R + half, Px + R - half), y + (y < Py ? 16f : -16f), GlassAlign.Center, tone);
            return;
        }
        int o = i * TrailLen;
        for (int k = 0; k < TrailLen - 1; k++)
        {
            WingBoardMath.At(trailX[o + k], trailY[o + k], out float x0, out float y0);
            WingBoardMath.At(trailX[o + k + 1], trailY[o + k + 1], out float x1, out float y1);
            pen.Line(x0, y0, x1, y1, tone, 0.7f * (k + 1f) / TrailLen, GlassType.Thin);
        }
        pen.Arrow(x, y, m.HeadingDeg, 9f, tone, 1f, GlassType.Line, solid);
        if (state == WingState.Damaged)
        {
            float drift = AvMotion.ReducedMotion ? 0.3f : now * 1.4f;
            for (int k = 0; k < Dots; k++)
            {
                float u = (drift + (float)k / Dots) % 1f;
                GlassPen.Polar(m.HeadingDeg + 180f, 9f + u * 20f, out float sx, out float sy);
                pen.Fill(x + sx - 1f, y + sy - 1f, 2.5f, 2.5f, ScopeTone.Amber, 1f - u);
            }
            Moving = true;
        }
        if (m.State == WingState.Defend) pen.Ring(x, y, 13f, ScopeTone.Amber, 0.9f, GlassType.Thin);
        Label(ScopeStr.Int(m.Number), x + (x > Px ? 11f : -11f), y - 9f, x > Px ? GlassAlign.Left : GlassAlign.Right, tone);
    }

    private void Label(ReadOnlySpan<char> text, float x, float y, GlassAlign align, ScopeTone tone)
    {
        float w = pen.Width(text.Length, GlassType.Label), left = align == GlassAlign.Right ? x - w : align == GlassAlign.Center ? x - w * 0.5f : x;
        pen.Text(text, x, placer.Place(left, left + w, y), GlassType.Label, tone == ScopeTone.Friend ? ScopeTone.White : tone, align);
    }

    private WingState Shown(int i, in WingBoardMember m) => m.State != WingState.Defend && calls.WingHit(i) ? WingState.Damaged : m.State;

    private static ScopeTone PlotTone(in WingBoardMember m, WingState state)
    {
        ScopeTone tone = WingBoardMath.ToneOf(state);
        return tone != ScopeTone.Ink ? tone : m.Damaged ? ScopeTone.Amber : ScopeTone.Friend;
    }

    // ---- one entry per wingman ----

    private void Row(in WingBoardMember m, int i, float y, float pitch)
    {
        bool roomy = pitch >= FewPitch, low = m.Fuel < LowFuel || m.Bingo || m.Joker;
        WingState state = Shown(i, m);
        ScopeTone tone = WingBoardMath.ToneOf(state);
        bool caution = tone == ScopeTone.Amber;
        float name = y + (roomy ? 11f : 9f), task = name + (roomy ? 21f : 18f), bars = name + (roomy ? 41f : 28f), chip = roomy ? 22f : 18f;
        pen.Fill(EdgeX, y, 3f, pitch - 6f, caution ? ScopeTone.Amber : ScopeTone.Friend);

        string word = WingBoardMath.Word(state);
        float used = caution ? pen.Chip(word, End, name, ScopeTone.Amber, true, GlassAlign.Right, h: chip)
            : state == WingState.Join || state == WingState.Engage ? pen.Chip(word, End, name, state == WingState.Engage ? ScopeTone.White : ScopeTone.Ink, false, GlassAlign.Right, h: chip)
            : pen.Text(word, End, name, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
        pen.Fit(m.Name ?? MfdStrings.Scope.Wingman, TextX, name, End - used - 6f - TextX, GlassType.Body, ScopeTone.White);

        // What is wrong with him stands beside the bars, or with less room in the line of his task.
        float right = End;
        bool spare = roomy;
        if (low) Note(m.Bingo ? MfdStrings.Scope.Bingo : m.Joker ? MfdStrings.Scope.Joker : ScopeStr.Cat(MfdStrings.Glass.Low, SystemsMath.Percent(m.Fuel), "%"), ref spare, ref right, task, bars);
        if (m.Damaged && state != WingState.Damaged) Note(m.HasHull ? ScopeStr.Cat(MfdStrings.Glass.Hull, SystemsMath.Percent(m.Hull), "%") : MfdStrings.Glass.Hit, ref spare, ref right, task, bars);
        Task(m, state, i, task, right);

        float fuelX = TextX, fuelW = 116f, ammoX = TextX + 124f, ammoW = End - TextX - 124f;
        if (roomy)
        {
            pen.Text(MfdStrings.Glass.FuelLetter, TextX, bars, GlassType.Label, low ? ScopeTone.Amber : ScopeTone.Dim);
            pen.Text(MfdStrings.Glass.AmmoLetter, TextX + 62f, bars, GlassType.Label, m.Ammo <= 0f ? ScopeTone.Amber : ScopeTone.Dim);
            fuelX = TextX + 13f; fuelW = 42f; ammoX = TextX + 75f; ammoW = 26f;
        }
        pen.Progress(fuelX, bars - 2f, fuelW, m.Fuel, low ? ScopeTone.Amber : ScopeTone.Ink, 4f);
        pen.Fill(fuelX + fuelW * LowFuel, bars - 4f, GlassType.Thin, 8f, low ? ScopeTone.Amber : ScopeTone.Ink, 0.8f);
        pen.Progress(ammoX, bars - 2f, ammoW, m.Ammo, ScopeTone.Ink, 4f);
    }

    private void Note(ReadOnlySpan<char> text, ref bool spare, ref float right, float task, float bars)
    {
        if (spare) pen.Text(text, End, bars, GlassType.Label, ScopeTone.Amber, GlassAlign.Right);
        else right -= pen.Text(text, right, task, GlassType.Label, ScopeTone.Amber, GlassAlign.Right) + 8f;
        spare = false;
    }

    private void Task(in WingBoardMember m, WingState state, int i, float y, float right)
    {
        float room = right - TextX;
        switch (state)
        {
            case WingState.Form:
                pen.Fit(ScopeStr.Cat(MfdStrings.Glass.Slot, m.Number, ", ", Round5(m.SlotErrM), units == AvUnits.Imperial ? MfdStrings.Glass.FeetOff : MfdStrings.Glass.MetresOff), TextX, y, room, GlassType.Label, ScopeTone.Dim);
                break;
            case WingState.Join:
                float w = pen.Text(ScopeStr.Cat("", Round5(m.SlotErrM), AvUnitTable.AltitudeUnit(units)), TextX, y, GlassType.Label);
                if (pen.Cells(room - w, GlassType.Label) >= MfdStrings.Glass.ToSlot.Length) pen.Text(MfdStrings.Glass.ToSlot, TextX + w, y, GlassType.Label);
                break;
            case WingState.Engage:
                if (!m.HasTarget) { pen.Fit(MfdStrings.Glass.Engaged, TextX, y, room, GlassType.Label, ScopeTone.White); break; }
                pen.Diamond(TextX + 5f, y, 5f, ScopeTone.Foe, 1f, GlassType.Thin, fill: true);
                Place(m.TargetName, m.TargetRangeM, TextX + 15f, y, right, ScopeTone.White);
                break;
            case WingState.Winch: pen.Fit(MfdStrings.Glass.NoAmmunition, TextX, y, room, GlassType.Label); break;
            case WingState.Rtb:
            case WingState.Refit:
                if (m.HasField) Place(m.Field, m.FieldM, TextX, y, right, ScopeTone.Ink);
                else pen.Fit(state == WingState.Rtb ? MfdStrings.Glass.Returning : MfdStrings.Glass.Refitting, TextX, y, room, GlassType.Label, ScopeTone.Dim);
                break;
            case WingState.Damaged:
                pen.Fit(m.HasHull ? ScopeStr.Cat(MfdStrings.Glass.Hull, SystemsMath.Percent(m.Hull), "%") : MfdStrings.Glass.Hit, TextX, y, room, GlassType.Label, ScopeTone.Amber);
                break;
            case WingState.Defend:
                if (!m.HasThreat) { pen.Fit(MfdStrings.Glass.Defending, TextX, y, room, GlassType.Label, ScopeTone.White); break; }
                if (!ReferenceEquals(replyFor[i], m.ThreatReply) || replyWord[i] == null) { replyFor[i] = m.ThreatReply; replyWord[i] = ", " + (m.ThreatReply ?? MfdStrings.Scope.Evade).ToLowerInvariant(); }
                float x = TextX + pen.Text(m.ThreatSeeker ?? MfdStrings.Scope.Msl, TextX, y, GlassType.Label, ScopeTone.White);
                if (float.IsFinite(m.ThreatTtiS)) x += pen.Text(ScopeStr.Cat(" ", Mathf.CeilToInt(Mathf.Clamp(m.ThreatTtiS, 0f, 99f)), "s"), x, y, GlassType.Label, ScopeTone.White);
                pen.Fit(replyWord[i], x, y, right - x, GlassType.Label, ScopeTone.White);
                break;
            case WingState.Ground: pen.Fit(MfdStrings.Glass.OnGround, TextX, y, room, GlassType.Label, ScopeTone.Dim); break;
            default: pen.Fit(MfdStrings.Glass.Landing, TextX, y, room, GlassType.Label, ScopeTone.Dim); break;
        }
    }

    private void Place(string name, float metres, float x, float y, float right, ScopeTone tone)
    {
        float w = pen.Text(ScopeStr.Distance(null, metres, units, 10), right, y, GlassType.Label, tone, GlassAlign.Right);
        pen.Fit(name ?? "", x, y, right - w - 8f - x, GlassType.Label, tone);
    }

    private int Round5(float metres) => (int)(Math.Round(AvUnitTable.Altitude(metres, units) / 5f) * 5f);

    public void Hide()
    {
        Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
