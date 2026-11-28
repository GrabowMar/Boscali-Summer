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
    internal sealed class ThreatPage : ScopePageBase
    {
        private const float CX = 220f, CY = 164f, R = 130f, COL = 324f, CW = 108f, RB = 436f;
        private const float DefeatBannerS = 2.4f;
        private const int Numbers = 32;

        private ThreatScope d;
        private bool live, primed;
        private AvUnits units;
        private float now;
        private int near = -1, ir = -1, rdr = -1, cueMissile, cueSide;
        private float cueOff;
        private ThreatCue cue;
        private bool recentDefeat;
        private readonly bool[] seenNumber = new bool[Numbers], defeatSaid = new bool[Numbers];
        private readonly System.Collections.Generic.Dictionary<int, float> lockSaid = new System.Collections.Generic.Dictionary<int, float>(8), spikeSaid = new System.Collections.Generic.Dictionary<int, float>(8);
        private readonly int[] baseAmmo = new int[HudCm.MaxStations];
        private readonly KeepOut keep = new KeepOut();
        private readonly float[] segs = new float[4 * 14], trailXY = new float[2 * 12], wedge = new float[2 * 14];

        private readonly float[] spokeSegs = new float[4 * 8];
        private int spokeSegCount;

        private struct Leader { public float X0, Y0, X1, Y1, Alpha, Fade; public int Own, TopLen, SubLen; public bool Moved, Full, Lock; public ScopeTone Tone; }
        private readonly Leader[] leaders = new Leader[8];

        private readonly char[] tagText = new char[8 * 2 * TagStride];
        private readonly float[] anchorXY = new float[2 * 8];
        private readonly int[] ownIdx = new int[8];
        private readonly bool[] drawLeader = new bool[8];
        private int leaderCount;
        private int cueBaseFor = -1;

        private string headlineText = "";
        private int headlineKey = -1;
        private ScopeTone headlineTone = Dim;
        private bool headlineFlash;

        public byte CallMask { get; private set; }

        public override ScopePage Id => ScopePage.Threat;

        public override string Title => "THREAT";

        public override string IdleWord => "CLEAR";

        public override string IdleHint => "NO RADAR OR MISSILE WARNING";

        public override bool Fast => live;

        public override bool Poll(in ScopeEnv env)
        {
            now = env.Now;
            units = env.Units;
            if (!ScopeFeeds.TryRead(out d)) { live = primed = false; CallMask = 0; near = ir = rdr = -1; Array.Clear(seenNumber, 0, Numbers); Array.Clear(defeatSaid, 0, Numbers); lockSaid.Clear(); spikeSaid.Clear(); return false; }
            live = true;
            Read();
            if (primed) Edges(env);
            primed = true;
            UpdateHeadline();
            return true;
        }

        private void Read()
        {
            near = ThreatMath.Nearest(d.Missiles, d.MissileCount);
            recentDefeat = false;
            for (int i = 0; i < d.MissileCount; i++)
                if (!d.Missiles[i].Live && d.Missiles[i].DefeatedS < DefeatBannerS) recentDefeat = true;
            bool locked = false, spiked = false;
            for (int i = 0; i < d.EmitterCount; i++) { locked |= d.Emitters[i].Lock; spiked |= !d.Emitters[i].Lock; }
            ThreatMissile n = near >= 0 ? d.Missiles[near] : default;
            cue = ThreatMath.Cue(near >= 0, n, recentDefeat, locked, spiked);
            cueMissile = near >= 0 ? n.Number : 0;
            cueSide = 0;
            cueOff = 0f;
            if (near >= 0 && n.Class == ThreatSeeker.Radar)
            {
                cueSide = n.BeamSide == 0 ? ThreatMath.BeamSide(n.BearingDeg, 0) : n.BeamSide;
                cueOff = ThreatMath.BeamOff(n.BearingDeg, cueSide);
            }
            ir = rdr = -1;
            for (int i = 0; i < d.CmCount; i++)
            {
                if (d.Cm[i].Chargeable) continue;
                if ((d.Cm[i].Mask & HudCm.IrMask) != 0) { if (ir < 0) ir = i; }
                else if ((d.Cm[i].Mask & HudCm.RadarMask) != 0) { if (rdr < 0) rdr = i; }
            }

            if (cueBaseFor != cueMissile) { cueBaseFor = cueMissile; for (int i = 0; i < d.CmCount && i < baseAmmo.Length; i++) baseAmmo[i] = d.Cm[i].Ammo; }
            int answer = cue == ThreatCue.Flare ? ir : cue == ThreatCue.Chaff ? rdr : -1;
            CallMask = answer >= 0 && Dispensed(answer) == 0 ? (cue == ThreatCue.Flare ? HudCm.IrMask : HudCm.RadarMask) : (byte)0;
        }

        private int Dispensed(int station) => station >= 0 && station < d.CmCount && station < baseAmmo.Length ? Math.Max(0, baseAmmo[station] - d.Cm[station].Ammo) : 0;

        private void Edges(in ScopeEnv env)
        {
            for (int i = 0; i < d.MissileCount; i++)
            {
                ThreatMissile m = d.Missiles[i];
                int k = m.Number % Numbers;
                if (m.Live && !seenNumber[k])
                {
                    seenNumber[k] = true;
                    string word = (string.IsNullOrEmpty(m.Seeker) ? "MISSILE" : m.Seeker.ToUpperInvariant() + " MISSILE");
                    string advice = m.Class == ThreatSeeker.Ir ? "FLARES" : m.Class == ThreatSeeker.Radar ? "BEAM AND CHAFF" : null;
                    env.Notice?.Invoke("missile", HudTone.Warning, word + " INBOUND - " + (float.IsNaN(m.TtiS) ? "" : (int)Math.Ceiling(m.TtiS) + "S"), advice);
                }
                if (!m.Live && !defeatSaid[k])
                {
                    defeatSaid[k] = true;
                    env.Notice?.Invoke("missile", HudTone.Info, "M" + m.Number + " DEFEATED", (string.IsNullOrEmpty(m.Seeker) ? "" : m.Seeker.ToUpperInvariant() + " ") + "TRASHED");
                }
            }

            for (int k = 0; k < Numbers; k++)
            {
                bool present = false;
                for (int i = 0; i < d.MissileCount; i++) present |= d.Missiles[i].Number % Numbers == k;
                if (!present) { seenNumber[k] = false; defeatSaid[k] = false; }
            }
            for (int i = 0; i < d.EmitterCount; i++)
            {
                ThreatEmitter e = d.Emitters[i];
                if (!e.Held && New(e.Lock ? lockSaid : spikeSaid, e.Id, now - e.AgeS))
                    env.Notice?.Invoke("rwr", e.Lock ? HudTone.Warning : HudTone.Caution, (e.Lock ? "LOCK - " : "SPIKE - ") + Name(e), ThreatMath.RangeDetail(e.RangeM, env.Units));
            }
        }

        private static bool New(System.Collections.Generic.Dictionary<int, float> said, int id, float since)
        {
            if (said.TryGetValue(id, out float was) && Math.Abs(was - since) < 0.5f) return false;
            if (said.Count > 32) said.Clear();
            said[id] = since;
            return true;
        }

        private static string Name(in ThreatEmitter e) => string.IsNullOrEmpty(e.Name) ? "RADAR" : e.Name;

        private void UpdateHeadline()
        {
            int key;
            string text;
            ScopeTone tone = Hi;
            bool flash = false;
            if (near >= 0)
            {
                float tti = d.Missiles[near].TtiS;
                if (float.IsFinite(tti))
                {
                    int s = (int)Math.Ceiling(Math.Max(0f, tti));
                    key = 1000 + s;
                    text = key == headlineKey ? headlineText : ScopeStr.Cat("", s, "S").ToString();
                }
                else { key = 1999; text = "MSL"; }
                tone = Red;
                flash = ThreatMath.Warn(tti);
            }
            else if (recentDefeat) { key = 1; text = "DEFEATED"; }
            else if (cue == ThreatCue.Lock) { key = 2; text = "LOCK"; tone = Red; flash = true; }
            else
            {
                key = 3000 + d.EmitterCount;
                text = key == headlineKey ? headlineText : ScopeStr.Cat("", d.EmitterCount, " RDR").ToString();
                tone = Amber;
            }
            if (key != headlineKey) { headlineKey = key; headlineText = text; }
            headlineTone = tone;
            headlineFlash = flash;
        }

        public override ScopeHeadline Headline() => live ? new ScopeHeadline { Text = headlineText, Tone = headlineTone, Flash = headlineFlash } : default;

        public override void Paint(ScopeCanvas g, in PagePaint p)
        {
            if (!ScopeFeeds.TryRead(out d)) return;
            live = true;
            now = p.Now;
            units = p.Units;
            Read();
            Scope(g);
            CallBox(g);
        }

        public override void PaintIdle(ScopeCanvas g, in PagePaint p)
        {
            keep.Clear();
            Rings(g);
            g.Jet(CX, CY, 0f, 9f, Ink, true);
        }

        private static void At(float bearing, float r, out float x, out float y)
        {
            ScopeCanvas.Polar(bearing, r, out float dx, out float dy);
            x = CX + dx;
            y = CY + dy;
        }

        private static float Rr(float ttiS) => R * ThreatMath.RingFrac(ttiS);

        private void Scope(ScopeCanvas g)
        {
            float t = now;
            keep.Clear();
            keep.Add(CX - 13f, CY - 13f, 26f, 26f);
            if (cue == ThreatCue.Beam || cue == ThreatCue.Chaff || cue == ThreatCue.Flare) keep.Add(COL - 4f, 30f, CW + 8f, 58f);
            bool sam = d.HasSam && d.SamRings > 0;
            if (sam) keep.Add(3f, 281f, 100f, 14f);
            for (int i = 0; i < d.MissileCount; i++)
            {
                At(d.Missiles[i].BearingDeg, Rr(d.Missiles[i].TtiS), out float mx, out float my);
                keep.Add(mx - 11f, my - 11f, 22f, 22f);
            }
            spokeSegCount = leaderCount = 0;
            for (int i = 0; i < d.EmitterCount && spokeSegCount + 4 <= spokeSegs.Length; i++, spokeSegCount += 4)
            {
                At(d.Emitters[i].BearingDeg, R, out spokeSegs[spokeSegCount], out spokeSegs[spokeSegCount + 1]);
                At(d.Emitters[i].BearingDeg, R * ThreatMath.SpokeIn(d.Emitters[i].RangeM), out spokeSegs[spokeSegCount + 2], out spokeSegs[spokeSegCount + 3]);
            }
            Wedge(g);
            Rings(g);

            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < d.EmitterCount; i++)
                {
                    int rank = ThreatMath.Rank(d.Emitters, d.EmitterCount, i); bool full = rank < ThreatMath.FullTags;
                    if (full == (pass == 0)) Spoke(g, d.Emitters[i], full);
                }
            BeamArrow(g);

            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < d.MissileCount; i++)
                    if ((i == near) == (pass == 1)) Missile(g, i, i == near);
            Leaders(g);
            g.Jet(CX, CY, 0f, 9f, Ink, true);
            if (near >= 0 && d.Missiles[near].TtiS <= ThreatMath.WarnS) g.Ring(CX, CY, 15f, Red, 0.35f + 0.5f * ScopeCanvas.Pulse(t, 3f));

            if (sam) g.Text(ScopeStr.Cat("SAM ENV x", d.SamRings, null), 5f, 288f, Amber, 12f, ScopeAlign.Left, true);
        }

        private void Wedge(ScopeCanvas g)
        {
            if (cueSide == 0 || (cue != ThreatCue.Beam && cue != ThreatCue.Chaff)) return;
            float side = cueSide > 0 ? 90f : 270f;
            bool on = ThreatMath.Beamed(cueOff);
            int n = 0;
            for (float a = side - 9f; a <= side + 9f; a += 3f) { At(a, R, out wedge[2 * n], out wedge[2 * n + 1]); n++; }
            for (float a = side + 9f; a >= side - 9f; a -= 3f) { At(a, R * 0.3f, out wedge[2 * n], out wedge[2 * n + 1]); n++; }
            int path = g.Poly(wedge, n);
            g.FillPoly(path, Ink, on ? 0.3f : 0.08f + 0.06f * ScopeCanvas.Pulse(now, 1.5f));
            g.Hatch(path, 5f, Ink, on ? 0.55f : 0.35f);
            g.Path(path, Ink, on ? 1f : 0.7f, 1f, true, on ? 0f : 3f, on ? 0f : 3f);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                x0 = Math.Min(x0, wedge[2 * i]); x1 = Math.Max(x1, wedge[2 * i]);
                y0 = Math.Min(y0, wedge[2 * i + 1]); y1 = Math.Max(y1, wedge[2 * i + 1]);
            }
            keep.AddWedge(x0 - 8f, y0 - 8f, x1 - x0 + 16f, y1 - y0 + 16f);
        }

        private void Rings(ScopeCanvas g)
        {
            for (int k = 0; k < 3; k++)
            {
                int v = k == 0 ? 5 : k == 1 ? 10 : 20;
                float r = Rr(v);
                g.Ring(CX, CY, r, v == 20 ? Dim : Faint, v == 20 ? 0.85f : 1f, 1f, Ink, 0f, v == 20 ? 0f : 4f, v == 20 ? 0f : 3f);
                At(30f, r, out float x, out float y);
                ReadOnlySpan<char> label = ScopeStr.Cat("", v, "S");
                g.Text(label, x + 3f, y + 1f, Dim, 12f, ScopeAlign.Left, false, 0.55f);
                keep.Add(x - 4f, y - 8f, (float)Math.Round(ScopeCanvas.TextW(label)) + 16f, 18f);
            }
            for (int b = 0; b < 360; b += 10)
            {
                bool major = b % 30 == 0;
                At(b, R, out float ax, out float ay);
                At(b, R - (major ? 6f : 3f), out float cx, out float cy);
                g.Line(ax, ay, cx, cy, major ? Dim : Faint, major ? 0.9f : 1f);
            }
            g.Dashed(CX - R, CY, CX + R, CY, Faint, 0.9f);
            g.Line(CX, CY - R, CX, CY - 12f, Faint);
            At(0f, R + 2f, out float nx, out float ny);
            g.Tri(nx, ny, 0f, 4f, Ink);
        }

        private void Spoke(ScopeCanvas g, in ThreatEmitter e, bool full)
        {
            bool lockOn = e.Lock;
            ScopeTone tone = lockOn ? Red : Amber;

            float fade = ScopeCanvas.Seg(e.AgeS, 0f, 0.3f), a = fade * (full ? 1f : 0.6f), b = e.BearingDeg;
            At(b, R, out float x0, out float y0);
            At(b, R * ThreatMath.SpokeIn(e.RangeM), out float x1, out float y1);
            At(b, R + 1f, out float tx, out float ty);
            g.Line(x0, y0, x1, y1, tone, a, lockOn ? 2f : 1f, lockOn ? 0f : 5f, lockOn ? 0f : 3f, -now * 10f);
            g.Diamond(tx, ty, 4f, tone, true, a);
            if (lockOn && e.AgeS < 0.7f) g.Ring(tx, ty, 3f + 22f * CueTimeline.EaseOut(e.AgeS / 0.7f), Hi, 1f - e.AgeS / 0.7f);
            if (!full && near >= 0) return;
            At(b, R + 1f, out float attx, out float atty);
            int own = keep.Count, k = leaderCount;
            if (k >= leaders.Length) return;

            Span<char> top = new Span<char>(tagText, k * 2 * TagStride, TagStride), sub = new Span<char>(tagText, (k * 2 + 1) * TagStride, TagStride);
            int topLen, subLen;
            float w, h;
            bool moved;
            if (!full)
            {
                topLen = Copy(ScopeStr.Distance(Name(e), e.RangeM, units, 10, true), top);
                subLen = 0;
                w = (float)Math.Round(ScopeCanvas.TextW(top.Slice(0, topLen), 12f)) + 6f;
                h = 16f;
                moved = keep.PlaceRadar(CX, CY, R, b, w, h, new ReadOnlySpan<float>(spokeSegs, 0, spokeSegCount), 2f, RB, 30f, 296f, out _, out _, atRim: false);
            }
            else
            {
                topLen = ThreatMath.TagName(Name(e), top);

                subLen = Copy(ScopeStr.Distance("", e.RangeM, units, 8), sub);
                w = Math.Max(ScopeCanvas.TextW(top.Slice(0, topLen), 12f), ScopeCanvas.TextW(sub.Slice(0, subLen), 12f)) + 8f;
                h = 36f;
                moved = keep.PlaceRadar(CX, CY, R, b, w, h, new ReadOnlySpan<float>(spokeSegs, 0, spokeSegCount), 2f, RB, 30f, 296f, out _, out _);
            }
            if (keep.Count == own) return;
            leaders[leaderCount++] = new Leader { X0 = attx, Y0 = atty, Alpha = a * 0.5f, Fade = fade, Own = own, Moved = moved, Tone = tone, Full = full, Lock = lockOn, TopLen = topLen, SubLen = subLen };
        }

        private const int TagStride = 16;

        private static int Copy(ReadOnlySpan<char> s, Span<char> into)
        {
            int n = Math.Min(s.Length, into.Length);
            s.Slice(0, n).CopyTo(into);
            return n;
        }

        private void Leaders(ScopeCanvas g)
        {
            for (int i = 0; i < leaderCount; i++)
            {
                anchorXY[2 * i] = leaders[i].X0; anchorXY[2 * i + 1] = leaders[i].Y0; ownIdx[i] = leaders[i].Own;
                keep.Get(leaders[i].Own, out leaders[i].X1, out leaders[i].Y1, out _, out _);
            }
            keep.Untangle(anchorXY, ownIdx, leaderCount, new ReadOnlySpan<float>(spokeSegs, 0, spokeSegCount), CX, CY, R, 2f, RB);
            for (int i = 0; i < leaderCount; i++)
            {
                ref Leader l = ref leaders[i];
                keep.Get(l.Own, out float bx, out float by, out float w, out float h);
                l.Moved |= bx != l.X1 || by != l.Y1;
                l.X1 = Mathf.Clamp(l.X0, bx, bx + w);
                l.Y1 = Mathf.Clamp(l.Y0, by, by + h);
                ReadOnlySpan<char> top = new ReadOnlySpan<char>(tagText, i * 2 * TagStride, l.TopLen), sub = new ReadOnlySpan<char>(tagText, (i * 2 + 1) * TagStride, l.SubLen);
                if (!l.Full)
                {
                    if (keep.Overprints(l.Own)) { l.Alpha = 0f; continue; }
                    g.Fill(bx, by, w, h, Bg, 0.85f * l.Fade);
                    g.Text(top, bx + w / 2f, by + h / 2f + 1f, l.Lock ? Red : Dim, 12f, ScopeAlign.Center, false, 0.9f * l.Fade);
                    continue;
                }
                g.Fill(bx, by, w, h, Bg, 0.6f * l.Fade);
                g.Text(top, bx + w / 2f, by + 10f, l.Tone, 12f, ScopeAlign.Center, true, l.Fade);
                g.Text(sub, bx + w / 2f, by + 26f, Ink, 12f, ScopeAlign.Center, false, l.Fade * 0.8f);
            }
            for (int i = 0; i < leaderCount; i++) drawLeader[i] = leaders[i].Alpha > 0f && (!leaders[i].Moved || !keep.LeaderCrosses(leaders[i].X0, leaders[i].Y0, leaders[i].X1, leaders[i].Y1, leaders[i].X0, leaders[i].Y0, leaders[i].Own));
            keep.DropCrossing(anchorXY, ownIdx, leaderCount, drawLeader);
            for (int i = 0; i < leaderCount; i++)
            {
                Leader l = leaders[i];
                if (drawLeader[i]) g.Line(l.X0, l.Y0, l.X1, l.Y1, l.Tone, l.Alpha);
            }
        }

        private void BeamArrow(ScopeCanvas g)
        {
            if (cue != ThreatCue.Beam || near < 0) return;
            float b = d.Missiles[near].BearingDeg, side = cueSide > 0 ? 90f : 270f;

            float a0 = cueOff > 0f ? b + 6f : side + 4f, a1 = cueOff > 0f ? side - 4f : b - 6f;
            if (cueOff > 0f) { if (a1 < a0) a1 += 360f; } else if (a1 < a0) a0 -= 360f;
            if (Math.Abs(a1 - a0) < 3f || Math.Abs(a1 - a0) > 180f) return;
            g.Arc(CX, CY, R - 8f, a0, a1, Hi, 1f, 2f, 6f, 3f, (cueOff > 0f ? -1f : 1f) * now * 14f);
            float e = cueOff > 0f ? a1 : a0;
            At(e, R - 8f, out float qx, out float qy);
            g.Tri(qx, qy, cueOff > 0f ? e + 90f : e - 90f, 5f, Hi);
        }

        private void Missile(ScopeCanvas g, int i, bool nearest)
        {
            ThreatMissile m = d.Missiles[i];
            float t = now, b = m.BearingDeg, r = Rr(m.TtiS);
            At(b, r, out float px, out float py);

            int n = 0;
            for (int k = 0; k < m.TrailCount && n < 11; k++)
            {
                At(m.Trail[3 * k], Rr(m.Trail[3 * k + 1]), out trailXY[2 * n], out trailXY[2 * n + 1]);
                n++;
            }
            trailXY[2 * n] = px; trailXY[2 * n + 1] = py;
            n++;
            if (m.Live)
            {
                float al = nearest ? 1f : 0.6f;
                if (nearest)
                {
                    g.Arc(CX, CY, r, b - 38f, b + 38f, Red, 0.7f);
                }
                g.Dashed(px, py, CX, CY, Red, nearest ? 0.8f : 0.45f, 1f, -t * 14f);
                g.Trail(trailXY, n, Red, al, nearest ? 2f : 1f, 6);
                g.Chevron(px, py, b + 180f, nearest ? 10f : 8f, Red, true);
                if (m.AgeS < 0.6f) g.Ring(px, py, 4f + 26f * CueTimeline.EaseOut(m.AgeS / 0.6f), Hi, 1f - m.AgeS / 0.6f);
                int sc = 0;
                segs[sc++] = px; segs[sc++] = py; segs[sc++] = CX; segs[sc++] = CY;
                for (int k = 1; k < n && sc + 4 <= segs.Length; k++) { segs[sc++] = trailXY[2 * k - 2]; segs[sc++] = trailXY[2 * k - 1]; segs[sc++] = trailXY[2 * k]; segs[sc++] = trailXY[2 * k + 1]; }
                Tag(g, m, px, py, nearest, sc);
            }
            else
            {
                float fade = ThreatMath.GhostFade(m.DefeatedS);
                if (fade <= 0f) return;
                g.Trail(trailXY, n, Dim, 0.7f * fade, 1f, 4);
                g.Chevron(px, py, b + 180f, 7f, Dim, false, fade);
                g.Cross(px, py, 5f, Dim, fade * 0.8f);
            }
        }

        private void Tag(ScopeCanvas g, in ThreatMissile m, float px, float py, bool nearest, int segCount)
        {
            ReadOnlySpan<char> label = ScopeStr.Cat("M", m.Number, null);
            float tw = (float)Math.Round(ScopeCanvas.TextW(label, 12f) + 8f), th = 17f;
            keep.Add(px - 10f, py - 10f, 20f, 20f);
            keep.Place(LabelSpots.Threat, px, py, tw, th, new ReadOnlySpan<float>(segs, 0, segCount), 2f, RB, 32f, 292f, out float x, out float y);
            if (!nearest && keep.Overprints(keep.Count - 1)) return;

            float nx = Mathf.Clamp(px, x, x + tw), ny = Mathf.Clamp(py, y, y + th), dd = Mathf.Sqrt((px - nx) * (px - nx) + (py - ny) * (py - ny));
            if (dd > 18f)
            {
                float ex = px - (px - nx) / dd * 12f, ey = py - (py - ny) / dd * 12f;
                if (!keep.LeaderCrosses(nx, ny, ex, ey, px, py)) g.Line(nx, ny, ex, ey, Red, nearest ? 0.8f : 0.5f);
            }
            if (nearest)
            {
                g.OpenTag(label, x, y + th / 2f, Red, 12f, ScopeAlign.Left, 4f);
            }
            else
            {
                g.Fill(x, y, tw, th, Bg, 0.6f);
                g.Text(label, x + tw / 2f, y + th / 2f + 1f, Red, 12f, ScopeAlign.Center, true, 0.6f);
            }
        }

        private void CallBox(ScopeCanvas g)
        {
            if (cue != ThreatCue.Beam && cue != ThreatCue.Chaff && cue != ThreatCue.Flare) return;
            int fired = Dispensed(cue == ThreatCue.Flare ? ir : cue == ThreatCue.Chaff ? rdr : -1);
            bool armed = cue == ThreatCue.Beam || fired == 0;
            float mid = COL + CW / 2f;
            g.Fill(COL - 4f, 31f, CW + 8f, 56f, Bg, 0.6f);
            g.Box(COL, 34f, CW, 50f, armed ? Hi : Dim, armed ? (ScopeCanvas.Blink(now, 2.5f, 0.55f) ? 1f : 0.4f) : 0.8f);
            g.FitText(cue == ThreatCue.Beam ? "BEAM" : cue == ThreatCue.Chaff ? "CHAFF" : "FLARE", mid, 48f, CW - 8f, armed ? Hi : Ink, HudType.Value, 12f, ScopeAlign.Center, true);
            if (cue == ThreatCue.Beam) g.FitText(ScopeStr.Cat(cueOff < 0f ? "TURN R " : "TURN L ", (int)Math.Round(Math.Abs(cueOff)), "°"), mid, 72f, CW - 6f, Ink, 12f, 12f, ScopeAlign.Center, true);
            else if (fired == 0) g.FitText("DISPENSE", mid, 72f, CW - 6f, Ink, 12f, 12f, ScopeAlign.Center, true);
            else g.FitText(ScopeStr.Cat("x", fired, " FIRED"), mid, 72f, CW - 6f, Dim, 12f, 12f, ScopeAlign.Center);
        }
    }
}
