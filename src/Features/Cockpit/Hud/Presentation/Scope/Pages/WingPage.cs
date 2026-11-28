using System;
using UnityEngine;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation.Scope.Pages
{
    internal sealed class WingPage : ScopePageBase
    {
        private const float HoldSeconds = 8f;
        private const float InSlotFilledM = 40f;
        private const int Cap = 8, TrailLen = 6, LabelCap = 24, LabelChars = 28;

        private WingBoardScope d;
        private bool live, primed;
        private AvUnits units;
        private float now, lastSample = -1000f, flashUntil, flashFor = -1f;
        private readonly int[] seen = new int[Cap];
        private readonly WingState[] prev = new WingState[Cap];
        private readonly bool[] wasDamaged = new bool[Cap];
        private readonly float[] damagedUntil = new float[Cap];
        private int defenders;
        private static readonly string[] MslWords = { "MSL", "MSL 1", "MSL 2", "MSL 3", "MSL 4", "MSL 5", "MSL 6", "MSL 7", "MSL 8" };
        private readonly float[] trailX = new float[Cap * TrailLen], trailY = new float[Cap * TrailLen], trailXY = new float[TrailLen * 2];
        private readonly string[] seekerPre = new string[Cap], replyPost = new string[Cap], seekerFor = new string[Cap], replyFor = new string[Cap];
        private readonly float[] slotX = new float[Cap], slotY = new float[Cap];
        private readonly int[] parent = new int[Cap];
        private readonly LabelPlacer placer = new LabelPlacer();
        private float lastAckId = float.NaN;
        private bool engagedBefore;

        private readonly char[] labelText = new char[LabelCap * LabelChars];
        private readonly int[] labelLen = new int[LabelCap];
        private readonly float[] labelX = new float[LabelCap], labelY = new float[LabelCap];
        private readonly ScopeTone[] labelTone = new ScopeTone[LabelCap];
        private readonly bool[] labelBold = new bool[LabelCap];
        private readonly ScopeAlign[] labelAlign = new ScopeAlign[LabelCap];
        private int labels;

        private string headlineText = "IN SLOT";
        private int headlineKey = -1;
        private ScopeTone headlineTone = Dim;
        private bool headlineFlash;
        private int fuelKey = int.MinValue;
        private string fuelText = "", fuelSub = "";

        public override ScopePage Id => ScopePage.Wing;

        public override string Title => "WING";

        public override string IdleWord => "NO WING";

        public override string IdleHint => "NO WINGMEN FLYING WITH YOU";

        public override bool Fast => live;

        public override bool Poll(in ScopeEnv env)
        {
            now = env.Now;
            units = env.Units;
            bool have = ScopeFeeds.TryRead(out d) && d.Count > 0;
            if (!have) { live = false; primed = false; defenders = 0; Array.Clear(damagedUntil, 0, Cap); Array.Clear(wasDamaged, 0, Cap); return false; }
            Edges(env);
            primed = true;
            defenders = 0;
            for (int i = 0; i < d.Count && i < Cap; i++) if (d.Members[i].State == WingState.Defend) defenders++;

            live = true;
            UpdateHeadline();
            return true;
        }

        private void Edges(in ScopeEnv env)
        {
            int n = Math.Min(d.Count, Cap);
            for (int i = 0; i < n; i++)
            {
                WingBoardMember m = d.Members[i];
                bool same = primed && seen[i] == m.Number;
                string who = m.Name ?? "WINGMAN";
                if (same && m.Damaged && !wasDamaged[i])
                {
                    env.Notice?.Invoke("wing", HudTone.Warning, who + " HIT", m.HasHull ? "HULL " + (int)Math.Round(m.Hull * 100f) + "%" : null);
                    flashUntil = now + 1.5f; flashFor = m.Number; damagedUntil[i] = now + HoldSeconds;
                }
                wasDamaged[i] = m.Damaged;
                if (same && prev[i] != m.State)
                {
                    switch (m.State)
                    {
                        case WingState.Defend:
                            env.Notice?.Invoke("wing", HudTone.Caution, who + " DEFENDING", m.HasThreat ? (m.ThreatSeeker ?? "MISSILE") + " INBOUND" : "MISSILE INBOUND");
                            flashUntil = now + 1.2f; flashFor = m.Number;
                            break;
                        case WingState.Winch:
                            env.Notice?.Invoke("wing", HudTone.Caution, who + " WINCHESTER", "NO AMMUNITION");
                            flashUntil = now + 1.5f; flashFor = m.Number;
                            break;
                        case WingState.Rtb: case WingState.Refit:
                            env.Notice?.Invoke("wing", HudTone.Info, who + (m.State == WingState.Rtb ? " RTB" : " REFIT"), m.HasField ? m.Field : null);
                            break;
                    }
                }
                seen[i] = m.Number;
                prev[i] = m.State;
            }
            for (int i = n; i < Cap; i++) seen[i] = 0;
            if (d.Engaged && !engagedBefore && primed) env.Notice?.Invoke("wing", HudTone.Info, "ENGAGING", d.Shape);
            engagedBefore = d.Engaged;
            if (d.AckCount > 0)
            {
                WingBoardAck a = d.Acks[0];
                if (!float.IsNaN(lastAckId) && a.Id != lastAckId && a.AgeS < 3f)
                    env.Notice?.Invoke("wing", a.Accepted ? HudTone.Info : HudTone.Caution, (a.Who ?? "WING") + " " + a.Text, null);
                lastAckId = a.Id;
            }
        }

        private void UpdateHeadline()
        {
            int who = -1, kind = 0;
            for (int i = 0; i < d.Count && i < Cap && kind == 0; i++) if (now < damagedUntil[i] && d.Members[i].Damaged) { who = i; kind = 1; }
            for (int i = 0; i < d.Count && kind == 0; i++) if (d.Members[i].State == WingState.Defend) { who = i; kind = 2; }
            for (int i = 0; i < d.Count && kind == 0; i++) if (d.Members[i].State == WingState.Winch) { who = i; kind = 3; }
            int out_ = WingBoardMath.OutCount(d.Members, d.Count);
            int key;
            string text = null;
            ScopeTone tone = kind > 0 ? Amber : out_ > 0 || d.Engaged ? Hi : Dim;
            bool flash = false;
            if (kind > 0)
            {
                int number = d.Members[who].Number;
                key = 100 + number * 10 + kind;
                if (key != headlineKey) text = "#" + number + (kind == 1 ? " DAMAGED" : kind == 2 ? " DEFEND" : " WINCH");
                flash = now < flashUntil && flashFor == number;
            }
            else if (d.Engaged) { key = 1; if (key != headlineKey) text = "ENGAGE"; }
            else if (out_ > 0) { key = 1000 + out_; if (key != headlineKey) text = out_ + " OUT"; }
            else { key = 2; if (key != headlineKey) text = "IN SLOT"; }
            if (key != headlineKey) { headlineKey = key; headlineText = text; }
            headlineTone = tone;
            headlineFlash = flash;
        }

        public override ScopeHeadline Headline() => live ? new ScopeHeadline { Text = headlineText, Tone = headlineTone, Flash = headlineFlash } : default;

        public override bool Lamp(string legend, out LampState state, out bool flash, out string text)
        {
            state = LampState.Caution;
            flash = true;
            text = null;
            if (live && defenders > 0 && legend == "MSL") { text = MslWords[Math.Min(defenders, MslWords.Length - 1)]; return true; }
            state = LampState.Dark;
            flash = false;
            return false;
        }

        private WingState Shown(int i, in WingBoardMember m) => i < Cap && now < damagedUntil[i] && m.Damaged && m.State != WingState.Defend ? WingState.Damaged : m.State;

        public override int Gauges(GaugeSpec[] into)
        {
            if (d.Count <= 0 || d.Members == null) return 0;
            int n = 0, count = Math.Min(d.Count, Cap);
            if (d.HasAutopilot)
            {
                into[n++] = new GaugeSpec { Id = "ap", Label = "AUTOPILOT", Kind = GaugeKind.Mode, Text = d.ApText, Sub = d.ApSub, Value = d.ApProgress, Tone = Ink };
            }
            if (count <= WingBoardMath.MaxRows) return n;

            int low = WingBoardMath.MaxRows;
            float minFuel = 2f;
            for (int i = WingBoardMath.MaxRows; i < count; i++) if (d.Members[i].Fuel < minFuel) { minFuel = d.Members[i].Fuel; low = i; }
            WingBoardMember lowest = d.Members[low];
            int fk = (int)Math.Round(minFuel * 100f) * 100 + lowest.Number * 3 + (lowest.Bingo ? 1 : lowest.Joker ? 2 : 0);
            if (fk != fuelKey)
            {
                fuelKey = fk;
                fuelText = ScopeStr.Pct((int)Math.Round(minFuel * 100f)) + " #" + lowest.Number;
                fuelSub = lowest.Bingo ? "BINGO #" + lowest.Number : lowest.Joker ? "JOKER #" + lowest.Number : "";
            }
            ScopeTone fuelTone = lowest.Bingo || minFuel < 0.25f ? Amber : Ink;
            into[n++] = new GaugeSpec { Id = "wfuel", Label = "WING FUEL", Kind = GaugeKind.Bar, Value = minFuel, Text = fuelText, Sub = fuelSub, Tone = fuelTone };
            return n;
        }

        public override void Paint(ScopeCanvas g, in PagePaint p)
        {
            if (!ScopeFeeds.TryRead(out d) || d.Count <= 0) return;
            live = true;
            now = p.Now;
            units = p.Units;
            int n = Math.Min(d.Count, Cap);
            SampleTrails(n);
            labels = 0;
            placer.Reset();
            Plot(g, p.Now, n);
            if (d.Shape != null) g.FitText(d.Shape, 0f, 34f, WingBoardMath.RosterX - 8f, Dim, HudType.Label, HudType.Label);
            Roster(g, p.Now, n);
            Flush(g);
        }

        private void SampleTrails(int n)
        {
            bool step = now - lastSample >= 0.18f || now < lastSample;
            if (step) lastSample = now;
            for (int i = 0; i < n; i++)
            {
                WingBoardMember m = d.Members[i];
                int o = i * TrailLen;
                bool same = trailOwner[i] == m.Number;
                trailOwner[i] = m.Number;
                if (!same) { for (int k = 0; k < TrailLen; k++) { trailX[o + k] = m.X; trailY[o + k] = m.Y; } }
                else if (step) { for (int k = 0; k < TrailLen - 1; k++) { trailX[o + k] = trailX[o + k + 1]; trailY[o + k] = trailY[o + k + 1]; } }
                trailX[o + TrailLen - 1] = m.X; trailY[o + TrailLen - 1] = m.Y;
            }
        }

        private readonly int[] trailOwner = new int[Cap];

        private int Begin(float x, float y, ScopeTone tone, bool bold, ScopeAlign align)
        {
            if (labels >= LabelCap) return -1;
            int l = labels++;
            labelLen[l] = 0; labelX[l] = x; labelY[l] = y; labelTone[l] = tone; labelBold[l] = bold; labelAlign[l] = align;
            return l;
        }

        private void Append(int l, ReadOnlySpan<char> text)
        {
            if (l < 0) return;
            int len = Math.Min(text.Length, LabelChars - labelLen[l]);
            if (len <= 0) return;
            text.Slice(0, len).CopyTo(new Span<char>(labelText, l * LabelChars + labelLen[l], len));
            labelLen[l] += len;
        }

        private void Label(ReadOnlySpan<char> text, float x, float y, ScopeTone tone, bool bold, ScopeAlign align) => Append(Begin(x, y, tone, bold, align), text);

        private void Flush(ScopeCanvas g)
        {
            for (int i = 0; i < labels; i++)
            {
                var text = new ReadOnlySpan<char>(labelText, i * LabelChars, labelLen[i]);
                float w = ScopeCanvas.TextW(text, 12f), x0 = labelAlign[i] == ScopeAlign.Right ? labelX[i] - w : labelAlign[i] == ScopeAlign.Center ? labelX[i] - w / 2f : labelX[i];
                float y = placer.Place(x0, x0 + w, labelY[i]);
                g.Text(text, labelX[i], y, labelTone[i], 12f, labelAlign[i], labelBold[i]);
            }
        }

        private const float Px = WingBoardMath.PlotX, Py = WingBoardMath.PlotY, R = WingBoardMath.PlotR;

        private void Plot(ScopeCanvas g, float t, int n)
        {
            g.Line(Px, Py - R, Px, Py + R, Faint, 1f, 1f, 2f, 4f);
            g.Line(Px - R, Py, Px + R, Py, Faint, 1f, 1f, 2f, 4f);
            g.Ring(Px, Py, R / 2f, Faint, 1f, 1f, Ink, 0f, 3f, 3f);
            g.Ring(Px, Py, R, Faint);
            for (int a = 0; a < 360; a += 30)
            {
                ScopeCanvas.Polar(a, R, out float ox, out float oy);
                ScopeCanvas.Polar(a, R - (a % 90 == 0 ? 7f : 4f), out float ix, out float iy);
                g.Line(Px + ox, Py + oy, Px + ix, Py + iy, Dim);
            }
            bool imperial = units == AvUnits.Imperial;
            ReadOnlySpan<char> halfScale = ScopeStr.Cat("", Scale(WingBoardMath.RimM / 2f), null);
            float halfY = Py - R / 2f + 8f;
            g.Text(halfScale, Px + 4f, halfY, Dim, 12f, ScopeAlign.Left);
            placer.Reserve(Px + 4f, Px + 4f + ScopeCanvas.TextW(halfScale, 12f), halfY);
            ReadOnlySpan<char> rimScale = ScopeStr.Cat("", Scale(WingBoardMath.RimM), imperial ? " FT" : " M");
            float rimY = Py - R + 10f;
            g.Text(rimScale, Px + 4f, rimY, Dim, 12f, ScopeAlign.Left);
            placer.Reserve(Px + 4f, Px + 4f + ScopeCanvas.TextW(rimScale, 12f), rimY);

            int slots = 0;
            for (int i = 0; i < n; i++)
                if (d.Members[i].HasSlot) { slotX[slots] = d.Members[i].SlotX; slotY[slots] = d.Members[i].SlotY; slots++; }
            if (slots > 0)
            {
                WingBoardMath.Skeleton(slotX, slotY, slots, parent);
                for (int i = 0; i < slots; i++)
                {
                    WingBoardMath.At(slotX[i], slotY[i], out float x1, out float y1);
                    float x0 = Px, y0 = Py;
                    if (parent[i] >= 0) WingBoardMath.At(slotX[parent[i]], slotY[parent[i]], out x0, out y0);
                    g.Line(x0, y0, x1, y1, Faint, 0.95f);
                }
            }
            for (int i = 0; i < n; i++)
            {
                WingBoardMember m = d.Members[i];
                if (!m.HasSlot) continue;
                bool inSlot = m.SlotErrM < InSlotFilledM;
                WingBoardMath.At(m.SlotX, m.SlotY, out float x, out float y);
                g.Diamond(x, y, 5f, inSlot ? Ink : Dim, inSlot, inSlot ? 0.5f : 0.95f);
                if (!inSlot)
                {
                    string digit = ScopeStr.Int(m.Number);
                    float half = ScopeCanvas.TextW(digit, 12f) / 2f;
                    placer.Reserve(x - half, x + half, y + 13f);
                    g.Text(digit, x, y + 13f, Dim, 12f, ScopeAlign.Center, false, 0.9f);
                }
            }

            for (int i = 0; i < n; i++)
            {
                WingBoardMember m = d.Members[i];
                if (!m.HasSlot || m.SlotErrM < WingBoardMath.TetherM) continue;
                WingBoardMath.Place(m.X, m.Y, out float ax, out float ay, out bool rim);
                if (rim) continue;
                bool voluntary = m.State != WingState.Join && m.State != WingState.Form;
                WingBoardMath.At(m.SlotX, m.SlotY, out float sx, out float sy);
                g.Line(ax, ay, sx, sy, voluntary || m.SlotErrM < WingBoardMath.TetherFarM ? Dim : Amber, voluntary ? 0.55f : 0.9f, 1f, 2f, 3f, t * 4f);
            }

            for (int i = 0; i < n; i++)
            {
                WingBoardMember m = d.Members[i];
                if (m.State != WingState.Engage || !m.HasTarget) continue;
                WingBoardMath.Place(m.X, m.Y, out float ax, out float ay, out _);
                ScopeCanvas.Polar(m.TargetBearingDeg, R, out float ox, out float oy);
                float tx = Px + ox, ty = Py + oy;
                g.Line(ax, ay, tx, ty, Hi, 0.85f, 1f, 5f, 3f, -t * 16f);
                g.Diamond(tx, ty, 5f, Hi, false);
                g.Ring(tx, ty, 9f + 2f * ScopeCanvas.Pulse(t, 2f), Hi, 0.4f);
            }

            for (int i = 0; i < n; i++)
            {
                WingBoardMember m = d.Members[i];
                if (!m.HasThreat) continue;
                WingBoardMath.Place(m.ThreatX, m.ThreatY, out float ax, out float ay, out bool rim);
                WingBoardMath.Place(m.X, m.Y, out float bx, out float by, out _);
                g.Line(ax, ay, bx, by, Red, 0.7f, 1f, 4f, 3f, -t * 14f);
                if (rim) g.Tri(ax, ay, WingBoardMath.BearingDeg(m.ThreatX, m.ThreatY) + 180f, 5f, Red);
                else g.Chevron(ax, ay, (float)(Math.Atan2(bx - ax, -(by - ay)) * 180.0 / Math.PI), 5f, Red, true);
            }

            for (int i = 0; i < n; i++)
            {
                WingBoardMember m = d.Members[i];
                WingBoardMath.Place(m.X, m.Y, out float ax, out float ay, out bool rim);
                WingState shown = Shown(i, m);
                ScopeTone tone = m.Damaged && WingBoardMath.ToneOf(shown) == Ink ? Amber : WingBoardMath.ToneOf(shown);
                bool hollow = WingBoardMath.Hollow(shown);
                if (!rim)
                {
                    int o = i * TrailLen;
                    for (int k = 0; k < TrailLen; k++) { WingBoardMath.At(trailX[o + k], trailY[o + k], out trailXY[2 * k], out trailXY[2 * k + 1]); }
                    g.Trail(trailXY, TrailLen, tone, 0.7f, 1f, 5);
                    g.Chevron(ax, ay, m.HeadingDeg, 7f, tone, !hollow, 1f);
                    if (shown == WingState.Damaged)
                        for (int k = 0; k < 5; k++)
                        {
                            float u = (t * 1.4f + k / 5f) % 1f;
                            ScopeCanvas.Polar(m.HeadingDeg + 180f, 8f + u * 22f, out float qx, out float qy);
                            g.Fill(Mathf.Round(ax + qx), Mathf.Round(ay + qy), 2f, 2f, Amber, 1f - u);
                        }
                    if (m.State == WingState.Defend) g.Ring(ax, ay, 11f + 2f * ScopeCanvas.Pulse(t, 3f), Amber, 0.7f);
                    Label(ScopeStr.Cat("#", m.Number, null), ax + (ax > Px ? 9f : -9f), ay - 10f, tone, tone == Amber, ax > Px ? ScopeAlign.Left : ScopeAlign.Right);
                }
                else
                {
                    g.Tri(ax, ay, WingBoardMath.BearingDeg(m.X, m.Y), 6f, tone, !hollow);
                    float dist = (float)Math.Sqrt(m.X * m.X + m.Y * m.Y);
                    int l = Begin(Mathf.Clamp(ax, Px - R + 30f, Px + R - 30f), ay + (ay < Py ? 14f : -12f), tone, tone == Amber, ScopeAlign.Center);
                    Append(l, ScopeStr.Cat("#", m.Number, " "));
                    Append(l, ScopeStr.Distance(null, dist, units, 10));
                }
            }

            g.Jet(Px, Py, 0f, 9f, Ink, true, 0.07f);
        }

        private int Scale(float metres) => (int)(Math.Round(AvUnitTable.Altitude(metres, units) / 50f) * 50f);

        private void Roster(ScopeCanvas g, float t, int n)
        {
            int shown = Math.Min(n, WingBoardMath.MaxRows);
            for (int i = 0; i < shown; i++) Block(g, d.Members[i], i, WingBoardMath.BlockTop + i * WingBoardMath.BlockPitch, t);
            if (n > shown) g.Text(ScopeStr.Cat("+", n - shown, " AC"), 0f, 164f, Dim, HudType.Label);
        }

        private void Block(ScopeCanvas g, in WingBoardMember m, int index, float a, float t)
        {
            const float X = WingBoardMath.RosterX, W = WingBoardMath.RosterW;
            WingState st = Shown(index, m);
            ScopeTone tone = WingBoardMath.ToneOf(st);
            bool caution = tone == Amber, engage = st == WingState.Engage;
            g.Chevron(X + 8f, a, m.HeadingDeg > 90f || m.HeadingDeg < -90f ? 180f : 0f, 5f, m.Damaged && tone == Ink ? Amber : tone, !WingBoardMath.Hollow(st), 1f);
            g.FitText(m.Name ?? "", X + 22f, a, 106f, Ink, HudType.Body, HudType.Label);
            bool low = m.Fuel < 0.25f || m.Bingo || m.Joker;
            g.Bar(X + 136f, a - 1f, 48f, 3f, m.Fuel, low ? Amber : Ink, 8);
            g.BarTick(X + 136f, a - 1f, 48f, 3f, 0.25f, m.Fuel < 0.25f ? Amber : Dim);
            g.Bar(X + 192f, a - 1f, 24f, 3f, m.Ammo, m.Ammo <= 0f ? Amber : Ink, 4);
            ScopeTone wordTone = caution ? Amber : engage ? Hi : st == WingState.Join ? Ink : Dim;
            float wordAlpha = st == WingState.Damaged && (int)(t * 6f) % 2 == 1 ? 0.55f : 1f;
            g.Text(WingBoardMath.Word(st), X + W, a, wordTone, HudType.Label, ScopeAlign.Right, caution || engage, wordAlpha);

            float b = a + WingBoardMath.LinePitch, x = X + 22f, w = W - 22f;
            if (low)
            {
                float fw = g.Text(m.Bingo ? "BINGO" : m.Joker ? "JOKER" : ScopeStr.Pct((int)Math.Round(m.Fuel * 100f)), x, b, Amber, HudType.Label, ScopeAlign.Left, true) + 8f;
                x += fw;
                w -= fw;
            }
            TaskLine(g, m, st, index, x, b, w, caution || engage ? Ink : Dim);
        }

        private void TaskLine(ScopeCanvas g, in WingBoardMember m, WingState st, int index, float x, float y, float w, ScopeTone tone)
        {
            string unit = units == AvUnits.Imperial ? " FT" : " M";
            if (m.Damaged && st != WingState.Damaged)
            {
                ReadOnlySpan<char> hit = m.HasHull ? ScopeStr.Cat("HIT - HULL ", (int)Math.Round(m.Hull * 100f), "%") : "HIT";
                float hw = ScopeCanvas.TextW(hit, 12f);
                g.Text(hit, x + w, y, Amber, 12f, ScopeAlign.Right, true);
                w -= hw + 8f;
            }
            switch (st)
            {
                case WingState.Form:
                    g.FitText(ScopeStr.Cat("SLOT ", m.Number, " - ERR ", Round5(m.SlotErrM), unit), x, y, w, tone);
                    break;
                case WingState.Join:
                    g.FitText(ScopeStr.Cat("REJOIN ", Round5(m.SlotErrM), units == AvUnits.Imperial ? " FT TO SLOT" : " M TO SLOT"), x, y, w, tone);
                    break;
                case WingState.Engage:
                    if (m.HasTarget) { g.Text("TGT", x, y, tone); NameThenRange(g, m.TargetName, m.TargetRangeM, x + 31f, y, w - 31f, tone); }
                    else g.Text("ENGAGED", x, y, tone);
                    break;
                case WingState.Winch: g.Text("NO AMMUNITION", x, y, tone); break;
                case WingState.Rtb:
                case WingState.Refit:
                    if (m.HasField) { g.Text(m.State == WingState.Rtb ? "RTB" : "REFIT", x, y, tone); float lw = m.State == WingState.Rtb ? 31f : 47f; NameThenRange(g, m.Field, m.FieldM, x + lw, y, w - lw, tone); }
                    else g.Text(m.State == WingState.Rtb ? "RETURNING" : "REFIT", x, y, tone);
                    break;
                case WingState.Damaged:
                    if (m.HasHull) g.Text(ScopeStr.Cat("HIT - HULL ", (int)Math.Round(m.Hull * 100f), "%"), x, y, tone); else g.Text("HIT", x, y, tone);
                    break;
                case WingState.Defend:
                    if (m.HasThreat)
                    {
                        if (!ReferenceEquals(replyFor[index], m.ThreatReply)) { replyFor[index] = m.ThreatReply; replyPost[index] = "S - " + (m.ThreatReply ?? "EVADE"); }
                        if (!ReferenceEquals(seekerFor[index], m.ThreatSeeker)) { seekerFor[index] = m.ThreatSeeker; seekerPre[index] = (m.ThreatSeeker ?? "MSL") + " "; }
                        if (float.IsFinite(m.ThreatTtiS))
                            g.FitText(ScopeStr.Cat(seekerPre[index], (int)Math.Ceiling(Math.Max(0f, m.ThreatTtiS)), replyPost[index]), x, y, w, tone);
                        else
                            g.FitText(ScopeStr.Cat(seekerPre[index], "- ", m.ThreatReply ?? "EVADE"), x, y, w, tone);
                    }
                    else g.Text("MISSILE - DEFENDING", x, y, tone);
                    break;
                case WingState.Ground: g.Text("ON THE GROUND", x, y, tone); break;
                default: g.Text("LANDING", x, y, tone); break;
            }
        }

        private void NameThenRange(ScopeCanvas g, string name, float metres, float x, float y, float maxW, ScopeTone tone)
        {
            ReadOnlySpan<char> range = ScopeStr.Distance(null, metres, units, 10);
            float rw = ScopeCanvas.TextW(range, 12f), space = ScopeText.DesignAdvance * 12f;
            float nw = g.FitText(name ?? "", x, y, Math.Max(space * 3f, maxW - rw - space), tone);
            g.Text(range, x + nw + space, y, tone);
        }

        private int Round5(float metres) => (int)(Math.Round(AvUnitTable.Altitude(metres, units) / 5f) * 5f);
    }
}
