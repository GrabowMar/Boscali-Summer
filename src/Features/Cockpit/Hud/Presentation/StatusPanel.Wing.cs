using System;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed partial class StatusPanel
    {
        private readonly LampChange lampChange = new LampChange();
        private readonly Lamp[] lamps = new Lamp[HudLamps.Count];
        private readonly Lamp[] threatLamps = new Lamp[HudThreats.Count];
        private readonly bool[] recent = new bool[HudLamps.Count];

        private const int GroupCm = 0, Groups = 1, GroupMax = 4;
        private readonly int[] groupCount = new int[Groups], groupItem = new int[Groups * GroupMax];
        private readonly float[] groupWidth = new float[Groups * GroupMax], groupX = new float[Groups * GroupMax];

        private readonly bool[] gridDrawn = new bool[HudLamps.Count];

        private float cmLampsLeft = ScopeLayout.CmW;
        private readonly GaugeSpec[] pageGauges = new GaugeSpec[GaugeRow.Slots], pageScratch = new GaugeSpec[GaugeRow.Slots], registered = new GaugeSpec[16], shown = new GaugeSpec[GaugeRow.Slots];
        private readonly float[] gaugeLabel = new float[GaugeRow.Slots], gaugeValue = new float[GaugeRow.Slots], gaugeSub = new float[GaugeRow.Slots], gaugeWidth = new float[GaugeRow.Slots], gaugeX = new float[GaugeRow.Slots];
        private readonly int[] gaugeRow = new int[GaugeRow.Slots];
        private int gaugeCount, gaugeLines;

        private bool gaugeSubs;
        private bool booting, shellBeat;
        private float bootAge;

        private void PresentLamps(BoardFrame frame)
        {
            int present = 0;
            for (int i = 0; i < lamps.Length; i++)
            {
                if (!lamps[i].Present) { lampChange.Forget(i); recent[i] = false; continue; }
                present++;
                OverrideLamp(ref lamps[i], false);
                recent[i] = lampChange.Recent(i, lamps[i].State, now);
            }

            for (int i = 0; i < threatLamps.Length; i++) OverrideLamp(ref threatLamps[i], true);
            bootAge = frame.BootAge;
            booting = present > 0 && LampTest.Running(bootAge);

            bool showDark = allow.DarkLamps || booting;
            Array.Clear(groupCount, 0, Groups);
            if (allow.ShowLamps && present > 0)
            {
                for (int i = 0; i < threatLamps.Length && !slotOpen[ScopeLayout.SlotRwr]; i++)
                    if (HudLamps.Drawn(threatLamps[i].State, false, showDark)) AddLamp(GroupCm, ~i, threatLamps[i].Legend);
            }
            for (int i = 0; i < lamps.Length; i++)
                gridDrawn[i] = allow.ShowLamps && lamps[i].Present && HudLamps.Drawn(lamps[i].State, recent[i], showDark) && (!allow.ThreatLampsOnly || lamps[i].State >= LampState.Caution);
            cmLampsLeft = PlaceGroup(GroupCm, ScopeLayout.CmWOf(boardStack), showDark);
        }

        private void AddLamp(int group, int item, string legend)
        {
            int k = groupCount[group];
            if (k >= GroupMax) return;
            groupItem[group * GroupMax + k] = item;
            groupWidth[group * GroupMax + k] = LampLine.Width(legend.Length);
            groupCount[group] = k + 1;
        }

        private float PlaceGroup(int group, float right, bool slots) =>
            LampLine.PlaceRight(new ReadOnlySpan<float>(groupWidth, group * GroupMax, groupCount[group]), right, slots, new Span<float>(groupX, group * GroupMax, GroupMax));

        private void OverrideLamp(ref Lamp lamp, bool onlyDark)
        {
            if (onlyDark && lamp.State != LampState.Dark) return;
            for (int p = 0; p < pages.Length; p++)
            {
                if (!CuePriority.Has(allow.Voiced, (ScopePage)p)) continue;
                LampState state;
                bool flash;
                string text;
                try { if (!pages[p].Lamp(lamp.Legend, out state, out flash, out text)) continue; }
                catch (Exception e) { ReportOnce(pages[p], e); continue; }
                lamp.State = state;
                lamp.Flash = flash;
                if (text != null) lamp.Legend = text;
                return;
            }
        }

        private void PresentGauges()
        {
            if (!allow.ShowGauges) { gaugeCount = gaugeLines = 0; return; }

            int own = 0, reg = 0, sources = slotPages.Length;
            for (int s = 0; s <= sources && own < GaugeRow.Slots; s++)
            {
                if (s < sources && !SlotBody(s)) continue;
                ScopePageBase p = s < sources ? slotPages[s] : pages[(int)ScopePage.Systems];
                int n = 0;
                try { n = Math.Min(p.Gauges(pageScratch), GaugeRow.Slots); }
                catch (Exception e) { ReportOnce(p, e); }
                for (int k = 0; k < n && own < GaugeRow.Slots; k++) pageGauges[own++] = pageScratch[k];
            }
            for (int i = 0; i < ScopeGauges.Count && reg < registered.Length; i++)
                if (ScopeGauges.TryRead(i, out GaugeSpec spec) && !OwnedBySlot(spec.Id)) registered[reg++] = spec;
            gaugeCount = GaugeRow.Merge(pageGauges, own, registered, reg, shown);
            for (int i = 0; i < gaugeCount; i++)
            {
                gaugeLabel[i] = ScopeCanvas.TextW(shown[i].Label);
                gaugeValue[i] = ScopeCanvas.TextW(shown[i].Text);
                gaugeSub[i] = ScopeCanvas.TextW(shown[i].Sub);
            }
            gaugeLines = GaugeRow.Lay(gaugeLabel, gaugeValue, gaugeSub, gaugeCount, gaugeWidth, out gaugeSubs);
            GaugeRow.Pack(new ReadOnlySpan<float>(gaugeWidth, 0, gaugeCount), gaugeX, gaugeRow);
        }

        private bool OwnedBySlot(string id)
        {
            for (int s = 0; s < slotPages.Length; s++)
                if (SlotBody(s) && slotPages[s].OwnedGauge != null && slotPages[s].OwnedGauge == id) return true;
            return false;
        }

        private void PaintWing(in ScopePalette pal, in BoardGeometry geo, bool flashOn)
        {
            ScopeCanvas g = shellCanvas;
            shellBeat = false;
            g.Furniture = allow.Furniture;
            g.Begin(pal, unit, Whole(geo.Height * unit), pixel, HudType.BoardBoost);
            if (g.Furniture)
            {
                PaintFrame(g, geo, geo.Bar0);
                PaintFrame(g, geo, geo.Bar1);
            }

            BoardRect cm = geo.Cm.Present ? geo.Cm : allow.ShowStores ? new BoardRect(boardStack ? ScopeLayout.StackX + ScopeLayout.StackCmX : ScopeLayout.CmX, 0f, ScopeLayout.CmWOf(boardStack), ScopeLayout.BarH) : default;
            int index = 0;
            if (cm.Present)
            {
                if (g.Furniture && cmLampsLeft >= ScopeCanvas.TextW("CM") + 8f) g.Text("CM", cm.X, cm.Y + ScopeLayout.ShelfY, Dim, HudType.Label, ScopeAlign.Left, true);
                PaintShelf(g, cm, GroupCm, ref index, flashOn);
            }
            if (geo.Sys.Present)
            {
                BoardRect r = geo.Sys;
                if (g.Furniture) g.Text("SYS", r.X, r.Y + ScopeLayout.ShelfY, Dim, HudType.Label, ScopeAlign.Left, true);
                for (int i = 0; i < lamps.Length; i++)
                {
                    if (!gridDrawn[i]) continue;
                    HudLamps.Slot(i, r.W, out float x, out int row);
                    DrawGridLamp(g, i, r.X + x, r.Y + (row == 0 ? ScopeLayout.R2 : ScopeLayout.R3), r.W / 4f - 4f, lamps[i], recent[i], index++, flashOn);
                }
            }
            if (geo.Mission.Present && hasMission) PaintMissionStatus(g, geo.Mission);
            if (geo.Gauges.Present) PaintGauges(g, geo.Gauges, flashOn);
            g.End();
            shellVector.Commit();
        }

        private static readonly int[] CellBlocks = { 0, 1, 2, 6 };

        private static void PaintFrame(ScopeCanvas g, in BoardGeometry geo, in BoardRect bar)
        {
            if (!bar.Present) return;
            float left = float.NaN, right = 0f, y = bar.Y, rule = y + ScopeLayout.RuleY;
            for (int k = 0; k < CellBlocks.Length; k++)
            {
                BoardRect c = geo.Block(CellBlocks[k]);
                if (!c.Present || c.Y != y) continue;
                if (float.IsNaN(left)) left = c.X;
                else
                {
                    float tx = right + ScopeLayout.CellGap / 2f;
                    g.Line(tx, y + 2f, tx, y + ScopeLayout.BarH - 6f, Dim, 0.6f);
                }
                right = c.Right;
            }
            if (float.IsNaN(left)) return;
            right = bar.Right;
            g.Line(left, rule, right, rule, Dim, 1f);
        }

        private void PaintShelf(ScopeCanvas g, in BoardRect r, int group, ref int index, bool flashOn)
        {
            float cy = r.Y + ScopeLayout.ShelfY;
            for (int k = 0; k < groupCount[group]; k++)
            {
                int at = group * GroupMax + k;
                DrawLamp(g, r.X + groupX[at], cy, groupWidth[at], threatLamps[~groupItem[at]], false, index++, flashOn);
            }
        }

        private void DrawLamp(ScopeCanvas g, float x, float cy, float w, in Lamp lamp, bool changed, int index, bool flashOn, float barDy = 6f)
        {
            bool lit, blink;
            ScopeTone tone = SystemsMath.ToneOf(lamp.State);
            if (booting) { lit = LampTest.Lit(index, bootAge); blink = false; tone = Ink; }
            else
            {
                lit = lamp.State != LampState.Dark || changed;
                blink = lamp.State != LampState.Dark && (lamp.Flash || lamp.State == LampState.Warning);
            }
            if (blink) shellBeat = true;
            bool dip = blink && !flashOn;
            if (lit)
            {
                if (tone == Ink) tone = Hi;
                g.Text(lamp.Legend, x, cy - 1f, tone, 12f, ScopeAlign.Left, true, dip ? 0.55f : 1f);
                g.Fill(x, cy + barDy, w, 2f, tone, dip ? 0.4f : 1f);
            }
            else
            {
                g.Text(lamp.Legend, x, cy - 1f, Faint);
            }
        }

        private void DrawGridLamp(ScopeCanvas g, int slot, float x, float cy, float w, in Lamp lamp, bool changed, int index, bool flashOn)
        {
            if (!booting && lamp.State >= LampState.Caution) { DrawLamp(g, x, cy, Math.Min(w, LampLine.Width(lamp.Legend.Length)), lamp, changed, index, flashOn, 8f); return; }
            bool lit = booting ? LampTest.Lit(index, bootAge) : lamp.State != LampState.Dark || changed;
            ScopeTone tone = lit ? Hi : Faint;
            float gx = x + 6f, wx = x + 16f;
            string word = lamp.Legend;
            switch (slot)
            {
                case HudLamps.Fuel:
                    g.Fill(gx - 7f, cy - 1.5f, 3f, 3f, tone); g.Line(gx - 4f, cy, gx + 2f, cy, tone); g.Ring(gx + 4.5f, cy, 2.5f, tone);
                    break;
                case HudLamps.Dmg: g.Jet(gx, cy, 0f, 6f, tone); break;
                case HudLamps.Ace: g.Diamond(gx, cy, 5f, tone); g.Fill(gx - 1f, cy - 1f, 2f, 2f, tone); break;
                case HudLamps.Gear:
                    g.Tri(gx, cy - 4f, 180f, 3f, tone, lit); g.Tri(gx - 5f, cy + 4f, 180f, 3f, tone, lit); g.Tri(gx + 5f, cy + 4f, 180f, 3f, tone, lit);
                    break;
                case HudLamps.Rdr:
                    g.Fill(x, cy - 1f, 2f, 2f, tone);
                    g.Arc(x + 1f, cy, 5f, 55f, 125f, tone); g.Arc(x + 1f, cy, 9f, 60f, 120f, tone);
                    if (!lit) g.Line(x, cy + 6f, x + 11f, cy - 6f, tone);
                    break;
                case HudLamps.Nvg:
                    g.Ring(gx - 3.5f, cy, 3f, tone); g.Ring(gx + 3.5f, cy, 3f, tone);
                    if (word.StartsWith("NVG ")) word = word.Substring(4);
                    break;
                case HudLamps.Hovr:
                    g.Line(gx, cy - 6f, gx, cy + 6f, tone);
                    g.Line(gx - 5f, cy - 5f, gx - 5f, cy, tone); g.Line(gx - 5f, cy, gx + 5f, cy, tone); g.Line(gx + 5f, cy, gx + 5f, cy - 5f, tone);
                    break;
                case HudLamps.FaOff:
                    g.Ring(gx, cy, 5f, tone); g.Line(gx - 5f, cy, gx + 5f, cy, tone);
                    if (lit) g.Line(gx - 7f, cy + 7f, gx + 7f, cy - 7f, tone);
                    word = "FA";
                    break;
            }
            float tw = g.Text(word, wx, cy - 1f, tone, HudType.Label, ScopeAlign.Left, lit);
            if (lit) g.Fill(x, cy + 8f, Math.Min(w, 16f + tw), 2f, tone);
        }

        private void PaintGauges(ScopeCanvas g, in BoardRect r, bool flashOn)
        {
            for (int i = 0; i < gaugeCount; i++)
            {
                if (gaugeRow[i] > 1) break;
                ref readonly GaugeSpec s = ref shown[i];
                float x = r.X + gaugeX[i], cy = r.Y + ScopeLayout.GaugeLine1 / 2f + gaugeRow[i] * ScopeLayout.GaugePitch;
                bool warn = s.Tone == Amber || s.Tone == Red;
                if (s.Flash || s.Ready) shellBeat = true;
                float alpha = s.Flash && !flashOn ? 0.55f : 1f, vx = x + GaugeRow.GlyphW + (float)Math.Ceiling(gaugeLabel[i]) + GaugeRow.WordGap;
                GaugePainter.Glyph(g, s, x + 8f, cy, 6f, s.Ready && !flashOn ? 0.55f : 1f);
                g.Text(s.Label, x + GaugeRow.GlyphW, cy, Dim, HudType.Label);
                g.Text(s.Text, vx, cy, warn ? s.Tone : Hi, HudType.Label, ScopeAlign.Left, true, alpha);
                if (gaugeSubs && gaugeSub[i] > 0f) g.Text(s.Sub, vx + (float)Math.Ceiling(gaugeValue[i]) + GaugeRow.SubGap, cy, Dim);
            }
        }
    }
}
