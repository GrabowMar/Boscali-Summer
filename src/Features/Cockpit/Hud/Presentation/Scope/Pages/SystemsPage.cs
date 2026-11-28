using System;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Presentation.Scope.Pages
{
    internal sealed class SystemsPage : ScopePageBase
    {
        private const float FlashSeconds = 2f;

        private SystemsScope d;
        private bool ready, primed, abnormal;
        private float now;
        private SystemsHeadline headline = SystemsHeadline.Nominal;
        private string headlineText = "NOMINAL";
        private int headlineKey = -1;
        private float headlineAt = float.NegativeInfinity;
        private DamageState prev;
        private bool prevBingo, prevJoker;
        private int gaugeKey = -1;
        private string gaugeText, gaugeSub;

        private float gaugeAt = float.NegativeInfinity;
        private bool gaugeLive;
        private int clockShown = -1;
        private string clockWords = "";

        public override ScopePage Id => ScopePage.Systems;

        public override string Title => "SYSTEMS";

        public override bool Ready => ready;

        public override bool Fast => false;

        public override bool Poll(in ScopeEnv env)
        {
            now = env.Now;
            ready = ScopeFeeds.TryRead(out d) && d.Fuel.Valid;
            if (!ready) { primed = false; abnormal = gaugeLive = false; gaugeAt = float.NegativeInfinity; return false; }
            gaugeLive = SystemsMath.GaugeLive(d.G, now, ref gaugeAt);

            SystemsHeadline h = SystemsMath.Headline(d.Damage, d.Fuel);
            int key = (int)h * 1000 + (h == SystemsHeadline.Structure ? SystemsMath.Percent(d.Damage.DetachedRatio) : 0);
            if (key != headlineKey)
            {
                headlineKey = key;
                headline = h;
                headlineText = SystemsMath.HeadlineText(h, d.Damage);
                if (primed) headlineAt = now;
            }

            if (primed) Edges(env);
            prev = d.Damage;
            prevBingo = d.Fuel.Bingo;
            prevJoker = d.Fuel.Joker;
            primed = true;

            abnormal = h != SystemsHeadline.Nominal;
            return abnormal;
        }

        private void Edges(in ScopeEnv env)
        {
            DamageState c = d.Damage;
            if ((c.Flags & DamageFlags.Fire) != 0 && (prev.Flags & DamageFlags.Fire) == 0)
                env.Notice?.Invoke("fire", HudTone.Warning, "FIRE - " + SideWord(c.Fire) + " TANK", null);
            if (c.EnginesOut > prev.EnginesOut)
            {
                env.Notice?.Invoke("dmg", HudTone.Warning, "ENGINE FLAMEOUT", c.Engines > 1 ? (c.Engines - c.EnginesOut) + " OF " + c.Engines + " RUNNING" : null);
            }
            if ((c.Flags & DamageFlags.FuelLeak) != 0 && (prev.Flags & DamageFlags.FuelLeak) == 0)
                env.Notice?.Invoke("dmg", HudTone.Caution, "FUEL LEAK - " + SideWord(c.Leak) + " TANK", null);
            if (d.Fuel.Bingo && !prevBingo)
                env.Notice?.Invoke("fuel", HudTone.Caution, "BINGO", d.Fuel.Field != null ? "RTB " + d.Fuel.Field.Trim().ToUpperInvariant() : null);
            else if (d.Fuel.Joker && !prevJoker && !d.Fuel.Bingo)
                env.Notice?.Invoke("fuel", HudTone.Caution, "JOKER - " + SystemsMath.Percent(d.Fuel.Level) + "%", null);
        }

        private static string SideWord(byte mask) => (mask & (byte)ZoneSide.Left) != 0 ? "LEFT" : (mask & (byte)ZoneSide.Right) != 0 ? "RIGHT" : "CENTRE";

        public override ScopeHeadline Headline()
        {
            if (!ready) return default;
            ScopeTone tone = SystemsMath.HeadlineTone(headline, d.Damage);
            bool fresh = now < headlineAt + FlashSeconds;
            return new ScopeHeadline { Text = headlineText, Tone = tone, Flash = tone == Red && (headline == SystemsHeadline.Fire || headline == SystemsHeadline.Bingo) || tone != Dim && fresh };
        }

        public override int Gauges(GaugeSpec[] into)
        {
            if (!ready || !gaugeLive || d.GLimit <= 1f) return 0;
            int key = (int)Math.Round(d.G * 10f) * 1000 + (int)d.GLimit;
            if (key != gaugeKey)
            {
                gaugeKey = key;
                gaugeText = ScopeStr.Cat("", d.G, 1, null).ToString();
                gaugeSub = "LIM " + (int)d.GLimit;
            }
            float share = Math.Max(0f, d.G) / d.GLimit;
            into[0] = new GaugeSpec { Id = "g", Label = "G", Kind = GaugeKind.Arc, Value = share, Text = gaugeText, Sub = gaugeSub, Tone = share >= 0.8f ? Amber : Ink };
            return 1;
        }

        public override void Paint(ScopeCanvas g, in PagePaint p) => PaintInfo(g, new BoardRect(0f, 0f, ScopeLayout.InfoW, ScopeLayout.BarH), p.Now, p.Units);

        public void PaintInfo(ScopeCanvas g, in BoardRect r, float t, BoscaliSummer.Ui.Pure.AvUnits units)
        {
            if (!ready) return;
            now = t;
            float x = r.X, y = r.Y, right = x + r.W, r1 = y + ScopeLayout.R1, r2 = y + ScopeLayout.R2, r3 = y + ScopeLayout.R3, tx = x + 22f;
            if (g.Furniture) g.Text("INFO", x, y + ScopeLayout.ShelfY, Dim, HudType.Label, bold: true);

            float cx = x + 8f;
            float tod = d.TodH;
            float timeEnd = tx;
            if (float.IsNaN(tod)) timeEnd += g.Text("--:--", tx, r1, Dim, HudType.Value);
            else
            {
                int h = (int)tod, m = (int)((tod - h) * 60f);
                g.Ring(cx, r1, 6f, Faint);
                ScopeCanvas.Polar((h % 12 + m / 60f) * 30f, 3.5f, out float hx, out float hy);
                ScopeCanvas.Polar(m * 6f, 5f, out float mx, out float my);
                g.Line(cx, r1, cx + hx, r1 + hy, Ink);
                g.Line(cx, r1, cx + mx, r1 + my, Ink);
                timeEnd += g.Text(ScopeStr.Cat(h < 10 ? "0" : "", h, m < 10 ? ":0" : ":", m, null), tx, r1, Ink, HudType.Value);
            }
            if (d.ClockS >= 0f)
            {
                int s = (int)d.ClockS;
                if (s != clockShown) { clockShown = s; clockWords = (s / 3600) + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00"); }
                float tw = ScopeCanvas.TextW("T+", HudType.Label), left = right - tw - ScopeCanvas.TextW(clockWords, HudType.Label);
                if (left >= timeEnd + 6f)
                {
                    g.Text("T+", left, r1, Dim, HudType.Label);
                    g.Text(clockWords, left + tw, r1, Ink, HudType.Label);
                }
            }

            if (!d.HasWind) g.Text("--", tx, r2, Dim, HudType.Label);
            else if (d.WindMps < 3f) g.Text("CALM", tx, r2, Dim, HudType.Label);
            else
            {
                float a = d.WindFromDeg + 180f - d.HeadingDeg;
                g.Ring(cx, r2, 8f, Faint);
                g.Line(cx, r2 - 10f, cx, r2 - 7f, Dim);
                ScopeCanvas.Polar(a, 6f, out float hx, out float hy);
                ScopeCanvas.Polar(a + 180f, 6f, out float bx, out float by);
                g.Arrow(cx + bx, r2 + by, cx + hx, r2 + hy, Ink, 1f, 1f, 4f);
                int dir = SystemsMath.WindFromDegrees(d.WindFromDeg);
                float end = tx + g.Text(ScopeStr.Cat(dir < 10 ? "00" : dir < 100 ? "0" : "", dir, "/", (int)Math.Round(BoscaliSummer.Ui.Pure.AvUnitTable.Speed(d.WindMps, units)), null), tx, r2, Ink, HudType.Label);
                end += 4f + g.Text(ScopeStr.SpeedUnit(units), end + 4f, r2, Dim, HudType.Label);
                if (d.GustMps >= 5f)
                {
                    ReadOnlySpan<char> gust = ScopeStr.Cat("G", (int)Math.Round(BoscaliSummer.Ui.Pure.AvUnitTable.Speed(d.WindMps + d.GustMps, units)));
                    if (right - ScopeCanvas.TextW(gust, HudType.Label) >= end + 6f) g.Text(gust, right, r2, Ink, HudType.Label, ScopeAlign.Right);
                }
            }

            float skyEnd = tx;
            if (!d.HasCloud) skyEnd += g.Text("--", tx, r3, Dim, HudType.Label);
            else
            {
                float cover = d.InCloud ? 1f : d.Cover < 0.1f ? 0f : d.Cover < 0.3f ? 0.25f : d.Cover < 0.6f ? 0.5f : d.Cover < 0.9f ? 0.75f : 1f;
                ScopeTone skyTone = d.InCloud ? Hi : Ink;
                g.Ring(cx, r3, 6f, skyTone);
                if (cover > 0f) g.Arc(cx, r3, 3f, 0f, cover * 360f - 0.01f, skyTone, 1f, 6f);
                if (d.InCloud) skyEnd += g.Text("IMC", tx, r3, Hi, HudType.Label, ScopeAlign.Left, true);
                else if (cover <= 0f) skyEnd += g.Text("CLR", tx, r3, Dim, HudType.Label);
                else
                {
                    bool ft = units == BoscaliSummer.Ui.Pure.AvUnits.Imperial;
                    int baseH = (int)Math.Round(BoscaliSummer.Ui.Pure.AvUnitTable.Altitude(d.CloudBaseM, units) / 100f) * 100;
                    skyEnd += g.Text(ScopeStr.Cat("", baseH, ft ? "FT" : "M"), tx, r3, Ink, HudType.Label);
                }
                if (d.Rain01 >= 0.15f)
                {
                    int streaks = d.Rain01 >= 0.6f ? 3 : 2;
                    for (int k = 0; k < streaks; k++) g.Line(skyEnd + 6f + k * 4f, r3 - 4f, skyEnd + 3f + k * 4f, r3 + 4f, Ink);
                    skyEnd += 6f + streaks * 4f;
                }
            }
            if (d.HasWind)
            {
                if (d.Turb01 >= 0.5f)
                {
                    if (right - ScopeCanvas.TextW("TURB", HudType.Label) >= skyEnd + 6f) g.Text("TURB", right, r3, Amber, HudType.Label, ScopeAlign.Right, true);
                }
                else
                {
                    bool ft = units == BoscaliSummer.Ui.Pure.AvUnits.Imperial;
                    int tc = (int)Math.Round(ft ? d.TempC * 1.8f + 32f : d.TempC);
                    ReadOnlySpan<char> temp = ScopeStr.Cat(tc >= 0 ? "+" : "", tc, ft ? "°F" : "°C");
                    float left = right - ScopeCanvas.TextW(temp, HudType.Label);
                    if (left - 9f >= skyEnd + 6f)
                    {
                        g.Text(temp, right, r3, Ink, HudType.Label, ScopeAlign.Right);
                        g.Line(left - 5f, r3 - 6f, left - 5f, r3 + 2f, Dim);
                        g.Ring(left - 5f, r3 + 4f, 2f, Dim);
                    }
                    else if (left >= skyEnd + 6f) g.Text(temp, right, r3, Ink, HudType.Label, ScopeAlign.Right);
                }
            }
        }
    }
}
